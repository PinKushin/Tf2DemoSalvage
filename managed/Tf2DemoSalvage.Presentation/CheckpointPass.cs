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
/// **It shares nothing writable with the frame.** Its pipeline is its own — the demo walked into checkpoints
/// (<see cref="TimelineWindows"/>) and posed one window of it at a time, and a model set, moment and presenter over each —
/// because a timeline keeps its sample, its frame start and the players' feet between calls, and the frame's are those of the
/// one the window draws. **One window, never a second whole timeline** (B876: a whole second timeline was +7.2 GB of heap on
/// z1800): each window starts one tick after a checkpoint the pass kept, and the pass restores it there as a seek restores
/// one (D270). It is wired by the same methods as the window's (<see cref="Posing"/>), so a checkpoint it keeps is the one a
/// seek's light ticks keep.
/// What it does share is read-only after a load (the map's model frames, the install's tables) or locked where it is lazy
/// (`WeaponModels`), and the one store both write: <see cref="SceneCheckpoints"/>, under its own lock.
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

            double opened = taken.Elapsed.TotalSeconds;
            int first = Serves.FirstTick;
            int last = Serves.LastTick;
            int tick = first;
            long windowing = 0;
            int built = 0;
            List<(int From, int Through)> spans = posing.Walk is { } walk ? Spans(walk.Ticks, first, last) : [(first, last)];

            foreach ((int from, int through) in spans)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (posing.Walk is { } windows && posing.Bind is { } bind)
                {
                    long began = Stopwatch.GetTimestamp();
                    DemoTimeline window = windows.Window(from, through, token);

                    windowing += Stopwatch.GetTimestamp() - began;
                    built++;

                    // **One window at a time, never a second whole timeline** (B876, D271): the span's window bound in place
                    // of the last, and the pass's own checkpoint at the span's start put back, as a seek restores one (D270).
                    bind(window);

                    if (from > first && Into.Restore(from - 1 + SceneCheckpoints.PreRollTicks, first, posing.Models, posing.Moments.Source) != from)
                    {
                        throw new InvalidOperationException(
                            string.Create(CultureInfo.InvariantCulture, $"{PassLine}: no checkpoint of its own at {from - 1} to resume the window from {from}"));
                    }
                }

                for (; tick <= through && !token.IsCancellationRequested; tick++)
                {
                    posing.Step.Step(tick);
                    kept += Into.Keep(tick, posing.Models, posing.Moments.Source) ? 1 : 0;
                    Volatile.Write(ref _reached, tick);
                }
            }

            // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
            _log.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{PassLine} to tick {Reached} of {last}{(token.IsCancellationRequested ? " (cancelled)" : string.Empty)}: " +
                    $"{kept} checkpoints kept in {taken.Elapsed.TotalSeconds:F1} s, {opened:F1} s of it opening, " +
                    $"{built} windows built in {Stopwatch.GetElapsedTime(0, windowing).TotalSeconds:F1} s"));
        }
        catch (OperationCanceledException cancelled) when (token.IsCancellationRequested)
        {
            _log.LogInformation(cancelled, "{Message}", $"{PassLine} cancelled while opening");
        }
    }

    /// <summary>The start of the line the pass writes when it ends.</summary>
    public const string PassLine = "checkpoint pass";

    /// <summary>The spacing of the walk a pass's windows are cut from: eight checkpoints, about 16 s at 66 ticks a second.</summary>
    public const int WindowTicks = 8 * SceneCheckpoints.SpacingTicks;

    /// <summary>
    /// The spans a pass poses one window each: from the first tick to the last, cut at the checkpoint tick at or after each
    /// tick the walk kept one at, so each window starts one tick after a checkpoint the pass has kept and decodes forward from
    /// the walk's checkpoint just before it.
    /// </summary>
    /// <param name="walked">The walk's checkpoint ticks, rising.</param>
    /// <param name="first">The demo's first tick.</param>
    /// <param name="last">The demo's last tick.</param>
    /// <returns>The spans, in order, covering every tick once.</returns>
    internal static List<(int From, int Through)> Spans(IReadOnlyList<int> walked, int first, int last)
    {
        ArgumentNullException.ThrowIfNull(walked);

        List<(int, int)> spans = [];
        int from = first;

        foreach (int at in walked)
        {
            if (at < from)
            {
                continue;
            }

            int cut = (int)Math.Ceiling(at / (double)SceneCheckpoints.SpacingTicks) * SceneCheckpoints.SpacingTicks;

            if (cut >= from && cut < last)
            {
                spans.Add((from, cut));
                from = cut + 1;
            }
        }

        spans.Add((from, last));

        return spans;
    }
}

/// <summary>A posing pipeline of the pass's own, wired as the window's is (D271).</summary>
/// <param name="Timeline">Its timeline; with <see cref="Walk"/>, the recording it serves, never sampled.</param>
/// <param name="Models">Its models.</param>
/// <param name="Moment">Its moment.</param>
/// <param name="Moments">Its presenter.</param>
public sealed record Posing(DemoTimeline Timeline, EntityModelSet Models, MomentScene Moment, MomentPresenter Moments)
{
    /// <summary>Its light step.</summary>
    internal LightStep Step { get; } = new(Moments, Moment, Models);

    /// <summary>The walk whose windows the pass poses one at a time (B876); null poses <see cref="Timeline"/> whole.</summary>
    public TimelineWindows? Walk { get; init; }

    /// <summary>Binds the pipeline to a window of <see cref="Walk"/>, as the window binds its demo (`DemoSystems.Bind`).</summary>
    public Action<DemoTimeline>? Bind { get; init; }
}
