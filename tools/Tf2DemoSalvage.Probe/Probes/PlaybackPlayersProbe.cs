using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Each drawn player's main activity as the demo player's anim state chose it (D283 step 6, group A players), against the
/// activity the old timeline's pose asks <see cref="PlayerActivityState.For"/> for at the same fractional tick.
/// </summary>
/// <remarks>
/// **The timeline's side is its own inputs, through the one shared rule**: the flags, speed, water, jump answer and posture
/// it carried on the pose — what the scene's `DesiredSequence` hands `PlayerAnimation.ForOrMissing` — so a disagreement is
/// in the inputs (the speed is the timeline's differenced positions, the host's is `EstimateAbsVelocity`; the jump and the
/// hold are each side's own stepping), never in a second copy of the rule.
///
/// **Its controls**: how many players the host ran the main sequence for at all (an anim state that never ran agrees with
/// nothing), how many distinct activities each side produced, and the first disagreements with both sides' inputs, so they
/// can be looked at. It asserts nothing (D38). The tick column is demo ticks, not seconds.
///
/// **First reading, cp_process f12, 2026-12-10**: 743,824 poses of updated players compared, 42,989 (5.8%) on another
/// activity. The largest pair, host jump against timeline air walk, is the air walk's rise test (`vecVelocity.z &gt; 300`)
/// read on `EstimateAbsVelocity` by the host and on differenced positions by the timeline: an input difference, not a
/// rule difference. A dead, dormant or undrawn player is skipped, because `ShouldUpdateAnimState` leaves his activity stale.
///
/// **Step 4 reading, same demo, through `TimelineMoments.PlayersAt`**: every eligible pose carries the host's pose
/// (925,717). Of 742,155 alive, the host's render yaw is 0.11 degrees from the timeline's feet on the mean and its eye yaw
/// 0.07, with 808 eye yaws over 5 degrees: the worst a run of seven ticks before a teleport where the host's interpolated
/// eyes swing in from 179.8 while the timeline's sit near zero (entity 5 at 10624; not yet explained). 80 alive poses are on
/// another model than the scene draws, each at a class change, and are drawn off the timeline. The first run read 20% "on
/// another model": every one was a dead player, whom the scene does not draw, so the dead are left out of both counts.
/// </remarks>
public sealed class PlaybackPlayersProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "playback-players";

    /// <inheritdoc/>
    public string Summary =>
        "each drawn player's main activity in the demo player against the old timeline's choice: playback-players <demo> [shown, default 12]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("playback-players <demo> [shown]");
            return;
        }

        int shown = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 12;
        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        IPlayerAppearance appearance = DemoAppearance.Ensure(DemoAppearance.None, timeline, game, NullLogger.Instance);
        DemoHeader header = DemoHeader.Parse(file);

        // The presenter's list, field for field (`ViewerPresenter`): the class model, the class scripts and the translator, and
        // the recorder's prediction, made below as `DemoSystems.Bind` makes it after the playback (B862).
        RecorderPrediction? prediction = null;
        using DemoPlayback playback = new(
            DemoCommandReader.ReadFile(path),
            (ushort)header.NetworkProtocol,
            ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf)
            {
                ClassModel = playerClass => game.Classes?.Model(playerClass),
                ClassScripts = () => game.ClassAnimation,
                TranslateActivity = (holder, activity, declared) => PlayerProps.TranslateActivity(holder, activity, appearance, declared),
                WeaponPoseParameters = holder => PlayerProps.WeaponPoseParameters(holder, appearance),
                ScenePlans = appearance.TauntForScene,
                ItemDefinitionAttribute = (definition, name) =>
                    game.Weapons.Items is { } items ? new AttributeHooks(items).DefinitionAttribute(definition, name) : null,
                LocalPrediction = (tick, input, list) => prediction?.FrameThrough(tick, input, (list.PredictionSkip, list.EnginePaused)),
            },
            snapshotSeconds: 5d,
            view: () => new DemoPlayer(timeline));

        // The production path: the viewer's source, which advances the host and hands each player its pose (step 4).
        // As `DemoSystems.Open` wires it: the viewpoint and the recorder's prediction, without which a point-of-view
        // demo's recorder is drawn on his received eyes rather than `pl.v_angle` and the comparison is not production's.
        LoadedMap? map = timeline.RecorderEntityIndex is not null && ProbeInstall.Map(header.MapName) is { } mapPath
            ? LoadedMap.Read(File.ReadAllBytes(mapPath), game, timeline, ItemLookAhead.Collect(file), 0, NullLoggerFactory.Instance, mapPath)
            : null;
        AttributeHooks? hooks = game.Weapons.Items is { } schema ? new AttributeHooks(schema) : null;
        prediction = map is null
            ? null
            : new RecorderPrediction(timeline, () => map.Level)
            {
                Hooks = () => hooks,
                GroundSurface = trace => map.ImpactDecals is { } decals
                    ? game.Surfaces.GetSurfaceData(decals.SurfacePropOfTrace(trace))
                    : null,
            };
        TimelineMoments moments = new(timeline)
        {
            Playback = playback,
            Player = new DemoPlayer(timeline),
            Prediction = prediction,
        };
        (int Hosted, int Eligible, int ModelMismatch, double YawSum, float YawMax, int YawShown, double EyeSum, int Alive, int EyeOver5) hosting = default;
        (int Poses, double YawSum, float YawMax, double EyeSum) recorder = default;
        (int Compared, double Sum, float Max, int Over1, int Shown, int Over100, double Over100Sum, int FarShown) origin = default;
        (int Poses, int VcdActive, int Shown) taunts = default;

        double phase = 0d;
        List<ScenePlayer> props = [];
        (int Compared, int Differ, int NoState) seen = default;
        HashSet<int> ran = [];
        Dictionary<PlayerActivity, int> hostActivities = [];
        Dictionary<PlayerActivity, int> timelineActivities = [];
        Dictionary<(PlayerActivity Host, PlayerActivity Timeline), int> pairs = [];
        int printed = 0;
        int standShown = 0;
        (int Compared, double Sum, int Over1) recorderOrigin = default;
        (double X, double Y, double Z, int Shown) recorderAxes = default;
        (int Props, int WithSpeed, int Unheld, int NotPlayer, int NotUpdated, int Steps) controls = default;
        TimelineEyes eyes = new(timeline, new DemoPlayer(timeline), moments);
        List<ScenePlayer> eyePlayers = [];
        (int Compared, int Off) eyeCheck = default;
        TimelineViewmodels hands = new(timeline, moments);
        (int Asked, int Hosted, int Shown, int Moving) viewmodels = default;

        for (double tick = 1d; tick < timeline.LastTick && !playback.Host.Stopped; tick += 0.3 + (1.9 * phase))
        {
            phase = (phase + 0.6180339887) % 1d;
            controls.Steps++;
            props.Clear();
            moments.PlayersAt(tick, props);

            // The followed player's viewmodels as `DemoSystems.Bind` wires them: how many the host animates, against the
            // timeline's start (the cycle the scene would run without the host, at two cycles a second as a scale only).
            if (timeline.RecorderEntityIndex is { } follower && hands.MainHandAt((int)Math.Floor(tick), follower) is { } inHand)
            {
                viewmodels.Asked++;
                if (inHand.HostCycle is { } hostCycle)
                {
                    viewmodels.Hosted++;
                    viewmodels.Moving += hostCycle is > 0f and < 0.999f ? 1 : 0;
                    if (tick > 1000d && viewmodels.Shown++ < shown)
                    {
                        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  viewmodel: tick {tick:0.00} entity {inHand.EntityIndex} sequence {inHand.Sequence} host cycle {hostCycle:0.000} " +
                            $"timeline start {inHand.AnimationStartTick} rate {inHand.PlaybackRate:0.00} host tick {playback.Host.PlaybackTick}"));
                    }
                }
            }

            // The eye view's players, as `DemoSystems.Open` wires them: where the host draws each, which the camera sits on.
            eyePlayers.Clear();
            eyes.PlayersAt(tick, eyePlayers);
            foreach (ScenePlayer eyed in eyePlayers)
            {
                if (playback.Host.Table?.TryGet(eyed.EntityIndex, out EntityState? state) == true &&
                    state.ClassName == "CTFPlayer" && playback.Host.Entities?.Get(eyed.EntityIndex) is { } host)
                {
                    eyeCheck.Compared++;
                    eyeCheck.Off += (host.Origin[0], host.Origin[1], host.Origin[2]) == (eyed.X, eyed.Y, eyed.Z) ? 0 : 1;
                }
            }

            foreach (ScenePlayer prop in props)
            {
                controls.Props++;
                hosting.Eligible++;

                if (prop.HostPose is { } hostPose)
                {
                    hosting.Hosted++;
                    string? drawnModel = PlayerProps.ModelFor(prop, appearance);
                    if (prop.IsAlive && !string.Equals(drawnModel, hostPose.ModelPath, StringComparison.OrdinalIgnoreCase) &&
                        hosting.ModelMismatch++ < shown)
                    {
                        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  model: tick {tick:0.00} entity {prop.EntityIndex} drawn {drawnModel} host {hostPose.ModelPath} alive {prop.IsAlive} class {prop.PlayerClass}"));
                    }

                    if (!prop.IsAlive)
                    {
                        continue;
                    }

                    float yaw = MathF.Abs(((((hostPose.Yaw - prop.Yaw) % 360f) + 540f) % 360f) - 180f);
                    float hostEye = playback.Host.Entities?.Get(prop.EntityIndex)?.AnimState?.EyeYaw ?? 0f;
                    float eye = MathF.Abs(((((hostEye - (prop.EyeYaw ?? 0f)) % 360f) + 540f) % 360f) - 180f);
                    hosting.YawSum += yaw;
                    hosting.YawMax = MathF.Max(hosting.YawMax, yaw);
                    hosting.EyeSum += eye;
                    hosting.Alive++;
                    hosting.EyeOver5 += eye > 5f ? 1 : 0;
                    if (prop.EntityIndex == timeline.RecorderEntityIndex)
                    {
                        recorder.Poses++;
                        recorder.YawSum += yaw;
                        recorder.YawMax = MathF.Max(recorder.YawMax, yaw);
                        recorder.EyeSum += eye;
                    }

                    // The origin the host interpolated against the timeline's, both at this drawn tick.
                    if (playback.Host.Entities?.Get(prop.EntityIndex) is { } placed)
                    {
                        float dx = placed.Origin[0] - prop.X, dy = placed.Origin[1] - prop.Y, dz = placed.Origin[2] - prop.Z;
                        float apart = MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
                        origin.Compared++;
                        if (prop.EntityIndex == timeline.RecorderEntityIndex)
                        {
                            recorderOrigin.Compared++;
                            recorderOrigin.Sum += apart;
                            recorderOrigin.Over1 += apart > 1f ? 1 : 0;
                            recorderAxes.X += MathF.Abs(dx);
                            recorderAxes.Y += MathF.Abs(dy);
                            recorderAxes.Z += dz;

                            // Past the opening, a middling gap: both places, the host's predicted time and the frame's.
                            if (tick > 1000d && apart is > 1f and < 100f && recorderAxes.Shown++ < shown)
                            {
                                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                                    $"  recorder at: tick {tick:0.00} host ({placed.Origin[0]:0.0} {placed.Origin[1]:0.0} {placed.Origin[2]:0.0}) " +
                                    $"timeline ({prop.X:0.0} {prop.Y:0.0} {prop.Z:0.0}) apart {apart:0.00} predicted time " +
                                    $"{placed.FinalPredictedTime?.ToString("0.000", CultureInfo.InvariantCulture) ?? "none"} curtime {playback.Host.CurTime:0.000} " +
                                    $"predictable {placed.Predictable} speed {MathF.Sqrt((placed.Velocity[0] * placed.Velocity[0]) + (placed.Velocity[1] * placed.Velocity[1])):0.0}"));
                            }
                        }

                        origin.Sum += apart;
                        origin.Max = MathF.Max(origin.Max, apart);
                        origin.Over1 += apart > 1f ? 1 : 0;
                        origin.Over100 += apart > 100f ? 1 : 0;
                        origin.Over100Sum += apart > 100f ? apart : 0d;
                        if (apart > 100f && origin.FarShown++ < shown)
                        {
                            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                                $"  origin far: tick {tick:0.00} entity {prop.EntityIndex} host ({placed.Origin[0]:0.0} {placed.Origin[1]:0.0} {placed.Origin[2]:0.0}) timeline ({prop.X:0.0} {prop.Y:0.0} {prop.Z:0.0}) apart {apart:0.00} alive {prop.IsAlive} teleport-listed {placed.IsOnTeleportList}"));
                        }
                        else if (apart > 1f && origin.Shown++ < shown)
                        {
                            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                                $"  origin: tick {tick:0.00} entity {prop.EntityIndex} host ({placed.Origin[0]:0.0} {placed.Origin[1]:0.0} {placed.Origin[2]:0.0}) timeline ({prop.X:0.0} {prop.Y:0.0} {prop.Z:0.0}) apart {apart:0.00}"));
                        }
                    }
                    if (yaw > 30f && tick > 5000d && hosting.YawShown++ < shown)
                    {
                        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  yaw: tick {tick:0.00} entity {prop.EntityIndex} host {hostPose.Yaw:0.0} timeline {prop.Yaw:0.0} eye {prop.EyeYaw:0.0} speed {prop.Speed:0.0} hostEye {playback.Host.Entities?.Get(prop.EntityIndex)?.AnimState?.EyeYaw:0.0}"));
                    }
                }

                float speed = prop.Speed;
                controls.WithSpeed++;
                if (playback.Host.Entities?.Get(prop.EntityIndex) is not { } held)
                {
                    controls.Unheld++;
                    continue;
                }

                if (held is not { IsPlayer: true } entity)
                {
                    controls.NotPlayer++;
                    continue;
                }

                // `ShouldUpdateAnimState`: a dead, dormant or undrawn player keeps his last activity, so says nothing now.
                if (entity.LifeState != 0 || entity.IsDormant || (entity.Effects & 0x020) != 0)
                {

                    controls.NotUpdated++;
                    continue;
                }

                if (entity.AnimState is not { } state)
                {
                    seen.NoState++;
                    continue;
                }

                // The taunt's scene on the host (`C_SceneEntity`): its VCD layer, beside the timeline's taunting condition.
                if (prop.Conditions.Has(PlayerConditions.Taunting))
                {
                    taunts.Poses++;
                    AnimationLayer vcd = state.Slots.Layers[(int)GestureSlot.Vcd];
                    bool active = state.Slots.IsActive(GestureSlot.Vcd);
                    taunts.VcdActive += active ? 1 : 0;
                    if (taunts.Shown++ < shown)
                    {
                        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  taunt: tick {tick:0.00} entity {prop.EntityIndex} vcd active {active} sequence {vcd.Sequence} cycle {vcd.Cycle:0.000}"));
                    }
                }

                // `DesiredSequence`'s own arguments (`EntityModels.Sequences.cs`), alive because the dead are not drawn.
                int flags = prop.Flags ?? PlayerActivityState.OnGround;
                bool waistDeep = prop.WaterLevel >= PlayerActivityState.WaistDeepWaterLevel;
                PlayerActivity expected = PlayerActivityState.For(flags, speed, waistDeep, alive: true, prop.JumpActivity, prop.Posture);
                PlayerActivity actual = state.CurrentMainSequenceActivity;

                if (entity.Sequence >= 0)
                {
                    ran.Add(prop.EntityIndex);
                }

                seen.Compared++;
                hostActivities[actual] = hostActivities.GetValueOrDefault(actual) + 1;
                timelineActivities[expected] = timelineActivities.GetValueOrDefault(expected) + 1;

                if (actual == expected)
                {
                    continue;
                }

                seen.Differ++;
                pairs[(actual, expected)] = pairs.GetValueOrDefault((actual, expected)) + 1;

                // The largest point-of-view pair, sampled past the opening: what the host's velocity estimate was fed.
                if (actual == PlayerActivity.StandIdle && expected == PlayerActivity.Run && tick > 1000d && standShown++ < shown)
                {
                    // The velocity the anim state was handed this frame, carried from the call rather than recomputed.
                    (float X, float Y, float Z) fed = state.Velocity;
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  stand/run fed: ({fed.X:0.0} {fed.Y:0.0} {fed.Z:0.0}) interp {playback.Host.InterpolationAmount:0.000} history {entity.OriginWatcher.Count} " +
                        $"flags {entity.Flags} water {entity.WaterLevel} activity now {state.CurrentMainSequenceActivity} " +
                        $"main computed {state.MainSequenceComputed} jump answer {state.JumpAnswer?.ToString() ?? "none"} " +
                        $"model {entity.Model is not null} dormant {entity.IsDormant} effects {entity.Effects} life {entity.LifeState}"));
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  stand/run: tick {tick:0.00} entity {prop.EntityIndex} timeline speed {speed:0.0} at ({prop.X:0.0} {prop.Y:0.0} {prop.Z:0.0}); " +
                        $"host at ({entity.Origin[0]:0.0} {entity.Origin[1]:0.0} {entity.Origin[2]:0.0}) interpolating {entity.IsOnInterpolationList} " +
                        $"simtime {entity.SimulationTime:0.000} old {entity.OldSimulationTime:0.000} curtime {playback.Host.CurTime:0.000}"));
                }

                if (printed++ < shown)
                {
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  tick {tick:0.00} entity {prop.EntityIndex}: host {actual} (flags {entity.Flags}, water {entity.WaterLevel}, sequence {entity.Sequence}) " +
                        $"timeline {expected} (flags {flags}, speed {speed:0.0}, water {prop.WaterLevel}, jump {prop.JumpActivity}, posture {prop.Posture})"));
                }
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {seen.Compared} player poses compared, {seen.Differ} on another activity; " +
            $"{ran.Count} players with a host sequence; {seen.NoState} poses with no host anim state"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  controls: {controls.Steps} steps to tick {timeline.LastTick} (host stopped {playback.Host.Stopped}), {controls.Props} props, " +
            $"{controls.WithSpeed} with a speed, {controls.Unheld} not held by the host, {controls.NotPlayer} held but no player, {controls.NotUpdated} not updated (dead, dormant, undrawn)"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  hosted (step 4): {hosting.Hosted} of {hosting.Eligible} eligible poses carry the host's pose; {hosting.ModelMismatch} on another model " +
            $"(alive, drawn off the timeline); over {hosting.Alive} alive: host yaw against timeline yaw mean {(hosting.Alive == 0 ? 0d : hosting.YawSum / hosting.Alive):0.00}, " +
            $"max {hosting.YawMax:0.00} degrees; eye yaw mean {(hosting.Alive == 0 ? 0d : hosting.EyeSum / hosting.Alive):0.00}, {hosting.EyeOver5} over 5 degrees"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  recorder {timeline.RecorderEntityIndex}: {recorder.Poses} alive poses, yaw mean {(recorder.Poses == 0 ? 0d : recorder.YawSum / recorder.Poses):0.00} " +
            $"max {recorder.YawMax:0.00}, eye yaw mean {(recorder.Poses == 0 ? 0d : recorder.EyeSum / recorder.Poses):0.00}"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  origin: {origin.Compared} alive hosted poses, host against timeline mean {(origin.Compared == 0 ? 0d : origin.Sum / origin.Compared):0.000} " +
            $"max {origin.Max:0.00} units, {origin.Over1} over 1 unit; {origin.Over100} over 100 units carrying " +
            $"{(origin.Sum == 0d ? 0d : origin.Over100Sum / origin.Sum):P1} of the sum, mean without them " +
            $"{(origin.Compared - origin.Over100 == 0 ? 0d : (origin.Sum - origin.Over100Sum) / (origin.Compared - origin.Over100)):0.0000}; " +
            $"the recorder {recorderOrigin.Compared} poses, mean {(recorderOrigin.Compared == 0 ? 0d : recorderOrigin.Sum / recorderOrigin.Compared):0.000}, " +
            $"{recorderOrigin.Over1} over 1 unit; mean |x| {Per(recorderAxes.X):0.000}, |y| {Per(recorderAxes.Y):0.000}, " +
            $"signed z (host minus timeline) {Per(recorderAxes.Z):0.000}"));

        double Per(double sum) => recorderOrigin.Compared == 0 ? 0d : sum / recorderOrigin.Compared;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  eyes (step 5): {eyeCheck.Compared} eye-view players the host holds, {eyeCheck.Off} not at the host's origin"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  viewmodels (step 5): {viewmodels.Hosted} of {viewmodels.Asked} recorder main hands carry the host's cycle, {viewmodels.Moving} of them mid-animation"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  taunts: {taunts.Poses} updated taunting poses, {taunts.VcdActive} with the host's VCD layer active"));
        output.WriteLine("  host activities: " + Counts(hostActivities));
        output.WriteLine("  timeline activities: " + Counts(timelineActivities));
        output.WriteLine("  disagreements (host/timeline): " + string.Join(' ',
            pairs.OrderByDescending(pair => pair.Value).Take(12).Select(pair => $"{pair.Key.Host}/{pair.Key.Timeline}x{pair.Value}")));
    }

    private static string Counts(Dictionary<PlayerActivity, int> counts) =>
        string.Join(' ', counts.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key}x{pair.Value}"));
}
