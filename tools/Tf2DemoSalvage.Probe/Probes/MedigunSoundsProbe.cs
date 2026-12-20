using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The host's medigun sound acts (D283, <see cref="ClientMedigun"/>) against the timeline's heal beams, which the schedule's
/// heal loops started from before: each heal a beam begins (one not continuing the medigun's last) against the host's heal
/// starts, with the tick offset between them.
/// </summary>
/// <remarks>
/// **The control is the timeline's own beams**: a demo with none, or an instrument that sees none, would match nothing
/// against nothing, and the probe exits 1. Every stop is checked to name a start the feed holds, and every act to have a
/// script, so a broken pairing or a missing script shows as a count rather than silence.
/// </remarks>
public sealed class MedigunSoundsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "medigun-sounds";

    /// <inheritdoc/>
    public string Summary => "the host's medigun sound acts against the timeline's heal beams: medigun-sounds <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: medigun-sounds <demo>, with TF2 installed");
            return;
        }

        byte[] file = File.ReadAllBytes(arguments[0]);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        SoundScriptCatalog catalog = SoundScriptCatalog.Load(archives.Read);
        Func<int, int> mode = item => (int)(game.Weapons.Items?.HookValue(item, "set_weapon_mode", 0f) ?? 0f);

        IReadOnlyList<SceneMedigunSound> acts = [];
        foreach ((DemoHost host, TimelineFrame _) in HostTicks.Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp()))
        {
            acts = host.MedigunSounds.All;
        }

        // The heals the beams begin: a beam not starting where the medigun's last one ended.
        List<SceneHealBeam> heals = [];
        foreach (IGrouping<int, SceneHealBeam> medigun in timeline.HealBeams.All.GroupBy(static beam => beam.Medigun))
        {
            int? lastEnd = null;
            foreach (SceneHealBeam beam in medigun.OrderBy(static beam => beam.Start))
            {
                if (beam.Start != lastEnd)
                {
                    heals.Add(beam);
                }

                lastEnd = beam.End;
            }
        }

        SceneMedigunSound[] starts = [.. acts.Where(static act => act.Act == MedigunSoundAct.HealStart)];
        HashSet<SceneMedigunSound> used = [];
        List<int> offsets = [];
        foreach (SceneHealBeam heal in heals)
        {
            SceneMedigunSound? match = starts.Where(start => start.Medigun == heal.Medigun && start.Tick >= heal.Start && !used.Contains(start))
                .Select(static start => (SceneMedigunSound?)start).FirstOrDefault();
            if (match is { } found && found.Tick - heal.Start <= 66)
            {
                used.Add(found);
                offsets.Add(found.Tick - heal.Start);
            }
        }

        HashSet<(int, int, int)> started = [.. acts.Where(static act => act.Act is MedigunSoundAct.HealStart or MedigunSoundAct.DetachStart or MedigunSoundAct.DisruptStart)
            .Select(static act => (act.Medigun, act.StartTick, (int)act.Act))];
        int orphanStops = acts.Count(act =>
            act.Act is MedigunSoundAct.HealStop or MedigunSoundAct.DetachStop or MedigunSoundAct.DisruptStop &&
            !started.Contains((act.Medigun, act.StartTick, (int)act.Act - 1)));
        int unscripted = acts.Count(act => MedigunSounds.Sound(act, catalog.Entries, mode) is null);

        string kinds = string.Join(", ", acts.GroupBy(static act => act.Act).OrderBy(static group => group.Key).Select(static group => $"{group.Key} {group.Count()}"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(arguments[0])}: {acts.Count} acts — {kinds}"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"beams begin {heals.Count} heals; {offsets.Count} matched by a host heal start within 66 ticks " +
            $"(offset min {(offsets.Count > 0 ? offsets.Min() : 0)}, max {(offsets.Count > 0 ? offsets.Max() : 0)}, " +
            $"mean {(offsets.Count > 0 ? offsets.Average() : 0):0.00}); {starts.Length - used.Count} host heal starts no beam begins"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{orphanStops} stops with no start in the feed; {unscripted} acts with no script; " +
            $"local medic {acts.Count(static act => act.LocalIsOwner)}, local patient {acts.Count(static act => act.LocalIsTarget)}"));

        if (heals.Count == 0)
        {
            output.WriteLine("error: control failed: the timeline holds no heal beam, so matching proves nothing.");
            Environment.ExitCode = 1;
        }
    }
}
