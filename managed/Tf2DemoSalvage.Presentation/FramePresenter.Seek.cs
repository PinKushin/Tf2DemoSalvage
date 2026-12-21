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
/// has gone since (D295): a seek's pre-roll advances them a tick at a time from the checkpoint's, as the pass did. The window calls
/// <see cref="ShowMoment"/> once and is handed back to once — to show a tick (its own `ShowOnly`, which reads the
/// camera and the settings). A skip frame of the HUD is this presenter's own, since the HUD is.
/// </remarks>
public sealed partial class FramePresenter
{
    /// <summary>Shows a tick as the window shows it, and answers what the window knows of the frame afterwards.</summary>
    private Func<double, ViewFrame> _show = static _ => default;

    /// <summary>The animation events a pre-roll tick crossed; reused.</summary>
    private readonly List<FiredAnimationEvent> _firedEvents = [];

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

        // `gpGlobals->frametime`, which is all `C_BaseAnimating::Simulate` asks before walking events (B541). Set before
        // the moment is shown because its pose follows, and reads it. A held frame covers no demo time, so it is paused here
        // too (D292); a seek's own pause is the transport's, read when it begins and lands (Fable, step 2a reviews 5-6).
        _framePaused = frame.DemoFrameSeconds == 0d;
        _models.Paused = _framePaused;

        ShowMomentNow(tick);
    }

    /// <summary>`MainForm.ShowMoment`.</summary>
    private void ShowMomentNow(double tick)
    {
        // **An approximate frame owed its exact rebuild goes where the transport goes** (D271): playing on from it carries its
        // state forward, so the rebuild owed is the tick shown when the pass gets there; another demo owes nothing. A jump
        // decides its own below. Not from inside a seek's own shows. A fraction of the same tick is another frame (review 7 F).
        // The adoption is a step of its own, not a guard's side effect (B876 review 9, Sonnet 4).
        if (_snap is { } owed && _rebuild is null && _heldSeek is null && !_posingBatch && tick.CompareTo(owed.Tick) != 0)
        {
            bool adopted = AdoptCrossed(owed, tick);

            _snap = !adopted && ReferenceEquals(_frame.Timeline, owed.Timeline) ? owed with { Target = (int)tick, Tick = tick } : null;
        }

        // A pre-roll under way (B727): a repaint of its target waits for the landing; another jump starts again for its own tick,
        // which a drag's next event is (D270: every seek poses from a checkpoint, so nothing of the one under way is owed); another
        // demo's drops it. A show re-entered from inside a pre-roll batch is that batch's own tick, never a jump.
        // A seek dropped under way has restored the scene and published its skip, so the frame drawn is no longer one to hold
        // and the next seek begins at once (D292; Fable, step 2a review 3). Another demo's frame drawn is not the new demo's
        // to hold either.
        bool mayHold = true;

        if (_rebuild is { } rebuilding && !_posingBatch)
        {
            mayHold = false;

            if (!ReferenceEquals(_frame.Timeline, rebuilding.Timeline))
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
            if (!ReferenceEquals(_frame.Timeline, held.Timeline) || _jumpsNow != held.Jumps)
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

        // The frame's own moment, after any seek this show finished: posed with the frame's own pause as it was given, not
        // that landing's, nor one read again from a frame its shows replaced (Sonnet, the lead, step 2a reviews 7-8).
        _models.Paused = _framePaused;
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

            // **A held frame covers no demo time** (D292), so it walks no animation events, whether or not it shows; the pause
            // its seek lands with is the transport's, read from this frame when it begins (Sonnet, step 2a review 6).
            _models.Paused = true;

            if (!ReferenceEquals(frame.Timeline, held.Timeline))
            {
                DropRebuild();

                return false;
            }

            if (!JumpWaits(HeldWindowFirst(held.Timeline, held.Target)))
            {
                BeginHeld();
            }

            return true;
        }

        if (_rebuild is { } rebuilding)
        {
            _frame = frame;

            if (!ReferenceEquals(frame.Timeline, rebuilding.Timeline))
            {
                DropRebuild();

                return false;
            }

            // A seek whose jump could not hold (it dropped one under way) poses nothing until the walk can land it (D292).
            if (JumpWaits(HeldWindowFirst(rebuilding.Timeline, rebuilding.Target)))
            {
                return true;
            }

            rebuilding.Frames++;
            StepRebuild(rebuilding, RewindTicksPerFrame);

            // **A frame between batches shows and poses nothing** (B876 review 8, item 3; Fable M2): it drew the tick posed last
            // with a full bone setup, which advanced what only a setup advances — a barrel's spin, B878's setups, a missing
            // sequence's reset — and, in the light phase, what the next checkpoint keeps; so a seek spread over frames landed
            // other than the same seek in one call. With no new build the frame's own pose is a no-op (`MomentPresenter.PoseNow`
            // poses a build once), so it draws what the batch's poses left; the landing has shown its own.
            return true;
        }

        // An approximate seek's exact frame, once the background pass has reached it (D271).
        return Snap(frame);
    }

    /// <summary>Runs a seek under way to its landing, for a caller that needs the tick reached now.</summary>
    /// <remarks>
    /// `demo_gototick` returns with its target reached, so a jump the walk has yet to reach is waited for (D292), not drawn
    /// off the timeline.
    /// </remarks>
    public void FinishSkip()
    {
        BeginHeld();

        while (_rebuild is { } rebuilding)
        {
            (_moments.Source as TimelineMoments)?.AwaitJump(HeldWindowFirst(rebuilding.Timeline, rebuilding.Target));
            StepRebuild(rebuilding, int.MaxValue);
        }
    }

    /// <summary>Forgets a seek under way, unlanded: its demo or its map is going, and nothing of it belongs to what comes next.</summary>
    public void DropSkip() => DropRebuild();

    /// <summary>What holds from the start of a pre-roll to its landing, on its batches and the frames drawn between them (B708).</summary>
    /// <remarks>
    /// **Corpses**: a corpse is seeded at its death and stepped from there whatever tick first meets it (`SeekCorpseOracleTests`),
    /// so a pre-roll steps none. **Events, because only a batch walks them**: a frame drawn between batches poses the last
    /// batch's tick again.
    /// </remarks>
    private void HoldSkip()
    {
        _models.HoldsCorpses = true;
        _models.WalksEvents = false;
    }

    private void ShowOnly(double tick) => _frame = _show(tick);

    /// <summary>
    /// A sound the HUD asks for by script name: played — and not while the HUD is handling a seek's replayed events, which
    /// fired before the tick landed on, or while a seek's pre-roll is under way.
    /// </summary>
    /// <param name="tick">The transport's tick.</param>
    /// <param name="scriptName">The script the HUD element asked for.</param>
    /// <param name="hudReplaying">Whether the HUD is handling a seek's replayed events.</param>
    public void HudSound(int tick, string scriptName, bool hudReplaying)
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
            if (_preRollHud && rebuilding.Deals is { } deals && HudSounds.Emit(rebuilding.Next, scriptName, scripts.Entries) is { } dealt)
            {
                deals.Emit(dealt);
            }

            return;
        }

        if (HudSounds.Emit(tick, scriptName, scripts.Entries) is { } sound)
        {
            _sound.Emit(sound, view: true);
        }
    }

    /// <summary>The whole tick <see cref="ShowMoment"/> last showed, or null before the first.</summary>
    private int? _skipShown;

    /// <summary>The demo <see cref="_skipShown"/> belongs to.</summary>
    private DemoTimeline? _skipTimeline;

    /// <summary>The transport's jump count this <see cref="ShowMoment"/> was given.</summary>
    private int _jumpsNow;

    /// <summary>The jump count the last skip decision consumed.</summary>
    private int _jumpsSkipped;

    /// <summary>The last move <see cref="ShowMoment"/> made, and whether it was a skip — the one decision each reader takes once.</summary>
    public FrameSkip? Skip { get; private set; }

    /// <summary>Whether a pre-roll batch is posing: the guard against a show it re-enters being taken for a new jump.</summary>
    private bool _posingBatch;

    /// <summary>
    /// What a seek to a tick owes before it is shown (D270, above Valve): the scene posed one frame a tick from a checkpoint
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
        if (!ReferenceEquals(_frame.Timeline, _skipTimeline))
        {
            _skipTimeline = _frame.Timeline;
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
        if (skipped && mayHold && SkipsAcrossFrames && _frame.Timeline is { } waiting && JumpWaits(HeldWindowFirst(waiting, target)))
        {
            _heldSeek = new HeldSeek(waiting, target, tick, _jumpsNow);

            // Its corpses are the frame drawn's only if the host drew it; a frame the timeline drew keeps the timeline's
            // (Fable, the lead, review 5).
            HoldHost(true, frame: from is { } shown && (_moments.Source as TimelineMoments)?.Drew(shown) == true);

            return true;
        }

        PublishSkip(from, target, skipped);

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Timeline is not { } timeline || !skipped)
        {
            return false;
        }

        // A rewind lands as the engine's reload (D246); a forward skip and a cold seek read on from the pre-roll's last tick (D270).
        // The entities' own built-up state is rebuilt from the timeline (B527).
        BeginRebuild(timeline, target, tick);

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
    private sealed class Rebuild(DemoTimeline timeline, int target, double tick, int first)
    {
        public DemoTimeline Timeline { get; } = timeline;

        public int Target { get; } = target;

        public double Tick { get; set; } = tick;

        public int First { get; } = first;

        /// <summary>The next tick to pose.</summary>
        public int Next { get; set; } = first;

        /// <summary>The HUD pre-roll's first tick (D275): the HUD's reach before the target, at the earliest the demo's first.</summary>
        public int HudFirst { get; init; }

        /// <summary>Whether nothing was restored for a target past the background pass (D271): its ticks keep no checkpoint.</summary>
        public bool Approximate { get; init; }

        /// <summary>The HUD's reach in ticks, which its clock lands after (`HudClockAt`).</summary>
        public int HudReach { get; init; }

        /// <summary>Stopwatch ticks the HUD's ticks before the window took, summed, and the most one call spent on them.</summary>
        public (long Total, long Worst) HudSpent { get; set; }

        /// <summary>The window's first tick, the scene's own frames; the HUD hears the light ticks from <see cref="HudFirst"/> before it.</summary>
        public int WindowFirst => Math.Max(First, Target - SceneCheckpoints.PreRollTicks);

        /// <summary>The tick after the window's last: the target, or the one after it for a paused landing (<see cref="EndOf"/>).</summary>
        public int End { get; set; } = target;

        /// <summary>Whether a checkpoint at the tick before <see cref="First"/> was put back, which the first tick reads on from.</summary>
        public bool Restored { get; init; }

        /// <summary>The decks the restored checkpoint kept, or null: the demo camera's is made from it when first needed.</summary>
        public SavedDeals? Kept { get; init; }

        /// <summary>Stopwatch ticks spent posing, added up batch by batch: what the rewind waits on, frames between excluded.</summary>
        public long PosingTicks { get; set; }

        public int Frames { get; set; }

        /// <summary>The flags as they were before the rewind, which its landing puts back (not a default: `Land` has its own).</summary>
        /// <remarks>Not `Paused`: each `ShowMoment` sets it from its own frame, so one taken at the jump is stale by the landing.</remarks>
        public (bool Corpses, bool Walks, bool EntitiesOnly, bool SimulatesOnly) Was { get; init; }

        /// <summary>Deals what each pre-roll tick's played frame deals, silently, for the window's deck to adopt at the landing (B876); null with no schedule.</summary>
        /// <remarks>At the window's first tick it becomes <see cref="ViewDeals"/> for a seek watched with the demo's camera (D272).</remarks>
        public SoundPresenter? Deals { get; set; }

        /// <summary>
        /// The demo camera's deck over the light ticks, beside <see cref="Deals"/> (D272; B876 fix 8c item 2): what a seek
        /// watched with that camera goes on dealing from the window's first tick; made at the first tick that needs it
        /// (review 9, ponytail), so null until then, and with no demo open.
        /// </summary>
        public SoundPresenter? ViewDeals { get; set; }
    }

    /// <summary>The demo camera's deck of a pre-roll, made from its checkpoint's on first asking (D272).</summary>
    private SoundPresenter? ViewDealsOf(Rebuild rebuild) =>
        rebuild.ViewDeals ??= PreRollDeals(rebuild.Timeline, rebuild.First, rebuild.Kept?.Under(demoCamera: true));

    /// <summary>The rewind whose pre-roll is under way, or null.</summary>
    private Rebuild? _rebuild;

    /// <summary>What the pre-rolls kept of the scene at checkpoint ticks, for the demo <see cref="_checkpointsOf"/> (D270).</summary>
    /// <remarks>The background pass's own store while one serves the demo (<see cref="Follow"/>), which both keep into.</remarks>
    private SceneCheckpoints _checkpoints = new();

    /// <summary>The background checkpoint pass serving the open demo, or null (D271).</summary>
    private CheckpointPass? _pass;

    /// <summary>
    /// A seek drawn approximately because the pass had not reached it, to rebuild exactly once it has (D271): its demo, its
    /// whole tick, the tick shown, and the tick the approximate seek landed on; null with none owed.
    /// </summary>
    private (DemoTimeline Timeline, int Target, double Tick, int Landed)? _snap;

    /// <summary>
    /// **While playing, the exact state arrives without replaying the past** (B876 review 8 item 2; Fable H2, the lead's
    /// design): a played frame that crosses a checkpoint tick the pass has kept, at least <see cref="SceneCheckpoints.PreRollTicks"/>
    /// after the approximate landing, puts that checkpoint's unbounded state into the live models in place — playing has
    /// rebuilt every bounded state by then (B527) — so this frame reads on from the checkpoint and is exact, with no clock held
    /// and the sounds going on. False with nothing crossed or nothing kept there, or when paused (the full rebuild, `Snap`).
    /// </summary>
    /// <param name="owed">The approximate seek owed its exact state.</param>
    /// <param name="tick">The moment this played frame shows.</param>
    /// <returns>Whether it was adopted, and nothing more is owed.</returns>
    /// <remarks>
    /// The frame's own moment then reads on from the transport's last frame, not the checkpoint's tick: the bounded state is
    /// playing's, as it would be for any played frame after a checkpoint. *Reasoned*: a frame crossing several ticks between
    /// the checkpoint and its own advances the integrated cycles from the checkpoint's frame clock, as a playthrough frame at
    /// the same tick reading on from the checkpoint would.
    /// </remarks>
    private bool AdoptCrossed((DemoTimeline Timeline, int Target, double Tick, int Landed) owed, double tick)
    {
        // The transport, not the client's clock, which a recorded pause stops while `Snap` declines a playing transport
        // (Sonnet, Fable, Gemini, step 2a review 8).
        if (_frame.TransportPaused || _jumpsNow != _jumpsSkipped || !ReferenceEquals(_frame.Timeline, owed.Timeline) ||
            _pass is not { } pass || !ReferenceEquals(pass.Serves, owed.Timeline))
        {
            return false;
        }

        // **The newest checkpoint tick this frame crossed** (B876 review 9, Sonnet 3): past the last frame shown, at least a
        // pre-roll after the landing, and at or before this frame's tick — a frame crossing two spacings adopts the later.
        // The crossing is tested before anything is asked (Fable H1): nothing else is read on a frame that crosses none.
        int after = Math.Max((int)Math.Floor(owed.Tick) + 1, owed.Landed + SceneCheckpoints.PreRollTicks);
        int at = (int)Math.Floor(tick) / SceneCheckpoints.SpacingTicks * SceneCheckpoints.SpacingTicks;

        if (at < after)
        {
            return false;
        }

        // Decided at the checkpoint's one tick (L3), the demo's side from the pass's record and the window's from this frame
        // (`WatchesWithTheDemosCamera`): the window's camera is never asked about a tick other than its frame's.
        bool demoCamera = WatchesWithTheDemosCamera(pass.ShotAt(at), at);

        if (!_checkpoints.Adopt(at, _models, _moments.Source, out object? sounds, demoCamera))
        {
            return false;
        }

        // The deck's flags are the checkpoint's from its tick on (`SoundPresenter.AdoptCheckpointDeck`): this frame's sounds
        // up to it are dealt from the deck playing built. The demo camera's deck for a frame watched with it (D272).
        _sound.AdoptCheckpointDeck(sounds as SavedDeals, at, demoCamera);

        // And the decals the playthrough held there (D270), which this frame's step advances from the checkpoint's tick.
        if (_checkpoints.DecalsAt(at) is SavedDecals decals)
        {
            _decals.RestoreDecals(decals);
        }

        _snap = null;

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _renderLog.LogInformation(
            "{Message}",
            string.Create(CultureInfo.InvariantCulture, $"{AdoptedLine} {at}, landed approximately at {owed.Landed}, shown {tick:0.###}"));

        return true;
    }

    /// <summary>The start of the line a played frame writes when it adopts a checkpoint for an approximate seek (B876 review 8 item 2).</summary>
    public const string AdoptedLine = "approximate seek made exact in place from the checkpoint at";

    /// <summary>Whether the moment shown is the approximate one a seek drew ahead of the pass, still owed its exact rebuild.</summary>
    public bool Approximate => _snap is not null;

    /// <summary>
    /// Serves seeks from a background checkpoint pass (D271): its store becomes the seeks' own, and a seek past its progress draws
    /// the approximate rebuild at once and the exact one when the pass reaches it. Null stops following one.
    /// </summary>
    /// <param name="pass">The pass, or null.</param>
    /// <remarks>A seek under way goes on into the new store; an owed exact rebuild waits for a pass serving its demo (`Snap`).</remarks>
    public void Follow(CheckpointPass? pass)
    {
        _pass = pass;

        // **A seek's light ticks cull by what the pass's camera culled by** (D272; B876 review 9, Fable M1): its record, not a
        // rig of the window's own, so they keep the pass's checkpoints whatever order the seeks ask in.
        _lightStep.Camera = pass is null ? null : pass.ShotAt;

        if (pass is not null)
        {
            _checkpoints = pass.Into;
            _checkpointsOf = pass.Serves;
        }
        else
        {
            _checkpoints = new SceneCheckpoints();
            _checkpointsOf = null;
        }
    }

    /// <summary>
    /// **A seek under way begins again over the store now followed** (review 8, 5a): the pass was restarted for a `demo_*`
    /// change, and the seek had restored a checkpoint kept under the old setting, whose light ticks would keep into the new
    /// pass's store. Begun again, it is approximate until the new pass reaches it. Nothing under way, nothing done.
    /// </summary>
    public void RestartSeek()
    {
        if (_rebuild is { } rebuilding)
        {
            DropRebuild();
            BeginRebuild(rebuilding.Timeline, rebuilding.Target, rebuilding.Tick);
        }
    }

    /// <summary>
    /// The exact rebuild an approximate seek is owed, run in this call once the pass has reached its tick (D271); false with
    /// none owed or none due yet. A pass that ended short of it owes nothing more: the approximate frame stands until the next
    /// seek, which poses from what it kept.
    /// </summary>
    private bool Snap(in ViewFrame frame)
    {
        if (_snap is not { } owed || _rebuild is not null || _pass is not { } pass)
        {
            return false;
        }

        if (!ReferenceEquals(frame.Timeline, owed.Timeline) || !ReferenceEquals(pass.Serves, owed.Timeline) || (pass.Ended && !pass.Covers(owed.Target)))
        {
            _snap = null;

            return false;
        }

        // **Playing, nothing is rebuilt here** (B876 review 8 item 2): the frame that crosses a kept checkpoint adopts it in place
        // (`AdoptCrossed`), with no clock held and no frame drawn behind the transport. Paused, the full rebuild below.
        if (!frame.TransportPaused || !pass.Covers(owed.Target))
        {
            return false;
        }

        // Spread over frames as a cold seek's pre-roll is (review 7): in one call it was up to ~265 ticks.
        _snap = null;
        // Paused, as the transport is (review 8, 5c): the seek reads it from this frame (step 2a reviews 6-7).
        _frame = frame;
        BeginRebuild(owed.Timeline, owed.Target, owed.Tick);

        return true;
    }

    /// <summary>Whether the crit-boost loops hold a rebuild's landing for the next heard frame, for a test (B903 review 15).</summary>
    internal bool CritPowerLanding => _bursts.CritPowerLanding;

    /// <inheritdoc cref="BurstEffects.CritPowerReloadsHeard"/>
    internal int CritPowerReloadsHeard => _bursts.CritPowerReloadsHeard;
    /// <summary>The demo <see cref="_checkpoints"/> belong to.</summary>
    private DemoTimeline? _checkpointsOf;

    /// <summary>How many checkpoints the pre-rolls have kept for the open demo, for a test or a measurement.</summary>
    public int Checkpoints => _checkpoints.Count;

    /// <summary>The store the pre-rolls keep into, for a test that compares it with the pass's.</summary>
    internal SceneCheckpoints CheckpointStore => _checkpoints;

    /// <summary>The shot the last light tick culled by, or null: for a test comparing it with the demo camera's playthrough.</summary>
    internal DemoShot? LightShot => _lightStep.Shot;

    /// <summary>
    /// What a seek's light ticks cull by, for a test with no pass: production's is the followed pass's record (`Follow`), a
    /// lookup with no state, which a pure function stands in for faithfully.
    /// </summary>
    internal Func<double, DemoShot?>? DemoShotsAt
    {
        get => _lightStep.Camera;
        set => _lightStep.Camera = value;
    }

    /// <summary>The ticks a pre-roll under way has still to pose, or null with none under way: a test's step to its landing frame.</summary>
    internal int? PreRollLeft => _rebuild is { } rebuilding ? rebuilding.End - rebuilding.Next : null;

    /// <summary>The camera the view would be seen through at a tick, which a pre-roll's window culls by (D271); null draws nothing.</summary>
    /// <remarks>
    /// The main view's frustum over the leaves its PVS walk lists (<see cref="ViewLeaves"/>, the level's since
    /// <see cref="LevelInit"/>; B876), as the draw's collation walks the device's list; every leaf with no map. No sky, water or
    /// monitor view.
    /// </remarks>
    public Func<double, FreeCamera>? CameraAt { get; set; }

    /// <summary>The level's main-view walk a pre-roll's window collates over, or null with no map (B876); a test's seam.</summary>
    internal ViewLeaves? ViewLeaves
    {
        get => _lightStep.Leaves;
        set => _lightStep.Leaves = value;
    }

    /// <summary>
    /// Whether this frame is watched with the demo's own camera (D272), against the pass's <paramref name="demo"/> shot at
    /// <paramref name="tick"/>: the same eyes or the same free camera, so a checkpoint's draw-dependent state is this view's.
    /// </summary>
    /// <remarks>
    /// **The window's camera rig is never asked about another tick** (B876 review 9, Fable H1): it keeps its observer camera
    /// between frames, and a question two seconds ahead made the next frame a jump back, a reload. So the question is the
    /// camera's kind, judged at the shot's own tick (review 10, Fable M1: the frame's followed player against a shot two seconds
    /// away called the demo's camera another whenever the target changed or the recorder died between):
    /// - **in first person**, whose eyes the window's view would look through at that tick (<see cref="FollowedAt"/>, the
    ///   spectator view's stateless choice) — the same eyes are the same camera once the field of view and shape match, which
    ///   the pass is restarted to keep (`ViewerPresenter.RestartCheckpointPassIfTheViewChanged`, L2);
    /// - **otherwise**, the camera itself: a free camera no tick moves, compared at this frame's tick. Never the followed
    ///   entity (review 10, Fable H1): a shot names the spectator view's target in every mode, so on SourceTV every free
    ///   camera named the demo's.
    /// </remarks>
    private bool WatchesWithTheDemosCamera(DemoShot? demo, int tick) =>
        demo is { } shot && _frame.FirstPerson == shot.FirstPerson &&
        (shot.FirstPerson
            ? FollowedAt?.Invoke(tick) == shot.Followed
            : CameraAt?.Invoke(_frame.ShownTick) is { } viewer && shot.Is(viewer));

    /// <summary>Whose eyes the window's first-person view looks through at a tick: the spectator view's choice, which keeps no state.</summary>
    public Func<int, int?>? FollowedAt { get; set; }

    /// <summary>A pre-roll's light tick, shared with the background pass (D271).</summary>
    private readonly LightStep _lightStep;

    /// <summary>
    /// What a rewind owes its entities (B527, D270): every entity's built-up state forgotten and the newest checkpoint at least
    /// <see cref="SceneCheckpoints.PreRollTicks"/> before <paramref name="target"/> put back — or none, from the demo's first tick — then
    /// every tick from there posed from the timeline, one frame a tick — entities only, events walked and not dealt, no HUD,
    /// no demo read — keeping a checkpoint at each checkpoint tick it crosses.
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
    private void BeginRebuild(DemoTimeline timeline, int target, double tick)
    {
        // The frame in flight draws from the entities about to be forgotten and posed again (B581).
        _seekQueue?.Lock();

        if (!ReferenceEquals(_checkpointsOf, timeline))
        {
            // Not the pass's store: a demo it does not serve keeps its own (`Follow`).
            _checkpoints = new SceneCheckpoints();
            _checkpointsOf = timeline;
        }

        // **Past the background pass's progress, approximate now and exact later** (D271, the owner's choice): every entity
        // forgotten and nothing restored, the target's own window posed — what a seek drew before D270 — and the exact rebuild
        // owed for when the pass reaches the target (`Snap`). Nothing of it is kept: its ticks are all the window's.
        bool approximate = _pass is { Ended: false } pass && ReferenceEquals(pass.Serves, timeline) && !pass.Covers(target);
        int first;
        object? sounds = null;

        // The view's bone setups are posed again by the window (review 7 E); the source's go with the feet (`RestoreFeet`).
        _moments.ForgetSetUps();

        // **The HUD hears a whole reach before the target, a frame a tick** (D275, the owner's pick), each tick a frame of the
        // one walk the scene's pre-roll is (D283 group G): its listeners read the host standing on that tick. So the walk
        // starts at or before the HUD's first tick. With no window there is no HUD to hear, and the walk reaches no further.
        int hudReach = HudReachOf(timeline);
        int hudFrom = _window is null ? target : Math.Min(Math.Max(timeline.FirstTick, target - hudReach), target);

        if (approximate)
        {
            _models.Restore(null);
            _moments.Source?.RestoreFeet(null);
            first = Math.Min(Math.Max(timeline.FirstTick, target - SceneCheckpoints.PreRollTicks), hudFrom);
            _snap = (timeline, target, tick, target);
        }
        else
        {
            // **From the newest checkpoint before the HUD's first tick and at least a pre-roll before the target, or from the
            // demo's first tick** (D270, above Valve): every entity forgotten, what has no bound on its memory put back, and
            // every tick from there posed. The checkpoint's draw-dependent state too, kept under the demo's camera (D272): the
            // window forgets it for another camera (`StepRebuild`; B876 review 9, Fable L1), deciding at one tick, the window's.
            int before = Math.Min(target, hudFrom - 1 + SceneCheckpoints.PreRollTicks);
            first = Math.Min(_checkpoints.Restore(before, timeline.FirstTick, _models, _moments.Source, out sounds), target);
            _snap = null;
        }

        // **The decals the playthrough held at the checkpoint, or none from the first tick** (D270, D295): the pre-roll's every
        // tick then places what a played frame there placed. An approximate seek starts its window with none.
        _decals.RestoreDecals(!approximate && first > timeline.FirstTick ? _checkpoints.DecalsAt(first - 1) as SavedDecals : null);

        // So are the tracers' paths, each met on its own tick and its whiz decided there (fix 11); one fired before the
        // pre-roll was decided before it (review 10, Grok).
        _bursts.ForgetTracers(first);

        // From there every HUD element — chat ages, the freeze cam, a loop's edge, a queued notice — reaches the playthrough's
        // state by the landing, with no replay of its own. Its clock lands at its own landing's (`HudClockAt`), taken at the
        // first tick heard.
        int windowFirst = Math.Max(first, target - SceneCheckpoints.PreRollTicks);
        int hudFirst = Math.Min(hudFrom, windowFirst);

        BeginHudPreRoll(timeline, hudFirst);

        _rebuild = new Rebuild(timeline, target, tick, first)
        {
            HudFirst = hudFirst,
            HudReach = hudReach,
            Approximate = approximate,
            Was = (_models.HoldsCorpses, _models.WalksEvents, _moment.EntitiesOnly, _models.SimulatesOnly),
            Deals = PreRollDeals(timeline, first, sounds as SavedDeals),
            Kept = sounds as SavedDeals,
            Restored = !approximate && first > timeline.FirstTick,
        };
        _rebuild.End = EndOf(_rebuild);

        // Held between batches as a skip holds its frames (B708): no corpse made, and only a batch walks events.
        HoldSkip();

        // The engine's way back is a reload and a skip, whose frames are not paused (`CDemoPlayer::IsPlaybackPaused` false while
        // skipping, FUN_1800729f0): each pre-roll frame and the landing read on from the last, never their own tick (B873 review
        // 11, item 8).
        _moments.ShowsSkipFrames = true;

        // Before its window the seek holds the host's frame drawn and its jump (D292): the window's first tick takes it.
        HoldHost(true);

        // No more to pose than a frame's share (a target near the demo's first tick): it lands in this call.
        // One spread over frames waits for the walk between them (`StepSkip`), never in this call.
        if (!SkipsAcrossFrames || (target - first <= RewindTicksPerFrame && !JumpWaits(HeldWindowFirst(timeline, target))))
        {
            FinishSkip();
        }
    }

    /// <summary>Whether the host's jump would wait on the walk to land at <paramref name="tick"/> (D284, D292).</summary>
    private bool JumpWaits(int tick) => (_moments.Source as TimelineMoments)?.JumpWaits(tick) == true;

    /// <summary>
    /// The last tick a seek's window could first ask the host for, before its start is chosen: a pre-roll before the target,
    /// or one past it when the checkpoint restored sits there (`SceneCheckpoints.Restore` returns the tick after it), never
    /// past the target (Sonnet, Gemini, review 2). The walk past it is past the window's first tick either way. With a HUD the
    /// host walks from the HUD's first tick (D283 group G), a reach before the target, so the jump lands there.
    /// </summary>
    private int HeldWindowFirst(DemoTimeline timeline, int target)
    {
        int window = Math.Min(target, Math.Max(timeline.FirstTick, target - SceneCheckpoints.PreRollTicks) + 1);

        return _window is null ? window : Math.Min(window, Math.Max(timeline.FirstTick, target - HudReachOf(timeline)));
    }

    /// <summary>A seek waiting to begin while its jump waits on the walk (D292), or null.</summary>
    private HeldSeek? _heldSeek;

    /// <summary>The pause of the frame <see cref="ShowMomentOver"/> was given: no demo time covered (B541).</summary>
    private bool _framePaused;

    /// <summary>Whether a seek waits to begin while its jump waits on the walk: the frame draws the tick shown last, paused (D292).</summary>
    public bool Holding => _heldSeek is not null;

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
            BeginRebuild(held.Timeline, held.Target, held.Tick);
        }
    }

    /// <summary>A seek held before it begins (D292): the demo, the target, the exact tick asked and the jump it is.</summary>
    private sealed record HeldSeek(DemoTimeline Timeline, int Target, double Tick, int Jumps);

    /// <summary>Holds the host's frame drawn and its jump while a seek is before its window, or gives them back (D292).</summary>
    /// <param name="holds">Whether the host holds.</param>
    /// <param name="frame">Whether the seek is held before it begins and the host drew the frame shown (`TimelineMoments.Drew`).</param>
    private void HoldHost(bool holds, bool frame = false)
    {
        if (_moments.Source is TimelineMoments host)
        {
            host.SeekHolds = holds;
            host.HoldsFrame = frame;
        }
    }

    /// <summary>
    /// The pre-roll's own deck (B876, the lead's call): the checkpoint's put back and its cursor after the checkpoint's tick,
    /// or — from the demo's first tick — a deck that has dealt nothing, whose first tick is the opening's skip as a played
    /// frame's is. Null with no demo open or no catalog.
    /// </summary>
    private SoundPresenter? PreRollDeals(DemoTimeline timeline, int first, SavedDeals? kept)
    {
        if (_sound.Scripts is not { } scripts || !_sound.DemoOpen)
        {
            return null;
        }

        // The window's map and install, which its footsteps' ground trace reads (review 7 I): the frame's, read now, never the
        // last one the client sounds stepped, which after a load is the previous map's (review 8, item 5f).
        SoundPresenter deals = SoundPresenter.DealsOnly(
            scripts, _sound.WorldOf(_frame.Loaded, _frame.Game, _models), timeline, _sound.ExplosionSound, _sound.MedigunMode);

        if (first > timeline.FirstTick)
        {
            deals.RestoreDeck(kept);
            deals.PositionAt(first - 1);
        }

        return deals;
    }

    /// <summary>
    /// The tick after a window's last, asked of the transport now. **A seek made paused is playing to the target, then
    /// pausing** (D270; review 7 C): the target itself is the window's last played frame, and the landing the paused frame
    /// after it. **So is a seek to a fraction** (review 8, 5b): the playthrough's frame before 500.5 is 500's own, and the
    /// landing is the fraction's. The transport alone: only the landing asks the recorded pause (`LandsPaused`; step 2a
    /// review 8). Asked again each step, since a pause or a play pressed while the window is under way is the landing's, and a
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
        bool paused = _models.Paused;
        bool posed = false;

        // A window whose show re-enters `ShowMoment` must not take a posed tick for a new jump; the viewer's does not.
        _posingBatch = true;
        _moment.EntitiesOnly = true;

        // **The window's ticks set bones up as the played frames do** (B876 review 7 A): what the camera draws runs
        // `StandardBlendingRules` — the barrel, a missing sequence's reset, B878's setups. The light ticks set their own.
        _models.SimulatesOnly = false;
        _models.WalksEvents = true;
        _models.Paused = false;
        _moments.PreRolls = true;

        try
        {
            // A session's opening seek waits a frame for the HUD the first overlay builds, so the HUD hears its first tick:
            // heard late, the ticks before would reach it as one frame's (D275).
            if (ticks != int.MaxValue && _window is not null && _vguiHud is null && rebuild.Frames < 2 &&
                rebuild.Next <= rebuild.HudFirst && rebuild.HudFirst < rebuild.WindowFirst)
            {
                posed = true;

                return;
            }

            long hudSpent = 0;

            for (; rebuild.Next < end; rebuild.Next++)
            {
                // **The pre-roll's first tick reads on from where its state stands, as the pass's did** (review 7 D): from the
                // restored checkpoint's tick, or — every entity forgotten, nothing restored — as a jump; the tick shown before
                // the seek is no frame of this one. **Each tick is its own frame of the playthrough**, light or window, though
                // a batch is posed inside one host frame: it reads on from the tick before.
                if (rebuild.Next == rebuild.First)
                {
                    if (rebuild.Restored)
                    {
                        _moments.ReadOnFrom(rebuild.First - 1);
                    }
                    else
                    {
                        _moments.Jump();
                    }
                }

                _moments.NextPreRollFrame();

                // **Light before the target's own window** (D271): only what a checkpoint keeps is advanced, through the light
                // step's fixed view, and only such a tick keeps one — so a seek's and the background pass's checkpoints are
                // the same state. The window's ticks rebuild everything that forgets its past, under the watcher's view.
                if (rebuild.Next < rebuild.Target - SceneCheckpoints.PreRollTicks)
                {
                    SoundPresenter? viewDeals = _lightStep.Camera is null ? null : ViewDealsOf(rebuild);
                    bool hears = rebuild.Next >= rebuild.HudFirst;

                    // **From the HUD's first tick the host walks** (D283 group G): the seek's hold ends there rather than at the
                    // window (D292), so the jump lands on the HUD's first tick and each light tick after it is a frame the
                    // host plays, as the window's are.
                    if (hears)
                    {
                        _moments.PlaysThrough = true;
                        HoldHost(false);
                    }

                    _lightStep.Step(rebuild.Next, rebuild.Deals, viewDeals);

                    // An approximate seek's state is not the playthrough's, so it keeps none (D271); nor does a tick the host
                    // played, which the background pass's light step poses from the timeline.
                    if (!rebuild.Approximate && !hears)
                    {
                        _checkpoints.Keep(
                            rebuild.Next, _models, _moments.Source, LightStep.SaveDecks(rebuild.Deals, viewDeals), drawn: _lightStep.Shot is not null, decals: _decals.SaveDecals);
                    }

                    // The HUD hears the tick on the host standing on it (D275, D283 group G), unpainted: no window to build a
                    // HUD, none to hear.
                    if (hears)
                    {
                        long hudBegan = Stopwatch.GetTimestamp();

                        HearHud(rebuild.Timeline, rebuild.Next, window: false);
                        hudSpent += Stopwatch.GetTimestamp() - hudBegan;
                    }

                    continue;
                }

                if (rebuild.Next == Math.Max(rebuild.First, rebuild.Target - SceneCheckpoints.PreRollTicks))
                {
                    // **Watched with another camera, the window rebuilds what only a bone setup writes with that camera** (D272):
                    // what the checkpoint and the light ticks drew under the demo's camera is not this view's. Decided at one
                    // tick, the last the demo's camera drew before the window (B876 review 9, Fable L1, L3).
                    bool demoCamera = WatchesWithTheDemosCamera(_lightStep.Camera?.Invoke(rebuild.Next - 1), rebuild.Next - 1);

                    if (!demoCamera)
                    {
                        _models.ForgetDrawn();
                    }

                    // **And deals on from the deck of the camera watching** (B876 fix 8c item 2): the demo camera's, its view's
                    // sounds before the window included, or the camera-free one, which the window adds its own view's to.
                    rebuild.Deals = demoCamera ? ViewDealsOf(rebuild) ?? rebuild.Deals : rebuild.Deals;
                    rebuild.ViewDeals = null;
                }

                // **The window's ticks are the playthrough's frames, vision flags included** (D270, B876): each renders its
                // `OnRenderStart` one a tick, so the landing's held flags, and the HUD's events below, are what playing
                // through computed.
                _moments.PreRolls = false;

                // A played frame of the playthrough, even for a seek made paused (review 7 C): the landing stays paused. The
                // whole tick is, its show and everything read after it: the camera, the bullets (Sonnet, Fable, B944
                // reviews 4-5): read paused, each held the host at its last received where the playthrough interpolated. Held
                // to the landing, frames between batches included: such a frame draws the window tick posed last, so its camera
                // asked paused would compute that tick's view a second time and step the observer camera, which the playthrough
                // never did (Fable, B944 review 6). Given back by `LandRebuild` and `DropRebuild`.
                _moments.PlaysThrough = true;
                HoldHost(false);
                ShowOnly(rebuild.Next);

                // Where the tick drew each player, for the effects the landing steps again over these ticks.
                _bursts.KeepDrawn(
                    rebuild.Timeline, rebuild.Next, _moments.Players, _moments.Source?.DormantPlayersAt(rebuild.Next) ?? [], playing: true);

                // **Culled by the camera the view would have at this tick** (D271, the lead's design): B878's bone setups and
                // `r_lightaverage` remember what was drawn, each for less than the window, so the window poses what playing
                // through it with the same camera would have drawn. With no camera to ask (a test, a probe), nothing is drawn.
                FreeCamera? watching = CameraAt?.Invoke(rebuild.Next);

                if (watching is { } camera)
                {
                    // Over the leaves that camera's main view lists, as the draw collates (B876); every leaf with no map.
                    _moments.PoseNow(camera.Frustum(), ViewLeaves?.From(camera) ?? default, eye: camera.Origin);
                }
                else
                {
                    _moments.PoseNow(ViewFrustum.Nothing);
                }

                // Walked, so each entity's place in its events moves as playing moves it; dealt silently, never played, because
                // they fired before the target (B876).
                _firedEvents.Clear();
                _models.TakeFiredEvents(_firedEvents);
                rebuild.Deals?.EmitAnimationSounds(rebuild.Next, _firedEvents, _moments.Source);

                // The decals the played frame places, on the hitboxes just posed under the camera, and the landings its decal
                // step hears — the same step, nothing uploaded (D270, D295).
                IReadOnlyList<SceneSound> placed = _decals.Advance(DecalFrameAt(rebuild.Next));

                if (rebuild.Deals is { } landings)
                {
                    foreach (SceneSound landed in placed)
                    {
                        landings.Emit(landed);
                    }

                    // And its tracers' whizzes under that camera, through the pre-roll deck's wait, which the landing hands to
                    // the played frames (B876 fix 11): the played frame's own walk, offering nothing.
                    if (watching is { } ears)
                    {
                        foreach (SceneSound whiz in _bursts.WhizzesAt(
                                     LightBurstFrame(_frame.Timeline, _frame.Loaded, _frame.Game, rebuild.Next, ears, _moments.Source, _sound.Scripts), landings.Whizzes))
                        {
                            landings.Emit(whiz);
                        }
                    }
                }

                // The HUD hears the tick's events as the played frame's would, and its script sounds are dealt, not played (B876).
                HearHud(rebuild.Timeline, rebuild.Next, window: true);

                TimelineMoments? rebuilt = _moments.Source as TimelineMoments;
                rebuild.Deals?.DealOnly(rebuild.Next, HostReads.Of(rebuilt?.DrawnHost(rebuild.Next)));
            }

            rebuild.HudSpent = (rebuild.HudSpent.Total + hudSpent, Math.Max(rebuild.HudSpent.Worst, hudSpent));
            posed = true;
        }
        finally
        {
            _firedEvents.Clear();
            _posingBatch = false;
            _moment.EntitiesOnly = rebuild.Was.EntitiesOnly;
            _models.SimulatesOnly = rebuild.Was.SimulatesOnly;
            _models.WalksEvents = false;
            _models.Paused = paused;
            _moments.PreRolls = false;
            rebuild.PosingTicks += Stopwatch.GetTimestamp() - began;

            // A batch that failed leaves no rewind behind holding the corpses and the event walk; last, so nothing above undoes it.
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

        // The landing is the paused frame after the playthrough's last, so it reads paused; one with no window takes the jump.
        _moments.PlaysThrough = false;
        HoldHost(false);
        _models.HoldsCorpses = rebuild.Was.Corpses;
        _models.WalksEvents = rebuild.Was.Walks;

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
                $"{HudPreRollLine} {rebuild.WindowFirst - rebuild.HudFirst} ticks before the window of {rebuild.Target} in {rebuild.HudSpent.Total * 1000d / Stopwatch.Frequency:0.0} ms, at most {rebuild.HudSpent.Worst * 1000d / Stopwatch.Frequency:0.0} ms a frame"));

        // **The deck is the pre-roll's** (B876): the frame's update lands it, dealing the target's own frame silently.
        if (rebuild.Deals is { } deals)
        {
            _sound.AdoptDeck(deals, rebuild.End - 1);

            // Its frame's emitted sounds are dealt, not started: a loop's start there would be lost (B903 review 14).
            _bursts.LandCritPower();

            // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
            _audioLog.LogInformation("{Message}", string.Create(CultureInfo.InvariantCulture, $"wave deck: a seek to {rebuild.Target} lands with its pre-roll's deck, dealt from {rebuild.First}"));
        }

        // **The landing is the playthrough's frame at the target** (D270; review 7 G), whichever way the seek went: its own
        // frame reading on from the window's last tick, or — paused — the paused frame after it, reading its own tick. It was
        // TF2's way back for a rewind (D246, a jump from the file's start), which no playthrough frame is.
        // **Paused as the transport and the demo are when it lands**, however long ago the seek began or held, and left so for
        // the landing frame's pose, which follows (Fable, step 2a reviews 6-7).
        _moments.ShowsSkipFrames = false;
        _moments.NextPreRollFrame();
        _models.Paused = LandsPaused(rebuild.Timeline, rebuild.Tick);
        ShowOnly(rebuild.Tick);
    }

    /// <summary>
    /// Whether a seek to <paramref name="tick"/> lands on a paused frame, asked of this frame when it lands (the landing's
    /// pose): the transport paused, or the demo's own recorded pause at the tick, whose frames cover no demo time. Not the
    /// frame's no-demo-time flag, nor the client's running clock, which a held seek also stops (D292; Fable, step 2a review
    /// 5; every seat, reviews 6-8). The window's end asks the transport alone (review 8).
    /// </summary>
    private bool LandsPaused(DemoTimeline timeline, double tick) => _frame.TransportPaused || timeline.ServerPausedAt(tick);

    /// <summary>Forgets a rewind's pre-roll unlanded: what it posed stays, and whoever drops it rebuilds or shows what it needs.</summary>
    private void DropRebuild()
    {
        // An owed exact rebuild belongs to the seek dropped with it: a demo switch owes the next demo nothing (review 8, 5d).
        _snap = null;

        // So does the HUD clock its landing would have read (B876 review 10, Fable L4): kept, the next frame — another demo's,
        // at another tick — would shift the HUD's clock by the distance between the two.
        _hudLanding = null;
        _moments.PlaysThrough = false;
        _heldSeek = null;
        HoldHost(false);

        if (_rebuild is not { } rebuild)
        {
            return;
        }

        _rebuild = null;
        _models.HoldsCorpses = rebuild.Was.Corpses;
        _models.WalksEvents = rebuild.Was.Walks;
        _moments.ShowsSkipFrames = false;
    }

    /// <summary>The start of the line a rewind's entity rebuild writes, with how many ticks it posed and how long it took.</summary>
    public const string RewindRebuiltLine = "rewind rebuilt entities from";

    /// <summary>The start of the line a seek's landing writes with its HUD's ticks before the window (D275).</summary>
    public const string HudPreRollLine = "hud pre-roll: heard";
}
