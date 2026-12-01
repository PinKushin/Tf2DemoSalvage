using System;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The checkpoint pass culls with the demo's own camera** (D272, the owner's pick): what only a bone setup writes — a
/// minigun's barrel spin (`CTFMinigun::StandardBlendingRules`, `tf_weapon_minigun.cpp:1068`) and a missing sequence's reset
/// (`c_baseanimating.cpp:1967-1970`) — is kept by the pass as that camera drew it, and a seek watched with that camera lands
/// on the playthrough's; any other camera rebuilds it over the window with its own.
/// </summary>
/// <remarks>
/// One client-side-animated minigun prop spinning from its first tick, its wire sequence 1 from tick 200 (its one-sequence
/// model lacks it), seen by the demo's camera until 450 and turned away from after: so the spin and the reset are made
/// before the target's window (467-600) and no frame of the window advances them. Through `FramePresenter`'s seek, playing,
/// against a playthrough one frame a tick under the same camera; the pass on its own thread over its own timeline.
/// </remarks>
public sealed class DemoCameraSeekTests
{
    private const int Target = 600;

    private const int TurnsAway = 450;

    private static readonly byte[] Bytes = SyntheticProp.Demo(
        clientSideAnimation: true,
        [.. Enumerable.Range(1, 700).Select(static tick => (tick, tick >= 200 ? 1 : 0, 0, 0))]);

    /// <summary>The demo's own camera: behind the prop looking at it, then turned around.</summary>
    private static readonly FreeCamera Sees = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    private static readonly FreeCamera Away = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 180f, 0f), Aspect = 16f / 9f };

    /// <summary>The control's camera: the same path a unit to the side, which draws the same and is not the demo's.</summary>
    private static readonly FreeCamera SeesBeside = new() { Origin = (-400f, 1f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    private static readonly FreeCamera AwayBeside = new() { Origin = (-400f, 1f, 40f), Angles = (0f, 180f, 0f), Aspect = 16f / 9f };

    private static FreeCamera DemoCamera(double tick) => tick < TurnsAway ? Sees : Away;

    private static DemoShot Shot(double tick) => new(DemoCamera(tick), FirstPerson: false, Followed: null);

    /// <summary>
    /// Watched with the demo's camera, a seek to 600 lands the playthrough's barrel (velocity 20, the playthrough's angle) and
    /// its sequence reset, restored from the pass's checkpoint at 399 and stepped on by the light ticks under that camera.
    /// The controls: the pass kept the playthrough's state; a seek watched with another camera lands with no spin and no
    /// reset, since its window draws neither.
    /// </summary>
    [Test]
    public void Seek_WatchedWithTheDemosCamera_LandsThePlaythroughsBarrelAndReset()
    {
        string played = Playthrough(out string at399);

        played.ShouldContain($"barrels {SyntheticProp.PropEntityIndex}=(20, ", Case.Sensitive, "the control: spun up before the window");
        played.ShouldContain($"resets {SyntheticProp.PropEntityIndex}=(1, ", Case.Sensitive, "the control: reset before the window");

        using CheckpointPass pass = new(DemoTimeline.Build(Bytes), static _ => Pipe(DemoTimeline.Build(Bytes)).Posing with { Camera = Shot }, NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();
        pass.Into.FingerprintAt(399)?.Models.ShouldBe(at399, "the pass keeps what the playthrough has at 399");

        Seek(pass, DemoCamera).ShouldBe(played);

        string other = Seek(pass, static tick => tick < TurnsAway ? SeesBeside : AwayBeside);

        other.ShouldNotBe(played, "the control: another camera's seek rebuilds over the window, which draws nothing");
        other.ShouldNotContain($"barrels {SyntheticProp.PropEntityIndex}=", Case.Sensitive);
        other.ShouldNotContain($"resets {SyntheticProp.PropEntityIndex}=", Case.Sensitive);
    }

    /// <summary>The playthrough one frame a tick to the target, under the demo's camera: the models' kept state there, and at 399.</summary>
    private static string Playthrough(out string at399)
    {
        Pipeline played = Pipe(DemoTimeline.Build(Bytes));

        played.Moment.EntitiesOnly = true;
        played.Moments.PreRolls = true;
        at399 = string.Empty;

        for (int tick = played.Posing.Timeline.FirstTick; tick <= Target; tick++)
        {
            FreeCamera camera = DemoCamera(tick);

            played.Moments.Show(tick, LightStep.View(tick));
            played.Moments.PoseNow(camera.Frustum(), default, eye: camera.Origin);
            played.Models.TakeFiredEvents([]);

            at399 = tick == 399 ? played.Models.Save().Fingerprint() : at399;
        }

        return played.Models.Save().Fingerprint();
    }

    /// <summary>A seek to the target through `FramePresenter`, playing, following the pass, watched with <paramref name="watched"/>.</summary>
    private static string Seek(CheckpointPass pass, Func<double, FreeCamera> watched)
    {
        Pipeline pipe = Pipe(pass.Serves);
        FramePresenter frames = new(
            pipe.Models,
            pipe.Moment,
            pipe.Moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            NullLogger.Instance,
            NullLogger.Instance,
            NullLogger.Instance)
        {
            CameraAt = watched,
            DemoCameraAt = Shot,
        };

        pipe.Moment.EntitiesOnly = true;
        frames.Follow(pass);

        ViewFrame Frame(double shown) =>
            new(pass.Serves, null, null, (int)shown, shown, true, false, null, 1280, 720, 0.016f, pass.Serves.IntervalPerTick, true, true, true, 2048, 50);

        frames.ShowMomentOver(
            Frame(Target),
            Target,
            null,
            shown =>
            {
                pipe.Moments.Show(shown, LightStep.View((int)shown));
                return Frame(shown);
            },
            jumps: 1);

        FreeCamera landing = watched(Target);

        pipe.Moments.PoseNow(landing.Frustum(), default, eye: landing.Origin);

        return pipe.Models.Save().Fingerprint();
    }

    private static Pipeline Pipe(DemoTimeline timeline)
    {
        EntityModelSet models = new() { Geometry = static _ => Minigun() };
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };

        moments.Hear(models);

        return new Pipeline(models, moment, moments, new Posing(timeline, models, moment, moments));
    }

    /// <summary>A one-sequence model with a barrel bone, as `MinigunBarrelWiringTests.Frames` builds it.</summary>
    private static PropModels.ModelFrames Minigun() =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new System.Collections.Generic.Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("weapon_bone", "barrel"))
        {
            // Bounds, so a camera turned away culls it (an empty box never culls).
            HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        };

    private sealed record Pipeline(EntityModelSet Models, MomentScene Moment, MomentPresenter Moments, Posing Posing);
}
