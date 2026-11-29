using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// **B245's own specimen, on the keep path** (B880 review 8): the bonesaw's re-entries draw the state its buffer states.
/// </summary>
/// <remarks>
/// Entity 1138 (`CTFBonesaw`) of `tf2-2026-pub-pov-clean` re-enters the visible set at 8317 and 10901 (B245). Review 7
/// forgot it there, on the premise that this reader holds no `CTFBonesaw` baseline (B896); through the timeline's route
/// it does, and the `reentry-fields` probe traces each re-entry's `m_iState` to its baseline: 1,
/// `WEAPON_IS_CARRIED_BY_PLAYER` (`basecombatweapon_shared.h`). `CL_CopyNewEntity` keeps the object and decodes that
/// baseline into it (engine.dll x64 PE stamp `0x6AC41507`, `FUN_180088f40`), so the state is 1, not the ACTIVE 2 a
/// re-entry that kept an unrestated field would hold, nor the 0 review 7's forget gave when the field was missing.
///
/// **The control is the same entity at 21687**, where the WIRE states 2 (probe trace): the instrument reads an active,
/// drawn weapon when there is one.
///
/// **What this pins is the ROUTE, not the keep rule** (B880 review 9, all four reviewers): at 8317 and 10901 the buffer
/// STATES `m_iState`, so a keeping and a forgetting reader agree, and only a reader that lost the block's baseline
/// (B896's premise) or decoded the wire alone fails here — the second is the sabotage that reddened it. The keep rule —
/// a field neither buffer states keeps the object's earlier, different value — is held by the synthetic cases, where the
/// value is the test's own: `ReentryPreservesStateTests.Apply_AReEntryOmittingAField_KeepsItOnTheSameObject` and the
/// time twins in `SimulationTimeConformanceTests`. A real-bytes case for it was not found: on this specimen every
/// re-entry's kept fields (`m_PredictableID`, `m_bIsPlayerSimulated`, `m_flCycle`, `m_flAnimTime`, `m_nActiveWpnClip`)
/// either hold the value forgetting gives — the cycle, 0 on all 10,740, *measured* (review 8) — or, *interpolated* and not
/// checked field by field, reach no `ScenePose` field; `m_flAnimTime` reaches only the latch clock.
/// </remarks>
public sealed class ReentryWeaponStateCorpusTests
{
    /// <summary>B245's specimen, lcor.</summary>
    private const string Specimen = "tf2-2026-pub-pov-clean";

    /// <summary>The bonesaw (B245).</summary>
    private const int Bonesaw = 1138;

    /// <param name="tick">A re-entry of the bonesaw.</param>
    /// <param name="expected">The `m_iState` its buffer states there.</param>
    /// <param name="hidden">Whether it is hidden there: a holstered weapon is `EF_NODRAW`, so `PropsAt` leaves it out.</param>
    [TestCase(8317, 1, true)]
    [TestCase(10901, 1, true)]
    [TestCase(21687, 2, false)]
    public void Held_TheBonesawAtAReEntry_CarriesTheStateItsBufferStates(int tick, int expected, bool hidden)
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo(Specimen));

        // **The pose production recorded at the re-entry**, read off its track rather than off a drawn frame: carried
        // (1), the weapon is `EF_NODRAW` and no frame draws it — the engine's answer too — so `PropsAt` cannot see it.
        ScenePose pose = timeline.TrackFor(Bonesaw, tick).ShouldNotBeNull($"entity {Bonesaw}'s track at {tick}")
            .Held(tick).ShouldNotBeNull($"entity {Bonesaw}'s pose at {tick}");

        pose.WeaponState.ShouldBe(expected, $"entity {Bonesaw} at its re-entry at {tick}");
        pose.Hidden.ShouldBe(hidden, $"entity {Bonesaw} at {tick}");
    }
}
