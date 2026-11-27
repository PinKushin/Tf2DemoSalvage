using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A follower leaves the interpolation list at its first interpolate (B891 review 13, Haiku): `BaseInterpolatePart1`
/// returns `INTERPOLATE_STOP` after `MoveToLastReceivedPosition()` for `IsFollowingEntity()`, with `bNoMoreChanges` already
/// 1 (`c_baseentity.cpp:2838-2850`), before `Interp_Interpolate` reads any variable; `IsFollowingEntity` is `EF_BONEMERGE`,
/// `MOVETYPE_NONE` and a move parent (`:3176-3179`).
/// </summary>
public sealed class FollowerMotionConformanceTests
{
    /// <summary>
    /// The origin X 50 latched at every update 0-60 (simulation time the tick), so the pair's newer is never the head and
    /// an interpolated entity never settles (`interpolatedvar.h:865`). Bone-merged, parented and `MOVETYPE_NONE`: asked at
    /// 60, not changing. The controls: the same track not bone-merged, and bone-merged with `MOVETYPE_NOCLIP` (8), are
    /// changing.
    /// </summary>
    /// <param name="boneMerged">Whether `EF_BONEMERGE` is set.</param>
    /// <param name="moveType">The wire's move type.</param>
    /// <param name="changing">What `Motion` must answer at 60.</param>
    [TestCase(true, 0, false)]
    [TestCase(false, 0, true)]
    [TestCase(true, 8, true)]
    public void Motion_ABoneMergedFollowerLatchingEveryTick_IsOffTheList(bool boneMerged, int moveType, bool changing)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/player/items/all_class/all_halo.mdl")
        {
            AttachedTo = 1,
            BoneMerged = boneMerged,
            MoveType = moveType,
        };

        for (int tick = 0; tick <= 60; tick++)
        {
            track.Add(tick, new ScenePose { X = 50f }, appliedAt: tick, animationAppliedAt: tick);
            track.Stamp(tick);
        }

        track.Motion(60, blend: true, track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(60)), null)
            .Changing.ShouldBe(changing);
    }
}
