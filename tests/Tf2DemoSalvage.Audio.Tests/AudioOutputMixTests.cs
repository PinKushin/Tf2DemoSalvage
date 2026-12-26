using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The speaker: the one test here that needs a real device (B178).</summary>
/// <remarks>What is mixed for it is <see cref="AudioOutputPaintConformanceTests"/>'s, which needs none.</remarks>
public sealed class AudioOutputMixTests
{
    [Test]
    public void Dispose_OneOutputWhileAnotherIsOpen_LeavesTheOtherWorking()
    {
        // This defect lives in the device path: the viewer test suite builds and disposes a `MainForm` per test, each opening its
        // own `AudioOutput`, and the host crashed roughly one run in three, twice inside `AudioOutput.Dispose` and once in D3D
        // device creation afterwards, which is the shape of native teardown damaging something else.
        //
        // Two overlapping lifetimes is the smallest arrangement that reproduces it, and it asserts
        // rather than merely surviving: a process-wide teardown taken by the FIRST output is
        // observable as the SECOND one no longer working.
        if (AudioOutput.TryCreate(NullLogger.Instance) is not { } first)
        {
            Assert.Ignore("no audio device on this machine, so the device path cannot be exercised");
            return;
        }

        AudioOutput? second = AudioOutput.TryCreate(NullLogger.Instance);

        second.ShouldNotBeNull("a second output must open while the first is still alive");

        first.Dispose();

        // A frame's paint queues blocks to the speaker, so if disposing the first unloaded the shared library or cleared the
        // process-wide current context, this is where it shows.
        second.Update(SpeechDucking.Engine, 0.01f);
        second.Painted.ShouldBeGreaterThan(4410, "a tenth of a second ahead of the speaker");
        second.StopAll();
        second.Dispose();

        // And a third must still open afterwards: if the library were unloaded, `TryCreate` would
        // catch `DllNotFoundException` and hand back null, which is silence with no explanation.
        AudioOutput? third = AudioOutput.TryCreate(NullLogger.Instance);

        third.ShouldNotBeNull("the device must still open after every earlier output was disposed");
        third.Dispose();
    }
}
