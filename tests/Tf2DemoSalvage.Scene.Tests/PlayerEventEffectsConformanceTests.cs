using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What a player's animation events throw and leave on the ground (B963): `C_TFPlayer::FireEvent` (`c_tf_player.cpp:9064-9190`)
/// into `tf_fx_taunteffects.cpp`, and `CreateGibsFromList` (`props_shared.cpp:1298-1558`) for a guitar and a robot's panels.
/// </summary>
/// <remarks>
/// One player runs along +x, facing yaw 0, over a floor at a height of 0, his one looping sequence firing one event five times
/// a second. The tests read the frame an event is first acted on.
/// </remarks>
public sealed class PlayerEventEffectsConformanceTests
{
    private const int Player = 1;
    private const int Last = 100;
    private const float Interval = 0.015f;

    /// <summary>How far over the floor he stands: on it exactly, a trace starts in it.</summary>
    private const float Standing = 0.5f;

    private const int Snow = 91;
    private const string Hand = "cig_eject";

    /// <summary>A model whose one attachment is fifty units over its owner's origin.</summary>
    private static PropModels.ModelFrames Model() =>
        new(
            [[new PropVertex(0f, 0f, 0f, 0f, 0f, 3), new PropVertex(1f, 0f, 0f, 0f, 0f, 3), new PropVertex(0f, 1f, 0f, 0f, 0f, 3)]],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Attachments = [new StudioAttachment(Hand, 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 50f])],
        };

    private static byte[] Running(int team, float unitsPerTick, int condition = 0) => SyntheticPlayer.DemoOfGestures(
        Interval,
        team,
        SyntheticPlayer.ScoutClass,
        rules: null,
        alwaysLoser: false,
        [
            .. Enumerable.Range(1, Last).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, Standing, PlayerActivityState.OnGround)
            {
                X = 100f + (tick * unitsPerTick),
                CustomModel = "models/runner.mdl",
                UsesClassAnimations = true,
                PlayerCond = condition,
                PlayerResource = true,
                RecorderSlot = 5,
            }),
        ]);

    /// <summary>Plays until <paramref name="done"/>, or the end.</summary>
    private static DemoHost Played(
        byte[] demo, int fires, string options, Func<DemoHost, bool> done, IClientFrameStep? thrown = null, IClientFrameStep? decals = null)
    {
        ModelFacts facts = new([], StaticProp: false, SequenceLoops: static _ => true)
        {
            SequenceCount = 2,
            SequenceLooping = static _ => true,
            SequenceCycleRate = static (_, _) => 5f,
            SelectWeightedSequence = static (_, _, _) => 1,
            SequenceActivity = static sequence => sequence == 1 ? "ACT_MP_RUN" : string.Empty,
            SequenceEvents = sequence => sequence == 1
                ? [new StudioEvent(0.5f, fires, StudioEvent.NewSystemType | StudioEvent.ClientType, options)]
                : [],
        };
        DemoHost host = new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(static _ => false, _ => facts) { ClientTempModels = thrown, ClientDecals = decals });

        while (!host.Stopped && host.PlaybackTick < Last && !done(host))
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
        }

        return host;
    }

    private static ClientShells Thrower() => new(static () => new ShellWorld(
        Floor(), new HostBodies(static _ => Model()), new WeaponModels(static _ => null, NullLogger.Instance), new BrassModels(static _ => null, null), (90f, 54f))
    {
        Appearance = new StubAppearance(),
    });

    [TestCase(SceneTeams.Red, 0)]
    [TestCase(SceneTeams.Blu, 1)]
    public void Frame_ACigaretteThrown_LeavesHisHandForEveryoneToSee(int team, int skin)
    {
        ClientShells shells = Thrower();
        using DemoHost host = Played(Running(team, 1.5f), AnimationEventList.ThrowCigarette, Hand, _ => shells.Shells.Count > 0, shells);

        shells.Refusals.ShouldBeEmpty();
        ThrownShell thrown = shells.Shells.ShouldHaveSingleItem();
        (thrown.Model, thrown.Owner, thrown.Skin).ShouldBe(("models/weapons/shells/shell_cigarrette.mdl", null, skin));

        // `180 * forward ± 20 right + 0..20 up`, 100 more up, and the first frame's gravity.
        float gravity = 800f * Interval;
        thrown.Velocity.X.ShouldBe(180f, 0.5f);
        MathF.Abs(thrown.Velocity.Y).ShouldBeLessThanOrEqualTo(20f);
        (thrown.Velocity.Z + gravity).ShouldBeInRange(100f, 120f);
        (thrown.Origin.Z - ((thrown.Velocity.Z + gravity) * Interval)).ShouldBe(Standing + 50f, 0.1f, "from the attachment, then one frame's move");

        List<SceneProp> props = [];
        shells.Fill(props, host.CurTime);
        ClientShells.KeepOnly(props, inEyesOf: null, hands: false);
        props.ShouldHaveSingleItem().Pose.Skin.ShouldBe(skin);
    }

    [Test]
    public void Frame_AThrowFromAnAttachmentHisModelLacks_ThrowsNothing()
    {
        ClientShells shells = Thrower();
        using DemoHost host = Played(Running(SceneTeams.Red, 1.5f), AnimationEventList.ThrowCigarette, "no_such", static _ => false, shells);

        shells.Shells.ShouldBeEmpty();
        shells.Refusals.Keys.ShouldHaveSingleItem().ShouldBe("no no_such to throw from");
    }

    /// <remarks>"the head is at like 0 0 72 cause thats where head is": both halves start 72 under the hand, unturned.</remarks>
    [Test]
    public void Frame_AHeadThrown_IsTwoPiecesFlungTogetherAndFading()
    {
        ClientShells shells = Thrower();
        using DemoHost host = Played(Running(SceneTeams.Red, 1.5f), AnimationEventList.ThrowHead, Hand, _ => shells.Props.Count > 0, shells);

        shells.Props.Select(static prop => prop.Model).ShouldBe(["models/player/gibs/soldiergib007.mdl", "models/player/gibs/soldiergib008.mdl"]);
        shells.Props.Select(static prop => (prop.Skin, prop.FadeTime, prop.Yaw)).Distinct().ShouldBe([(1, 20f, 0f)]);
        (ThrownProp first, ThrownProp second) = (shells.Props[0], shells.Props[1]);
        first.Origin.Z.ShouldBe(Standing + 50f - 72f, 0.1f);
        second.Velocity.ShouldBe(first.Velocity);
        second.Spin.ShouldNotBe(first.Spin);
        first.Velocity.X.ShouldBe(1800f, 1f);
        first.Velocity.Z.ShouldBeInRange(800f, 820f);

        List<SceneProp> props = [];
        shells.Fill(props, host.CurTime);
        SceneProp drawn = props[0];
        (drawn.ClassName, drawn.FirstTick, drawn.Pose.RenderAlpha).ShouldBe((RagdollProps.GibClassName, first.Tick, (byte)255));
        drawn.Force.ShouldBe((first.Velocity.X, first.Velocity.Y, first.Velocity.Z));

        props.Clear();
        shells.Fill(props, first.Born + 20.5f);
        props[0].Pose.RenderAlpha.ShouldBe((byte)128, "half way through the second it fades in");

        // The corpse record holds each as it was drawn, to the end of its fade (21 s), so none sends the corpses to the live world.
        RecordedCorpse[] recorded = [.. shells.Recorded(Interval, ClientClock.None)];
        recorded.Select(static body => (body.Corpse.EntityIndex, body.Corpse.FirstTick)).ShouldBe(
            props.Select(static prop => (prop.EntityIndex, prop.FirstTick)));
        int lasts = recorded[0].LastTick - first.Tick;
        RagdollProps.Fading(20f, lasts * (double)Interval).ShouldBeGreaterThan(0f);
        RagdollProps.Fading(20f, (lasts + 1) * (double)Interval).ShouldBeLessThanOrEqualTo(0f, "the tick after is past the fade");

        // The walk threw the same a tick later: shown as it threw it, and not before it had, so the record knows it.
        host.RunFrame(host.IntervalPerTick);
        ClientShells walked = Thrower();
        walked.Add(host, first.Model, first.FadeTime, first.Origin, 0f, first.Velocity, first.Spin, 1);
        ThrownProp theirs = walked.Props[0];
        theirs.Tick.ShouldBeGreaterThan(first.Tick);
        List<SceneProp> early = [];
        shells.Fill(early, host.CurTime, theirs.Tick - 1, walked);
        early.ShouldBeEmpty();

        // And shown to a playback that has not thrown it yet, as a seek onto the walk's own tick has not.
        foreach (ClientShells playing in (ClientShells[])[shells, Thrower()])
        {
            List<SceneProp> late = [];
            playing.Fill(late, host.CurTime, theirs.Tick, walked);
            late.ShouldHaveSingleItem().FirstTick.ShouldBe(theirs.Tick);
        }

        // A fade time that is no number never runs out.
        walked.Add(host, first.Model, float.PositiveInfinity, first.Origin, 0f, first.Velocity, first.Spin, 1);
        walked.Recorded(Interval, ClientClock.None).Last().LastTick.ShouldBe(int.MaxValue);

        props.Clear();
        shells.Fill(props, first.Born + 21.1f);
        props.ShouldBeEmpty();
    }

    /// <remarks>
    /// The guitar's pieces take the break's 200 up, scattered; a robot's panels say their own throw, turned to its facing.
    /// </remarks>
    [Test]
    public void Break_Pieces_StartAheadAndFlyByTheirOwnVelocityOrUp()
    {
        ClientShells shells = Thrower();
        using DemoHost host = Played(Running(SceneTeams.Red, 1.5f), fires: 0, string.Empty, static at => at.PlaybackTick > 20, shells);
        ClientEntity maker = host.Entities.ShouldNotBeNull().Get(Player).ShouldNotBeNull();
        maker.Angles[1] = 90f;

        shells.Break(
            host,
            maker,
            [new PhysicsBreakPiece(@"player\gib1", 0f, 10f) { Offset = (0f, 0f, 5f) }, new PhysicsBreakPiece("bots/panel.mdl", 10f, 30f) { Velocity = (7f, 90f, 100f) }],
            skin: 2);

        (ThrownProp up, ThrownProp own) = (shells.Props[0], shells.Props[1]);
        (up.Model, own.Model).ShouldBe(("models/player/gib1.mdl", "models/bots/panel.mdl"));
        (up.FadeTime, own.FadeTime, own.Skin).ShouldBe((10f, 30f, 2));
        own.Origin.ShouldBe(up.Origin - new Vector3(0f, 0f, 5f), "the piece's own offset");
        (up.Origin.X - maker.LocalOrigin.X).ShouldBe(0f, 0.01f);
        (up.Origin.Y - maker.LocalOrigin.Y).ShouldBe(70f, 0.01f);
        (up.Origin.Z - maker.LocalOrigin.Z).ShouldBe(15f, 0.01f);
        up.Velocity.Length().ShouldBeInRange(195f, 205f);
        up.Velocity.Z.ShouldBeGreaterThan(100f, "1 to 2 up against 1 aside at most");

        // Forward is +y and left is −x.
        own.Velocity.X.ShouldBe(-90f, 2.3f);
        own.Velocity.Y.ShouldBe(7f, 0.2f);
        own.Velocity.Z.ShouldBe(100f, 2.6f);
        own.Spin.ShouldBe(up.Spin);
    }

    /// <remarks>`MAX_TEMP_ENTITIES` is one watcher's: what is thrown before other eyes takes no place in his.</remarks>
    [Test]
    public void Spawn_PastOnePlayersPool_RefusesHisAloneAndEveryonesCountsInEach()
    {
        ClientShells shells = Thrower();
        using DemoHost host = Played(Running(SceneTeams.Red, 1.5f), fires: 0, string.Empty, static at => at.PlaybackTick > 5, shells);
        void Throw(int? owner) => shells.Spawn(host, "shell.mdl", Vector3.Zero, Vector3.UnitZ, Vector3.Zero, owner, skin: 0);

        for (int shell = 0; shell < 499; shell++)
        {
            Throw(1);
        }

        Throw(null);
        Throw(1);
        Throw(2);

        shells.Shells.Count(static shell => shell.Owner == 1).ShouldBe(499);
        shells.Shells.Count(static shell => shell.Owner == 2).ShouldBe(1);
        shells.Refusals.ShouldBe(new Dictionary<string, int> { ["the pool is full"] = 1 });
    }

    /// <summary>"More velocity for Jake" (`tf_fx_ejectbrass.cpp:58-78`).</summary>
    [TestCase(false, 180f, 30f, 30f)]
    [TestCase(true, 250f, 100f, 80f)]
    public void Speed_AShells_IsItsGuns(bool minigun, float forward, float right, float up)
    {
        ClientShells shells = Thrower();
        Vector3[] speeds = [.. Enumerable.Range(0, 400).Select(_ => shells.Speed(minigun))];

        speeds.ShouldAllBe(speed => speed.X >= 130f && speed.X <= forward && MathF.Abs(speed.Y) <= right && speed.Z >= -30f && speed.Z <= up);
        speeds.Max(static speed => speed.X).ShouldBeGreaterThan(forward - 5f);
        speeds.Max(static speed => MathF.Abs(speed.Y)).ShouldBeGreaterThan(right - 5f);
        speeds.Max(static speed => speed.Z).ShouldBeGreaterThan(up - 5f);
    }

    [TestCase(3f, Snow, 0, true, TestName = "Frame_AStepRunningInSnow_PuffsAndPrints")]
    [TestCase(1.5f, Snow, 0, false, TestName = "Frame_AStepWalkingInSnow_LeavesNothing")]
    [TestCase(3f, 'C', 0, false, TestName = "Frame_AStepRunningOnConcrete_LeavesNothing")]
    [TestCase(3f, Snow, 1 << PlayerConditions.Disguised, false, TestName = "Frame_AStepOfADisguisedSpyInSnow_LeavesNothing")]
    [TestCase(3f, Snow, 1 << PlayerConditions.Stealthed, false, TestName = "Frame_AStepOfACloakedSpyInSnow_LeavesNothing")]
    public void Frame_AStep_LeavesWhatItsGroundTakes(float unitsPerTick, int ground, int condition, bool leaves)
    {
        ClientDecals decals = new(() => Ground((char)ground));
        using DemoHost host = Played(Running(SceneTeams.Red, unitsPerTick, condition), StudioEvent.FootstepId, string.Empty, static _ => false, decals: decals);

        IReadOnlyList<SceneEffectDispatch> made = host.Effects.Dispatches.Created;

        if (!leaves)
        {
            made.ShouldBeEmpty();
            decals.World.ShouldBeNull();
            return;
        }

        made.Count.ShouldBeGreaterThan(3);
        made.ShouldAllBe(static puff => puff.System == "snow_steppuff01" && puff.Entity == Player && puff.DamageType == 0);

        List<PlacedDecal> prints = [];
        decals.World.ShouldNotBeNull().Placed(prints);
        prints = [.. prints.OrderBy(static print => print.Slot)];
        prints.Count.ShouldBe(made.Count);

        // The right foot first, ten units to his right (−y), then the left.
        prints.Select(static print => MathF.Round(print.Polygon.Average(static at => at.Position.Y)))
            .ShouldBe(Enumerable.Range(0, prints.Count).Select(static step => step % 2 == 0 ? -10f : 10f));
    }

    /// <remarks>`SpawnHalloweenSpellFootsteps`: 2 is the horseman's own, 1 the team's colour, anything else the colour itself.</remarks>
    [TestCase(2, SceneTeams.Red, "2", "halloween_boss_foot_impact", null)]
    [TestCase(1, SceneTeams.Red, "2", "halloween_boss_foot_impact_customcolor", 12073019)]
    [TestCase(1, SceneTeams.Blu, "8", "halloween_boss_foot_impact_customcolor", 2192591)]
    [TestCase(8421376, SceneTeams.Blu, "9", "halloween_boss_foot_impact_customcolor", 8421376)]
    [TestCase(0, SceneTeams.Red, "2", null, null, TestName = "Of_APlayerWithNoSpell_IsNothing")]
    [TestCase(2, SceneTeams.Red, "off", null, null, TestName = "Of_AHalloweenSpellOutsideTheHoliday_IsNothing")]
    public void Of_AHalloweenSpell_IsItsPrintAndColour(int type, int team, string holiday, string? system, int? rgb)
    {
        using DemoHost host = Played(Running(team, 1.5f), fires: 0, string.Empty, static at => at.PlaybackTick > 5);
        host.ConVars.Apply(new SetConVarMessage(
            [holiday == "off" ? new KeyValuePair<string, string>("tf_force_holidays_off", "1") : new KeyValuePair<string, string>("tf_forced_holiday", holiday)]));
        ItemSchema items = ItemSchema.Read(Encoding.UTF8.GetBytes(
            """
            "items_game" { "attributes" { "7" { "name" "spell" "attribute_class" "halloween_footstep_type" "description_format" "value_is_additive" } } }
            """));
        ScenePlayer player = new(Player, 0f, 0f, 0f, team, 125, 1)
        {
            OwnAttributes = [new EconAttributeValue(7, BitConverter.SingleToInt32Bits(type))],
        };

        (string System, (float X, float Y, float Z)? Colour)? print = HalloweenFootsteps.Of(host, items, player);

        print?.System.ShouldBe(system);
        print.HasValue.ShouldBe(system is not null);
        (print?.Colour is { } colour
            ? ((int)MathF.Round(colour.X * 255f) << 16) + ((int)MathF.Round(colour.Y * 255f) << 8) + (int)MathF.Round(colour.Z * 255f)
            : (int?)null).ShouldBe(rgb);
    }

    /// <summary>Everything over a height of 0 is empty; below it is one solid brush.</summary>
    private static MapLevel Floor()
    {
        byte[] planes = new byte[60];
        Plane(planes, 0, 1f, 0f);
        Plane(planes, 1, -1f, 8f);
        Plane(planes, 2, 1f, 0f);

        byte[] nodes = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(0), 2);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(4), -1);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(8), -2);

        byte[] leaves = new byte[64];
        BinaryPrimitives.WriteUInt16LittleEndian(leaves.AsSpan(32 + 26), 1);

        byte[] brushes = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(8), 0x1);

        byte[] sides = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(sides.AsSpan(8), 1);

        return new MapLevel(
            null, null, null, new Dictionary<int, string>(),
            BspLeafTree.FromCollisionLumps(nodes, planes, leaves, new byte[2], brushes, sides),
            null, null, [], [], [], [], null, new VertexNormals([], []));
    }

    private static void Plane(byte[] planes, int index, float z, float distance)
    {
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan((index * 20) + 8), z);
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan((index * 20) + 12), distance);

        // `PLANE_ANYZ`: neither is read as an axis of its own, which one facing down is not.
        BinaryPrimitives.WriteInt32LittleEndian(planes.AsSpan((index * 20) + 16), 5);
    }

    /// <summary>A map of that floor, of one game material, with a face of 1024 units to print on.</summary>
    private static ClientDecalWorld Ground(char material)
    {
        VphysicsSurfaceProps surfaces = new([]);
        surfaces.ParseSurfaceData(Encoding.Latin1.GetBytes($"\"default\" {{ \"gamematerial\" \"{(material == Snow ? "91" : "C")}\" }}"));
        Vector3[] corners = [new(0f, -256f, 0f), new(1024f, -256f, 0f), new(1024f, 256f, 0f), new(0f, 256f, 0f)];
        Vector4 s = new(1f, 0f, 0f, 0f);
        Vector4 t = new(0f, -1f, 0f, 0f);
        ((int, int) mins, (int, int) extents) = DecalFace.ExtentsOf(corners, s, t);
        DecalFace face = new(0, corners, Vector3.UnitZ, 0f, s, t, mins, extents, true, false, false, default);

        return new ClientDecalWorld(
            new DecalWorld([new DecalNode(-1, -2, Vector3.UnitZ, 0f, 0, 1)], [Array.Empty<int>(), Array.Empty<int>()], [face]),
            new ImpactDecals(
                DecalEmitters.Parse(Encoding.UTF8.GetBytes("""
                    "footprintL_snow" { "decals/left" "1" }
                    "footprintR_snow" { "decals/right" "1" }
                    """)),
                new DecalMaterials(
                    static path => path.StartsWith("materials/decals/", StringComparison.Ordinal)
                        ? Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/any\" }")
                        : null,
                    static _ => (16, 16)),
                [new BspTexinfo(SurfaceProperties.None, 0)],
                [material]),
            new DecalAssets(new Dictionary<string, int>(), [], [], new Dictionary<int, PlacedProp>()),
            surfaces,
            null,
            new StubAppearance(),
            2048,
            50)
        {
            Level = Floor(),
        };
    }
}
