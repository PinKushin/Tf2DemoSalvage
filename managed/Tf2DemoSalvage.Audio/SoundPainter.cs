using System;
using System.Diagnostics;
using System.Threading;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Audio;

/// <summary>The watcher's settings of the paint (D304).</summary>
/// <param name="MixAhead">`snd_mixahead`: how far ahead of the speaker it is, in seconds.</param>
/// <param name="Apart">`snd_mix_async`: whether it has a thread of its own.</param>
public readonly record struct SoundPainting(float MixAhead, bool Apart)
{
    /// <summary>TF2's own: 0.1 s, in the frame. The viewer asks for the thread (`ViewerSettings.MixAsync`).</summary>
    public static SoundPainting Default { get; } = new(EngineConVars.ByName("snd_mixahead").Number, Apart: false);
}

/// <summary>The thread `snd_mix_async` gives the paint (<c>I:0x1800320f0</c>), so that a frame however long leaves no gap in the sound.</summary>
/// <remarks>
/// <code>
/// 0x180031c33  S_Update_Guts( ahead ): snd_mix_async 0 joins the thread, if there is one, and paints; else starts it, if there is none, and returns
/// 0x1800320f9  the first turn is 0.033 s ahead besides snd_mixahead, each later one as long as the turn before it took (0x1800321a9)
/// 0x18003216b  a turn is 33 ms: it sleeps what its paint left of them
/// 0x180031e30  every paint under the mutex 0x1804a4850
/// </code>
/// </remarks>
internal sealed class SoundPainter
{
    /// <summary>A turn, in milliseconds.</summary>
    private const int Turn = 33;

    private readonly Action<float> _paint;
    private readonly ILogger _log;

    /// <summary>What its sleep waits on, and what guards <see cref="_ended"/>: a sleep that <see cref="End"/> cuts short.</summary>
    private readonly object _sleep = new();

    private bool _ended;
    private double _longest;

    /// <summary>Starts it.</summary>
    /// <param name="paint">Paints, so many seconds ahead besides `snd_mixahead`.</param>
    /// <param name="log">Where a paint that fails is reported.</param>
    public SoundPainter(Action<float> paint, ILogger log)
    {
        _paint = paint;
        _log = log;

        // Above the others, as nothing hears a frame that is late and everyone a paint that is.
        new Thread(Run) { Name = "sound paint", IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>The longest turn since this was last asked, in milliseconds.</summary>
    /// <returns>The time from the end of one turn to the end of the next.</returns>
    public double LongestTurn() => Interlocked.Exchange(ref _longest, 0d);

    /// <summary>Asks it to end, and does not wait: whoever asks can hold the mutex its paint is waiting for.</summary>
    /// <remarks>So a last paint can come after this, which the output refuses.</remarks>
    public void End()
    {
        lock (_sleep)
        {
            _ended = true;
            Monitor.Pulse(_sleep);
        }
    }

    private void Run()
    {
        float ahead = Turn / 1000f;
        long last = Stopwatch.GetTimestamp();
        int failed = 0;

        while (true)
        {
            long began = Stopwatch.GetTimestamp();

            try
            {
                _paint(ahead);

                if (failed > 1)
                {
                    _log.LogWarning("{Message}", $"sound: it paints again, after {failed} that failed");
                }

                failed = 0;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                // Unhandled here it would end the viewer, which only a lack of memory is meant to. The next turn tries again, thirty times a second: the
                // first is said, and how many there were once one succeeds.
                if (failed++ == 0)
                {
                    _log.LogError(failure, "{Message}", "sound: a paint failed; it is tried again");
                }
            }

            lock (_sleep)
            {
                int left = Turn - (int)Stopwatch.GetElapsedTime(began).TotalMilliseconds;

                if (!_ended && left > 0)
                {
                    Monitor.Wait(_sleep, left);
                }

                if (_ended)
                {
                    return;
                }
            }

            long now = Stopwatch.GetTimestamp();
            TimeSpan took = Stopwatch.GetElapsedTime(last, now);
            last = now;
            ahead = (float)took.TotalSeconds;
            Interlocked.Exchange(ref _longest, Math.Max(_longest, took.TotalMilliseconds));
        }
    }
}
