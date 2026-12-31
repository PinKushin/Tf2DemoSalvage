using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFHudFlagObjectives`, `CTFFlagStatus` and `CTFArrowPanel` (game/client/tf/tf_hud_flagstatus.cpp).</summary>
public sealed class TfHudFlagObjectivesConformanceTests
{
    private static SceneFlag Flag(int status) => new(51, 2, status, false, false, 0, string.Empty, default, 0, 0f);

    private static readonly HudState Local = new(true, true, 0, 125, true, Team: 3, LocalIndex: 1);

    private static HudState Carrying => Local with { CaptureFlags = new SceneFlags([new SceneFlag(51, 2, 1, false, false, 0, string.Empty, default, 1, 0f)], []) };

    private static HudState AtHome => Local with { CaptureFlags = new SceneFlags([Flag(0)], []) };

    /// <remarks>`UpdateStatus` (:794-870), from `flagstatus_update`: `m_bCarryingFlag` set while the local player holds a flag, cleared when it is let go.</remarks>
    [Test]
    public void HandleGameEvent_PickingUpThenDropping_SetsThenClearsCarrying()
    {
        (_, TfHudFlagObjectives panel) = WithOutlineScript();

        FlagStatusUpdate(panel, Carrying, userId: 101);
        bool held = panel.CarryingFlag;
        FlagStatusUpdate(panel, Local with { CaptureFlags = new SceneFlags([Flag(2)], []) }, userId: 0);

        (held, panel.CarryingFlag).ShouldBe((true, false));
    }

    /// <remarks>
    /// :834-838 and :863-868: `FlagOutline` starts once on picking up — `m_bFlagAnimationPlayed` holds it over a second update
    /// — and once more on letting go. Its sequence here animates a marker, so each start is one more active animation.
    /// </remarks>
    [Test]
    public void HandleGameEvent_CarryingTwiceThenDropping_StartsFlagOutlineOnceEach()
    {
        (HudViewport viewport, TfHudFlagObjectives panel) = WithOutlineScript();

        FlagStatusUpdate(panel, Carrying, userId: 101);
        FlagStatusUpdate(panel, Carrying, userId: 101);
        int afterCarry = viewport.Animations.ActiveAnimationCount;
        viewport.Animations.CancelAllAnimations();
        FlagStatusUpdate(panel, Local with { CaptureFlags = new SceneFlags([Flag(2)], []) }, userId: 0);

        (afterCarry, viewport.Animations.ActiveAnimationCount).ShouldBe((1, 1));
    }

    /// <remarks>
    /// :783-792: the local player's own flag counts only when the event names no owner or names them, so an event naming
    /// another player leaves them not carrying while they hold it.
    /// </remarks>
    [Test]
    public void HandleGameEvent_NamingAnotherOwner_PassesOverTheLocalPlayersFlag()
    {
        (_, TfHudFlagObjectives panel) = WithOutlineScript();

        FlagStatusUpdate(panel, Carrying, userId: 202);
        bool namingAnother = panel.CarryingFlag;
        FlagStatusUpdate(panel, Carrying, userId: 0);

        (namingAnother, panel.CarryingFlag).ShouldBe((false, true));
    }

    /// <remarks>`AddTickSignal( GetVPanel(), 250 )` (:380): the flags are handed to their panels 250 ms of real time after it is made.</remarks>
    [Test]
    public void OnTick_WithinTwoHundredFiftyMillisecondsOfBeingMade_HasNotTakenTheFlag()
    {
        (HudViewport viewport, TfHudFlagObjectives panel) = WithOutlineScript();

        Think(viewport, AtHome with { RealTime = 0.249f });
        int early = panel.RedFlag.Entity;
        Think(viewport, AtHome with { RealTime = 0.25f });

        (early, panel.RedFlag.Entity).ShouldBe((0, 51));
    }

    /// <remarks>vgui's tick list reaches a hidden panel (`CVGui::RunFrame`, vgui2.dll `0x18001b200`).</remarks>
    [Test]
    public void OnTick_WhileHidden_StillTakesTheFlag()
    {
        (HudViewport viewport, TfHudFlagObjectives panel) = WithOutlineScript();
        panel.Visible = false;

        Think(viewport, AtHome with { RealTime = 0.25f });

        panel.RedFlag.Entity.ShouldBe(51);
    }

    /// <remarks>
    /// `OnTick` (:537) runs `UpdateStatus` only when a team's panel takes another flag, so picking up the flag it already
    /// holds changes nothing until `flagstatus_update` says so.
    /// </remarks>
    [Test]
    public void OnTick_PickedUpWithoutAnEvent_IsNotCarryingUntilFlagstatusUpdate()
    {
        (HudViewport viewport, TfHudFlagObjectives panel) = WithOutlineScript();

        Think(viewport, AtHome with { RealTime = 0.25f });
        Think(viewport, Carrying with { RealTime = 0.5f });
        bool beforeEvent = panel.CarryingFlag;
        FlagStatusUpdate(panel, Carrying with { RealTime = 0.5f }, userId: 101);

        (beforeEvent, panel.CarryingFlag).ShouldBe((false, true));
    }

    /// <remarks>`CTFArrowPanel`'s own 100 ms tick (:72) picks its material; until then it is the grey compass (:68).</remarks>
    [Test]
    public void OnTick_ArrowWithinAHundredMilliseconds_KeepsTheGreyCompass()
    {
        (HudViewport viewport, _) = WithOutlineScript();
        TfArrowPanel arrow = new(viewport, "Arrow") { Entity = 51 };

        Think(viewport, AtHome with { RealTime = 0.099f });
        string early = arrow.CurrentMaterial;
        Think(viewport, AtHome with { RealTime = 0.1f });

        (early, arrow.CurrentMaterial).ShouldBe(("hud/objectives_flagpanel_compass_grey", "hud/objectives_flagpanel_compass_red"));
    }

    private static void Think(HudViewport viewport, HudState state)
    {
        viewport.Think(state);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
    }

    private static void FlagStatusUpdate(TfHudFlagObjectives panel, HudState state, int userId)
    {
        Dictionary<int, Core.Net.PlayerInfo> roster = new()
        {
            [1] = new Core.Net.PlayerInfo("Me", 101, string.Empty, 1, false, false),
            [2] = new Core.Net.PlayerInfo("Other", 202, string.Empty, 2, false, false),
        };
        Dictionary<string, object?> fields = new() { ["userid"] = userId, ["entindex"] = 51 };

        panel.HandleGameEvent(new HudGameEvent(new SceneGameEvent(0, "flagstatus_update", fields, roster) { Read = 0 }, 1f, [], 1, default, string.Empty, 0), state);
    }

    private static (HudViewport Viewport, TfHudFlagObjectives Panel) WithOutlineScript()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["scripts/hudanimations_manifest.txt"] = Encoding.UTF8.GetBytes("hudanimations_manifest { file scripts/hud.txt }"),
            ["scripts/hud.txt"] = Encoding.UTF8.GetBytes("event FlagOutline { Animate Marker Alpha 255 Linear 0.0 1.0 }"),
        };
        Content.Assets.KeyValuesTree scheme = Content.Assets.KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);
        VguiContext context = new(colours, VguiBorders.Load(scheme, colours, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Read = path => files.GetValueOrDefault(path),
        };
        HudViewport viewport = new() { Context = context };

        _ = new VguiPanel(viewport, "Marker");
        viewport.LoadHudAnimations(context).ShouldBeTrue();
        return (viewport, new TfHudFlagObjectives(viewport));
    }

    /// <remarks>`ApplySchemeSettings` (:401-468).</remarks>
    [TestCase(0, false, "if_no_flags")]
    [TestCase(1, false, "if_hybrid_single")]
    [TestCase(2, true, "if_hybrid if_hybrid_double")]
    [TestCase(1, true, "if_hybrid if_hybrid_single")]
    public void Conditions_ByFlagCountAndHybrid_AreValves(int flags, bool hybrid, string conditions) =>
        string.Join(' ', TfHudFlagObjectives.Conditions(flags, hybrid)!).ShouldBe(conditions);

    [Test]
    public void Conditions_TwoFlagsOnPlainCtf_AreNone() =>
        TfHudFlagObjectives.Conditions(2, false).ShouldBeNull();

    /// <remarks>`CTFFlagStatus::UpdateStatus` (:327).</remarks>
    [TestCase(0, "../hud/objectives_flagpanel_ico_flag_home")]
    [TestCase(1, "../hud/objectives_flagpanel_ico_flag_moving")]
    [TestCase(2, "../hud/objectives_flagpanel_ico_flag_dropped")]
    public void StatusImage_ByStatus_IsValves(int status, string image) =>
        TfFlagStatus.StatusImage(Flag(status)).ShouldBe(image);

    /// <remarks>`UpdateStatus` (:819-833): CTF carries the enemy's flag, attack/defend through resource control the own team's.</remarks>
    [TestCase(0, 2, 3)]
    [TestCase(0, 3, 2)]
    [TestCase(1, 3, 3)]
    [TestCase(4, 2, 2)]
    [TestCase(5, 3, 2)]
    public void CarriedImageTeam_ByTypeAndTeam_IsValves(int type, int localTeam, int team) =>
        TfHudFlagObjectives.CarriedImageTeam(type, localTeam).ShouldBe(team);

    /// <remarks>`CCaptureFlag::GetHudIcon` (entity_capture_flag.cpp:311).</remarks>
    [TestCase("", 3, "../hud/objectives_flagpanel_carried_blue")]
    [TestCase("../hud/x", 0, "../hud/x_red")]
    public void HudIcon_ByIconAndTeam_IsValves(string icon, int team, string image) =>
        TfHudFlagObjectives.HudIcon(icon, team).ShouldBe(image);

    /// <remarks>`GetAngleRotation` (:167): yaw 0 looks down +X; +Y is to the left, so a flag there is -90.</remarks>
    [TestCase(100f, 0f, 0f)]
    [TestCase(0f, 100f, -90f)]
    [TestCase(0f, -100f, 90f)]
    [TestCase(-100f, 0f, 180f)]
    public void AngleRotation_FromYawZero_IsSignedTowardTheRight(float x, float y, float degrees) =>
        TfArrowPanel.AngleRotation((0f, 0f, 0f), (30f, 0f, 0f), (x, y, 50f)).ShouldBe(degrees, 0.01f);

    [TestCase(2, false, "hud/objectives_flagpanel_compass_red")]
    [TestCase(3, true, "hud/objectives_flagpanel_compass_blue_noArrow")]
    [TestCase(0, true, "hud/objectives_flagpanel_compass_grey")]
    public void Material_ByTeamAndCarrier_IsValves(int team, bool carried, string material) =>
        TfArrowPanel.Material(team, carried).ShouldBe(material);

    /// <remarks>tf_hud_objectivestatus.cpp:205-209.</remarks>
    [TestCase(1, 0, false, true)]
    [TestCase(2, 1, false, true)]
    [TestCase(1, 2, false, false)]
    [TestCase(3, 0, true, true)]
    [TestCase(2, 0, false, false)]
    public void FlagsVisible_ByGameAndHudType_FollowsSetVisiblePanels(int gameType, int hudType, bool hybrid, bool visible) =>
        TfHudObjectiveStatus.FlagsVisible(new SceneGameRules(false, 0, false) { GameType = gameType, HudType = hudType, PlayingHybridCtfCp = hybrid }, 4)
            .ShouldBe(visible);

    /// <remarks>tf_hud_objectivestatus.cpp:211-216: the bomb, whatever the game's type, while a wave runs.</remarks>
    [TestCase(4, true)]
    [TestCase(3, true)]
    [TestCase(10, false)]
    [TestCase(5, false)]
    [TestCase(8, false)]
    public void FlagsVisible_InMannVsMachine_IsByTheRound(int round, bool visible) =>
        TfHudObjectiveStatus.FlagsVisible(new SceneGameRules(true, 0, false) { GameType = 7 }, round).ShouldBe(visible);

    /// <remarks>`ApplySchemeSettings` (:435-461).</remarks>
    [TestCase(0, "if_no_flags")]
    [TestCase(1, "if_hybrid_single if_mvm")]
    [TestCase(2, "if_hybrid_double if_mvm")]
    public void Conditions_InMannVsMachine_AreTheBombs(int flags, string conditions) =>
        string.Join(' ', TfHudFlagObjectives.Conditions(flags, false, mannVsMachine: true)!).ShouldBe(conditions);

    /// <remarks>`ApplySchemeSettings` (:401-468): the score boxes are hidden by `if_specialdelivery` (B1354).</remarks>
    [TestCase(0, "if_no_flags if_specialdelivery")]
    [TestCase(1, "if_hybrid_single if_specialdelivery")]
    [TestCase(2, "if_hybrid_single if_specialdelivery")]
    public void Conditions_InSpecialDelivery_AreItsOwn(int flags, string conditions) =>
        string.Join(' ', TfHudFlagObjectives.Conditions(flags, false, specialDelivery: true)!).ShouldBe(conditions);

    /// <summary>In Mann vs. Machine the compass is gray, and near the hatch, while carried, gray and red by turns of a fifth of a second (:88-117).</summary>
    [Test]
    public void OnTick_TheBombNearTheHatch_FlashesWhileItIsCarried()
    {
        HudViewport viewport = new();
        TfArrowPanel arrow = new(viewport, "Arrow") { Entity = 51 };
        HudState far = Carrying with { Rules = new SceneGameRules(true, 0, false), CurTime = 10f };
        HudState near = far with { Rules = far.Rules with { MannVsMachineAlarm = true } };

        // A tick shows what the one before chose.
        Ticks(far, 10f, 10.1f).ShouldBe("gg");
        Ticks(near, 10.2f, 10.3f, 10.41f, 10.5f, 10.62f, 10.7f).ShouldBe("grrggr");
        Ticks(near, 5f, 5.1f).ShouldBe("rg", "a seek back does not stop it");
        Ticks(near with { CaptureFlags = AtHome.CaptureFlags }, 5.3f, 5.4f).ShouldBe("gg");

        string Ticks(HudState state, params float[] times) => string.Concat(times.Select(time =>
        {
            viewport.SetState(state with { CurTime = time });
            arrow.OnTick();
            return arrow.CurrentMaterial.EndsWith("with_red", System.StringComparison.Ordinal) ? 'r' : 'g';
        }));
    }

    /// <summary>The bomb's picture (:329-357): carried, else on the ground.</summary>
    [TestCase(0, "../hud/bomb_dropped")]
    [TestCase(1, "../hud/bomb_carried")]
    [TestCase(2, "../hud/bomb_dropped")]
    public void UpdateStatus_InMannVsMachine_ShowsTheBomb(int status, string image)
    {
        HudViewport viewport = new();
        viewport.SetState(Local with { Rules = new SceneGameRules(true, 0, false) });
        TfFlagStatus panel = new(viewport, "BlueFlag");
        panel.SetEntity(51, [Flag(status)]);

        ((TfImagePanel)panel.FindChildByName("Briefcase")!).ImageName.ShouldBe(image);
    }
}
