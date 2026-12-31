using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The legacy particles a frame runs and draws, as they left the view (D214): a `"Tracer"` dispatch's line
/// (`TracerCallback`, `CFXDiscreetLine`), a spark temp entity (`IEffects::Sparks`, `::MetalSparks`) and an impact's
/// debris (`ImpactCallback`'s `PerformCustomEffects`, tf_fx_impacts.cpp:51-134).
/// </summary>
/// <remarks>
/// The demo is one this file wrote (D38, D213). **What each effect looks like is Scene's and has its own suites**
/// (`DiscreetLineConformanceTests`, `ImpactEffectsConformanceTests`, `ImpactEffectRunnerTests`); asserted here is which
/// effects the presenter runs, with which seed and from where, by building the same effect beside it and requiring the
/// same quads.
/// </remarks>
public sealed class ImpactParticlesTests
{
    private const int Red = 2;
    private const int Blue = 3;
    private const int Shooter = 1;
    private const int Victim = 2;
    private const int Gun = 30;
    private const int Width = 1280;

    private const string DecalScript = """
        "TranslationData" { "-" "" "C" "Impact.Concrete" "M" "Impact.Metal" }
        "Impact.Concrete" { "decals/concrete/shot1" "1" }
        "Impact.Metal" { "decals/metal/shot1" "1" }
        """;

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly FreeCamera Camera = new() { Origin = (500f, -300f, 64f), Angles = (0f, 90f, 0f) };

    private static readonly Func<Vector3, Vector3, BspTrace> Trace =
        static (from, to) => Empty.TraceBrushOnly((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 0f);

    /// <summary>Every name is a material: the effects name theirs, and which they name is not this file's subject.</summary>
    private sealed class EveryMaterial : IReadOnlyDictionary<string, ParticleMaterial>
    {
        private static readonly ParticleMaterial Material = new(null, [], SpriteBlend.Additive);

        public IEnumerable<string> Keys => [];

        public IEnumerable<ParticleMaterial> Values => [];

        public int Count => 0;

        public ParticleMaterial this[string key] => Material;

        public bool ContainsKey(string key) => true;

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out ParticleMaterial value)
        {
            value = Material;

            return true;
        }

        public IEnumerator<KeyValuePair<string, ParticleMaterial>> GetEnumerator() =>
            Enumerable.Empty<KeyValuePair<string, ParticleMaterial>>().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static SyntheticEffects.Effect Effect(int tick, string className, params (string Name, PropertyValue Value)[] values) =>
        new(tick, className, values.ToDictionary(static value => value.Name, static value => value.Value, StringComparer.Ordinal));

    private static DemoMoments Timeline(params SyntheticEffects.Effect[] effects) => Timeline([], [], effects);

    private static DemoMoments Timeline(
        IReadOnlyList<SyntheticEffects.Placed> more, IReadOnlyList<SyntheticEffects.Change> changes, params SyntheticEffects.Effect[] effects) =>
        Hosted.Build(SyntheticEffects.Demo(
            [
                new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
                new(Victim, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(300f, 0f, 0f, Blue)),
                .. more,
            ],
            [string.Empty, "Tracer", "watersplash", "waterripple"],
            [],
            changes,
            effects));

    /// <summary>A <c>point_camera</c> at a slot, active or not, entering on the entities' tick.</summary>
    private static SyntheticEffects.Placed PointCamera(int index, bool active = true) =>
        new(
            index,
            PointCameraFeed.ClassName,
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_FOV"] = PropertyValue.FromFloat(90f),
                ["m_bActive"] = PropertyValue.FromInt(active ? 1 : 0),
            });

    /// <summary>A demo with one active <c>point_camera</c> in play from the entities' tick, which <c>DrawMonitors</c> walks.</summary>
    private static DemoMoments WithCamera(params SyntheticEffects.Effect[] effects) => Timeline([PointCamera(40)], [], effects);

    private static SyntheticEffects.Effect TracerDispatch(int tick, float length = 1000f, int flags = 0) => Effect(
        tick,
        "CTEEffectDispatch",
        ("m_iEffectName", PropertyValue.FromInt(1)),
        ("m_vStart[2]", PropertyValue.FromFloat(64f)),
        ("m_vOrigin[0]", PropertyValue.FromFloat(length)),
        ("m_vOrigin[2]", PropertyValue.FromFloat(64f)),
        ("m_fFlags", PropertyValue.FromInt(flags)),
        ("entindex", PropertyValue.FromInt(Gun)),
        ("m_nAttachmentIndex", PropertyValue.FromInt(1)));

    /// <summary>What a map holds, and how often its walk was asked for.</summary>
    private sealed class Map
    {
        public int Walked { get; private set; }

        /// <summary>The surfaces' decals: concrete's always, metal's only when asked, so a metal hit can be refused.</summary>
        private static ImpactDecals Decals(bool metal) =>
            new(
                DecalEmitters.Parse(Encoding.UTF8.GetBytes(DecalScript)),
                new DecalMaterials(
                    path => path.StartsWith("materials/decals/concrete/", StringComparison.Ordinal) ||
                            (metal && path.StartsWith("materials/decals/metal/", StringComparison.Ordinal))
                        ? Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/any\" }")
                        : null,
                    static _ => (64, 64)),
                [new BspTexinfo(SurfaceProperties.None, 0), new BspTexinfo(SurfaceProperties.None, 1)],
                ['C', 'M']);

        public ImpactMap Data(IReadOnlyList<ShotImpact>? impacts = null, bool materials = true, bool metal = false) => new(
            Empty,
            impacts ?? [],
            Decals(metal),
            new BspLightSamples(ReadOnlyMemory<byte>.Empty, []),
            LevelLighting.Unlit(new RecordingLogger()),
            static _ => null,
            materials ? new EveryMaterial() : null,
            () =>
            {
                Walked++;

                return DecalWorld.Empty;
            });
    }

    private static ImpactFrame Frame(DemoMoments played, int tick, int width = Width, bool drawMonitors = true) =>
        new(
            played, null, tick, default, Camera, width, static _ => 1f,
            static _ => DecalWorld.Empty, drawMonitors, Hosted.Host(played), Hosted.Fired(played));

    /// <summary>A demo of one jet at (500, 0, 64) that blows along X from the entities' tick on.</summary>
    private static DemoMoments WithAJet() => Timeline(
        [
            new(
                50,
                ClientSteamJet.ClassName,
                new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["DT_SteamJet.m_vecOrigin"] = PropertyValue.FromVector(500f, 0f, 64f),
                    ["DT_SteamJet.m_Speed"] = PropertyValue.FromFloat(120f),
                    ["DT_SteamJet.m_Rate"] = PropertyValue.FromFloat(26f),
                    ["DT_SteamJet.m_JetLength"] = PropertyValue.FromFloat(80f),
                }),
        ],
        [],

        // Only so the demo is this long.
        Effect(600, "CTETFBlood"));

    /// <summary>A map of one leaf whose light is orange and far brighter than white: 8, 4 and 2.</summary>
    private static LevelLighting Bright()
    {
        byte[] plane = new byte[20];
        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(8), 1f);

        // Leaf 1 on both sides of the node: a child below zero is a leaf, less one.
        byte[] node = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(4), -2);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(8), -2);

        (float, float, float) light = (8f, 4f, 2f);
        AmbientSamples samples = new(
            [new AmbientSample(new AmbientCube(light, light, light, light, light, light), 0.5f, 0.5f, 0.5f)], (490f, -10f, 54f, 600f, 10f, 74f));

        return new LevelLighting(BspLeafTree.FromLumps(node, plane, new byte[64]), [samples, samples], [], null, new RecordingLogger());
    }

    /// <summary>
    /// A map's steam jet through a frame's own path (B990): its puffs along it, in the map's light as bright as it is and then scaled to 1 at its most
    /// (`c_steamjet.cpp:497`, `:517-521`), so its color stays the lamp's; cut to 1 first, it would be white.
    /// </summary>
    [Test]
    public void WithOver_AMapWithASteamJet_DrawsItsPuffsAlongItInTheLampsColor()
    {
        DemoMoments played = WithAJet();
        (ImpactParticles impacts, _) = Presenter();
        ImpactMap map = new Map().Data() with { Lighting = Bright() };
        DemoHost host = new Hosted.Walk(Hosted.DemoOf(played)!).To(400);
        ClientSteamJet jet = host.Entities!.Get(50)!.SteamJet!;
        ImpactFrame frame = Frame(played, 400) with { Host = host };

        EffectEntities.UnclampedLightAt(map.Lighting, new Vector3(500f, 0f, 64f)).Z.ShouldBeGreaterThan(1f, "the control: all three are over 1");
        EffectEntities.LightAt(map.Lighting, new Vector3(500f, 0f, 64f)).ShouldBe(Vector3.One);

        impacts.StepOver(frame, map);
        List<DetailSpriteVertex> drawn = Quads(impacts.WithOver([], frame, map));

        jet.Puffs.Count.ShouldBeGreaterThan(5, "the control");
        (drawn.Count / 6).ShouldBe(jet.Puffs.Count(static puff => puff.Lifetime > 0.001f));
        drawn.Min(static corner => corner.X).ShouldBeGreaterThan(450f);
        drawn.Max(static corner => corner.X).ShouldBeInRange(550f, 620f);
        (drawn[0].Red, drawn[0].Green, drawn[0].Blue).ShouldSatisfyAllConditions(
            color => color.Red.ShouldBe(1f, 0.01f), color => color.Green.ShouldBe(0.5f, 0.01f), color => color.Blue.ShouldBe(0.25f, 0.01f));
    }

    /// <summary>
    /// A spy's watch through a frame's own path (B1318): its face among the view models, at the attachment of the view model in his other hand, for whom
    /// the view follows and nobody else.
    /// </summary>
    [TestCase(Shooter, true)]
    [TestCase(Victim, false)]
    public void WithOver_ASpysWatch_IsDrawnInTheHandOfWhomTheViewFollows(int followed, bool shown)
    {
        static PropertyValue Handle(int entity) => PropertyValue.FromInt((entity << 11) | entity);
        static Dictionary<string, PropertyValue> With(params (string Name, PropertyValue Value)[] values) =>
            values.ToDictionary(static value => value.Name, static value => value.Value, StringComparer.Ordinal);

        DemoMoments played = Timeline(
            [
                new(50, SyntheticEffects.ViewmodelClass, With(
                    ("DT_BaseViewModel.m_hWeapon", Handle(51)), ("DT_BaseViewModel.m_hOwner", Handle(Shooter)))),
                new(51, SyntheticEffects.WatchClass, With()),
                new(52, ClientVguiScreen.ClassName, With(
                    ("DT_BaseEntity.moveparent", Handle(50)), ("DT_VGuiScreen.m_fScreenFlags", PropertyValue.FromInt(5)),
                    ("DT_VGuiScreen.m_nAttachmentIndex", PropertyValue.FromInt(2)), ("DT_VGuiScreen.m_flWidth", PropertyValue.FromFloat(2.8f)),
                    ("DT_VGuiScreen.m_flHeight", PropertyValue.FromFloat(1f)))),
            ],
            [],
            Effect(600, "CTETFBlood"));
        DemoHost host = new Hosted.Walk(Hosted.DemoOf(played)!).To(400);
        (ImpactParticles impacts, FakePosedEntities models) = Presenter();
        ImpactMap map = new Map().Data();
        ImpactFrame frame = Frame(played, 400) with { Host = host, Followed = followed };

        host.Entities!.Get(Shooter)!.CloakMeter = 50f;
        host.Entities.Get(52)!.Screen!.On.ShouldBe(50, "the control");
        host.Entities.PerformThinkFunctions(host.CurTime + 0.015f, 0.015f, 401);

        // Before the eye, facing it.
        Vector3 at = new(500f, -290f, 64f);
        models.Numbered[(ViewmodelScene.OffHandEntityIndex, 2)] = new ParticleControlPoint(at, Vector3.UnitX, -Vector3.UnitZ, -Vector3.UnitY);

        impacts.StepOver(frame, map);
        IReadOnlyList<ParticleBatch> drawn = impacts.WithOver([], frame, map);

        drawn.Select(static batch => batch.Pass).ShouldBe(shown ? [ParticlePass.ViewModel] : []);

        if (shown)
        {
            drawn[0].Corners.Count.ShouldBe(10 * 6, "half of 21 bars");
            drawn[0].Corners.ShouldAllBe(corner => corner.X >= at.X && corner.X <= at.X + 1.5f && corner.Z >= at.Z && corner.Z <= at.Z + 1f);
        }
    }

    /// <summary>
    /// A text hung in the world through a frame's own path (B1201): where its entity is, in the rainbow of the host's time, 100 degrees a second and 15 a
    /// letter (`c_point_worldtext.cpp:785-786`, `:857`); none with `EF_NODRAW`.
    /// </summary>
    [TestCase(0, true)]
    [TestCase(0x020, false)]
    public void WithOver_AMapWithAText_DrawsItInTheTimesRainbow(int effects, bool shown)
    {
        DemoMoments played = Timeline(
            [
                new(
                    50,
                    ClientWorldText.ClassName,
                    new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["DT_PointWorldText.m_vecOrigin"] = PropertyValue.FromVector(500f, 0f, 64f),
                        ["DT_BaseEntity.m_fEffects"] = PropertyValue.FromInt(effects),
                        ["DT_PointWorldText.m_szText"] = PropertyValue.FromString("Hi"),
                        ["DT_PointWorldText.m_bRainbow"] = PropertyValue.FromInt(1),
                    }),
            ],
            [],
            Effect(600, "CTETFBlood"));
        (ImpactParticles impacts, _) = Presenter();
        ImpactMap map = new Map().Data();
        DemoHost host = new Hosted.Walk(Hosted.DemoOf(played)!).To(400);
        ImpactFrame frame = Frame(played, 400) with { Host = host };
        List<DetailSpriteVertex> expected = [];

        WorldTextDraw.Build(
            host.Entities!.Get(50)!.WorldText!, new Vector3(500f, 0f, 64f), default, default, default, (host.CurTime * 100f, 15f), expected);

        impacts.StepOver(frame, map);
        List<DetailSpriteVertex> drawn = Quads(impacts.WithOver([], frame, map));

        host.CurTime.ShouldBeGreaterThan(1f, "the control: the hue has turned");
        expected.Count.ShouldBe(12);
        drawn.ShouldBe(shown ? expected : []);
    }

    /// <summary>The ring over a dropped flag through a frame's own path (B1351): where its own entity is, of the flag that owns it, by the host's time.</summary>
    [Test]
    public void WithOver_AMapWithADroppedFlag_DrawsItsRing()
    {
        DemoMoments played = Timeline(
            [
                new(
                    50,
                    SceneFlags.FlagClass,
                    new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(3),
                        ["DT_CaptureFlag.m_flResetTime"] = PropertyValue.FromFloat(60f),
                        ["DT_CaptureFlag.m_flMaxResetTime"] = PropertyValue.FromFloat(60f),
                    }),
                new(
                    51,
                    "CCaptureFlagReturnIcon",
                    new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["DT_CaptureFlagReturnIcon.m_vecOrigin"] = PropertyValue.FromVector(500f, 0f, 64f),
                        ["DT_BaseEntity.m_hOwnerEntity"] = PropertyValue.FromInt(50 | (50 << 11)),
                    }),
            ],
            [],
            Effect(600, "CTETFBlood"));
        (ImpactParticles impacts, _) = Presenter();
        ImpactMap map = new Map().Data();
        DemoHost host = new Hosted.Walk(Hosted.DemoOf(played)!).To(400);
        ImpactFrame frame = Frame(played, 400) with { Host = host };

        impacts.StepOver(frame, map);
        List<DetailSpriteVertex> drawn = Quads(impacts.WithOver([], frame, map));

        host.CurTime.ShouldBeLessThan(7.5f, "the control: the first eighth is not over");
        drawn.Count.ShouldBe(6 + (8 * 3));
        drawn.Select(static corner => (corner.Red, corner.Blue)).Distinct().ShouldBe([(0f, 1f)]);
        drawn.ShouldAllBe(static corner => Math.Abs(corner.X - 500f) <= 20f && Math.Abs(corner.Z - 64f) <= 20f);
    }

    /// <summary>
    /// The mark round Pass Time's ball through a frame's own path (B1349): its two quads where the ball is, or where the one who has it is, gone with the
    /// ball's `EF_NODRAW` while nobody has it.
    /// </summary>
    [TestCase(false, 0, 500f)]
    [TestCase(false, 0x020, null)]
    [TestCase(true, 0x020, 800f)]
    public void WithOver_APasstimeBall_IsMarkedWhereItIs(bool carried, int effects, float? x)
    {
        const int Logic = 50, Ball = 51, Carrier = 2;
        DemoMoments played = Timeline(
            [
                new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2)),
                new(Carrier, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(800f, 0f, 0f, 2)),
                new(Logic, "CTFPasstimeLogic", new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_hBall"] = PropertyValue.FromInt(Ball | (Ball << 11)) }),
                new(
                    Ball,
                    "CPasstimeBall",
                    new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["DT_PasstimeBall.m_vecOrigin"] = PropertyValue.FromVector(500f, 0f, 64f),
                        ["DT_BaseEntity.m_fEffects"] = PropertyValue.FromInt(effects),
                        ["m_hCarrier"] = PropertyValue.FromInt(carried ? Carrier | (Carrier << 11) : (1 << 21) - 1),
                    }),
            ],
            [],
            Effect(600, "CTETFBlood"));
        (ImpactParticles impacts, _) = Presenter();
        ImpactMap map = new Map().Data();
        ImpactFrame frame = Frame(played, 400) with { Host = new Hosted.Walk(Hosted.DemoOf(played)!).To(400) };

        impacts.StepOver(frame, map);
        List<DetailSpriteVertex> drawn = Quads(impacts.WithOver([], frame, map));

        drawn.Count.ShouldBe(x is null ? 0 : 2 * 6);
        drawn.ShouldAllBe(corner => Math.Abs(corner.X - x!.Value) < 400f);
        (drawn.Count == 0 ? null : (float?)MathF.Round(drawn.Average(static corner => corner.X))).ShouldBe(x);
    }

    /// <summary>The map is asked for a jet's light once, again when the jet samples again, and again with another map.</summary>
    [Test]
    public void LightOf_AJet_IsAskedOnceForWhatItSampled()
    {
        DemoMoments played = WithAJet();
        (ImpactParticles impacts, _) = Presenter();
        ImpactFrame frame = Frame(played, 400) with { Host = new Hosted.Walk(Hosted.DemoOf(played)!).To(400) };
        ImpactMap map = new Map().Data() with { Lighting = Bright() };
        SteamRamp ramp = new(new Vector3(500f, 0f, 64f), new Vector3(580f, 0f, 64f), Vector3.One, Emissive: false);

        impacts.StepOver(frame, map);
        Vector3[] first = impacts.LightOf(50, ramp);

        impacts.LightOf(50, ramp).ShouldBeSameAs(first);
        impacts.LightOf(50, ramp with { Color = new Vector3(0.5f) }).ShouldNotBeSameAs(first);

        Vector3[] again = impacts.LightOf(50, ramp);
        impacts.ClearMap();
        impacts.StepOver(frame, new Map().Data());
        impacts.LightOf(50, ramp).ShouldNotBe(again, "the next map is dark");
    }

    /// <summary>
    /// Above Valve (B990, D270): a jet no view has shown yet is full of steam when it is looked at, as one watched all along is. TF2's makes and moves
    /// nothing while unseen (`c_steamjet.cpp:302`, `:441`).
    /// </summary>
    [Test]
    public void WithOver_ASteamJetLookedAwayFrom_IsFullWhenLookedAt()
    {
        DemoMoments played = WithAJet();
        FreeCamera away = new() { Origin = (500f, -300f, 64f), Angles = (0f, -90f, 0f) };

        List<DetailSpriteVertex> Seen(bool watched)
        {
            (ImpactParticles impacts, _) = Presenter();
            ImpactMap map = new Map().Data();
            Hosted.Walk walk = new(Hosted.DemoOf(played)!);

            for (int tick = 300; tick < 400; tick += 10)
            {
                At(tick, watched ? Camera : away);
            }

            return At(400, Camera);

            List<DetailSpriteVertex> At(int tick, FreeCamera camera)
            {
                ImpactFrame frame = Frame(played, tick) with { Host = walk.To(tick), Viewing = camera };

                impacts.StepOver(frame, map);
                List<DetailSpriteVertex> drawn = Quads(impacts.WithOver([], frame, map));

                drawn.Count.ShouldBe(ReferenceEquals(camera, away) ? 0 : drawn.Count, "the control: nothing is behind the eye");
                return drawn;
            }
        }

        List<DetailSpriteVertex> seen = Seen(watched: false);

        seen.Count.ShouldBeGreaterThan(5 * 6);
        seen.ShouldBe(Seen(watched: true));
    }

    /// <summary>
    /// The falling snow through a frame's own path (B990): full as a map is met and after a seek (D270), moved by the frames between, still where
    /// the host's time stands (D279), round a free camera wherever it is, and gone with the map.
    /// </summary>
    [Test]
    public void WithOver_AMapWithSnowfall_SnowsRoundTheCamera()
    {
        DemoMoments played = Timeline(
            [
                new(
                    50,
                    ClientPrecipitation.ClassName,
                    new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["m_nPrecipType"] = PropertyValue.FromInt(3),
                        ["m_vecMins"] = PropertyValue.FromVector(-4000f, -4000f, -200f),
                        ["m_vecMaxs"] = PropertyValue.FromVector(4000f, 4000f, 400f),
                    }),
            ],
            [],

            // Only so the demo is this long.
            Effect(600, "CTETFBlood"));
        Hosted.Walk walk = new(Hosted.DemoOf(played)!);
        (ImpactParticles impacts, _) = Presenter();
        ImpactMap map = new Map().Data();

        List<DetailSpriteVertex> At(int tick, FreeCamera camera, DemoHost? host = null, int? followed = null, ViewFov? fov = null)
        {
            ImpactFrame frame = Frame(played, tick) with { Host = host ?? walk.To(tick), Viewing = camera, Followed = followed, Fov = fov };

            impacts.StepOver(frame, map);
            return Quads(impacts.WithOver([], frame, map));
        }

        List<DetailSpriteVertex> met = At(120, Camera);

        // From outside every brush (the map has none) it is the volume's own, within 1,024 of the point ahead of the eye.
        met.ShouldNotBeEmpty();
        met.ShouldAllBe(static corner => Vector3.Distance(new Vector3(corner.X, corner.Y, corner.Z), new Vector3(500f, -236f, 64f)) < 1200f);

        At(120, Camera).ShouldBe(met, "no time has passed");

        List<DetailSpriteVertex> next = At(121, Camera);

        next.ShouldNotBe(met);

        // A camera flown elsewhere, 5 s of the demo on: there and nowhere else.
        List<DetailSpriteVertex> landed = At(500, new FreeCamera { Origin = (-3000f, -3000f, 64f), Angles = (0f, 90f, 0f) });

        landed.ShouldNotBeEmpty();
        landed.ShouldAllBe(static corner => corner.X < -1700f && corner.Y < -1700f);

        // Played backwards it goes on falling: the same flakes, a frame lower, and not a new air each frame.
        FreeCamera away = new() { Origin = (-3000f, -3000f, 64f), Angles = (0f, 90f, 0f) };
        List<DetailSpriteVertex> back = At(499, away, new Hosted.Walk(Hosted.DemoOf(played)!).To(499));

        back.Count.ShouldBeInRange(landed.Count - 60, landed.Count + 60);
        back[0].Z.ShouldBe(landed[0].Z, 1.5f);
        back.ShouldNotBe(landed);

        impacts.ClearMap();
        Quads(impacts.WithOver([], Frame(played, 500), map)).ShouldBeEmpty();
    }

    /// <summary>
    /// Whom it falls round (B990): the recorder himself where he is followed, wherever the camera stands, and wider for a zoom. A view wider than
    /// the default one, as `demo_fov_override` makes it, is no zoom.
    /// </summary>
    [TestCase(true, 90, 0f, 1200f)]
    [TestCase(true, 20, 1300f, 2000f)]
    [TestCase(false, 90, 3000f, 6000f)]
    public void WithOver_SnowForTheRecorder_FallsRoundHimAndWiderZoomed(bool follows, int fov, float least, float most)
    {
        DemoMoments played = Timeline(
            [
                new(
                    50,
                    ClientPrecipitation.ClassName,
                    new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["m_nPrecipType"] = PropertyValue.FromInt(3),
                        ["m_vecMins"] = PropertyValue.FromVector(-4000f, -4000f, -200f),
                        ["m_vecMaxs"] = PropertyValue.FromVector(4000f, 4000f, 400f),
                    }),
            ],
            [],
            Effect(200, "CTETFBlood"));
        DemoHost host = new Hosted.Walk(Hosted.DemoOf(played)!).To(120);
        host.Entities.ShouldNotBeNull().LocalPlayer = Shooter;
        (ImpactParticles impacts, _) = Presenter();
        ImpactMap map = new Map().Data();
        ImpactFrame frame = Frame(played, 120) with
        {
            Host = host,
            Viewing = new FreeCamera { Origin = (-3500f, -3500f, 64f), Angles = (0f, 90f, 0f) },
            Followed = follows ? Shooter : Victim,
            Fov = new ViewFov(fov, 75),
        };

        impacts.StepOver(frame, map);

        // He stands at the map's origin.
        float furthest = Quads(impacts.WithOver([], frame, map)).Max(static corner => new Vector3(corner.X, corner.Y, corner.Z).Length());

        furthest.ShouldBeInRange(least, most);
    }

    private static (ImpactParticles Impacts, FakePosedEntities Models) Presenter()
    {
        FakePosedEntities models = new();

        return (new ImpactParticles(models, new RecordingLogger()), models);
    }

    /// <summary>The quads a tracer line from a start draws a number of ticks after it fired, as the presenter must draw them.</summary>
    private static List<DetailSpriteVertex> LineQuads(DemoMoments played, Vector3 start, int ticksOld, int width = Width)
    {
        DiscreetLine line = DiscreetLines.Tracer(
            start, new Vector3(1000f, 0f, 64f), DiscreetLines.TracerSpeed, SeededDraw.For(SeededDraw.Of(0, 0, salt: 3))).ShouldNotBeNull();
        (float fx, float fy, float fz) = AngleVectors.Forward(Camera.Angles.Pitch, Camera.Angles.Yaw);
        List<DetailSpriteVertex> quads = [];

        DiscreetLines.Draw(
            line,
            (ticksOld + 1) * played.IntervalPerTick,
            new Vector3(Camera.Origin.X, Camera.Origin.Y, Camera.Origin.Z),
            new Vector3(fx, fy, fz),
            width * 0.5f,
            quads);

        quads.ShouldNotBeEmpty("the control: a line this old is on screen");

        return quads;
    }

    private static List<DetailSpriteVertex> Quads(IReadOnlyList<ParticleBatch> batches) => [.. batches.SelectMany(static batch => batch.Corners)];

    [Test]
    public void WithOver_ATracerDispatchOnItsOwnTick_DrawsItsLineOneTickOldFromItsStart()
    {
        DemoMoments played = Timeline(TracerDispatch(100));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        impacts.StepOver(Frame(played, fired), map.Data());

        Quads(impacts.WithOver([], Frame(played, fired), map.Data())).ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), 0));
    }

    [Test]
    public void WithOver_ATracerLineThreeTicksOn_HasFlownThreeTicksFurther()
    {
        DemoMoments played = Timeline(TracerDispatch(100));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        Quads(impacts.WithOver([], Frame(played, fired + 3), map.Data())).ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), 3));
    }

    [Test]
    public void WithOver_ATracerLine_IsAsWideAsTheViewportMakesIt()
    {
        DemoMoments played = Timeline(TracerDispatch(100));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        // Sixty-four pixels across: the line is under half a pixel wide at this depth, and is drawn half a pixel wide.
        List<DetailSpriteVertex> narrow = Quads(impacts.WithOver([], Frame(played, fired, width: 64), map.Data()));

        narrow.ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), 0, width: 64));
        narrow.ShouldNotBe(LineQuads(played, new Vector3(0f, 0f, 64f), 0), "the control: half the screen's width is in the line's width");
    }

    [Test]
    public void WithOver_ATracerFromAnAttachment_WaitsForItsEntityThenStartsAtTheBarrelAndStaysThere()
    {
        DemoMoments played = Timeline(TracerDispatch(100, flags: 2));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, FakePosedEntities models) = Presenter();
        Map map = new();

        impacts.WithOver([], Frame(played, fired), map.Data()).ShouldBeEmpty("TRACER_FLAG_USEATTACHMENT and nobody posed: asked again next frame");

        models.Numbered[(Gun, 1)] = Content.Assets.ParticleControlPoint.Unoriented(new Vector3(0f, 40f, 64f));
        Quads(impacts.WithOver([], Frame(played, fired), map.Data())).ShouldBe(LineQuads(played, new Vector3(0f, 40f, 64f), 0));

        // The gun turns; the line flies the path it was given.
        models.Numbered[(Gun, 1)] = Content.Assets.ParticleControlPoint.Unoriented(new Vector3(0f, -90f, 64f));
        Quads(impacts.WithOver([], Frame(played, fired + 1), map.Data())).ShouldBe(LineQuads(played, new Vector3(0f, 40f, 64f), 1));
    }

    [Test]
    public void WithOver_ATracerFromAnAttachmentItsPosedEntityLacks_StartsAtTheDispatchsOwnStart()
    {
        DemoMoments played = Timeline(TracerDispatch(100, flags: 2));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, FakePosedEntities models) = Presenter();
        Map map = new();

        models.Posed.Add(Gun);

        Quads(impacts.WithOver([], Frame(played, fired), map.Data())).ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), 0));
    }

    [Test]
    public void WithOver_ATracerPastItsWindow_IsNotDrawn()
    {
        DemoMoments played = Timeline(TracerDispatch(100, length: 60000f));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        Map map = new();

        // A line 60,000 units long is still in flight at 121 ticks; only the window stops it.
        Presenter().Impacts.WithOver([], Frame(played, fired + 120), map.Data()).ShouldNotBeEmpty();
        Presenter().Impacts.WithOver([], Frame(played, fired + 121), map.Data()).ShouldBeEmpty();
    }

    [Test]
    public void WithOver_WithNoParticleMaterials_HandsBackTheBatchesItWasGiven()
    {
        DemoMoments played = Timeline(TracerDispatch(100));
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();
        ParticleBatch[] given = [new([], default)];

        impacts.WithOver(given, Frame(played, Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick), map.Data(materials: false)).ShouldBeSameAs(given);
    }

    [Test]
    public void WithOver_WithNothingRunning_HandsBackTheBatchesItWasGiven()
    {
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();
        ParticleBatch[] given = [new([], default)];

        impacts.WithOver(given, Frame(Timeline(), 100), map.Data()).ShouldBeSameAs(given);
    }

    [Test]
    public void WithOver_AfterTheBatchesItWasGiven_AddsItsOwn()
    {
        DemoMoments played = Timeline(TracerDispatch(100));
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();
        ParticleBatch given = new([new DetailSpriteVertex(9f, 9f, 9f, 0f, 0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f)], default);

        IReadOnlyList<ParticleBatch> all = impacts.WithOver([given], Frame(played, Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick), map.Data());

        all.Count.ShouldBe(2);
        all[0].ShouldBe(given, "drawn first, as it was built first");
    }

    /// <remarks>
    /// **The impact batches are rebuilt every frame and must cost no garbage doing it** (B599): the quads went in through
    /// `AddRange([…])`, an array and a wrapper per quad, beside a list, an array and a closure per frame. Both spark kinds
    /// and a tracer line are running, so every quad builder is on the path. Warmed once (first-use lists and the JIT),
    /// then built again for the same frame, which must hand back the same quads and allocate nothing. The render log has
    /// Debug off, as the viewer runs: the per-batch Debug line formats a string by design.
    /// </remarks>
    [Test]
    public void WithOver_SparksAndATracerBuiltAgain_AllocatesNothingAndDrawsTheSame()
    {
        // A camera in play, so the views' `DrawEffects` count is read on the path too (B736).
        DemoMoments played = WithCamera(Spark(100), Spark(100, metal: true), TracerDispatch(100));
        int tick = Hosted.Fired(played).ShouldNotBeNull().Sparks.All[0].Tick + 3;
        FakePosedEntities models = new();
        ImpactParticles impacts = new(models, NullLogger.Instance);
        Map map = new();
        ParticleBatch given = new([new DetailSpriteVertex(9f, 9f, 9f, 0f, 0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f)], default);
        IReadOnlyList<ParticleBatch> batches = [given];

        impacts.StepOver(Frame(played, tick), map.Data());
        ImpactMap? data = map.Data();
        ImpactFrame frame = Frame(played, tick);
        List<DetailSpriteVertex> first = Quads(impacts.WithOver(batches, frame, data));

        long before = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<ParticleBatch> again = impacts.WithOver(batches, frame, data);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        first.Count.ShouldBeGreaterThan(6 * 3, "the control: sparks of both kinds and the tracer are on screen");
        again[0].ShouldBe(given);
        Quads(again).ShouldBe(first);
        bytes.ShouldBe(0L);
    }

    /// <remarks>
    /// **Every view draws the emitters it collates, and only `ViewDrawScene`'s views the client-side quads** (B734): a metal
    /// spark's trail emitter, its box fixed at ±32 about the hit (`fx_sparks.cpp:640-644`), listed by a water view and a
    /// monitor at leaf 0's place in each — 1 and 2 — and by no leaf of the main view's. The main view hands only its quad;
    /// the water view the placed emitter and no quad; the monitor both.
    /// </remarks>
    [Test]
    public void WithOver_AMetalSparkEachSubViewLists_IsPlacedInEachAndItsQuadDrawnWhereDrawEffectsRuns()
    {
        DemoMoments played = Timeline(Spark(100, metal: true));
        int tick = Hosted.Fired(played).ShouldNotBeNull().Sparks.All[0].Tick + 1;
        FreeCamera eye = new() { Origin = (10f, 20f, 300f), Angles = (89f, 0f, 0f) };
        ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = eye.Basis();
        FakePosedEntities models = new()
        {
            WorldView = new Tf2DemoSalvage.Scene.CollationView(
                default,
                new RenderableViews(
                    [], null, default,
                    [new RenderableView([5, 0], default, eye.Origin, r, u, f, eye, 1, 1024f)],
                    Monitors: [new MonitorRenderableView(new RenderableView([6, 7, 0], default, eye.Origin, r, u, f, eye, 2, 1024f), 0)]),
                null),
        };
        ImpactParticles impacts = new(models, NullLogger.Instance);
        Map map = new();

        impacts.StepOver(Frame(played, tick), map.Data());
        IReadOnlyList<ParticleBatch> main = impacts.WithOver([], Frame(played, tick), map.Data());

        main.ShouldNotBeEmpty();
        main.ShouldAllBe(batch => batch.Placement == null, "the main view lists no leaf of the emitter: its quad alone");
        impacts.WaterBuilt.ShouldHaveSingleItem().ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1);
        IReadOnlyList<ParticleBatch> monitor = impacts.MonitorsBuilt.ShouldHaveSingleItem();
        monitor.Single(batch => batch.Placement is not null).Placement!.Value.Place.ShouldBe(2);
        monitor.ShouldContain(batch => batch.Placement == null, "the monitor runs DrawEffects: its quad");
    }

    /// <remarks>
    /// **A frame that builds no view hands no sub-view the last frame's** (B734 review): the presenter joins the sky's, water
    /// views' and monitors' impact batches every frame, so a frame whose map has no particle materials must leave all three
    /// empty, or the previous frame's emitters draw frozen in them.
    /// </remarks>
    [Test]
    public void WithOver_AFrameWithNoMaterialsAfterOneWithSubViews_LeavesEverySubViewEmpty()
    {
        DemoMoments played = Timeline(Spark(100, metal: true));
        int tick = Hosted.Fired(played).ShouldNotBeNull().Sparks.All[0].Tick + 1;
        FreeCamera eye = new() { Origin = (10f, 20f, 300f), Angles = (89f, 0f, 0f) };
        ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = eye.Basis();
        FakePosedEntities models = new()
        {
            WorldView = new Tf2DemoSalvage.Scene.CollationView(
                default,
                new RenderableViews(
                    [], null, default,
                    [new RenderableView([5, 0], default, eye.Origin, r, u, f, eye, 1, 1024f)],
                    Monitors: [new MonitorRenderableView(new RenderableView([6, 7, 0], default, eye.Origin, r, u, f, eye, 2, 1024f), 0)]),
                null),
        };
        ImpactParticles impacts = new(models, NullLogger.Instance);
        Map map = new();

        impacts.StepOver(Frame(played, tick), map.Data());
        impacts.WithOver([], Frame(played, tick), map.Data());
        impacts.WaterBuilt.ShouldNotBeEmpty("control: the first frame built the sub-views");

        impacts.WithOver([], Frame(played, tick), map.Data(materials: false));

        impacts.WaterBuilt.ShouldBeEmpty();
        impacts.MonitorsBuilt.ShouldBeEmpty();
    }

    private static SyntheticEffects.Effect Spark(int tick, bool metal = false) => metal
        ? Effect(tick, "CTEMetalSparks", ("m_vecPos", PropertyValue.FromVector(10f, 20f, 100f)), ("m_vecDir", PropertyValue.FromVector(0f, 0f, 1f)))
        : Effect(
            tick,
            "CTESparks",
            ("m_vecOrigin[0]", PropertyValue.FromFloat(10f)), ("m_vecOrigin[1]", PropertyValue.FromFloat(20f)),
            ("m_vecOrigin[2]", PropertyValue.FromFloat(100f)), ("m_nMagnitude", PropertyValue.FromInt(2)),
            ("m_nTrailLength", PropertyValue.FromInt(1)), ("m_vecDir", PropertyValue.FromVector(0f, 0f, 1f)));

    /// <summary>The quads one spark's effect draws at a tick, built beside the presenter with its seed.</summary>
    private static List<DetailSpriteVertex> SparkQuads(DemoMoments played, int tick, bool metal, int views = 1)
    {
        SceneSpark spark = Hosted.Fired(played).ShouldNotBeNull().Sparks.All.ShouldHaveSingleItem();
        Vector3 at = new(10f, 20f, 100f);
        ImpactEffectRunner twin = new();

        twin.Advance(
            [(0, spark.Tick, SeededDraw.Of(0, 0, salt: 4))],
            tick,
            played.IntervalPerTick,
            (_, random) => metal
                ? ImpactEffects.MetalSparks(at, Vector3.UnitZ, random)
                : ImpactEffects.Sparks(at, 2, 1, Vector3.UnitZ, Trace, random),
            Trace,
            _ => views);

        (float fx, float fy, float fz) = AngleVectors.Forward(Camera.Angles.Pitch, Camera.Angles.Yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(Camera.Angles.Pitch, Camera.Angles.Yaw, Camera.Angles.Roll);
        (float ux, float uy, float uz) = AngleVectors.Up(Camera.Angles.Pitch, Camera.Angles.Yaw, Camera.Angles.Roll);
        Dictionary<string, List<DetailSpriteVertex>> corners = new(StringComparer.OrdinalIgnoreCase);

        twin.Build(
            new Vector3(Camera.Origin.X, Camera.Origin.Y, Camera.Origin.Z),
            new Vector3(fx, fy, fz),
            new Vector3(rx, ry, rz),
            new Vector3(ux, uy, uz),
            corners);

        List<DetailSpriteVertex> quads = [.. corners.Values.SelectMany(static list => list)];

        quads.ShouldNotBeEmpty("the control: the effect is on screen at this tick");

        return quads;
    }

    [TestCase(false, TestName = "StepOver_AnElectricSpark_RunsSparksWithItsMagnitudeAndTrailFromItsIndexsSeed")]
    [TestCase(true, TestName = "StepOver_AMetalSpark_RunsMetalSparksFromItsIndexsSeed")]
    public void StepOver_ASparkTempEntity_RunsItsEffectAndDrawsItsQuads(bool metal)
    {
        DemoMoments played = Timeline(Spark(100, metal));
        int tick = Hosted.Fired(played).ShouldNotBeNull().Sparks.All[0].Tick + 3;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        impacts.StepOver(Frame(played, tick), map.Data());

        impacts.Running.ShouldBe((0, 1));
        Quads(impacts.WithOver([], Frame(played, tick), map.Data())).ShouldBe(SparkQuads(played, tick, metal));
    }

    /// <summary>
    /// A map's `env_explosion` through a frame's own path (B1074): its fireball in front of the camera on the tick after, its smoke in the map's
    /// light (black where there is none), and all of it gone four seconds later.
    /// </summary>
    [Test]
    public void StepOver_AMapsExplosion_BurnsInTheMapsLightAndGoes()
    {
        DemoMoments played = Timeline(
            Effect(
                100,
                "CTEExplosion",
                ("m_vecOrigin[0]", PropertyValue.FromFloat(500f)),
                ("m_vecOrigin[2]", PropertyValue.FromFloat(64f)),
                ("m_nMagnitude", PropertyValue.FromInt(50)),
                ("m_fScale", PropertyValue.FromFloat(1f))),

            // Only so the demo is this long.
            Effect(600, "CTETFBlood"));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Blasts.All.ShouldHaveSingleItem().Tick;
        ImpactMap dark = new Map().Data();
        ImpactMap bright = dark with { Lighting = Bright() };

        List<DetailSpriteVertex> At(int tick, ImpactMap map)
        {
            (ImpactParticles impacts, _) = Presenter();
            impacts.StepOver(Frame(played, tick), map);
            return Quads(impacts.WithOver([], Frame(played, tick), map));
        }

        At(fired - 1, bright).ShouldBeEmpty();
        List<DetailSpriteVertex> burning = At(fired + 1, bright);
        (burning.Count / 6).ShouldBeGreaterThan(4 + 8 + 32 + 16 + 32);
        burning.Average(static corner => corner.X).ShouldBe(500f, 60f);

        static int Black(List<DetailSpriteVertex> drawn) => drawn.Count(static corner => corner.Red <= 0f) / 6;
        Black(burning).ShouldBe(0);
        Black(At(fired + 1, dark)).ShouldBe(4 + 8 + 32);
        At(fired + 270, bright).ShouldBeEmpty();
    }

    /// <summary>
    /// What the server saw fall into water (`SplashCallback`, `fx_water.cpp:415`; B1074): sixteen drops and eight gouts, and no ring where the map has no
    /// water; in slime they are a particle system and not these, and a `waterripple` is a ring alone.
    /// </summary>
    [TestCase(2, 0, 24)]
    [TestCase(2, 1, 0)]
    [TestCase(3, 0, 0)]
    public void StepOver_ASplashTheServerSent_ThrowsUpItsDropsAndGouts(int effect, int flags, int quads)
    {
        DemoMoments played = Timeline(Effect(
            100,
            "CTEEffectDispatch",
            ("m_iEffectName", PropertyValue.FromInt(effect)),
            ("m_vOrigin[0]", PropertyValue.FromFloat(500f)),
            ("m_vOrigin[2]", PropertyValue.FromFloat(64f)),
            ("m_fFlags", PropertyValue.FromInt(flags)),
            ("m_flScale", PropertyValue.FromFloat(8f))));
        int tick = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick + 2;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        impacts.StepOver(Frame(played, tick), map.Data());

        impacts.RunningSplashes.ShouldBe(1, "heard as one, whatever it makes");
        Quads(impacts.WithOver([], Frame(played, tick), map.Data())).Count.ShouldBe(quads * 6);
    }

    /// <summary>
    /// A corpse that dissolves throws off its sparks and glows in each frame it is drawn (`C_EntityDissolve::DrawModel`, B1303), here half a second in: the
    /// glows of the last tenth of a second and the sparks of the last half to one, as its host kept them.
    /// </summary>
    [Test]
    public void StepOver_ACorpseThatDissolves_ThrowsOffWhatItsHostDrew()
    {
        byte[] demo = Scene.Tests.LoosePropFixture.DemoOfADeath(60f, 0f, gib: false, [("m_iDamageCustom", SceneRagdoll.PlasmaDamage)]);
        ClientPhysicsLevel level = Scene.Tests.LoosePropFixture.World(Scene.Tests.LoosePropFixture.Silent()) with { Corpses = Scene.Tests.LoosePropFixture.JointedBodies() };
        DemoMoments played = Hosted.On(demo, new DemoPlayback(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) }, 0.25));
        const int Halfway = Scene.Tests.LoosePropFixture.Death + 34;

        for (int tick = Scene.Tests.LoosePropFixture.Death - 2; tick <= Halfway; tick++)
        {
            played.Run(tick, playing: true);
            played.Playback.Render(ViewGates.Drawn);
        }

        (ImpactParticles impacts, _) = Presenter();
        Map map = new();
        ImpactFrame frame = Frame(played, Halfway) with { Host = played.Host, Effects = played.Host!.Effects };
        impacts.StepOver(frame, map.Data());

        impacts.RunningDissolves.ShouldBe(35);
        Quads(impacts.WithOver([], frame, map.Data())).Count.ShouldBeGreaterThan(35 * 6, "three boxes, two tries each, two in three");
    }

    [TestCase(660, 1, TestName = "StepOver_ASparkTenSecondsOld_IsStillOffered")]
    [TestCase(661, 0, TestName = "StepOver_ASparkPastItsWindow_IsNotOffered")]
    public void StepOver_AroundASparksWindow_OffersItForTenSeconds(int after, int expected)
    {
        DemoMoments played = Timeline(Spark(100));
        (ImpactParticles impacts, _) = Presenter();

        impacts.StepOver(Frame(played, Hosted.Fired(played).ShouldNotBeNull().Sparks.All[0].Tick + after), new Map().Data());

        impacts.Running.Sparks.ShouldBe(expected);
    }

    /// <summary>A bullet along +x, two hundred units to the side of the victim unless a test puts it on him.</summary>
    private static ShotImpact Bullet(int tick, int texinfo = 0, float y = 200f) =>
        new(0, 0, tick, Shooter, Red, (0f, y, 40f), (500f, y, 40f), (1000f, y, 40f), texinfo, Normal: (-1f, 0f, 0f));

    /// <summary>
    /// What a bullet fired at tick 100 has on screen two ticks on. The runner's count is no reading of this: it counts a
    /// bullet whose effect was refused as well as one that runs.
    /// </summary>
    private static List<DetailSpriteVertex> DrawnTwoTicksOn(
        ImpactParticles impacts, ShotImpact bullet, DemoMoments? played = null, bool drawMonitors = true, bool metal = false)
    {
        played ??= Timeline();
        Map map = new();

        // From its own tick, which is when a player in its path is judged.
        for (int tick = 100; tick <= 102; tick++)
        {
            impacts.StepOver(Frame(played, tick, drawMonitors: drawMonitors), map.Data([bullet], metal: metal));
        }

        return Quads(impacts.WithOver([], Frame(played, 102, drawMonitors: drawMonitors), map.Data([bullet], metal: metal)));
    }

    [Test]
    public void StepOver_ABulletTheWorldStopped_RunsItsImpactEffect()
    {
        (ImpactParticles impacts, _) = Presenter();

        DrawnTwoTicksOn(impacts, Bullet(100)).ShouldNotBeEmpty("concrete: PerformCustomEffects' dust and flecks");
        impacts.Running.ShouldBe((1, 0));
    }

    [Test]
    public void StepOver_ABulletAPlayerStopped_HasNoImpactEffectOnTheWorldBehindHim()
    {
        (ImpactParticles impacts, _) = Presenter();

        DrawnTwoTicksOn(impacts, Bullet(100, y: 0f) with { Struck = Victim }).ShouldBeEmpty("only where Impact returned true: a bullet with a decal on the world");
    }

    /// <remarks>B1061: `Impact` marks the wall and answers false (`fx_impact.cpp:181-184`), and `PerformCustomEffects` is asked only on true.</remarks>
    [Test]
    public void StepOver_ABulletThatWentThroughACorpse_HasNoImpactEffect()
    {
        (ImpactParticles impacts, _) = Presenter();

        DrawnTwoTicksOn(impacts, Bullet(100) with { MetRagdoll = true }).ShouldBeEmpty();
    }

    [Test]
    public void StepOver_ABulletIntoWater_HasNoImpactEffect()
    {
        (ImpactParticles impacts, _) = Presenter();

        DrawnTwoTicksOn(impacts, Bullet(100) with { WaterEntry = (250f, 200f, 40f) }).ShouldBeEmpty();
    }

    [Test]
    public void StepOver_ABulletIntoASurfaceThatTakesNoDecal_HasNoImpactEffect()
    {
        (ImpactParticles impacts, _) = Presenter();

        // Metal, whose decal has no material here; its sparks would draw were they asked for.
        DrawnTwoTicksOn(impacts, Bullet(100, texinfo: 1)).ShouldBeEmpty("no decal, so Impact returned false");
    }

    [TestCase(200, 1, TestName = "StepOver_AnImpactTwoHundredTicksOld_IsStillOffered")]
    [TestCase(201, 0, TestName = "StepOver_AnImpactPastItsWindow_IsNotOffered")]
    public void StepOver_AroundAnImpactsWindow_OffersItForTwoHundredTicks(int after, int expected)
    {
        (ImpactParticles impacts, _) = Presenter();

        impacts.StepOver(Frame(Timeline(), 100 + after), new Map().Data([Bullet(100)]));

        impacts.Running.Impacts.ShouldBe(expected);
    }

    /// <remarks>
    /// **Each view that runs `DrawEffects` steps a client-side effect once** (B736): `ViewDrawScene` ends with it
    /// (`viewrender.cpp:1462-1463`), the main view and every camera `DrawMonitors` walks run `ViewDrawScene` (`:3224`,
    /// `:3240-3293`), and `CFXDiscreetLine::Draw` runs `Update( frametime )` first (`fx_discreetline.cpp:64-72`). One camera
    /// in play: three ticks on, the line is two steps a tick old over its four ticks. `cl_drawmonitors 0` runs no monitor.
    /// </remarks>
    [TestCase(true, 7, TestName = "WithOver_ATracerWhileACameraIsInPlay_HasFlownTwoStepsATick")]
    [TestCase(false, 3, TestName = "WithOver_ATracerWhileACameraIsInPlayWithMonitorsOff_HasFlownOneStepATick")]
    public void WithOver_ATracerWhileACameraIsInPlay_HasFlownOneStepAView(bool drawMonitors, int ticksOld)
    {
        DemoMoments played = WithCamera(TracerDispatch(100));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        Hosted.Host(played).ShouldNotBeNull().PointCameras.At(fired).Count.ShouldBe(1, "the control: the camera is in play");
        Quads(impacts.WithOver([], Frame(played, fired + 3, drawMonitors: drawMonitors), map.Data()))
            .ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), ticksOld));
    }

    /// <remarks>Two cameras in play: three views run `DrawEffects`, so four ticks are twelve steps (B736).</remarks>
    [Test]
    public void WithOver_ATracerWhileTwoCamerasAreInPlay_HasFlownThreeStepsATick()
    {
        DemoMoments played = Timeline([PointCamera(40), PointCamera(41)], [], TracerDispatch(100));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, _) = Presenter();

        Hosted.Host(played).ShouldNotBeNull().PointCameras.At(fired).Count.ShouldBe(2, "the control: both cameras are in play");
        Quads(impacts.WithOver([], Frame(played, fired + 3), new Map().Data()))
            .ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), 11));
    }

    /// <remarks>
    /// **Each tick counts the views of its own moment** (B736): the camera turns on two ticks after the line fires, so of
    /// its five ticks two are one step and three are two — eight, where the camera throughout would be ten.
    /// </remarks>
    [Test]
    public void WithOver_ATracerWhenACameraTurnsOnMidFlight_CountsEachTicksOwnViews()
    {
        DemoMoments probe = Timeline(TracerDispatch(100));
        int fired = Hosted.Fired(probe).ShouldNotBeNull().Dispatches.All[0].Tick;
        DemoMoments played = Timeline(
            [PointCamera(40, active: false)],
            [new SyntheticEffects.Change(fired + 2, 40, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_bActive"] = PropertyValue.FromInt(1) })],
            TracerDispatch(100));
        (ImpactParticles impacts, _) = Presenter();

        Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick.ShouldBe(fired);
        Hosted.Host(played).ShouldNotBeNull().PointCameras.At(fired + 1).ShouldBeEmpty("the control: off before");
        Hosted.Host(played).ShouldNotBeNull().PointCameras.At(fired + 2).Count.ShouldBe(1, "the control: on from its packet");
        Quads(impacts.WithOver([], Frame(played, fired + 4), new Map().Data()))
            .ShouldBe(LineQuads(played, new Vector3(0f, 0f, 64f), 7));
    }

    /// <remarks>A spark's glow, a `CFXQuad`, steps once a view as the tracer's line does (B736); its trail, once a tick.</remarks>
    [TestCase(true, 2, TestName = "StepOver_AMetalSparkWhileACameraIsInPlay_AgesItsGlowTwiceATick")]
    [TestCase(false, 1, TestName = "StepOver_AMetalSparkWhileACameraIsInPlayWithMonitorsOff_AgesItsGlowOnceATick")]
    public void StepOver_AMetalSparkWhileACameraIsInPlay_AgesItsGlowOnceAView(bool drawMonitors, int views)
    {
        DemoMoments played = WithCamera(Spark(100, metal: true));
        int tick = Hosted.Fired(played).ShouldNotBeNull().Sparks.All[0].Tick + 3;
        (ImpactParticles impacts, _) = Presenter();
        Map map = new();

        impacts.StepOver(Frame(played, tick, drawMonitors: drawMonitors), map.Data());

        SparkQuads(played, tick, metal: true, views: 2).ShouldNotBe(
            SparkQuads(played, tick, metal: true), "the control: the glow's age is in its quads");
        Quads(impacts.WithOver([], Frame(played, tick, drawMonitors: drawMonitors), map.Data()))
            .ShouldBe(SparkQuads(played, tick, metal: true, views));
    }

    /// <remarks>A bullet's metal spark on the world steps its glow once a view too (B736); with monitors off, as with no camera.</remarks>
    [Test]
    public void StepOver_ABulletIntoMetalWhileACameraIsInPlay_AgesItsGlowOnceAView()
    {
        List<DetailSpriteVertex> alone = DrawnTwoTicksOn(Presenter().Impacts, Bullet(100, texinfo: 1), metal: true);

        alone.ShouldNotBeEmpty("the control: metal throws its sparks and glow here");
        DrawnTwoTicksOn(Presenter().Impacts, Bullet(100, texinfo: 1), WithCamera(), drawMonitors: false, metal: true).ShouldBe(alone);
        DrawnTwoTicksOn(Presenter().Impacts, Bullet(100, texinfo: 1), WithCamera(), metal: true).ShouldNotBe(alone);
    }

    [Test]
    public void ClearMap_WithEffectsRunning_ForgetsThemAndTheTracerLines()
    {
        DemoMoments played = Timeline(TracerDispatch(100, flags: 2), Spark(100));
        int fired = Hosted.Fired(played).ShouldNotBeNull().Dispatches.All[0].Tick;
        (ImpactParticles impacts, FakePosedEntities models) = Presenter();
        Map map = new();

        models.Numbered[(Gun, 1)] = Content.Assets.ParticleControlPoint.Unoriented(new Vector3(0f, 40f, 64f));
        impacts.StepOver(Frame(played, fired), map.Data([Bullet(fired)]));
        impacts.WithOver([], Frame(played, fired), map.Data());
        impacts.Running.ShouldBe((1, 1));

        impacts.ClearMap();

        impacts.Running.ShouldBe((0, 0));

        // The line's start was fixed at the barrel; forgotten, it is read again where the barrel is now.
        models.Numbered[(Gun, 1)] = Content.Assets.ParticleControlPoint.Unoriented(new Vector3(0f, -90f, 64f));
        Quads(impacts.WithOver([], Frame(played, fired), map.Data())).ShouldBe(LineQuads(played, new Vector3(0f, -90f, 64f), 0));
    }
}
