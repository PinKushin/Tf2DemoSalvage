using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `ValidateModelIndex` at the DRAW (B873 review 6, items 2-3): the scene rewrites a drawn prop's model with the frame's
/// vision flags, and the moment source reads the watcher's `tf_spectate_pyrovision` every frame — no decode.
/// </summary>
public sealed class ValidateModelsWiringTests
{
    private const string Wire = "models/items/ammopack_large.mdl";

    private const string PyroModel = "models/items/ammopack_large_bday.mdl";

    /// <summary>
    /// **The drawn prop takes the override of the frame's flags** (`c_baseanimating.cpp:3194-3196`): its model and its kind
    /// both. The control: the same prop under a frame without Pyrovision keeps its own, and a prop with no choices is left
    /// as it was.
    /// </summary>
    /// <param name="vision">The frame's `g_nLocalPlayerVisionFlags`.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(VisionModels.PyroFlag, PyroModel)]
    [TestCase(0, Wire)]
    public void ValidateModels_APickupWithAPyroOverride_IsDrawnByTheFramesFlags(int vision, string expected)
    {
        List<SceneProp> drawn =
        [
            new(1, Wire, SceneModelKind.Studio, default, Vision: new VisionModels(null, PyroModel, null, null, null, null)),
            new(2, Wire, SceneModelKind.Studio, default),
        ];

        MomentScene.ValidateModels(drawn, [], new VisionFrame(vision, vision, new ConVarPlayback()));

        drawn.ShouldSatisfyAllConditions(
            () => drawn[0].ModelPath.ShouldBe(expected),
            () => drawn[0].Kind.ShouldBe(SceneModelKind.Studio),
            () => drawn[1].ModelPath.ShouldBe(Wire, "the control: no choices"));
    }

    /// <summary>
    /// **An override whose index the precache lacks is the NULL pointer** (`SetModelByIndex` of an unknown index; B873
    /// review 7, item 7): drawn as "" under the flag, the wire without it.
    /// </summary>
    /// <param name="vision">The frame's flags.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(VisionModels.PyroFlag, "")]
    [TestCase(0, Wire)]
    public void ValidateModels_APickupWithAnUnprecachedOverride_IsTheNullPointerUnderTheFlag(int vision, string expected)
    {
        List<SceneProp> drawn = [new(1, Wire, SceneModelKind.Studio, default, Vision: new VisionModels(null, string.Empty, null, null, null, null))];

        MomentScene.ValidateModels(drawn, [], new VisionFrame(vision, vision, new ConVarPlayback()));

        drawn[0].ModelPath.ShouldBe(expected);
    }

    /// <summary>
    /// **An unchanged sample validated to the same model is handed last frame's copy** (B873 review 7, S5): the sample is
    /// cached by its track, so a second frame allocates nothing for it. The control: the next frame without Pyrovision
    /// draws the wire again, and the frame after with Pyro makes a new copy, the old one dropped.
    /// </summary>
    [Test]
    public void ValidateModels_AnUnchangedSampleNextFrame_ReusesItsCopy()
    {
        SceneProp sample = new(1, Wire, SceneModelKind.Studio, default, Vision: new VisionModels(null, PyroModel, null, null, null, null));
        ValidatedProps validated = new();
        VisionFrame pyro = new(VisionModels.PyroFlag, VisionModels.PyroFlag, new ConVarPlayback());

        SceneProp first = Validated(sample, pyro, validated);
        SceneProp second = Validated(sample, pyro, validated);
        SceneProp plain = Validated(sample, new VisionFrame(0, 0, new ConVarPlayback()), validated);
        SceneProp third = Validated(sample, pyro, validated);

        first.ShouldSatisfyAllConditions(
            () => first.ModelPath.ShouldBe(PyroModel),
            () => second.ShouldBeSameAs(first),
            () => plain.ShouldBeSameAs(sample),
            () => third.ShouldNotBeSameAs(first));
    }

    private const string Headset = "models/player/items/all_class/all_class_oculus_soldier.mdl";

    private const string HeadsetOn = "models/player/items/all_class/all_class_oculus_soldier_on.mdl";

    private const int HeadsetItem = 1033;

    /// <summary>
    /// **The TF2VRH draws its `model_player_per_class_alt` while its wearer uses a VR headset**
    /// (`CTFWearable::GetWorldModelIndex`, `tf_item_wearable.cpp:457-471`): `m_bUsingVRHeadset` and the wearer's class pick
    /// the alternate model. The control: the same wearer not using one draws the wire.
    /// </summary>
    /// <param name="usingHeadset">The wearer's `m_bUsingVRHeadset`.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(true, HeadsetOn)]
    [TestCase(false, Headset)]
    public void ValidateModels_TheVrHeadsetWornByAPlayerUsingOne_DrawsTheAlternateModel(bool usingHeadset, string expected)
    {
        List<SceneProp> drawn = [HeadsetProp()];
        ScenePlayer wearer = new(3, 0f, 0f, 0f, Team: 2, Health: 200, PlayerClass: 3) { UsingVRHeadset = usingHeadset };

        MomentScene.ValidateModels(drawn, [wearer], new VisionFrame(0, 0, new ConVarPlayback()), headset: Lookup());

        drawn[0].ModelPath.ShouldBe(expected);
    }

    /// <summary>
    /// **The guards, each against the engine's branch** (`tf_item_wearable.cpp:454-471`):
    /// <list type="bullet">
    /// <item>class 0 still asks: `GetPlayerClass()` returns a member's address, never null, and slot 0 is the first class's;</item>
    /// <item>a creation model of none (index 0) returns `m_nModelIndex` first, so no headset;</item>
    /// <item>a class that is not a `CTFWearable` has no such branch;</item>
    /// <item>no frame (no recording) still runs it, since it reads no vision flag;</item>
    /// <item>an alternate no model table names by the tick is `GetModelIndex`'s -1, the NULL model, drawn as "".</item>
    /// </list>
    /// </summary>
    [Test]
    public void ValidateModels_TheVrHeadsetsGuards_FollowTheEnginesBranch()
    {
        ScenePlayer classless = new(3, 0f, 0f, 0f, Team: 2, Health: 200, PlayerClass: 0) { UsingVRHeadset = true };
        ScenePlayer soldier = classless with { PlayerClass = 3 };
        VisionFrame frame = new(0, 0, new ConVarPlayback());

        string classZero = Drawn(HeadsetProp(), classless, frame, Lookup());
        string noCreationModel = Drawn(HeadsetProp() with { ModelPath = string.Empty }, soldier, frame, Lookup());
        string notAWearable = Drawn(HeadsetProp() with { TfWearable = false }, soldier, frame, Lookup());
        string noFrame = Drawn(HeadsetProp(), soldier, null, Lookup());
        Dictionary<string, int> tables = new() { [HeadsetOn] = 50 };
        string beforeArrival = Drawn(HeadsetProp(), soldier, frame, new HeadsetLookup(AlternateOf, tables, 49));
        string afterArrival = Drawn(HeadsetProp(), soldier, frame, new HeadsetLookup(AlternateOf, tables, 50));

        (classZero, noCreationModel, notAWearable, noFrame, beforeArrival, afterArrival)
            .ShouldBe((HeadsetOnScout, string.Empty, Headset, HeadsetOn, string.Empty, HeadsetOn));
    }

    private static string Drawn(SceneProp prop, ScenePlayer wearer, VisionFrame? frame, HeadsetLookup headset)
    {
        List<SceneProp> drawn = [prop];
        MomentScene.ValidateModels(drawn, [wearer], frame, headset: headset);
        return drawn[0].ModelPath;
    }

    private static SceneProp HeadsetProp() =>
        new(1, Headset, SceneModelKind.Studio, default, AttachedTo: 3, OwnedBy: 3, ItemDefinitionIndex: HeadsetItem, TfWearable: true);

    private static HeadsetLookup Lookup() => new(AlternateOf, null, 0);

    private const string HeadsetOnScout = "models/player/items/all_class/all_class_oculus_scout_on.mdl";

    /// <summary>
    /// **The vision overrides come before the headset** (`C_BaseEntity::ValidateModelIndex`, `c_baseentity.cpp:2494-2532`,
    /// sets an override's model before `CTFWearable`'s `m_nModelIndex` is used): under Pyrovision a Pyro override wins; without
    /// it the headset's alternate model is drawn.
    /// </summary>
    /// <param name="vision">The frame's flags.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(VisionModels.PyroFlag, PyroModel)]
    [TestCase(0, HeadsetOn)]
    public void ValidateModels_TheVrHeadsetWithAPyroOverride_TakesTheOverrideFirst(int vision, string expected)
    {
        List<SceneProp> drawn = [HeadsetProp() with { Vision = new VisionModels(null, PyroModel, null, null, null, null) }];
        ScenePlayer wearer = new(3, 0f, 0f, 0f, Team: 2, Health: 200, PlayerClass: 3) { UsingVRHeadset = true };

        MomentScene.ValidateModels(drawn, [wearer], new VisionFrame(vision, vision, new ConVarPlayback()), headset: Lookup());

        drawn[0].ModelPath.ShouldBe(expected);
    }

    private static string? AlternateOf(int item, int playerClass) => (item, playerClass) switch
    {
        (HeadsetItem, 3) => HeadsetOn,
        (HeadsetItem, 0) => HeadsetOnScout,
        _ => null,
    };

    private static SceneProp Validated(SceneProp sample, VisionFrame frame, ValidatedProps validated)
    {
        List<SceneProp> drawn = [sample];
        MomentScene.ValidateModels(drawn, [], frame, validated);
        return drawn[0];
    }

    /// <summary>
    /// **The moment source reads the watcher's cvar every frame** (`c_tf_player.cpp:8083`; review 6, item 3): a SourceTV
    /// recording's local player is its spectator, so turning `tf_spectate_pyrovision` on between two frames gives the next
    /// frame Pyrovision with no decode, and off takes it away. Review 5 re-decoded the demo instead.
    /// </summary>
    [Test]
    public void VisionFrameAt_TheWatchersCvarChangedBetweenFrames_IsTheNextFramesFlags()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                ["", Wire],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    SourceTv = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 1 } : null,
                },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: new StudioModelFacts(_ => null));
        string? store = "0";
        TimelineMoments moments = new(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? store : null };

        int before = moments.VisionFrameAt(4d, 5d).ShouldNotBeNull().Vision;
        store = "1";
        int after = moments.VisionFrameAt(5d, 6d).ShouldNotBeNull().Vision;
        store = "0";
        int again = moments.VisionFrameAt(6d, 7d).ShouldNotBeNull().Vision;

        (before, after, again).ShouldBe((0, VisionModels.PyroFlag, 0));
    }

    /// <summary>
    /// **A seek's event finds what the playthrough's frame before it drew** (D270, above Valve; B876): an event at 5 heard
    /// from a window the viewer did not play finds the flags a playthrough one frame a tick from the first tick computed
    /// drawing 4 — Pyro, a spectator with `tf_spectate_pyrovision 1`. TF2's skip gave a first open's first read loop the
    /// loading plaque's 0 (B873 review 12, item 8; superseded, its test with it). A timeline with no facts answers none.
    /// </summary>
    [Test]
    public void VisionPlayedBefore_AnEventAtFive_IsWhatThePlaythroughDrewAtFour()
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
                ["", Wire],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    SourceTv = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 1 } : null,
                },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null));
        DemoTimeline timeline = DemoTimeline.Build(demo, models: new StudioModelFacts(_ => null));
        TimelineMoments moments = new(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? "1" : null };
        TimelineMoments played = new(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? "1" : null };
        int? drawnAtFour = played.VisionFrameAt(double.NegativeInfinity, timeline.FirstTick)?.Vision;

        for (int tick = timeline.FirstTick + 1; tick <= 4; tick++)
        {
            drawnAtFour = played.VisionFrameAt(tick - 1, tick)?.Vision;
        }

        SceneGameEvent fired = new(5, "player_death", new Dictionary<string, object?>(), new Dictionary<int, Tf2DemoSalvage.Core.Net.PlayerInfo>()) { Read = 0 };

        (moments.VisionPlayedBefore(fired), drawnAtFour, new TimelineMoments(DemoTimeline.Build(demo)).VisionPlayedBefore(fired))
            .ShouldBe(((int?)VisionModels.PyroFlag, (int?)VisionModels.PyroFlag, (int?)null));
    }

    /// <summary>
    /// **A game event the host reads finds the flags of the render before it** (D283 group G; `cdll_client_int.cpp:2151`):
    /// the frame's packets fire their events before its `OnRenderStart` computes this render's flags, so the host stamps
    /// each with the last render's, the watcher's `tf_spectate_pyrovision` as that render read it. The cvar turns off in the
    /// very frame that reads the event, so a stamp taken from that frame's own render would be 0. The control: off
    /// throughout, 0.
    /// </summary>
    /// <param name="pyrovisionBefore">The cvar until the event is read.</param>
    /// <param name="expected">The event's flags.</param>
    [TestCase(true, VisionModels.PyroFlag)]
    [TestCase(false, 0)]
    public void RunFrame_AGameEvent_IsStampedWithTheRenderBeforeItsRead(bool pyrovisionBefore, int expected)
    {
        byte[] weapon = SyntheticAnimatingProp.Weapon(
            ["", Wire],
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.DynamicPropClass,
                GameRules = true,
                SourceTv = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 1 } : null,
            },
            (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
            (10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null));
        List<DemoCommand> commands =
            [.. DemoCommandReader.Read(weapon.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            commands[^1].Tick + 2,
            new GameEventListMessage([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]),
            new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)7 })));
        DemoHost? hosted = null;
        StudioModelFacts facts = new(_ => null);
        using DemoHost host = new(
            [.. DemoCommandReader.Read(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]).AsMemory(DemoHeader.SizeBytes))],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                Install = () => facts,
                ClientConVars = name => name == LocalVisionFlags.SpectatePyrovision && pyrovisionBefore && hosted!.HudHeard.Events.Count == 0 ? "1" : null,
            });
        hosted = host;

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        (host.HudHeard.Events.ShouldHaveSingleItem().Vision, host.RenderVision.Vision).ShouldBe(((int?)expected, 0));
    }
}
