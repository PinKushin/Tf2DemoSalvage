using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>That what plays asks the level's walls (B1039); what they answer is <c>SoundObscuranceConformanceTests</c>'.</summary>
public sealed class SoundPresenterWallTests
{
    private const int Other = 7;

    /// <summary>All four edges behind the wall: three of them cost, 2.7 dB each.</summary>
    private const float Behind = 0.7328245f * 0.7328245f * 0.7328245f;

    private static readonly (float X, float Y, float Z) Ears = (0f, 0f, 0f), Right = (0f, -1f, 0f);

    private static SoundPresenter Presenter(ActiveLoops loops, System.Func<double> time)
    {
        SoundSample tone = new(22050, 1, new float[] { 0.5f, -0.5f });
        return new SoundPresenter(
            new SoundscapeSystem(loops, _ => null, NullLogger.Instance),
            loops,
            name => tone with { Key = name, Loops = name.EndsWith("_loop.wav", System.StringComparison.Ordinal) },
            NullLogger.Instance)
        {
            DemoOpen = true,
            SoundTime = time,
        };
    }

    private static HostReads Sound(string name, float delay = 0f) => new([new SceneSound(50, name, 1, Other, 0, 1f, 75, 100, delay, 500f, 0f, 0f)]);

    /// <remarks>A sound the skip ahead starts partway in has its gains set to 1 by the start, and a one-shot is not asked again.</remarks>
    [TestCase(0f, Behind)]
    [TestCase(-0.05f, 1f)]
    public void Update_AShotBehindAWall_StartsAndStaysAtTheWallsShare(float delay, float share)
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(new ActiveLoops(), static () => 0d);
        presenter.Walls = static (_, _) => (0.5f, false);
        HostReads heard = Sound("weapons/shot.wav", delay);

        presenter.Update(sink, 40, Ears, Right, now: 0.4, host: heard);
        presenter.Update(sink, 60, Ears, Right, now: 0.6, host: heard);
        presenter.Update(sink, 61, Ears, Right, now: 0.61, host: heard);

        float whole = SoundGain.AtDistance(75, 500f);
        sink.Started.ShouldHaveSingleItem().ShouldBe(whole * share, 0.00001f);
        sink.Regained[^1].ShouldBe(whole * share, 0.00001f);
    }

    /// <remarks>
    /// `snd_defer_trace`: a start is weighed as if nothing were between, so one the wall alone would round to nothing still takes
    /// its channel, and the steal weighs it.
    /// </remarks>
    [Test]
    public void Update_AShotOnlyTheWallMakesSilent_StillStarts()
    {
        static bool Starts(float away, float open)
        {
            using AudioOutput output = AudioOutput.TryCreateLoopback(44100, NullLogger.Instance).ShouldNotBeNull();
            SoundPresenter presenter = Presenter(new ActiveLoops(), static () => 0d);
            presenter.Walls = (_, _) => (open, false);
            HostReads heard = new([new SceneSound(50, "weapons/shot.wav", 1, Other, 0, 1f, 75, 100, 0f, away, 0f, 0f)]);
            presenter.Update(output, 40, Ears, Right, now: 0.4, host: heard);
            presenter.Update(output, 60, Ears, Right, now: 0.6, host: heard);
            return output.Playing == 1;
        }

        const float Edge = 4000f;
        SpeakerVolume.Quantize(255f * SoundGain.AtDistance(75, Edge)).ShouldBeGreaterThan(0);
        SpeakerVolume.Quantize(255f * SoundGain.AtDistance(75, Edge) * Behind).ShouldBe(0, "the wall would round it to nothing");
        Starts(Edge, 0.5f).ShouldBeTrue();
        Starts(5500f, 1f).ShouldBeFalse("the control: distance alone refuses it");
    }

    /// <remarks>
    /// A loop that was only as loud as the wall silences has not moved on (`AudioOutput.ListChannels`, B1023); in the open it has.
    /// </remarks>
    [TestCase(1f, true)]
    [TestCase(0.5f, false)]
    public void Update_ASeekToALoopTooQuietThroughTheWall_LandsWhereItStood(float open, bool moved)
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(new ActiveLoops(), static () => 0d);
        presenter.Walls = (_, _) => (open, false);
        ScriptWaveDraw draw = new("Weapon_FlameThrower.FireLoop", Emitted: false, default) { Kept = true };
        long[] progress = new long[256];
        progress[(int)(2.7f / SoundGain.AtDistance(75, 500f))] = 1000;
        HostReads landed = new([], Loops: [new SceneSound(10, "weapons/flame_loop.wav", 1, Other, 0, 1f, 75, 100, 0f, 500f, 0f, 0f) { WaveDraw = draw }])
        {
            LoopProgress = new Dictionary<ScriptWaveDraw, long[]> { [draw] = progress },
        };

        presenter.Update(sink, 400, Ears, Right, now: 0.4, host: landed);

        (sink.Delays.ShouldHaveSingleItem() < 0f).ShouldBe(moved);
    }

    /// <remarks>
    /// Landing on a loop that has been going (D270): it is where playing would have it, so it has the wall's share at once.
    /// The control, with no progress, is a sound started partway in.
    /// </remarks>
    [TestCase(true, Behind)]
    [TestCase(false, 1f)]
    public void Update_ASeekToALoopBehindAWall_LandsAtTheWallsShare(bool progress, float share)
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(new ActiveLoops(), static () => 0d);
        presenter.Walls = static (_, _) => (0.5f, false);
        ScriptWaveDraw draw = new("Weapon_FlameThrower.FireLoop", Emitted: false, default) { Kept = true };
        long[] heard = new long[256];
        heard[255] = 1000;
        HostReads landed = new([], Loops: [new SceneSound(10, "weapons/flame_loop.wav", 1, Other, 0, 1f, 75, 100, 0f, 500f, 0f, 0f) { WaveDraw = draw }])
        {
            LoopProgress = progress ? new Dictionary<ScriptWaveDraw, long[]> { [draw] = heard } : null,
        };

        presenter.Update(sink, 400, Ears, Right, now: 0.4, host: landed);

        float at = SoundGain.AtDistance(75, 500f) * share;
        sink.Started.ShouldHaveSingleItem().ShouldBe(at, 0.00001f);
        presenter.Update(sink, 401, Ears, Right, now: 0.41, host: landed);
        sink.Regained[^1].ShouldBe(at, 0.00001f, "followed from there");
    }

    /// <remarks>What one landing said of a loop's place is not the next's: a start partway in after it is one like any other.</remarks>
    [Test]
    public void Update_AStartAfterALandingWithNoLoops_IsNoLandedOne()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(new ActiveLoops(), static () => 0d);
        presenter.Walls = static (_, _) => (0.5f, false);
        ScriptWaveDraw draw = new("Weapon_FlameThrower.FireLoop", Emitted: false, default) { Kept = true };
        SceneSound loop = new(10, "weapons/flame_loop.wav", 1, Other, 0, 1f, 75, 100, 0f, 500f, 0f, 0f) { WaveDraw = draw };
        presenter.Update(sink, 400, Ears, Right, now: 0.4, host: new HostReads([], Loops: [loop]) { LoopProgress = new Dictionary<ScriptWaveDraw, long[]> { [draw] = new long[256] } });
        presenter.Update(sink, 900, Ears, Right, now: 0.5, host: new HostReads([]));
        HostReads heard = new([loop with { Tick = 905, EntityIndex = Other + 1, DelaySeconds = -0.05f }]);

        presenter.Update(sink, 910, Ears, Right, now: 0.6, host: heard);

        sink.Started.Count.ShouldBe(2);
        sink.Started[^1].ShouldBe(SoundGain.AtDistance(75, 500f), 0.00001f);
    }

    /// <remarks>The step is the sound clock's, which is neither the demo's nor what a pass is told is now.</remarks>
    [Test]
    public void Update_ALoopAWallComesBetween_EasesByTheSoundClock()
    {
        Sink sink = new();
        double time = 10d;
        bool walled = false;
        SoundPresenter presenter = Presenter(new ActiveLoops(), () => time);
        presenter.Walls = (_, _) => (walled ? 0.5f : 1f, false);
        HostReads heard = Sound("ambient/hum_loop.wav");
        float whole = SoundGain.AtDistance(75, 500f);
        presenter.Update(sink, 40, Ears, Right, now: 0.4, host: heard);
        presenter.Update(sink, 60, Ears, Right, now: 0.6, host: heard);
        sink.Started.ShouldHaveSingleItem().ShouldBe(whole, 0.00001f);

        // The cycle its start asked in ends with a pass that asks none.
        walled = true;
        presenter.Update(sink, 61, Ears, Right, now: 1.6, host: heard);
        presenter.Update(sink, 62, Ears, Right, now: 2.6, host: heard);
        sink.Regained[^1].ShouldBe(whole, 0.00001f);

        time += 0.05d;
        presenter.Update(sink, 63, Ears, Right, now: 2.61, host: heard);
        sink.Regained[^1].ShouldBe(whole * (1f - ((1f - Behind) * 0.2f)), 0.0001f);
    }

    private sealed class Sink : IAudioSink
    {
        public List<float> Started { get; } = [];

        public List<float> Regained { get; } = [];

        public float MasterGain { get; set; } = 1f;

        public bool HandsOutVoices => true;

        public List<float> Delays { get; } = [];

        public int PlayAt(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel, SoundPlace place)
        {
            Delays.Add(place.Delay);
            return Play(sample, leftPan, rightPan, gain * (place.Walls ?? 1f), pitch, entity, channel);
        }

        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel)
        {
            Started.Add(gain);
            return Started.Count;
        }

        public bool SetVoiceGain(int voice, float gain)
        {
            Regained.Add(gain);
            return true;
        }

        public bool SetGain(int entity, int channel, float gain) => true;

        public bool SetVoicePitch(int voice, float pitch) => true;

        public bool SetPitch(int entity, int channel, float pitch) => true;

        public void SilenceAll()
        {
            // Nothing is held.
        }

        public int Reclaim() => 0;

        public void Silence(int entity, int channel)
        {
            // Nothing is held.
        }

        public int Silence(int entity, int channel, SoundSample sample) => 0;
    }
}
