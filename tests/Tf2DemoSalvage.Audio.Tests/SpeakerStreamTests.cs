using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>A sound device pulled out, and another default chosen, while sound plays (B1057), on a device made of nothing.</summary>
/// <remarks>
/// The device stands for OpenAL Soft 1.23.1 as it stops a source on a device that is gone: everything queued counts as played, and playing it
/// again does nothing.
/// </remarks>
public sealed class SpeakerStreamTests
{
    private const double Block = (double)SoundPaint.BufferSamples / SoundPaint.OutputRate;

    private static readonly short[] Samples = new short[SoundPaint.BufferSamples * 2];

    private readonly FakeDevice _device = new();
    private readonly SettableClock _clock = new();
    private readonly CountingLog _log = new();

    private SpeakerStream Playing()
    {
        SpeakerStream speaker = new(_device, _log, _clock);
        speaker.Watch();
        speaker.Queue(Samples, sounds: true);

        return speaker;
    }

    [Test]
    public void Watch_WithTheDeviceThereAndTheDefaultTheSame_MovesNothing()
    {
        using SpeakerStream speaker = Playing();

        speaker.Watch();
        speaker.Watch();

        _device.Moves.ShouldBe(0);
        _log.Lines.ShouldBeEmpty();
    }

    /// <summary>A gap is counted on a device that is there, the control, and none on one that is gone, however many blocks it is handed.</summary>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Queue_AfterTheSoundStopped_CountsAGapOnlyWhereADeviceAnswers(bool connected, int gaps)
    {
        using SpeakerStream speaker = Playing();
        _device.Drain();
        _device.IsConnected = connected;

        for (int block = 0; block < 50; block++)
        {
            speaker.Queue(Samples, sounds: true);
        }

        speaker.Gaps.ShouldBe(gaps);
        _log.Lines.Count.ShouldBe(connected ? 0 : 1, "said once, not once a block");
    }

    /// <summary>With no device the blocks are played by the clock, 512 samples each, so the paint keeps its pace; played dry, it owes nothing.</summary>
    [Test]
    public void Queued_WithTheDeviceGone_FallsByTheClock()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;

        for (int block = 0; block < 9; block++)
        {
            speaker.Queue(Samples, sounds: true);
        }

        speaker.Queued().ShouldBe(9);
        _clock.Seconds += 4.5 * Block;
        speaker.Queued().ShouldBe(5);
        _clock.Seconds += 100;
        speaker.Queued().ShouldBe(0);
        speaker.Queue(Samples, sounds: true);
        speaker.Queued().ShouldBe(1, "a wait is not made up for");
    }

    [Test]
    public void Watch_WithTheDeviceGone_MovesToTheNewDefaultAndPlaysOn()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;
        speaker.Queue(Samples, sounds: true);
        _device.Default = "speakers";

        speaker.Watch();
        speaker.Queued().ShouldBe(0, "what it was handed while there was none is not played late");
        speaker.Queue(Samples, sounds: true);

        (_device.Moves, _device.Queued, _device.IsPlaying, speaker.Gaps).ShouldBe((1, 1, true, 0));
        _log.Lines.Count(static line => line.Contains("'speakers'", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <summary>A look can find the new device before the paint has missed the old one: that silence is no gap either.</summary>
    [Test]
    public void Watch_BeforeThePaintMissedTheDevice_CountsNoGap()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;

        speaker.Watch();
        speaker.Queue(Samples, sounds: true);

        (_device.IsPlaying, speaker.Gaps).ShouldBe((true, 0));
        _device.Drain();
        speaker.Queue(Samples, sounds: true);
        speaker.Gaps.ShouldBe(1, "the control: the next silence is one");
    }

    [Test]
    public void Watch_WithAnotherDefaultChosen_MovesOnceAndKeepsWhatIsQueued()
    {
        using SpeakerStream speaker = Playing();
        _device.Default = "headphones";

        speaker.Watch();
        speaker.Watch();

        (_device.Moves, speaker.Queued()).ShouldBe((1, 1));
    }

    /// <summary>A machine with no output left is not asked to open one, and says nothing more; the next one plugged in is taken.</summary>
    [Test]
    public void Watch_WithNoOutputLeft_WaitsForOne()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;
        _device.Default = string.Empty;
        speaker.Queue(Samples, sounds: true);
        int said = _log.Lines.Count;

        speaker.Watch();
        speaker.Watch();
        (_device.Moves, _log.Lines.Count).ShouldBe((0, said));

        // The very one that was pulled out.
        _device.Default = FakeDevice.First;
        speaker.Watch();
        speaker.Queue(Samples, sounds: true);
        (_device.Moves, _device.IsPlaying).ShouldBe((1, true));
    }

    [Test]
    public void Watch_WhereTheNewOneWillNotOpen_TriesAgainAndSaysSoOnce()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;
        _device.Opens = false;

        speaker.Watch();
        speaker.Watch();
        speaker.Watch();

        _device.Moves.ShouldBe(3);
        _log.Lines.Count(static line => line.Contains("would not open", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <summary>
    /// The paint takes a move under way for a loss. Where the new default then will not open, the device it had plays on: it was there all along. A
    /// default chosen back is no refusal any more, so the next one that will not open is said again.
    /// </summary>
    [Test]
    public void Watch_WhereANewDefaultWillNotOpen_PlaysOnThroughTheOneItHad()
    {
        using SpeakerStream speaker = Playing();
        _device.Default = "a second";
        _device.Opens = false;
        _device.Drain();
        _device.WhileMoving = () => speaker.Queue(Samples, sounds: true);

        // The paint asks to play and is refused while the device moves.
        _device.Refuses = true;
        speaker.Watch();
        _device.Refuses = false;
        _device.WhileMoving = null;
        speaker.Queue(Samples, sounds: true);

        (_device.Queued, _device.IsPlaying).ShouldBe((1, true));

        _device.Default = FakeDevice.First;
        speaker.Watch();
        _device.Default = "a third";
        speaker.Watch();
        _log.Lines.Count(static line => line.Contains("would not open", StringComparison.Ordinal)).ShouldBe(2);
    }

    /// <summary>While a move is under way nobody asks whether the device is connected, which would hold the paint until it ends.</summary>
    [Test]
    public void Queue_WhileTheDeviceIsBeingMoved_AsksItNothing()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;
        _device.WhileMoving = () =>
        {
            int asked = _device.Asked;
            speaker.Queue(Samples, sounds: true);
            _device.Asked.ShouldBe(asked);
        };

        speaker.Watch();

        _device.Moves.ShouldBe(1, "the control: it was moved");
    }

    [Test]
    public void Clear_WithTheDeviceGone_ForgetsWhatWasTaken()
    {
        using SpeakerStream speaker = Playing();
        _device.IsConnected = false;
        speaker.Queue(Samples, sounds: true);
        speaker.Queue(Samples, sounds: true);

        speaker.Clear();

        (speaker.Queued(), speaker.Silent).ShouldBe((0, true));
    }

    [Test]
    public void Watch_AfterTheClose_AsksNothing()
    {
        SpeakerStream speaker = Playing();
        speaker.Dispose();
        int asked = _device.Asked;

        speaker.Watch();

        (_device.Asked, _device.Closed).ShouldBe((asked, 1));
    }

    /// <summary>
    /// The whole output: with the device gone for ten seconds a sound of one second ends after about one, as with a device, and not in the first
    /// few frames. The frames come sixty a second, and each paints about a tenth of a second ahead.
    /// </summary>
    [Test]
    public void Update_WithTheDeviceGone_EndsASoundInItsOwnTime()
    {
        SpeakerStream speaker = new(_device, _log, _clock);
        using AudioOutput output = AudioOutput.Through(speaker, _log, _clock);
        output.Update(default, 1f / 60f);
        _device.IsConnected = false;
        double from = _clock.Seconds;
        output.Play(AudioOutputDeviceTests.Tone(44100), 1f, 1f, entity: 1, channel: 1).ShouldNotBe(0);
        double? ended = null;

        for (int frame = 0; frame < 600; frame++)
        {
            _clock.Seconds += 1d / 60d;
            output.Update(default, 1f / 60f);
            _ = output.Reclaim();

            if (ended is null && output.Playing == 0)
            {
                ended = _clock.Seconds - from;
            }
        }

        ended.ShouldNotBeNull().ShouldBeInRange(0.8, 1.05);
        speaker.Gaps.ShouldBe(0);
        _log.Lines.Count.ShouldBe(1, "one line in ten seconds");
    }

    /// <summary>One source on one device: a device that is gone has played all it was handed, and plays no more.</summary>
    internal sealed class FakeDevice : ISpeakerDevice
    {
        public const string First = "the first";

        public string Default { get; set; } = First;

        public bool Opens { get; set; } = true;

        public int Moves { get; private set; }

        /// <summary>How often it was asked whether it is connected, or what the default is.</summary>
        public int Asked { get; private set; }

        public int Closed { get; private set; }

        public int Queued { get; private set; }

        public bool IsPlaying { get; private set; }

        public Action? WhileMoving { get; set; }

        public bool IsConnected
        {
            get;
            set
            {
                field = value;

                if (!value)
                {
                    Drain();
                }
            }
        } = true;

        /// <summary>Plays out all it holds.</summary>
        public void Drain() => (Queued, IsPlaying) = (0, false);

        public int Unplayed() => Queued;

        public bool Queue(ReadOnlySpan<short> block)
        {
            Queued++;
            return IsPlaying;
        }

        /// <summary>Whether it is being moved, and plays nothing meanwhile.</summary>
        public bool Refuses { get; set; }

        public bool Play()
        {
            IsPlaying = IsConnected && !Refuses;
            Queued = IsConnected ? Queued : 0;
            return IsPlaying;
        }

        public void Stop() => Drain();

        public bool Connected
        {
            get
            {
                Asked++;
                return IsConnected;
            }
        }

        public bool CanReopen => true;

        public string DefaultName()
        {
            Asked++;
            return Default;
        }

        public bool Reopen()
        {
            Moves++;
            WhileMoving?.Invoke();
            IsConnected = IsConnected || Opens;
            return Opens;
        }

        public void Dispose() => Closed++;
    }

    private sealed class SettableClock : TimeProvider
    {
        /// <summary>The time since the test began. A second in, as 0 is no paint yet.</summary>
        public double Seconds { get; set; }

        public override long TimestampFrequency => 1_000_000;

        public override long GetTimestamp() => (long)Math.Round((1 + Seconds) * TimestampFrequency);
    }

    private sealed class CountingLog : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }
}
