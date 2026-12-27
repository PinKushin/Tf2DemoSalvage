using System;
using System.Collections.Generic;
using System.Threading;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>Who paints between two frames: `S_ExtraUpdate`, or `snd_mix_async`'s thread (D304). On the null device, which plays in real time.</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23: `S_ExtraUpdate` 0x18002ba60, `S_Update_Guts` 0x180031c20, its thread 0x1800320f0. A second paint is told
/// from the first by a longer `snd_mixahead`, so that no test waits for the device to have played some of it.
/// </remarks>
[TestFixture]
[NonParallelizable]
public sealed class AudioOutputPaintAheadTests
{
    /// <summary>`S_ExtraUpdate` paints once nine tenths of `snd_mixahead` are over, up to `snd_mixahead`, and then waits as long again.</summary>
    [Test]
    public void ExtraUpdate_InALongFrame_PaintsOnAndThenWaitsAsLongAgain()
    {
        HeldClock clock = new();
        using AudioOutput output = Open(clock, new Lines());
        output.Update(default, 0f);
        long first = output.Painted;
        first.ShouldBe(9 * SoundPaint.BufferSamples, "0.1 s ahead");

        output.Painting = new SoundPainting(0.12f, Apart: false);
        clock.Seconds = 0.107;
        output.ExtraUpdate();
        output.Painted.ShouldBe(first, "not yet nine tenths of 0.12");

        clock.Seconds = 0.109;
        output.ExtraUpdate();
        long second = output.Painted;
        second.ShouldBeGreaterThan(first);

        output.Painting = new SoundPainting(0.15f, Apart: false);
        clock.Seconds = 0.2;
        output.ExtraUpdate();
        output.Painted.ShouldBe(second, "0.091 s since it last painted");
    }

    /// <summary>A movie takes the paint a frame at a time: nothing goes to the speaker between.</summary>
    [Test]
    public void ExtraUpdate_WhileAMovieRecords_PaintsNothing()
    {
        HeldClock clock = new();
        Lines log = new();
        using AudioOutput output = Open(clock, log);
        output.Update(default, 0f);
        AudioOutput.OpenMovie(output, log);
        long before = output.Painted;
        clock.Seconds = 5;

        output.ExtraUpdate();

        output.Painted.ShouldBe(before);
    }

    /// <summary>
    /// After a clear nothing is painted until the next frame's sounds have started, or a landing's loops would begin behind a tenth of a second
    /// of silence.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void StopAll_BeforeTheNextFrame_PaintsNothingAhead(bool apart)
    {
        HeldClock clock = new();
        using AudioOutput output = Open(clock, new Lines(), apart);
        Frame(output);
        output.StopAll();
        long before = output.Painted;
        clock.Seconds = 5;

        output.ExtraUpdate();
        SpinWait.SpinUntil(() => output.Painted != before, 150).ShouldBeFalse();

        Frame(output);
        output.Painted.ShouldBeGreaterThan(before, "the frame's own");
    }

    /// <summary>With the thread the paint goes on while no frame does, past all that one frame can queue.</summary>
    [Test]
    public void Update_WithSndMixAsync_GoesOnWithoutFrames()
    {
        using AudioOutput output = Open(new HeldClock(), new Lines(), apart: true);
        Frame(output);

        SpinWait.SpinUntil(() => output.Painted > 3 * SoundPaint.MostQueued * SoundPaint.BufferSamples, 20_000).ShouldBeTrue();

        output.Painting = new SoundPainting(0.1f, Apart: false);
        Frame(output);
        long stopped = output.Painted;
        SpinWait.SpinUntil(() => output.Painted != stopped, 150).ShouldBeFalse("`snd_mix_async 0` ends it");
    }

    /// <summary>A paint that fails is said and tried again; unhandled on its thread it would end the viewer.</summary>
    [Test]
    public void Paint_ThatThrows_IsSaidAndTriedAgain()
    {
        Lines log = new();
        int turns = 0;
        SoundPainter painter = new(
            _ =>
            {
                if (Interlocked.Increment(ref turns) <= 3)
                {
                    throw new InvalidOperationException("no");
                }
            },
            log);

        SpinWait.SpinUntil(() => log.Of("it paints again, after 3 that failed") == 1, 20_000).ShouldBeTrue();
        painter.End();

        log.Of("a paint failed").ShouldBe(1, "the first alone");
    }

    /// <summary>A gap is counted and said with the part of the frame that was longest. In silence, as while a demo loads, there is none to hear.</summary>
    /// <remarks>Muted, as while another window is in front, it is a gap all the same, or a count taken with the window behind another would say nothing.</remarks>
    [TestCase(true, 1f, 1)]
    [TestCase(true, 0f, 1)]
    [TestCase(false, 1f, 0)]
    public void Update_AfterTheSpeakerRanDry_SaysSoAndWhichPartWasLong(bool sounding, float volume, int gaps)
    {
        Lines log = new();
        HeldClock clock = new();
        using AudioOutput output = Open(clock, log);
        output.MasterGain = volume;

        if (sounding)
        {
            output.Play(AudioOutputDeviceTests.Tone(44100) with { Loops = true }, 1f, 1f, entity: 1, channel: 1).ShouldNotBe(0);
        }

        output.Update(default, 0f);
        clock.Seconds = 0.01;
        output.ExtraUpdate("the seek");
        SpinWait.SpinUntil(() => output.Queued == 0, 20_000).ShouldBeTrue();

        // Under nine tenths of 0.1 s, or it would be painted on here.
        clock.Seconds = 0.08;
        output.ExtraUpdate("the pose");
        clock.Seconds = 0.085;
        output.ExtraUpdate("the draw");

        output.Update(default, 0.2f);

        log.Of("the last frame took 200 ms, its longest part the pose, 70 ms; the paint is the frame's").ShouldBe(gaps);

        // By its number, as a slow machine can leave a second gap here.
        output.Update(default, 0f);
        log.All("played dry").ShouldBeUnique("a gap is said once");
    }

    private static void Frame(AudioOutput output) => output.Update(default, 0f);

    private static AudioOutput Open(HeldClock clock, Lines log, bool apart = false)
    {
        if (AudioOutput.TryCreate(log) is not { } output)
        {
            Assert.Ignore("no OpenAL device could be opened, not even the null one");
            throw new InvalidOperationException("unreachable: Assert.Ignore throws");
        }

        output.Clock = clock;
        output.Painting = new SoundPainting(0.1f, apart);

        return output;
    }

    private sealed class HeldClock : TimeProvider
    {
        /// <summary>The time since the test began. A second in, as 0 is no paint yet.</summary>
        public double Seconds { get; set; }

        public override long TimestampFrequency => 1_000_000;

        public override long GetTimestamp() => (long)Math.Round((1 + Seconds) * TimestampFrequency);
    }

    private sealed class Lines : ILogger
    {
        private readonly List<string> _lines = [];

        public int Of(string part)
        {
            lock (_lines)
            {
                return _lines.FindAll(line => line.Contains(part, StringComparison.Ordinal)).Count;
            }
        }

        /// <summary>The lines with a text, each up to its count of gaps.</summary>
        public List<string> All(string part)
        {
            lock (_lines)
            {
                return _lines.FindAll(line => line.Contains(part, StringComparison.Ordinal)).ConvertAll(static line => line.Split(" times so far")[0]);
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_lines)
            {
                _lines.Add(formatter(state, exception));
            }
        }
    }
}
