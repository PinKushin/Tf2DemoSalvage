using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The client's HUD: `CBaseViewport` under `resource/ClientScheme.res`, laid out by `scripts/HudLayout.res`.</summary>
/// <remarks>
/// On the first frame and on every new screen size — `ClientModeShared::Layout` (clientmode_shared.cpp:967) sizing the
/// viewport to the root, then `CBaseViewport::ReloadScheme` (baseviewport.cpp:717) — the scheme loads, the layout file
/// is applied to the elements by name, and every panel lays out and applies its scheme again. Each frame, `CHud::Think`
/// shows or hides the elements, then the viewport is solved and painted into the host's list, beneath the tools panel.
/// TF adds no layout conditions (`ClientModeTFNormal::ComputeVguiResConditions`, clientmode_tf.cpp:1989); `if_vr` is VR's.
/// </remarks>
public sealed class VguiHud
{
    private const string SchemePath = "resource/ClientScheme.res";
    private const string LayoutPath = "scripts/HudLayout.res";
    private const string ChatSchemePath = "resource/ChatScheme.res";

    /// <summary>`SourceScheme`, of which the chat takes one color.</summary>
    private const string SourceSchemePath = "resource/SourceScheme.res";

    private readonly VguiSurfaceHost _host;
    private VguiContext? _context;
    private ScenePlayer? _lastLocal;

    /// <summary>`m_nLastEventFiredTime` (teamplayroundbased_gamerules.cpp:500).</summary>
    private int _secondsToStart;

    /// <summary>The clock at a demo's first tick, where nothing is heard yet: its second is called a moment on from there.</summary>
    private float? _startsAfter;

    /// <summary>Whether the frame is a demo's first, so a reset at it skips nothing (B1309).</summary>
    public bool AtDemosStart { get; set; }

    /// <summary>`m_iPreviousMetal`.</summary>
    private int _lastMetal;
    private float _lastCurTime;
    private bool _minMode;
    private HudState? _thinkState;
    private int _meterPlayer;
    private int _lastClass;
    private int _lastSpawnCounter;

    /// <summary>The viewport, and every element `DECLARE_HUDELEMENT` makes at `CHud::Init`, before the layout is read.</summary>
    /// <param name="host">The surface the HUD shares with the other roots.</param>
    /// <param name="mdlCache">`vgui::MDLCache()` — the viewer's model set — for the model panels.</param>
    public VguiHud(VguiSurfaceHost host, IMdlCache mdlCache)
    {
        _host = host ?? throw new System.ArgumentNullException(nameof(host));
        Viewport.MdlCache = mdlCache;

        // `DECLARE_HUDELEMENT_DEPTH( …, 100 )` (tf_hud_scope.cpp): the helper list runs from the greatest depth down
        // (hud_element_helper.cpp), so these are made, and at an equal z-position painted, before every plain
        // `DECLARE_HUDELEMENT`, whose depth is 50 (hud_element_helper.h:51). Of the two, the later registered is first.
        Scope = new TfHudScope(Viewport);
        ScopeCharge = new TfHudScopeCharge(Viewport);

        PlayerStatus = new TfHudPlayerStatus(Viewport, mdlCache);
        WeaponAmmo = new TfHudWeaponAmmo(Viewport);
        MedicCharge = new TfHudMedicChargeMeter(Viewport);
        DeathNotice = new TfHudDeathNotice(Viewport);

        // The weapon element first, so the icon it picks is the one the crosshair paints in the same frame.
        // **Interpolated:** the game's element order comes from its factory list, which the SDK does not fix.
        Weapon = new TfHudWeapon(Viewport);
        Crosshair = new TfHudCrosshair(Viewport);
        // The secondary before the other two, so the index they subtract is this frame's.
        // **Interpolated:** the element factory's order.
        SecondaryTargetId = new TfSecondaryTargetId(Viewport);
        SpectatorTargetId = new TfSpectatorTargetId(Viewport);
        MainTargetId = new TfMainTargetId(Viewport);
        MatchStatus = new TfHudMatchStatus(Viewport, mdlCache);
        KothTimeStatus = new TfHudKothTimeStatus(Viewport);
        ControlPointIcons = new TfHudControlPointIcons(Viewport);
        ObjectiveStatus = new TfHudObjectiveStatus(Viewport, ControlPointIcons);
        ArenaCapPointCountdown = new TfHudArenaCapPointCountdown(Viewport);
        Chat = new TfHudChat(Viewport);

        VoiceStatus = new TfHudVoiceStatus(Viewport);
        SpectatorExtras = new TfHudSpectatorExtras(Viewport, SpectatorTargetId);

        // **Interpolated:** its place among those of depth 50, the element factory's order.
        MannVsMachineStatus = new TfHudMannVsMachineStatus(Viewport);
        CurrencyStatus = new TfCurrencyStatusPanel(Viewport);
        HealthAccount = new TfHealthAccountPanel(Viewport);
        DamageAccount = new TfDamageAccountPanel(Viewport);
        DamageIndicator = new TfHudDamageIndicator(Viewport);
        MedicCallers = new TfMedicCallers(Viewport);
        DemomanPipes = new TfHudDemomanPipes(Viewport);
        EngineerBuildings = new TfHudEngineerBuildings(Viewport);
        SpyBuildings = new TfHudSpyBuildings(Viewport);
        Account =new TfHudAccountPanel(Viewport);
        DemomanCharge = new TfHudDemomanChargeMeter(Viewport);
        BowCharge = new TfHudBowChargeMeter(Viewport);
        DisguiseStatus = new TfDisguiseStatus(Viewport);
        ArenaPlayerCount = new TfHudArenaPlayerCount(Viewport);
        Tournament = new TfHudTournament(Viewport);
        StopWatch = new TfHudStopWatch(Viewport);
        Stalemate = new TfHudStalemate(Viewport);
        BossHealth = new TfHudBossHealthMeter(Viewport);
        ArenaNotification = new TfHudArenaNotification(Viewport);
        ArenaClassLayout = new TfHudArenaClassLayout(Viewport);
        ArenaVs = new TfHudArenaVsPanel(Viewport);
        Notifications = new TfHudNotificationPanel(Viewport);
        Message = new TfHudMessage(Viewport);
        Hint = new TfHudHintDisplay(Viewport);
        KeyHint = new TfHudHintKeyDisplay(Viewport);
        Menu = new TfHudMenu(Viewport);
        MenuSpyDisguise = new TfHudMenuSpyDisguise(Viewport);
        TeamSwitch = new TfHudTeamSwitch(Viewport);
        TeamGoal = new TfHudTeamGoal(Viewport, TeamSwitch);
        TeamGoalTournament = new TfHudTeamGoalTournament(Viewport, TeamSwitch);

        // `DECLARE_HUDELEMENT_DEPTH( …, 40 )`, "in front of engy building status" (tf_hud_menu_engy_build.cpp:98, tf_hud_menu_engy_destroy.cpp:37).
        MenuEngyBuild = new TfHudMenuEngyBuild(Viewport);
        MenuEngyDestroy = new TfHudMenuEngyDestroy(Viewport);

        // `DECLARE_HUDELEMENT_DEPTH( CTFFreezePanel, 1 )` (tf_hud_freezepanel.cpp:44): after every element of depth 50.
        FreezePanel = new TfFreezePanel(Viewport);

        // `DECLARE_HUDELEMENT_DEPTH( CTFWinPanel, 1 )` (tf_hud_winpanel.cpp:34).
        WinPanel = new TfWinPanel(Viewport);

        // `DECLARE_HUDELEMENT_DEPTH( CTFWaitingForPlayersPanel, 1 )` (tf_hud_waitingforplayers_panel.cpp:46).
        WaitingForPlayers = new TfWaitingForPlayersPanel(Viewport);

        // `CTFClientScoreBoardDialog` is a viewport panel added by `CBaseViewport::CreatePanelByName`, not a
        // `CHudElement` — `ShowPanel( PANEL_SCOREBOARD, ... )` drives its visibility directly rather than
        // `CHud::Think`'s per-element `ShouldDraw`, which is why it is not parented alongside the elements above and
        // starts hidden here rather than defaulting to `VguiPanel.Visible`'s true.
        Scoreboard = new TfClientScoreBoardDialog(Viewport) { Visible = false };

        // `CBaseViewport::CreateDefaultPanels` (baseviewport.cpp:236): the scoreboard, the info panel, then `specgui`.
        SpectatorGui = new TfSpectatorGui(Viewport, ObjectiveStatus);
        ItemEffectMeters = new TfItemEffectMeterManager(Viewport);

        // A viewport panel too, last for its `MoveToFront` as it opens (tf_hud_arena_winpanel.cpp:400).
        ArenaWinPanel = new TfArenaWinPanel(Viewport);
        MannVsMachineStatus.SpectatorGui = DeathNotice.SpectatorGui = SpectatorGui;
    }

    /// <summary>`CTFHudMannVsMachineStatus` (B1235).</summary>
    public TfHudMannVsMachineStatus MannVsMachineStatus { get; }

    /// <summary>`CCurrencyStatusPanel` (B1235).</summary>
    public TfCurrencyStatusPanel CurrencyStatus { get; }

    /// <summary>`CHealthAccountPanel` (B1309).</summary>
    public TfHealthAccountPanel HealthAccount { get; }

    /// <summary>`CDamageAccountPanel` (B1309).</summary>
    public TfDamageAccountPanel DamageAccount { get; }

    /// <summary>`CHudDamageIndicator` (B1309).</summary>
    public TfHudDamageIndicator DamageIndicator { get; }

    /// <summary>`CHudDemomanPipes` (B1309).</summary>
    public TfHudDemomanPipes DemomanPipes { get; }

    /// <summary>The recording Medic's signs for those who call for him out of his sight (B1342).</summary>
    public TfMedicCallers MedicCallers { get; }

    /// <summary>`CHudBuildingStatusContainer_Engineer` (B1309).</summary>
    public TfHudEngineerBuildings EngineerBuildings { get; }

    /// <summary>`CHudBuildingStatusContainer_Spy` (B1309).</summary>
    public TfHudSpyBuildings SpyBuildings { get; }

    /// <summary>`CHudAccountPanel` (B1309).</summary>
    public TfHudAccountPanel Account { get; }

    /// <summary>`CHudDemomanChargeMeter` (B1309).</summary>
    public TfHudDemomanChargeMeter DemomanCharge { get; }

    /// <summary>`CHudBowChargeMeter` (B1309).</summary>
    public TfHudBowChargeMeter BowCharge { get; }

    /// <summary>`CDisguiseStatus` (B1309).</summary>
    public TfDisguiseStatus DisguiseStatus { get; }

    /// <summary>`CTFWinPanel` (B1309).</summary>
    public TfWinPanel WinPanel { get; }

    /// <summary>`CTFArenaWinPanel` (B1309).</summary>
    public TfArenaWinPanel ArenaWinPanel { get; }

    /// <summary>`CHudMessage` (B1309).</summary>
    public TfHudMessage Message { get; }

    /// <summary>`CHudHintDisplay` (B1309).</summary>
    public TfHudHintDisplay Hint { get; }

    /// <summary>`CHudHintKeyDisplay` (B1309).</summary>
    public TfHudHintKeyDisplay KeyHint { get; }

    /// <summary>`CHudMenu` (B1309).</summary>
    public TfHudMenu Menu { get; }

    /// <summary>`CHudTeamSwitch` (B1309).</summary>
    public TfHudTeamSwitch TeamSwitch { get; }

    /// <summary>`CHudTeamGoal` (B1309).</summary>
    public TfHudTeamGoal TeamGoal { get; }

    /// <summary>`CHudTeamGoalTournament` (B1309).</summary>
    public TfHudTeamGoalTournament TeamGoalTournament { get; }

    /// <summary>`CHudMenuSpyDisguise` (B1309).</summary>
    public TfHudMenuSpyDisguise MenuSpyDisguise { get; }

    /// <summary>`CHudMenuEngyBuild` (B1309).</summary>
    public TfHudMenuEngyBuild MenuEngyBuild { get; }

    /// <summary>`CHudMenuEngyDestroy` (B1309).</summary>
    public TfHudMenuEngyDestroy MenuEngyDestroy { get; }

    /// <summary>`CHudStalemate` (B1309).</summary>
    public TfHudStalemate Stalemate { get; }

    /// <summary>`CHudArenaVsPanel` (B1309).</summary>
    public TfHudArenaVsPanel ArenaVs { get; }

    /// <summary>`CTFWaitingForPlayersPanel` (B1309).</summary>
    public TfWaitingForPlayersPanel WaitingForPlayers { get; }

    /// <summary>`CHudBossHealthMeter` (B1309).</summary>
    public TfHudBossHealthMeter BossHealth { get; }

    /// <summary>`CHudTournament` (B1309).</summary>
    public TfHudTournament Tournament { get; }

    /// <summary>`CHudStopWatch` (B1309).</summary>
    public TfHudStopWatch StopWatch { get; }

    /// <summary>`CHudArenaPlayerCount` (B1309).</summary>
    public TfHudArenaPlayerCount ArenaPlayerCount { get; }

    /// <summary>`CHudNotificationPanel` (B1309).</summary>
    public TfHudNotificationPanel Notifications { get; }

    /// <summary>`CHudArenaClassLayout` (B1309).</summary>
    public TfHudArenaClassLayout ArenaClassLayout { get; }

    /// <summary>`CHudArenaNotification` (B1309).</summary>
    public TfHudArenaNotification ArenaNotification { get; }

    /// <summary>`g_ItemEffectMeterManager`.</summary>
    public TfItemEffectMeterManager ItemEffectMeters { get; }

    /// <summary>`CHudChat`.</summary>
    public TfHudChat Chat { get; }

    /// <summary>`CTFFreezePanel` (B748).</summary>
    public TfFreezePanel FreezePanel { get; }

    /// <summary>The client-side freeze events, derived from the recorder's observer mode.</summary>
    private readonly FreezeEvents _freezeEvents = new();

    /// <summary>`CTFHudSpectatorExtras`: a spectator's names and health bars over heads (B1228).</summary>
    public TfHudSpectatorExtras SpectatorExtras { get; }

    /// <summary>`CHudVoiceStatus`: who is speaking (B549).</summary>
    public TfHudVoiceStatus VoiceStatus { get; }

    /// <summary>`CHudArenaCapPointCountdown`.</summary>
    public TfHudArenaCapPointCountdown ArenaCapPointCountdown { get; }

    /// <summary>`CTFHudObjectiveStatus`.</summary>
    public TfHudObjectiveStatus ObjectiveStatus { get; }

    /// <summary>`CHudControlPointIcons`.</summary>
    public TfHudControlPointIcons ControlPointIcons { get; }

    /// <summary>`CTFHudKothTimeStatus`.</summary>
    public TfHudKothTimeStatus KothTimeStatus { get; }

    /// <summary>Every event any element's `ListenForGameEvent` asked for — the only ones the feed resolves.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>(
        [
            .. TfHudDeathNotice.ListensFor, .. TfHudTimeStatus.ListensFor, .. TfHudChat.ListensFor, .. TfHudMatchStatus.ListensFor,
            .. TfHudPlayerClass.ListensFor, .. TfItemEffectMeterManager.ListensFor, .. TfHudPasstimeBallStatus.ListensFor,
            .. TfFreezePanel.ListensFor, .. TfHudMannVsMachineStatus.ListensFor, .. TfHealthAccountPanel.ListensFor, .. TfDamageAccountPanel.ListensFor,
            .. TfWinPanel.ListensFor, .. TfArenaWinPanel.ListensFor, TfHudArenaNotification.RoundStarts, TfHudStalemate.Opens, TfHudArenaVsPanel.Shows, .. TfWaitingForPlayersPanel.ListensFor,
            .. TfHudCrosshair.ListensFor, .. TfHudFlagObjectives.ListensFor, .. TfHudRobotDestruction.ListensFor, TfHudHintDisplay.Tells, TfHudTeamSwitch.Tells,
            .. TfHudTournament.ListensFor, .. StopWatchGoalClock.ListensFor, OvertimeNag,
        ],
        StringComparer.Ordinal);

    private const string OvertimeNag = "overtime_nag";

    /// <summary>`CTFHudMatchStatus`, which carries the round timer.</summary>
    public TfHudMatchStatus MatchStatus { get; }

    /// <summary>`CSecondaryTargetID`: the local medic's heal target, or the local player's healer.</summary>
    public TfSecondaryTargetId SecondaryTargetId { get; }

    /// <summary>`CMainTargetID`: a living local player's own crosshair target.</summary>
    public TfMainTargetId MainTargetId { get; }

    /// <summary>`CSpectatorTargetID`.</summary>
    public TfSpectatorTargetId SpectatorTargetId { get; }

    /// <summary>`CHudTFCrosshair`.</summary>
    public TfHudCrosshair Crosshair { get; }

    /// <summary>`CHudScope` (B998).</summary>
    public TfHudScope Scope { get; }

    /// <summary>`CHudScopeCharge` (B998).</summary>
    public TfHudScopeCharge ScopeCharge { get; }

    /// <summary>`CHudWeapon`.</summary>
    public TfHudWeapon Weapon { get; }

    /// <summary>`CTFHudDeathNotice`.</summary>
    public TfHudDeathNotice DeathNotice { get; }

    /// <summary>`CTFClientScoreBoardDialog`, shown only while <see cref="Frame"/>'s <c>showScoreboard</c> is held.</summary>
    public TfClientScoreBoardDialog Scoreboard { get; }

    /// <summary>`CTFSpectatorGUI`, the `specgui` viewport panel a SourceTV demo shows (B516).</summary>
    public TfSpectatorGui SpectatorGui { get; }

    /// <summary>`CTFHudWeaponAmmo`.</summary>
    public TfHudWeaponAmmo WeaponAmmo { get; }

    /// <summary>`CHudMedicChargeMeter`.</summary>
    public TfHudMedicChargeMeter MedicCharge { get; }

    /// <summary>`CBaseViewport`, which the elements are parented to.</summary>
    public HudViewport Viewport { get; } = new();

    /// <summary>`CTFHudPlayerStatus`.</summary>
    public TfHudPlayerStatus PlayerStatus { get; }

    /// <summary>
    /// What a reset frame puts back of the HUD's unbounded state (D270, above Valve; D283 group G): the carry of the host
    /// standing on the frame, which has heard the frame's own tick. Null, or a null carry, restores none.
    /// </summary>
    public Func<HudCarry?>? CarryBefore { get; set; }

    /// <summary>Whom the watcher asked a SourceTV camera to follow, which picks the carry's item walk (<see cref="HudCarry.ItemWalk"/>).</summary>
    public Func<int?>? Spectating { get; set; }

    /// <summary>Lays out and paints this frame into the host's list, begun already.</summary>
    /// <param name="state">What `CHud::IsHidden` reads.</param>
    /// <param name="events">The game events fired since the last frame, or null for none.</param>
    /// <param name="reset">Whether this frame follows a seek — `VidInit` empties the feed first.</param>
    /// <param name="userMessages">The chat's user messages read since the last frame, or null for none.</param>
    /// <param name="showScoreboard">
    /// Whether <c>+showscores</c> is currently held — `ShowPanel( PANEL_SCOREBOARD, ... )`'s argument, decided by the
    /// view from <see cref="ConfigConsole.IsHeld"/> rather than read here.
    /// </param>
    /// <param name="paint">
    /// False for a frame `demo_gototick` renders while skipping (B504), whose events and think run but whose picture is
    /// never shown here: its layout and paint are left out.
    /// </param>
    public void Frame(
        HudState state,
        IReadOnlyList<HudGameEvent>? events = null,
        bool reset = false,
        IReadOnlyList<Core.Scene.SceneUserMessage>? userMessages = null,
        bool showScoreboard = false,
        bool paint = true)
    {
        FrameStarted?.Invoke();

        // The materials' proxies run as their pictures are drawn, and a seek's frames draw none (B1326).
        if (paint)
        {
            _host.Materials?.Begin(state.MaterialWorld, state.AnimationHeld);
        }
        else
        {
            _host.Materials?.Pass(state.MaterialWorld);
        }

        if (Think(state, events, reset, userMessages, showScoreboard, paint))
        {
            Paint(state, reset);
        }
        else if (!paint && _context is { } context)
        {
            // **An unpainted frame still runs VGUI's frame** (B876 fix 15): `CVGui::RunFrame` dispatches the tick signals and
            // solves the tree — the think traversal, `CBaseViewport::OnThink`'s `UpdateAnimations` — every host frame, apart
            // from the paint. A seek's window steps its schedules and animations a frame at a time, as the playthrough did.
            VguiLayout.SolveTraverse(Viewport, context);
        }
    }

    /// <summary>
    /// **A test seam**, run as <see cref="Frame"/> starts: a test's stand-in for a panel's work inside the HUD's frame, where a
    /// harness with no install has no scheme to think or paint with (B779 review 17 item 1). Null in production. The same
    /// kind as `ViewerPresenter.Posed` and `EffectEntities.ViewBuilt`: a hook production fires and only a test sets. A
    /// synthetic scheme with a real panel would replace it, but the presenter builds its HUD host from the install's archives,
    /// and the harness has none.
    /// </summary>
    internal Action? FrameStarted { get; set; }

    /// <summary>
    /// The frame's state with the ConVars a demo tick read (B839), set on the viewport too, where a panel reads them
    /// (`HudViewport.ConVarsOf`).
    /// </summary>
    /// <param name="state">The frame's state.</param>
    /// <param name="tick">The tick whose packet carried the event or message.</param>
    /// <param name="reset">
    /// Whether the frame follows a seek or a reverse step, whose events are a replay read after every run the frame made
    /// (B839 review 1, Fable, Sonnet): they hear the frame's own client ConVars, and the server's of their own tick, whose
    /// packets the replay reads (B843).
    /// </param>
    /// <returns>The state the tick's listeners hear.</returns>
    private HudState HeardAt(in HudState state, int tick, bool reset)
    {
        HudConVars conVars = reset ? state.ConVars.ServerAt(tick) : state.ConVars.At(tick);
        Viewport.SetConVars(conVars);

        return conVars == state.ConVars ? state : state with { ConVars = conVars };
    }

    /// <summary>The frame's own ConVars again, after an item heard with its tick's (<see cref="HeardAt"/>).</summary>
    private void HeardNow(in HudState state) => Viewport.SetConVars(state.ConVars);

    /// <summary>
    /// Loads the scheme and lays the HUD out before any frame. `CHud::Init` (hud.cpp:395-475) builds the elements and loads
    /// the icons' textures (`SetupNewHudTexture`, hud.cpp:723) at the client DLL's load; the elements' scheme settings apply
    /// in VGUI's first solve after it, also before any level (*interpolated*: that solve's time was not read). A level's
    /// first frame draws with them (B941). A later frame on the same surface and `cl_hud_minmode` reads the scheme no more.
    /// </summary>
    /// <param name="conVars">The ConVars in force, which the `.res` conditions read.</param>
    /// <returns>Whether there was a `ClientScheme.res` to load; with none there is no HUD (<see cref="Think"/>).</returns>
    public bool LoadScheme(HudConVars conVars)
    {
        // Read for its presence only before a scheme is loaded, as `Think` reads it (B941 review 2).
        if (_context is null && _host.Read(SchemePath) is null)
        {
            return false;
        }

        Viewport.SetConVars(conVars);
        bool minMode = conVars.GetBool(MinModeConVar);

        if (Stale(minMode))
        {
            Reload(minMode);
        }

        return true;
    }

    /// <summary>
    /// Whether the scheme must load again: none loaded, a new surface (a new screen size, `ClientModeShared::Layout`), or
    /// `cl_hud_minmode` changed (`hud_reloadscheme`, clientmode_tf.cpp:284-287). A level's load on the same screen is none of
    /// these, as `CHud::Init` runs once.
    /// </summary>
    private bool Stale(bool minMode) => _context is null || !ReferenceEquals(_context.Surface, _host.List) || minMode != _minMode;

    /// <summary>`CBaseViewport::ReloadScheme` (baseviewport.cpp:717) on the host's surface, with `cl_hud_minmode` as given.</summary>
    private void Reload(bool minMode)
    {
        _minMode = minMode;
        _resetOwed |= _context is not null;
        Reloads += _context is null ? 0 : 1;
        VguiContext context = _host.LoadScheme(SchemePath);
        _context = context;
        (Viewport.Wide, Viewport.Tall) = (_host.Wide, _host.Tall);
        Viewport.Context = context;

        // The chat's own scheme, which `CBaseHudChat` loads and sets on itself and its history (hud_basechat.cpp:611).
        Chat.SchemeContext = _host.LoadScheme(ChatSchemePath);
        Chat.AchievementColor = _host.Read(SourceSchemePath) is null ? null : _host.LoadScheme(SourceSchemePath).Scheme.GetColor("SteamLightGreen", Chat.BgColor);

        // `CHud::Init` loads the icons once, the first of a name; every reload refreshes them, below, to the last of a name. The game's first is
        // `ClientModeShared::Enable`'s own `Layout` (clientmode_shared.cpp:949, :977), before anything is drawn, so TF2's own icons win (B1339).
        Viewport.Icons ??= HudTextures.Load(context);

        // `CBaseViewport::ReloadScheme`: the animation scripts, then the layout.
        Viewport.LoadHudAnimations(context);
        Viewport.LoadControlSettings(LayoutPath, context);
        Viewport.Icons.Refresh(context);

        // `InvalidateLayout( true, true )` (baseviewport.cpp:750): the scheme and the layout at once.
        Viewport.InvalidateLayout(layoutNow: true, reloadScheme: true, context);

        // The scheme applied now, as the game applies it at `CHud::Init` long before any packet: an element caches
        // icons and fonts there, and the events below may be the first thing it handles.
        //
        // **Forced, so a hidden panel and its children both apply, children first (0x1800109e0).** The scoreboard and the
        // spectator GUI start hidden. Calling their `ApplySchemeSettings` directly left their children's first pass
        // pending, and the bar's own pass then ran after the panel had painted it, leaving it transparent (B709).
        VguiLayout.SolveTraverse(Viewport, context, forceApplySchemeSettings: true);
    }

    /// <summary>
    /// `CHud::ResetHUD` (hud_msg.cpp:29-45), the last thing `CBaseViewport::ReloadScheme` does (baseviewport.cpp:753): every animation dropped, the
    /// elements' `Reset`, and what those began run to its end at once. The layout just read makes every panel visible that it names so, the freeze
    /// panel's own among them. *Not here:* the elements RISKS B1060 names, whose `Reset` is not ported.
    /// </summary>
    private void ResetHud(HudState state)
    {
        Viewport.Animations.CancelAllAnimations();
        PlayerStatus.PlayerClass.Reset(state.CurTime);
        MatchStatus.Reset(state.CurTime);
        KothTimeStatus.BluePanel.Reset(state.CurTime);
        KothTimeStatus.RedPanel.Reset(state.CurTime);
        ObjectiveStatus.Passtime.BallStatus.Reset();
        Message.Slots.Take(null);
        Hint.Reset();
        KeyHint.Reset();
        Menu.Reset();
        ResetSeekToo(state);
        Viewport.Animations.RunAllAnimationsToCompletion();
    }

    /// <summary>The resets a seek runs as they are: the flag panel, robot destruction (tf_hud_objectivestatus.cpp:114-144), training and the freeze panel.</summary>
    private void ResetSeekToo(HudState state)
    {
        ObjectiveStatus.FlagPanel.Reset(state);
        ObjectiveStatus.RobotDestruction?.Reset();
        ObjectiveStatus.Training.Reset();
        FreezePanel.Reset();
        DamageIndicator.Reset();
        WinPanel.Reset();
    }

    /// <summary>Whether a reload's `ResetHUD` is still to run: a level's load reloads with no state to reset by, and the next frame does it.</summary>
    private bool _resetOwed;

    /// <summary>How often the scheme was loaded again.</summary>
    internal int Reloads { get; private set; }

    /// <summary>`cl_hud_minmode`, whose change reloads the scheme (clientmode_tf.cpp:284-287).</summary>
    private const string MinModeConVar = "cl_hud_minmode";

    /// <summary>The serial half of <see cref="Frame"/>: scheme, think, events, lifecycle, updates — every side effect (finding 105 B4).</summary>
    /// <returns>Whether <see cref="Paint"/> should follow: false with no scheme, or for a frame that is not painted.</returns>
    /// <remarks>Parameters as <see cref="Frame"/>'s.</remarks>
    /// <param name="state">What `CHud::IsHidden` reads.</param>
    /// <param name="events">The game events fired since the last frame, or null for none.</param>
    /// <param name="reset">Whether this frame follows a seek.</param>
    /// <param name="userMessages">The chat's user messages read since the last frame, or null for none.</param>
    /// <param name="showScoreboard">Whether <c>+showscores</c> is held.</param>
    /// <param name="paint">False for a frame that is never shown.</param>
    public bool Think(
        HudState state,
        IReadOnlyList<HudGameEvent>? events = null,
        bool reset = false,
        IReadOnlyList<Core.Scene.SceneUserMessage>? userMessages = null,
        bool showScoreboard = false,
        bool paint = true)
    {
        // **No `ClientScheme.res`, no HUD.** An install with no files opens as an empty `GameContent`, not a null one, and
        // an empty scheme's `Panel.BgColor` falls back to opaque white, so the viewport panel painted the whole screen
        // white — the CI runner's capture, one colour with every pixel lit. The game never runs its HUD without the file.
        if (_context is null && _host.Read(SchemePath) is null)
        {
            return false;
        }

        // `system()->GetCurrentTime()`, which a `RichText` fades on.
        long partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        Viewport.CurrentTime = state.RealTime;

        // `CMDLPanel::GetAutoPlayTime()` — the model panel's cycle clock is real time too (mdlpanel.cpp:638) — and its
        // particles step by `gpGlobals->frametime` (basemodel_panel.cpp:908), the game clock's step, 0 when paused.
        TfPlayerModelPanel modelPanel = PlayerStatus.PlayerClass.PlayerModelPanel;

        // A seek's step of both clocks, from the moment drawn before (`HudViewport.ShiftClocks`).
        (float curTimeStep, float realTimeBefore) = (state.CurTime - _lastCurTime, Viewport.State.TickTime ?? Viewport.State.RealTime);

        modelPanel.RealTimeSeconds = state.RealTime;
        modelPanel.FrameTime = Math.Max(0f, state.CurTime - _lastCurTime);
        MatchStatus.MatchStartModelPanel.FrameTime = modelPanel.FrameTime;
        MatchStatus.RoundSignModel.FrameTime = modelPanel.FrameTime;
        modelPanel.ParticleSystems = Viewport.ParticleSystems;
        modelPanel.ParticleMaterials = Viewport.ParticleMaterials;

        if (Scoreboard.PlayerModelPanel is { } boardModel)
        {
            (boardModel.RealTimeSeconds, boardModel.FrameTime) = (modelPanel.RealTimeSeconds, modelPanel.FrameTime);
            (boardModel.ParticleSystems, boardModel.ParticleMaterials) = (modelPanel.ParticleSystems, modelPanel.ParticleMaterials);
        }

        _lastCurTime = state.CurTime;

        // `cl_hud_minmode`'s change callback runs `hud_reloadscheme` (clientmode_tf.cpp:284-287), which this reload is; the
        // ConVars are in place first, as the engine's are before any `.res` loads.
        Viewport.SetConVars(state.ConVars);
        bool minMode = state.ConVars.GetBool(MinModeConVar);

        if (Stale(minMode))
        {
            Reload(minMode);
        }

        // A console command, so before the HUD's elements ask whether to draw.
        Scoreboard.ShowPanel(showScoreboard, state);

        if (_resetOwed)
        {
            _resetOwed = false;
            ResetHud(state);
        }

        HudMessageSlots? carriedWords = null;

        if (reset)
        {
            Viewport.ShiftClocks(curTimeStep, realTimeBefore, state.TickTime ?? state.RealTime);
            DeathNotice.Clear();
            DeathNotice.Streak?.Forget();

            HudCarry? carry = CarryBefore?.Invoke();

            // The duck level-up stream as the playthrough left it, one draw per banner: the frame's own events draw theirs
            // below. `AddStreakMsg` makes none with `cl_hud_killstreak_display_time` 0 (tf_hud_deathnotice.cpp:1187-1195).
            if (carry is not null && DeathNotice.Streak is { } streak)
            {
                streak.ReplayDuckLevelUps(
                    state.ConVars.GetInt("cl_hud_killstreak_display_time") > 0
                        ? carry.DuckBanners - (events ?? []).Count(static fired => HudCarry.MakesABanner(fired.Event))
                        : 0);
            }

            // The chat as the playthrough left it (B1012): its older lines, faded, still hold the rows above the newest. A
            // cheap reset leaves the lines fading on as drawn (D276). The carry stands on this tick, whose own lines are said below.
            if (Viewport.PreRolls)
            {
                Viewport.Seeks++;
                Chat.Restore(
                    (carry?.ChatMessages ?? []).SkipLast((userMessages ?? []).Count(TfHudChat.Prints)),
                    (carry?.ChatEvents ?? []).SkipLast((events ?? []).Count(static fired => TfHudChat.Prints(fired.Event))),
                    state);
            }

            // The window's events are heard again below, each with its own time.
            HealthAccount.SeekReset();
            DamageAccount.SeekReset();
            DemomanPipes.SeekReset();
            EngineerBuildings.SeekReset();
            SpyBuildings.SeekReset();

            Crosshair.LevelShutdown();
            VoiceStatus.LevelShutdown();

            // The speaker list stepped again over the spurts the host carries: this frame's own think steps the last tick.
            if (carry?.Voices is { Tick: { } at } voices)
            {
                HudConVars conVars = state.ConVars;
                int first = voices.Speech.Count > 0 ? voices.Speech[0].StartTick : at;

                IReadOnlySet<int> SpeakingAt(int tick) => carry.SpeakingAt(tick, conVars);

                VoiceStatus.Replay(SpeakingAt, VoiceStatus.ReplayFrom(SpeakingAt, first, at, voices.Interval), at, voices.Interval, state.CurTime);
            }

            // As `ResetHUD` runs them, but for Pass Time, whose ball status guesses its state at once.
            ResetSeekToo(state);

            // The countdowns' announcer lines: a seek spends the ones the skipped ticks would have played.
            ArenaCapPointCountdown.SeekLanded = true;
            MannVsMachineStatus.SeekReset(carry?.MannVsMachine ?? default);
            CurrencyStatus.SeekReset();

            // It stands longer than the HUD's reach, so what opened it is carried.
            WinPanel.Restore(carry?.WinPanel is { } opened ? HudEventFeed.ResolveFrame([opened], string.Empty)[0] : null, state);
            ArenaWinPanel.Restore(carry?.ArenaWinPanel is { } arena ? HudEventFeed.ResolveFrame([arena], string.Empty)[0] : null, state);
            Stalemate.Show(carry?.Stalemate, state);
            WaitingForPlayers.HandleGameEvent(carry?.Waiting);
            Tournament.SeekReset(carry?.TeamsReady ?? default, AtDemosStart);
            _secondsToStart = 0;
            _startsAfter = AtDemosStart ? state.CurTime : null;
            ArenaVs.Reset();
            ArenaNotification.Reset();
            Notifications.Restore(carry?.Notice, state);
            Message.Slots.Take(carry?.Words);
            carriedWords = carry?.Words;
            Hint.SeekReset();
            KeyHint.SeekReset();
            Menu.SeekReset();
            MenuEngyBuild.SeekReset();
            MenuEngyDestroy.SeekReset();
            MenuSpyDisguise.SeekReset();
            TeamSwitch.Reset();
            TeamGoal.Restore(carry?.TeamGoal ?? default);
            TeamGoalTournament.Restore(carry?.StopWatchGoal ?? default);
            Chat.CenterPrint?.Invoke(null, 0f);

            foreach (TfControlPointIcon icon in ControlPointIcons.Icons)
            {
                icon.Countdown.SeekLanded = true;
            }

            ObjectiveStatus.Passtime.BallStatus.SeekReset(state);
            ObjectiveStatus.RobotDestruction?.SeekReset();

            // `ShowPanel` reads the viewport's state.
            Viewport.SetState(state);
            SpectatorGui.RestoreItems(carry?.ItemWalk(state, Spectating?.Invoke()) ?? default, state);

            // SourceTV's tip is the one string `#Tip_HLTV`: nothing to replay.
            if (!state.IsHltv && carry is not null)
            {
                SpectatorGui.RestoreTips(carry.TipChanges(state.ConVars.GetBool("cl_use_tournament_specgui")), state);
            }
        }

        // The host frame (engine.dll `_Host_RunFrame`, 0x1801a4570) runs `_Host_RunFrame_Input` (0x1801a5b90) first, whose
        // `ClientDLL_ProcessInput` (0x18006ed60) calls `HudProcessInput` and so `CHud::Think` (hud.cpp:1003); only then does
        // `_Host_RunFrame_Client` (0x1801a5860) read the frame's packets in `CL_ReadPackets` (0x18008d1f0). So the HUD's
        // show-or-hide sees the state the LAST frame's packets left. **Interpolated:** the first frame, and the first after
        // a seek, think on this frame's state, where the game's reloaded client would think on none.
        partAt = Part("hud scheme", partAt);

        Viewport.Think(reset ? state : _thinkState ?? state);

        // `CTFTeamStatus`'s own tick signal (tf_teamstatus.cpp:334), which reaches it while it or the match status is hidden.
        MatchStatus.TeamStatus.Tick();
        Viewport.SetState(state);
        _thinkState = state;
        partAt = Part("hud think", partAt);

        // Events are dispatched as their packets are read, after the HUD's think and before the render stage — each to the
        // listeners that asked for it, as `IGameEventManager` delivers.
        // **Each with the ConVars its own tick read** (B839): a frame that played several ticks ran the console before
        // each, and `CL_ReadPackets` fires a tick's events straight after that tick's run, so a later tick's set is not
        // heard yet. The frame's own ConVars are put back after each.
        TellTimersOfRules(state, reset);
        SayCaptureWarnings(state, reset);
        MedicCallers.Update(state.MedicCallers);

        foreach (HudGameEvent fired in events ?? [])
        {
            HudState heard = HeardAt(state, fired.Event.Tick, reset);

            if (TfHudDeathNotice.ListensFor.Contains(fired.Event.Name))
            {
                DeathNotice.HandleGameEvent(fired with { RealTime = heard.RealTime });
            }

            if (TfHudTimeStatus.ListensFor.Contains(fired.Event.Name))
            {
                TellTimers(fired);
            }

            // The server's reminder while a King of the Hill's overtime goes on (tf_gamerules.cpp:18326).
            if (fired.Event.Name == OvertimeNag)
            {
                SayOvertime(heard);
            }

            if (TfHudChat.ListensFor.Contains(fired.Event.Name))
            {
                Chat.HandleGameEvent(fired.Event, heard);
            }

            if (TfHudMatchStatus.ListensFor.Contains(fired.Event.Name))
            {
                MatchStatus.HandleGameEvent(fired);
            }

            if (TfHudCrosshair.ListensFor.Contains(fired.Event.Name))
            {
                Crosshair.HandleGameEvent(fired);
            }

            if (TfHudPlayerClass.ListensFor.Contains(fired.Event.Name))
            {
                PlayerStatus.PlayerClass.HandleGameEvent(fired.Event, heard);
            }

            if (TfHudPasstimeBallStatus.ListensFor.Contains(fired.Event.Name))
            {
                ObjectiveStatus.Passtime.BallStatus.HandleGameEvent(fired, heard);
            }

            if (TfHudFlagObjectives.ListensFor.Contains(fired.Event.Name))
            {
                ObjectiveStatus.FlagPanel.HandleGameEvent(fired, heard);
            }

            if (TfHudRobotDestruction.ListensFor.Contains(fired.Event.Name))
            {
                ObjectiveStatus.RobotDestruction?.HandleGameEvent(fired, heard);
            }

            if (TfItemEffectMeterManager.ListensFor.Contains(fired.Event.Name))
            {
                ItemEffectMeters.HandleGameEvent(fired.Event, heard);
            }

            if (TfFreezePanel.ListensFor.Contains(fired.Event.Name))
            {
                FreezePanel.HandleGameEvent(fired, heard);
            }

            if (TfHudMannVsMachineStatus.ListensFor.Contains(fired.Event.Name))
            {
                MannVsMachineStatus.HandleGameEvent(fired.Event, heard);
            }

            if (TfHealthAccountPanel.ListensFor.Contains(fired.Event.Name))
            {
                HealthAccount.HandleGameEvent(fired);
            }

            if (TfDamageAccountPanel.ListensFor.Contains(fired.Event.Name))
            {
                DamageAccount.HandleGameEvent(fired, heard);
            }

            // What the carry stands on has heard a landing's events already: again, the score's sound would come late.
            if (TfWinPanel.ListensFor.Contains(fired.Event.Name) && !(reset && CarryBefore is not null))
            {
                WinPanel.HandleGameEvent(fired, heard);
            }

            if (TfArenaWinPanel.ListensFor.Contains(fired.Event.Name) && !(reset && CarryBefore is not null))
            {
                ArenaWinPanel.HandleGameEvent(fired, heard);
            }

            if (fired.Event.Name == TfHudStalemate.Opens)
            {
                Stalemate.Show((fired.Event.GetInt("reason"), fired.CurTime), heard);
            }

            if (fired.Event.Name == TfHudArenaVsPanel.Shows)
            {
                ArenaVs.HandleGameEvent(fired.Event, heard with { CurTime = fired.CurTime });
            }

            if (TfHudTournament.ListensFor.Contains(fired.Event.Name))
            {
                Tournament.HandleGameEvent(fired.Event, heard);
            }

            // What the carry stands on has heard a landing's events already.
            if (StopWatchGoalClock.ListensFor.Contains(fired.Event.Name) && !(reset && CarryBefore is not null))
            {
                TeamGoalTournament.HandleGameEvent(fired.Event, heard with { CurTime = fired.CurTime });
            }

            if (TfWaitingForPlayersPanel.ListensFor.Contains(fired.Event.Name))
            {
                WaitingForPlayers.HandleGameEvent(fired.Event.Name);
            }

            if (fired.Event.Name == TfHudTeamSwitch.Tells)
            {
                TeamSwitch.HandleGameEvent(fired.Event, heard with { CurTime = fired.CurTime });
            }

            if (fired.Event.Name == TfHudHintDisplay.Tells)
            {
                Hint.Show(fired.Event.GetString("hintmessage"), heard);
            }

            if (fired.Event.Name == TfHudArenaNotification.RoundStarts)
            {
                ArenaNotification.StartRound(heard);
            }

            HeardNow(state);
        }

        // `show_freezepanel`, `hide_freezepanel` and `freezecam_started` are fired client-side (c_baseplayer.cpp:905, :922,
        // :1721), so no demo carries them: derived here from the recorder's observer mode, after the demo's own (B748).
        foreach (SceneGameEvent derived in _freezeEvents.Advance(state, reset))
        {
            FreezePanel.HandleGameEvent(
                new HudGameEvent(derived, state.CurTime, state.Players ?? [], state.LocalIndex, state.Rules, string.Empty, 0)
                {
                    RealTime = state.RealTime,
                },
                state);
        }

        // `restart_timer_time` is the client's own too (teamplayroundbased_gamerules.cpp:3530, B1309). After a seek the second it landed in is told of, which
        // hides the crosshair and is silent.
        int seconds = TfHudTournament.SecondsToStart(state);

        // A landing's own frames run up to a tick past where it lands, and the first pass of the sound after it starts nothing the view asked for: so
        // long after, all of that is over, and nobody hears the difference.
        const float PastTheStart = 0.05f;
        bool unheard = state.CurTime <= _startsAfter + PastTheStart;

        if (seconds != _secondsToStart && !unheard)
        {
            _secondsToStart = seconds;
            SceneGameEvent made = new(
                0, TfHudTournament.StartTimer, new Dictionary<string, object?> { ["time"] = seconds }, new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 0 };
            HudGameEvent countdown = new(made, state.CurTime, state.Players ?? [], state.LocalIndex, state.Rules, string.Empty, 0) { RealTime = state.RealTime };
            MatchStatus.HandleGameEvent(countdown);
            Crosshair.HandleGameEvent(countdown);
            Tournament.HandleGameEvent(made, state);
        }

        partAt = Part("hud gameevents", partAt);
        LocalPlayerLifecycle(state, reset);

        // `localplayer_changedisguise` is fired client-side by `C_TFPlayer::OnDataChanged` (c_tf_player.cpp:4788-4797), so
        // no demo carries it: it is derived here from the local player's last and current state, before the think.
        // Once a frame, as the engine: `ProcessOnDataChangedEvents` is `OnRenderStart`'s (cdll_client_int.cpp:2194), after all the frame's packets.
        ScenePlayer? local = state.HasLocalPlayer ? state.Player(state.LocalIndex) : null;

        if (!reset && _lastLocal is { } before && local is { } after
            && TfHudPlayerClass.LocalPlayerChangeDisguise(before, after) is { } disguised)
        {
            PlayerStatus.PlayerClass.HandleGameEvent(
                new SceneGameEvent(0, "localplayer_changedisguise", new Dictionary<string, object?> { ["disguised"] = disguised }, new Dictionary<int, Core.Net.PlayerInfo>())
                {
                    // The client's own event, read from no command (`SceneGameEvent.Read`).
                    Read = 0,
                },
                state);
        }

        // `player_account_changed` likewise (:4800-4814), the count of a player just made being 0.
        int metal = local?.Ammo is { } ammo && ammo.Count > Scene.TfWeaponData.AmmoMetal ? ammo[Scene.TfWeaponData.AmmoMetal] : 0;

        if (reset)
        {
            Account.SeekReset(metal);

            // At the demo's start he is just made, so what he has is told of as gained (`m_iPreviousMetal`, c_tf_player.cpp:3927, B1366).
            _lastMetal = AtDemosStart ? 0 : metal;
        }

        if (metal != _lastMetal)
        {
            Account.Change(
                _lastMetal, metal,
                new HudGameEvent(ClientEvent(0, "player_account_changed"), state.CurTime, state.Players ?? [], state.LocalIndex, state.Rules, string.Empty, 0), state);
        }

        _lastMetal = metal;
        _lastLocal = local;

        // `HOOK_HUD_MESSAGE`: the chat's user messages, as they are read.
        // Read with the events of their tick, so with that tick's ConVars too (B839).
        foreach (Core.Scene.SceneUserMessage message in userMessages ?? [])
        {
            HudState heard = HeardAt(state, message.Tick, reset);

            // `USER_MESSAGE( PlayerPickupWeapon )` fires `localplayer_pickup_weapon` client-side (clientmode_tf.cpp:2469-2475).
            if (message.Name == Core.Scene.SceneUserMessage.PlayerPickupWeapon)
            {
                SceneGameEvent pickup = ClientEvent(message.Tick, "localplayer_pickup_weapon");

                PlayerStatus.PlayerClass.HandleGameEvent(pickup, heard);
                ItemEffectMeters.HandleGameEvent(pickup, heard);
            }
            else if (message is { Name: Core.Scene.SceneUserMessage.RobotPointsChanged, Body: { Length: >= 4 } points })
            {
                SceneGameEvent changed = RobotPointsChanged(message.Tick, points.Span);
                ObjectiveStatus.RobotDestruction?.HandleGameEvent(
                    new HudGameEvent(changed, heard.CurTime, heard.Players ?? [], heard.LocalIndex, heard.Rules, string.Empty, 0), heard);
            }
            else if (message is { Name: Core.Scene.SceneUserMessage.PlayerBonusPoints, Body: { Length: >= 3 } bonus })
            {
                // `USER_MESSAGE( PlayerBonusPoints )` fires `player_bonuspoints` client-side (clientmode_tf.cpp:2335-2350, B1335).
                SceneGameEvent earned = ClientEvent(message.Tick, "player_bonuspoints") with
                {
                    Values = new Dictionary<string, object?>
                    {
                        ["points"] = (int)bonus.Span[0], ["player_entindex"] = (int)bonus.Span[1], ["source_entindex"] = (int)bonus.Span[2],
                    },
                };
                DamageAccount.HandleGameEvent(new HudGameEvent(earned, heard.CurTime, heard.Players ?? [], heard.LocalIndex, heard.Rules, string.Empty, 0), heard);
            }
            else if (message.Name == Core.Scene.SceneUserMessage.DamageName)
            {
                DamageIndicator.HandleUserMessage(message, heard);
            }
            else if (message.Name == Core.Scene.SceneUserMessage.HudArenaNotify)
            {
                ArenaNotification.HandleUserMessage(message, heard);
            }
            else if (message.Name is Core.Scene.SceneUserMessage.HudNotify or Core.Scene.SceneUserMessage.HudNotifyCustom)
            {
                Notifications.HandleUserMessage(message, heard);
            }
            else if (message.Name == Core.Scene.SceneUserMessage.ResetHud)
            {
                // `CHud::MsgFunc_ResetHUD` (hud_msg.cpp:24). On a seek's frame the carry's words are those said after it.
                ResetHud(heard);
                Message.Slots.Take(carriedWords);
            }
            else if (message.Name == Core.Scene.SceneUserMessage.HudMsg)
            {
                // The carry stands on this tick, so it has heard this tick's.
                if (carriedWords is null)
                {
                    Message.HandleUserMessage(message, heard);
                }
            }
            else if (message.Name == Core.Scene.SceneUserMessage.HintText)
            {
                Hint.HandleUserMessage(message, heard);
            }
            else if (message.Name == Core.Scene.SceneUserMessage.KeyHintText)
            {
                KeyHint.HandleUserMessage(message, heard);
            }
            else if (message.Name == Core.Scene.SceneUserMessage.ShowMenu)
            {
                Menu.HandleUserMessage(message, heard);
            }
            else if (message.Name is not null and not Core.Scene.SceneUserMessage.VoiceSubtitle)
            {
                MannVsMachineStatus.HandleUserMessage(message, heard);
            }
            else
            {
                Chat.HandleUserMessage(message, heard);
            }

            HeardNow(state);
        }

        // `C_TFPlayer::ClientThink`'s `g_ItemEffectMeterManager.Update( this )` for the local player (c_tf_player.cpp:6021),
        // from `SimulateEntities` at `FRAME_RENDER_START` (cdll_client_int.cpp:2005, :2207, :2279) — which `SCR_UpdateScreen`
        // (0x1800e8b40, an earlier build's; 0x1800e9d40 in PE 0x6AC41507) raises in `_Host_RunFrame_Render` (0x1801a5d30,
        // the earlier build's), after the packets.
        ItemEffectMeters.ScoreboardVisible = ArenaWinPanel.ScoreboardVisible = Tournament.ScoreboardVisible = Scoreboard.Visible;
        ItemEffectMeters.Update(local);

        // `CTFClientScoreBoardDialog::ShowPanel`/`OnTick` (tf_clientscoreboard.cpp:400, :939-951): shown or hidden
        // directly by the view rather than `CHud::Think`'s `ShouldDraw`, and rebuilt from this tick's state on every
        // frame it is shown — TF's own `Update()` override drops `CClientScoreBoardDialog`'s 1-second throttle
        // (`NeedsUpdate`, ClientScoreBoardDialog.cpp:260-301) and runs unconditionally from `OnTick` instead, and a
        // demo tick is already coarser than a real frame, so there is no throttle left to reproduce.
        if (Scoreboard.Visible)
        {
            Scoreboard.Update(state);
        }

        // `CBaseViewport::OnThink`'s `Update()` of each panel that `NeedsUpdate` — the spectator GUI while it is shown.
        SpectatorGui.Update(state);
        _ = Part("hud updates", partAt);
        ForkableTicks = 0;

        return paint;
    }

    /// <summary>The half of <see cref="Frame"/> a HUD fork would move: layout, cards and paint, into the host's list (finding 105 B4).</summary>
    /// <param name="state">The state <see cref="Think"/> was given this frame.</param>
    /// <param name="reset">Whether this frame follows a seek.</param>
    /// <exception cref="InvalidOperationException">No <see cref="Think"/> has loaded the scheme.</exception>
    public void Paint(HudState state, bool reset)
    {
        VguiContext context = _context ?? throw new InvalidOperationException("Paint before a Think that loaded the scheme");
        long forkableAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        long partAt = forkableAt;

        VguiLayout.SolveTraverse(Viewport, context);
        partAt = Part("hud layout", partAt);

        // **A player card made this frame is filled before it is painted.** Cards are made by an update, take their scheme
        // (and find their `classimage`) on the layout just run, and are filled only by a later update throttled to
        // `curtime + 0.1` (tf_spectatorgui.cpp:332). TF2 shows a new card unfilled for that tenth of a second; a `--shot` is
        // a PAUSED frame whose curtime never passes the throttle, so it painted cards grey with the `.res`'s placeholder
        // portrait for ever (B516). **Interpolated:** the fill TF2 makes on its next update is made here on this frame.
        if (SpectatorGui.TakeNewPlayerPanels())
        {
            SpectatorGui.UpdatePlayerPanels(state);
            VguiLayout.SolveTraverse(Viewport, context);
        }

        // A seek lands where the game, skipping forward through every packet, would have had the last
        // `teamplay_update_timer`; the feed replays only a short window, so the panels it sets are brought up to date here.
        // **Interpolated:** they are set from this tick's rules, where the game used the rules at that event.
        if (reset)
        {
            MatchStatus.TimePanel.RefreshExtraTimePanels();
            KothTimeStatus.BluePanel.RefreshExtraTimePanels();
            KothTimeStatus.RedPanel.RefreshExtraTimePanels();
        }
        partAt = Part("hud cards", partAt);

        // Which element the paint spends on: each of the viewport's direct children, by its `.res` name.
        Viewport.ChildPainted ??= Parts is { } parts ? (child, ticks) => parts.Add(child.Name, ticks) : null;
        SpectatorGui.ChildPainted ??= Parts is { } named ? (child, ticks) => named.Add(child.Name, ticks) : null;

        // And inside each player card, by the card's own child names — summed across the twelve cards.
        if (Parts is { } inCard)
        {
            for (int at = 0; at < SpectatorGui.Children.Count; at++)
            {
                SpectatorGui.Children[at].ChildPainted ??= (child, ticks) => inCard.Add(CardPart(child.Name), ticks);
            }
        }
        Viewport.PaintTraverse(_host.List, context);
        ForkableTicks = Part("hud paint", partAt) - forkableAt;
    }

    /// <summary>Where the frame's parts are timed, or null for none (tests).</summary>
    public FrameParts? Parts { get; set; }

    /// <summary>This frame's layout, cards and paint in one span — what a HUD fork would move (finding 105 B7); 0 when not measuring.</summary>
    public long ForkableTicks { get; private set; }

    /// <summary>Adds the time since <paramref name="since"/> to a part, and returns now.</summary>
    private long Part(string name, long since)
    {
        if (Parts is not { } parts)
        {
            return 0;
        }

        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        parts.Add(name, now - since);
        return now;
    }

    /// <summary>A card child's part name, made once per name — the paint runs every frame and must not allocate one.</summary>
    private string CardPart(string child)
    {
        if (!_cardParts.TryGetValue(child, out string? part))
        {
            part = "card." + child;
            _cardParts[child] = part;
        }

        return part;
    }

    private readonly Dictionary<string, string> _cardParts = new(StringComparer.Ordinal);

    /// <summary>`m_bOldInWaitingForPlayers`, `m_bOldInOvertime` and `m_bOldInSetup` (teamplayroundbased_gamerules.cpp:3725-3730), null while there are no rules.</summary>
    private (bool Waiting, bool Overtime, bool Setup)? _timerRules;

    /// <summary>
    /// `CTeamplayRoundBasedRules::OnDataChanged` (teamplayroundbased_gamerules.cpp:3735-3747): the client fires `teamplay_update_timer`
    /// itself as the rules come, and as setup, overtime or the wait for players begins or ends. No demo carries it (B1333).
    /// </summary>
    private void TellTimersOfRules(HudState state, bool reset)
    {
        (bool, bool, bool)? rules = state.Rules.Present ? (state.Rules.WaitingForPlayers, state.Rules.Overtime, state.Rules.Setup) : null;

        if (rules == _timerRules)
        {
            return;
        }

        // Not where a jump lands: it began before.
        bool overtimeBegins = !reset && state.Rules.Overtime && _timerRules?.Overtime != true;
        _timerRules = rules;

        if (rules is not null)
        {
            TellTimers(new HudGameEvent(ClientEvent(0, "teamplay_update_timer"), state.CurTime, state.Players ?? [], state.LocalIndex, state.Rules, string.Empty, 0));

            // :3762-3765.
            if (overtimeBegins)
            {
                SayOvertime(state);
            }
        }
    }

    /// <summary>How many warnings of a capture the last frame had seen; null before the first and while there is no objective resource.</summary>
    private int? _captureWarnings;

    /// <summary>The announcer's warnings that a point is being taken, which the client's objective resource plays (c_tf_objective_resource.cpp:136, c_team_objectiveresource.cpp:417, B1337).</summary>
    private void SayCaptureWarnings(HudState state, bool reset)
    {
        IReadOnlyList<string>? warnings = state.Objectives?.Warnings;

        for (int index = reset ? int.MaxValue : _captureWarnings ?? int.MaxValue; index < warnings?.Count; index++)
        {
            Viewport.SoundEmitter?.Invoke(warnings[index]);
        }

        _captureWarnings = warnings?.Count;
    }

    /// <summary>`CTFGameRules::HandleOvertimeBegin` (tf_gamerules.cpp:18541): the announcer, which the client plays itself (B1334).</summary>
    private void SayOvertime(HudState state)
    {
        if (state.HasLocalPlayer)
        {
            Viewport.SoundEmitter?.Invoke("Game.Overtime");
        }
    }

    /// <summary>Every `CTFHudTimeStatus` hears an event of the timers'.</summary>
    private void TellTimers(HudGameEvent fired)
    {
        MatchStatus.TimePanel.HandleGameEvent(fired);
        KothTimeStatus.BluePanel.HandleGameEvent(fired);
        KothTimeStatus.RedPanel.HandleGameEvent(fired);
        StopWatch.TimePanel.HandleGameEvent(fired);
    }

    /// <summary>`USER_MESSAGE( RDTeamPointsChanged )` fires `rd_team_points_changed` client-side (clientmode_tf.cpp:2373-2388, B1332).</summary>
    /// <param name="tick">The message's tick.</param>
    /// <param name="body">Its body: a short, then two bytes.</param>
    /// <returns>The event.</returns>
    public static SceneGameEvent RobotPointsChanged(int tick, ReadOnlySpan<byte> body) =>
        ClientEvent(tick, "rd_team_points_changed") with
        {
            Values = new Dictionary<string, object?>
            {
                ["points"] = (int)System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(body), ["team"] = (int)body[2], ["method"] = (int)body[3],
            },
        };

    /// <summary>An event the client fires itself, with no fields — `FireEventClientSide`.</summary>
    private static SceneGameEvent ClientEvent(int tick, string name) =>
        new(tick, name, new Dictionary<string, object?>(), new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 0 };

    /// <summary>
    /// What the local `C_TFPlayer` does for the item effect meters as its data changes: `OnPlayerClassChange` sets the meters'
    /// player (c_tf_player.cpp:4536, :5257), a new `m_iSpawnCounter` runs `ClientPlayerRespawn`, which fires
    /// `localplayer_respawn` (:4543, :7951), and the entity's destructor clears them (:4072).
    /// </summary>
    /// <remarks>
    /// A seek restarts playback, so the local player is made again: its `m_iOldPlayerClass` and `m_iOldSpawnCounter` start
    /// from a new entity's 0. **Interpolated:** once per frame rather than per packet.
    /// </remarks>
    private void LocalPlayerLifecycle(HudState state, bool reset)
    {
        ScenePlayer? local = state.HasLocalPlayer ? state.Player(state.LocalIndex) : null;

        if (reset || local?.EntityIndex != _meterPlayer)
        {
            if (_meterPlayer != 0)
            {
                ItemEffectMeters.ClearExistingMeters();
            }

            _meterPlayer = local?.EntityIndex ?? 0;
            _lastClass = 0;
            _lastSpawnCounter = 0;
        }

        if (local is not { } player)
        {
            return;
        }

        if ((player.PlayerClass ?? 0) != _lastClass)
        {
            _lastClass = player.PlayerClass ?? 0;
            ItemEffectMeters.SetPlayer(player);
        }

        if ((player.SpawnCounter ?? 0) != _lastSpawnCounter)
        {
            _lastSpawnCounter = player.SpawnCounter ?? 0;
            ItemEffectMeters.HandleGameEvent(ClientEvent(0, TfHudTournament.Respawn), state);
            Tournament.HandleGameEvent(ClientEvent(0, TfHudTournament.Respawn), state);

            // `CTFHudEscort::FireGameEvent` (tf_hud_escort.cpp:988): the alarm reset on the local player's respawn.
            ObjectiveStatus.Escort.ResetAlarm();
            ObjectiveStatus.MultipleEscort.BluePanel.ResetAlarm();
            ObjectiveStatus.MultipleEscort.RedPanel.ResetAlarm();
        }
    }
}
