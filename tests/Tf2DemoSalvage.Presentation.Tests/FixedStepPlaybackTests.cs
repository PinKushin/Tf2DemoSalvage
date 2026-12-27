using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`host_framerate` through the transport's clock and the host that plays by it (B1042 review 1).</summary>
public sealed class FixedStepPlaybackTests
{
    /// <summary>
    /// Every frame of over a minute lasts one number: `1f / host_framerate` as a float, times the speed as a float (engine.dll of 2026-12-23,
    /// <c>0x1801a403f</c>, <c>0x1801a4085</c>). A clock that moved by a double's thirtieth was a millionth of a second from its host after 575
    /// frames, and the next was not the step.
    /// </summary>
    [TestCase(30f, 1f)]
    [TestCase(59.94f, 1f)]
    [TestCase(23.976f, 1f)]
    [TestCase(30f, 0.5f)]
    [TestCase(30f, 2f)]
    [TestCase(60f, 1.3f)]
    public void Advance_UnderHostFramerate_PlaysEveryFrameForTheSameTime(float hostFramerate, float speed)
    {
        const int Ticks = 9000;
        DemoMoments played = Hosted.Build(SyntheticPlayer.DemoPlayedTo("ctf_written_by_a_test", Ticks));
        FrameTime time = new(static () => 0d);
        FakePlaybackView view = new();
        PlaybackPresenter transport = new(view, time.Over(new FakeElapsedTime())) { Time = time };
        transport.Load(new PlaybackClock(played.IntervalPerTick, Ticks));
        played.Playback.FixedStep = () => transport.FixedStep;
        transport.Drawn = () => played.Playback.Host.DrawnTick;
        played.Playback.AdvanceTo(1d, jumped: true, ViewGates.Drawn).ShouldBeTrue();
        transport.Seek(1);
        transport.Play();
        view.ChooseSpeed(speed);
        HashSet<float> lengths = [];
        int frames = 0;

        while (transport.Position is { } at && at < Ticks - 20)
        {
            time.BeginFrame(FrameTime.StepOf(hostFramerate));
            transport.Advance();
            played.Playback.AdvanceTo(transport.Position ?? at, jumped: false, ViewGates.Drawn).ShouldBeTrue();
            lengths.Add(played.Playback.Host.FrameTime);
            frames++;
        }

        lengths.ShouldBe([1f / hostFramerate * speed]);
        frames.ShouldBeGreaterThan(1500);
    }
}
