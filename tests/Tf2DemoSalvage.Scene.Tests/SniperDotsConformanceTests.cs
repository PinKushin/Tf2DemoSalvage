using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CSniperDot` (`tf_weapon_sniperrifle.cpp:1491-1719`), from the packet to its two quads (B989); the engine is quoted in <see cref="SniperDots"/>.</summary>
/// <remarks>
/// A sniper at the origin, his eyes 40 up, looks along +x through an empty map at a man at 300, whose one hitbox starts at 290. The server put the
/// dot's entity elsewhere, at (50, 60, 70), so nothing drawn there passes for a trace.
/// </remarks>
public sealed class SniperDotsConformanceTests
{
    private const int Sniper = 1, Man = 2, DotEntity = 50, Rifle = 60, Red = 2, Blue = 3;

    private static readonly BeamView AtHisEyes = new(new Vector3(0f, 0f, 40f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

    /// <summary>Size 6, 4 units short of what stops his line, over it the inner one at half for half a charge.</summary>
    [TestCase(Red, SniperDots.RedMaterial)]
    [TestCase(Blue, SniperDots.BlueMaterial)]
    public void Draw_AnotherPlayers_IsWhereHeAims(int team, string material)
    {
        DemoHost host = Host(team, holdsRifle: true);
        IReadOnlyList<ParticleBatch> drawn = Drawn(host, AtHisEyes, own: null, material);

        drawn.Count.ShouldBe(2);
        drawn[0].Corners.ShouldAllBe(static corner => Math.Abs(corner.X - 286f) < 0.01f);
        Across(drawn[0]).ShouldBe((6f, 6f), "the outer");
        Across(drawn[1]).ShouldBe((3f, 3f), "m_flChargedDamage 75 of 150");
        (drawn[0].Corners[0].Alpha, drawn[1].Corners[0].Alpha).ShouldBe((128f / 255f, 1f));
        drawn[0].Corners.Average(static corner => corner.Z).ShouldBe(40f, 0.01f);
    }

    /// <summary>His own is traced from the view, 384 at most, at size 2; aiming but not zoomed, the Classic's, 4 and growing past 200 units.</summary>
    [TestCase(0, 0f, 286f, 2f)]
    [TestCase(1, 0f, 286f, 5.72f)]
    [TestCase(1, 200f, 286f, 4f)]
    [TestCase(3, 0f, 286f, 2f)]
    [TestCase(0, -200f, 180f, 2f)]
    public void Draw_TheWatchersOwn_IsInHisView(int conditions, float eye, float lands, float across)
    {
        BeamView view = AtHisEyes with { Origin = new Vector3(eye, 0f, 40f) };
        ParticleBatch outer = Drawn(Host(Red, conditions: conditions), view, Sniper)[0];

        outer.Corners[0].X.ShouldBe(lands, 0.01f);
        Across(outer).Wide.ShouldBe(across, 0.01f);
    }

    /// <summary>With no sniper rifle in hand the charge is counted from `m_flChargeStartTime`, 3 seconds to full and never under a tenth.</summary>
    [TestCase(1000f, 0.6f)]
    [TestCase(-1000f, 6f)]
    public void Draw_WithNoRifle_ChargesByTheClock(float since, float inner) =>
        Across(Drawn(Host(Red, chargeStart: since), AtHisEyes, own: null)[1]).Wide.ShouldBe(inner, 0.01f);

    /// <summary>`GetOwnerEntity()` none, or `EF_NODRAW`: not drawn. It is culled by its entity's box, 4 round the place the server gave.</summary>
    [Test]
    public void Draw_NotToBeSeen_IsNot()
    {
        Drawn(Host(Red, owner: -1), AtHisEyes, own: null).ShouldBeEmpty();
        Drawn(Host(Red, effects: ClientEntity.NoDrawEffect), AtHisEyes, own: null).ShouldBeEmpty();

        SniperDots dots = new();
        DemoHost host = Host(Red);
        (Vector3 Min, Vector3 Max)? asked = null;

        dots.Place(host, () => DemoMoments.ShotsOf(host)?.LinesOf(host), own: null);
        dots.Draw(AtHisEyes, Sprites(SniperDots.RedMaterial), box =>
        {
            asked = box;

            return false;
        }).ShouldBeEmpty();
        asked.ShouldBe((new Vector3(46f, 56f, 66f), new Vector3(54f, 64f, 74f)));
    }

    private static (float Wide, float High) Across(ParticleBatch batch) => (
        MathF.Round(batch.Corners.Max(static corner => corner.Y) - batch.Corners.Min(static corner => corner.Y), 3),
        MathF.Round(batch.Corners.Max(static corner => corner.Z) - batch.Corners.Min(static corner => corner.Z), 3));

    private static IReadOnlyList<ParticleBatch> Drawn(DemoHost host, BeamView view, int? own, string material = SniperDots.RedMaterial)
    {
        SniperDots dots = new();

        dots.Place(host, () => DemoMoments.ShotsOf(host)?.LinesOf(host), own);

        return dots.Draw(view, Sprites(material));
    }

    /// <summary>The one material as shipped: `UnlitGeneric`, `$additive`, `$vertexalpha`.</summary>
    private static Dictionary<string, EngineSprite> Sprites(string material) => new(StringComparer.OrdinalIgnoreCase)
    {
        [material] = EngineSprite.Init(
            new MapTexture(4, 4, 4, 4, TextureImage.Rgba(new byte[64]), IsTransparent: false), [], SpriteBlend.Additive, SpriteOrientation.ParallelUpright,
            null, (1f, 1f, 1f, 1f), ignoresVertexColors: false, shader: "UnlitGeneric", vertexAlpha: true),
    };

    private static DemoHost Host(int team, int conditions = 0, float chargeStart = 0f, int owner = Sniper, int effects = 0, bool holdsRifle = false)
    {
        MapLevel empty = new(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));
        PropModels.ModelFrames body = new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-10f, -10f, 30f), new Vector3(10f, 10f, 50f), 0x40000000)]]);
        ShotWorld world = new(empty, new HitscanTracers(static _ => null), []) { Bodies = new HostBodies(_ => body) };
        StubAppearance appearance = new();

        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo(
                [
                    Of(Sniper, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, team), ("m_vecViewOffset[2]", PropertyValue.FromFloat(40f)),
                        ("m_nPlayerCond", PropertyValue.FromInt(conditions))),
                    Of(Man, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(300f, 0f, 0f, 5 - team)),
                    Of(41, SyntheticEffects.ResourceClass, [], ("001", PropertyValue.FromInt(1)), ("002", PropertyValue.FromInt(1))),
                    Of(DotEntity, ClientSniperDot.ClassName, [], ("m_vecOrigin", PropertyValue.FromVector(50f, 60f, 70f)), ("m_iTeamNum", PropertyValue.FromInt(team)),
                        ("m_hOwnerEntity", PropertyValue.FromInt(owner)), ("m_fEffects", PropertyValue.FromInt(effects)),
                        ("m_flChargeStartTime", PropertyValue.FromFloat(chargeStart))),
                    Of(Rifle, SyntheticEffects.RifleClass, []),
                ],
                [], [], []),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });

        if (holdsRifle)
        {
            ClientEntity rifle = host.Entities!.Get(Rifle)!;

            rifle.Weapon = rifle.Weapon with { ChargedDamage = 75f };
            host.Entities.Get(Sniper)!.ActiveWeapon = Rifle;
        }

        return host;
    }

    private static SyntheticEffects.Placed Of(
        int entity, string className, IEnumerable<KeyValuePair<string, PropertyValue>> values, params (string Name, PropertyValue Value)[] more) =>
        new(entity, className, new Dictionary<string, PropertyValue>(values.Concat(more.Select(static pair => KeyValuePair.Create(pair.Name, pair.Value))), StringComparer.Ordinal));
}
