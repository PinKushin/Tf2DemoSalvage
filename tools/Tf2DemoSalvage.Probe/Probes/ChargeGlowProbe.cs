using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The local player's charge-glow cool-down per tick, with the two clocks it was computed on (B903).</summary>
/// <remarks>
/// Steps <see cref="TimelineMoments.LocalChargeGlowAt"/> — the call the viewer makes — tick by tick, and prints beside it the
/// packet curtime (<see cref="TimelineMoments.ChargePacketTimeAt"/>, where `UpdateChargeMeter` writes) and the frame curtime
/// (<see cref="TimelineMoments.ChargeFrameTimeAt"/>, where the proxy binds), the clocks that call is handed, and the recorded
/// charge condition and meter. For lining the cool-down up against TF2's own frames. **Without the active weapon's crit
/// branches**: the viewer passes `IsCritBoosted`'s weapon rule, which needs the game's item schema, so a crit that only a
/// weapon attribute or a rage buff on a primary gives is not seen here, and the glow printed may stay where the viewer clears it.
/// <code>
///   charge-glow b903_fade 100 140
/// </code>
/// </remarks>
public sealed class ChargeGlowProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "charge-glow";

    /// <inheritdoc/>
    public string Summary => "the local charge-glow cool-down per tick, with its packet and frame clocks: charge-glow <demo> <from> <to>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 ||
            !int.TryParse(arguments[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int from) ||
            !int.TryParse(arguments[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int to) ||
            from > to ||
            DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("charge-glow <demo> <from> <to>, from no later than to");
            return;
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        TimelineMoments moments = new(timeline);

        output.WriteLine($"recorder {timeline.RecorderEntityIndex?.ToString(CultureInfo.InvariantCulture) ?? "none"}, first offset {timeline.Clock.FirstOffset?.ToString(CultureInfo.InvariantCulture) ?? "none"}, no weapon crit branches");

        for (int tick = from; tick <= to; tick++)
        {
            float? glow = moments.LocalChargeGlowAt(tick, null);
            ScenePlayer? local = PlayerLookup.Of(timeline.PlayersAt(tick), timeline.RecorderEntityIndex);

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  tick {tick,6}  server {timeline.ServerTickAt(tick)?.ToString(CultureInfo.InvariantCulture) ?? "-",8}  packet {moments.ChargePacketTimeAt(tick),10:0.000}  frame {moments.ChargeFrameTimeAt(tick),10:0.000}  charge {(local is { } p && p.Conditions.Has(PlayerConditions.ShieldCharge) ? 1 : 0)}  meter {local?.ChargeMeter?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-",6}  glow {glow?.ToString("0.000", CultureInfo.InvariantCulture) ?? "none"}"));
        }
    }
}
