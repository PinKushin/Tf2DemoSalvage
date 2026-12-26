using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The sounds and effects a demo's miniguns and flamethrowers make themselves, on the viewer's own host (B1023).</summary>
/// <remarks>
/// Counted from what `ClientFrameSounds` made and the feed created, not worked out again from the weapons' states. The states are beside
/// them: the control, since a demo whose weapons never fire makes none either.
/// </remarks>
public sealed class WeaponPatchesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "weapon-patches";

    /// <inheritdoc/>
    public string Summary => "sounds and effects the miniguns and flamethrowers make themselves, the recorder's apart: weapon-patches <demo> [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path ||
            OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine(Summary);
            return;
        }

        int to = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        SortedDictionary<string, List<int>> seen = new(StringComparer.Ordinal);
        Dictionary<int, string> owners = [];
        Dictionary<int, int> states = [];
        (int Made, int Created, int MostLoops) at = default;

        void Saw(string what, int tick)
        {
            if (!seen.TryGetValue(what, out List<int>? ticks))
            {
                seen[what] = ticks = [];
            }

            ticks.Add(tick);
        }

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            if (host.Entities is not { } list)
            {
                continue;
            }

            foreach (ClientEntity weapon in list.All.Where(static one => one.Minigun is not null || one.Flamethrower is not null))
            {
                string whose = weapon.WeaponOwner == list.LocalPlayer ? "his own" : "another's";
                owners[weapon.Index] = $"{whose} {(weapon.IsMinigun ? "minigun" : "flamethrower")}";
                int state = weapon.Weapon.WeaponState;
                if (states.GetValueOrDefault(weapon.Index) != state)
                {
                    states[weapon.Index] = state;
                    Saw($"{owners[weapon.Index]}: state {state}", host.PlaybackTick);
                }
            }

            for (; at.Made < rig.Sounds.Made.Count; at.Made++)
            {
                SceneSound sound = rig.Sounds.Made[at.Made];
                if (owners.TryGetValue(sound.EntityIndex, out string? whose))
                {
                    Saw($"{whose}: {(sound.IsStop ? "stop" : "start")} {sound.Name}", sound.Tick);
                }
            }

            for (IReadOnlyList<SceneEffectDispatch> all = list.Particles.Created; at.Created < all.Count; at.Created++)
            {
                if (owners.TryGetValue(all[at.Created].Entity, out string? whose))
                {
                    Saw($"{whose}: effect {all[at.Created].System}{(all[at.Created].OnViewModel is null ? string.Empty : " (view model)")}", all[at.Created].Tick);
                }
            }

            at.MostLoops = Math.Max(at.MostLoops, rig.Sounds.Loops.Count);
        }

        foreach ((string what, List<int> ticks) in seen)
        {
            output.WriteLine($"{ticks.Count,6}  {what}  at {string.Join(" ", ticks.Take(5))}");
        }

        output.WriteLine($"most patches playing at once {at.MostLoops}, still playing at the end {rig.Sounds.Loops.Count}");
    }
}
