using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CEscortHillPanel` (game/client/tf/tf_hud_escort.cpp:37): a hill's arrows along the track, scrolling while the cart is on it.</summary>
/// <remarks>
/// The UV scroll steps 0.02 a paint (:112), so its speed follows the frame rate in Valve's too; here it follows the clock at 66
/// steps a second.
/// </remarks>
public sealed class TfEscortHillPanel : VguiPanel, IVguiTickSignal
{
    private const string Material = "hud/cart_track_arrow";

    /// <summary>`TF_ESCORT_HILL_ALPHA_CYCLE_TIME`: the tick, in seconds (750 ms).</summary>
    public const float AlphaCycleTime = 0.75f;

    private bool _fadingOut = true;

    /// <summary>`CEscortHillPanel( parent, name )`, with `AddTickSignal( GetVPanel(), TF_ESCORT_HILL_ALPHA_CYCLE_TIME )` (:54).</summary>
    /// <param name="parent">The escort panel.</param>
    /// <param name="name">`hill_panel%d`.</param>
    public TfEscortHillPanel(VguiPanel parent, string name)
        : base(parent, name) => new HudTickSignal(this, this, (int)(AlphaCycleTime * 1000)).Add();

    /// <summary>`OnTick` (:57), every 750 ms of real time on the viewport's list: on the hill the cart is on, an alpha fade between 32 and 96 each tick, else 64; nothing while hidden.</summary>
    public void OnTick()
    {
        if (!Visible)
        {
            return;
        }

        if (OnHill)
        {
            HudViewport.Of(this)?.Animations.RunAnimationCommand(
                this, "alpha", (_fadingOut ? 32f : 96f, 0f, 0f, 0f), 0f, AlphaCycleTime, VguiAnimationController.Interpolator.Linear);
            _fadingOut = !_fadingOut;
        }
        else
        {
            SetAlpha(64f);
            _fadingOut = true;
        }
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:82) ends at alpha 64.</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();
        SetAlpha(64f);
    }

    /// <summary>`m_nHill`.</summary>
    public int Hill { get; set; }

    /// <summary>`m_nTeam`.</summary>
    public int Team { get; set; }

    /// <summary>Whether the cart is on this hill: `IsTrainOnHill`, which the watcher sets from its progress (c_team_train_watcher.cpp).</summary>
    public bool OnHill { get; set; }

    /// <summary>`IsHillDownhill`.</summary>
    public bool Downhill { get; set; }

    /// <summary>`m_flUVScroll`.</summary>
    public float Scroll { get; set; }

    /// <inheritdoc/>
    /// <remarks>`Paint` (:100): the arrow texture across the panel, mirrored downhill.</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        (int textureWide, int textureTall) = surface.DrawGetTextureSize(Material);
        float uvWide = textureTall > 0 && textureWide > 0 ? Wide / (textureWide * (Tall / (float)textureTall)) : 1f;
        float left = Scroll;
        float right = uvWide + Scroll;

        surface.DrawSetTexture(Material);
        surface.DrawSetColor((255, 255, 255, 255));

        Span<VguiVertex> quad = Downhill
            ? [new(0, 0, right, 0), new(Wide, 0, left, 0), new(Wide, Tall, left, 1), new(0, Tall, right, 1)]
            : [new(0, 0, left, 0), new(Wide, 0, right, 0), new(Wide, Tall, right, 1), new(0, Tall, left, 1)];

        surface.DrawTexturedPolygon(quad);
    }
}

/// <summary>`CTFHudEscortProgressBar` (tf_hud_escort.cpp:322): the coloured fill of a multiple-train track up to the cart.</summary>
/// <param name="parent">The escort panel.</param>
/// <param name="name">The panel's name.</param>
public sealed class TfEscortProgressBar(VguiPanel? parent, string? name) : VguiImagePanel(parent, name)
{
    /// <inheritdoc/>
    public override string ClassName => "CTFHudEscortProgressBar";

    /// <summary>`m_flPercent`.</summary>
    public float Percentage { get; set; }

    /// <summary>`m_nTeam`.</summary>
    public int Team { get; set; } = 3;

    /// <inheritdoc/>
    /// <remarks>`Paint` (:359): the team's track up to the cart and a line at its end.</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (Percentage <= 0f)
        {
            return;
        }

        string material = Team switch
        {
            2 => "hud/cart_track_red_opaque",
            3 => "hud/cart_track_blue_opaque",
            _ => "hud/cart_track_neutral_opaque",
        };
        int middle = (int)(Wide * Percentage);

        surface.DrawSetTexture(material);
        surface.DrawSetColor((255, 255, 255, 210));
        surface.DrawTexturedPolygon([new(0, 0, 0, 0), new(middle, 0, 1, 0), new(middle, Tall, 1, 1), new(0, Tall, 0, 1)]);
        surface.DrawSetColor((245, 229, 196, 210));
        // `DrawLine( nMiddle - 1, 0, nMiddle - 1, nBarH )`: a vertical line, one pixel wide.
        surface.DrawFilledRect(middle - 1, 0, middle, Tall);
    }
}

/// <summary>`CTFHudMultipleEscort` (tf_hud_escort.cpp:1120): a track per team, the local player's on top.</summary>
public sealed class TfHudMultipleEscort : VguiEditablePanel
{
    private int _topTeam = -1;

    /// <summary>`CTFHudMultipleEscort( parent, name )`: BLU's and RED's panels.</summary>
    /// <param name="parent">The objective status.</param>
    public TfHudMultipleEscort(VguiPanel parent)
        : base(parent, "ObjectiveStatusMultipleEscort")
    {
        BluePanel = new TfHudEscort(this, "BlueEscortPanel");
        RedPanel = new TfHudEscort(this, "RedEscortPanel") { Team = 2 };
    }

    /// <summary>`m_pBluePanel`.</summary>
    public TfHudEscort BluePanel { get; }

    /// <summary>`m_pRedPanel`.</summary>
    public TfHudEscort RedPanel { get; }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:1177): `if_blue_is_top` for a BLU player, else `if_red_is_top`.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);

        HudState state = HudViewport.Of(this)?.State ?? default;
        string top = state.Team == 3 ? "if_blue_is_top" : "if_red_is_top";
        string[]? conditions = state.Rules.MultipleTrains ? [top] : null;

        LoadControlSettings("resource/UI/ObjectiveStatusMultipleEscort.res", context, conditions);
    }

    /// <summary>Both panels' updates, and `localplayer_changeteam`'s top panel (:1213-1241).</summary>
    /// <param name="state">The game state.</param>
    public void Update(HudState state)
    {
        if (state.Team != _topTeam)
        {
            _topTeam = state.Team;
            BluePanel.TopPanel = state.Team == 3;
            RedPanel.TopPanel = state.Team != 3;
            InvalidateLayout(reloadScheme: true);
        }

        BluePanel.Visible = Visible;
        RedPanel.Visible = Visible;
        BluePanel.Update(state);
        RedPanel.Update(state);
    }
}

/// <summary>`CEscortStatusTeardrop` (game/client/tf/tf_hud_escort.cpp:158): the status over the cart while the local player stands on its point.</summary>
public sealed class TfEscortStatusTeardrop : VguiEditablePanel
{
    private readonly VguiLabel _barText;
    private readonly VguiIconPanel _blocked;
    private readonly VguiImagePanel _capping;
    private bool _shown;

    /// <summary>`CEscortStatusTeardrop( parent )`: its text, teardrop, blocked icon and capping image.</summary>
    /// <param name="parent">The escort item panel.</param>
    public TfEscortStatusTeardrop(VguiPanel parent)
        : base(parent, "EscortTeardrop")
    {
        _barText = new VguiLabel(this, "ProgressText");
        _ = new VguiIconPanel(this, "Teardrop");
        _blocked = new VguiIconPanel(this, "Blocked");
        _capping = new VguiImagePanel(this, "Capping");
    }

    /// <inheritdoc/>
    public override string ClassName => "CEscortStatusTeardrop";

    /// <summary>`m_pBarText`'s localization key, as last set.</summary>
    public string? BarTextKey { get; private set; }

    /// <summary>`UpdateBarText` (:257)'s key for a point the local player is on but not capping unblocked.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="point">The point.</param>
    /// <returns>The key, or empty.</returns>
    public static string BarText(HudState state, SceneControlPoint point)
    {
        int team = state.Team;

        if (!TfControlPointProgressBar.PointsMayBeCaptured(state))
        {
            return "#Team_Capture_NotNow";
        }

        // "Player is blocking an enemy capture".
        if (point.CappingTeam != 0 && point.CappingTeam != team && point.Blocked)
        {
            return "#Team_Blocking_Capture";
        }

        if (point.Owner == team)
        {
            return "#Team_Capture_OwnPoint";
        }

        // "disguised spies etc can't cap or block".
        if (TfControlPointProgressBar.PlayerMayNotCapture(state) is { } reason)
        {
            return reason;
        }

        return point.CappingTeam == team ? "#Team_Progress_Blocked" : string.Empty;
    }

    /// <summary>`SetupForPoint` (:199), and `IsVisible` (:185) hiding it in the freeze cam or under a "mid" lock.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="index">The point, or -1.</param>
    public void SetupForPoint(HudState state, int index)
    {
        if (state.Objectives is not { } objectives || !state.HasLocalPlayer)
        {
            return;
        }

        if (index == -1 || state.RoundState == TfControlPointProgressBar.RoundTeamWin)
        {
            _shown = false;
        }
        else
        {
            _shown = true;

            SceneControlPoint point = objectives.Points[index];
            bool capBlocked = TfControlPointProgressBar.CapIsBlocked(point);

            if (!capBlocked && point.CappingTeam != 0 && point.CappingTeam != point.Owner && point.CappingTeam == state.Team)
            {
                // "it's not blocked and we're capping".
                _blocked.Visible = false;
                _capping.Visible = true;
                _barText.Visible = false;
            }
            else
            {
                _capping.Visible = false;
                _blocked.Visible = true;
                _barText.Visible = true;
                BarTextKey = BarText(state, point);
                _barText.SetText(BarTextKey, HudViewport.Of(this)?.Context?.Localize);
            }

            InvalidateLayout();
        }

        ApplyVisibility(state);
    }

    /// <summary>`IsVisible` (:185): the freeze cam and a "mid" render group lock hide it whatever it was set to.</summary>
    /// <param name="state">The game state.</param>
    public void ApplyVisibility(HudState state) =>
        Visible = _shown && state.ObserverMode != ObserverModes.FreezeCam && HudViewport.Of(this)?.IsRenderGroupLocked("mid") != true;
}

/// <summary>`CTFHudEscort` (game/client/tf/tf_hud_escort.cpp:395): a payload track, its points, its hills and the cart along it.</summary>
/// <remarks>
/// **From state each think, where the engine waits for its events**: the watcher's changes come through
/// the host's client entities, so a seek lands on what playing accumulated. **Not ported:** `cl_hud_minmode`'s swoop size, the freeze-cam
/// screenshot check, and Helltower's hell, which hides both payload panels (tf_hud_objectivestatus.cpp:280-284). The
/// objective resource's track is read afresh each host frame and shared only when unchanged.
/// </remarks>
public sealed class TfHudEscort : VguiEditablePanel, IVguiTickSignal
{
    private const int TeamRed = 2;
    private const float RecedeCountdown = 20f;

    private readonly VguiEditablePanel _itemPanel;
    private readonly VguiImagePanel _speedBackwards;
    private readonly VguiImagePanel _capPlayerImage;
    private readonly TfExLabel _capNumPlayers;
    private readonly VguiImagePanel _itemImage;
    private readonly VguiImagePanel _itemImageBottom;
    private readonly VguiImagePanel _blocked;
    private readonly VguiImagePanel _itemImageAlert;
    private readonly VguiImagePanel _cpTemplate;
    private readonly VguiImagePanel _levelBar;
    private readonly TfEscortProgressBar _progressBar;
    private readonly TfEscortHillPanel[] _hills = new TfEscortHillPanel[SceneTrack.MaxHills];
    private readonly List<VguiImagePanel> _icons = [];
    private readonly List<int> _iconPoints = [];
    private readonly List<(int Owner, bool Opaque)> _iconOwners = [];
    private TfControlPointSwoop? _swoop;
    private bool _multipleTrains;
    private int _hillCount;
    private bool _haveValidPointPositions;
    private bool _alarm;
    private int? _alarmTeam;
    private (int Index, SceneControlPoint? Point)? _teardropFor;
    private int? _capHudParity;

    // A resource with no track reads as no hills, no alarm and no distances.
    private static readonly SceneTrack NoTrack = new([], [0, 0, 0, 0], [], [false, false, false, false], []);
    private (int Speed, int Players) _speed;

    /// <summary>The seek (<see cref="HudViewport.Seeks"/>) in which a tick last found the layout right for the map's trains and hills.</summary>
    private int _settledSeek;
    private float _swoopSeen;
    private float _swoopFrom;

    /// <summary>`CTFHudEscort( parent, name )` (:395).</summary>
    /// <param name="parent">The objective status, or the multiple escort.</param>
    /// <param name="name">The panel's name.</param>
    public TfHudEscort(VguiPanel parent, string name)
        : base(parent, name)
    {
        _itemPanel = new VguiEditablePanel(this, "EscortItemPanel");
        _speedBackwards = new VguiImagePanel(_itemPanel, "Speed_Backwards");
        _capPlayerImage = new VguiImagePanel(_itemPanel, "CapPlayerImage");
        _capNumPlayers = new TfExLabel(_itemPanel, "CapNumPlayers");
        _itemImage = new VguiImagePanel(_itemPanel, "EscortItemImage");
        _itemImageBottom = new VguiImagePanel(_itemPanel, "EscortItemImageBottom");
        _blocked = new VguiImagePanel(_itemPanel, "Blocked");
        _itemImageAlert = new VguiImagePanel(_itemPanel, "EscortItemImageAlert");
        Status = new TfEscortStatusTeardrop(_itemPanel);
        _ = new VguiImagePanel(this, "HomeCPIcon");
        _cpTemplate = new VguiImagePanel(this, "SimpleControlPointTemplate");
        _levelBar = new VguiImagePanel(this, "LevelBar");
        _progressBar = new TfEscortProgressBar(this, "ProgressBar");

        // `AddTickSignal( GetVPanel(), 100 )` (:450), before the hills join with their own (:477, :54).
        new HudTickSignal(this, this, 100).Add();

        for (int hill = 0; hill < _hills.Length; hill++)
        {
            _hills[hill] = new TfEscortHillPanel(this, $"hill_panel{hill}") { Hill = hill, Team = Team };
        }
    }

    /// <summary>`m_nTeam`: BLU by default (:445).</summary>
    public int Team { get; set; } = 3;

    /// <summary>`m_bTopPanel` (:446).</summary>
    public bool TopPanel { get; set; } = true;

    /// <summary>`m_pEscortItemPanel`.</summary>
    public VguiEditablePanel ItemPanel => _itemPanel;

    /// <summary>`m_pStatus`.</summary>
    public TfEscortStatusTeardrop Status { get; }

    /// <summary>`m_bAlarm`.</summary>
    public bool Alarm => _alarm;

    /// <summary>`localplayer_respawn` and `localplayer_changeteam` (:988-999): the alarm reset, restarted by the next update if due.</summary>
    public void ResetAlarm()
    {
        _alarm = false;
        UpdateAlarmAnimations();
    }

    /// <summary>`UpdateAlarmAnimations` (:656): with several trains, the alert shown and pulsing while the alarm sounds.</summary>
    private void UpdateAlarmAnimations()
    {
        VguiAnimationController? animations = HudViewport.Of(this)?.Animations;

        if (_multipleTrains && _alarm)
        {
            _itemImageAlert.Visible = true;
            animations?.StartAnimationSequence(_itemPanel, "HudCartAlarmPulse");
            return;
        }

        _itemImageAlert.Visible = false;

        // Valve's own sequence name, with the `event` prefix no script defines (:678, :689).
        animations?.StartAnimationSequence(_itemPanel, "eventHudCartAlarmPulseStop");
    }

    /// <summary>`UpdateStatusTeardropFor( m_iCurrentCP )` (:1006): only the local team's group and panel with several trains.</summary>
    private void UpdateStatusTeardrop(HudState state, SceneObjectives objectives)
    {
        int index = state.TouchedPoint;

        if (_multipleTrains
            && ((index != -1 && index < objectives.Points.Count && objectives.Points[index].Group != Team - 2)
                || (state.HasLocalPlayer && Team != state.Team)))
        {
            Status.ApplyVisibility(state);
            return;
        }

        // Valve calls this on `controlpoint_updateimages`, `_updatecapping`, `_starttouch` and `_endtouch` (:930-983), not every
        // tick: so on a change of the point stood on or of that point's networked state, which those events announce. A
        // disguise or stealth starting mid-stand leaves the text as it was until then, as Valve's does.
        index = index >= objectives.Points.Count ? -1 : index;
        SceneControlPoint? point = index >= 0 ? objectives.Points[index] : null;

        if ((index, point) != _teardropFor)
        {
            _teardropFor = (index, point);
            Status.SetupForPoint(state, index);
            return;
        }

        Status.ApplyVisibility(state);
    }

    /// <summary>Whether the cart is drawn: `IsVisible`'s `m_bHaveValidPointPositions` (:507).</summary>
    public bool HaveValidPointPositions => _haveValidPointPositions;

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:565): the layout with the team's, the trains' and the hills' conditions.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);

        if (_swoop is null && HudViewport.Of(this) is { } viewport)
        {
            // :434-437: the highlight swoop lives on the viewport.
            _swoop = new TfControlPointSwoop(viewport, "EscortHilightSwoop") { ZPos = 10 };
        }

        LoadControlSettings("resource/UI/ObjectiveStatusEscort.res", context, Conditions(Team, _multipleTrains, TopPanel, _hillCount));

        _itemImageBottom.Visible = _multipleTrains && !TopPanel;
        _itemImage.Visible = !_multipleTrains || TopPanel;
        _alarm = false;

        // A layout a seek itself caused, before the bar's first settled tick (B1016): playing there it came long before, so
        // what the `.res` just put back is said again. Any other stays back until the next change, as in TF2.
        if (HudViewport.Of(this) is { PreRolls: true } sought && sought.Seeks != _settledSeek)
        {
            _speed = default;
            _capHudParity = null;
        }
    }

    /// <summary>The `.res` conditions `ApplySchemeSettings` builds (:569-624).</summary>
    /// <param name="team">`m_nTeam`.</param>
    /// <param name="multipleTrains">`m_bMultipleTrains`.</param>
    /// <param name="topPanel">`m_bTopPanel`.</param>
    /// <param name="hills">`m_nNumHills`.</param>
    /// <returns>The condition names, or null for none.</returns>
    public static string[]? Conditions(int team, bool multipleTrains, bool topPanel, int hills)
    {
        if (team <= 1)
        {
            return null;
        }

        string colour = team == TeamRed ? "red" : "blue";
        List<string> conditions = [$"if_team_{colour}"];

        if (multipleTrains)
        {
            conditions.Add("if_multiple_trains");
            conditions.Add($"if_multiple_trains_{colour}");
            conditions.Add(topPanel ? "if_multiple_trains_top" : "if_multiple_trains_bottom");
        }
        else if (hills > 0)
        {
            conditions.Add("if_single_with_hills");
            conditions.Add($"if_single_with_hills_{colour}");
        }

        return [.. conditions];
    }

    /// <summary>
    /// The escort and control-point events (:870-999), each frame from this frame's state: a demo carries no `escort_*` event,
    /// as `C_TeamTrainWatcher::OnDataChanged` fires them client-side, so each handler runs when what it announces changes.
    /// </summary>
    /// <param name="state">The game state.</param>
    public void Update(HudState state)
    {
        if (state.Objectives is not { } objectives)
        {
            return;
        }

        SceneTrack track = objectives.Track ?? NoTrack;

        UpdateCpImages(objectives, track);
        LayOutHills(track, Team == TeamRed ? state.EscortRed.Progress : state.EscortBlue.Progress);

        SceneEscort escort = Team == TeamRed ? state.EscortRed : state.EscortBlue;

        // "controlpoint_updateimages" (:930-958), fired for every point whenever `m_iUpdateCapHudParity` changes
        // (c_team_objectiveresource.cpp:207-210): the blocked mark shown while any of the track's points is blocked.
        if (objectives.UpdateCapHudParity != _capHudParity)
        {
            _capHudParity = objectives.UpdateCapHudParity;
            bool anyBlocked = false;

            foreach (int point in _iconPoints)
            {
                anyBlocked |= point >= 0 && point < objectives.Points.Count && objectives.Points[point].Blocked;
            }

            _blocked.Visible = anyBlocked;
        }

        // "escort_speed" (:895-921), which the train watcher fires when the speed or the cappers change: backwards, the
        // cappers, and the blocked mark they hide. A scheme pass's `.res` puts these back to its defaults until the next
        // change, in Valve's too.
        if ((escort.Speed, escort.Players) != _speed)
        {
            _speed = (escort.Speed, escort.Players);
            _speedBackwards.Visible = escort.Speed < 0;
            bool showPlayers = escort.Speed > 0 && escort.Players > 0;
            _capPlayerImage.Visible = showPlayers;
            _capNumPlayers.Visible = showPlayers;
            _itemPanel.SetDialogVariable("numcappers", escort.Players.ToString(CultureInfo.InvariantCulture));

            if (showPlayers || escort.Speed < 0)
            {
                _blocked.Visible = false;
            }
        }

        // `localplayer_changeteam` (:994): the alarm reset, then the tick restarts it if the track still sounds. The first team
        // seen is no change.
        if (_alarmTeam is { } lastTeam && state.Team != lastTeam)
        {
            ResetAlarm();
        }

        _alarmTeam = state.Team;

        UpdateStatusTeardrop(state, objectives);

        // The swoop the tick started plays on in its own think.
        _swoop?.Step(_swoopFrom, state.CurTime, state.ObserverMode == ObserverModes.FreezeCam);

        Visible = Visible && _haveValidPointPositions && state.ObserverMode != ObserverModes.FreezeCam;
    }

    /// <summary>`OnTick` (:696), every 100 ms on the viewport's list.</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is { } viewport)
        {
            Tick(viewport.State);
        }
    }

    /// <summary>
    /// `OnTick` (:696): nothing off a payload map or while hidden; else the layout reloaded on a change of trains or hills, the
    /// alarm, the cart placed at `m_flProgress`, the recede countdown and the multiple-train bar.
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <remarks>
    /// *Interpolated:* "hidden" here includes `IsVisible`'s own tests, valid point positions and the freeze cam, which Valve's
    /// bypasses (:702); without valid positions the cart is not drawn either way.
    /// </remarks>
    public void Tick(HudState state)
    {
        if ((state.Rules.Present && state.Rules.GameType != TfHudObjectiveStatus.GameTypeEscort
                && state.Rules.HudType != TfHudObjectiveStatus.HudTypeEscort)
            || !Visible
            || state.Objectives is not { } objectives)
        {
            return;
        }

        SceneTrack track = objectives.Track ?? NoTrack;
        bool reload = false;

        if (state.Rules.Present && _multipleTrains != state.Rules.MultipleTrains)
        {
            _multipleTrains = state.Rules.MultipleTrains;
            reload = true;
        }

        if (_hillCount != track.HillCount(Team))
        {
            _hillCount = track.HillCount(Team);
            reload = true;
        }

        if (reload)
        {
            InvalidateLayout(reloadScheme: true);
        }
        else if (HudViewport.Of(this) is { } settled)
        {
            _settledSeek = settled.Seeks;
        }

        bool alarm = track.TrackAlarm(Team);

        if (alarm != _alarm)
        {
            _alarm = alarm;
            UpdateAlarmAnimations();
        }

        SceneEscort escort = Team == TeamRed ? state.EscortRed : state.EscortBlue;

        // "The escort item position approaches its actual pos" (:744-766). Valve reads `m_flProgress`, not the interpolated
        // value it computes on the line before: the cart jumps to each tick's progress.
        int x = _levelBar.X + (int)(_levelBar.Wide * escort.Progress);

        _itemPanel.X = x - (_itemPanel.Wide / 2);

        // `m_bShowSwoop` (:768-825): set by "escort_speed" when the cart starts to move, pending until a tick gets this far,
        // which places and starts the swoop for a player on a game team and clears it either way. A seek lands with the
        // last start pending, as the engine's replay, which runs no tick while it skips, does.
        // Another start is another value: compared by its bits, as it arrived.
        if (escort.SwoopStart > 0f && BitConverter.SingleToInt32Bits(escort.SwoopStart) != BitConverter.SingleToInt32Bits(_swoopSeen))
        {
            _swoopSeen = escort.SwoopStart;

            if (_swoop is not null && state.HasLocalPlayer && state.Team > TfControlPointPulseable.LastSharedTeam)
            {
                PlaceSwoop(_swoop, state, x - (int)(12f * (HudViewport.Of(this)?.Wide ?? 640) / 640f));
                _swoopFrom = state.CurTime;
            }
        }

        // "5 second countdown to receding" (:829-842), which hides the blocked mark.
        float secondsToRecede = Math.Max(0f, escort.RecedeTime <= 0f ? 0f : escort.RecedeTime - state.CurTime);

        if (secondsToRecede is > 0f and <= RecedeCountdown)
        {
            _itemPanel.SetDialogVariable("recede", ((int)secondsToRecede + 1).ToString(CultureInfo.InvariantCulture));
            _blocked.Visible = false;
        }
        else
        {
            _itemPanel.SetDialogVariable("recede", string.Empty);
        }

        _progressBar.Visible = _multipleTrains;
        _progressBar.Team = Team;
        _progressBar.Percentage = escort.Progress;
    }

    /// <summary>`CSimpleControlPoint::UpdateImage` (tf_hud_escort.h:126): the point's owner, opaque with several trains or hills.</summary>
    /// <param name="owner">`GetOwningTeam`.</param>
    /// <param name="opaque">Whether the opaque image is used.</param>
    /// <returns>The image.</returns>
    public static string PointImage(int owner, bool opaque)
    {
        string colour = owner switch
        {
            3 => "blue",
            TeamRed => "red",
            _ => "neutral",
        };

        return opaque ? $"../hud/cart_point_{colour}_opaque" : $"../hud/cart_point_{colour}";
    }

    /// <summary>`UpdateCPImages` (:1046): an icon per visible point in the mini-round, at its path distance along the bar.</summary>
    private void UpdateCpImages(SceneObjectives objectives, SceneTrack track)
    {
        int valid = 0;
        int count = 0;
        bool opaque = _multipleTrains || _hillCount > 0;

        for (int point = 0; point < objectives.Points.Count; point++)
        {
            SceneControlPoint cp = objectives.Points[point];

            if (!cp.InMiniRound || !cp.Visible || (_multipleTrains && cp.Group != Team - 2))
            {
                continue;
            }

            if (count == _icons.Count)
            {
                _icons.Add(new VguiImagePanel(this, $"cp_{point}"));
                _iconPoints.Add(point);
            }

            VguiImagePanel icon = _icons[count];
            float distance = point < track.PathDistances.Count ? track.PathDistances[point] : 0f;

            _iconPoints[count] = point;
            icon.SetShouldScaleImage(true);
            (icon.X, icon.Y, icon.Wide, icon.Tall) = (_levelBar.X + (int)(_levelBar.Wide * distance) - (_cpTemplate.Wide / 2), _cpTemplate.Y, _cpTemplate.Wide, _cpTemplate.Tall);
            icon.ZPos = _cpTemplate.ZPos;
            icon.Visible = true;

            // `SetImage` returns early on the same name, so only a change of owner or opacity builds a name.
            if (_iconOwners.Count <= count)
            {
                _iconOwners.Add((-1, false));
            }

            if (_iconOwners[count] != (cp.Owner, opaque))
            {
                _iconOwners[count] = (cp.Owner, opaque);
                icon.SetImage(PointImage(cp.Owner, opaque));
            }
            valid += distance > 0f ? 1 : 0;
            count++;
        }

        // Valve deletes and remakes the icons; these are kept and hidden, so a mini-round change makes none afresh.
        for (int extra = count; extra < _icons.Count; extra++)
        {
            _icons[extra].Visible = false;
            _iconPoints[extra] = -1;
        }

        // "we don't want to draw if we haven't got good point positions yet"
        _haveValidPointPositions = valid > 0;
    }

    /// <summary>`PerformLayout`'s hills (:516-560), and the watcher's `SetTrainOnHill` from its progress.</summary>
    private void LayOutHills(SceneTrack track, float progress)
    {
        for (int hill = 0; hill < _hills.Length; hill++)
        {
            TfEscortHillPanel panel = _hills[hill];

            panel.Team = Team;
            panel.Visible = hill < _hillCount;

            if (!panel.Visible)
            {
                continue;
            }

            (float start, float end) = track.Hill(Team, hill);
            int left = (int)(_levelBar.Wide * start);
            int right = (int)(_levelBar.Wide * end);

            (panel.X, panel.Y, panel.Wide, panel.Tall) = (_levelBar.X + left, _levelBar.Y, right - left, _levelBar.Tall);
            panel.ZPos = _levelBar.ZPos + 1;
            panel.OnHill = progress >= start && progress <= end;
            panel.Downhill = track.IsDownhill(Team, hill);
        }
    }

    /// <summary>The highlight's bounds when the tick starts it (:779-818): over the cart, by the track's layout.</summary>
    private void PlaceSwoop(TfControlPointSwoop swoop, HudState state, int swoopX)
    {
        int screenWide = HudViewport.Of(this)?.Wide ?? 640;
        int screenTall = HudViewport.Of(this)?.Tall ?? 480;
        float xres = screenWide / 640f;
        float yres = screenTall / 480f;
        int yOffset = (int)(138 * yres);
        int xOffset = 0;
        int wide = (int)(24 * xres);
        int tall = (int)(100 * yres);

        if (_multipleTrains)
        {
            (wide, tall, xOffset) = ((int)(20 * xres), (int)(70 * yres), (int)(2 * xres));
            yOffset = state.Team == Team ? (int)(97 * yres) : (int)(61 * yres);
        }
        else if (HudViewport.ConVarsOf(this).GetBool("cl_hud_minmode"))
        {
            // :807-813: the smaller swoop of the minimal HUD.
            (yOffset, xOffset, wide, tall) = ((int)(96 * yres), (int)(4 * xres), (int)(16 * xres), (int)(70 * yres));
        }

        int middle = _levelBar.Y + (_levelBar.Tall / 2);

        (swoop.X, swoop.Y, swoop.Wide, swoop.Tall) = (AbsX + swoopX + xOffset, AbsY + middle - yOffset, wide, tall);
    }
}
