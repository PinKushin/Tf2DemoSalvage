using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What <see cref="DemoMoments"/> answers from the host that is not a plain pass-through.</summary>
public sealed class DemoMomentsTests
{
    /// <summary>
    /// A demo whose server holds every holiday off from tick 1 and forces <paramref name="holiday"/> at tick 10:
    /// `tf_force_holidays_off` is read before the calendar, so tick 5 answers no on any date (B848 review 1, Fable).
    /// </summary>
    private static byte[] HolidayForcedAtTen(int holiday) =>
        Core.Tests.SyntheticPlayer.DemoOfOnePlayerWithMessagesAt(
            (1, [new Core.Net.SetConVarMessage([new("tf_force_holidays_off", "1")])]),
            (10, [new Core.Net.SetConVarMessage(
                [new("tf_force_holidays_off", "0"), new("tf_forced_holiday", holiday.ToString(CultureInfo.InvariantCulture))])]),
            (20, []));

    /// <remarks>
    /// **The holiday vision reads the server's ConVars as of its tick** (B848), as the client applies each `net_SetConVar`
    /// as its packet is read: holidays off until tick 10, then Halloween forced, so tick 5 has no flag and tick 15 has it,
    /// whatever the date (review 1, Fable: the calendar control failed on Halloween and full-moon days).
    /// </remarks>
    [Test]
    public void HolidayVisionFlags_BeforeAndAfterTheServerForcedHalloween_FollowsEachTick()
    {
        DemoMoments moments = OpenedDemo.Moments(HolidayForcedAtTen(2));
        using DemoPlayback playback = moments.Playback;

        moments.Run(5d, playing: true);
        int before = moments.HolidayVisionFlags;
        moments.Run(15d, playing: true);

        (before, moments.HolidayVisionFlags).ShouldBe((0, VisionVisibility.HalloweenFlag));
    }

    /// <remarks>
    /// **A match group's description overrides the ConVar** (B848 review 1, Fable): `IsFixedWeaponSpreadEnabled` takes
    /// `BUsesFixedWeaponSpread()` whenever `GetMatchGroupDescription` finds one (`tf_fx_shared.cpp:419-423`). Only the ladder
    /// description sets it (`tf_match_description_comp.cpp:42`), which 6v6 ladder (2) and the event placeholder (8) use;
    /// MvM (0, 1) and casual 12v12 (7) keep the base's false (`tf_match_description.h:167`); a group nothing registers,
    /// and invalid (-1), has none and leaves the ConVar.
    /// </remarks>
    [TestCase(2, false, true)]
    [TestCase(8, false, true)]
    [TestCase(0, true, false)]
    [TestCase(1, true, false)]
    [TestCase(7, true, false)]
    [TestCase(5, true, true)]
    [TestCase(-1, true, true)]
    [TestCase(-1, false, false)]
    public void FixedWeaponSpreadFor_AMatchGroup_OverridesTheConVarWhereItHasADescription(int group, bool conVar, bool expected) =>
        DemoMoments.FixedWeaponSpreadFor(group, conVar).ShouldBe(expected);

    /// <remarks>
    /// **The wiring, which is the only level that could catch this one** (B395).
    /// `RagdollBodygroupConformanceTests` proves `RagdollProps.Fill` computes a corpse's
    /// `m_nBody` when it is handed an appearance and a part table; it says nothing about whether
    /// anything ever hands them over. A supplier nobody sets is exactly the shape this project has
    /// shipped three no-ops through, every one with a green suite
    /// (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
    ///
    /// **Both suppliers are read through the source's own `PropsInto`**, so the assertion fails if
    /// either is dropped on the way to `Fill` — which is the hop that has no other test.
    /// </remarks>
    [Test]
    public void PropsInto_ForACorpse_HandsTheAppearanceAndPartTableToTheBodygroupPass()
    {
        DemoMoments moments = OpenedDemo.Moments(Core.Tests.SyntheticPlayer.DemoOfACorpse(
            5, string.Empty, gear: true, corpseLater: [(110, Core.Schema.EntityUpdateType.Leave)]));
        using DemoPlayback playback = moments.Playback;
        moments.ClassModels = () => _ => "models/player/medic.mdl";
        moments.Appearance = () => new HidesTheHead();
        moments.Bodygroups = () => new OnePart();
        moments.Run(103d, playing: true);

        List<SceneProp> scene = [];
        moments.PropsInto(scene);
        scene.RemoveAll(static prop => prop.EntityIndex < RagdollProps.FirstCorpseEntityIndex);

        // **The corpse itself, which `RagdollProps.Fill` appends before its wearables.**
        scene.ShouldNotBeEmpty("the corpse should have been drawn at all");

        scene[0].Pose.Body.ShouldBe(
            HeadGroup,
            "neither supplier reached RagdollProps.Fill, so every corpse draws at body 0");
    }

    /// <summary>The part it hides, and so the body a corpse wearing it must have.</summary>
    private const int HeadGroup = 2;

    private sealed class HidesTheHead : IPlayerAppearance
    {
        /// <inheritdoc/>
        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) =>
            itemDefinitionIndex == 30
                ? new ItemBodygroups(new Dictionary<string, int>(), false, HeadGroup, 1)
                : ItemBodygroups.None;

        /// <inheritdoc/>
        public string? ModelOf(int playerClass) => null;

        /// <inheritdoc/>
        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => null;


        /// <inheritdoc/>
        public string? Hands(int playerClass) => null;

        /// <inheritdoc/>
        public SceneTaunt? TauntForScene(string scene) => null;
    }

    private sealed class OnePart : IModelBodygroups
    {
        /// <inheritdoc/>
        public int FindBodygroup(string modelPath, string group) => -1;

        /// <inheritdoc/>
        public int SetBodygroup(string modelPath, int group, int value, int body) =>
            group < 0 ? body : body + group;
    }
}
