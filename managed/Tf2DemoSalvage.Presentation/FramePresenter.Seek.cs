using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a seek rebuilds before the moment it lands on is shown (D214, thin view slice 5).</summary>
/// <remarks>
/// **Moved out of `MainForm` whole**, where it was `ReplaySkip`, `ReplayModelDecals`, the flag both set and the HUD
/// sound's skip test: the same frames, the same flags held around them, the same two log lines. The decals' own replay
/// has gone since (D295): the host carries them, and a seek's pre-roll steps it a tick at a time. The window calls
/// <see cref="ShowMoment"/> once and is handed back to once — to show a tick (its own `ShowOnly`, which reads the
/// camera and the settings). A skip frame of the HUD is this presenter's own, since the HUD is.
/// </remarks>
public sealed partial class FramePresenter
{
    /// <summary>Shows a tick as the window shows it, and answers what the window knows of the frame afterwards.</summary>
    private Func<double, ViewFrame> _show = static _ => default;

    /// <summary>Shows a moment: what a seek to it rebuilds first — its pre-roll — and then the moment.</summary>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="tick">The moment to show, which may fall between ticks.</param>
    /// <param name="device">The device, or null before there is one.</param>
    /// <param name="show">Shows a tick as the window shows it, and answers what the window knows afterwards.</param>
    /// <param name="jumps">How many times the transport has jumped — a move is a skip only when this changed (D221).</param>
    /// <exception cref="ArgumentNullException"><paramref name="show"/> is null.</exception>
    public void ShowMoment(in ViewFrame frame, double tick, Device3D? device, Func<double, ViewFrame> show, int jumps) =>
        ShowMomentOver(frame, tick, show, jumps, device?.Queue);

    /// <summary>
    /// The render thread a replay drains before it poses (B581): a seek's replays pose the ticks they cross, rewriting the
    /// bones, flex streams and instance lists the frame in flight is drawing. Null over a stand-in device.
    /// </summary>
    private QueuedRenderThread? _seekQueue;

    /// <summary>Whether a seek's pre-roll spreads over frames (B708, B727); false runs it to the end in the call that began it.</summary>
    /// <remarks>
    /// Paint and input run between its batches with nothing re-entered. False where nothing draws frames between calls: the
    /// presenter's own tests, and `TF2VIEW_SEEK_THROUGH`, which asks to pass each tick it names.
    /// </remarks>
    public bool SkipsAcrossFrames { get; set; }

    /// <summary>Whether a skip is under way: the moment shown is on its way to the tick the transport names.</summary>
    /// <remarks>Also while a rewind poses the ticks before its target (<see cref="BeginRebuild"/>): the window then draws the
    /// tick being posed, not the transport's, as a skip's frames do.</remarks>
    public bool Skipping => _rebuild is not null;

    /// <summary>Opens or closes one host frame: <see cref="MomentPresenter.HostFrame"/>.</summary>
    /// <param name="open">True at the frame's start, false at its end.</param>
    public void HostFrame(bool open) => _moments.HostFrame(open);

    /// <summary>The same, over any device (D214).</summary>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="tick">The moment to show.</param>
    /// <param name="show">Shows a tick, and answers what the window knows afterwards.</param>
    /// <param name="jumps">How many times the transport has jumped.</param>
    /// <param name="queue">The render thread a replay drains before it poses, or null.</param>
    internal void ShowMomentOver(
        in ViewFrame frame,
        double tick,
        Func<double, ViewFrame> show,
        int jumps = 0,
        QueuedRenderThread? queue = null)
    {
        ArgumentNullException.ThrowIfNull(show);

        _seekQueue = queue;

        _jumpsNow = jumps;
        _frame = frame;
        _show = show;

        ShowMomentNow(tick);
    }

    /// <summary>`MainForm.ShowMoment`.</summary>
    private void ShowMomentNow(double tick)
    {
        // A pre-roll under way (B727): a repaint of its target waits for the landing; another jump starts again for its own tick,
        // which a drag's next event is (D270: every seek steps from the host's snapshot, so nothing of the one under way is owed); another
        // demo's drops it. A show re-entered from inside a pre-roll batch is that batch's own tick, never a jump.
        // A seek dropped under way has restored the scene and published its skip, so the frame drawn is no longer one to hold
        // and the next seek begins at once (D292; Fable, step 2a review 3). Another demo's frame drawn is not the new demo's
        // to hold either.
        bool mayHold = true;

        if (_rebuild is { } rebuilding && !_posingBatch)
        {
            mayHold = false;

            if (!ReferenceEquals(_frame.Demo, rebuilding.Demo))
            {
                DropRebuild();
            }
            else if (_jumpsNow == _jumpsSkipped && (int)tick == rebuilding.Target)
            {
                rebuilding.Tick = tick;

                return;
            }
            else if (_jumpsNow != _jumpsSkipped)
            {
                DropRebuild();
            }
            else
            {
                FinishSkip();
            }
        }

        // A seek held while its jump waits (D292): a repaint of its target waits on, another jump or demo drops it, and any
        // other tick wants it now.
        if (_heldSeek is { } held && !_posingBatch)
        {
            if (!ReferenceEquals(_frame.Demo, held.Demo) || _jumpsNow != held.Jumps)
            {
                DropRebuild();
            }
            else if ((int)tick == held.Target)
            {
                _heldSeek = held with { Tick = tick };

                return;
            }
            else
            {
                FinishSkip();
            }
        }

        // Rebuilt: it is under way and will show the tick when it lands, or ran to its landing in this call and already has.
        if (ReplaySkip((int)tick, tick, mayHold))
        {
            return;
        }

        // The frame's own moment, after any seek this show finished.
        ShowOnly(tick);
    }

    /// <summary>One frame of a seek's pre-roll under way (B708, B727).</summary>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <returns>Whether a seek took this frame, the one it lands on included: its clock does not move past what was asked for.</returns>
    public bool StepSkip(in ViewFrame frame)
    {
        // A held seek (D292): the frame draws the tick shown last until the walk can land the jump, then the seek begins.
        if (_heldSeek is { } held)
        {
            _frame = frame;

            if (!ReferenceEquals(frame.Demo, held.Demo))
            {
                DropRebuild();

                return false;
            }

            if (!JumpWaits(PreRollFirst(held.Demo, held.Target)))
            {
                BeginHeld();
            }

            return true;
        }

        if (_rebuild is { } rebuilding)
        {
            _frame = frame;

            if (!ReferenceEquals(frame.Demo, rebuilding.Demo))
            {
                DropRebuild();

                return false;
            }

            // A seek whose jump could not hold (it dropped one under way) poses nothing until the walk can land it (D292).
            if (JumpWaits(rebuilding.First))
            {
                return true;
            }

            rebuilding.Frames++;
            StepRebuild(rebuilding, RewindTicksPerFrame);

            // **A frame between batches shows and poses nothing** (B876 review 8, item 3; Fable M2): it drew the tick posed last
            // with a full bone setup, which advanced what only a setup advances — a barrel's spin, B878's setups, a missing
            // sequence's reset; so a seek spread over frames landed
            // other than the same seek in one call. With no new build the frame's own pose is a no-op (`MomentPresenter.PoseNow`
            // poses a build once), so it draws what the batch's poses left; the landing has shown its own.
            return true;
        }

        // A paused HUD laid out anew has kept its size (D279): the exact one comes as a seek to the moment shown does, over frames, and under the
        // picture on the screen (`WorksUnseen`). Played on before then, it fills by itself, as TF2's does.
        if (_hudSettlesAt is { } settles && _window is { } window)
        {
            if (!frame.ViewerPaused)
            {
                _hudSettlesAt = null;
            }
            else if (window.RealSeconds() >= settles && frame.Demo is { } paused && ReferenceEquals(paused, _skipDemo))
            {
                _frame = frame;
                _hudSettlesAt = null;
                BeginRebuild(paused, (int)frame.ShownTick, frame.ShownTick);

                if (_rebuild is { } spread)
                {
                    spread.Unseen = true;
                }

                return true;
            }
        }

        // Reverse play has stopped on a cheap HUD (D276): the exact one it owes is run here, before this frame's camera and pose,
        // and lands on the moment shown (B966).
        if (_hudApproximate && frame.HudExact && frame.Demo is { } demo && ReferenceEquals(demo, _skipDemo))
        {
            _frame = frame;
            HudPreRollBefore(demo, frame.ShownTick);

            return true;
        }

        return false;
    }

    /// <summary>Runs a seek under way to its landing, for a caller that needs the tick reached now.</summary>
    /// <remarks>
    /// `demo_gototick` returns with its target reached, so a jump the walk has yet to reach is waited for (D292).
    /// </remarks>
    public void FinishSkip()
    {
        BeginHeld();

        while (_rebuild is { } rebuilding)
        {
            rebuilding.Demo.AwaitJump(rebuilding.First);
            StepRebuild(rebuilding, int.MaxValue);
        }
    }

    /// <summary>Forgets a seek under way, unlanded: its demo or its map is going, and nothing of it belongs to what comes next.</summary>
    public void DropSkip() => DropRebuild();

    private void ShowOnly(double tick) => _frame = _show(tick);

    /// <summary>
    /// A sound the HUD asks for by script name: played — and not while the HUD is handling a seek's replayed events, which
    /// fired before the tick landed on, or while a seek's pre-roll is under way.
    /// </summary>
    /// <param name="tick">The transport's tick.</param>
    /// <param name="scriptName">The script the HUD element asked for.</param>
    /// <param name="hudReplaying">Whether the HUD is handling a seek's replayed events.</param>
    /// <param name="own">The volume and pitch given in place of the script's, which is drawn from all the same; null for the script's.</param>
    public void HudSound(int tick, string scriptName, bool hudReplaying, (float Volume, int Pitch)? own = null)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (hudReplaying || _sound.Scripts is not { } scripts)
        {
            return;
        }

        // A pre-roll plays nothing (D246); its window's HUD frames deal what the played frame at their tick would (B876), and
        // the HUD painted on a frame drawn between its batches is no frame of the playthrough.
        if (_rebuild is { } rebuilding)
        {
            if (_preRollHud && Made(rebuilding.Next) is { } dealt)
            {
                _sound.DealSilently(dealt);
            }

            return;
        }

        if (Made(tick) is { } sound)
        {
            _sound.Emit(sound);
        }

        SceneSound? Made(int at)
        {
            SceneSound? made = HudSounds.Emit(at, scriptName, scripts.Entries);

            return made is { } drawn && own is { } given ? drawn with { Volume = given.Volume, Pitch = given.Pitch } : made;
        }
    }

    /// <summary>The whole tick <see cref="ShowMoment"/> last showed, or null before the first.</summary>
    private int? _skipShown;

    /// <summary>The demo <see cref="_skipShown"/> belongs to.</summary>
    private DemoMoments? _skipDemo;

    /// <summary>The transport's jump count this <see cref="ShowMoment"/> was given.</summary>
    private int _jumpsNow;

    /// <summary>The jump count the last skip decision consumed.</summary>
    private int _jumpsSkipped;

    /// <summary>The last move <see cref="ShowMoment"/> made, and whether it was a skip — the one decision each reader takes once.</summary>
    public FrameSkip? Skip { get; private set; }

    /// <summary>Whether a pre-roll batch is posing: the guard against a show it re-enters being taken for a new jump.</summary>
    private bool _posingBatch;

    /// <summary>
    /// What a seek to a tick owes before it is shown (D270, above Valve): the scene posed one frame a tick from the host's snapshot
    /// (<see cref="BeginRebuild"/>), the HUD heard a frame a tick over its whole reach before the tick (D275).
    /// </summary>
    /// <remarks>
    /// **TF2's `demo_gototick` is not what a seek draws** (D270): it renders a frame per 99 packets on its way (B504), whose
    /// HUD, animation events and vision flags were the viewer's forward skip until B876; a forward skip, a rewind and a cold
    /// seek now draw what playing to the tick one frame a tick draws, with the same camera.
    /// </remarks>
    private bool ReplaySkip(int target, double tick, bool mayHold)
    {
        if (_posingBatch)
        {
            return false;
        }

        // A new demo starts its own history: its first move is a skip, not a move from the last demo's tick.
        if (!ReferenceEquals(_frame.Demo, _skipDemo))
        {
            _skipDemo = _frame.Demo;
            _skipShown = null;
        }

        int? from = _skipShown;

        // **The frame's one skip decision** (D221): the particles and the sound read this, rather than each keeping a
        // cursor of its own that a different call cadence could leave disagreeing. **A skip is a JUMP, not a distance**:
        // the engine skips only on an explicit `demo_gototick`, and a played frame — whose demo time `Host_FilterTime`
        // (engine.dll x64 `0x1801a1920`) caps at 0.1 s times the timescale — never is, however many ticks it covers.
        bool skipped = from is null || _jumpsNow != _jumpsSkipped;

        // **A jump the walk has yet to reach freezes the frame drawn, as TF2's skip does** (D292): the seek waits to begin,
        // and so does the skip it publishes, so each frame meanwhile draws, sounds and lights the tick shown last as a paused
        // frame (`Holding`) until the walk can land the jump; the landing takes the skip (every seat, step 2a review 2). A
        // seek wanted now (`FinishSkip`) waits for the walk in its call.
        if (skipped && mayHold && SkipsAcrossFrames && _frame.Demo is { } waiting && JumpWaits(PreRollFirst(waiting, target)))
        {
            _heldSeek = new HeldSeek(waiting, target, tick, _jumpsNow);
            HoldHost(true);

            return true;
        }

        PublishSkip(from, target, skipped);

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo)
        {
            return false;
        }

        if (!skipped)
        {
            // A step back whose HUD is to be exact (`demo_reverse_hud_exact`) is a seek to its own moment (B966).
            if (_vguiHud is null || !_frame.HudExact || target >= from)
            {
                return false;
            }

            HudPreRollBefore(demo, tick);

            return true;
        }

        // A rewind lands as the engine's reload (D246); a forward skip and a cold seek read on from the pre-roll's last tick (D270).
        BeginRebuild(demo, target, tick);

        return true;
    }

    /// <summary>Takes the move to <paramref name="target"/> as the tick shown, and publishes it for the frame's readers.</summary>
    /// <param name="from">The tick shown before, or null for none.</param>
    /// <param name="target">The tick moved to.</param>
    /// <param name="skipped">Whether the move is a jump.</param>
    private void PublishSkip(int? from, int target, bool skipped)
    {
        _skipShown = target;
        _jumpsSkipped = _jumpsNow;

        // Going back behaves as a reload (B676, `FUN_1800eb5d0`): TF2's skip back is one, so every model instance is new and its next draw a
        // first draw; reverse play is ours and follows it, whole ticks being the measure, so a frame behind within its tick holds.
        // `ReplaySkip`'s guard returns only inside a seek's own walk, whose outer call has cleared already and whose poses draw nothing.
        if (target < from)
        {
            _models.LightAverage.Clear();
        }

        // A jump that lands on the tick already shown is still a skip, and its readers must see it.
        if (from != target || skipped)
        {
            Skip = new FrameSkip(target, (Skip?.Generation ?? 0) + 1, (Skip?.Skips ?? 0) + (skipped ? 1 : 0)) { Skipped = skipped };
        }
    }

    /// <summary>How many of a rewind's pre-roll ticks one drawn frame poses, when a rewind spreads over frames.</summary>
    public const int RewindTicksPerFrame = 8;

    /// <summary>A rewind's pre-roll under way: what it is rebuilding for, how far it has posed, and what it put back at its landing.</summary>
    private sealed class Rebuild(DemoMoments demo, int target, double tick, int first)
    {
        public DemoMoments Demo { get; } = demo;

        public int Target { get; } = target;

        public double Tick { get; set; } = tick;

        public int First { get; } = first;

        /// <summary>The next tick to pose.</summary>
        public int Next { get; set; } = first;

        /// <summary>Whether nothing is drawn until it lands (<see cref="WorksUnseen"/>).</summary>
        public bool Unseen { get; set; }

        /// <summary>The HUD's reach in ticks, which its clock lands after (`HudClockAt`).</summary>
        public int HudReach { get; init; }

        /// <summary>Stopwatch ticks the HUD's ticks before the window took, summed, and the most one call spent on them.</summary>
        public (long Total, long Worst) HudSpent { get; set; }

        /// <summary>The window's first tick, the scene's own frames; before it the HUD alone hears, from <see cref="First"/>.</summary>
        public int WindowFirst => Math.Max(First, Target - PreRollTicks);

        /// <summary>The tick after the window's last: the target, or the one after it for a paused landing (<see cref="EndOf"/>).</summary>
        public int End { get; set; } = target;

        /// <summary>Stopwatch ticks spent posing, added up batch by batch: what the rewind waits on, frames between excluded.</summary>
        public long PosingTicks { get; set; }

        public int Frames { get; set; }

        /// <summary><see cref="MomentScene.EntitiesOnly"/> as it was before the rewind, which its landing puts back (not a default: `Land` has its own).</summary>
        public bool WereEntitiesOnly { get; init; }
    }

    /// <summary>The rewind whose pre-roll is under way, or null.</summary>
    private Rebuild? _rebuild;

    /// <summary>
    /// How many ticks before its target a seek poses at least, so every short-lived state the view keeps is built again (B527):
    /// two seconds at 66 ticks a second. What has no bound on its memory is the host's, copied with its snapshots.
    /// </summary>
    public const int PreRollTicks = 133;

    /// <summary>
    /// How many ticks before its target a seek steps the view's camera at least: `m_flLastDistance` never exceeds 96 and grows
    /// 32 a second (hltvcamera.cpp:227-236), so nothing a wall did more than three seconds ago still holds it.
    /// </summary>
    public const int CameraTicks = 200;

    /// <summary>
    /// How many ticks before its target a seek keeps where each projectile was: four seconds, the longest a particle of any of their
    /// trails lives where it was born (`rockettrail_airstrike_line`, B1025), at TF2's 0.015 s a tick.
    /// </summary>
    public const int ShotTicks = 267;

    /// <summary>Whether the crit-boost loops hold a rebuild's landing for the next heard frame, for a test (B903 review 15).</summary>
    internal bool CritPowerLanding => _bursts.CritPowerLanding;

    /// <inheritdoc cref="BurstEffects.CritPowerReloadsHeard"/>
    internal int CritPowerReloadsHeard => _bursts.CritPowerReloadsHeard;

    /// <summary>The ticks a pre-roll under way has still to pose, or null with none under way: a test's step to its landing frame.</summary>
    internal int? PreRollLeft => _rebuild is { } rebuilding ? rebuilding.End - rebuilding.Next : null;

    /// <summary>The camera the view would be seen through at a tick, which a pre-roll's window culls by (D271); null draws nothing.</summary>
    /// <remarks>
    /// The main view's frustum over the leaves its PVS walk lists (<see cref="ViewLeaves"/>, the level's since
    /// <see cref="LevelInit"/>; B876), as the draw's collation walks the device's list; every leaf with no map. No sky, water or
    /// monitor view.
    /// </remarks>
    public Func<double, FreeCamera>? CameraAt { get; set; }

    /// <summary>What the drawn view asks the map's areas by (<see cref="CameraPresenter.AreasNow"/>, B1214), at the tick the client stands on; null for the whole view.</summary>
    public Func<Core.Scene.AreaState?>? AreasNow { get; set; }

    /// <summary>What it asks the map's occluders by (<see cref="CameraPresenter.OcclusionNow"/>, B1229), at the same tick; null for none.</summary>
    public Func<Occlusion>? OcclusionNow { get; set; }

    /// <summary>
    /// The client stands on a tick only the HUD hears: whom `--spectate` names is looked up in its roster, as a drawn frame's
    /// show does, before the HUD asks whom the watcher follows (B1010).
    /// </summary>
    public Action? ClientStands { get; set; }

    /// <summary>The level's main-view walk a pre-roll's window collates over, or null with no map (B876); a test's seam.</summary>
    internal ViewLeaves? ViewLeaves { get; set; }

    /// <summary>
    /// What a seek owes the view (B527, D270): every entity's built-up drawing state forgotten, then every tick from
    /// <see cref="PreRollTicks"/> before <paramref name="target"/> posed one frame a tick — entities only, no demo read. The ticks
    /// before those, from <see cref="ShotTicks"/> or the HUD's reach before it, play and pose nothing: the HUD hears them, the camera steps
    /// over <see cref="CameraTicks"/> of them and each projectile's place is kept. The demo's own state is the host's, which lands on
    /// the first of them from a snapshot of its walk and plays the rest.
    /// </summary>
    /// <remarks>
    /// **Forgetting is the reload's half** (B676): TF2's way back reloads, so every entity is new. **Posing the window is the playing
    /// half**: the state each frame builds is built again, tick by tick, from the same moments playing would have shown.
    ///
    /// **Spread over drawn frames, <see cref="RewindTicksPerFrame"/> a frame, where a skip is** (B708, B727): the whole window cost 230 ms
    /// mid-match on f12, and a backward scrub drag jumps on every event, so in one call it stalled the window for each. A new jump starts
    /// again for its own target (<see cref="ShowMomentNow"/>), so only the tick a drag stops on is posed through its whole window; the
    /// frames between draw the tick last posed, as a skip's do.
    /// </remarks>
    private void BeginRebuild(DemoMoments demo, int target, double tick)
    {
        // The frame in flight draws from the entities about to be forgotten and posed again (B581).
        _seekQueue?.Lock();

        // **The HUD hears a whole reach before the target, a frame a tick** (D275, the owner's pick), each tick a frame of the
        // one walk the scene's pre-roll is (D283 group G): its listeners read the host standing on that tick. With no window
        // there is no HUD to hear, and the walk reaches back a pre-roll only.
        int hudReach = HudReachOf(demo);
        int first = PreRollFirst(demo, target);

        // From there every HUD element — chat ages, the freeze cam, a loop's edge, a queued notice — reaches the playthrough's
        // state by the landing, with no replay of its own. Its clock lands at its own landing's (`HudClockAt`), taken at the
        // first tick heard.
        //
        // The tracers' paths, each met on its own tick of the window and its whiz decided there (B876 fix 11); one fired before
        // the window was decided before it. What the view sounds itself is built by the pre-roll's frames too.
        _bursts.ForgetTracers(Math.Max(first, target - PreRollTicks));
        _sound.BeginSeek();

        BeginHudPreRoll(demo, first);

        _rebuild = new Rebuild(demo, target, tick, first)
        {
            HudReach = hudReach,
            // A seek that replaces one under way gives back what was there before that one held it.
            WereEntitiesOnly = _rebuild?.WereEntitiesOnly ?? _moment.EntitiesOnly,
        };
        _rebuild.End = EndOf(_rebuild);

        // The engine's way back is a reload and a skip, whose frames are not paused (`CDemoPlayer::IsPlaybackPaused` false while
        // skipping, FUN_1800729f0): each pre-roll frame and the landing read on from the last, never their own tick (B873 review
        // 11, item 8).
        _moments.ShowsSkipFrames = true;

        // Before its window the seek holds the host's frame drawn and its jump (D292): the window's first tick takes it.
        HoldHost(true);

        // No more to pose than a frame's share (a target near the demo's first tick): it lands in this call.
        // One spread over frames waits for the walk between them (`StepSkip`), never in this call.
        if (!SkipsAcrossFrames || (target - first <= RewindTicksPerFrame && !JumpWaits(first) && !AwaitsHud(_rebuild)))
        {
            FinishSkip();
        }
    }

    /// <summary>Whether a seek has yet to begin and the HUD to hear it is not built: at most a frame's wait, for the first overlay (B966).</summary>
    private bool AwaitsHud(Rebuild rebuild) =>
        _window is not null && _vguiHud is null && rebuild.Frames < 2 && rebuild.Next == rebuild.First && rebuild.First < rebuild.End;

    /// <summary>Whether the host's jump would wait on the walk to land at <paramref name="tick"/> (D284, D292).</summary>
    private bool JumpWaits(int tick) => (_moments.Source as DemoMoments)?.JumpWaits(tick) == true;

    /// <summary>
    /// The first tick a seek plays, where the host lands its jump (D283 group G): <see cref="ShotTicks"/> before the target,
    /// or the HUD's reach before it where that is further, never before the demo's first tick.
    /// </summary>
    private int PreRollFirst(DemoMoments demo, int target) =>
        Math.Min(target, Math.Max(demo.FirstTick, target - Math.Max(ShotTicks, _window is null ? 0 : HudReachOf(demo))));

    /// <summary>A seek waiting to begin while its jump waits on the walk (D292), or null.</summary>
    private HeldSeek? _heldSeek;

    /// <summary>Whether a seek waits to begin while its jump waits on the walk: the frame draws the tick shown last, paused (D292).</summary>
    public bool Holding => _heldSeek is not null;

    /// <summary>Whether a seek, begun or not, can do nothing until the walk reaches its jump: a frame now draws what is on the screen (B1000).</summary>
    public bool AwaitsWalk =>
        (_heldSeek is { } held && JumpWaits(PreRollFirst(held.Demo, held.Target))) || (_rebuild is { } rebuilding && JumpWaits(rebuilding.First));

    /// <summary>
    /// Whether what runs is the pre-roll of a paused HUD laid out anew, which nobody asked to see: the picture stays on the screen until it lands. Its
    /// window poses the last two seconds again, and a frame drawn between them would play them, without a particle.
    /// </summary>
    public bool WorksUnseen => _rebuild is { Unseen: true };

    /// <summary>Begins a seek held while its jump waited, if one is.</summary>
    private void BeginHeld()
    {
        if (_heldSeek is { } held)
        {
            // Given back before it begins, which holds the host again once its seek is under way: a begin that throws
            // leaves no hold behind (Sonnet, Fable, review 2).
            _heldSeek = null;
            HoldHost(false);
            PublishSkip(_skipShown, held.Target, skipped: true);
            BeginRebuild(held.Demo, held.Target, held.Tick);
        }
    }

    /// <summary>A seek held before it begins (D292): the demo, the target, the exact tick asked and the jump it is.</summary>
    private sealed record HeldSeek(DemoMoments Demo, int Target, double Tick, int Jumps);

    /// <summary>Holds the host's frame drawn and its jump while a seek is before its window, or gives them back (D292).</summary>
    /// <param name="holds">Whether the host holds.</param>
    private void HoldHost(bool holds)
    {
        if (_moments.Source is DemoMoments demo)
        {
            demo.SeekHolds = holds;
        }
    }

    /// <summary>
    /// The tick after a window's last, asked of the transport now. **A seek made paused is playing to the target, then
    /// pausing** (D270; review 7 C): the target itself is the window's last played frame, and the landing the paused frame
    /// after it. **So is a seek to a fraction** (review 8, 5b): the playthrough's frame before 500.5 is 500's own, and the
    /// landing is the fraction's. The transport alone, never the recorded pause (step 2a review 8). Asked again each step, since a pause or a play pressed while the window is under way is the landing's, and a
    /// repaint at another fraction of the target moves the fraction (Fable, step 2a review 9). A step always begins with the
    /// target unposed (`Next` &lt; `End` &lt;= target + 1; a step reaching `End` lands), so it never drops below `Next`.
    /// </summary>
    private int EndOf(Rebuild rebuild) =>
        (_frame.TransportPaused || rebuild.Tick > rebuild.Target) && rebuild.Target > rebuild.First ? rebuild.Target + 1 : rebuild.Target;

    /// <summary>Up to <paramref name="ticks"/> of the pre-roll, then the landing once the window is posed.</summary>
    private void StepRebuild(Rebuild rebuild, int ticks)
    {
        _seekQueue?.Lock();

        rebuild.End = EndOf(rebuild);

        long began = Stopwatch.GetTimestamp();
        int end = (int)Math.Min(rebuild.End, (long)rebuild.Next + ticks);
        bool posed = false;

        // A window whose show re-enters `ShowMoment` must not take a posed tick for a new jump; the viewer's does not.
        _posingBatch = true;
        _moment.EntitiesOnly = true;

        _moments.PreRolls = true;

        try
        {
            // A session's opening seek waits a frame for the HUD the first overlay builds, so the HUD hears its first tick:
            // heard late, the ticks before would reach it as one frame's (D275).
            if (ticks != int.MaxValue && AwaitsHud(rebuild))
            {
                posed = true;

                return;
            }

            long hudSpent = 0;

            for (; rebuild.Next < end; rebuild.Next++)
            {
                // **Each tick is its own frame of the playthrough**, though a batch is posed inside one host frame.
                _moments.NextPreRollFrame();

                // **Every tick is a played frame of the playthrough**, even for a seek made paused (review 7 C): the landing stays
                // paused. The whole tick is, its show and everything read after it: the camera, the bullets (Sonnet, Fable, B944
                // reviews 4-5): read paused, each held the host at its last received where the playthrough interpolated. Held
                // to the landing, frames between batches included: such a frame draws the window tick posed last, so its camera
                // asked paused would compute that tick's view a second time and step the observer camera, which the playthrough
                // never did (Fable, B944 review 6). Given back by `LandRebuild` and `DropRebuild`. The seek's hold ends here too
                // (D292): the host lands its jump on the first tick and plays each one after it (D283 group G).
                _moments.PlaysThrough = true;
                HoldHost(false);

                // **Before the target's own window only the HUD hears** (D275), on the host standing on the tick, unpainted,
                // posing nothing: the window builds again everything the view keeps but the camera, which steps over
                // <see cref="CameraTicks"/>, and what the window could not build is the host's.
                if (rebuild.Next < rebuild.WindowFirst)
                {
                    long hudBegan = Stopwatch.GetTimestamp();

                    // The jump count the models were last given (D279 review 7): 0 would read as a jump.
                    _moments.Show(
                        rebuild.Next,
                        new MomentView(rebuild.Next, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f, Playing: true)
                        {
                            Jumps = _models.JiggleJumps,
                        });
                    ClientStands?.Invoke();

                    if (rebuild.Next >= rebuild.Target - CameraTicks)
                    {
                        _ = CameraAt?.Invoke(rebuild.Next);
                    }

                    if (rebuild.Next >= rebuild.Target - ShotTicks)
                    {
                        _bursts.KeepShots(rebuild.Demo, rebuild.Next);
                    }

                    HearHud(rebuild.Demo, rebuild.Next, window: false);
                    hudSpent += Stopwatch.GetTimestamp() - hudBegan;

                    continue;
                }

                // **The window's ticks are the playthrough's frames, vision flags included** (D270, B876): each renders its
                // `OnRenderStart` one a tick, so the landing's held flags, and the HUD's events below, are what playing
                // through computed.
                _moments.PreRolls = false;

                // The view's bone setups are posed again by the window (review 7 E). Here, not where the seek begins: a frame
                // drawn before this tick poses the picture from before the seek once more (B1013).
                if (rebuild.Next == rebuild.WindowFirst)
                {
                    _models.ForgetEntities();
                }

                ShowOnly(rebuild.Next);

                // **Culled by the camera the view would have at this tick** (D271, the lead's design): B878's bone setups and
                // `r_lightaverage` remember what was drawn, each for less than the window, so the window poses what playing
                // through it with the same camera would have drawn. With no camera to ask (a test, a probe), nothing is drawn.
                FreeCamera? watching = CameraAt?.Invoke(rebuild.Next);

                if (watching is { } camera)
                {
                    // Over the leaves that camera's main view lists, as the draw collates (B876); every leaf with no map.
                    (ViewFrustum frustum, RenderableViews views) =
                        ViewLeaves?.From(camera, AreasNow?.Invoke(), OcclusionNow?.Invoke() ?? default) ?? (camera.Frustum(), default);
                    _moments.PoseNow(frustum, views, eye: camera.Origin);
                    _frameParticles.Stand(_frame.Loaded?.Level, camera.Origin);
                }
                else
                {
                    _moments.PoseNow(ViewFrustum.Nothing);
                }

                // Where the tick drew each player and projectile, for the effects the landing steps again over these ticks: after
                // the pose, which a rocket's `trail` attachment is asked of (B1025).
                _bursts.KeepDrawn(rebuild.Demo, rebuild.Next, _moments.Players, rebuild.Demo.DormantPlayers, playing: true);

                // Its tracers' whizzes under that camera, for the wait each starts, which the landing hands to the played
                // frames (B876 fix 11): the played frame's own walk, offering nothing. A whiz clears no wave flag, so it deals none.
                if (watching is { } ears)
                {
                    _ = _bursts.WhizzesAt(
                        LightBurstFrame(_frame.Loaded, _frame.Game, rebuild.Next, ears, _moments.Source, _sound.Scripts));
                }

                // The HUD hears the tick's events as the played frame's would, and its script sounds are dealt, not played (B876).
                HearHud(rebuild.Demo, rebuild.Next, window: true);
            }

            rebuild.HudSpent = (rebuild.HudSpent.Total + hudSpent, Math.Max(rebuild.HudSpent.Worst, hudSpent));
            posed = true;
        }
        finally
        {
            _posingBatch = false;
            _moment.EntitiesOnly = rebuild.WereEntitiesOnly;
            _moments.PreRolls = false;
            rebuild.PosingTicks += Stopwatch.GetTimestamp() - began;

            // A batch that failed leaves no rewind behind holding the corpses; last, so nothing above undoes it.
            if (!posed)
            {
                DropRebuild();
            }
        }

        if (rebuild.Next >= rebuild.End)
        {
            LandRebuild(rebuild);
        }
    }

    /// <summary>The window is posed: everything put back as it was before the rewind, and the target shown.</summary>
    private void LandRebuild(Rebuild rebuild)
    {
        _rebuild = null;

        // With no window, the landing's own pose is the first.
        if (rebuild.End <= rebuild.WindowFirst)
        {
            _models.ForgetEntities();
        }

        // The landing is the paused frame after the playthrough's last, so it reads paused; one with no window takes the jump.
        _moments.PlaysThrough = false;
        HoldHost(false);

        // Carried from the batches (B243): what the rebuild cost, which a rewind waits on.
        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _renderLog.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{RewindRebuiltLine} {rebuild.Target - Math.Min(rebuild.First, rebuild.Target)} ticks before {rebuild.Target} in {rebuild.PosingTicks * 1000d / Stopwatch.Frequency:0.0} ms over {rebuild.Frames} frames"));

        // Carried from the HUD's own ticks (B243): how many before the window, their time, and the most one frame spent (D275).
        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _renderLog.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{HudPreRollLine} {rebuild.WindowFirst - rebuild.First} ticks before the window of {rebuild.Target} in {rebuild.HudSpent.Total * 1000d / Stopwatch.Frequency:0.0} ms, at most {rebuild.HudSpent.Worst * 1000d / Stopwatch.Frequency:0.0} ms a frame"));

        // **The frame's update starts nothing the window heard** (B876): its emitted sounds are dealt, not started, so a loop's
        // start there would be lost (B903 review 14).
        _sound.LandSeek();
        _bursts.LandCritPower();

        // **The landing is the playthrough's frame at the target** (D270; review 7 G), whichever way the seek went: its own
        // frame reading on from the window's last tick, or — paused — the paused frame after it, reading its own tick. It was
        // TF2's way back for a rewind (D246, a jump from the file's start), which no playthrough frame is.
        _moments.ShowsSkipFrames = false;
        _moments.NextPreRollFrame();
        ShowOnly(rebuild.Tick);
    }

    /// <summary>Forgets a rewind's pre-roll unlanded: what it posed stays, and whoever drops it rebuilds or shows what it needs.</summary>
    private void DropRebuild()
    {
        // The HUD clock its landing would have read goes with the seek (B876 review 10, Fable L4): kept, the next frame — another demo's,
        // at another tick — would shift the HUD's clock by the distance between the two.
        ForgetHudLanding();
        _moments.PlaysThrough = false;
        _heldSeek = null;
        HoldHost(false);

        if (_rebuild is null)
        {
            return;
        }

        _rebuild = null;
        _moments.ShowsSkipFrames = false;
    }

    /// <summary>The start of the line a rewind's entity rebuild writes, with how many ticks it posed and how long it took.</summary>
    public const string RewindRebuiltLine = "rewind rebuilt entities from";

    /// <summary>The start of the line a seek's landing writes with its HUD's ticks before the window (D275).</summary>
    public const string HudPreRollLine = "hud pre-roll: heard";
}
