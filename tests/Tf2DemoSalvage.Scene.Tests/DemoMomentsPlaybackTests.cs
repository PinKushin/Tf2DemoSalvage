using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What the renderer is handed for an open demo, end to end (D283): <see cref="DemoMoments.Run"/> moves the demo player to the
/// drawn tick and <see cref="DemoMoments.PropsInto"/> hands over what its client then draws.
/// </summary>
/// <remarks>The client runs two ticks behind, so a drawn place is told apart from the one received.</remarks>
public sealed class DemoMomentsPlaybackTests
{
    private const int Prop = SyntheticProp.PropEntityIndex;

    /// <summary>A prop stepping twenty units a tick from tick 0, as a real recording's first packet follows its synctick.</summary>
    private static byte[] Stepping()
    {
        (int, int, int?, float?, bool)[] frames =
            [.. Enumerable.Range(0, 40).Select(tick => (tick, 1000 + tick, (int?)(1000 + tick), (float?)(tick * 20f), true))];
        return SyntheticProp.DemoWithMotion(frames);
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

    /// <summary>A driver's bumper car is among a frame's props, on his bones (B1097); the control is a tick before he has one.</summary>
    [TestCase(105d, 0)]
    [TestCase(140d, 1)]
    public void PropsInto_AHalloweenDriver_HasHisCar(double tick, int cars)
    {
        DemoMoments moments = OpenedDemo.Moments(SyntheticPlayer.DemoOfAMedievalRecorder(
            static at => [("m_nPlayerCondEx2", at >= 110 ? 1 << (PlayerConditions.HalloweenKart - 64) : 0)], Enumerable.Range(100, 81)));
        using DemoPlayback playback = moments.Playback;
        List<SceneProp> props = [];

        moments.Run(tick, playing: true);
        moments.PropsInto(props);

        props.Count(static prop => prop.ModelPath == HalloweenKart.Model && prop is { AttachedTo: 1, BoneMerged: true }).ShouldBe(cars);
    }

    /// <summary>
    /// A wrangled sentry's shield is among a frame's props (B1310), and a seek into its wrangling, its shield's fade or past both has the shield and the
    /// laser's end of a playthrough (D270), one that comes back from later on included.
    /// </summary>
    [TestCase(105, 0, 0f)]
    [TestCase(150, 1, 100f)]
    [TestCase(200, 1, 100f)]
    [TestCase(250, 0, 100f)]
    public void PropsInto_AWrangledSentry_HasItsShieldPlayedOrSought(int tick, int shields, float laserEnd)
    {
        (SceneProp? Shield, float LaserEnd) played = At(false), sought = At(true);

        (played.Shield is null ? 0 : 1).ShouldBe(shields);
        played.LaserEnd.ShouldBe(laserEnd, 0.01f);
        sought.LaserEnd.ShouldBe(played.LaserEnd, 0.01f);
        sought.Shield?.Pose.ShouldBe(played.Shield!.Pose);
        (sought.Shield is null).ShouldBe(played.Shield is null);

        (SceneProp?, float) At(bool seeks)
        {
            int jumps = 0;
            DemoMoments moments = OpenedDemo.Moments(
                SyntheticPlayer.DemoWithBuilding(wrangled: (110, 160)),
                static () => new ClientEntityList(
                    static _ => false,
                    static _ => new ModelFacts([], StaticProp: false, SequenceLoops: null) { LookupAttachment = static _ => 1, AttachmentCount = 1 })
                {
                    LaserEnds = static _ => static (_, _, _) => new Vector3(100f, 0f, 0f),
                },
                () => jumps);
            using DemoPlayback playback = moments.Playback;

            while (playback.WalkFrame())
            {
                // The walk, stepped to `dem_stop`, so no jump waits on it.
            }

            if (seeks)
            {
                moments.Run(5d, playing: true);
                jumps++;
                moments.Run(255d, playing: true);
                jumps++;
                moments.Run(tick, playing: true);
            }
            else
            {
                for (int at = 1; at <= tick; at++)
                {
                    moments.Run(at, playing: true);
                }
            }

            List<SceneProp> props = [];
            moments.PropsInto(props);
            return (props.SingleOrDefault(static prop => prop.ModelPath == SentryShields.Model), playback.Host.Entities!.Get(55)?.Sentry?.LaserEnd.X ?? -1f);
        }
    }

    /// <summary>
    /// A viewmodel is handed the barrel and the chamber of the weapon it names (B965). The control: the same viewmodel
    /// before the weapon has either.
    /// </summary>
    [Test]
    public void MainHandAt_HoldingAMinigunOrAGrenadeLauncher_CarriesItsBarrelAndChamber()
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
        DemoMoments moments = OpenedDemo.Moments(demo);
        using DemoPlayback playback = moments.Playback;
        moments.Run(30d, playing: true);
        DemoHost host = moments.Host.ShouldNotBeNull();
        ClientEntity gun = host.Entities.ShouldNotBeNull().Get(Gun).ShouldNotBeNull();
        host.Entities.Get(Hands).ShouldNotBeNull().ModelPath = "models/weapons/c_models/c_heavy_arms.mdl";
        HostViewmodels viewmodels = new(playback);

        SceneViewmodel scattergun = viewmodels.MainHandAt(Owner).ShouldNotBeNull("the control: the host answered");
        gun.IsMinigun = true;
        gun.Barrel = new BarrelSpin(20f, 3f, 1.5f);
        gun.ChamberStartedSeconds = 4d;
        host.Table.ShouldNotBeNull().TryGet(Gun, out EntityState? state).ShouldBeTrue();
        state.Set("DT_WeaponGrenadeLauncher.m_iCurrentTube", PropertyValue.FromInt(2));
        state.Set("DT_WeaponGrenadeLauncher.m_iGoalTube", PropertyValue.FromInt(3));
        SceneViewmodel held = viewmodels.MainHandAt(Owner).ShouldNotBeNull();

        (scattergun.BarrelAngle, scattergun.Chamber).ShouldBe((null, null));
        (held.BarrelAngle, held.Chamber).ShouldBe((1.5f, (2, 3, 4d)));
    }

    /// <summary>
    /// B1091: a viewmodel is handed that the weapon it names is broken on the hands: by the group, and a Caber by its burst model, which has no such
    /// group set on it (`tf_weapon_bottle.cpp:140-167`, `:294-309`). The controls are the same weapons whole.
    /// </summary>
    /// <param name="weaponClass">The weapon's class.</param>
    /// <param name="broken">Whether it is broken on the hands.</param>
    /// <param name="byGroup">Whether its group says so.</param>
    /// <param name="model">The model it names for the hands, or null for its item's.</param>
    [TestCase("CTFBottle", false, false, null)]
    [TestCase("CTFBottle", true, true, null)]
    [TestCase("CTFStickBomb", false, false, null)]
    [TestCase("CTFStickBomb", true, false, "models/workshop/weapons/c_models/c_caber/c_caber_exploded.mdl")]
    public void MainHandAt_HoldingABrokenWeapon_SaysHowItShows(string weaponClass, bool broken, bool byGroup, string? model)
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
        DemoMoments moments = OpenedDemo.Moments(demo);
        using DemoPlayback playback = moments.Playback;
        moments.Run(30d, playing: true);
        DemoHost host = moments.Host.ShouldNotBeNull();
        host.Entities.ShouldNotBeNull().Get(Hands).ShouldNotBeNull().ModelPath = "models/weapons/c_models/c_demo_arms.mdl";
        host.Table.ShouldNotBeNull().TryGet(Gun, out EntityState? state).ShouldBeTrue();
        state.ClassName = weaponClass;
        state.Set("DT_TFWeaponStickBomb.m_iDetonated", PropertyValue.FromInt(broken ? 1 : 0));
        ClientEntity gun = host.Entities.Get(Gun).ShouldNotBeNull();
        gun.StepHands(active: true, broken: false, local: false);
        gun.StepHands(active: true, broken, local: false);

        SceneViewmodel held = new HostViewmodels(playback).MainHandAt(Owner).ShouldNotBeNull();

        (held.HandsBroken, held.HandsModel).ShouldBe((byGroup, model));
    }

    /// <summary>
    /// The hands a paused view draws are at the whole tick, as TF2's are under `demo_pause` (B951), and playing on draws them as if
    /// there had been no pause (D279). An animation begun at tick 30 with no model known here, whose rate is then ten cycles a
    /// second (`c_baseanimating.cpp:5590-5594`): 0.375 drawn at 32.5, 0.3 paused, 0.45 at 33. Asked again while paused, the same.
    /// </summary>
    [Test]
    public void MainHandAt_PausedBetweenTicks_DrawsTheHandsAtTheWholeTick()
    {
        const int Owner = 3;
        const int Hands = 71;
        byte[] demo = SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Owner, SyntheticEffects.PlayerClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(2),
                }),
                new SyntheticEffects.Placed(Hands, SyntheticEffects.ViewmodelClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_hOwner"] = PropertyValue.FromInt(Owner),
                }),
            ],
            [],
            [],
            [new SyntheticEffects.Change(60, Owner, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(2) })]);

        // Everything is interpolated: the hands have no model when they come, and an entity without one stays off that list.
        DemoMoments moments = OpenedDemo.Moments(demo, () => new ClientEntityList(_ => true) { InterpolateAll = true });
        using DemoPlayback playback = moments.Playback;
        moments.Run(30d, playing: true);
        DemoHost host = moments.Host.ShouldNotBeNull();
        ClientEntity hands = host.Entities.ShouldNotBeNull().Get(Hands).ShouldNotBeNull();
        hands.ModelPath = "models/weapons/c_models/c_soldier_arms.mdl";
        hands.ViewModelDrawn();
        hands.AnimTime = host.CurTime;
        HostViewmodels viewmodels = new(playback);
        float Drawn() => viewmodels.MainHandAt(Owner).ShouldNotBeNull().Cycle;

        moments.Run(32.5, playing: true);
        float played = Drawn();
        moments.Run(32d, playing: false);
        float paused = Drawn();
        moments.Run(32d, playing: false);
        float still = Drawn();
        moments.Run(33d, playing: true);

        played.ShouldBe(0.375f, 0.0001f);
        paused.ShouldBe(0.3f, 0.0001f);
        still.ShouldBe(paused);
        Drawn().ShouldBe(0.45f, 0.0001f);
    }

    /// <summary>
    /// The recorder's eyes for the observer views are `EyeAngles()` (`baseplayer_shared.cpp:312-321`, B936): on a parent
    /// turned 180, a `pl.v_angle` yaw of 10 is −170 in the world, roll kept, and a paused frame turns them by the parent as
    /// the frame drawn holds it (B944). Before the first frame the angles come back as they went in.
    /// </summary>
    [Test]
    public void RecorderEyeAngles_OnAParentTurned180_TurnWithTheParentPlayingAndPaused()
    {
        byte[] demo = SyntheticFog.Demo([SyntheticFog.A], SyntheticFog.ControllerA, null, parentYaw: 180f);
        DemoMoments moments = OpenedDemo.Moments(demo);
        using DemoPlayback playback = moments.Playback;

        (float Pitch, float Yaw, float Roll) before = moments.RecorderEyeAngles((0f, 10f, 5f));
        moments.Run(3d, playing: true);
        (float Pitch, float Yaw, float Roll) eyes = moments.RecorderEyeAngles((0f, 10f, 5f));
        moments.Run(3d, playing: false);
        float paused = moments.RecorderEyeAngles((0f, 10f, 5f)).Yaw;

        before.ShouldBe((0f, 10f, 5f));
        playback.Host.Entities.ShouldNotBeNull().Get(SyntheticFog.PlayerIndex).ShouldNotBeNull()
            .MoveParent.ShouldNotBeNull().Index.ShouldBe(SyntheticFog.ParentIndex);
        eyes.Pitch.ShouldBe(0f, 0.001f);
        eyes.Yaw.ShouldBe(-170f, 0.001f);
        eyes.Roll.ShouldBe(5f, 0.001f);
        paused.ShouldBe(-170f, 0.001f);
    }

    /// <summary>
    /// His punch and a shake of the demo's go from the host to the camera that is drawn, and to what the hands are shaken by (B1106): the view is
    /// the host's, kicked and moved, tick after tick and in a paused frame.
    /// </summary>
    [Test]
    public void Eye_OfADemoWithAPunchAndAShake_IsTheHostsView()
    {
        DemoMoments moments = OpenedDemo.Moments(
            SyntheticPlayer.DemoOfRecorderEyes(60, sourceTv: false, static tick => new SyntheticPlayer.RecorderEyesTick(
                65f, (-3f, 0.5f, 2f), Messages: tick == 20 ? [SyntheticPlayer.ShakeStart(16f, 40f, 0.3f)] : null)),
            view: true);
        using DemoPlayback playback = moments.Playback;
        DemoEyes eyes = new(moments);
        SpectatorView view = new(new RecordingLogger()) { Eyes = eyes, SecondsPerTick = 0.015f };
        float most = 0f;

        for (int tick = 15; tick <= 35; tick++)
        {
            foreach (bool playing in (bool[])[true, false])
            {
                moments.Run(tick, playing);
                FreeCamera camera = view.Eye(tick, aspect: 1f).ShouldNotBeNull();
                EyeView own = playback.Host.RecorderEyes.ShouldNotBeNull();

                (camera.Origin, camera.Angles).ShouldBe(((own.Origin.X, own.Origin.Y, own.Origin.Z), own.Angles), $"tick {tick}, playing {playing}");
                camera.Angles.Pitch.ShouldBe(-3f, 0.001f);
                Vector3 moved = new Vector3(camera.Origin.X, camera.Origin.Y, camera.Origin.Z) - new Vector3(100f, 200f, 65f);
                Vector3.Distance(moved, moments.Shake.Offset).ShouldBeLessThan(0.001f);
                most = MathF.Max(most, moved.Length());
            }
        }

        most.ShouldBeGreaterThan(1f, "the control: it shook");
        eyes.RecorderPunch.ShouldBe(new Vector3(-3f, 0.5f, 2f));
    }

    /// <summary>A demo opened with the install's facts, whose client reads <c>tf_spectate_pyrovision</c> from <paramref name="pyrovision"/>.</summary>
    private static DemoMoments Spectating(byte[] demo, Func<string?> pyrovision, Func<int>? jumps = null)
    {
        StudioModelFacts facts = new(_ => null);
        DemoMoments moments = OpenedDemo.Moments(
            demo,
            () => new ClientEntityList(_ => false)
            {
                Install = () => facts,
                ClientConVars = name => name == LocalVisionFlags.SpectatePyrovision ? pyrovision() : null,
            },
            jumps);
        moments.ClassModels = () => playerClass => $"models/class{playerClass}.mdl";
        return moments;
    }

    /// <summary>One frame as the presenter draws it: run, then rendered with its view's gates.</summary>
    private static void Show(DemoMoments moments, double tick)
    {
        moments.Run(tick, playing: true);
        moments.Playback.Render(ViewGates.Drawn);
    }

    /// <summary>One frame a tick, from one past <paramref name="from"/> to <paramref name="tick"/>.</summary>
    private static void Play(DemoMoments moments, int from, int tick)
    {
        for (int drawn = from + 1; drawn <= tick; drawn++)
        {
            Show(moments, drawn);
        }
    }

    /// <summary>What the second corpse wears in the frame drawn.</summary>
    private static List<string> Worn(DemoMoments moments)
    {
        List<SceneProp> props = [];
        moments.PropsInto(props);
        return [.. props.Where(prop => prop.AttachedTo == RagdollProps.FirstCorpseEntityIndex + 1).Select(prop => prop.ModelPath)];
    }

    /// <summary>The first tick with entities.</summary>
    private const int FirstEntityTick = 100;

    /// <summary>
    /// **A corpse's gear takes the flags the render before it computed, and keeps them** (`cdll_client_int.cpp:2151`;
    /// `c_tf_player.cpp:8080-8087`, `:10219`, `:10232`): the client reads <c>tf_spectate_pyrovision</c> in its
    /// `UpdateLocalPlayerVisionFlags`, and the corpse copies the model that render chose. The cvar flipped after the corpse
    /// changes nothing.
    /// </summary>
    /// <param name="cvar">The cvar until the corpse is made; the other after.</param>
    /// <param name="expected">The hat drawn.</param>
    [TestCase("1", SyntheticPlayer.CorpsePyroHat)]
    [TestCase("0", SyntheticPlayer.CorpseHat)]
    public void PropsInto_ACorpsesHat_TakesTheRenderBeforeItAndKeepsIt(string cvar, string expected)
    {
        string? store = cvar;
        DemoMoments moments = Spectating(SpectatedPyroHat(), () => store);
        using DemoPlayback playback = moments.Playback;

        Play(moments, 0, SecondCorpseTick + 1);
        List<string> made = Worn(moments);
        store = cvar == "1" ? "0" : "1";
        Show(moments, SecondCorpseTick + 2);

        made.ShouldBe([SyntheticPlayer.CorpseSecondHat, expected]);
        Worn(moments).ShouldBe(made);
    }

    /// <summary>
    /// **A rewind replays with the cvar as it is now** (TF2's rewind restarts the file; D270): played past the corpse with 0,
    /// set to 1, rewound before it and played on, the remade corpse wears the override, as a playthrough with 1 draws it.
    /// The control is the corpse before the rewind, the wire's hat.
    /// </summary>
    [Test]
    public void PropsInto_ACorpseRemadeByARewind_TakesTheCvarOfTheReplay()
    {
        string? store = "0";
        int jumps = 0;
        DemoMoments moments = Spectating(SpectatedPyroHat(), () => store, () => jumps);
        using DemoPlayback playback = moments.Playback;
        Play(moments, 0, SecondCorpseTick + 1);
        List<string> before = Worn(moments);
        store = "1";
        jumps++;

        Play(moments, SecondCorpseTick - 3, SecondCorpseTick + 1);

        before.ShouldBe([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpseHat]);
        Worn(moments).ShouldBe([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePyroHat]);
    }

    /// <summary>
    /// **A jump forward to a corpse not yet drawn** renders the way there with the cvar at the jump: played to 101 with 0,
    /// set to 1, then jumped past the corpse, it wears the override.
    /// </summary>
    [Test]
    public void PropsInto_AJumpPastAnUndrawnCorpse_TakesTheCvarOfTheLanding()
    {
        string? store = "0";
        int jumps = 0;
        DemoMoments moments = Spectating(SpectatedPyroHat(), () => store, () => jumps);
        using DemoPlayback playback = moments.Playback;
        Play(moments, 0, FirstEntityTick + 1);
        store = "1";
        jumps++;

        Show(moments, SecondCorpseTick + 2);

        Worn(moments).ShouldBe([SyntheticPlayer.CorpseSecondHat, SyntheticPlayer.CorpsePyroHat]);
    }

    /// <summary>
    /// **A spy whose death ends his disguise has his gear validated again by his corpse's own frame** (round 4, item 4):
    /// his `OnDataChanged` runs `UpdateWearables` (<c>c_tf_player.cpp:4591-4597</c>) after that frame's `OnRenderStart`
    /// (<c>cdll_client_int.cpp:2151</c>) and before the corpse copies the models, so <c>tf_spectate_pyrovision</c> turned on
    /// by the frame reading the death reaches the hat. The control: a player who was not disguised keeps the render before.
    /// </summary>
    /// <param name="disguised">Whether he died disguised, the death clearing it.</param>
    /// <param name="expected">The hat drawn.</param>
    [TestCase(true, SyntheticPlayer.CorpsePyroHat)]
    [TestCase(false, SyntheticPlayer.CorpseHat)]
    public void PropsInto_ACorpseWhoseDeathEndsADisguise_TakesItsOwnFramesCvar(bool disguised, string expected)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            8, string.Empty, disguised: disguised, disguiseClass: 3, gear: true, pyroHat: true, recorderTeam: 1, undisguisedLater: true,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(105, 0f), (110, 0f)]);
        string? store = "0";
        DemoMoments moments = Spectating(demo, () => store);
        using DemoPlayback playback = moments.Playback;
        Play(moments, 0, SecondCorpseTick - 1);
        store = "1";

        Play(moments, SecondCorpseTick - 1, SecondCorpseTick + 1);

        Worn(moments).ShouldBe([SyntheticPlayer.CorpseSecondHat, expected]);
    }

    /// <summary>
    /// The watcher's own corpse cvars reach the corpses (B964, B975): `cl_ragdoll_fade_time` is the made corpse's, and with it 0 one
    /// not in view is gone a frame after it is made; `cl_ragdoll_forcefade` begins its fade. The control: neither set.
    /// </summary>
    [TestCase(null, false, true, false)]
    [TestCase("0", false, false, false)]
    [TestCase(null, true, false, true)]
    public void PropsInto_TheWatchersCorpseCvars_ReachTheCorpse(string? fadeTime, bool forced, bool lies, bool dropsDecals)
    {
        StudioModelFacts facts = new(_ => null);
        DemoMoments moments = OpenedDemo.Moments(
            SpectatedPyroHat(),
            () => new ClientEntityList(_ => false)
            {
                Install = () => facts,
                ClientConVars = name => name == SceneRagdoll.FadeTimeConVar ? fadeTime : null,
            });
        moments.ClassModels = () => playerClass => $"models/class{playerClass}.mdl";
        moments.ForcesCorpseFade = () => forced;
        using DemoPlayback playback = moments.Playback;

        SceneProp? Body(int tick)
        {
            Show(moments, tick);
            List<SceneProp> props = [];
            moments.PropsInto(props);
            return props.Find(static prop => prop.EntityIndex == RagdollProps.FirstCorpseEntityIndex + 1);
        }

        Play(moments, 0, SecondCorpseTick - 1);
        Body(SecondCorpseTick).ShouldNotBeNull("it is drawn the frame it is made").Pose.DropsDecals.ShouldBe(dropsDecals);
        moments.Corpses[1].FadeTime.ShouldBe(fadeTime is null ? 15f : 0f);

        (Body(SecondCorpseTick + 1) is not null).ShouldBe(lies);
    }

    /// <summary>
    /// **Asked for the corpse's own creation**, whatever tick is drawn: <see cref="RagdollProps.Fill"/> resolves the gear with
    /// the flags of the corpse's creation, not of the frame.
    /// </summary>
    [Test]
    public void Fill_ACorpseDrawnLater_AsksForItsFirstTicksFlags()
    {
        SceneRagdoll corpse = PlayedDemo.Build(SpectatedPyroHat()).Corpses[1];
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

    /// <summary>
    /// **A drawn frame's models are its render's flags'** (D295; `cdll_client_int.cpp:2151`, `c_baseanimating.cpp:3194-3196`):
    /// a Demoman's bombs, worn beside Pyroland goggles, are resolved by the frame's flags to the Pyroland bottle. The
    /// control: a hat no row translates stays itself.
    /// </summary>
    /// <param name="model">The wearable's own model.</param>
    /// <param name="expected">The model the scene resolves.</param>
    [TestCase("models/player/items/demo/demo_bombs.mdl", "models/player/items/all_class/mtp_bottle_demo.mdl")]
    [TestCase("models/player/items/plain_hat.mdl", "models/player/items/plain_hat.mdl")]
    public void PropsInto_AWearableUnderPyrovision_ResolvesByTheFramesFlags(string model, string expected)
    {
        const string Bottle = "models/player/items/all_class/mtp_bottle_demo.mdl";
        const int Goggles = 7777;
        string[] models = [string.Empty, model, Bottle];
        RecordingWeaponFacts facts = new(null, models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal))
        {
            Pyrovision = new HashSet<int> { Goggles },
        };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.WearableClass,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (Goggles, SyntheticAnimatingProp.WatcherSlot),
            },
            [.. Enumerable.Range(0, 20).Select(tick => (tick, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null))]);
        DemoMoments moments = OpenedDemo.Moments(demo, () => new ClientEntityList(_ => false, facts.FactsOf) { Install = () => facts });
        using DemoPlayback playback = moments.Playback;
        Play(moments, 0, 10);
        List<SceneProp> props = [];
        moments.PropsInto(props);

        MomentScene.ValidateModels(props, [], moments.Vision);

        props.Single(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex).ModelPath.ShouldBe(expected);
    }

    /// <summary>
    /// D279, B1063: a pause in the middle of a gibbed man's fall holds each piece and the loose prop beside him to the bit, frame after frame, and still once the
    /// walk behind has read the whole demo, which was when a paused piece jumped.
    /// </summary>
    [Test]
    public void PropsInto_APauseAsPiecesFall_HoldsEachWhereItWasWhateverTheWalkReaches()
    {
        const int Paused = LoosePropFixture.Death + 12;
        CorpseBodies whole = LoosePropFixture.Bodies();
        PhysicsBreakPiece[] broken = [new("shard", 0f, 10f), new("shard", 0f, 10f), new("shard", 0f, 10f)];
        ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent(), LoosePropFixture.Spawn(4f, 20f)) with
        {
            Corpses = new CorpseBodies { Geometry = whole.Geometry, ClassModels = whole.ClassModels, Gibs = _ => broken },
        };
        DemoMoments moments = OpenedDemo.Moments(
            LoosePropFixture.DemoOfADeath(60f, 200f, gib: true), () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level) });
        using DemoPlayback playback = moments.Playback;
        CorpsePhysics drawing = new() { Source = () => ClientPhysics.Of(playback.Host) };

        Play(moments, 0, Paused);
        (int, System.Numerics.Vector3, float, float)[] held = Pieces(playing: true);
        held.Length.ShouldBe(4, "three pieces and the can");
        for (int frame = 0; frame < 5; frame++)
        {
            Pieces(playing: false).ShouldBe(held);
        }

        playback.WalkAhead().Wait();
        playback.WalkedTick.ShouldBeGreaterThan(Paused, "the control: the walk went past the pause");
        for (int frame = 0; frame < 5; frame++)
        {
            Pieces(playing: false).ShouldBe(held);
        }

        Show(moments, Paused + 1);
        Pieces(playing: true, Paused + 1).Intersect(held).Select(static one => one.Item1).ShouldBe([-1], "the control: the pieces were falling, beside a can that lay still");

        // A step back is a seek of one tick: the snapshot before it, played on to it.
        Show(moments, Paused);
        Pieces(playing: true).ShouldBe(held);

        // The drawing keeps nothing of a client a seek has left: one ragdoll would keep its whole environment.
        AnimatingEntity posed = new(new SkeletonPose([], static (_, _, _, _) => []), new BoneFrameCounter());
        drawing.Advance([new CorpseRequest(ClientPhysics.Of(playback.Host)!.Corpses.Bodies.Keys.First(), posed)], playback.Host.CurTime);
        drawing.Kept.ShouldBe(1, "the control");
        Show(moments, Paused - 1);
        drawing.Advance([], playback.Host.CurTime);
        drawing.Kept.ShouldBe(0);

        (int, System.Numerics.Vector3, float, float)[] Pieces(bool playing, double tick = Paused)
        {
            moments.Run(tick, playing);
            drawing.Advance([.. ClientPhysics.Of(playback.Host)!.Corpses.Bodies.Keys.Select(static piece => new CorpseRequest(piece, null))], playback.Host.CurTime);
            List<SceneProp> props = [];
            moments.PropsInto(props);
            ScenePose can = props.Single(static prop => prop.EntityIndex == ClientProps.FirstEntityIndex).Pose;
            return
            [
                .. drawing.Placements.OrderBy(static at => at.Key).Select(static at => (at.Key, at.Value.Origin, at.Value.Angles.Pitch, at.Value.Angles.Yaw)),
                (-1, new System.Numerics.Vector3(can.X, can.Y, can.Z), can.Pitch, can.Yaw),
            ];
        }
    }

    /// <summary>A map's loose prop is among what is drawn (B1037), and a jump to a tick, forward or back, finds it where playing there does (D270).</summary>
    [TestCase(15)]
    [TestCase(200)]
    public void PropsInto_AMapsLooseProp_IsWherePlayingThereLeavesIt(int tick)
    {
        SceneProp played = Drawn(moments => Play(moments, 0, tick));

        played.ModelPath.ShouldBe(LoosePropFixture.Can);
        played.Pose.Z.ShouldBeInRange(0f, 59f, "it has fallen");
        Drawn(moments => Show(moments, tick)).Pose.ShouldBe(played.Pose);
        Drawn(moments =>
        {
            Play(moments, 0, 300);
            Show(moments, tick);
        }).Pose.ShouldBe(played.Pose);

        static SceneProp Drawn(Action<DemoMoments> to)
        {
            ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent(), LoosePropFixture.Spawn(0f, 60f));
            DemoMoments moments = OpenedDemo.Moments(
                LoosePropFixture.Demo(), () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level) });
            using DemoPlayback playback = moments.Playback;
            to(moments);
            List<SceneProp> props = [];
            moments.PropsInto(props);
            return props.Single(static prop => prop.EntityIndex == ClientProps.FirstEntityIndex);
        }
    }

    private static float? DrawnX(DemoMoments moments, double tick, bool playing = true)
    {
        List<SceneProp> props = [];
        moments.Run(tick, playing);
        moments.PropsInto(props);
        return props.SingleOrDefault(prop => prop.EntityIndex == Prop)?.Pose.X;
    }

    /// <summary>
    /// D217, above the engine: a player entering with no team is drawn with the first team the demo states, once the walk
    /// ahead has read it, and never with a later one. The control is the client before the walk: no team, as TF2 has him.
    /// </summary>
    [Test]
    public void PlayersInto_PlayerEntersBeforeTheirTeamIsStated_ReadsTheFirstStatedTeam()
    {
        DemoMoments moments = OpenedDemo.Moments(
            SyntheticPlayer.DemoOfALateTeam(0.015f, (10, null), (20, SceneTeams.Blu), (30, SceneTeams.Red)));
        using DemoPlayback playback = moments.Playback;
        List<ScenePlayer> players = [];

        int? TeamAt(double tick)
        {
            moments.Run(tick, playing: true);
            moments.PlayersInto(players);
            return players.ShouldHaveSingleItem().Team;
        }

        TeamAt(12d).ShouldBeNull("the control: nothing walked");

        while (playback.WalkedRoster is null)
        {
            playback.WalkFrame();
        }

        (TeamAt(13d), TeamAt(24d), TeamAt(34d)).ShouldBe((SceneTeams.Blu, SceneTeams.Blu, SceneTeams.Red));
    }

    /// <summary>
    /// The list every camera shares is filled again only when it would differ: when the host has moved, and when the walk ahead
    /// has read a team the frame already drawn lacks.
    /// </summary>
    [Test]
    public void Players_AskedAgain_AreRefilledWhenTheHostMovesOrTheWalkStatesATeam()
    {
        DemoMoments moments = OpenedDemo.Moments(
            SyntheticPlayer.DemoOfALateTeam(0.015f, (10, null), (20, SceneTeams.Blu), (30, SceneTeams.Red)));
        using DemoPlayback playback = moments.Playback;
        moments.Players().ShouldBeEmpty("nothing has run");
        moments.Run(12d, playing: true);
        moments.Players().ShouldHaveSingleItem().Team.ShouldBeNull("the control: nothing walked");
        long builds = playback.Host.PlayersBuilds;

        // A list refilled under a walk of it throws, so asking again inside one must not refill.
        foreach (ScenePlayer player in moments.Players())
        {
            moments.Players().ShouldHaveSingleItem().EntityIndex.ShouldBe(player.EntityIndex);
        }

        playback.Host.PlayersBuilds.ShouldBe(builds, "the same frame is built once");

        while (playback.WalkedRoster is null)
        {
            playback.WalkFrame();
        }

        moments.Players().ShouldHaveSingleItem().Team.ShouldBe(SceneTeams.Blu, "with no frame run between");
        moments.Run(34d, playing: true);
        moments.Players().ShouldHaveSingleItem().Team.ShouldBe(SceneTeams.Red);
    }

    /// <summary>A played frame's prop stands where the client's entity does, to the bit, at every fraction of a tick.</summary>
    [Test]
    public void PropsInto_APlayedProp_IsDrawnWhereTheHostHoldsIt()
    {
        DemoMoments moments = OpenedDemo.Moments(Stepping());
        using DemoPlayback playback = moments.Playback;
        List<(float? Drawn, float Host)> frames = [];

        for (double tick = 12d; tick < 30d; tick += 0.6)
        {
            float? drawn = DrawnX(moments, tick);
            frames.Add((drawn, playback.Host.Entities!.Get(Prop)!.Origin[0]));
        }

        frames.ShouldAllBe(frame => frame.Drawn != null && BitConverter.SingleToInt32Bits(frame.Drawn.Value) == BitConverter.SingleToInt32Bits(frame.Host));
    }

    /// <summary>
    /// Only an entity in the render list is drawn (`UpdateVisibility`, `c_baseentity.cpp:1370`): one taken out, here by making
    /// it dormant (`SetDormant`, `:4015-4024`), is not.
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void PropsInto_AnEntityOutOfTheRenderList_IsNotDrawn(bool dormant, bool drawn)
    {
        DemoMoments moments = OpenedDemo.Moments(Stepping());
        using DemoPlayback playback = moments.Playback;
        DrawnX(moments, 12d).ShouldNotBeNull();
        if (dormant)
        {
            ClientEntityList.NotifyShouldTransmit(playback.Host.Entities!.Get(Prop)!, transmit: false);
        }

        (DrawnX(moments, 12.6d) is not null).ShouldBe(drawn);
    }

    /// <summary>
    /// With no packet between two asks an entity's prop is handed back as it was, the object included, until something its
    /// client keeps has changed: each of those changes makes a new one.
    /// </summary>
    [Test]
    public void PropsInto_WithNoPacketBetween_IsTheSamePropUntilTheClientsHalfChanges()
    {
        DemoMoments moments = OpenedDemo.Moments(Stepping());
        using DemoPlayback playback = moments.Playback;
        DrawnX(moments, 12d).ShouldNotBeNull();
        ClientEntity entity = playback.Host.Entities!.Get(Prop)!;
        SceneProp first = Drawn();

        Drawn().ShouldBeSameAs(first);

        // The shortcut is only for a table unedited since: any edit may change what another entity's handles resolve to.
        DrawnProp kept = entity.Drawn.ShouldNotBeNull();
        long edits = playback.Host.Table!.Edits;
        kept.Stands(entity, entity.Received!, edits, entity.Placement, kept.RecorderTeam).ShouldBeTrue();
        kept.Stands(entity, entity.Received!, edits + 1, entity.Placement, kept.RecorderTeam).ShouldBeFalse();

        entity.ModelPath = "models/other.mdl";
        SceneProp model = Drawn();
        model.ModelPath.ShouldBe("models/other.mdl");
        Drawn().ShouldBeSameAs(model);

        entity.EffectsReceived++;
        SceneProp effects = Drawn();
        effects.EffectsReceived.ShouldBe(entity.EffectsReceived);

        entity.Collision = new SceneCollision(6, 4, 1);
        Drawn().Collision.ShouldBe(entity.Collision);

        entity.Origin[0] += 5f;
        Drawn().Pose.X.ShouldBe(entity.Origin[0]);

        SceneProp Drawn()
        {
            List<SceneProp> props = [];
            moments.PropsInto(props);
            return props.Single(prop => prop.EntityIndex == Prop);
        }
    }

    /// <summary>
    /// D284, D292: a jump the walk ahead has yet to reach holds the frame drawn until the walk passes it, paused or playing,
    /// and is taken once: the next frame, five ticks on, is one played frame. B931: the same distance played, with no jump,
    /// is one frame at once, the control.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Run_FarAheadOfTheWalk_HoldsTheFrameDrawnOnlyForAJump(bool jump, bool pausedFirst)
    {
        int jumps = 0;
        DemoMoments moments = OpenedDemo.Moments(Stepping(), jumps: () => jumps);
        using DemoPlayback playback = moments.Playback;
        float? before = DrawnX(moments, 5d);
        playback.WalkFrame().ShouldBeTrue();
        jumps += jump ? 1 : 0;

        if (!jump)
        {
            DrawnX(moments, 30d).ShouldNotBeNull().ShouldBe(560f, 0.1f);
            return;
        }

        if (pausedFirst)
        {
            DrawnX(moments, 30d, playing: false);
        }

        int waiting = playback.RecordedFrames;
        DrawnX(moments, 30d).ShouldBe(before);
        DrawnX(moments, 30d).ShouldBe(before, "still waiting: the jump is kept until it lands");
        playback.RecordedFrames.ShouldBe(waiting, "a waiting jump runs no frame");

        while (playback.WalkFrame())
        {
            // The walk, stepped to `dem_stop`.
        }

        DrawnX(moments, 30d).ShouldNotBeNull().ShouldBe(560f, 0.1f);
        int landed = playback.RecordedFrames;
        DrawnX(moments, 35d);
        playback.RecordedFrames.ShouldBe(landed + 1, "the jump is taken once: the next frame is played");
    }

    /// <summary>
    /// **A seek held before its pre-roll moves nothing** (D292): the frame drawn stands, and the jump is left for the first
    /// show after it.
    /// </summary>
    [Test]
    public void Run_AJumpWhileASeekHolds_LeavesTheJumpForTheShowAfterIt()
    {
        int jumps = 0;
        DemoMoments moments = OpenedDemo.Moments(Stepping(), jumps: () => jumps);
        using DemoPlayback playback = moments.Playback;
        DrawnX(moments, 30d);
        double drawn = playback.Host.DrawnTick;
        jumps++;
        moments.SeekHolds = true;

        DrawnX(moments, 20d);
        double held = playback.Host.DrawnTick;
        moments.SeekHolds = false;
        DrawnX(moments, 20d);

        held.ShouldBe(drawn);
        playback.Host.DrawnTick.ShouldBeInRange(19.99d, 20.01d);
    }

    /// <summary>
    /// A paused frame draws the prop at its last received position (B399, B944): 400 at tick 20, not the 360 drawn playing
    /// two ticks behind. The viewer's pause plays nothing (D279): the frame after it draws what a playthrough with no pause
    /// draws, the control.
    /// </summary>
    [Test]
    public void PropsInto_APausedFrame_IsTheLastReceivedAndPlaysNothing()
    {
        DemoMoments moments = OpenedDemo.Moments(Stepping());
        DemoMoments straight = OpenedDemo.Moments(Stepping());
        using DemoPlayback playback = moments.Playback;
        using DemoPlayback control = straight.Playback;

        float? playing = DrawnX(moments, 20d);
        float? paused = DrawnX(moments, 20d, playing: false);
        DrawnX(straight, 20d);

        // A twentieth on the playing frame: the float render clock near 15 s (0.0102 units measured).
        playing.ShouldNotBeNull().ShouldBe(360f, 0.05f);
        paused.ShouldBe(400f);
        DrawnX(moments, 20.6d).ShouldBe(DrawnX(straight, 20.6d));
    }

    /// <summary>
    /// A pause between ticks asks for the whole tick behind the moment drawn (`ClientFrameTime.Of`; B944 review 1), and a
    /// paused show may ask for another tick altogether, behind or ahead (B944 review 2): TF2 draws the frame it stopped on
    /// and runs nothing, so the client holds it. The control is a playthrough with no pause: the frame after it draws the
    /// same bits, and the pause adds no frame to the record.
    /// </summary>
    /// <param name="tick">The tick the paused show asks for.</param>
    [TestCase(20d)]
    [TestCase(19d)]
    [TestCase(21d)]
    public void PropsInto_APausedShowBetweenTicks_HoldsTheFrameDrawnAndReplaysNothing(double tick)
    {
        DemoMoments moments = OpenedDemo.Moments(Stepping());
        DemoMoments straight = OpenedDemo.Moments(Stepping());
        using DemoPlayback playback = moments.Playback;
        using DemoPlayback control = straight.Playback;
        DrawnX(moments, 20d);
        DrawnX(moments, 20.6d);
        DrawnX(straight, 20d);
        DrawnX(straight, 20.6d);
        int frames = playback.RecordedFrames;
        double drawn = playback.Host.DrawnTick;

        float? paused = DrawnX(moments, tick, playing: false);

        paused.ShouldBe(400f);
        playback.RecordedFrames.ShouldBe(frames, "a paused frame runs nothing");
        playback.Host.DrawnTick.ShouldBe(drawn, "nor goes back");
        DrawnX(moments, 21.2d).ShouldBe(DrawnX(straight, 21.2d));
    }

    /// <summary>
    /// A jump while paused moves nothing (B944 review 4, D269): a scrub back to 20 from 30 leaves the client at 30 and the
    /// jump for the first playing show, which replays exactly as many frames as one with no paused show before it.
    /// </summary>
    /// <param name="target">Behind the tick drawn, or the tick drawn.</param>
    [TestCase(20d)]
    [TestCase(30d)]
    public void Run_APausedJump_IsLeftForTheNextPlayingShow(double target)
    {
        int[] replayed = new int[2];
        for (int paused = 0; paused < 2; paused++)
        {
            int jumps = 0;
            DemoMoments moments = OpenedDemo.Moments(Stepping(), jumps: () => jumps);
            using DemoPlayback playback = moments.Playback;
            DrawnX(moments, 30d);
            double drawn = playback.Host.DrawnTick;
            int before = playback.RecordedFrames;
            jumps++;

            if (paused == 1)
            {
                DrawnX(moments, target, playing: false).ShouldBe(600f);
                playback.Host.DrawnTick.ShouldBe(drawn);
                playback.RecordedFrames.ShouldBe(before, "a paused show runs nothing");
            }

            DrawnX(moments, target);

            // Within a hundredth: a replay back lands through the float `host_frametime`, 20.001 here.
            playback.Host.DrawnTick.ShouldBeInRange(target - 0.01d, target + 0.01d);
            replayed[paused] = playback.RecordedFrames - before;
        }

        replayed[1].ShouldBe(replayed[0], "the jump is the playing show's, as with no paused show");
    }

    /// <summary>
    /// A paused read of the tick a jump landed on shows that tick's packet, 400 at 20, whatever rate was played before it
    /// (B954): on some rates here the float frame time stopped the jump a hair short, and the pause showed tick 19's 380.
    /// The control is that some rate does land on the tick rather than past it, or the test proves nothing.
    /// </summary>
    [Test]
    public void PropsInto_APausedReadOfAJumpToAWholeTick_IsThatTicksPacket()
    {
        int onTheTick = 0;
        for (int rate = 1; rate <= 40; rate++)
        {
            int jumps = 0;
            DemoMoments moments = OpenedDemo.Moments(Stepping(), jumps: () => jumps);
            using DemoPlayback playback = moments.Playback;
            for (double tick = 5d; tick < 10d; tick += rate / 100d)
            {
                DrawnX(moments, tick);
            }

            jumps++;
            DrawnX(moments, 20d);
            onTheTick += Math.Abs(playback.Host.DrawnTick - 20d) < 0.0001 ? 1 : 0;

            DrawnX(moments, 20d, playing: false).ShouldBe(400f, $"at {rate} hundredths, drawn {playback.Host.DrawnTick:R}");
        }

        onTheTick.ShouldBeGreaterThan(0, "every rate landed past the tick: the condition is not reached");
    }

    /// <summary>
    /// A resume on the tick the pause held plays nothing, so nothing steps to give the hold back; the frame gives it back
    /// itself (`DemoPlayback.DrawPaused`; B944 review 2): 360, drawn two ticks behind, not the 400 held.
    /// </summary>
    [Test]
    public void PropsInto_AResumeOnTheHeldTick_DrawsPlayingAgain()
    {
        DemoMoments moments = OpenedDemo.Moments(Stepping());
        using DemoPlayback playback = moments.Playback;
        DrawnX(moments, 20d);
        DrawnX(moments, 20d, playing: false).ShouldBe(400f);

        DrawnX(moments, 20d).ShouldNotBeNull().ShouldBe(360f, 0.05f);
    }

    /// <summary>
    /// A resume into a jump the walk has yet to reach runs no frame, so nothing steps to give a pause's hold back; the
    /// playing show gives it back itself (B944 review 3). The control is the position drawn before the pause.
    /// </summary>
    [Test]
    public void Run_AResumeIntoAWaitingJump_GivesThePauseHoldBack()
    {
        int jumps = 0;
        DemoMoments moments = OpenedDemo.Moments(Stepping(), jumps: () => jumps);
        using DemoPlayback playback = moments.Playback;
        float? interpolated = DrawnX(moments, 5d);
        DrawnX(moments, 5d, playing: false).ShouldNotBe(interpolated, "held at its last received");
        playback.WalkFrame().ShouldBeTrue();
        jumps++;

        DrawnX(moments, 30d).ShouldBe(interpolated);

        moments.JumpWaits(30d).ShouldBeTrue("the control: the jump waits on the walk");
    }

    /// <summary>
    /// The recorder is drawn with the velocity and ground the prediction left on him (`m_vecVelocity` and `m_hGroundEntity`
    /// are predicted fields, `c_baseentity.cpp:498`, `c_baseplayer.cpp:405`): each frame predicts one new command moving him
    /// at 40 units a second, on the ground or off it. The control: with no prediction his velocity is not 40.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PlayersInto_AFramesPrediction_DrawsTheRecordersVelocityAndGround(bool onGround)
    {
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, 0f);
        int sequence = 0;
        DemoMoments moments = OpenedDemo.Moments(
            demo,
            () => new ClientEntityList(_ => false)
            {
                LocalPrediction = (tick, _, _) => new PredictedFrame(
                    [new PredictedCommand(tick, (0f, 0f, 0f), ++sequence, (40f, 0f, 0f)) { OnGround = onGround }]),
            },
            view: true);
        DemoMoments unpredicted = OpenedDemo.Moments(demo, view: true);
        using DemoPlayback playback = moments.Playback;
        using DemoPlayback control = unpredicted.Playback;

        ScenePlayer recorder = Recorder(moments);

        Recorder(unpredicted).Velocity.ShouldNotBe((40f, 0f, 0f));
        (recorder.Velocity, recorder.GroundEntity is not null).ShouldBe(((40f, 0f, 0f), onGround));

        static ScenePlayer Recorder(DemoMoments moments)
        {
            moments.Run(105d, playing: true);
            return moments.Players().Single(player => player.EntityIndex == 1);
        }
    }

    /// <summary>
    /// **The recorder's feet turn per frame, inside a tick** (B450): the engine converges them by
    /// <c>gpGlobals-&gt;frametime</c> from <c>EyeAngles()</c> (<c>multiplayer_animstate.cpp:1759</c>,
    /// <c>c_tf_player.cpp:4279-4284</c>), the local player's recorded view angles. Moving, the goal is the eye
    /// (<c>:1716-1720</c>); a goal over 60 degrees away saturates the rate at 720 a second (<c>:1804-1805</c>), so half a
    /// tick at 0.015 turns them 5.4 degrees. The control: his yaw held at zero, where the feet already are, within the
    /// 12-bit eye yaw's step (360 / 4096 = 0.088).
    /// </summary>
    /// <param name="localYawPerTick">Degrees his recorded view turns a tick, from zero at tick 100.</param>
    /// <param name="turned">Degrees the feet turn in half a tick.</param>
    /// <param name="within">The tolerance.</param>
    [TestCase(20f, 5.4f, 0.001f)]
    [TestCase(0f, 0f, 0.088f)]
    public void Run_TwoFramesInsideATick_TurnsTheRecordersFeetByTheFrameTime(float localYawPerTick, float turned, float within)
    {
        SyntheticInstall install = new();
        DemoMoments moments = OpenedDemo.Moments(
            SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, localYawPerTick, animated: true),
            () => new ClientEntityList(_ => false, install.FactsOf) { ClassModel = SyntheticInstall.ClassModel },
            view: true);
        using DemoPlayback playback = moments.Playback;

        // The first frame lands on its tick's end, so the two compared follow it.
        moments.Run(105d, playing: true);
        float start = Feet(107.25d);
        float later = Feet(107.75d);

        MathF.IEEERemainder(later - start, 360f).ShouldBe(turned, within);

        float Feet(double tick)
        {
            moments.Run(tick, playing: true);
            return playback.Host.Entities.ShouldNotBeNull().Get(1).ShouldNotBeNull().AnimState.ShouldNotBeNull().Feet.Current;
        }
    }
}
