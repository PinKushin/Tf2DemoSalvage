using System;
using System.Threading;

using Microsoft.Extensions.Logging;

namespace Tf2DemoSalvage.Audio;

/// <summary>The machine's sound output: one queue of finished stereo blocks, on whatever device is there (D304).</summary>
/// <remarks>
/// The engine's XAudio2 device is the same: blocks of <see cref="SoundPaint.BufferSamples"/> queued, at most
/// <see cref="SoundPaint.MostQueued"/>, and silence when it is played dry until another arrives.
///
/// **It follows the machine's default output** (B1057): headphones pulled out, or another output chosen. A timer of its own looks once a
/// second (<see cref="Watch"/>) and moves the device, which can take as long as opening one, so no paint waits for it and it never holds
/// <see cref="AudioOutput.Mutex"/>. While no device answers, blocks are taken and played by the clock, unheard: a device that is gone has
/// played all it was handed, so the paint would otherwise run ahead and every sound end early.
/// </remarks>
internal sealed class SpeakerStream : IDisposable
{
    /// <summary>How long between two looks at the device.</summary>
    private const int LookEvery = 1000;

    private readonly ISpeakerDevice _device;
    private readonly ILogger _log;
    private readonly TimeProvider _clock;

    /// <summary>Held by a look, and by the close, which must not take the library away from under one.</summary>
    private readonly Lock _watching = new();

    private Timer? _timer;
    private bool _disposed;

    /// <summary>The default output's name when the device was last put on it, or null before the first look.</summary>
    private string? _default;

    /// <summary>Whether the last move was refused, which is said once.</summary>
    private bool _refused;

    /// <summary>Whether a look is moving the device now. Then nobody asks whether it is connected: the answer would wait for the move.</summary>
    private volatile bool _moving;

    /// <summary>Set by a look, taken by the next block: there is a device, perhaps another.</summary>
    private volatile bool _found;

    /// <summary>Whether the device is gone, as the paint found.</summary>
    private volatile bool _lost;

    /// <summary>When it was lost, or last cleared since.</summary>
    private long _lostAt;

    /// <summary>The blocks taken since <see cref="_lostAt"/>.</summary>
    private long _taken;

    /// <summary>Plays through a device. Nothing looks after it until <see cref="Watch"/> is called.</summary>
    /// <param name="device">The device, which this closes.</param>
    /// <param name="log">Where a device lost and found is reported.</param>
    /// <param name="clock">What blocks are played by while there is no device.</param>
    internal SpeakerStream(ISpeakerDevice device, ILogger log, TimeProvider clock)
    {
        _device = device;
        _log = log;
        _clock = clock;
    }

    /// <summary>Opens the default output, or answers null when there is none.</summary>
    /// <param name="log">Where what the device refuses is reported.</param>
    /// <returns>The stream, or null when no device could be opened.</returns>
    public static SpeakerStream? TryCreate(ILogger log)
    {
        OpenAlSpeaker? device = OpenAlSpeaker.TryOpen(log);

        try
        {
            if (device is null)
            {
                return null;
            }

            SpeakerStream stream = new(device, log, TimeProvider.System);

            // The stream's to close from here on.
            device = null;
            stream.LookAfterIt();
            return stream;
        }
        finally
        {
            device?.Dispose();
        }
    }

    /// <summary>Starts looking at the device, once a second.</summary>
    /// <remarks>
    /// ponytail: a library that cannot move its device leaves it where it was opened. The one that ships can (OpenAL Soft 1.23.1); for
    /// another, this would open a new one and take its place.
    /// </remarks>
    private void LookAfterIt()
    {
        if (_device.CanReopen)
        {
            _timer = new Timer(static of => ((SpeakerStream)of!).Look(), this, LookEvery, Timeout.Infinite);
        }
    }

    /// <summary>One turn of the timer's: a look, and the next one after it however long it took.</summary>
    private void Look()
    {
        Watch();

        lock (_watching)
        {
            if (!_disposed)
            {
                _ = _timer?.Change(LookEvery, Timeout.Infinite);
            }
        }
    }

    /// <summary>Moves the device to the machine's default output where it is gone or another is the default now.</summary>
    /// <remarks>
    /// By the default's name now against its name then, never against the device's own, which a driver may write another way and so
    /// have it moved every second.
    /// </remarks>
    internal void Watch()
    {
        lock (_watching)
        {
            if (_disposed)
            {
                return;
            }

            string now = _device.DefaultName();
            bool connected = _device.Connected;
            _default ??= now;

            if (connected && (now.Length == 0 || string.Equals(now, _default, StringComparison.Ordinal)))
            {
                // The paint took a move for a loss, or it came back by itself.
                _found |= _lost;
                _refused = false;
                return;
            }

            // Nothing to move to: the machine has no output at all.
            if (now.Length == 0)
            {
                return;
            }

            _moving = true;
            bool moved = _device.Reopen();
            _moving = false;

            if (moved)
            {
                _default = now;
                _found = true;
                _log.LogInformation("{Message}", $"sound: it plays through '{now}' now, {(connected ? "the machine's new default" : "as the device before it is gone")}");
            }
            else
            {
                // The paint can have taken the try for a loss, and the device it had is still there to play on.
                _found |= connected;
                if (!_refused)
                {
                    _log.LogWarning("{Message}", $"sound: '{now}' would not open; it is tried again every second");
                }
            }

            _refused = !moved;
        }
    }

    /// <summary>How many blocks are queued and not yet played.</summary>
    /// <returns>The number; what has played is taken off first.</returns>
    public int Queued()
    {
        TakeFound();

        if (!_lost)
        {
            return _device.Unplayed();
        }

        long played = (long)(_clock.GetElapsedTime(_lostAt).TotalSeconds * SoundPaint.OutputRate / SoundPaint.BufferSamples);

        // Played dry it waits, as a device does, and owes nothing for it.
        _taken = Math.Max(_taken, played);
        return (int)(_taken - played);
    }

    /// <summary>Queues a block, and plays on if the queue had run dry.</summary>
    /// <param name="block">Left and right in turn.</param>
    /// <param name="sounds">Whether it holds any sound, at whatever volume it is played.</param>
    public void Queue(ReadOnlySpan<short> block, bool sounds)
    {
        TakeFound();

        if (_lost)
        {
            _taken++;
        }
        else if (!_device.Queue(block))
        {
            bool gap = _playing && _sounding;

            if (_device.Play())
            {
                Gaps += gap ? 1 : 0;
            }
            else if (_moving || !_device.Connected)
            {
                Lose();
            }

            // Else it was played out before it could be asked: the next block plays it on.
        }

        _playing = true;
        _sounding = sounds;
    }

    /// <summary>The device is gone: this block and those after it are played by the clock.</summary>
    private void Lose()
    {
        _lost = true;
        _lostAt = _clock.GetTimestamp();
        _taken = 1;
        _log.LogWarning("{Message}", "sound: the device is gone, or being changed; it is silent until another is found");
    }

    /// <summary>Takes what a look found: the device plays again, from the next block on.</summary>
    private void TakeFound()
    {
        if (!_found)
        {
            return;
        }

        _found = false;

        // The silence was the machine's, not a paint that came late.
        _sounding = false;

        if (_lost)
        {
            _lost = false;
            _device.Stop();
        }
    }

    /// <summary>How often it has been played dry in the middle of a sound: each is a silence, heard, until the block that ended it.</summary>
    /// <remarks>
    /// After a silent block it is no gap: a demo that is still loading has nothing to hear, and stands still for longer than any queue. Nor is
    /// one while there is no device.
    /// </remarks>
    public int Gaps { get; private set; }

    /// <summary>Whether the last block queued held any sound.</summary>
    private bool _sounding;

    /// <summary>Whether it has been fed since it was last cleared, so that standing still is a gap.</summary>
    private bool _playing;

    /// <summary>Whether nothing has been queued since it was opened or last cleared.</summary>
    public bool Silent => !_playing;

    /// <summary>Stops at once and forgets what is queued: `S_ClearBuffer`.</summary>
    public void Clear()
    {
        TakeFound();

        if (_lost)
        {
            _lostAt = _clock.GetTimestamp();
            _taken = 0;
        }
        else
        {
            _device.Stop();
        }

        _playing = false;
    }

    /// <inheritdoc/>
    /// <remarks>Waits for a look that is moving the device, as closing one does for its opening.</remarks>
    public void Dispose()
    {
        lock (_watching)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            _device.Dispose();
        }
    }
}
