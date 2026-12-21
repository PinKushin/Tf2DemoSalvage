using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// D205 on real bytes: the recorder's predicted velocity against the networked one the next packet brings.
/// </summary>
/// <remarks>
/// **The next packet is the control, and it is the server's own answer.** Its acknowledgement covers exactly the
/// commands prediction re-ran, so a faithful port lands on the velocity it carries; holding the last packet's velocity —
/// what the timeline did before — is the baseline prediction has to beat. The 2009 POV badlands demo is chosen because
/// its packets arrive every three or four ticks, so there are commands to re-run; the 2013 one acknowledges every
/// command in the packet that follows it and prediction would add nothing.
///
/// *Interpolated:* the map is today's cp_badlands, not the 2009 build the demo names.
/// </remarks>
public sealed class CorpusRecorderPredictionTests
{
    /// <summary>The 2009 badlands POV, a session a person played.</summary>
    /// <remarks>
    /// **Read from lcor**: the owner retired it from gcor on 2026-10-29, and no written demo can stand in for a played
    /// session's motion. These tests also need a TF2 install for the map, so CI skipped them before as well. On
    /// <c>tf2-2009-build3862-spec-pov-cp_granary</c> the three tests here read: prediction mean 3.562 against holding
    /// 4.094 (5,185 gaps; the bound is under half), 22 of the 50 differing ticks the control asks for, and no predicted
    /// landing beside the server's one at tick 2123. The script walks, jumps once and crouches; it does not run about
    /// and land the way a played session does, so these questions need the played one.
    /// </remarks>
    private const string Specimen = "tf2-2009-build3862-pov-cp_badlands";

    /// <summary>The specimen's map, as today's install ships it (interpolated: not the 2009 build's).</summary>
    private const string Map = "cp_badlands.bsp";

    /// <remarks>
    /// Played through a host as the viewer plays it (D283 group G): every prediction the host's list runs is kept by the
    /// acknowledgement it ran from and the last command it ran, which is the value the host used, carried out of the run.
    /// A packet gap is compared where some frame ran exactly the commands the next packet acknowledges; a gap no frame ran
    /// whole is counted as not predicted.
    /// </remarks>
    [Test]
    public void FrameThrough_BetweenPackets_LandsCloserToTheNextPacketThanHoldingTheLastOne()
    {
        string game = SdkReference.GameInstall.Require();
        byte[] map = File.ReadAllBytes(Path.Combine(game, "maps", Map));
        byte[] file = File.ReadAllBytes(Corpus.Demo(Specimen));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file.AsMemory()[DemoHeader.SizeBytes..])];
        Dictionary<int, Networked> networked = [];
        MapLevel level = MapLevel.Read(map, NullLogger.Instance);

        // The viewer's wiring (B450): items_game.txt's attribute hooks, and the ground's surface data by the texinfo route.
        GameContent content = GameContent.Open(game, NullLoggerFactory.Instance);
        ImpactDecals decals = ImpactDecals.Load(map, content.Archives, content.Surfaces);
        AttributeHooks? hooks = content.Weapons.Items is { } items ? new AttributeHooks(items) : null;
        RecorderPrediction prediction = new(() => level)
        {
            Hooks = () => hooks,
            GroundSurface = trace => content.Surfaces.GetSurfaceData(decals.SurfacePropOfTrace(trace)),
        };

        // Controls: an empty wiring would leave the numbers unchanged and look like a measurement.
        hooks.ShouldNotBeNull();
        content.Surfaces.Surfaces.Count.ShouldBeGreaterThan(80);

        // What each run left on him, by (acknowledged, last command run).
        Dictionary<(int Acknowledged, int Last), (float X, float Y, float Z)> ran = [];
        using DemoHost host = new(
            commands,
            (ushort)DemoHeader.Parse(file).NetworkProtocol,
            new ClientInterp(Interp: 0.1f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (tick, input, list) =>
                {
                    PredictedFrame? frame = prediction.FrameThrough(tick, input, list);
                    if (frame is { Commands.Count: > 0 } commands &&
                        commands.Commands[0].Sequence is { } first && commands.Commands[^1].Sequence is { } last)
                    {
                        ran[(first - 1, last)] = commands.Commands[^1].Velocity;
                    }

                    return frame;
                },
            });

        for (int frame = 0; !host.Stopped && frame < 10_000_000; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            Keep(host, networked);
        }

        List<(int Tick, int Acknowledged)> packets = Acknowledgements(commands);

        List<float> predictedError = [];
        List<float> heldError = [];
        int declined = 0;

        for (int index = 0; index + 1 < packets.Count; index++)
        {
            (int tick, int acknowledged) = packets[index];
            (int nextTick, int nextAcknowledged) = packets[index + 1];

            if (nextAcknowledged <= acknowledged ||
                At(networked, tick)?.Velocity is not { } held ||
                At(networked, nextTick)?.Velocity is not { } truth)
            {
                continue;
            }

            if (!ran.TryGetValue((acknowledged, nextAcknowledged), out (float X, float Y, float Z) predicted))
            {
                declined++;
                continue;
            }

            predictedError.Add(Horizontal(predicted, truth));
            heldError.Add(Horizontal(held, truth));
        }

        string report = string.Create(
            CultureInfo.InvariantCulture,
            $"{predictedError.Count} packet gaps compared, {declined} not predicted whole; |Δv| horizontal, predicted: mean " +
            $"{predictedError.DefaultIfEmpty().Average():0.###} median {Median(predictedError):0.###} max " +
            $"{predictedError.DefaultIfEmpty().Max():0.###}; held: mean {heldError.DefaultIfEmpty().Average():0.###} median " +
            $"{Median(heldError):0.###} max {heldError.DefaultIfEmpty().Max():0.###}");

        TestContext.Out.WriteLine(report);

        predictedError.Count.ShouldBeGreaterThan(100, report);
        // Measured 2026-10-02: predicted 10.1 against held 25.7, median 0 against 0.7 — unchanged to 0.001 once items and the
        // ground's surfaceprop were wired (B450); scaling friction by 1.0 instead of 1.25 takes the mean to 13.1, so they are read. Under half is the bound: inverting
        // StepMove's road choice took the mean to 16.4, which "better than holding" alone let through.
        predictedError.Average().ShouldBeLessThan(heldError.Average() / 2f, report);
        Median(predictedError).ShouldBe(0f, report);
    }

    [Test]
    public void RunPrediction_PlayingThroughAPovDemo_SoundsEachHardLandingTheServerSawOnce()
    {
        // B172, the output: played frame by frame through the host as the viewer does, the list keeps each landing its
        // first-time prediction made (`PlayStepSound`, baseplayer_shared.cpp:673-676), each command's once. The control is
        // the server's own m_flFallVelocity (DT_Local): it is zeroed by the server's CheckFalling on the landing, so a
        // packet with it at or past 350 followed by one on the ground with it zero is a hard landing the server made from
        // the same commands.
        string game = SdkReference.GameInstall.Require();
        byte[] map = File.ReadAllBytes(Path.Combine(game, "maps", Map));
        byte[] file = File.ReadAllBytes(Corpus.Demo(Specimen));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file.AsMemory()[DemoHeader.SizeBytes..])];
        Dictionary<int, Networked> networked = [];
        MapLevel level = MapLevel.Read(map, NullLogger.Instance);
        GameContent content = GameContent.Open(game, NullLoggerFactory.Instance);
        ImpactDecals decals = ImpactDecals.Load(map, content.Archives, content.Surfaces);
        RecorderPrediction prediction = new(() => level)
        {
            GroundSurface = trace => content.Surfaces.GetSurfaceData(decals.SurfacePropOfTrace(trace)),
        };
        using DemoHost host = new(
            commands,
            (ushort)DemoHeader.Parse(file).NetworkProtocol,
            new ClientInterp(Interp: 0.1f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (tick, input, list) => prediction.FrameThrough(tick, input, list),
            });

        List<(int Sequence, float Volume, string? Surface)> landings = [];

        for (int frame = 0; !host.Stopped && frame < 10_000_000; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            Keep(host, networked);
            landings.AddRange(host.Entities?.Landings.Select(landed => (landed.Sequence ?? -1, landed.Landing!.Value.Volume, landed.Landing.Value.Surface)) ?? []);
        }

        // The server's hard landings: the field is a low-precision float, so its zero arrives as 0.03125.
        List<(int Tick, float Volume)> server = [];
        float lastFall = 0f;

        foreach ((int tick, int _) in Acknowledgements(commands))
        {
            if (At(networked, tick) is not { } player)
            {
                continue;
            }

            if (lastFall >= 350f && player.FallVelocity < 1f && (player.Flags & 1) != 0 &&
                (player.PlayerClass != 1 || lastFall > 580f))
            {
                server.Add((tick, lastFall > 580f ? 1f : 0.85f));
            }

            lastFall = player.FallVelocity;
        }

        RecordedUserCommand[] sent = [.. commands
            .Where(command => command.Type == DemoCommandType.UserCmd && command.Prologue.Length >= sizeof(int))
            .Select(RecordedUserCommand.From)];
        List<(int Tick, float Volume)> predicted =
            [.. landings.Select(landing => (sent.First(command => command.Sequence == landing.Sequence).Tick, landing.Volume))];

        string report = string.Create(
            CultureInfo.InvariantCulture,
            $"predicted (command tick, volume): {string.Join(", ", predicted)}; the server's (packet tick, volume): {string.Join(", ", server)}");

        TestContext.Out.WriteLine(report);

        // Measured 2026-10-07: 4 of the server's 7. The other three land in a command read on the tick the packet that
        // acknowledges it arrives, so no frame ever predicts it — the engine's order too, if CL_RunPrediction follows the
        // tick's messages (D205), so TF2 plays none of those three either.
        predicted.Count.ShouldBeGreaterThan(0, report);
        landings.Select(landing => landing.Sequence).ShouldBeUnique(report);
        landings.ShouldAllBe(landing => landing.Surface != null, report);

        foreach ((int tick, float volume) in predicted)
        {
            // The first server landing at or after the command — the packet acknowledging it, up to 8 ticks on (18333 → 18341).
            (int Tick, float Volume) next = server.FirstOrDefault(landing => landing.Tick >= tick);

            (next.Tick - tick).ShouldBeInRange(0, 10, report);
            next.Volume.ShouldBe(volume, report);
        }
    }

    /// <summary>What the server last said of the recorder: the received entity, not the predicted player.</summary>
    private sealed record Networked((float X, float Y, float Z) Velocity, float FallVelocity, int Flags, int? PlayerClass);

    private static void Keep(DemoHost host, Dictionary<int, Networked> networked)
    {
        if (host.LocalPlayer is { } recorder && host.Table is { } table && table.TryGet(recorder, out EntityState? state) &&
            state.LifeState() is 0 or null && state.LocalVelocity() is { } velocity)
        {
            networked[host.PlaybackTick] = new Networked(
                velocity, state.LocalMovement()?.FallVelocity ?? 0f, state.Flags() ?? 0, state.PlayerClass());
        }
    }

    private static Networked? At(Dictionary<int, Networked> networked, int tick) => networked.GetValueOrDefault(tick);

    private static List<(int Tick, int Acknowledged)> Acknowledgements(List<DemoCommand> commands) =>
        [.. commands.Where(command => command.Type == DemoCommandType.Packet)
            .Select(command => (command.Tick, Acknowledged: RecordedUserCommand.Acknowledged(command.Prologue.Span)))
            .Where(packet => packet.Acknowledged is not null)
            .Select(packet => (packet.Tick, packet.Acknowledged!.Value))];

    private static float Horizontal((float X, float Y, float Z) a, (float X, float Y, float Z) b) =>
        MathF.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static float Median(List<float> values)
    {
        if (values.Count == 0)
        {
            return 0f;
        }

        List<float> sorted = [.. values.Order()];
        return sorted[sorted.Count / 2];
    }
}
