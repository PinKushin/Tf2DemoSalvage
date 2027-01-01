using System;
using System.Collections.Generic;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a demo can say about whose eyes the view is using.</summary>
/// <remarks>
/// **An abstraction rather than the host itself, for the reason D54 gives**: a test that had to
/// supply a <see cref="DemoHost"/> would have to play one.
/// Three members is everything the eye view asks, so a stand-in is a dozen lines.
///
/// The same shape as <see cref="IViewmodelSource"/>, deliberately — that seam already exists for the
/// same reason, and two different arrangements for one problem is how they drift.
/// </remarks>
public interface IEyeSource
{
    /// <summary>Whether this demo carries a recorded camera at all — the demo-KIND question.</summary>
    /// <remarks>
    /// True for a point-of-view recording, whose <c>democmdinfo_t</c> holds the camera the client
    /// computed; false for SourceTV, which leaves it zeroed, and for any demo whose <c>svc_ServerInfo</c> says
    /// SourceTV even with a view set — a client recording through a relay (B775). D128 hangs on this: a POV demo is
    /// PVS-limited, so every camera except the recorded one shows a world that was never
    /// transmitted.
    /// </remarks>
    public bool HasRecordedView { get; }

    /// <summary>The camera the recording client computed, when the demo carries one.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <returns>The recorded view, or null for a SourceTV demo.</returns>
    public RecordedView? RecordedViewAt(int tick);

    /// <summary>
    /// <c>CDemoPlayer::InterpolateViewpoint</c>'s view at the moment being drawn, or null when it sets none (B56).
    /// </summary>
    /// <param name="tick">The drawn frame's playback position, the fraction included.</param>
    /// <param name="interpolating">False while paused, which a host source draws as TF2 draws a paused frame (B399).</param>
    /// <returns>The viewpoint; a stand-in without a demo player answers the stepped view.</returns>
    public RecordedView? ViewpointAt(double tick, bool interpolating = true) => RecordedViewAt((int)Math.Floor(tick));

    /// <summary>Which entity did the recording, when the demo says.</summary>
    public int? RecorderEntityIndex { get; }

    /// <summary>Everyone present at a tick.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <returns>The players, which may be empty.</returns>
    public IReadOnlyList<ScenePlayer> PlayersAt(int tick);

    /// <summary>Everyone as drawn at a fraction of a tick, interpolated as the engine draws them (B747).</summary>
    /// <param name="tick">The drawn frame's playback position, the fraction included.</param>
    /// <param name="into">Where the players go; cleared first.</param>
    /// <param name="interpolating">False while paused, as the moment's own sample is (B399).</param>
    /// <remarks>A stand-in without a host answers the whole tick.</remarks>
    public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
    {
        ArgumentNullException.ThrowIfNull(into);

        into.Clear();

        foreach (ScenePlayer player in PlayersAt((int)Math.Floor(tick)))
        {
            into.Add(player);
        }
    }

    /// <summary>
    /// The recorder's `EyeAngles()` (`baseplayer_shared.cpp:303-321`) on his `pl.v_angle`: turned by his move parent where
    /// the source knows one (B936).
    /// </summary>
    /// <param name="tick">The drawn frame's playback position, the fraction included.</param>
    /// <param name="viewAngles">His `pl.v_angle` this frame.</param>
    /// <param name="interpolating">False while paused.</param>
    /// <returns>His eyes in the world; a stand-in without a host answers the angles themselves.</returns>
    public (float Pitch, float Yaw, float Roll) RecorderEyeAngles(
        double tick, (float Pitch, float Yaw, float Roll) viewAngles, bool interpolating = true) => viewAngles;

    /// <summary>`gpGlobals->curtime`, the clock `m_flDeathTime` is stamped on; null keeps the drawn tick's own seconds.</summary>
    public double? CurTime => null;

    /// <summary>`m_flFreezeFrameStartTime` while the recorder is in his freeze cam (<see cref="ClientEntity.FreezeFrameStart"/>); null outside one.</summary>
    public double? FreezeFrameStart => null;

    /// <summary>The recorder's third-person camera this frame (<see cref="DemoHost.ThirdPersonView"/>); null while the view is his eyes' own.</summary>
    public TauntCameraView? ThirdPersonView => null;

    /// <summary>The recorder's own eyes this frame (<see cref="DemoHost.RecorderEyes"/>); null where the source does not know them.</summary>
    public EyeView? RecorderEyes => null;

    /// <summary>The recorder's `GetPunchAngle()`, which a view through another's eyes takes too (`c_baseplayer.cpp:1759`).</summary>
    public Vector3 RecorderPunch => Vector3.Zero;
}

/// <summary>An open demo's client as a source of eyes: every answer is where the frame drawn left it, whatever tick is named.</summary>
/// <param name="moments">The demo.</param>
public sealed class DemoEyes(DemoMoments moments) : IEyeSource
{
    /// <inheritdoc />
    public bool HasRecordedView => moments.HasRecordedView;

    /// <inheritdoc/>
    public RecordedView? RecordedViewAt(int tick) => moments.HasRecordedView ? moments.Viewpoint : null;

    /// <inheritdoc/>
    public RecordedView? ViewpointAt(double tick, bool interpolating = true) => RecordedViewAt(0);

    /// <inheritdoc/>
    public int? RecorderEntityIndex => moments.Recorder;

    /// <inheritdoc/>
    public IReadOnlyList<ScenePlayer> PlayersAt(int tick) => moments.Players();

    /// <inheritdoc/>
    public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        foreach (ScenePlayer player in PlayersAt(0))
        {
            into.Add(player);
        }
    }

    /// <inheritdoc/>
    public (float Pitch, float Yaw, float Roll) RecorderEyeAngles(
        double tick, (float Pitch, float Yaw, float Roll) viewAngles, bool interpolating = true) => moments.RecorderEyeAngles(viewAngles);

    /// <inheritdoc/>
    public double? CurTime => moments.ServerTime;

    /// <inheritdoc/>
    public double? FreezeFrameStart =>
        moments.Host is { Entities: { } list } && list.Get(list.LocalPlayer) is { FreezeFrameStart: { } since } ? since : null;

    /// <inheritdoc/>
    public TauntCameraView? ThirdPersonView => moments.Host?.ThirdPersonView;

    /// <inheritdoc/>
    public EyeView? RecorderEyes => moments.Host?.RecorderEyes;

    /// <inheritdoc/>
    public Vector3 RecorderPunch => moments.Host?.RecorderPunch ?? Vector3.Zero;
}

/// <summary>Whose eyes the first-person view is using, and where they are.</summary>
/// <remarks>
/// **This was <c>MainForm.FollowedEntity</c>, <c>Spectated</c>, <c>FirstPersonCamera</c>,
/// <c>PlayerAt</c> and <c>Ducking</c>** (B188, D90). The only thing any of it wanted from a window
/// was the viewport's aspect ratio, which is one float and is now an argument.
///
/// **Valve computes a view on the PLAYER, dispatching on observer mode**: <c>C_BasePlayer::CalcView</c>
/// (<c>c_baseplayer.h:112</c>) hands off to <c>CalcObserverView</c> (<c>:455</c>), which picks
/// between <c>CalcInEyeCamView</c>, <c>CalcChaseCamView</c> and <c>CalcRoamingView</c>
/// (<c>:463</c>). None of that is in the window either.
///
/// **Two mechanisms behind one mode here, and which applies is a property of the demo.** A
/// point-of-view demo carries the camera the recording client computed, in <c>democmdinfo_t</c> —
/// used as it stands, because it already accounts for death, spectating and every observer mode.
/// Rebuilding it from the recorder's entity would be right while they lived and wrong for the rest:
/// measured, the two part company by 169 units on the 2009 demo the moment the recorder dies. A
/// SourceTV demo carries no camera, so the view is built from a player's own position and eye
/// angles, which is what the engine does when you spectate in game.
/// </remarks>
/// <summary>Whether first person was entered, and what to tell the log and the user.</summary>
/// <param name="Entered">Whether there were any eyes to borrow.</param>
/// <param name="Message">What the log records, naming which of the cases applied.</param>
/// <param name="Status">What the user is told, or null when nothing was refused.</param>
public readonly record struct FirstPersonEntry(bool Entered, string Message, string? Status);

/// <summary>What came of trying to follow somebody else.</summary>
/// <param name="Switched">Whether the target actually moved.</param>
/// <param name="Message">What happened, for the spectate log.</param>
public readonly record struct SpectatorSwitch(bool Switched, string Message);

/// <summary>Why a camera mode is refused on this demo, for the log and the status line.</summary>
/// <param name="Message">The full sentence for the log, naming the reason.</param>
/// <param name="Status">The short line for the status bar.</param>
public readonly record struct CameraRefusal(string Message, string Status);

/// <summary>The view's field of view and `default_fov` beside it.</summary>
/// <param name="World">`CViewSetup::fov`.</param>
/// <param name="Default">`default_fov`.</param>
public readonly record struct ViewFov(float World, int Default)
{
    /// <summary>`CBasePlayer::GetFOVDistanceAdjustFactor` (`baseplayer_shared.cpp:1786-1799`).</summary>
    /// <param name="localFov">The local player's `GetFOV()`.</param>
    /// <param name="defaultFov">His `GetDefaultFOV()`.</param>
    /// <returns><c>localFOV / defaultFOV</c>; 1 when they are equal or the default is below 0.001.</returns>
    /// <remarks>The engine's `localFOV == defaultFOV` early-out is left out: the ratio of equal values is exactly 1 too.</remarks>
    public static float DistanceAdjustFactor(float localFov, int defaultFov) =>
        defaultFov < 0.001f ? 1f : localFov / defaultFov;

    /// <summary>`fovViewmodel = GetViewModelFOV() - ( default_fov - fov )` (view.cpp:725): the viewmodel follows a zoom.</summary>
    /// <param name="viewmodelFov">`GetViewModelFOV()`.</param>
    public float Viewmodel(float viewmodelFov) => viewmodelFov - (Default - World);

    /// <summary>`viewEye.fov` as `CViewRender::Render` draws it: widened by the screen's width against 4:3 (view.cpp:1075-1083).</summary>
    /// <param name="aspect">`engine->GetScreenAspectRatio()`.</param>
    /// <param name="restricted"><see cref="RestrictsAspect"/>; true where a caller does not know, which is the default case.</param>
    /// <remarks>`limitedAspectRatio = MIN( aspectRatio, 1.85f * 0.75f )` when restricted, the ratio itself otherwise.</remarks>
    public float Rendered(float aspect, bool restricted = true) =>
        Hud.VguiModelPanel.ScaleFovByWidthRatio(
            World, restricted ? MathF.Min(aspect * 0.75f, 1.85f * 0.75f) : aspect * 0.75f);

    /// <summary>Whether the fov's widening stops at 1.85:1 (view.cpp:1077-1078).</summary>
    /// <param name="serverSwitch">The server's <c>sv_restrict_aspect_ratio_fov</c>, as an integer; 1 unless it said otherwise.</param>
    /// <param name="windowed"><c>engine->IsWindowedMode()</c>.</param>
    /// <param name="maxClients"><c>gpGlobals->maxClients</c>.</param>
    /// <returns>Above zero in a window on a multiplayer server, or exactly 2.</returns>
    public static bool RestrictsAspect(int serverSwitch, bool windowed, int maxClients) =>
        (serverSwitch > 0 && windowed && maxClients > 1) || serverSwitch == 2;

    /// <summary>The server convar <see cref="RestrictsAspect"/> reads.</summary>
    public const string RestrictAspectConVar = "sv_restrict_aspect_ratio_fov";

    /// <summary>`viewEye.fovViewmodel` as drawn: <see cref="Viewmodel"/> widened by the uncapped ratio (view.cpp:1084).</summary>
    /// <param name="viewmodelFov">`GetViewModelFOV()`.</param>
    /// <param name="aspect">`engine->GetScreenAspectRatio()`.</param>
    public float RenderedViewmodel(float viewmodelFov, float aspect) =>
        Hud.VguiModelPanel.ScaleFovByWidthRatio(Viewmodel(viewmodelFov), aspect * 0.75f);
}

public sealed class SpectatorView
{
    private readonly ILogger _spectate;

    /// <summary>The entity whose absence the log has been told about; null once that player is found again.</summary>
    /// <remarks>A different entity asked for is a different absence, so it is the index and not a flag.</remarks>
    private int? _saidAbsent;

    /// <summary>Creates a view over a demo.</summary>
    /// <param name="spectate">Where an overridden target that cannot be followed is reported.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spectate"/> is null.</exception>
    public SpectatorView(ILogger spectate)
    {
        ArgumentNullException.ThrowIfNull(spectate);

        _spectate = spectate;
    }

    /// <summary>Where eyes come from, set when a demo is loaded.</summary>
    /// <remarks>Null before one is, which is every frame of a freshly opened viewer.</remarks>
    /// <remarks>
    /// **A new demo starts the observer view afresh** (B745 review): the frame it cached, the freeze cam it found and the
    /// observer state belong to one recording, and the engine's local player is a new entity in the next.
    /// </remarks>
    public IEyeSource? Eyes
    {
        get => _eyes;
        set
        {
            _eyes = value;
            _frame = null;
            LastObserved = null;
            Observer = new ObserverCamera(new UniformRandomStream());

            // `LevelInit` clears the view's freeze frame (view.cpp:334-338).
            _freezeStarted = false;
            _freezeEnded = true;
            _freezeEndedLast = true;
        }
    }

    private IEyeSource? _eyes;

    /// <summary>The entity <c>--spectate</c> named, or null to choose automatically.</summary>
    /// <remarks>Also what the target-cycling key writes, so both routes are one piece of state.</remarks>
    public int? Spectating { get; set; }

    /// <summary>Which entity the camera is following at a tick, or null.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <returns>The entity index, or null when nobody is followed.</returns>
    /// <remarks>
    /// Asked in one place so the two decisions cannot disagree — this decides which player is hidden
    /// from their own view, and a mismatch would hide the wrong body or leave the followed one
    /// standing in front of the lens.
    /// </remarks>
    public int? Followed(int tick)
    {
        if (Eyes is not { } eyes)
        {
            return null;
        }

        if (eyes.RecordedViewAt(tick) is null)
        {
            return Target(tick)?.EntityIndex;
        }

        // **In-eye, the recorder sees through his target's eyes** (B417): the target's body is the one hidden and his
        // viewmodel the one drawn. `CBaseViewModel::ShouldTransmit` sends the target's viewmodel for exactly this
        // (`baseviewmodel.cpp:91`). In every other observer mode the recorder names no one whose eyes he is in.
        return PlayerAt(eyes, tick, eyes.RecorderEntityIndex) is
            { ObserverMode: ObserverModes.InEye, ObserverTarget: { } target }
            ? target
            : eyes.RecorderEntityIndex;
    }

    /// <summary>The player whose view is being drawn, as a player rather than an index.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <returns>The player, or null when nobody is followed or they are absent from the roster.</returns>
    /// <remarks>
    /// **<see cref="Followed"/> resolved to a player, and the distinction from <see cref="Target"/>
    /// is the whole of B225.** `Target` is `SpectatorTarget.Choose` — the lowest entity index on a
    /// playing team — which is who a SourceTV recording should watch. A POINT-OF-VIEW demo carries
    /// the recorder's own camera instead, and the recorder is usually somebody else entirely.
    ///
    /// Asking `Target` about a POV demo therefore answers about the wrong person. The owner watched
    /// his own recording play through his death and the viewer stayed in first person drawing his
    /// weapon, because some other player was alive and that is who was being asked. Measured on that
    /// demo: a thirty-second run straight through the death at tick 2008 drew the viewmodel 30 times
    /// and logged one mode line.
    ///
    /// **Built on `Followed` rather than repeating its test**, which is the point — its own remarks
    /// say it is *"asked in one place so the two decisions cannot disagree"*, and a second copy of
    /// "is there a recorded view" is exactly how they would come to.
    ///
    /// Null when the followed entity is not in the roster at this tick, which is ordinary early in
    /// a recording. Callers treat that as "no opinion" rather than as a refusal.
    /// </remarks>
    public ScenePlayer? Viewed(int tick) =>
        Eyes is { } eyes ? PlayerAt(eyes, tick, Followed(tick)) : null;

    /// <summary>The player being spectated at a tick, honouring an override.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <returns>The player, or null when nobody can be followed.</returns>
    /// <remarks>
    /// **One resolver, because two call sites decide different halves of the same picture** — the
    /// camera's position and which body to hide. They read this rather than
    /// <see cref="SpectatorTarget.Choose"/> directly, so an override cannot reach one and miss the
    /// other and leave a player standing in front of their own lens.
    ///
    /// The override falls back rather than failing when the named entity is not playing at this
    /// tick: a spy is dead, in the lobby, or another class for most of a match, and a viewer that
    /// went black for those stretches would be worse than one that shows somebody. It says so in the
    /// log rather than silently, because "I asked for entity 11 and got somebody else" is exactly
    /// the kind of thing that reads as a decode bug.
    /// </remarks>
    public ScenePlayer? Target(int tick)
    {
        if (Eyes is not { } eyes)
        {
            return null;
        }

        if (Picked(tick) is { } picked)
        {
            _saidAbsent = null;
            return picked;
        }

        // Said once per absence, not once per asking: every camera, the HUD and the sound step ask several times
        // a frame, and a viewer waiting at tick 0 for its seek wrote this line over a hundred times (B540).
        if (Spectating is { } wanted && _saidAbsent != wanted)
        {
            _saidAbsent = wanted;
            _spectate.LogWarning(
                "{Message}",
                $"--spectate {wanted} is not playing at tick {tick}; following the default");
        }

        return SpectatorTarget.Choose(eyes.PlayersAt(tick));
    }

    /// <summary>
    /// `GetPrimaryTarget` alone (`hltvcamera.cpp:275-292`): whom <see cref="Spectating"/> names, dead or alive, and nobody in his place. What a camera
    /// that stays put turns to (B1108).
    /// </summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <returns>The player, or null with nobody picked or one who is not there.</returns>
    public ScenePlayer? Picked(int tick) =>
        Eyes is { } eyes && Spectating is { } wanted ? PlayerAt(eyes, tick, wanted) : null;

    /// <summary>Whether the first-person view can be entered at a tick, and what to say.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <param name="aspect">The viewport's width over its height.</param>
    /// <returns>The decision, with the sentences that go with it.</returns>
    /// <remarks>
    /// **This was the decision half of <c>MainForm.ToggleFirstPerson</c>** (B188, D90). Whether
    /// there are eyes to borrow, and whose they are, is a question about the demo; what remains in
    /// the window is a mode flag, an invalidate and a status bar.
    ///
    /// **It returns sentences rather than a bool because refusing has to be VISIBLE.** A key that
    /// silently does nothing reads as a broken key, and the reason it can refuse is a real property
    /// of the demo rather than a failure: a recording can lose its subject mid-playback, and one
    /// with nobody in it has no eyes at all. A caller mapping a bool back to a sentence would be
    /// re-deriving the case this already established.
    ///
    /// **The two allowed cases are named separately and that is not decoration.** A POV demo carries
    /// the recorder's own view; a SourceTV recording carries none and a player is spectated instead.
    /// Which one is in play decides whether an angle that looks wrong is our defect or the
    /// recording's, and the log is where that gets settled after the fact.
    ///
    /// **Which case applies is asked PER TICK, and the form asked it per DEMO.** `MainForm` read
    /// `DemoPreRead.HasRecordedView`, which is true when the demo carries any recorded view at all
    /// — so on a demo whose recorded views stop partway it announced "following the recording's own
    /// camera" while <see cref="Eye"/> was in fact spectating a player, because `Eye` has always
    /// decided per tick. A deliberate correction rather than a move, and small: it changes a
    /// sentence in the log, not what is drawn.
    /// </remarks>
    public FirstPersonEntry Enter(int tick, float aspect)
    {
        if (Eye(tick, aspect) is null)
        {
            return new FirstPersonEntry(
                Entered: false,
                "first person unavailable: this demo has no recorded camera and no player to " +
                "follow at this tick",
                "No first-person view here: nothing to follow at this tick.");
        }

        return new FirstPersonEntry(
            Entered: true,
            Eyes?.RecordedViewAt(tick) is not null
                ? "first person on, following the recording's own camera"
                : "first person on, spectating a player (this demo has no recorded camera)",
            Status: null);
    }

    /// <summary>Follow the next player along, or the previous one.</summary>
    /// <param name="tick">The tick whose roster to walk.</param>
    /// <param name="reverse">Whether to go backwards.</param>
    /// <param name="fromPicked">
    /// Whether only one picked counts as followed: with nobody, TF2 starts at 1 (`hltvcamera.cpp:619-622`), which is the first after SourceTV itself.
    /// </param>
    /// <returns>Whether the target moved, and what to log.</returns>
    /// <remarks>
    /// **This was `MainForm.CycleTarget`** (B188, D90). Which player comes next is a question about
    /// a roster and about who can be observed at all; the window's only stake is that something
    /// changed and the view needs rebuilding.
    ///
    /// **`Spectating` is left ALONE when there is nobody else**, rather than being cleared or
    /// reassigned to the same value. A refusal that still wrote to the property would read
    /// identically in the log and differ only on screen.
    ///
    /// **Both counts are reported, because printing only the roster misled a real investigation.**
    /// The line said "of 12" from the roster while the cycle was choosing from the OBSERVABLE set —
    /// which on a POV demo is often one, since everyone outside the recorder's PVS is not `Drawn`.
    /// Clicking then returns the same player every time, `(at + 1) % 1` being 0, while the line
    /// claimed twelve candidates. Reporting both says which kind of nothing is happening: one
    /// reachable player out of twelve is a POV demo behaving correctly.
    /// </remarks>
    public SpectatorSwitch Cycle(int tick, bool reverse, bool fromPicked = false)
    {
        if (Eyes is not { } eyes)
        {
            return new SpectatorSwitch(Switched: false, "no demo open");
        }

        // **A point-of-view demo follows its recorder, and there is nobody else to give** (D128).
        // The other players exist in the file only where the recorder saw them — spectating one is
        // a view the recording cannot answer. TF2's playback of a POV demo offers no target
        // switching either; the spectator commands belong to SourceTV.
        if (eyes.HasRecordedView)
        {
            return new SpectatorSwitch(
                Switched: false,
                "a point-of-view recording follows its recorder; the other players were only "
                + "transmitted where the recorder saw them, so there is nobody else to spectate "
                + "(D128)");
        }

        IReadOnlyList<ScenePlayer> players = eyes.PlayersAt(tick);

        if (SpectatorTarget.Next(players, Spectating ?? (fromPicked ? 1 : Followed(tick)), reverse) is not { } next)
        {
            return new SpectatorSwitch(Switched: false, "nobody else to follow at this tick");
        }

        Spectating = next.EntityIndex;

        int reachable = SpectatorTarget.Observable(players).Count;

        return new SpectatorSwitch(
            Switched: true,
            $"following entity {next.EntityIndex} (team {next.Team}) " +
            $"of {reachable} observable ({players.Count} on the roster) " +
            $"at tick {tick}");
    }

    /// <summary>Whether this demo refuses a camera mode outright, and why.</summary>
    /// <param name="requested">The mode being asked for.</param>
    /// <returns>The refusal, or null when the mode is available on this demo.</returns>
    /// <remarks>
    /// **A point-of-view demo is locked to the recorder's view, and that is a property of the
    /// DEMO** (D128). The owner: *"we do exactly what tf2 does, because tryign to do anything else
    /// whould be creating information we dont have."* A POV recording is PVS-limited — entities
    /// outside the recorder's visibility were never transmitted — so a free camera pointed at the
    /// rest of the map does not show a room the viewer renders badly, it shows a room that was
    /// never recorded. TF2's own playback of a POV demo is the recorded view with no spectator UI
    /// at all; SourceTV keeps every mode, because an STV recording carries the whole server.
    ///
    /// First person stays allowed because it IS the recorded view — one mode, two mechanisms, per
    /// <see cref="CameraMode.FirstPerson"/> — and death inside it is already the engine's own
    /// fallback through <see cref="Effective"/>, which is the recorded death cam rather than a
    /// choice the viewer made.
    /// </remarks>
    public CameraRefusal? Refuses(CameraMode requested)
    {
        if (requested == CameraMode.FirstPerson || Eyes is not { HasRecordedView: true })
        {
            return null;
        }

        string mode = requested switch
        {
            CameraMode.ThirdPerson => "third person",
            CameraMode.Free => "the free camera",
            _ => "a camera that stays in place",
        };

        return new CameraRefusal(
            $"{mode} is refused on a point-of-view recording: entities outside the recorder's "
            + "view were never transmitted, so there is no world there to show (D128)",
            "POV demo: the camera is the recorder's own.");
    }

    /// <summary>Which camera mode is actually available, which death can change.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <param name="requested">The mode the user asked for.</param>
    /// <returns>The mode to draw through.</returns>
    /// <remarks>
    /// **A dead player cannot be watched from inside his own head, and the engine says so outright.**
    /// <c>C_HLTVCamera::CalcInEyeCamView</c> (<c>hltvcamera.cpp:307</c>):
    ///
    /// <code>
    /// if ( !pPlayer->IsAlive() )
    /// {
    ///     // if dead, show from 3rd person
    ///     CalcChaseCamView( eyeOrigin, eyeAngles, fov );
    ///     return;
    /// }
    /// </code>
    ///
    /// **Returned as a MODE rather than as a swapped camera, and that distinction is the whole
    /// fix.** Handing back the chase camera while the viewer still believed it was in first person
    /// would draw the weapon over a chase view, because
    /// <c>CViewRender::ShouldDrawViewModel</c> (<c>viewrender.cpp:974</c>) keys off
    /// <c>ShouldDrawLocalPlayer()</c> — that is, off the mode. Changing the mode carries both
    /// consequences the engine has: no viewmodel, and the followed player becomes visible.
    ///
    /// **This is what an earlier attempt got wrong** (D116). It implemented the citation above by
    /// emptying the dead player's hands while leaving the camera in his skull — half of a mechanism
    /// whose other half had nowhere to go, because there was no third-person mode to fall into. The
    /// mode existing is what lets this be one line instead of a special case.
    ///
    /// **Applied whichever way the eye would have been found**, recorded view or spectated target.
    /// A point-of-view demo's recorded view during death IS the death cam, which is third person in
    /// TF2 as well, so treating it as first person is the divergence rather than the fidelity.
    ///
    /// **A SECOND rule joins it, from a different system** (B225). The engine's own test for "is
    /// this view first person" is <c>C_BasePlayer::LocalPlayerInFirstPersonView</c>
    /// (<c>c_baseplayer.cpp:1919</c>), which allows only <c>OBS_MODE_NONE</c> and
    /// <c>OBS_MODE_IN_EYE</c> and returns false for everything else — *"Not looking at the local
    /// player, e.g. in a replay in third person mode or freelook."*
    ///
    /// **Both are needed, and neither implies the other.** The HLTV rule above is about a dead
    /// TARGET; this one is about an OBSERVING one, and a player who goes to spectator is alive by
    /// <c>m_lifeState</c> — spectating is not dying — so liveness cannot see them at all. That is
    /// the case the owner found by watching a demo play: TF2 puts a player who goes to spectator
    /// into <c>OBS_MODE_ROAMING</c>, the point-of-view recording follows whatever camera they chose,
    /// and this viewer drew their old weapon over it.
    ///
    /// Conversely the observer mode cannot replace liveness, because a recording that never sent
    /// <c>m_iObserverMode</c> reads as <c>OBS_MODE_NONE</c> — absence is the default, not an
    /// unknown — leaving liveness the only thing that can answer on such a demo.
    /// </remarks>
    public CameraMode Effective(int tick, CameraMode requested)
    {
        if (requested != CameraMode.FirstPerson)
        {
            return requested;
        }

        // **`Viewed`, not `Target`, and that swap is B225.** The mode has to be decided by the
        // person whose eyes are being used. On a point-of-view demo that is the RECORDER, and
        // `Target` is whoever `SpectatorTarget.Choose` picks — so this rule was reading the liveness
        // of a different player entirely, and stayed in first person through the recorder's death
        // because somebody else was still alive.
        //
        // **A null keeps the requested mode**, as it always has: there is nobody to ask, and a demo
        // with no roster is not a reason to force a chase camera that has nothing to chase.
        if (Viewed(tick) is not { } target)
        {
            return requested;
        }

        // `input->CAM_IsThirdPerson()`, the same test's last clause (`c_baseplayer.cpp:1942`): a taunt's camera (B1042). It is the local
        // player's, so it answers for a target he watches in-eye too.
        return target is { IsAlive: true, InFirstPersonView: true } && Eyes?.ThirdPersonView is null
            ? requested
            : CameraMode.ThirdPerson;
    }

    /// <summary>How far a box may travel through the world before something solid stops it.</summary>
    /// <remarks>
    /// **Set from the loaded map; null means no world and therefore no clipping.** The same shape as
    /// <see cref="Eyes"/>: a collaborator supplied from outside so this type stays testable without
    /// a BSP, and so a viewer with no map open behaves rather than throwing.
    ///
    /// Returns the fraction of the way the sweep got, 0 to 1 — <c>BspLeafTree.Sweep</c>.
    /// </remarks>
    public Func<(float X, float Y, float Z), (float X, float Y, float Z), float, float>? World { get; set; }

    /// <summary>The chase camera on whoever is being watched, or null when nobody is.</summary>
    /// <param name="tick">The drawn frame's playback position, the fraction included.</param>
    /// <param name="aspect">The viewport's width over its height.</param>
    /// <returns>The camera, or null when there is no target.</returns>
    /// <remarks>
    /// **Valve's <c>OBS_MODE_CHASE</c>** — see <see cref="CameraMode.ThirdPerson"/> and
    /// <see cref="ChaseCamera"/> for the citations.
    ///
    /// **It follows the same target as <see cref="Eye"/>**, deliberately: switching between first
    /// and third person watches the same player, which is what <c>C_HLTVCamera</c> does with one
    /// <c>m_iTraget1</c> and a mode beside it. Two independent target choices would let the modes
    /// drift apart, and the bug would look like the camera jumping to a different player.
    ///
    /// **A dead target is fine here** — unlike <see cref="Eye"/>, which refuses one. That asymmetry
    /// IS the engine's: `CalcInEyeCamView` bails to this, so this is where a dead target ends up
    /// rather than somewhere it must be kept out of.
    ///
    /// **No elapsed time, so the wall recovery cannot advance.** For a caller that has no frame
    /// clock the camera is clipped but never eases back out, which is a worse picture than the
    /// overload that takes one — this exists for tests and for callers that do not draw.
    /// </remarks>
    public FreeCamera? Chase(double tick, float aspect) => Chase(tick, aspect, 0d);

    /// <summary>The chase camera, clipped against the world and eased back out.</summary>
    /// <param name="tick">The drawn frame's playback position, the fraction included.</param>
    /// <param name="aspect">The viewport's width over its height.</param>
    /// <param name="seconds">Time since the previous frame, for the recovery.</param>
    /// <returns>The camera, or null when there is no target.</returns>
    /// <remarks>
    /// **Valve clips the chase camera and grows it back**, and the growth is stateful, which is why
    /// the distance is remembered here rather than recomputed:
    ///
    /// <code>
    ///   UTIL_TraceHull( targetOrigin1, cameraOrigin, WALL_MIN, WALL_MAX, MASK_SOLID, ... );
    ///   float dist = VectorLength( trace.endpos - targetOrigin1 );
    ///   m_flLastDistance += gpGlobals->frametime * 32.0f;
    ///   if ( dist > m_flLastDistance ) …camera at m_flLastDistance…
    ///   else { cameraOrigin = trace.endpos; m_flLastDistance = dist; }
    /// </code>
    ///
    /// The arithmetic is <see cref="ChaseCamera.Approach"/>; this supplies the trace and holds
    /// <c>m_flLastDistance</c>.
    ///
    /// **The camera is placed by re-running the placement at the shortened distance**, rather than
    /// by moving the returned camera: the angles must not change when a wall interrupts, and
    /// deriving the position twice is how a camera and its frustum come to disagree.
    /// </remarks>
    public FreeCamera? Chase(double tick, float aspect, double seconds)
    {
        // **A POV demo's camera is always the recorded one** (D128, D153, B417). Leaving first person there — a deathcam, a
        // freezecam, a chase the recorder chose — changes what is drawn in the view, never where the view is. The owner,
        // 2026-09-22: *"POV demos dont allow you the viewer to change the camera at all it only follows whatever the player
        // who recorded did."*
        if (Eyes?.RecordedViewAt((int)Math.Floor(tick)) is not null)
        {
            return Eye(tick, aspect);
        }

        return ChaseSpectated(tick, aspect, seconds);
    }

    /// <summary>The chase camera on a spectated player, for a demo with no recorded view.</summary>
    private FreeCamera? ChaseSpectated(double drawn, float aspect, double seconds)
    {
        int tick = (int)Math.Floor(drawn);

        // **`Viewed` for the same reason `Effective` uses it, and fixing only one would have been
        // worse than fixing neither** (B225). `Effective` falls to third person when the person
        // being watched dies; if this then chased whoever `SpectatorTarget.Choose` picks, a POV
        // demo would drop out of the recorder's eyes and land behind a stranger. That is a new
        // visible defect created by half a fix — the shape D116 is about.
        if (Viewed(tick) is not { } chosen)
        {
            return null;
        }

        bool interpolating = Interpolating?.Invoke() ?? true;

        if (World is null)
        {
            return Placed(AsDrawn(drawn, chosen, interpolating), aspect, ChaseCamera.Distance);
        }

        // **Who is chosen at the tick; where he is, as drawn** (B747): `target1->GetRenderOrigin()` (hltvcamera.cpp:125)
        // and the hulls the trace meets are the interpolated ones, so the camera moves at the frame rate.
        ScenePlayer target = AsDrawn(drawn, chosen, interpolating);

        // `SetPrimaryTarget` puts `m_flLastDistance` back to `m_flDistance` (hltvcamera.cpp:593), and so does a clock that
        // went back or jumped more than a second, which is a seek. After it every frame steps the distance by its own
        // frame time, zero included (:227-236).
        if (chosen.EntityIndex != _chaseTarget || tick < _chaseTick || (tick - (long)_chaseTick) * SecondsPerTick > 1f)
        {
            _chaseDistance = ChaseCamera.Distance;
        }

        _chaseDistance = ChaseCamera.Approach(BlockedAt(target, aspect), _chaseDistance, (float)Math.Max(0d, seconds));

        _chaseTick = tick;
        _chaseTarget = chosen.EntityIndex;

        return Placed(target, aspect, _chaseDistance);
    }

    /// <summary>`spec_autodirector` (hltvcamera.cpp:25, default 1): whether the camera's angles are the director's or the watcher's own.</summary>
    /// <remarks>
    /// **On**, with no second target, the camera takes the target's eye yaw every frame and no pitch (:186-192).
    /// **Off** is `bManual` (:109, :174-178): `engine->GetViewAngles`, with no offset added — not even the fifteen
    /// degrees a dead target gets, which sits inside `if ( !bManual )`.
    ///
    /// **And during demo playback the engine's view angles are the DEMO's**, the ones each packet's command info
    /// recorded — which a SourceTV recording leaves at zero. So a director-off chase of a SourceTV demo looks along
    /// world +X, level, whatever the target does: he turns under a camera that does not. **Wrong turn, kept:** the
    /// first port held the target's eye angles from the tick he was chosen on, because `SetPrimaryTarget` (:583-590)
    /// sets the view angles to them. Against the references that camera looked eight degrees down where TF2's is
    /// level, and two degrees right where TF2's is square to the axis; no tick in the capture has his eyes level.
    /// *Interpolated:* that playback overwrites what `SetPrimaryTarget` set is in the closed engine, read here from
    /// two pictures. *Not built:* the watcher's mouse, which this viewer's chase camera does not take either.
    /// </remarks>
    public bool AutoDirector { get; set; } = true;

    /// <summary>The camera behind one target at a distance, by whichever rule <see cref="AutoDirector"/> names.</summary>
    private FreeCamera Placed(ScenePlayer target, float aspect, float distance) =>
        !AutoDirector
            ? FreeCamera.ChaseHeld((target.X, target.Y, target.Z), 0f, 0f, target.IsAlive, Ducking(target), aspect, distance)
            : FreeCamera.Chase(
                (target.X, target.Y, target.Z), target.EyeYaw ?? target.Yaw, target.IsAlive, Ducking(target), aspect, distance);

    /// <summary>How far the world lets the camera sit behind one target — the hull trace's `dist`.</summary>
    /// <remarks>
    /// **Every other living player is in the way too** (B533): the trace is `MASK_SOLID`, which carries `CONTENTS_MONSTER`,
    /// and its filter passes over `target1` alone (hltvcamera.cpp:221) — <see cref="Sweep"/>, against the players in
    /// <see cref="_drawnPlayers"/>, which the caller has just filled.
    /// </remarks>
    private float BlockedAt(ScenePlayer target, float aspect)
    {
        FreeCamera ideal = Placed(target, aspect, ChaseCamera.Distance);

        // The point the camera looks at, which is what the engine traces FROM — the target's eyes,
        // or the height it looks over a ragdoll from.
        Vector3 look = new(
            target.X, target.Y, target.Z + (target.IsAlive ? PlayerEye.Spectated(Ducking(target)) : PlayerEye.DeadChaseTarget));

        float reached = Sweep(look, new Vector3(ideal.Origin.X, ideal.Origin.Y, ideal.Origin.Z), target.EntityIndex, passPlayers: false);

        return ChaseCamera.Distance * Math.Clamp(reached, 0f, 1f);
    }

    // `VEC_HULL_MIN`/`MAX` and `VEC_DUCK_HULL_MAX`, TF's `g_TFViewVectors` (tf_gamerules.cpp): ±24 wide, 82 or 62 tall.
    private const float PlayerHullHalfWidth = 24f;
    internal const float PlayerHullHeight = 82f;
    private const float PlayerDuckHullHeight = 62f;

    /// <summary>Seconds a tick lasts; the demo's own once one is loaded.</summary>
    public float SecondsPerTick { get; set; } = PlaybackClock.DefaultIntervalPerTick;

    /// <summary>Valve's <c>m_flLastDistance</c>: how far out the camera was allowed last frame.</summary>
    private float _chaseDistance = ChaseCamera.Distance;

    /// <summary>The tick and target <see cref="_chaseDistance"/> belongs to.</summary>
    private int _chaseTick = int.MinValue;

    private int _chaseTarget = -1;

    /// <summary>The camera for the first-person view, or null when there is none.</summary>
    /// <param name="tick">The drawn frame's playback position, the fraction included.</param>
    /// <param name="aspect">The viewport's width over its height.</param>
    /// <returns>The camera, or null when nobody's eyes are available.</returns>
    /// <remarks>
    /// **A POV demo's camera is the demo player's viewpoint at the fraction being drawn** (B56): the view
    /// <c>InterpolateViewpoint</c> set this frame, not the last packet's, which stepped once a tick.
    ///
    /// **An observing recorder is seen through the engine's observer view, not the recorded viewpoint** (B745). During
    /// playback of a point-of-view demo `SetUpViews` runs the local player's `CalcView`, and an observer's goes to
    /// `CalcObserverView` (`baseplayer_shared.cpp:1533`, `:1689`): the death cam swings to the killer, the freeze cam
    /// zooms in. See <see cref="ObserverCamera"/>.
    ///
    /// **`CalcView` runs once a frame**, and everything that asks for the view between frames reads that one
    /// (`m_View`), so a tick already computed is handed back rather than stepped twice. Its `gpGlobals->frametime` is
    /// how far the drawn tick moved since the last one, zero when it went back or jumped more than a second.
    /// *Interpolated:* a playing demo's frametime is the host's, scaled; this is the demo time it advanced.
    /// </remarks>
    public FreeCamera? Eye(double tick, float aspect)
    {
        if (Eyes is not { } eyes)
        {
            return null;
        }

        int whole = (int)Math.Floor(tick);

        // Every view computed moves the clock, a tick with no recorded viewpoint too, so a hold cannot outlast it (B738).
        CurTime = eyes.CurTime ?? tick * SecondsPerTick;

        bool interpolating = Interpolating?.Invoke() ?? true;

        if (eyes.ViewpointAt(tick, interpolating) is not { } recorded)
        {
            return SpectatingEye(tick, aspect);
        }

        // The same drawn moment, bit for bit: an identity, not a range. The viewpoint is part of the moment, because a
        // jump the walk has yet to reach draws another source's view of the target tick until the walk lands on that same
        // tick (D284; Fable, B936 review 6). *Not exact*: two sources that hand back equal viewpoints still share the cache.
        // So is paused or playing: a seek's window asks its last tick playing and the paused landing then asks it paused,
        // whose eyes turn with the held parent, not the interpolated one (the lead, B944 review 5).
        if (_frame is { } frame && frame.Interpolating == interpolating && frame.Recorded == recorded
            && BitConverter.DoubleToInt64Bits(frame.Tick) == BitConverter.DoubleToInt64Bits(tick))
        {
            return ViewAt(frame.Origin, frame.Angles, aspect);
        }

        double advanced = _frame is { } last
            ? ((ClientTickAt?.Invoke(tick) ?? tick) - (ClientTickAt?.Invoke(last.Tick) ?? last.Tick)) * SecondsPerTick
            : 0d;
        double seconds = advanced is > 0d and <= 1d ? advanced : 0d;

        // **Going back is a reload** (B738): TF2 reaches an earlier tick by playing the demo again from its start, so its
        // local player is a new entity — no freeze cam stamped, no chase distance — and `LevelInit` clears the view's
        // freeze frame. `m_View` survives, so the last view does too. *Interpolated:* read from how `demo_gototick`
        // behaves, not from engine code, which the SDK does not ship.
        // **A jump back, not a step back**: reverse play, which TF2 has not (`docs/ABOVE-VALVE.md`), steps back a frame at
        // a time and keeps its state; going back more than a second is a seek, as forward a second is the frame-time limit.
        if (advanced < -1d)
        {
            Vector3 lastOrigin = Observer.LastOrigin;
            (float Pitch, float Yaw, float Roll) lastAngles = Observer.LastAngles;

            Observer = new ObserverCamera(new UniformRandomStream());
            Observer.Remember(lastOrigin, lastAngles);
            _freezeEnded = true;
            _freezeEndedLast = true;
        }

        ScenePlayer? recorder = PlayerAt(eyes, whole, eyes.RecorderEntityIndex);
        Vector3 origin;
        (float Pitch, float Yaw, float Roll) angles;

        if (recorder is { ObserverMode: > ObserverModes.None } observer)
        {
            ObserverView view = Observer.Calc(Observing(eyes, observer, recorded, tick, whole, seconds));

            LastObserved = view;
            origin = view.Origin;
            angles = view.Angles;
        }
        else
        {
            // `CalcPlayerView` (B1106); a source that cannot say, his class's eye height above the recorded feet. Either looks along
            // `EyeAngles()`, his `pl.v_angle` (`baseplayer_shared.cpp:1592-1604`), and not the view angles beside it in the recording: a
            // taunt that turned him leaves the two apart until his view is his own again (B899).
            FreeCamera camera = FreeCamera.AtEye(recorded, recorder?.PlayerClass ?? 0, Ducking(recorder), aspect);
            EyeView own = eyes.RecorderEyes ?? new EyeView(
                new Vector3(camera.Origin.X, camera.Origin.Y, camera.Origin.Z), eyes.RecorderEyeAngles(tick, recorded.LocalAngles, interpolating));

            origin = own.Origin;
            angles = own.Angles;
            Observer.Remember(origin, angles);

            // `PostDataUpdate` ends a freeze cam whatever the mode it leaves for, playing included (B745 review).
            LastObserved = Observer.Unobserve() ? new ObserverView(origin, angles, FreezeFrameEnded: true) : null;
        }

        // `ClientModeShared::OverrideView` after either, on `m_View` itself, so the view kept is the one drawn (`view.cpp:704`, B1042).
        if (eyes.ThirdPersonView is { } behind)
        {
            origin += behind.Offset;
            angles = behind.Angles;
            Observer.Remember(origin, angles);
        }

        if (LastObserved is { FreezeFrameEnded: true })
        {
            _freezeEnded = true;
            _freezeEndedLast = true;
        }

        if (LastObserved is { FreezeFrameStarted: true })
        {
            _freezeStarted = true;
            _freezeEndedLast = false;
        }
        _frame = (tick, interpolating, recorded, origin, angles);

        return ViewAt(origin, angles, aspect);
    }

    /// <summary>`gpGlobals->curtime` for the last view computed: the server's time at the drawn tick.</summary>
    public double CurTime { get; private set; }

    /// <summary>
    /// The `view->FreezeFrame` calls the views computed since the last asking made, handed over once (B738): a paused
    /// frame drawn again from the cache must not call it again, or each redraw would lengthen the hold.
    /// </summary>
    /// <returns>Whether the freeze cam asked for a freeze frame, whether one was ended — leaving the freeze cam, a new
    /// demo, or a reload — and whether the end came after the start, when both did (B738 review).</returns>
    public (bool Started, bool Ended, bool EndedLast) TakeFreezeFrameCalls()
    {
        (bool Started, bool Ended, bool EndedLast) calls = (_freezeStarted, _freezeEnded, _freezeEndedLast);

        _freezeStarted = false;
        _freezeEnded = false;
        _freezeEndedLast = false;

        return calls;
    }

    private bool _freezeStarted;

    private bool _freezeEnded;

    private bool _freezeEndedLast;

    /// <summary>The recorder's observer view and the state it keeps between frames (B745).</summary>
    public ObserverCamera Observer { get; private set; } = new(new UniformRandomStream());

    /// <summary>The last frame's observer view, or null when the recorder was not observing — B738 reads the freeze.</summary>
    public ObserverView? LastObserved { get; private set; }

    /// <summary>A player's corpse as the death view reads it, by player index and tick; null for none.</summary>
    /// <remarks>Supplied from outside, as <see cref="World"/> is: the simulated corpses live in the model set.</remarks>
    public Func<int, int, ObserverRagdoll?>? RagdollOf { get; set; }

    /// <summary>The client's clock at a demo moment (`ClientClock.ClientTickAt`), for the chase's frame time; null keeps the demo's.</summary>
    /// <remarks>
    /// `CalcChaseCamView` eases the distance by `gpGlobals->frametime` (c_baseplayer.cpp:1556), 0 on a frame a server pause
    /// holds (B880 review 14, item 1): the frame that reads the unpause steps one tick, not the pause's length.
    /// </remarks>
    public Func<double, double>? ClientTickAt { get; set; }

    /// <summary>Whether entities interpolate this frame: false while paused; null interpolates.</summary>
    /// <remarks>
    /// **The cameras read the players as the moment draws them, and the moment holds them while paused** (B399, B747
    /// review): one global flag in the engine (`c_baseentity.cpp:3226`), so a paused frame's bodies stand at their last
    /// update with no delay. A camera that sampled them interpolated would sit `cl_interp` behind the body it follows.
    /// </remarks>
    public Func<bool>? Interpolating { get; set; }

    /// <summary>A non-player observer target — a building that killed the recorder, a map's own camera (B1096) — by entity index and tick.</summary>
    /// <remarks>Its scale is its own <c>m_flModelScale</c>, which a mini building carries below one.</remarks>
    public Func<int, int, (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles, ObserverSubjectKind Kind, float Scale, float EyeHeight)?>? EntityOf { get; set; }

    /// <summary>
    /// The view the last frame computed: its tick, whether it was asked playing, its recorded viewpoint, and what
    /// <see cref="ObserverCamera.Remember"/> was given.
    /// </summary>
    private (double Tick, bool Interpolating, RecordedView Recorded, Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles)? _frame;

    private static FreeCamera ViewAt(Vector3 origin, (float Pitch, float Yaw, float Roll) angles, float aspect) => new()
    {
        Origin = (origin.X, origin.Y, origin.Z),
        Angles = angles,
        Aspect = aspect,
    };

    /// <summary>What <see cref="ObserverCamera.Calc"/> needs this frame, read from the recording.</summary>
    private ObserverInput Observing(
        IEyeSource eyes, ScenePlayer recorder, RecordedView recorded, double tick, int whole, double seconds)
    {
        ObserverSubject self = new(
            recorder.EntityIndex,
            new Vector3(recorded.Origin.X, recorded.Origin.Y, recorded.Origin.Z),
            ObserverSubjectKind.Player,
            recorder.IsAlive,
            Ducking(recorder),
            recorder.ModelScale ?? 1f,
            eyes.RecorderEyeAngles(tick, recorded.LocalAngles, Interpolating?.Invoke() ?? true),
            recorder.ViewOffsetZ ?? PlayerEye.Standing(recorder.PlayerClass ?? 0),
            RagdollOf?.Invoke(recorder.EntityIndex, whole))
        {
            PunchAngle = eyes.RecorderPunch,
        };

        // **The players as drawn this frame, the fraction included** (B747): `GetAbsOrigin()` and `GetRenderOrigin()` are
        // the interpolated ones, so a camera on a target follows him at the frame rate, not the tick rate.
        eyes.PlayersAt(tick, _drawnPlayers, Interpolating?.Invoke() ?? true);

        return new ObserverInput(
            recorder.ObserverMode ?? ObserverModes.None,
            CurTime,
            (float)seconds,
            self,
            Subject(self, recorder, whole),
            recorded.Angles,
            recorder.DeathTime,
            recorder.ObserverMode == ObserverModes.FreezeCam ? eyes.FreezeFrameStart : null,
            World is null ? null : _sweep ??= Sweep);
    }

    /// <summary>The players drawn this frame, which the observer views and the SourceTV cameras follow and trace against.</summary>
    private readonly List<ScenePlayer> _drawnPlayers = [];

    /// <summary><see cref="Sweep"/>, made once.</summary>
    private Func<Vector3, Vector3, int, bool, float>? _sweep;

    /// <summary>The recorder's <c>m_hObserverTarget</c> as an observer subject.</summary>
    /// <remarks>Himself is the one <c>this</c>: his recorded origin and his own view offset (B745 review).</remarks>
    private ObserverSubject? Subject(ObserverSubject self, ScenePlayer recorder, int whole)
    {
        if (recorder.ObserverTarget is not { } index)
        {
            return null;
        }

        if (index == self.EntityIndex)
        {
            return self;
        }

        if (Drawn(index) is { } player)
        {
            return new ObserverSubject(
                index,
                new Vector3(player.X, player.Y, player.Z),
                ObserverSubjectKind.Player,
                player.IsAlive,
                Ducking(player),
                player.ModelScale ?? 1f,
                (player.EyePitch ?? 0f, player.EyeYaw ?? player.Yaw, 0f),
                0f,
                RagdollOf?.Invoke(index, whole));
        }

        return EntityOf?.Invoke(index, whole) is { } entity
            ? new ObserverSubject(index, entity.Origin, entity.Kind, IsAlive: true, Ducking: false, entity.Scale, entity.Angles, entity.EyeHeight)
            : null;
    }

    /// <summary>Everyone as drawn at <paramref name="drawn"/> into <see cref="_drawnPlayers"/>, and one of them by index.</summary>
    /// <returns>
    /// The chosen player as drawn; the tick's own when the drawn moment lists no such player, which the host cannot
    /// do — its drawn players are the same tick's roster — and only a stand-in can.
    /// </returns>
    private ScenePlayer AsDrawn(double drawn, ScenePlayer chosen, bool interpolating)
    {
        _drawnPlayers.Clear();
        Eyes?.PlayersAt(drawn, _drawnPlayers, interpolating);

        return Drawn(chosen.EntityIndex) ?? chosen;
    }

    /// <summary>A player as drawn this frame, by entity index.</summary>
    private ScenePlayer? Drawn(int index)
    {
        foreach (ScenePlayer player in _drawnPlayers)
        {
            if (player.EntityIndex == index)
            {
                return player;
            }
        }

        return null;
    }

    /// <summary><c>UTIL_TraceHull</c> with the wall box against the world and, unless filtered out, living players.</summary>
    private float Sweep(Vector3 start, Vector3 end, int ignore, bool passPlayers)
    {
        if (World is not { } sweep)
        {
            return 1f;
        }

        float reached = sweep((start.X, start.Y, start.Z), (end.X, end.Y, end.Z), ChaseCamera.WallHalfExtent);

        if (passPlayers)
        {
            return reached;
        }

        // `MASK_SOLID` carries `CONTENTS_MONSTER`; a dead player is `FSOLID_NOT_SOLID`. *Interpolated:* buildings and
        // other solid entities are not swept, as for the SourceTV chase camera.
        foreach (ScenePlayer other in _drawnPlayers)
        {
            if (other.EntityIndex != ignore && other.IsAlive)
            {
                reached = MathF.Min(reached, ChaseCamera.HullEntry(
                    start,
                    end,
                    new Vector3(other.X - PlayerHullHalfWidth, other.Y - PlayerHullHalfWidth, other.Z),
                    new Vector3(
                        other.X + PlayerHullHalfWidth,
                        other.Y + PlayerHullHalfWidth,
                        other.Z + (Ducking(other) ? PlayerDuckHullHeight : PlayerHullHeight))));
            }
        }

        return reached;
    }

    /// <summary>The eye of a spectated player, for a demo with no recorded view.</summary>
    private FreeCamera? SpectatingEye(double drawn, float aspect)
    {
        // No recorded camera: spectate somebody who is actually playing. Taking the first player in
        // the list took the SourceTV camera instead — see SpectatorTarget, and docs/findings/29 for
        // the three identical captures that found it.
        if (Target((int)Math.Floor(drawn)) is not { } chosen)
        {
            return null;
        }

        // `m_vCamOrigin = pPlayer->GetAbsOrigin()` (hltvcamera.cpp:315): where he is drawn, the fraction included (B747).
        ScenePlayer target = AsDrawn(drawn, chosen, Interpolating?.Invoke() ?? true);

        // **A dead spectated player is watched in third person, and this is where the engine says
        // so** — <c>C_HLTVCamera::CalcInEyeCamView</c> (<c>hltvcamera.cpp:307</c>) opens with it:
        //
        //     if ( !pPlayer->IsAlive() )
        //     {
        //         // if dead, show from 3rd person
        //         CalcChaseCamView( eyeOrigin, eyeAngles, fov );
        //         return;
        //     }
        //
        // **Returning null is how that is said here**, because the caller already falls back to the
        // free camera when there is no eye — which is our chase camera.
        //
        // **It belongs HERE and not on the viewmodel** (B222). This project first implemented it by
        // emptying the hands while keeping the first-person camera, which is a state the engine
        // never has: `C_BaseViewModel::ShouldDraw` carries no liveness term at all, only "in eye"
        // and "belongs to the target". Half the mechanism took the viewmodel off screen and left
        // the camera in the dead player's skull. The owner's rule, and it is the right one:
        // *"dont be changing shit to not match valve while trying to fix this"*.
        //
        // **Only the SPECTATED path, deliberately.** `CalcInEyeCamView` is `C_HLTVCamera`, which a
        // point-of-view demo never runs — there the recorded view IS what the player saw, deathcam
        // included, and refusing it would cut to a free camera on every death. That is an assumption
        // worth falsifying: if a POV demo should also chase on death, this check moves up.
        if (!target.IsAlive)
        {
            return null;
        }

        // **The heights differ between the two paths and that is Valve's doing** rather than an
        // approximation; see `PlayerEye`.
        return FreeCamera.SpectatingEye(
            (target.X, target.Y, target.Z),
            target.EyePitch ?? 0f,
            target.EyeYaw ?? target.Yaw,
            Ducking(target),
            aspect);
    }

    /// <summary>What the fixed camera looks at: the living target where he is drawn, and `VEC_VIEW` above it, ducking or not (`hltvcamera.cpp:480-484`).</summary>
    /// <param name="drawn">The drawn frame's playback position, the fraction included.</param>
    /// <returns>The point, or null with nobody picked or a dead one.</returns>
    public Vector3? LivingTarget(double drawn)
    {
        if (Picked((int)Math.Floor(drawn)) is not { IsAlive: true } picked)
        {
            return null;
        }

        ScenePlayer target = AsDrawn(drawn, picked, Interpolating?.Invoke() ?? true);

        return new Vector3(target.X, target.Y, target.Z + PlayerEye.Spectated(ducking: false));
    }

    /// <summary>`C_HLTVCamera::m_flFOV`: 90 from `Reset` (hltvcamera.cpp:92), then whatever the last in-eye view set.</summary>
    private float _roamingFov = PlayerFov.RulesDefault;

    /// <summary>The view's field of view — `CViewSetup::fov` as `CViewRender::SetUpViews` (view.cpp:628) leaves it.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <param name="mode">The camera the view is through.</param>
    /// <param name="demoOverride">`demo_fov_override`; zero for none, below zero for <see cref="PlayerFov.WideUnlessZoomed"/>.</param>
    /// <param name="curTime">`gpGlobals->curtime`, for the recorder's zoom lerp.</param>
    /// <returns>The field of view, and `default_fov` beside it.</returns>
    /// <remarks>
    /// `default_fov` is set from the local player's `m_iDefaultFOV` each frame (`CViewRender::OnRenderStart`, view.cpp:509)
    /// and is where the view starts. A point-of-view demo's every `CalcView` branch then takes the recorder's `GetFOV()`, and
    /// so does the free camera, which is `cl_demoviewoverride` moving that same view. SourceTV runs `C_HLTVCamera::CalcView`
    /// instead: in-eye takes the target's `GetFOV()` into `m_flFOV`, roaming and the fixed camera read `m_flFOV` back, and chase — or in-eye on a
    /// dead target, which hands over to chase — never writes the field of view at all, nor does a mode without a view.
    ///
    /// **Interpolated:** `default_fov` is 75, its cvar default, before the local player's `m_iDefaultFOV` has arrived.
    /// </remarks>
    public ViewFov Fov(int tick, CameraMode mode, float demoOverride, float curTime)
    {
        if (Eyes is not { } eyes)
        {
            return new ViewFov(DefaultFovCvar, DefaultFovCvar);
        }

        ScenePlayer? ByIndex(int index) => PlayerAt(eyes, tick, index);

        ScenePlayer? local = PlayerAt(eyes, tick, eyes.RecorderEntityIndex);
        int defaultFov = local?.DefaultFov ?? DefaultFovCvar;

        if (eyes.HasRecordedView)
        {
            // The viewer's own default zooms from his eyes alone: a free camera or one behind him, which TF2 has not got here, stays wide.
            demoOverride = demoOverride < 0f && mode != CameraMode.FirstPerson ? PlayerFov.RulesDefault : demoOverride;

            return new ViewFov(
                local is { } recorder ? PlayerFov.Get(recorder, ByIndex, isLocal: true, demoOverride, curTime) : defaultFov,
                defaultFov);
        }

        switch (mode)
        {
            case CameraMode.FirstPerson when Target(tick) is { IsAlive: true } target:
                _roamingFov = PlayerFov.Get(target, ByIndex, isLocal: false, demoOverride, curTime);
                return new ViewFov(_roamingFov, defaultFov);
            case CameraMode.Free or CameraMode.Fixed:
                return new ViewFov(demoOverride < 0f ? PlayerFov.RulesDefault : _roamingFov, defaultFov);
            default:
                return new ViewFov(defaultFov, defaultFov);
        }
    }

    /// <summary>The local player's `GetFOVDistanceAdjustFactor()` this tick — <see cref="ViewFov.DistanceAdjustFactor"/>.</summary>
    /// <param name="tick">The tick being drawn.</param>
    /// <param name="demoOverride">`demo_fov_override`, which `GetFOV()` applies (c_baseplayer.cpp:2444).</param>
    /// <param name="curTime">`gpGlobals->curtime`, for the zoom lerp.</param>
    /// <returns>The factor; 1 for a SourceTV demo, whose local player is the spectator.</returns>
    /// <remarks>
    /// **The LOCAL player's, not the view's** (`detailobjectsystem.cpp:2813-2818`: `C_BasePlayer::GetLocalPlayer()`), which
    /// during playback is the recorder. Interpolated for SourceTV: its spectator is taken as never zoomed.
    /// </remarks>
    public float DistanceFactor(int tick, float demoOverride, float curTime)
    {
        if (Eyes is not { HasRecordedView: true } eyes || PlayerAt(eyes, tick, eyes.RecorderEntityIndex) is not { } recorder)
        {
            return 1f;
        }

        ScenePlayer? ByIndex(int index) => PlayerAt(eyes, tick, index);

        return ViewFov.DistanceAdjustFactor(
            PlayerFov.Get(recorder, ByIndex, isLocal: true, demoOverride, curTime), PlayerFov.Default(recorder, ByIndex));
    }

    /// <summary>`ConVar default_fov( "default_fov", "75", FCVAR_CHEAT )` (clientmode_tf.cpp:113).</summary>
    private const int DefaultFovCvar = 75;

    /// <summary>One player at a tick, by entity index.</summary>
    /// <remarks>
    /// <see cref="ScenePlayer"/> is a record STRUCT, so <c>FirstOrDefault</c> hands back a zeroed
    /// player rather than null and an <c>is null</c> check never fires — which would put the camera
    /// at the world origin with class zero rather than reporting that nobody was found.
    /// </remarks>
    private static ScenePlayer? PlayerAt(IEyeSource eyes, int tick, int? entityIndex)
    {
        if (entityIndex is not { } index)
        {
            return null;
        }

        // By index: an interface's enumerator is an object a call, and this is asked many times a frame.
        IReadOnlyList<ScenePlayer> players = eyes.PlayersAt(tick);
        for (int at = 0; at < players.Count; at++)
        {
            if (players[at].EntityIndex == index)
            {
                return players[at];
            }
        }

        return null;
    }

    /// <summary>Whether a player is crouched, which lowers the eye by more than a foot.</summary>
    /// <remarks>
    /// <c>FL_DUCKING</c> on <c>m_fFlags</c>. A player whose flags the recording never stated is
    /// treated as standing, which is what they usually are — the same default the animation state
    /// machine takes.
    /// </remarks>
    private static bool Ducking(ScenePlayer? player) =>
        player?.Flags is { } flags && (flags & PlayerActivityState.Ducking) != 0;
}
