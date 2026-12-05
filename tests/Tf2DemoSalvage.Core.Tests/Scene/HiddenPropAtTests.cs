using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A no-draw entity's prop, built on demand for the moment's hidden pass (B903).</summary>
/// <remarks>
/// **Only a no-draw entity answers.** A holstered weapon carries `EF_NODRAW` and is in no prop list, yet a crit glow on it
/// reads its hitboxes (`particlesystemquery.cpp:392-462`), so the moment asks for it by index. A drawn entity is already in
/// the props, and answering for it too would pose it twice.
/// </remarks>
public sealed class HiddenPropAtTests
{
    private const int Weapon = 30;

    /// <remarks>
    /// **Out of the PVS answers too** (review 12, Fable): dormancy only stops a glow's emission, and its live particles keep
    /// simulating and reading the weapon's hitboxes (`CParticleCollection::Simulate` never reads the dormant flag,
    /// docs/findings/79), so the fade is drawn on the weapon's bones.
    /// </remarks>
    [TestCase(true, false, true)]
    [TestCase(false, false, false)]
    [TestCase(true, true, true)]
    public void HiddenPropAt_AnEntityDrawnOrNot_AnswersWhenNoDrawOrOutOfThePvs(bool hidden, bool outOfPvs, bool answers)
    {
        DemoTimeline timeline = DemoTimeline.ForTracks([Track(hidden, outOfPvs)]);

        SceneProp? prop = timeline.HiddenPropAt(Weapon, 10);

        prop?.EntityIndex.ShouldBe(Weapon);
        (prop is not null).ShouldBe(answers);
    }

    [Test]
    public void HiddenPropAt_AnIndexWithNoTrack_IsNull() =>
        DemoTimeline.ForTracks([Track(hidden: true)]).HiddenPropAt(Weapon + 1, 10).ShouldBeNull();

    /// <remarks>**Built once while its pose and facts hold**: the moment asks every frame, and an unchanged answer is reused.</remarks>
    [Test]
    public void HiddenPropAt_AskedAgainAtAnUnchangedPose_ReturnsTheSameProp()
    {
        DemoTimeline timeline = DemoTimeline.ForTracks([Track(hidden: true)]);

        SceneProp? first = timeline.HiddenPropAt(Weapon, 10);

        first.ShouldNotBeNull();
        timeline.HiddenPropAt(Weapon, 15).ShouldBeSameAs(first);
    }

    /// <remarks>
    /// **Decoded from a recording, the hidden prop is a holstered weapon of its owner**, which is what the moment asks it to
    /// be before posing it (`WeaponVisibility.IsHolstered`: a weapon state other than active, and an owner). A bone-merged,
    /// `EF_NODRAW`, carried weapon owned by entity 3; the control is the same weapon active and drawn, which is in the props.
    /// </remarks>
    [Test]
    public void HiddenPropAt_ADecodedNoDrawCarriedWeapon_IsItsOwnersHolsteredWeapon()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticWeapon.DemoOfStates(3, (100, EntityState.WeaponCarried, BoneMergeNoDraw), (200, EntityState.WeaponCarried, BoneMergeNoDraw)));

        SceneProp? prop = timeline.HiddenPropAt(SyntheticWeapon.WeaponEntityIndex, 150);

        prop.ShouldNotBeNull();
        (prop.WeaponState, prop.OwnedBy).ShouldBe(((int?)EntityState.WeaponCarried, (int?)3));
        timeline.HiddenPropAt(SyntheticWeapon.WeaponEntityIndex, 160).ShouldBeSameAs(prop, "nothing changed from 150 to 160");
    }

    /// <remarks>
    /// **The props and the hidden pass never both hold the weapon, nor both miss it**, across a holster and a draw: the
    /// props ask the interpolated sample's `Hidden` and this asks the last stated pose, and a tick where the two routes
    /// disagreed would pose the weapon twice or not at all (review 10). Drawn 100-199, holstered no-draw 200-299, drawn from
    /// 300; every quarter tick from 100 to 400 asked through both, interpolating and not (review 11); stated
    /// hidden at exactly the 400 quarter ticks from 200 to 299.75 (review 12).
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void HiddenPropAt_AcrossAHolsterAndADraw_AnswersExactlyWhenThePropsLeaveTheWeaponOut(bool interpolating)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticWeapon.DemoOfStates(
                3,
                (100, EntityState.WeaponActive, BoneMerge),
                (200, EntityState.WeaponCarried, BoneMergeNoDraw),
                (300, EntityState.WeaponActive, BoneMerge)));
        List<SceneProp> props = [];
        List<double> both = [];
        List<double> neither = [];
        int hiddenTicks = 0;

        for (double tick = 100; tick <= 400; tick += 0.25)
        {
            timeline.PropsAt(tick, props, interpolating: interpolating);
            bool inProps = props.Exists(prop => prop.EntityIndex == SyntheticWeapon.WeaponEntityIndex);
            bool hidden = timeline.HiddenPropAt(SyntheticWeapon.WeaponEntityIndex, tick) is not null;
            hiddenTicks += hidden ? 1 : 0;

            if (inProps && hidden)
            {
                both.Add(tick);
            }
            else if (!inProps && !hidden)
            {
                neither.Add(tick);
            }
        }

        both.ShouldBeEmpty("ticks the weapon would be posed twice");
        neither.ShouldBeEmpty("ticks the weapon would be posed nowhere");
        hiddenTicks.ShouldBe(400, "the control: holstered 200-299.75, the hidden route answers at each quarter tick");
    }

    private const int BoneMerge = 0x001; // EF_BONEMERGE, const.h

    private const int BoneMergeNoDraw = BoneMerge | 0x020; // and EF_NODRAW

    private static ScenePropTrack Track(bool hidden, bool outOfPvs = false)
    {
        ScenePropTrack weapon = new(Weapon, "models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", 5);
        weapon.Add(0, new ScenePose { Hidden = hidden, OutOfPvs = outOfPvs });
        return weapon;
    }
}
