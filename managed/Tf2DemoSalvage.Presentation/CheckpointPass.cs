using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// **The background checkpoint pass** (D271, above Valve): after a demo and its map load, a thread of its own walks the light
/// step (<see cref="LightStep"/>) from the demo's first tick to its last and keeps a checkpoint every
/// <see cref="SceneCheckpoints.SpacingTicks"/>, so a seek behind it restores one and poses at most two windows.
/// </summary>
/// <remarks>
/// **It shares nothing writable with the frame but the recording's own caches.** Its pipeline is its own — a reader of the
/// window's <see cref="DemoTimeline"/> (<see cref="DemoTimeline.NewReader"/>, D294), and a model set, moment and presenter
/// over it — because a timeline's reader keeps its sample and its frame start between calls, and the frame's are those of
/// the one the window draws. It is wired by the same methods as the window's (<see cref="Posing"/>), so a checkpoint it keeps
/// is the one a seek's light ticks keep. It used to decode the whole demo a second time for that (B876; 72 s and 1.3-2 GB
/// on f12), which D293 and D294 retired. What it does share is read-only after a load (the recording's tracks, the map's
/// model frames, the install's tables) or locked where it is lazy (the tracks' listings and frame targets, `WeaponModels`),
/// and the one store both write: <see cref="SceneCheckpoints"/>, under its own lock.
///
/// **Cancelled, never waited for**: a demo switch, a map change or a close cancels it, and it stops at its next tick; the
/// window thread never blocks on it.
/// </remarks>
public sealed class CheckpointPass : IDisposable
{
    private readonly CancellationTokenSource _cancel;
    /// <summary>Taken at the start, so a pass that starts after <see cref="Dispose"/> reads a cancelled token, not a disposed source.</summary>
    private readonly CancellationToken _token;
    private readonly Func<CancellationToken, Posing?> _open;
    private readonly ILogger _log;
    private int _reached = int.MinValue;

    /// <summary>Starts a pass.</summary>
    /// <param name="serves">The window's timeline the checkpoints are for.</param>
    /// <param name="open">Builds the pass's own pipeline on its thread; null when there is nothing to pose.</param>
    /// <param name="log">Where its one line goes.</param>
    /// <param name="cancel">Cancelled on shutdown, beside the pass's own.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public CheckpointPass(DemoTimeline serves, Func<CancellationToken, Posing?> open, ILogger log, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(serves);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(log);

        Serves = serves;
        _open = open;
        _log = log;
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        _token = _cancel.Token;

        // A thread of its own (long-running), at below-normal priority: a minute of posing on the pool would starve the
        // particle and bone workers the frame forks onto (`FramePresenter.Workers`). A failure stays in the task, observed and
        // logged by the continuation; the frame never waits on it, and seeks pose from what it kept, as before it existed.
        Completion = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Completion.ContinueWith(
            ended => _log.LogError(ended.Exception, "{Message}", $"{PassLine} failed at tick {Reached}; seeks pose from what it kept"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }

    /// <summary>The pass, held so its outcome is observed: a test or a probe awaits it.</summary>
    public Task Completion { get; }

    /// <summary>The window's timeline these checkpoints are for.</summary>
    public DemoTimeline Serves { get; }

    /// <summary>
    /// The pass's store, which the window's seeks restore from and keep into while it serves them (`FramePresenter.Follow`).
    /// **Its own, never one an earlier pass wrote**: a cancelled pass may keep once more before it stops, into a store nobody
    /// reads any more.
    /// </summary>
    public SceneCheckpoints Into { get; } = new();

    /// <summary>The last tick the pass has posed and kept from, or <see cref="int.MinValue"/> before its first.</summary>
    /// <remarks>Written after the tick's checkpoint, so a reader that sees a tick here finds its checkpoint in the store.</remarks>
    public int Reached => Volatile.Read(ref _reached);

    /// <summary>Whether the pass has ended: reached the last tick, been cancelled, or failed.</summary>
    public bool Ended => Completion.IsCompleted;

    /// <summary>What ended the pass early, or null.</summary>
    public Exception? Failed => Completion.Exception?.InnerException;

    /// <summary>The demo camera's shot at each tick the pass posed, from its first; null with no camera (D272).</summary>
    private DemoShot?[]? _shots;

    private int _firstTick;

    /// <summary>
    /// **The shot the pass's own camera culled a tick by** (B876 review 9, Fable M1): a seek's light ticks between a checkpoint
    /// and their window cull by this, so they draw what the pass drew there whatever order the seeks come in. The window had a
    /// rig of its own, asked at the seek's target and then from the checkpoint on — a jump back of more than a second, which
    /// `SpectatorView.Eye` takes as a reload — so a death cam crossing a checkpoint aimed otherwise than the pass's, played
    /// once a tick from the first. Its memory is one shot a tick, a `FreeCamera` each (*interpolated*, about 5 MB on z1800 in
    /// RISKS B876; not measured).
    /// </summary>
    /// <param name="tick">The tick; its fraction is ignored, as a light tick has none.</param>
    /// <returns>The shot, or null: no camera, a tick the pass has not reached, or one outside the demo.</returns>
    public DemoShot? ShotAt(double tick)
    {
        int whole = (int)Math.Floor(tick);

        // `Reached` first: the shot is written before it, so a tick read as reached has its shot.
        return whole <= Reached && _shots is { } shots && whole - _firstTick is int at && at >= 0 && at < shots.Length ? shots[at] : null;
    }

    /// <summary>Whether a seek to <paramref name="target"/> finds its checkpoint now: the pass has posed past where a restore for it reads.</summary>
    /// <param name="target">The seek's tick.</param>
    /// <returns>True once every checkpoint a restore for it could use is kept.</returns>
    public bool Covers(int target) => Reached >= target - SceneCheckpoints.PreRollTicks;

    /// <summary>Waits for the pass to end, for a test or a probe; never the window's.</summary>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>Whether it ended.</returns>
    public bool Join(TimeSpan timeout) => ((IAsyncResult)Completion).AsyncWaitHandle.WaitOne(timeout);

    /// <summary>Cancels the pass; it stops at its next tick.</summary>
    public void Cancel() => _cancel.Cancel();

    /// <inheritdoc/>
    /// <remarks>The pass read its token before its first tick, and a cancelled token answers after its source is disposed.</remarks>
    public void Dispose()
    {
        _cancel.Cancel();
        _cancel.Dispose();
    }

    private void Run()
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        Thread.CurrentThread.Name ??= PassLine;

        Stopwatch taken = Stopwatch.StartNew();
        CancellationToken token = _token;
        int kept = 0;

        try
        {
            if (_open(token) is not { } posing)
            {
                return;
            }

            DemoTimeline timeline = posing.Timeline;
            double opened = taken.Elapsed.TotalSeconds;

            DemoShot?[]? shots = posing.Camera is null ? null : new DemoShot?[Math.Max(0, timeline.LastTick - timeline.FirstTick + 1)];

            _firstTick = timeline.FirstTick;
            _shots = shots;

            for (int tick = timeline.FirstTick; tick <= timeline.LastTick && !token.IsCancellationRequested; tick++)
            {
                posing.Step.Step(tick, posing.Deals, posing.ViewDeals);

                // Before the tick is published, as its checkpoint is (`Reached`).
                shots?[tick - timeline.FirstTick] = posing.Step.Shot;
                kept += Into.Keep(
                    tick, posing.Models, posing.Moments.Source, LightStep.SaveDecks(posing.Deals, posing.ViewDeals), drawn: shots is not null, decals: posing.Decals)
                    ? 1
                    : 0;
                Volatile.Write(ref _reached, tick);
            }

            // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
            _log.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{PassLine} to tick {Reached} of {timeline.LastTick}{(token.IsCancellationRequested ? " (cancelled)" : string.Empty)}: " +
                    $"{kept} checkpoints kept in {taken.Elapsed.TotalSeconds:F1} s, {opened:F1} s of it opening its pipeline"));
        }
        catch (OperationCanceledException cancelled) when (token.IsCancellationRequested)
        {
            // A cancel thrown from a wait: opening the pipeline, or inside a tick (the corpse record's).
            _log.LogInformation(cancelled, "{Message}", $"{PassLine} cancelled at tick {Reached}");
        }
    }

    /// <summary>The start of the line the pass writes when it ends.</summary>
    public const string PassLine = "checkpoint pass";
}

/// <summary>A posing pipeline of the pass's own, wired as the window's is (D271).</summary>
/// <param name="Timeline">Its timeline.</param>
/// <param name="Models">Its models.</param>
/// <param name="Moment">Its moment.</param>
/// <param name="Moments">Its presenter.</param>
public sealed record Posing(DemoTimeline Timeline, EntityModelSet Models, MomentScene Moment, MomentPresenter Moments)
{
    /// <summary>Its light step.</summary>
    internal LightStep Step { get; } = new(Moments, Moment, Models);

    /// <summary>Deals what each tick's played frame deals, silently, into the deck each checkpoint keeps (B876); null keeps none.</summary>
    public SoundPresenter? Deals { get; init; }

    /// <summary>
    /// The demo camera's deck beside <see cref="Deals"/> (D272; B876 fix 8c item 2): the same deals plus the view's, kept in
    /// each checkpoint for a seek watched with that camera; null keeps none. Its own presenter, never <see cref="Deals"/>.
    /// </summary>
    public SoundPresenter? ViewDeals { get; init; }

    /// <summary>
    /// The decal step at a tick, as the demo's camera posed it (`DecalEffects.Advance` of the pass's own, D270): its decals
    /// placed, and its client bullets' landing sounds dealt; null places and hears none.
    /// </summary>
    public Func<int, IReadOnlyList<SceneSound>>? Landings
    {
        get => Step.Landings;
        init => Step.Landings = value;
    }

    /// <summary>Copies the decals <see cref="Landings"/> placed, for each checkpoint (`DecalEffects.SaveDecals`, D270); null keeps none.</summary>
    public Func<object?>? Decals { get; init; }

    /// <summary>
    /// What the walk read and made through a tick, for its decks (D283; `DemoPlayback.WalkedThrough`): the pass's moments have
    /// no host of their own. Null hears nothing a host reads.
    /// </summary>
    public Func<int, HostReads?>? Heard
    {
        get => Step.Heard;
        init => Step.Heard = value;
    }

    /// <summary>The whizzes the demo's camera hears at a tick (`BurstEffects.WhizzesAt` of the pass's own, B876 fix 11); null hears none.</summary>
    public Func<int, FreeCamera, TracerWhizGate, IReadOnlyList<SceneSound>>? Whizzes
    {
        get => Step.Whizzes;
        init => Step.Whizzes = value;
    }

    /// <summary>
    /// The demo's own camera, which the pass culls, sets bones up and deals by (D272); a `DemoCamera` of the pass's own, never
    /// the window's, asked once a tick in order. Null draws nothing, and the checkpoints then hold no draw-dependent state.
    /// </summary>
    public Func<double, DemoShot>? Camera
    {
        get;
        init
        {
            field = value;
            Step.Camera = value is null ? null : tick => value(tick);
        }
    }

    /// <summary>The level's main-view walk the camera collates over, or null for every leaf.</summary>
    public ViewLeaves? Leaves
    {
        get => Step.Leaves;
        init => Step.Leaves = value;
    }
}
