using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A frame hears what its host read since the frame before** (D283): `CL_DispatchSounds` (engine.dll `0x18008bb10`)
/// empties what `ProcessSounds` queued as it read, once a frame. A frame drawn at a tick can stand a tick short of it (the
/// float frame time, B954), so a sound of the tick it has not read yet is the next frame's, never lost.
/// </summary>
public sealed class SoundPresenterHeardCursorTests
{
    private static readonly (float X, float Y, float Z) Ears = (0f, 0f, 0f);

    private static readonly (float X, float Y, float Z) EarsRight = (0f, -1f, 0f);

    private static readonly SoundScriptEntry Exploded = new(
        ScriptWaveDeckConformanceTests.Script, 0, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["a.wav", "b.wav", "c.wav"]);

    /// <summary>
    /// Frames at 457, 460 and 462 over sounds at 459 and 460, the second frame's host having read only through 459: that
    /// frame starts the sound of 459, and the next the sound of 460. The control: a host on its tick starts both on the
    /// second frame.
    /// </summary>
    /// <param name="behind">Whether the second frame's host stands a tick short of it.</param>
    /// <param name="second">How many sounds have started after the second frame.</param>
    [TestCase(true, 1)]
    [TestCase(false, 2)]
    public void Update_AFrameWhoseHostStandsATickShort_LeavesTheRestToTheNext(bool behind, int second)
    {
        List<string> played = [];
        SoundPresenter presenter = ScriptWaveDeckConformanceTests.Presenter(played, Exploded);
        presenter.DemoOpen = true;
        SceneSound[] read = [ScriptWaveDeckConformanceTests.Dealt(459, 0), ScriptWaveDeckConformanceTests.Dealt(460, 1)];

        void Frame(int tick, int through) =>
            presenter.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, host: new HostReads(read, [], Through: through));

        Frame(457, 457);
        played.Count.ShouldBe(0, "the control: nothing read yet");

        Frame(460, behind ? 459 : 460);
        played.Count.ShouldBe(second);

        Frame(462, 462);
        played.Count.ShouldBe(2, "each sound once");
    }

    /// <summary>
    /// **A second frame of one tick is heard too**: above the tick rate the host runs several frames at one tick, each
    /// stamping what it makes with it. The host makes a sound in the first frame of 460 and another in the second; each
    /// starts once, in its own frame.
    /// </summary>
    [Test]
    public void Update_ASecondFrameOfOneTick_StartsWhatTheHostMadeInIt()
    {
        List<string> played = [];
        SoundPresenter presenter = ScriptWaveDeckConformanceTests.Presenter(played, Exploded);
        presenter.DemoOpen = true;
        List<SceneSound> made = [];

        void Frame(int tick) =>
            presenter.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, host: new HostReads([], [], Through: tick, Made: made));

        Frame(459);
        made.Add(ScriptWaveDeckConformanceTests.Dealt(460, 0));
        Frame(460);
        played.Count.ShouldBe(1, "the control: the first frame's");

        made.Add(ScriptWaveDeckConformanceTests.Dealt(460, 1));
        Frame(460);
        played.Count.ShouldBe(2);

        Frame(460);
        Frame(461);
        played.Count.ShouldBe(2, "each sound once");
    }
}
