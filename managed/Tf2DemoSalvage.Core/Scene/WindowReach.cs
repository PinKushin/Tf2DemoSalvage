using System;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The viewer's settings that bound how far back a window's readers look (D220).</summary>
/// <param name="Client">The viewer's interpolation ConVars (<c>cl_interp</c>, <c>cl_interp_ratio</c>, <c>cl_updaterate</c>).</param>
/// <param name="DeathNoticeSeconds"><c>hud_deathnotice_time</c>, default 6 (tf/hud_basedeathnotice.cpp:31).</param>
/// <param name="SayTextSeconds"><c>hud_saytext_time</c>, default 12 (hud_basechat.cpp:37).</param>
public sealed record WindowSettings(ClientInterp? Client = null, double DeathNoticeSeconds = 6d, double SayTextSeconds = 12d)
{
    /// <summary>The interpolation settings, defaulted.</summary>
    public ClientInterp Interp => Client ?? new ClientInterp();

    /// <summary>How long the HUD's longest feed line lasts: what a seek replays, and the output lists' reach.</summary>
    /// <remarks>
    /// A death notice lasts <c>hud_deathnotice_time</c>, DOUBLED when the local player is involved
    /// (<c>DeathNoticeItem::GetExpiryTime</c>, tf/hud_basedeathnotice.cpp:923-931); a chat line
    /// <c>hud_saytext_time</c>.
    ///
    /// **An over-approximation, on purpose.** It is the longest ANY line can live: a notice the local player is not in
    /// lasts half as long, and a notice pushed off by the feed's line cap goes sooner still. Reaching for the longest
    /// costs only the events in the span and their frames (the trim keeps nothing else from behind the track cut);
    /// reaching for less would drop a line the HUD still draws.
    /// </remarks>
    public double FeedSeconds => Math.Max(DeathNoticeSeconds * 2d, SayTextSeconds);

    /// <summary>`cl_hud_killstreak_display_time`, default 3 (tf_hud_deathnotice.cpp:53): how long a streak banner shows.</summary>
    public double KillStreakSeconds { get; init; } = 3d;

    /// <summary>
    /// The freeze cam's HUD life (`ObserverCamera.FreezeTravelTime` 0.4 + `FreezeTime` 4, then the snapshot prompt's
    /// `ShowSnapshotPanelIn( 1.25 )`, tf_hud_freezepanel.cpp:256): what `show_freezepanel` starts. Pinned to the Scene's
    /// constants by `HudReachTests`.
    /// </summary>
    public const double FreezeCamSeconds = 0.4d + 4d + 1.25d;

    /// <summary>One Pass Time notice: in 0.1, shown 3, out 0.25, paused 0.1 (`CTFHudPasstimeEventText`, tf_hud_passtime.cpp:499-783).</summary>
    public const double PasstimeNoticeSeconds = 0.1d + 3d + 0.25d + 0.1d;

    /// <summary>Robot destruction's score blink, `ATTACK_BLINK_TIME` 2 (tf_hud_robot_destruction_status.cpp).</summary>
    public const double RobotBlinkSeconds = 2d;

    /// <summary>
    /// **How far back a seek's HUD pre-roll starts** (D275): the longest-lived HUD effect a playthrough's earlier ticks leave,
    /// so every element the pre-roll hears from there has reached the playthrough's state by the landing.
    /// </summary>
    /// <remarks>
    /// **The inventory** (each element of `VguiHud`'s reset block, and every one with a clock or a queue; B876 D275):
    ///
    /// - **Kill feed and chat**: <see cref="FeedSeconds"/> — `hud_deathnotice_time` × 2 for the local player
    ///   (hud_basedeathnotice.cpp:923-931), `hud_saytext_time` 12 with its fade inside it (hud_basechat.cpp:37).
    /// - **Streak banner**: <see cref="KillStreakSeconds"/> — `remaining` from the display time, its 1.5 s fade inside it, and
    ///   `IsCurrentStreakHigherPriority`'s `max( display / 3, 1 )` under it (tf_hud_deathnotice.cpp:303-316, :366).
    /// - **Freeze cam**: <see cref="FreezeCamSeconds"/> — entry, `freezecam_started` a travel time later, callouts 1 s after
    ///   that, the snapshot prompt 1.25 s after the show; the observer mode leaves the freeze cam `spec_freeze_time` after the
    ///   travel, and `hide_freezepanel` then leaves nothing.
    /// - **Pass Time notices**: <see cref="PasstimeNoticeSeconds"/> a notice; the backlog's halving (`EnterState`'s
    ///   `QUEUE_DEPTH_PANIC`) only shortens it. *Limit*: a backlog longer than the reach drains on from the reset frame.
    /// - **Robot destruction**: <see cref="RobotBlinkSeconds"/> for a score's blink on `ServerTime`; its score pulse is an
    ///   animation sequence (the loops' and sequences' rule below).
    /// - **Animation sequences and loops** (`HudHealthDyingPulse`, `HudLowAmmoPulse`, `HudMedicCharged`, …): a sequence an
    ///   element starts at an edge of its state is the playthrough's whenever that edge falls inside the reach, since the
    ///   pre-roll runs the edge and every frame after it. *Limit*: a loop whose edge came before the reach runs from the reset
    ///   frame — its phase is a function of the edge, not of any period, so no finite reach bounds it. Not measured: the
    ///   longest one-shot sequence in TF2's shipped `scripts/hudanimations_*.txt`.
    /// - **Unbounded, kept as a per-demo replay at the reset frame, not in the reach**: the spectator tip's stream
    ///   (`TfSpectatorGui.ReplayTips`), the item walk (a finished walk is absorbing, `ReplayItemWalk`), the duck level-up
    ///   stream (`TfStreakNotice.ReplayDuckLevelUps`) and the voice speaker list (a spurt of speech has no bound,
    ///   `TfHudVoiceStatus.Replay`).
    /// - **State-driven, no reach**: every panel rebuilt from the tick's state (flag panel, item meters, training, player
    ///   panels, timers' displays).
    /// </remarks>
    public double HudSeconds =>
        Math.Max(Math.Max(FeedSeconds, KillStreakSeconds), Math.Max(FreezeCamSeconds, Math.Max(PasstimeNoticeSeconds, RobotBlinkSeconds)));
}

/// <summary>
/// How far back before a checkpoint its output must reach, in ticks: ONE function of the current settings over every
/// reader a window serves (D220), never a fixed number of seconds.
/// </summary>
/// <param name="TrackTicks">What track histories and keyframes must keep: the interpolation delay.</param>
/// <param name="OutputTicks">What the tick-ordered output lists must keep: the longest HUD feed that looks back.</param>
/// <remarks>
/// **Each reader, and what bounds it.** A window answers through <see cref="TimelineAnswers"/>' questions plus the HUD
/// feeds that read its lists:
///
/// - **Track pose** (<c>At</c>, <c>Held</c>): samples at <c>tick − delay</c>, the delay from <c>GetClientInterpAmount</c>
///   (cdll_bounded_cvars.cpp:126) under the server's ratio bounds — so <c>cl_interp</c>, <c>cl_interp_ratio</c>,
///   <c>cl_updaterate</c>, <c>sv_client_min/max_interp_ratio</c>. The spline's older samples are a COUNT of entries,
///   which <c>ScenePropTrack.TrimBefore</c> keeps beyond the cut whatever the reach.
/// - **A player's speed and heading**: `EstimateAbsVelocity`'s derivative of the same origin history at the same target
///   (<c>ScenePropTrack.SmoothVelocityAt</c>), so nothing beyond the track pose's reach. Until B876 part 2 they differenced
///   the pose a further 0.1 s back, a reach of its own that the windows probe found on rgl-pug.
/// - **The HUD's pre-roll** (D275: a seek's HUD hears every tick of <see cref="WindowSettings.HudSeconds"/> before its
///   target, its <c>GameEvents</c> and <c>UserMessages</c> and its state): the longest-lived HUD effect.
/// - **Frames, by the same pre-roll**: a HUD state and <c>HudEventFeed.Resolve</c> read the players and rules at each
///   pre-roll tick, so frames are cut at the OUTPUT reach, not the track's.
/// - **Fixed, reach 0**: every other at-or-before list (soundscape, fog, director, recorded view, ConVar history,
///   viewmodels by stream) — the trim keeps the element in force at the cut, which is all an at-or-before reader reads.
/// - **Unbounded, carried in the checkpoint**: sounds, kept whole (a loop started long ago still plays,
///   `docs/memory/a-loop-is-state-not-an-event.md`); and a track's birth tick and pose, kept through any trim.
///
/// **Corpses are not a reader of the window.** <c>C_TFRagdoll::ClientThink</c> re-arms the fade at
/// <c>cl_ragdoll_fade_time × 0.33</c> on every think the corpse is visible (c_tf_player.cpp:1532-1546), so a corpse in
/// view never fades — no setting bounds it — and its state belongs in a checkpoint, not a reach. The ragdoll ENTITY is a
/// track, kept while live with its birth; the simulated corpse is the viewer's (<c>RagdollFade</c>) and is a follow-up.
/// </remarks>
public sealed record WindowReach(int TrackTicks, int OutputTicks)
{
    /// <summary>The reach the readers need under these settings and these server bounds.</summary>
    /// <param name="settings">The viewer's settings.</param>
    /// <param name="server">The server's ConVars, which bound the interpolation.</param>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <returns>The reach.</returns>
    public static WindowReach For(WindowSettings settings, ServerConVars server, double intervalPerTick)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(server);

        double interval = intervalPerTick > 0d ? intervalPerTick : ScenePropTrack.Tf2TickInterval;

        return new WindowReach(ScenePropTrack.DelayTicksFor(interval, settings.Interp.Amount(server)), HudTicks(settings, interval));
    }

    /// <summary>The HUD feed span in ticks.</summary>
    /// <param name="settings">The viewer's settings.</param>
    /// <param name="intervalPerTick">Seconds per tick; TF2's when the demo states none.</param>
    /// <returns><see cref="WindowSettings.FeedSeconds"/> in ticks, rounded up.</returns>
    public static int FeedTicks(WindowSettings settings, double intervalPerTick)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Ticks(settings.FeedSeconds, intervalPerTick);
    }

    /// <summary>
    /// A seek's HUD pre-roll in ticks (D275) — the one conversion, read by this reach's output lists and by the seek that
    /// runs it (`FramePresenter`).
    /// </summary>
    /// <param name="settings">The viewer's settings.</param>
    /// <param name="intervalPerTick">Seconds per tick; TF2's when the demo states none.</param>
    /// <returns><see cref="WindowSettings.HudSeconds"/> in ticks, rounded up.</returns>
    public static int HudTicks(WindowSettings settings, double intervalPerTick)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Ticks(settings.HudSeconds, intervalPerTick);
    }

    /// <summary>Seconds in ticks, rounded up.</summary>
    private static int Ticks(double seconds, double intervalPerTick)
    {
        double interval = intervalPerTick > 0d ? intervalPerTick : ScenePropTrack.Tf2TickInterval;

        // Rounded to a thousandth of a tick before the ceiling: an interval arrives as a float, and 12 s over 0.015f
        // widened to double is 800.0000179 ticks, which a bare ceiling makes 801 where the span is 800.
        return (int)Math.Ceiling(Math.Round(seconds / interval, 3));
    }

    /// <summary>Whether this reach keeps at least everything <paramref name="other"/> needs.</summary>
    /// <param name="other">The reach asked about.</param>
    /// <returns>True when nothing need be walked again.</returns>
    public bool Covers(WindowReach other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return TrackTicks >= other.TrackTicks && OutputTicks >= other.OutputTicks;
    }
}
