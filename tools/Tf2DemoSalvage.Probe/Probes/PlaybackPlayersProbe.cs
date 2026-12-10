using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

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

        // The presenter's list, field for field (`ViewerPresenter`): the class model, the class scripts and the translator.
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
            },
            snapshotSeconds: 5d,
            view: () => new DemoPlayer(timeline));

        // The production path: the viewer's source, which advances the host and hands each player its pose (step 4).
        TimelineMoments moments = new(timeline) { Playback = playback };
        (int Hosted, int Eligible, int ModelMismatch, double YawSum, float YawMax, int YawShown, double EyeSum, int Alive, int EyeOver5) hosting = default;

        double phase = 0d;
        List<ScenePlayer> props = [];
        (int Compared, int Differ, int NoState) seen = default;
        HashSet<int> ran = [];
        Dictionary<PlayerActivity, int> hostActivities = [];
        Dictionary<PlayerActivity, int> timelineActivities = [];
        Dictionary<(PlayerActivity Host, PlayerActivity Timeline), int> pairs = [];
        int printed = 0;
        (int Props, int WithSpeed, int Unheld, int NotPlayer, int NotUpdated, int Steps) controls = default;

        for (double tick = 1d; tick < timeline.LastTick && !playback.Host.Stopped; tick += 0.3 + (1.9 * phase))
        {
            phase = (phase + 0.6180339887) % 1d;
            controls.Steps++;
            props.Clear();
            moments.PlayersAt(tick, props);

            foreach (ScenePlayer prop in props)
            {
                controls.Props++;
                if (!prop.Conditions.Has(PlayerConditions.Taunting) && prop.CustomModel is null &&
                    prop.EntityIndex != timeline.RecorderEntityIndex)
                {
                    hosting.Eligible++;
                }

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
        output.WriteLine("  host activities: " + Counts(hostActivities));
        output.WriteLine("  timeline activities: " + Counts(timelineActivities));
        output.WriteLine("  disagreements (host/timeline): " + string.Join(' ',
            pairs.OrderByDescending(pair => pair.Value).Take(12).Select(pair => $"{pair.Key.Host}/{pair.Key.Timeline}x{pair.Value}")));
    }

    private static string Counts(Dictionary<PlayerActivity, int> counts) =>
        string.Join(' ', counts.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key}x{pair.Value}"));
}
