using System;
using System.Buffers.Binary;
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

    /// <summary>Halfway of 150 at 50 a second, and at 62.5 under `TF_COND_SNIPERCHARGE_RAGE_BUFF`: 0.55 of the outer's 6.</summary>
    [TestCase(1.5f, false)]
    [TestCase(1.2f, true)]
    public void Draw_WithNoRifleHalfwayCharged_IsHalfwayFromATenth(float seconds, bool rage)
    {
        DemoHost host = Host(Red, chargeStart: Host(Red).CurTime - seconds);

        host.Entities!.Get(Sniper)!.Conditions = new PlayerConditions(0, rage ? 1 << (PlayerConditions.SniperChargeRageBuff - 32) : 0, 0, 0, 0);

        Across(Drawn(host, AtHisEyes, own: null)[1]).Wide.ShouldBe(3.3f, 0.01f);
    }

    /// <summary>A sniper the server stopped sending: the dot is where the server put it, at size 6 (`:1575-1579`).</summary>
    [Test]
    public void Draw_AnOwnerGoneDormant_IsAtItsOwnPlace()
    {
        ParticleBatch outer = Drawn(Host(Red, ownerLeaves: true), AtHisEyes with { Origin = new Vector3(0f, 60f, 70f) }, own: null)[0];

        outer.Corners[0].X.ShouldBe(50f, 0.01f);
        (outer.Corners.Average(static corner => corner.Y), outer.Corners.Average(static corner => corner.Z)).ShouldBe((60f, 70f));
        Across(outer).ShouldBe((6f, 6f));
    }

    /// <summary>`MASK_SHOT` holds `CONTENTS_DEBRIS`, so what a bullet passes stops his line: its hitbox, 10 before it at 200.</summary>
    [Test]
    public void Draw_DebrisInTheWay_IsOnIt() =>
        Drawn(Host(Red, debris: true), AtHisEyes, own: null)[0].Corners[0].X.ShouldBe(186f, 0.01f);

    /// <summary>`MASK_SHOT` holds no `CONTENTS_GRATE`: a grate from 200 on lets the line by to the man at 290, where a solid wall stops it.</summary>
    [TestCase(0x8, 286f)]
    [TestCase(0x1, 196f)]
    public void Draw_AWallInTheWay_IsOnItUnlessItIsAGrate(int contents, float lands) =>
        Drawn(Host(Red, wall: contents), AtHisEyes, own: null)[0].Corners[0].X.ShouldBe(lands, 0.1f);

    /// <summary>A world of one brush, everything from x 200 on.</summary>
    internal static BspLeafTree Wall(int contents)
    {
        byte[] plane = new byte[20], node = new byte[32], leaves = new byte[64], leafBrushes = new byte[2], brushes = new byte[12], brushSides = new byte[8];

        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(0), -1f);
        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(12), -200f);
        BinaryPrimitives.WriteInt32LittleEndian(plane.AsSpan(16), 3);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(4), -1);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(8), -2);
        BinaryPrimitives.WriteUInt16LittleEndian(leaves.AsSpan(32 + 26), 1);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(8), contents);

        return BspLeafTree.FromCollisionLumps(node, plane, leaves, leafBrushes, brushes, brushSides);
    }

    /// <summary>`DrawSprite`'s corners (`beamdraw.cpp:162-187`): from behind his eyes, +Y is left, and the texture's top is up.</summary>
    [Test]
    public void Draw_ItsCorners_HoldTheTextureUpright()
    {
        foreach (DetailSpriteVertex corner in Drawn(Host(Red), AtHisEyes, own: null)[0].Corners)
        {
            (corner.U, corner.V).ShouldBe((corner.Y > 0f ? 0f : 1f, corner.Z > 40f ? 0f : 1f));
        }
    }

    /// <summary>`GetOwnerEntity()` none, or a player since replaced in his slot, or `EF_NODRAW`: not drawn. It is culled by its entity's box, 4 round the place the server gave.</summary>
    [Test]
    public void Draw_NotToBeSeen_IsNot()
    {
        Drawn(Host(Red, owner: (1 << 21) - 1), AtHisEyes, own: null).ShouldBeEmpty();
        Drawn(Host(Red, owner: Sniper | (9 << 11)), AtHisEyes, own: null).ShouldBeEmpty("a serial not his");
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

    /// <summary>`ShouldDraw`'s `CAM_IsThirdPerson()` (`:1671-1673`): while the recorder's taunt has his camera out he sees no sniper's dot (B1042).</summary>
    [TestCase(1 << PlayerConditions.Taunting, 0)]
    [TestCase(0, 2)]
    public void Draw_WhileTheRecordersCameraIsOut_IsNothing(int conditions, int drawn) =>
        Drawn(Host(Red, conditions: conditions, pointOfView: true), AtHisEyes, own: null).Count.ShouldBe(drawn);

    /// <summary>
    /// A wrangled sentry's laser (`c_obj_sentrygun.cpp:412-440`, B1310) goes from its level's muzzle to the dot at (50, 60, 70), or to three quarters of the
    /// eyes of the man at 300 it aims itself at. His box, 24 before him, stops it and the other team's building does; its own team's building and debris do not;
    /// and it goes past a man of its team, one disguised as such, and one cloaked (`tf_player_shared.cpp:14540-14560`).
    /// </summary>
    [TestCase(1, false, null, 0, Blue, 0, 50f)]
    [TestCase(2, false, null, 0, Blue, 0, 50f)]
    [TestCase(3, false, null, 0, Blue, 0, 50f)]
    [TestCase(0, false, null, 0, Blue, 0, null)]
    [TestCase(1, true, null, 0, Blue, 0, 276f)]
    [TestCase(1, true, Blue, 0, Blue, 0, 170f)]
    [TestCase(1, true, Red, 0, Blue, 0, 276f)]
    [TestCase(1, true, null, 0, Red, 0, 300f)]
    [TestCase(1, true, null, 1 << PlayerConditions.Stealthed, Blue, 0, 300f)]
    [TestCase(1, true, null, 1 << PlayerConditions.Disguised, Blue, Red, 300f)]
    [TestCase(1, true, null, 1 << PlayerConditions.Disguised, Blue, Blue, 276f)]
    public void EndsOf_AWrangledSentrysLine_StopsWhereItsTraceDoes(
        int level, bool aims, int? solidTeam, int manConditions, int manTeam, int disguiseTeam, float? ends)
    {
        DemoHost host = Host(Red, solidTeam: solidTeam, manConditions: manConditions, manTeam: manTeam, manDisguise: disguiseTeam);
        ClientEntityList entities = host.Entities!;
        List<string> asked = [];
        ClientEntity sentry = entities.Create(80);
        sentry.Builder = Sniper;
        sentry.Sentry = new ClientSentry { Sent = new SentrySent(true, 1, level, DotEntity, null) };
        sentry.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null)
        {
            LookupAttachment = name =>
            {
                asked.Add(name);
                return 2;
            },
            AttachmentCount = 2,
        };

        Vector3? end = SentryLaser.EndsOf(host).ShouldNotBeNull()(sentry, entities.Get(DotEntity)!, aims ? entities.Get(Man) : null);

        (end is { } at ? MathF.Round(at.X, 2) : (float?)null).ShouldBe(ends);
        asked.ShouldBe(level switch { 1 => ["muzzle"], 2 => ["muzzle_l"], 3 => ["rocket_l"], _ => [] });

        if (!aims && end is { } dot)
        {
            dot.ShouldBe(new Vector3(50f, 60f, 70f));
        }
    }

    /// <summary>A door of a team is passed over with the rest of it (`tf_player_shared.cpp:14544`), one of no team or of the other's is not; and there is no line before a map.</summary>
    [Test]
    public void OpposingDoors_OfATeam_AreTheOthers()
    {
        ClientEntityList list = new(static _ => false);
        (int Entity, int Team)[] teams = [(61, Red), (62, Blue), (63, 0)];
        SolidBrush[] doors = [.. teams.Select(door =>
        {
            list.Create(door.Entity).Team = door.Team;
            return new SolidBrush(0, Vector3.Zero, door.Entity);
        })];

        ClientShots.OpposingDoors(doors, list, Red).Select(static door => door.Entity).ShouldBe([62, 63]);
        SentryLaser.EndsOf(null).ShouldBeNull();
        SentryLaser.EndsOf(SyntheticEffects.Played(SyntheticEffects.Demo([], [], [], []), list: static () => new ClientEntityList(static _ => false))).ShouldBeNull();
    }

    /// <summary>
    /// A Short Circuit's line (`tf_weapon_mechanical_arm.cpp:389`, B1310), past who holds it: to the box of the man at 300, a building's first, or its end.
    /// </summary>
    [TestCase(null, 290f, 276f, true)]
    [TestCase(Blue, 290f, 170f, false)]
    [TestCase(null, 250f, 250f, false)]
    public void ShotLinesOf_AShortCircuitsLine_EndsAtWhatItMeets(int? solidTeam, float reach, float end, bool player)
    {
        DemoHost host = Host(Red, solidTeam: solidTeam);

        (Vector3 at, bool met) = ClientShots.ShotLinesOf(host).ShouldNotBeNull()(Sniper, new Vector3(0f, 0f, 40f), new Vector3(reach, 0f, 40f));

        (MathF.Round(at.X, 2), met).ShouldBe((end, player));
        ClientShots.ShotLinesOf(null).ShouldBeNull();
    }

    /// <summary>What a sentry aims at itself is its man's origin and three quarters of his class's eyes, by his size: a Sniper's 75 (:435).</summary>
    [Test]
    public void AimedAt_AMan_IsThreeQuartersOfHisEyes()
    {
        ClientEntityList list = new(static _ => false);
        ClientEntity man = list.Create(Man);
        (man.PlayerClass, man.ModelScale, man.Origin[2]) = (2, 2f, 10f);

        SentryLaser.AimedAt(list.Create(DotEntity), man).ShouldBe(new Vector3(0f, 0f, 10f + (75f * 2f * 0.75f)));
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

    /// <summary>The sniper's handle: his slot and his serial, which these demos make his slot's number.</summary>
    private const int Handle = Sniper | (Sniper << 11);

    private static DemoHost Host(
        int team, int conditions = 0, float chargeStart = 0f, int owner = Handle, int effects = 0, bool holdsRifle = false, bool ownerLeaves = false,
        bool debris = false, int wall = 0, bool pointOfView = false, int manConditions = 0, int? manTeam = null, int manDisguise = 0, int? solidTeam = null)
    {
        MapLevel level = new(null, null, null, new Dictionary<int, string>(), wall == 0 ? null : Wall(wall), null, null, [], [], [], [], null, new VertexNormals([], []));
        PropModels.ModelFrames body = new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-10f, -10f, 30f), new Vector3(10f, 10f, 50f), 0x40000000)]]);
        ShotWorld world = new(level, new HitscanTracers(static _ => null), []) { Bodies = new HostBodies(_ => body) };
        StubAppearance appearance = new();

        // `COLLISION_GROUP_DEBRIS`, or none.
        int group = debris ? 1 : 0;

        SyntheticEffects.Placed[] placed =
                [
                    Of(Sniper, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, team), ("m_vecViewOffset[2]", PropertyValue.FromFloat(40f)),
                        ("m_nPlayerCond", PropertyValue.FromInt(conditions))),
                    Of(Man, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(300f, 0f, 0f, manTeam ?? 5 - team), ("m_nPlayerCond", PropertyValue.FromInt(manConditions)),
                        ("m_nDisguiseTeam", PropertyValue.FromInt(manDisguise))),
                    Of(41, SyntheticEffects.ResourceClass, [], ("001", PropertyValue.FromInt(1)), ("002", PropertyValue.FromInt(1))),
                    Of(DotEntity, ClientSniperDot.ClassName, [], ("m_vecOrigin", PropertyValue.FromVector(50f, 60f, 70f)), ("m_iTeamNum", PropertyValue.FromInt(team)),
                        ("m_hOwnerEntity", PropertyValue.FromInt(owner)), ("m_fEffects", PropertyValue.FromInt(effects)),
                        ("m_flChargeStartTime", PropertyValue.FromFloat(chargeStart))),
                    Of(Rifle, SyntheticEffects.RifleClass, []),
                    .. debris || solidTeam is not null
                        ? new[]
                        {
                            Of(55, SyntheticEffects.SolidClass, [], ("m_nModelIndex", PropertyValue.FromInt(2)), ("m_vecOrigin", PropertyValue.FromVector(200f, 0f, 0f)),
                                ("m_vecMins", PropertyValue.FromVector(-30f, -30f, 0f)), ("m_vecMaxs", PropertyValue.FromVector(30f, 30f, 60f)),
                                ("m_nSolidType", PropertyValue.FromInt(2)), ("m_CollisionGroup", PropertyValue.FromInt(group)),
                                ("m_iTeamNum", PropertyValue.FromInt(solidTeam ?? 0))),
                        }
                        : [],
                ];
        SyntheticEffects.Change[] changes = ownerLeaves
            ? [new SyntheticEffects.Change(20, Sniper, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), EntityUpdateType.Leave)]
            : [];

        DemoHost host = SyntheticEffects.Played(
            pointOfView ? SyntheticEffects.PointOfViewDemo(placed, changes) : SyntheticEffects.Demo(placed, [], [], changes),
            list: () => new ClientEntityList(_ => false)
            {
                TempEntities = new ClientShots(() => world, () => appearance),

                // Attachment n of anything is n units before the sniper's eyes.
                AttachmentToWorld = static (_, _, number) => [1f, 0f, 0f, number, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 40f],
            });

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
