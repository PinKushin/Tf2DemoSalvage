using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFHudEscort` (game/client/tf/tf_hud_escort.cpp), `CSimpleControlPoint` (tf_hud_escort.h:101) and `C_TeamTrainWatcher::OnDataChanged`.</summary>
public sealed class TfHudEscortConformanceTests
{
    /// <remarks>`ApplySchemeSettings` (:569-624).</remarks>
    [TestCase(3, false, true, 0, "if_team_blue")]
    [TestCase(2, false, true, 2, "if_team_red if_single_with_hills if_single_with_hills_red")]
    [TestCase(3, true, false, 0, "if_team_blue if_multiple_trains if_multiple_trains_blue if_multiple_trains_bottom")]
    [TestCase(3, true, true, 3, "if_team_blue if_multiple_trains if_multiple_trains_blue if_multiple_trains_top")]
    public void Conditions_ByTeamTrainsAndHills_AreValves(int team, bool multipleTrains, bool topPanel, int hills, string conditions) =>
        string.Join(' ', TfHudEscort.Conditions(team, multipleTrains, topPanel, hills)!).ShouldBe(conditions);

    /// <remarks>`CEscortStatusTeardrop::UpdateBarText` (:257-317), the local player on RED in a running round.</remarks>
    [TestCase(2, 0, false, 4, "#Team_Capture_OwnPoint")]
    [TestCase(0, 3, true, 4, "#Team_Blocking_Capture")]
    [TestCase(3, 2, false, 4, "#Team_Progress_Blocked")]
    [TestCase(0, 0, false, 4, "")]
    [TestCase(0, 0, false, 5, "#Team_Capture_NotNow")]
    [TestCase(2, 3, false, 4, "#Team_Capture_OwnPoint")]
    public void BarText_ByOwnerCapperAndRound_IsValves(int owner, int capping, bool blocked, int roundState, string key)
    {
        HudState state = new(true, true, 0, 125, true, Team: 2, LocalIndex: 1, RoundState: roundState);
        SceneControlPoint point = new(true, owner, capping, 0, false, blocked, 0f, 0f, default, default, default, default, default);

        TfEscortStatusTeardrop.BarText(state, point).ShouldBe(key);
    }

    /// <remarks>:225-235: the local team capping, unblocked, shows the capping image and no text; :248-251 a won round hides it.</remarks>
    [TestCase(4, true, true, false)]
    [TestCase(5, false, false, false)]
    public void SetupForPoint_TheLocalTeamCapping_ShowsCappingWithoutText(int roundState, bool shown, bool capping, bool text)
    {
        VguiPanel owner = new(null, "Owner");
        TfEscortStatusTeardrop teardrop = new(owner);
        SceneControlPoint point = new(true, 3, 2, 0, false, false, 0f, 0f, default, default, default, default, default);
        HudState state = new(true, true, 0, 125, true, Team: 2, LocalIndex: 1, RoundState: roundState,
            Objectives: new SceneObjectives([point], "", new System.Collections.Generic.Dictionary<int, string>()));

        teardrop.SetupForPoint(state, 0);

        (teardrop.Visible, teardrop.FindChildByName("Capping")!.Visible && shown, teardrop.FindChildByName("ProgressText")!.Visible && shown)
            .ShouldBe((shown, capping, text));
    }

    /// <remarks>
    /// `PlayerMayCapturePoint` (tf_gamerules.cpp:16872-16890): a control stun — a stun index, `TF_COND_STUNNED` and
    /// `TF_STUN_CONTROLS` — says stunned; a spy disguised as the own team may still capture, as the enemy may not.
    /// </remarks>
    [TestCase(1 << PlayerConditions.Stunned, 0, 2, 2, "#Cant_cap_stunned")]
    [TestCase(1 << PlayerConditions.Stunned, -1, 2, 2, "")]
    [TestCase(1 << PlayerConditions.Stunned, 0, 1, 2, "")]
    [TestCase(1 << PlayerConditions.Disguised, -1, 0, 3, "#Cant_cap_disguised")]
    [TestCase(1 << PlayerConditions.Disguised, -1, 0, 2, "")]
    public void BarText_StunnedOrDisguised_IsValves(int conditions, int stunIndex, int stunFlags, int disguiseTeam, string key)
    {
        // The local player's own conditions, which `HudStates` copies onto the state.
        PlayerConditions own = new(conditions, 0, 0, 0, 0);
        ScenePlayer local = new ScenePlayer(1, 0f, 0f, 0f, Team: 2, Health: 125, PlayerClass: 8)
        {
            Conditions = own,
            StunIndex = stunIndex,
            StunFlags = stunFlags,
            DisguiseTeam = disguiseTeam,
        };
        HudState state = new(true, true, 0, 125, true, Team: 2, LocalIndex: 1, RoundState: 4, Players: [local], Conditions: own);
        SceneControlPoint point = new(true, 0, 0, 0, false, false, 0f, 0f, default, default, default, default, default);

        TfEscortStatusTeardrop.BarText(state, point).ShouldBe(key);
    }

    [Test]
    public void SetupForPoint_OffEveryPoint_HidesTheTeardrop()
    {
        TfEscortStatusTeardrop teardrop = new(new VguiPanel(null, "Owner")) { Visible = true };
        HudState state = new(true, true, 0, 125, true, Team: 2, LocalIndex: 1, Objectives: new SceneObjectives([], "", new System.Collections.Generic.Dictionary<int, string>()));

        teardrop.SetupForPoint(state, -1);

        teardrop.Visible.ShouldBeFalse();
    }

    /// <remarks>
    /// `CEscortHillPanel::OnTick` (:57-80): the first tick a cycle after the signal is added, then one fade per 750 ms on the
    /// hill the cart is on — a new fade replacing the last — and off it, alpha 64 at once.
    /// </remarks>
    [Test]
    public void OnTick_OnAHillThenOff_FadesOncePerCycleThenSits64()
    {
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = Context() };
        TfEscortHillPanel hill = new(viewport, "hill_panel0") { OnHill = true };

        Think(viewport, 0f);
        int beforeACycle = viewport.Animations.ActiveAnimationCount;
        Think(viewport, 0.8f);
        Think(viewport, 0.9f);
        int afterOneCycle = viewport.Animations.ActiveAnimationCount;
        Think(viewport, 1.6f);
        int afterTwo = viewport.Animations.ActiveAnimationCount;
        hill.OnHill = false;
        Think(viewport, 2.4f);

        (beforeACycle, afterOneCycle, afterTwo, hill.GetFloat("alpha")).ShouldBe((0, 1, 1, 64f));
    }

    /// <remarks>
    /// `AddTickSignal( GetVPanel(), 100 )` (:450) and `OnTick` (:744-766): the cart is placed at `m_flProgress` on the 100 ms
    /// tick, so between ticks it stays where the last one put it.
    /// </remarks>
    [Test]
    public void OnTick_WithinAHundredMillisecondsOfTheLast_KeepsTheCartWhereItWas()
    {
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = Context() };
        TfHudEscort escort = new(viewport, "ObjectiveStatusEscort");
        escort.FindChildByName("LevelBar")!.Wide = 400;
        HudState state = new(true, true, 0, 125, true, Team: 3, LocalIndex: 1)
        {
            Objectives = new SceneObjectives([], "", new System.Collections.Generic.Dictionary<int, string>()),
            Rules = new SceneGameRules(false, 0, false) { Present = true, GameType = 3 },
        };

        Think(viewport, 0.1f, state with { EscortBlue = new SceneEscort { Progress = 0.5f } });
        int first = escort.ItemPanel.X;
        Think(viewport, 0.15f, state with { EscortBlue = new SceneEscort { Progress = 1f } });
        int between = escort.ItemPanel.X;
        Think(viewport, 0.2f, state with { EscortBlue = new SceneEscort { Progress = 1f } });

        (first, between, escort.ItemPanel.X).ShouldBe((200 - (escort.ItemPanel.Wide / 2), 200 - (escort.ItemPanel.Wide / 2), 400 - (escort.ItemPanel.Wide / 2)));
    }

    /// <remarks>
    /// `controlpoint_updateimages` (:930-958) shows the blocked mark when `m_iUpdateCapHudParity` changes
    /// (c_team_objectiveresource.cpp:207-210); "escort_speed" hides it while cappers push (:907-911). Stopping again fires no
    /// image update, so the mark stays hidden until the parity next changes.
    /// </remarks>
    [Test]
    public void Update_ABlockedPointAfterCappersStop_StaysHiddenUntilTheImagesUpdate()
    {
        (HudViewport viewport, TfHudEscort escort) = Track();
        VguiPanel blocked = escort.ItemPanel.FindChildByName("Blocked")!;

        Frame(viewport, escort, 0.01f, OnTrack(parity: 1, blocked: true));
        bool shown = blocked.Visible;
        Frame(viewport, escort, 0.02f, OnTrack(parity: 1, blocked: true) with { EscortBlue = new SceneEscort { Speed = 1, Players = 2 } });
        Frame(viewport, escort, 0.03f, OnTrack(parity: 1, blocked: true));
        bool afterStopping = blocked.Visible;
        Frame(viewport, escort, 0.04f, OnTrack(parity: 2, blocked: true));

        (shown, afterStopping, blocked.Visible).ShouldBe((true, false, true));
    }

    /// <remarks>
    /// `m_bShowSwoop` (:768-825) waits for the 100 ms tick, which starts the swoop at its own `curtime`: the cart starting to
    /// move at 0.04 shows nothing at 0.05, and the swoop from 0.1.
    /// </remarks>
    [Test]
    public void Tick_TheCartStartingToMove_StartsTheSwoopAtTheTick()
    {
        (HudViewport viewport, TfHudEscort escort) = Track();
        HudState moving = OnTrack(parity: 1, blocked: false) with { EscortBlue = new SceneEscort { Speed = 1, Players = 1, Progress = 0.5f, SwoopStart = 0.04f } };
        VguiPanel swoop = viewport.FindChildByName("EscortHilightSwoop")!;

        Frame(viewport, escort, 0.05f, moving);
        bool beforeTheTick = swoop.Visible;
        Frame(viewport, escort, 0.1f, moving);

        (beforeTheTick, swoop.Visible).ShouldBe((false, true));
    }

    /// <summary>
    /// **A bar laid out in a seek's pre-roll still says the cart rolls back** (D270, above Valve; B1016): the layout's `.res`
    /// puts the arrow and the blocked mark back to hidden, and playing there it was laid out long before the cart turned. The
    /// controls, playing and a layout after a tick that found the bar settled: they stay hidden until the next change, as in
    /// TF2 (tf_hud_escort.cpp:895-900).
    /// </summary>
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    public void Update_TheBarLaidOutAgainWhileTheCartRollsBack_ShowsTheArrowInAPreRoll(bool preRolls, bool settled, bool shows)
    {
        (HudViewport viewport, TfHudEscort escort) = Track(static path => path == "resource/UI/ObjectiveStatusEscort.res"
            ? "e { EscortItemPanel { ControlName EditablePanel fieldName EscortItemPanel Speed_Backwards { ControlName ImagePanel fieldName Speed_Backwards visible 0 } Blocked { ControlName ImagePanel fieldName Blocked visible 0 } } }"u8.ToArray()
            : null);
        VguiPanel arrow = escort.ItemPanel.FindChildByName("Speed_Backwards")!;
        HudState rolling = OnTrack(parity: 1, blocked: false) with { EscortBlue = new SceneEscort { Speed = -1 } };

        VguiPanel mark = escort.ItemPanel.FindChildByName("Blocked")!;
        HudState blocked = OnTrack(parity: 1, blocked: true);

        viewport.PreRolls = preRolls;
        viewport.Seeks = 1;
        Frame(viewport, escort, 0.01f, rolling);
        bool shown = arrow.Visible;

        if (settled)
        {
            Frame(viewport, escort, 0.2f, rolling);
        }

        escort.InvalidateLayout(reloadScheme: true);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        bool reloaded = arrow.Visible;
        Frame(viewport, escort, 0.21f, rolling);

        (shown, reloaded, arrow.Visible).ShouldBe((true, false, shows));

        // The blocked mark too, the parity it was said at unchanged, by the same rule.
        viewport.Seeks = settled ? 1 : 2;
        escort.InvalidateLayout(reloadScheme: true);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        Frame(viewport, escort, 0.22f, blocked);

        mark.Visible.ShouldBe(shows);
    }

    private static (HudViewport Viewport, TfHudEscort Escort) Track(System.Func<string, byte[]?>? read = null)
    {
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = Context(read) };
        TfHudEscort escort = new(viewport, "ObjectiveStatusEscort");
        Think(viewport, 0f);
        escort.FindChildByName("LevelBar")!.Wide = 400;

        return (viewport, escort);
    }

    // One visible point in the round, halfway along the track, and the local player on BLU.
    private static HudState OnTrack(int parity, bool blocked)
    {
        SceneControlPoint point = new(true, 0, 0, 1, false, blocked, 0f, 0f, default, default, default, default, default, InMiniRound: true);
        SceneTrack track = new([0.5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f], [0, 0, 0, 0], [], [false, false, false, false], []);

        return new HudState(true, true, 0, 125, true, Team: 3, LocalIndex: 1)
        {
            Objectives = new SceneObjectives([point], "", new System.Collections.Generic.Dictionary<int, string>()) { Track = track, UpdateCapHudParity = parity },
        };
    }

    // The tick walk, then the objective status's per-frame update, in the engine's order.
    private static void Frame(HudViewport viewport, TfHudEscort escort, float realTime, HudState state)
    {
        Think(viewport, realTime, state with { CurTime = realTime });
        escort.Visible = true;
        escort.Update(state with { RealTime = realTime, CurTime = realTime });
    }

    private static void Think(HudViewport viewport, float realTime, HudState? state = null)
    {
        viewport.Think((state ?? new HudState(true, true, 0, 125, true)) with { RealTime = realTime });
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
    }

    private static VguiContext Context(System.Func<string, byte[]?>? read = null)
    {
        Content.Assets.KeyValuesTree scheme = Content.Assets.KeyValuesTree.Load(
            System.Text.Encoding.UTF8.GetBytes("Scheme { Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, 960), scheme.Find("Fonts")!, 1280, 960, "english")
        {
            Surface = new TextRecorder(),
            Read = read ?? (static _ => null),
        };
    }

    [Test]
    public void Conditions_ForNoGameTeam_AreNone() =>
        TfHudEscort.Conditions(1, false, true, 0).ShouldBeNull();

    [TestCase(3, false, "../hud/cart_point_blue")]
    [TestCase(2, true, "../hud/cart_point_red_opaque")]
    [TestCase(0, false, "../hud/cart_point_neutral")]
    public void PointImage_ByOwner_IsValves(int owner, bool opaque, string image) =>
        TfHudEscort.PointImage(owner, opaque).ShouldBe(image);

    /// <remarks>tf_hud_objectivestatus.cpp:286: payload by game type 3 or HUD type 3, never with a CTF or control-point HUD.</remarks>
    [TestCase(3, 0, true)]
    [TestCase(2, 3, true)]
    [TestCase(3, 2, false)]
    [TestCase(2, 0, false)]
    public void EscortVisible_ByGameAndHudType_FollowsSetVisiblePanels(int gameType, int hudType, bool visible) =>
        TfHudObjectiveStatus.EscortVisible(new SceneGameRules(false, 0, false) { GameType = gameType, HudType = hudType }).ShouldBe(visible);

    /// <remarks>tf_hud_objectivestatus.cpp:281-291.</remarks>
    [TestCase(false, 0, false, false)]
    [TestCase(true, 0, false, true)]
    [TestCase(true, 4, false, true)]
    [TestCase(true, 4, true, false)]
    [TestCase(true, 0, true, true)]
    public void TracksVisible_WithSeveralTrains_ButNotInHelltowersHell(bool trains, int scenario, bool hell, bool visible) =>
        TfHudObjectiveStatus.TracksVisible(new SceneGameRules(false, scenario, false) { MultipleTrains = trains, PlayersInHell = hell }).ShouldBe(visible);

    [Test]
    public void EscortVisible_OnAHybridCtfCpMap_IsHidden() =>
        TfHudObjectiveStatus.EscortVisible(new SceneGameRules(false, 0, false) { GameType = 3, PlayingHybridCtfCp = true }).ShouldBeFalse();

    /// <remarks>`OnDataChanged` from a new watcher's -2/-1/-1: speed and progress both fire; the swoop starts as it moves.</remarks>
    [Test]
    public void Apply_ANewWatcherMoving_TakesItsStateAndStartsTheSwoop() =>
        new SceneTrainWatcher(3, 0.25f, 2, 5f, 3).Apply(SceneTrainWatcher.Created(3), default, 10f)
            .ShouldBe(new SceneEscort(0.25f, 2, 3, 5f, 10f));

    [Test]
    public void Apply_OnlyTheProgressChanged_KeepsTheSwoopStart()
    {
        SceneTrainWatcher before = new(3, 0.25f, 2, -1f, 3);
        SceneEscort escort = new(0.25f, 2, 3, 0f, 10f);

        (before with { Progress = 0.3f }).Apply(before, escort, 12f).ShouldBe(escort with { Progress = 0.3f });
    }
}
