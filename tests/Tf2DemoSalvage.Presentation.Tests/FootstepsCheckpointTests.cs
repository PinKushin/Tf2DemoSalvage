using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A seek steps the foot playing there would** (D270; review 7, GLM R1): `m_nStepside`, the single-wave step cache and
/// `UpdateStepSound`'s shared `iSkipStep` carry every step since the level loaded, and the steps come from animation
/// event 7001, walked for every entity on the list drawn or not, so a camera-free checkpoint keeps them exactly.
/// </summary>
public sealed class FootstepsCheckpointTests
{
    private static readonly StepSurface Concrete = new('C', "Concrete.StepLeft", "Concrete.StepRight");

    /// <summary>
    /// One step plays the right foot; a set restored from the copy taken then plays the left next, as the played set does.
    /// The control: a fresh set plays the right again.
    /// </summary>
    [Test]
    public void Restore_AfterAStep_StepsThePlayedSetsNextFoot()
    {
        Footsteps played = new();
        Step(played, 100).ShouldBe("player/footsteps/concrete_right.wav", "the instrument: the first step");
        SavedFootsteps saved = played.Save();

        Footsteps sought = new();
        sought.Restore(saved);

        Step(new Footsteps(), 120).ShouldBe("player/footsteps/concrete_right.wav", "the control: nothing kept, the right foot again");
        Step(sought, 120).ShouldBe(Step(played, 120));
    }

    /// <summary>The copy is a value: steps after it, on either set, leave it as taken.</summary>
    [Test]
    public void Save_StepsAfterTheCopy_LeaveItAsTaken()
    {
        Footsteps played = new();
        Step(played, 100);
        SavedFootsteps saved = played.Save();
        Step(played, 120);

        Footsteps first = new();
        first.Restore(saved);
        Step(first, 120);

        Footsteps second = new();
        second.Restore(saved);
        Step(second, 120).ShouldBe("player/footsteps/concrete_left.wav");
    }

    private static string Step(Footsteps footsteps, int tick) =>
        footsteps.Step(tick, Player(), Concrete, static _ => null, Scripts(), PlayerFlagLayout.Current)!.Value.Name;

    private static ScenePlayer Player() =>
        new(7, 10f, 20f, 30f, Team: 2, Health: 125, PlayerClass: 1, Speed: 350f, Flags: 1, WaterLevel: 0, MaxSpeed: 400f);

    private static Dictionary<string, SoundScriptEntry> Scripts()
    {
        Dictionary<string, SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string foot, string side) in (ReadOnlySpan<(string, string)>)[("Left", "left"), ("Right", "right")])
        {
            string name = $"Concrete.Step{foot}";
            scripts[name] = new SoundScriptEntry(name, 4, new SoundRange(0.9f, 0.9f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), [$"player/footsteps/concrete_{side}.wav"]);
        }

        return scripts;
    }
}
