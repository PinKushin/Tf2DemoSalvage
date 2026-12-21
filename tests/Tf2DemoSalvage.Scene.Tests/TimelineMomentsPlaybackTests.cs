using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// One class drawn end to end by the demo player being rebuilt as TF2's (D283 step 5): <see cref="TimelineMoments.PropsAt"/>
/// runs the host to the drawn tick and hands the renderer that class's prop where the host draws it.
/// </summary>
/// <remarks>
/// The host here runs at two ticks of interpolation and the timeline at Valve's default eight, so the two draw a moving
/// prop in different places and the test can tell whose answer reached the renderer.
/// </remarks>
public sealed class TimelineMomentsPlaybackTests
{
    private const int Prop = SyntheticProp.PropEntityIndex;

    private static readonly ClientInterp TwoTicks = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    /// <summary>A prop stepping ten units a tick (or <paramref name="step"/>) from tick 0, as a real recording's first packet follows its synctick.</summary>
    private static byte[] Stepping(float step = 10f)
    {
        (int, int, int?, float?, bool)[] frames =
            [.. Enumerable.Range(0, 40).Select(tick => (tick, 1000 + tick, (int?)(1000 + tick), (float?)(tick * step), true))];
        return SyntheticProp.DemoWithMotion(frames);
    }

    private static (TimelineMoments Moments, DemoPlayback Playback) Moments(byte[]? hosted = null, Func<int>? jumps = null)
    {
        byte[] demo = Stepping();
        DemoPlayback playback = new(
            SyntheticDemo.Synced(hosted ?? demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        return (new TimelineMoments(DemoTimeline.Build(demo)) { Playback = playback, Jumps = jumps }, playback);
    }

    /// <summary>
    /// A dead player with a Pyro-override hat, recorded by a spectator so <c>tf_spectate_pyrovision</c> decides: a corpse at
    /// the first packet, deleted at 104, and a second made at 105, after a render, still held at the file's last packet, 110.
    /// The first has no render before it.
    /// </summary>
    private static byte[] SpectatedPyroHat() =>
        SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, gear: true, pyroHat: true, recorderTeam: 1,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(110, 0f)]);

    private const int SecondCorpseTick = 105;
    /// <summary>
    /// A viewmodel is handed the barrel and the chamber of the weapon it names, the host's (B965). The control: the same
    /// viewmodel before the weapon has either.
    /// </summary>
    [Test]
    public void HostViewmodel_HoldingAMinigunOrAGrenadeLauncher_CarriesItsBarrelAndChamber()
    {
        const int Owner = 3;
        const int Gun = 70;
        const int Hands = 71;
        byte[] demo = SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Owner, SyntheticEffects.PlayerClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(2),
                }),
                new SyntheticEffects.Placed(Gun, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_hOwnerEntity"] = PropertyValue.FromInt(Owner),
                }),
                new SyntheticEffects.Placed(Hands, SyntheticEffects.ViewmodelClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_hWeapon"] = PropertyValue.FromInt(Gun), ["m_hOwner"] = PropertyValue.FromInt(Owner),
                }),
            ],
            [],
            [],
            [new SyntheticEffects.Change(60, Owner, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(2) })]);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(DemoTimeline.Build(demo)) { Playback = playback };

        moments.PropsAt(30d, []);
        DemoHost host = playback.Host.ShouldNotBeNull();
        ClientEntity gun = host.Entities.ShouldNotBeNull().Get(Gun).ShouldNotBeNull();
        host.Entities.Get(Hands).ShouldNotBeNull().ModelPath = "models/weapons/c_models/c_heavy_arms.mdl";
        SceneViewmodel held = new("models/weapons/c_models/c_heavy_arms.mdl", 0, 1f, Owner, 0, EntityIndex: Hands);
        SceneViewmodel Handed() => moments.HostViewmodel(held, 30);

        Handed().HostCycle.ShouldNotBeNull("the control: the host answered");
        (Handed().BarrelAngle, Handed().Chamber).ShouldBe((null, null), "a scattergun");

        gun.IsMinigun = true;
        gun.Barrel = new BarrelSpin(20f, 3f, 1.5f);
        gun.ChamberStartedSeconds = 4d;
        host.Table.ShouldNotBeNull().TryGet(Gun, out EntityState? state).ShouldBeTrue();
        state.Set("DT_WeaponGrenadeLauncher.m_iCurrentTube", PropertyValue.FromInt(2));
        state.Set("DT_WeaponGrenadeLauncher.m_iGoalTube", PropertyValue.FromInt(3));

        (Handed().BarrelAngle, Handed().Chamber).ShouldBe((1.5f, (2, 3, 4d)));
    }


    /// <summary>
    /// The recorder's eyes for the observer views are `EyeAngles()` (`baseplayer_shared.cpp:312-321`, B936), from the host
    /// the frame landed: on a parent turned 180, a `pl.v_angle` yaw of 10 is −170 in the world, roll kept. Without a host
    /// the angles come back as they went in.
    /// </summary>
    [Test]
    public void RecorderEyeAngles_OnAParentTurned180_TurnWithTheParentInTheHost()
    {
        byte[] demo = SyntheticFog.Demo([SyntheticFog.A], SyntheticFog.ControllerA, null, parentYaw: 180f);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments hosted = new(DemoTimeline.Build(demo)) { Playback = playback };

        (float Pitch, float Yaw, float Roll) eyes = hosted.RecorderEyeAngles(3, (0f, 10f, 5f), interpolating: true);

        new TimelineMoments(DemoTimeline.Build(demo)).RecorderEyeAngles(3, (0f, 10f, 5f), interpolating: true)
            .ShouldBe((0f, 10f, 5f));
        playback.Host.Entities.ShouldNotBeNull().Get(SyntheticFog.PlayerIndex).ShouldNotBeNull()
            .MoveParent.ShouldNotBeNull().Index.ShouldBe(SyntheticFog.ParentIndex);
        eyes.Pitch.ShouldBe(0f, 0.001f);
        eyes.Yaw.ShouldBe(-170f, 0.001f);
        eyes.Roll.ShouldBe(5f, 0.001f);
    }

    /// <summary>
    /// A paused frame turns the eyes by the host's parent as the frame drawn holds it (B944): the timeline's fallback, which
    /// handed back the unturned `pl.v_angle`, is gone. The played frame before it is the control.
    /// </summary>
    [Test]
    public void RecorderEyeAngles_OnAPausedFrame_TurnWithTheHostsParent()
    {
        byte[] demo = SyntheticFog.Demo([SyntheticFog.A], SyntheticFog.ControllerA, null, parentYaw: 180f);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments hosted = new(DemoTimeline.Build(demo)) { Playback = playback };
        float played = hosted.RecorderEyeAngles(3, (0f, 10f, 0f), interpolating: true).Yaw;

        float paused = hosted.RecorderEyeAngles(3, (0f, 10f, 0f), interpolating: false).Yaw;

        played.ShouldBe(-170f, 0.001f);
        paused.ShouldBe(-170f, 0.001f);
    }

    /// <summary>A playback with the install's facts whose client reads <c>tf_spectate_pyrovision</c> from <paramref name="pyrovision"/>.</summary>
    private static DemoPlayback Hosted(byte[] demo, Func<string?> pyrovision)
    {
        StudioModelFacts facts = new(_ => null);
        return new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks,
            _ => new ClientEntityList(_ => false)
            {
                Install = () => facts,
                ClientConVars = name => name == LocalVisionFlags.SpectatePyrovision ? pyrovision() : null,
            },
            0.25);
    }

    private static TimelineMoments Spectating(byte[] demo, Func<string?> pyrovision, DemoPlayback? playback = null, Func<int>? jumps = null) =>
        new(DemoTimeline.Build(demo, models: new StudioModelFacts(_ => null)))
        {
            Playback = playback,
            Jumps = jumps,
            ClassModels = () => playerClass => $"models/class{playerClass}.mdl",
            WatcherConVar = name => name == "tf_spectate_pyrovision" ? pyrovision() : null,
        };

    /// <summary>
    /// The second corpse's worn models, drawn at a tick as the presenter draws a frame: its flags, then its props. The
    /// frame jumps there, or reads on from <paramref name="from"/> one frame a tick.
    /// </summary>
    private static List<string> DrawnModels(TimelineMoments moments, double tick, double? from = null)
    {
        Draw(moments, from ?? double.NegativeInfinity, tick);
        List<SceneProp> props = [];
        moments.PropsAt(tick, props);
        return [.. props.Where(prop => prop.AttachedTo == RagdollProps.FirstCorpseEntityIndex + 1).Select(prop => prop.ModelPath)];
    }

    /// <summary>
    /// Frames to <paramref name="tick"/>, each its flags and then its props as the presenter draws one, so a host renders
    /// each: a jump there from negative infinity, else one a tick from <paramref name="from"/>.
    /// </summary>
    private static void Draw(TimelineMoments moments, double from, double tick)
    {
        if (double.IsNegativeInfinity(from))
        {
            moments.VisionFrameAt(from, tick);
            moments.PropsAt(tick, []);
            return;
        }

        for (double drawn = from + 1; drawn <= tick; drawn++)
        {
            moments.VisionFrameAt(drawn - 1, drawn);
            moments.PropsAt(drawn, []);
        }
    }

    /// <summary>The first tick with entities: where a played demo's first frame jumps to.</summary>
    private const int FirstEntityTick = 100;

    /// <summary>
    /// **A corpse's hat is drawn as the flags of the render before it was made chose** (B873; `c_tf_player.cpp:10219`,
    /// `:10232`), the same whichever list draws it: a spectator with <c>tf_spectate_pyrovision 1</c> sees the Pyro override on
    /// the timeline's corpse and on the host's. The control: with 0, the wire's hat on both.
    /// </summary>
    /// <param name="pyrovision">The watcher's cvar.</param>
    /// <param name="hosted">Whether a host draws the corpse.</param>
    /// <param name="expected">The hat drawn.</param>
    [TestCase("1", false, SyntheticPlayer.CorpsePyroHat, TestName = "PropsAt_ATimelineCorpseUnderSpectatePyrovision_WearsTheOverride")]
    [TestCase("1", true, SyntheticPlayer.CorpsePyroHat, TestName = "PropsAt_AHostCorpseUnderSpectatePyrovision_WearsTheOverride")]
    [TestCase("0", false, SyntheticPlayer.CorpseHat, TestName = "PropsAt_ATimelineCorpseWithoutPyrovision_WearsTheWiresHat")]
    [TestCase("0", true, SyntheticPlayer.CorpseHat, TestName = "PropsAt_AHostCorpseWithoutPyrovision_WearsTheWiresHat")]
    public void PropsAt_ACorpsesHat_WearsTheFlagsOfItsCreation(string pyrovision, bool hosted, string expected)
    {
        byte[] demo = SpectatedPyroHat();
        using DemoPlayback? playback = hosted ? Hosted(demo, () => pyrovision) : null;
        TimelineMoments moments = Spectating(demo, () => pyrovision, playback);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);

        List<string> drawn = DrawnModels(moments, SecondCorpseTick + 1, FirstEntityTick);

        (moments.CorpsesAt() == moments.Playback?.Host.Corpses.All).ShouldBe(hosted);
        drawn.ShouldBe([SyntheticPlayer.CorpseSecondHat, expected]);
    }

    /// <summary>
    /// **A host corpse's gear takes the flags the host's own render before it computed, and keeps them** (D283 group G;
    /// `cdll_client_int.cpp:2151`; `c_tf_player.cpp:8080-8087`, `:10219`, `:10232`): the host's client reads
    /// <c>tf_spectate_pyrovision</c> in its `UpdateLocalPlayerVisionFlags`, and the corpse copies the model that render
    /// chose. The view's own cvar is the opposite, so a corpse resolved by the timeline's replay wears the other hat; the
    /// host's cvar flipped after the corpse changes nothing.
    /// </summary>
    /// <param name="hostCvar">The host client's cvar; the view's is the other.</param>
    /// <param name="expected">The hat drawn.</param>
    [TestCase("1", SyntheticPlayer.CorpsePyroHat)]
    [TestCase("0", SyntheticPlayer.CorpseHat)]
    public void PropsAt_AHostCorpsesHat_TakesTheHostsRenderBeforeItAndKeepsIt(string hostCvar, string expected)
    {
        byte[] demo = SpectatedPyroHat();
        string? store = hostCvar;
        using DemoPlayback playback = Hosted(demo, () => store);
        TimelineMoments moments = Spectating(demo, () => hostCvar == "1" ? "0" : "1", playback);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        List<string> made = DrawnModels(moments, SecondCorpseTick + 1, FirstEntityTick);
        store = hostCvar == "1" ? "0" : "1";

        List<string> later = DrawnModels(moments, SecondCorpseTick + 2, SecondCorpseTick + 1);

        (moments.CorpsesAt() == playback.Host.Corpses.All).ShouldBeTrue();
        made.ShouldBe([SyntheticPlayer.CorpseSecondHat, expected]);
        later.ShouldBe(made);
    }

    /// <summary>
    /// **Baked by the render before, and kept** (`c_tf_player.cpp:10219`, `:10232`: the gib keeps the model it was given):
    /// played past the corpse with <c>tf_spectate_pyrovision 1</c>, then set to 0, the corpse still wears the override a
    /// frame later. The control is <see cref="PropsAt_ACorpseRemadeByARewind_TakesTheCvarOfTheReplay"/>, where a rewind makes
    /// that render again. Without the install's facts, no flags.
    /// </summary>
    [Test]
    public void PropsAt_ACvarChangeAfterTheCorpse_KeepsTheModelItWasMadeWith()
    {
        byte[] demo = SpectatedPyroHat();
        string? store = "1";
        TimelineMoments moments = Spectating(demo, () => store);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        DrawnModels(moments, SecondCorpseTick + 1, FirstEntityTick);
        store = "0";

        DrawnModels(moments, SecondCorpseTick + 2, SecondCorpseTick + 1).ShouldBe([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePyroHat]);
        DemoTimeline bare = DemoTimeline.Build(demo);
        new TimelineMoments(bare).CorpseGearVision(bare.Corpses[1]).ShouldBe((0, 0), "no facts");
    }

    /// <summary>
    /// **A rewind reloads and replays with the cvar as it is now** (TF2's rewind restarts the file; D270): played past the
    /// corpse with 0, set to 1, rewound before it and played on, the remade corpse wears the override, as a playthrough with
    /// 1 draws it. The control is the playthrough with 0, the wire's hat.
    /// </summary>
    [Test]
    public void PropsAt_ACorpseRemadeByARewind_TakesTheCvarOfTheReplay()
    {
        byte[] demo = SpectatedPyroHat();
        string? store = "0";
        TimelineMoments moments = Spectating(demo, () => store);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        List<string> before = DrawnModels(moments, SecondCorpseTick + 1, FirstEntityTick);
        store = "1";
        Draw(moments, double.NegativeInfinity, SecondCorpseTick - 2);

        List<string> replayed = DrawnModels(moments, SecondCorpseTick + 1, SecondCorpseTick - 2);

        (string.Join(",", before), string.Join(",", replayed))
            .ShouldBe((string.Join(",", Playthrough(demo, "0")), string.Join(",", Playthrough(demo, "1"))));
        replayed.ShouldBe([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePyroHat]);
    }

    /// <summary>
    /// **A jump forward to a corpse not yet drawn** renders the landing's replay with the cvar at the jump: played to 101
    /// with 0, set to 1, then jumped past the corpse, it wears the override, as the playthrough with 1 does. The control is
    /// the playthrough with 0.
    /// </summary>
    [Test]
    public void PropsAt_AJumpPastAnUndrawnCorpse_TakesTheCvarOfTheLanding()
    {
        byte[] demo = SpectatedPyroHat();
        string? store = "0";
        TimelineMoments moments = Spectating(demo, () => store);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        Draw(moments, FirstEntityTick, FirstEntityTick + 1);
        store = "1";

        List<string> landed = DrawnModels(moments, SecondCorpseTick + 2);

        (string.Join(",", landed), string.Join(",", Playthrough(demo, "0")))
            .ShouldBe((string.Join(",", Playthrough(demo, "1")), $"{SyntheticPlayer.CorpseSecondHat},{SyntheticPlayer.CorpseHat}"));
        landed.ShouldBe([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePyroHat]);
    }

    /// <summary>
    /// **A spy whose death ends his disguise has his gear validated again by his corpse's own frame** (round 4, item 4):
    /// his `OnDataChanged` runs `UpdateWearables` (<c>c_tf_player.cpp:4591-4597</c>) after that frame's `OnRenderStart`
    /// (<c>cdll_client_int.cpp:2151</c>) and before the corpse copies the models, so <c>tf_spectate_pyrovision</c> turned on
    /// by the frame reading the death reaches the hat. The control: a player who was not disguised keeps the render before.
    /// The same whichever list draws the corpse (round 5): the host's corpse, at the tick its frame read it.
    /// </summary>
    /// <param name="disguised">Whether he died disguised, the death clearing it.</param>
    /// <param name="hosted">Whether a host draws the corpse.</param>
    /// <param name="expected">The hat drawn.</param>
    [TestCase(true, false, SyntheticPlayer.CorpsePyroHat, TestName = "PropsAt_ACorpseWhoseDeathEndedADisguise_TakesItsOwnFramesCvar")]
    [TestCase(false, false, SyntheticPlayer.CorpseHat, TestName = "PropsAt_ACorpseOfAnUndisguisedPlayer_TakesTheCvarOfTheFrameBefore")]
    [TestCase(true, true, SyntheticPlayer.CorpsePyroHat, TestName = "PropsAt_AHostCorpseWhoseDeathEndedADisguise_TakesItsOwnFramesCvar")]
    [TestCase(false, true, SyntheticPlayer.CorpseHat, TestName = "PropsAt_AHostCorpseOfAnUndisguisedPlayer_TakesTheCvarOfTheFrameBefore")]
    public void PropsAt_ACorpseWhoseDeathEndsADisguise_TakesItsOwnFramesCvar(bool disguised, bool hosted, string expected)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            8, string.Empty, disguised: disguised, disguiseClass: 3, gear: true, pyroHat: true, recorderTeam: 1, undisguisedLater: true,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(105, 0f), (110, 0f)]);
        string? store = "0";
        using DemoPlayback? playback = hosted ? Hosted(demo, () => store) : null;
        TimelineMoments moments = Spectating(demo, () => store, playback);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        Draw(moments, FirstEntityTick, SecondCorpseTick - 1);
        store = "1";

        List<string> drawn = DrawnModels(moments, SecondCorpseTick + 1, SecondCorpseTick - 1);

        (moments.CorpsesAt() == moments.Playback?.Host.Corpses.All).ShouldBe(hosted);
        drawn.ShouldBe([SyntheticPlayer.CorpseSecondHat, expected]);
    }

    /// <summary>
    /// **A seek holding the frame drawn keeps that frame's corpses** (D292; Fable, group G step 2a review 2): the death camera,
    /// the freeze callouts and the blood read the bodies drawn, not the timeline's while the jump waits. The control: the same
    /// jump unheld takes the timeline's.
    /// </summary>
    [Test]
    public void CorpsesAt_AJumpHeldBySeek_KeepsTheHostsFrame()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(8, string.Empty);
        using DemoPlayback playback = new(SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        int jumps = 0;
        TimelineMoments moments = Spectating(demo, () => "0", playback, () => jumps);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        Draw(moments, FirstEntityTick, SecondCorpseTick - 1);
        moments.PropsAt(SecondCorpseTick - 1, []);
        (moments.CorpsesAt() == playback.Host.Corpses.All).ShouldBeTrue("the control: the host drew the frame");
        jumps = 1;

        (moments.CorpsesAt() == playback.Host.Corpses.All).ShouldBeFalse("the control: an unheld jump takes the timeline's");

        moments.SeekHolds = true;

        (moments.CorpsesAt() == playback.Host.Corpses.All).ShouldBeFalse("a begun seek's light ticks keep the timeline's (reviews 3-4)");

        moments.HoldsFrame = true;

        (moments.CorpsesAt() == playback.Host.Corpses.All).ShouldBeTrue("held before it begins, the frame drawn's, with no show asked");
    }

    /// <summary>The second corpse's models one frame past it, played one frame a tick from the first with the cvar fixed.</summary>
    private static List<string> Playthrough(byte[] demo, string pyrovision)
    {
        TimelineMoments moments = Spectating(demo, () => pyrovision);
        Draw(moments, double.NegativeInfinity, FirstEntityTick);
        return DrawnModels(moments, SecondCorpseTick + 1, FirstEntityTick);
    }

    /// <summary>
    /// **Asked for the corpse's first tick**, whatever tick is drawn: <see cref="RagdollProps.Fill"/> resolves the gear with
    /// the flags of the corpse's creation, not of the frame.
    /// </summary>
    [Test]
    public void Fill_ACorpseDrawnLater_AsksForItsFirstTicksFlags()
    {
        SceneRagdoll corpse = DemoTimeline.Build(SpectatedPyroHat()).Corpses[1];
        List<int> asked = [];
        List<SceneProp> props = [];

        RagdollProps.Fill([corpse], SecondCorpseTick + 2, playerClass => $"models/class{playerClass}.mdl", props, gearVision: dead =>
        {
            asked.Add(dead.FirstTick);
            return (VisionModels.PyroFlag, VisionModels.PyroFlag);
        });

        (string.Join(",", asked.Distinct()), corpse.FirstTick, props.Any(prop => prop.ModelPath == SyntheticPlayer.CorpsePyroHat))
            .ShouldBe(($"{SecondCorpseTick}", SecondCorpseTick, true));
    }

    private static bool Drawn(TimelineMoments moments, double tick)
    {
        List<SceneProp> props = [];
        moments.PropsAt(tick, props);
        return props.Any(prop => prop.EntityIndex == Prop);
    }

    private static float DrawnX(TimelineMoments moments, double tick, bool interpolating = true)
    {
        List<SceneProp> props = [];
        moments.PropsAt(tick, props, interpolating: interpolating);
        return props.Single(prop => prop.EntityIndex == Prop).Pose.X;
    }

    /// <summary>
    /// The corpses drawn are the ones the landed host's entity list created (D283 group F, finding 118), not the timeline's
    /// whole-demo list. The host plays a demo whose corpse is a scout's, the timeline one whose corpse is a soldier's, so
    /// the drawn model says whose list reached the renderer. The control: with no host, the timeline's soldier.
    /// </summary>
    [Test]
    public void PropsAt_ACorpseTheHostCreated_IsDrawnFromTheHostsList()
    {
        const int Scout = 1;
        const int Soldier = 3;
        byte[] drawnByTheTimeline = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty);
        static string? ClassModel(int playerClass) => $"models/class{playerClass}.mdl";

        string Drawn(TimelineMoments moments)
        {
            List<SceneProp> props = [];
            moments.PropsAt(101d, props);
            return props.Single(prop => prop.EntityIndex == RagdollProps.FirstCorpseEntityIndex).ModelPath;
        }

        Drawn(new TimelineMoments(DemoTimeline.Build(drawnByTheTimeline)) { ClassModels = () => ClassModel })
            .ShouldBe("models/class3.mdl", "the control: the timeline's corpse");

        using DemoPlayback playback = new(
            SyntheticDemo.Synced(SyntheticPlayer.DemoOfACorpse(Scout, string.Empty)),
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            0.25);
        Drawn(new TimelineMoments(DemoTimeline.Build(drawnByTheTimeline)) { Playback = playback, ClassModels = () => ClassModel })
            .ShouldBe("models/class1.mdl");
    }

    /// <summary>
    /// **The last landed host's corpses, wherever the drawn tick stands** (D283 group F review, item 4): past `dem_stop`, a
    /// frame held inside a tick, a fractional step back. The host's demo has a scout's corpse, the timeline's a soldier's.
    /// The control: before the host has read anything, the timeline's.
    /// </summary>
    /// <param name="drawn">The ticks drawn, in order.</param>
    /// <param name="expectedClass">The class of the first corpse then.</param>
    [TestCase(new double[0], 3, TestName = "CorpsesAt_BeforeAnyHostFrame_IsTheTimelines")]
    [TestCase(new[] { 101d, 1000d }, 1, TestName = "CorpsesAt_PastTheDemosStop_IsTheLastHosts")]
    [TestCase(new[] { 101d, 101.4d }, 1, TestName = "CorpsesAt_InsideATick_IsTheLastHosts")]
    [TestCase(new[] { 103d, 102.5d }, 1, TestName = "CorpsesAt_AStepBack_IsTheLastHosts")]
    public void CorpsesAt_OnceAHostHasRead_IsTheHostsWhereverTheTickStands(double[] drawn, int expectedClass)
    {
        ArgumentNullException.ThrowIfNull(drawn);

        // The corpse leaves at 110, so the host still plays at 101 to 103 and has stopped by 1000.
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(SyntheticPlayer.DemoOfACorpse(1, string.Empty, corpseLater: [(110, EntityUpdateType.Leave)])),
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            0.25);
        TimelineMoments moments = new(DemoTimeline.Build(SyntheticPlayer.DemoOfACorpse(3, string.Empty))) { Playback = playback };

        foreach (double tick in drawn)
        {
            moments.PropsAt(tick, []);
        }

        moments.CorpsesAt().ShouldHaveSingleItem().PlayerClass.ShouldBe(expectedClass);
    }

    /// <summary>
    /// **A frame the host drew takes its models' choices and its flags from the host** (D295; `cdll_client_int.cpp:2151`,
    /// `c_baseanimating.cpp:3194-3196`): the host's demo creates a Demoman's bombs, translated each draw by the render's
    /// weapon flags, and the scene resolves the host entity's choices by the host's flags to the Pyroland bottle. The
    /// timeline's demo creates the same wearable with a hat no row translates, so the control, with no host, draws the hat.
    /// </summary>
    /// <param name="hosted">Whether a host draws the frame.</param>
    /// <param name="expected">The model the scene resolves.</param>
    [TestCase(true, "models/player/items/all_class/mtp_bottle_demo.mdl")]
    [TestCase(false, "models/player/items/plain_hat.mdl")]
    public void PropsAt_AWearableUnderPyrovision_TakesTheHostsChoicesAndFlags(bool hosted, string expected)
    {
        const string Bombs = "models/player/items/demo/demo_bombs.mdl";
        const string Bottle = "models/player/items/all_class/mtp_bottle_demo.mdl";
        const string Hat = "models/player/items/plain_hat.mdl";
        const int Goggles = 7777;
        string[] models = [string.Empty, Bombs, Bottle, Hat];
        RecordingWeaponFacts facts = new(null, models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal))
        {
            Pyrovision = new HashSet<int> { Goggles },
        };
        byte[] Wearing(int model) => SyntheticAnimatingProp.Weapon(
            models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.WearableClass,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (Goggles, SyntheticAnimatingProp.WatcherSlot),
            },
            [.. Enumerable.Range(0, 20).Select(tick => (tick, model, new[] { 0.5f, 0.5f }, (float?)null, (int?)null))]);
        using DemoPlayback? playback = hosted
            ? new DemoPlayback(
                SyntheticDemo.Synced(Wearing(1)), SyntheticDemo.DefaultProtocol, TwoTicks,
                _ => new ClientEntityList(_ => false, facts.FactsOf) { Install = () => facts }, 0.25)
            : null;
        TimelineMoments moments = new(DemoTimeline.Build(Wearing(3), models: facts))
        {
            Playback = playback,
        };
        List<SceneProp> props = [];
        for (double tick = 1; tick <= 10; tick++)
        {
            props.Clear();
            moments.PropsAt(tick, props);
        }

        SceneProp wearable = props.Single(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex);
        VisionFrame frame = moments.VisionFrameAt(9, 10).ShouldNotBeNull();
        string drawn = wearable.Vision is { } choices ? frame.Resolve(wearable.ModelPath, choices, false) : wearable.ModelPath;

        drawn.ShouldBe(expected);
    }

    [Test]
    public void PropsAt_APlayedClass_IsDrawnWhereTheHostDrawsIt()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments();
        using (playback)
        {
            List<(double Tick, float Drawn, float Host)> frames = [];
            for (double tick = 12d; tick < 30d; tick += 0.6)
            {
                float drawn = DrawnX(moments, tick);
                frames.Add((tick, drawn, playback.Host.Entities!.Get(Prop)!.Origin[0]));
            }

            frames.ShouldAllBe(frame => BitConverter.SingleToInt32Bits(frame.Drawn) == BitConverter.SingleToInt32Bits(frame.Host));
        }
    }

    /// <summary>
    /// The control for the test above: the host, two ticks behind, draws the prop six ticks (sixty units) ahead of the
    /// timeline's eight, so a drawn pose that is the host's cannot be the timeline's.
    /// </summary>
    [Test]
    public void PropsAt_APlayedClass_IsNotWhereTheTimelineDrawsIt()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments();
        using (playback)
        {
            DemoTimeline timeline = DemoTimeline.Build(Stepping());
            List<SceneProp> props = [];
            timeline.PropsAt(20d, props);

            // A twentieth: the host's float render clock near 15 s (0.0102 units measured).
            (DrawnX(moments, 20d) - props.Single(prop => prop.EntityIndex == Prop).Pose.X).ShouldBe(60f, 0.05f);
        }
    }

    /// <summary>
    /// The host is the client's entity list: where it holds no entity of the class at that index, TF2 has none to draw,
    /// whatever the timeline's track says (f12 `cp_process`, door 428 whose index a `CSceneEntity` took at 34486). What it
    /// holds there instead is its own to draw, as its own class.
    /// </summary>
    /// <param name="hostClass">
    /// The class the host's demo networks at the index; null for a demo whose one entity is at another index.
    /// </param>
    [TestCase("CSceneEntity")]
    [TestCase(null)]
    public void PropsAt_AClassTheHostDoesNotHoldAtItsIndex_IsNotDrawn(string? hostClass)
    {
        byte[] hosted = hostClass is null
            ? SyntheticAnimatingProp.Demo(
                [string.Empty, SyntheticProp.ModelPath],
                [.. Enumerable.Range(0, 40).Select(tick => (tick, 1, Array.Empty<float>(), (float?)null, (int?)null))])
            : SyntheticProp.DemoWithMotionAs(
                hostClass,
                [.. Enumerable.Range(0, 40).Select(tick => (tick, 1000 + tick, (int?)(1000 + tick), (float?)(tick * 10f), true))]);

        (TimelineMoments moments, DemoPlayback playback) = Moments(hosted);
        using (playback)
        {
            // The control: the same timeline with no host draws it.
            Drawn(new TimelineMoments(DemoTimeline.Build(Stepping())), 20d).ShouldBeTrue();

            List<SceneProp> props = [];
            moments.PropsAt(20d, props);
            props.ShouldNotContain(prop => prop.EntityIndex == Prop && prop.ClassName == SyntheticProp.PropClassName);
        }
    }

    /// <summary>
    /// Only an entity in the render list is drawn (`UpdateVisibility`, `c_baseentity.cpp:1370`): one the host has taken out,
    /// here by making it dormant (`SetDormant`, `:4015-4024`), is not, though the timeline's track still holds it.
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void PropsAt_APlayedEntityOutOfTheRenderList_IsNotDrawn(bool dormant, bool drawn)
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments();
        using (playback)
        {
            Drawn(moments, 12d).ShouldBeTrue();
            if (dormant)
            {
                ClientEntityList.NotifyShouldTransmit(playback.Host.Entities!.Get(Prop)!, transmit: false);
            }

            Drawn(moments, 12.6d).ShouldBe(drawn);
        }
    }

    /// <summary>
    /// D284: a jump the walk ahead has yet to reach draws the timeline's prop until the walk passes it, then the host's.
    /// The two differ by sixty units here (the control above), so each answer is told apart. B931: the same distance
    /// played, with no jump, is one frame, drawn by the host at once. The jump is kept until it lands, through a frame
    /// that waits and through a paused frame (which waits too, and holds nothing), and taken once: the next frame, five
    /// ticks on, is one played frame, where a replay would run five (B931 review 1). D292's freeze replaces the timeline
    /// here once the seek path owns the tick a frame shows (group G).
    /// </summary>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void PropsAt_FarAheadOfTheWalk_IsDrawnOffTheTimelineOnlyAfterAJump(bool jump, bool jumpWhilePaused)
    {
        int jumps = 0;
        (TimelineMoments moments, DemoPlayback playback) =
            Moments(jumps: () => jumps);
        using (playback)
        {
            List<SceneProp> props = [];
            DemoTimeline.Build(Stepping()).PropsAt(30d, props);
            float timeline = props.Single(prop => prop.EntityIndex == Prop).Pose.X;
            DrawnX(moments, 5d);
            playback.WalkFrame().ShouldBeTrue();
            jumps += jump ? 1 : 0;

            if (!jump)
            {
                DrawnX(moments, 30d).ShouldBe(playback.Host.Entities!.Get(Prop)!.Origin[0]);
                DrawnX(moments, 30d).ShouldNotBe(timeline);
                return;
            }

            if (jumpWhilePaused)
            {
                DrawnX(moments, 30d, interpolating: false);
                moments.LandedHost(30).ShouldBeNull("a paused jump waits on the walk too");
            }

            int waiting = playback.RecordedFrames;
            DrawnX(moments, 30d).ShouldBe(timeline);
            DrawnX(moments, 30d).ShouldBe(timeline, "still waiting: the jump is kept until it lands");
            playback.RecordedFrames.ShouldBe(waiting, "a waiting jump runs no frame");

            while (playback.WalkFrame())
            {
                // The walk, stepped to `dem_stop`.
            }

            DrawnX(moments, 30d).ShouldBe(playback.Host.Entities!.Get(Prop)!.Origin[0]);
            DrawnX(moments, 30d).ShouldNotBe(timeline);

            int landed = playback.RecordedFrames;
            DrawnX(moments, 35d);
            playback.RecordedFrames.ShouldBe(landed + 1, "the jump is taken once: the next frame is played");
        }
    }

    /// <summary>
    /// A paused frame draws the host's prop at its last received position (B399, B944): the host's demo steps twenty units a
    /// tick and the timeline's ten, so the paused draw is the host's 400 at tick 20, not the timeline's 200 nor the 360 the
    /// host draws playing two ticks behind. The viewer's pause plays nothing (D279): the frame after it draws what a
    /// playthrough with no pause draws, the control.
    /// </summary>
    [Test]
    public void PropsAt_APausedFrame_IsTheHostsLastReceivedAndPlaysNothing()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f));
        (TimelineMoments straight, DemoPlayback control) = Moments(Stepping(20f));
        using (playback)
        using (control)
        {
            float playing = DrawnX(moments, 20d);
            float paused = DrawnX(moments, 20d, interpolating: false);
            DrawnX(straight, 20d);

            // A twentieth on the playing frame: the host's float render clock (the control test above).
            playing.ShouldBe(360f, 0.05f);
            paused.ShouldBe(400f);
            BitConverter.SingleToInt32Bits(DrawnX(moments, 20.6d)).ShouldBe(BitConverter.SingleToInt32Bits(DrawnX(straight, 20.6d)));
        }
    }

    /// <summary>
    /// A pause between ticks asks for the whole tick behind the moment drawn (`ClientFrameTime.Of`; Sonnet, B944 review 1):
    /// TF2 draws the frame it stopped on and runs nothing, so the host holds it rather than replaying back to the whole
    /// tick. The control is a playthrough with no pause: the frame after it draws the same bits, and the pause adds no
    /// frame to the record.
    /// </summary>
    [Test]
    public void PropsAt_APauseBetweenTicks_HoldsTheFrameDrawnAndReplaysNothing()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f));
        (TimelineMoments straight, DemoPlayback control) = Moments(Stepping(20f));
        using (playback)
        using (control)
        {
            DrawnX(moments, 20d);
            DrawnX(moments, 20.6d);
            DrawnX(straight, 20d);
            DrawnX(straight, 20.6d);
            int frames = playback.RecordedFrames;
            double drawn = playback.Host.DrawnTick;

            float paused = DrawnX(moments, 20d, interpolating: false);

            paused.ShouldBe(400f);
            playback.RecordedFrames.ShouldBe(frames, "a paused frame runs nothing");
            BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick).ShouldBe(BitConverter.DoubleToInt64Bits(drawn), "nor goes back");
            BitConverter.SingleToInt32Bits(DrawnX(moments, 21.2d)).ShouldBe(BitConverter.SingleToInt32Bits(DrawnX(straight, 21.2d)));
        }
    }

    /// <summary>
    /// A paused show a whole tick behind the frame drawn is not the frame drawn: a seek's model-decal replay of earlier ticks
    /// (Fable) and reverse play through a recorded pause (Gemini) ask for one (B944 review 2). It keeps the timeline's, as
    /// every paused show did before the host drew a pause, and leaves the host where it stands. So does one ahead of it, which
    /// a paused show never plays to (D279; B944 review 4: the paused shows ahead, a decal replay's and the camera's in a seek
    /// window, are not played frames). The host's demo steps twenty a tick and the timeline's ten, so the two are told apart;
    /// the control is the hold within the tick drawn, above.
    /// </summary>
    /// <param name="tick">A tick behind the whole tick drawn, or ahead of the moment drawn.</param>
    [TestCase(19d)]
    [TestCase(21d)]
    public void PropsAt_APausedShowOffTheTickDrawn_IsTheTimelinesAndLeavesTheHost(double tick)
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f));
        TimelineMoments timeline = new(DemoTimeline.Build(Stepping()));
        using (playback)
        {
            DrawnX(moments, 20d);
            DrawnX(moments, 20.6d);
            double drawn = playback.Host.DrawnTick;

            float paused = DrawnX(moments, tick, interpolating: false);

            paused.ShouldBe(DrawnX(timeline, tick, interpolating: false));
            BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick).ShouldBe(BitConverter.DoubleToInt64Bits(drawn));
        }
    }

    /// <summary>
    /// A jump while paused keeps the timeline's and moves nothing, as before the host drew a pause (B944 review 4, D269): a
    /// paused show never moves the host, so a scrub back to 20 from 30 draws the timeline's 20 and leaves the host at 30 and
    /// the jump for the first playing show, which replays exactly as many frames as one with no paused read before it. A
    /// jump to the tick drawn is the timeline's too, as its corpses are while the jump is pending (`CorpsesAt`; Fable, review
    /// 4).
    /// </summary>
    /// <param name="target">Behind the tick drawn, or the tick drawn.</param>
    [TestCase(20d)]
    [TestCase(30d)]
    public void PropsAt_APausedJump_IsTheTimelinesAndLeavesTheJumpToPlay(double target)
    {
        float timeline = DrawnX(new TimelineMoments(DemoTimeline.Build(Stepping())), target, interpolating: false);
        int[] replayed = new int[2];
        for (int paused = 0; paused < 2; paused++)
        {
            int jumps = 0;
            (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f), () => jumps);
            using (playback)
            {
                DrawnX(moments, 30d);
                double drawn = playback.Host.DrawnTick;
                int before = playback.RecordedFrames;
                jumps++;

                if (paused == 1)
                {
                    DrawnX(moments, target, interpolating: false).ShouldBe(timeline);
                    BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick).ShouldBe(BitConverter.DoubleToInt64Bits(drawn));
                    playback.RecordedFrames.ShouldBe(before, "a paused show runs nothing");
                }

                DrawnX(moments, target);
                // Within a hundredth: a replay back lands through the float `host_frametime`, 20.001 here.
                playback.Host.DrawnTick.ShouldBeInRange(target - 0.01d, target + 0.01d);
                replayed[paused] = playback.RecordedFrames - before;
            }
        }

        replayed[1].ShouldBe(replayed[0], "the jump is the playing show's, as with no paused read");
    }

    /// <summary>
    /// A paused read of the tick a jump landed on is the frame drawn even where the host's float frame time lands a hair
    /// short of it (Sonnet, Fable, B944 review 3): after play at a fractional rate, a seek to 20 then paused there is the
    /// host's last received, not the timeline's 200, and a tick behind it is the timeline's. The last received is tick 20's
    /// 400 on a landing at 20 and tick 19's 380 on a landing short, which is B954's defect, pinned until it is fixed. The
    /// control is that some rate here does land short, or the test proves nothing.
    /// </summary>
    [Test]
    public void PropsAt_APausedReadOfAJumpLandedShort_IsTheHosts()
    {
        int shortOf = 0;
        float timeline = DrawnX(new TimelineMoments(DemoTimeline.Build(Stepping())), 19d, interpolating: false);
        for (int rate = 1; rate <= 40; rate++)
        {
            int jumps = 0;
            (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f), () => jumps);
            using (playback)
            {
                for (double tick = 5d; tick < 10d; tick += rate / 100d)
                {
                    DrawnX(moments, tick);
                }

                jumps++;
                DrawnX(moments, 20d);
                bool landedShort = playback.Host.DrawnTick < 20d;
                shortOf += landedShort ? 1 : 0;

                DrawnX(moments, 20d, interpolating: false).ShouldBe(
                    landedShort ? 380f : 400f, $"at {rate} hundredths, drawn {playback.Host.DrawnTick:R}");
                DrawnX(moments, 19d, interpolating: false).ShouldBe(timeline, $"a tick behind is the timeline's, at {rate} hundredths");
            }
        }

        shortOf.ShouldBeGreaterThan(0, "no rate landed short: the condition is not reached");
    }

    /// <summary>
    /// A resume on the tick the pause held plays nothing, so nothing steps to give the hold back; the frame gives it back
    /// itself (`DemoPlayback.DrawPaused`; Sonnet, B944 review 2): the host's 360, drawn two ticks behind, not the 400 held.
    /// </summary>
    [Test]
    public void PropsAt_AResumeOnTheHeldTick_DrawsPlayingAgain()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f));
        using (playback)
        {
            DrawnX(moments, 20d);
            DrawnX(moments, 20d, interpolating: false);

            float resumed = DrawnX(moments, 20d);

            resumed.ShouldBe(360f, 0.05f);
        }
    }

    /// <summary>
    /// A resume into a jump the walk has yet to reach runs no frame, so nothing steps to give a pause's hold back; the
    /// playing show gives it back itself (Gemini, B944 review 3): the host's entity is at its interpolated position again,
    /// not the last received one the pause held. The control is the position drawn before the pause.
    /// </summary>
    [Test]
    public void Advance_AResumeIntoAWaitingJump_GivesThePauseHoldBack()
    {
        int jumps = 0;
        (TimelineMoments moments, DemoPlayback playback) = Moments(Stepping(20f), () => jumps);
        using (playback)
        {
            DrawnX(moments, 5d);
            ClientEntity prop = playback.Host.Entities!.Get(Prop)!;
            float interpolated = prop.Origin[0];
            DrawnX(moments, 5d, interpolating: false);
            prop.Origin[0].ShouldNotBe(interpolated, "held at its last received");
            playback.WalkFrame().ShouldBeTrue();
            jumps++;

            DrawnX(moments, 30d);

            moments.LandedHost(30).ShouldBeNull("the jump waits on the walk");
            prop.Origin[0].ShouldBe(interpolated);
        }
    }

    /// <summary>
    /// The recorder is drawn with the velocity and ground the landed host's prediction left on him (D283 group G:
    /// `m_vecVelocity` and `m_hGroundEntity` are predicted fields, `c_baseentity.cpp:498`, `c_baseplayer.cpp:405`), not
    /// with a second prediction of the timeline's. Each host frame predicts one new command moving him at 40 units a
    /// second, on the ground or off it. The control: the demo's own networked velocity is not 40.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PlayersAt_ALandedHostsPrediction_DrawsTheRecordersVelocityAndGround(bool onGround)
    {
        const int Recorder = 1;
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, 0f);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        int sequence = 0;
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks,
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (tick, _, _) => new PredictedFrame(
                    [new PredictedCommand(tick, (0f, 0f, 0f), ++sequence, (40f, 0f, 0f)) { OnGround = onGround }]),
            },
            0.25,
            () => new DemoPlayer(timeline));
        TimelineMoments moments = new(timeline) { Playback = playback, Player = new DemoPlayer(timeline) };
        List<ScenePlayer> players = [];

        moments.PlayersAt(105, players);

        ScenePlayer recorder = players.Single(player => player.EntityIndex == Recorder);
        moments.LandedHost(105).ShouldNotBeNull("the control: the host landed on the tick");
        timeline.PlayerAt(105, Recorder)?.Velocity.ShouldNotBe((40f, 0f, 0f), "the control: the networked velocity differs");
        (recorder.Velocity, recorder.GroundEntity is not null).ShouldBe(((40f, 0f, 0f), onGround));
    }

    /// <summary>
    /// Every player is the host's once it stands on the tick (D283 group G, `DemoHost.PlayersInto`): the host's demo stands
    /// him at 200 and the timeline's at 100, so the answer names its source. The control: with no host, the timeline's.
    /// </summary>
    [Test]
    public void PlayersAt_ALandedHost_DrawsItsPlayersNotTheTimelines()
    {
        static byte[] StandingAt(float x) => SyntheticPlayer.DemoOfPlayersOverTicks(
            0.015f, [.. Enumerable.Range(1, 30).Select(tick => (tick, new[] { (1, x, 0) }))]);
        byte[] timelineDemo = StandingAt(100f);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(StandingAt(200f)), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        List<ScenePlayer> hosted = [];
        List<ScenePlayer> control = [];

        new TimelineMoments(DemoTimeline.Build(timelineDemo)) { Playback = playback }.PlayersAt(20d, hosted);
        new TimelineMoments(DemoTimeline.Build(timelineDemo)).PlayersAt(20d, control);

        (hosted.Single().X, control.Single().X).ShouldBe((200f, 100f));
    }

    /// <summary>What fired is the drawn host's (D283 group G), never the timeline's; with no host there is none.</summary>
    [Test]
    public void Effects_APlayback_AreItsHostsAndNoneWithout()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments();
        using DemoPlayback held = playback;

        moments.Effects.ShouldBeSameAs(playback.Host.Effects);
        new TimelineMoments(DemoTimeline.Build(Stepping())).Effects.ShouldBeNull();
    }
}
