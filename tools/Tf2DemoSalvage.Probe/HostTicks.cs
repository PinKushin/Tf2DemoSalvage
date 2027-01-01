using System;
using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Probe;

/// <summary>The recorder's prediction, for a list that predicts him (B945).</summary>
/// <param name="Movement">His movement.</param>
/// <param name="Weapons">His weapons.</param>
public sealed record OwnPrediction(RecorderPrediction Movement, TfWeaponPrediction Weapons);

/// <summary>A demo played on the demo player's host one tick a frame, for the probes moved off the demo (D283 group H).</summary>
public static class HostTicks
{
    /// <summary>Plays the demo at <paramref name="path"/> with the install's level facts and the watcher's interp.</summary>
    /// <param name="path">The demo, read once.</param>
    /// <param name="game">The install, for the level's model facts.</param>
    /// <param name="clientConVars">The watcher's own cvars, as the viewer's list reads them; null for defaults.</param>
    /// <returns>As <see cref="Frames(byte[], IModelFacts?, ClientInterp, ITempEntityReceiver?, Func{string, string?}?, IClientSounds?, ValueTuple{GameContent, IPlayerAppearance}?, IClientFrameStep?, OwnPrediction?, Func{int, float}?, Func{string, SceneTaunt?}?, IClientFrameStep?, DemoPlayer?, Func{DemoHost, TauntCameraTrace?}?)"/>.</returns>
    public static IEnumerable<(DemoHost Host, HostFrame Frame)> Frames(string path, GameContent game, Func<string, string?>? clientConVars = null)
    {
        byte[] file = File.ReadAllBytes(path);
        return Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp(), clientConVars: clientConVars);
    }

    /// <summary>
    /// Plays <paramref name="file"/> on a host as the snapshot walk plays it (<c>DemoPlayback.WalkFrame</c>): one tick a
    /// frame, every frame drawn. It is not the live viewer's route (<c>DemoPlayback.AdvanceTo</c>), whose frames are the
    /// viewer's own and can jump. Hands back every frame from the host's first frame state on, the last one included,
    /// each one tick. Frames before the first frame state are not handed back: <see cref="DemoHost.Frame"/> is set by the
    /// first entity snapshot the host applies and never cleared, so after it every frame is handed back.
    /// </summary>
    /// <param name="file">The demo's bytes.</param>
    /// <param name="facts">The model facts the client entity list reads, or null for none.</param>
    /// <param name="client">The watcher's interp.</param>
    /// <param name="effects">What the client makes of each fired temp entity, as the viewer's playback holds one; null for none.</param>
    /// <param name="clientConVars">The watcher's own cvars, as the viewer's list reads them; null for defaults.</param>
    /// <param name="sounds">What makes the entities' own sounds, as the viewer's playback holds one; null for none.</param>
    /// <param name="players">What gives each player a model and his main sequence, as the viewer's list has it; null for players with none.</param>
    /// <param name="thrown">The models the client throws (`ClientEntityList.ClientTempModels`); null for none.</param>
    /// <param name="prediction">The recorder's prediction, as the viewer's list has it; null for none.</param>
    /// <param name="ticksPerFrame">How many ticks long a numbered frame is, as a viewer's frames are not one; null for one.</param>
    /// <param name="scenes">What each scene file holds, which a taunt is played from; null plays none.</param>
    /// <param name="physics">The client's physics (`ClientEntityList.Physics`); null for none.</param>
    /// <param name="view">The recorded view, as the viewer's playback holds one; null for a host with no camera.</param>
    /// <param name="brushes">The trace of the taunt camera and of a gas cloud (`ClientEntityList.CameraTrace`); null for none.</param>
    /// <returns>The host and its frame state. The host is disposed when the walk ends.</returns>
    /// <exception cref="InvalidOperationException">
    /// A frame's tick is neither the one after the last nor the 0 a <c>dem_synctick</c> restarts at, so the walk skipped.
    /// </exception>
    /// <remarks>
    /// No stall guard: the playback tick is the host tick less the reader's offset (<c>DemoPacketReader.PlaybackTick</c>),
    /// and each frame runs one host tick, so it rises every frame the offset holds; the offset moves only on a
    /// <c>dem_synctick</c>, which is read once. Every frame either reads a command or waits for the rising tick, so the walk
    /// ends for every packet tick the host count can reach (one near <see cref="int.MaxValue"/> is never reached).
    /// </remarks>
    public static IEnumerable<(DemoHost Host, HostFrame Frame)> Frames(
        byte[] file,
        IModelFacts? facts,
        ClientInterp client,
        ITempEntityReceiver? effects = null,
        Func<string, string?>? clientConVars = null,
        IClientSounds? sounds = null,
        (GameContent Game, IPlayerAppearance Appearance)? players = null,
        IClientFrameStep? thrown = null,
        OwnPrediction? prediction = null,
        Func<int, float>? ticksPerFrame = null,
        Func<string, SceneTaunt?>? scenes = null,
        IClientFrameStep? physics = null,
        DemoPlayer? view = null,
        Func<DemoHost, TauntCameraTrace?>? brushes = null)
    {
        DemoHeader header = DemoHeader.Parse(file);

        // The install as the viewer's list has it (`ViewerPresenter`): without it no vision flag is computed.
        using DemoHost host = new(
            DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)), (ushort)header.NetworkProtocol, client,
            _ => new ClientEntityList(_ => false, facts is null ? null : facts.FactsOf)
            {
                TempEntities = effects,
                ClientSounds = sounds,
                ClientTempModels = thrown,
                Physics = physics,
                CameraTrace = brushes,
                Install = () => facts,
                ClientConVars = clientConVars,
                ClassModel = playerClass => players?.Game.Classes?.Model(playerClass),
                ClassScripts = () => players?.Game.ClassAnimation,
                LocalPrediction = prediction is { } own ? own.Movement.FrameThrough : null,
                CommandSimulation = prediction is { } machine ? machine.Weapons.Run : null,
                TranslateActivity = players is { } drawn
                    ? (holder, activity, declared) => PlayerProps.TranslateActivity(holder, activity, drawn.Appearance, declared)
                    : null,

                ScenePlans = scenes,
            },
            view);

        int last = int.MinValue;
        int number = 0;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick * (ticksPerFrame?.Invoke(number++) ?? 1f));
            host.RenderView(ViewGates.Drawn);
            int at = host.PlaybackTick;

            // `dem_synctick` restarts the tick at 0 (`DemoPacketReader`, TickOffset = hostTick), which is no skip.
            if (ticksPerFrame is null && last != int.MinValue && at != 0 && at != last + 1)
            {
                throw new InvalidOperationException($"the walk skipped from tick {last} to {at}, one frame");
            }

            last = at;
            if (host.Frame is not { } frame)
            {
                continue;
            }

            yield return (host, frame);
        }
    }

    /// <summary>A walk of the demo at <paramref name="path"/> with no install's facts and the default interp, as the corpus tests build demos.</summary>
    /// <param name="path">The demo.</param>
    /// <returns>The walk, not started; dispose it to dispose the host.</returns>
    public static IEnumerator<(DemoHost Host, HostFrame Frame)> Walk(string path) =>
        Frames(File.ReadAllBytes(path), null, new ClientInterp()).GetEnumerator();

    /// <summary>Moves a walk of <see cref="Frames(string, GameContent, Func{string, string?})"/> on to the first frame at or past <paramref name="tick"/>.</summary>
    /// <param name="walk">The walk, started or not.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <returns>The host there, or the last one where the demo ends first; null where it has no frame at all.</returns>
    public static DemoHost? WalkTo(IEnumerator<(DemoHost Host, HostFrame Frame)> walk, int tick)
    {
        ArgumentNullException.ThrowIfNull(walk);

        while (walk.Current.Host is not { } host || host.PlaybackTick < tick)
        {
            if (!walk.MoveNext())
            {
                break;
            }
        }

        return walk.Current.Host;
    }
}
