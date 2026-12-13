using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Probe;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>The output-level check for demo voice: a real recording's speech reaching a sink through the viewer's path.</summary>
/// <remarks>
/// **z1800 because it is committed and carries voice** — 806 <c>vaudio_celt</c> packets (findings/02), so this runs on
/// every machine with the CELT library. The unit tests prove the channels and the presenter with values they chose; this
/// is the only one that fails if the timeline, the framing, the native decoder, the rings and the presenter are not wired
/// to each other. Played at 1x through the heard packets a host that covered the whole file holds (<see cref="VoiceHeard"/>).
/// </remarks>
public sealed class CorpusVoicePlaybackTests
{
    [Test]
    public void Update_PlayingZ1800ThroughItsVoice_StreamsSpeechOnEveryChannelStarted()
    {
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(Corpus.Demo("z1800")));

        if (VoiceDecoding.Unavailable(VoiceKind.Celt) is { } refusal)
        {
            Assert.Ignore("voice could not be decoded on this machine: " + refusal);
        }

        HudHeard heard = VoiceHeard.From(timeline);
        int view = timeline.RecorderEntityIndex ?? 0;
        Sink sink = new();
        int first = timeline.FirstTick;
        using VoicePresenter presenter = new() { Interval = timeline.IntervalPerTick, FirstTick = first, OldClient = VoicePresenter.IsOldClientsDemo(timeline.NetworkProtocol, timeline.VoiceInits) };
        int last = timeline.Frames[^1].Tick;

        for (int tick = first; tick <= last; tick++)
        {
            sink.Tick = tick;
            presenter.Update(sink, tick, jumped: false, (0f, 0f, 0f), (0f, -1f, 0f), (tick - first) * (double)timeline.IntervalPerTick, view, _ => null, heard);
        }

        presenter.Failure.ShouldBeNull();
        sink.Streams.Count.ShouldBeGreaterThan(0, "z1800 carries 806 voice packets");

        // The first stream, as the sink was handed it: the pass's tick and the entity the presenter started it on. Measured
        // 2026-12-12: z1800's first speech arrives at 18790 and its pad of 0.1 s crosses zero on the seventh 15 ms countdown,
        // 18796; a non-proximity voice sounds from the view entity, on voice channel 0's engine channel 8.
        (sink.Streams[0].Tick, sink.Streams[0].Entity, sink.Streams[0].Channel).ShouldBe((18796, view, 8));
        view.ShouldBe(1, "the control: z1800's recorder is slot 0");
        sink.Streams.ShouldAllBe(stream => stream.Channel >= VoiceChannels.ChannelBase && stream.Channel < VoiceChannels.ChannelBase + VoiceChannels.Channels);
        sink.Streams.ShouldAllBe(stream => stream.Peak > 0, "every channel started streams speech, not silence");
        sink.Streams.Sum(stream => stream.Samples).ShouldBeGreaterThan(sink.Streams.Count * 800, "each streamed past its first read");
    }

    private sealed class Sink : IAudioSink
    {
        private readonly Dictionary<int, Stream> _byVoice = [];

        public List<Stream> Streams { get; } = [];

        /// <summary>The pass being run, stamped on each stream as it starts.</summary>
        public int Tick { get; set; }

        public float MasterGain { get; set; } = 1f;

        bool IAudioSink.HandsOutVoices => true;

        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel)
        {
            Stream stream = new(channel, entity, Tick);
            stream.Take(sample.Pcm16.Span);
            Streams.Add(stream);
            _byVoice[Streams.Count] = stream;
            return Streams.Count;
        }

        bool IAudioSink.Feed(int voice, ReadOnlyMemory<short> samples)
        {
            _byVoice[voice].Take(samples.Span);
            return true;
        }

        public bool SetGain(int entity, int channel, float gain) => false;

        public bool SetVoiceGain(int voice, float gain) => false;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetPitch(int entity, int channel, float pitch) => false;

        public void SilenceAll()
        {
            // A straight play-through never seeks; nothing to record.
        }

        public int Reclaim() => 0;

        public void Silence(int entity, int channel)
        {
            // Only what streams is asserted.
        }

        public int Silence(int entity, int channel, SoundSample sample) => 0;
    }

    /// <summary>One channel's stream: its engine channel, entity and starting tick, the loudest sample it carried and how many.</summary>
    private sealed class Stream(int channel, int entity, int tick)
    {
        public int Channel { get; } = channel;

        public int Entity { get; } = entity;

        public int Tick { get; } = tick;

        public int Peak { get; private set; }

        public long Samples { get; private set; }

        public void Take(ReadOnlySpan<short> samples)
        {
            foreach (short sample in samples)
            {
                Peak = Math.Max(Peak, Math.Abs((int)sample));
            }

            Samples += samples.Length;
        }
    }
}
