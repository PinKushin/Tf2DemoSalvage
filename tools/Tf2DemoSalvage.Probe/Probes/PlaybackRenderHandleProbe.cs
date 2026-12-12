using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// For every prop the timeline draws whose class the host also holds at that index: how many the host has no render handle
/// for (`UpdateVisibility`, `c_baseentity.cpp:1370`), by class and by cause. A prop the host would not render-list is one TF2
/// does not draw; the count says what drawing only render-listed entities would remove.
/// </summary>
public sealed class PlaybackRenderHandleProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "playback-handles";

    /// <inheritdoc/>
    public string Summary => "timeline-drawn props the host holds without a render handle, by class and cause: playback-handles <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("playback-handles <demo>");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoPlayback playback = new(
            DemoCommandReader.ReadFile(path),
            (ushort)header.NetworkProtocol,
            ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf),
            snapshotSeconds: 5d);

        double phase = 0d;
        List<SceneProp> props = [];
        SortedDictionary<string, (int Seen, int Dormant, int NoDraw, int NoModel, int RenderNone)> byClass =
            new(StringComparer.Ordinal);

        for (double tick = 1d; tick < timeline.LastTick && !playback.Host.Stopped; tick += 0.3 + (1.9 * phase))
        {
            phase = (phase + 0.6180339887) % 1d;
            playback.AdvanceTo(tick, jumped: false, ViewGates.Drawn);
            timeline.PropsAt(tick, props);
            foreach (SceneProp prop in props)
            {
                if (playback.Host.Entities?.Get(prop.EntityIndex) is not { } entity ||
                    playback.Host.Table?.TryGet(prop.EntityIndex, out EntityState? state) != true ||
                    !string.Equals(state?.ClassName, prop.ClassName, StringComparison.Ordinal))
                {
                    continue;
                }

                (int seen, int dormant, int noDraw, int noModel, int renderNone) = byClass.GetValueOrDefault(prop.ClassName);
                seen++;
                if (!entity.HasRenderHandle)
                {
                    dormant += entity.IsDormant ? 1 : 0;
                    noDraw += (entity.Effects & ClientEntity.NoDrawEffect) != 0 ? 1 : 0;
                    noModel += string.IsNullOrEmpty(entity.LoadedModelPath) ? 1 : 0;
                    renderNone += entity.RenderMode == RenderModes.None ? 1 : 0;
                }

                byClass[prop.ClassName] = (seen, dormant, noDraw, noModel, renderNone);
            }
        }

        // The control: a class every frame draws must show seen above zero and no handle missing for most of it.
        foreach ((string className, (int seen, int dormant, int noDraw, int noModel, int renderNone)) in byClass)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{className}: {seen} drawn by the timeline; without a handle: dormant {dormant}, EF_NODRAW {noDraw}, no model {noModel}, render none {renderNone}"));
        }
    }
}
