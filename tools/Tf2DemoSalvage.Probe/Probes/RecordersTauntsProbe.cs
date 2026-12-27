using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>When the recorder of a point-of-view demo taunts, and how far the view the demo recorded stands from him meanwhile (B1042).</summary>
/// <remarks>
/// **The question** is whether the taunt camera is in the recording (`democmdinfo_t`'s view) or is the client's to make at playback. While he taunts the recorded view is
/// either at his eyes, under 100 units from his feet, or behind him by `tf_tauntcam_dist` 150. **The control** is the same distance over the ticks just before the taunt.
/// <code>
///   recorders-taunts F:/Tf2DemoSalvage-lcor/etf2l-12025-pov-2020-07-21.dem [...]
/// </code>
/// </remarks>
public sealed class RecordersTauntsProbe : IProbe
{
    /// <summary>Ticks before a taunt the control is taken over.</summary>
    private const int Before = 30;

    /// <inheritdoc/>
    public string Name => "recorders-taunts";

    /// <inheritdoc/>
    public string Summary => "when a recorder taunts, and where the recorded view stands then: recorders-taunts <demo> [...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        foreach (string demo in arguments.Select(named => DemoCorpus.Find(named, output)).OfType<string>())
        {
            try
            {
                Taunts(output, demo);
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException or InvalidOperationException)
            {
                output.WriteLine($"{Path.GetFileName(demo)}\t{failure.GetType().Name}: {failure.Message}");
            }
        }
    }

    private static void Taunts(TextWriter output, string demo)
    {
        byte[] file = File.ReadAllBytes(demo);
        Dictionary<int, (float X, float Y, float Z)> views = [];

        foreach (DemoViewCommand command in DemoPreRead.Read(file).ViewCommands.Where(static command => command.IsPacket))
        {
            views[command.Tick] = command.View.Origin;
        }

        Queue<float> before = [];
        List<float> during = [];
        int from = 0;
        int last = 0;

        foreach ((DemoHost host, HostFrame frame) in HostTicks.Frames(file, null, new ClientInterp()))
        {
            last = frame.Tick;

            if (host.LocalPlayer is not { } local || host.Entities?.Get(local) is not { } entity || host.PlayerOf(entity) is not { } recorder ||
                !views.TryGetValue(frame.Tick, out (float X, float Y, float Z) view))
            {
                continue;
            }

            float away = MathF.Sqrt(((view.X - recorder.X) * (view.X - recorder.X)) + ((view.Y - recorder.Y) * (view.Y - recorder.Y)));

            if (recorder.Conditions.Has(PlayerConditions.Taunting))
            {
                from = during.Count == 0 ? frame.Tick : from;
                during.Add(away);
                continue;
            }

            if (during.Count > 0)
            {
                Say(frame.Tick);
            }

            before.Enqueue(away);

            if (before.Count > Before)
            {
                before.Dequeue();
            }
        }

        output.WriteLine($"{Path.GetFileName(demo)}\tplayed to {last.ToString(CultureInfo.InvariantCulture)}");

        void Say(int to)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(demo)}\ttaunt {from} to {to}\tview from him, level: before {before.DefaultIfEmpty().Max():0} at most; during {during.Min():0} to {during.Max():0}, middle {during[during.Count / 2]:0}"));
            during.Clear();
        }
    }
}
