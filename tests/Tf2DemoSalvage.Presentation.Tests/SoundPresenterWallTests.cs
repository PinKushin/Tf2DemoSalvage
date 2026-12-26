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
    public void Update_AShotOnlyTheWallMakesSilent_StillTakesItsChannel()
    {
        static List<float> StartedFrom(WallTrace walls)
        {
            Sink sink = new();
            SoundPresenter presenter = Presenter(new ActiveLoops(), static () => 0d);
            presenter.Walls = walls;
            HostReads heard = new([.. Enumerable.Range(1, 60).Select(static at =>
                new SceneSound(50, "weapons/shot.wav", 1, Other, 0, 1f, 60, 100, 0f, at * 200f, 0f, 0f))]);
            presenter.Update(sink, 40, Ears, Right, now: 0.4, host: heard);
            presenter.Update(sink, 60, Ears, Right, now: 0.6, host: heard);
            return sink.Started;
        }

        List<float> open = StartedFrom(static (_, _) => (1f, false)), walled = StartedFrom(static (_, _) => (0.5f, false));

        open.Count.ShouldBeInRange(2, 59, "the control: distance alone refuses the far ones");
        walled.Count.ShouldBe(open.Count);
        (255f * walled[^1]).ShouldBeLessThan(255f * open[^1] * 0.5f);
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
