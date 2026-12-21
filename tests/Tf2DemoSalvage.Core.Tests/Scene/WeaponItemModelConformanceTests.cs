using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A weapon's model comes from its ITEM, so a weapon that networks no model index still has one.
/// </summary>
/// <remarks>
/// `C_TFWeaponBase::GetWorldModelIndex` (`tf_weaponbase.cpp:3557-3635`) takes `GetWorldModel()`, the item's, over whatever
/// the wire's `m_iWorldModelIndex` says; the branches are `WeaponWorldModelBranchConformanceTests`'. Measured on the owner's
/// `cp_fulgur` recording: some medi guns and miniguns network no model at all and still state their item, 211 being the
/// stock Medi Gun. Without an install Core can only carry the item outward, which is what is asserted here (D38).
/// </remarks>
public sealed class WeaponItemModelConformanceTests
{
    /// <summary>The stock Medi Gun's item definition index.</summary>
    private const int MediGun = 211;

    [Test]
    public void PropsAt_AWeaponWhoseItemNoInstallNames_IsNotDrawn()
    {
        // `C_BaseEntity::ShouldDraw` needs a model: with no install to name the item's, there is none.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticWeapon.Demo(
            item: MediGun, worldModelIndex: null, ownerEntity: 3));

        timeline.PropsAt(timeline.LastTick)
            .ShouldNotContain(prop => prop.EntityIndex == SyntheticWeapon.WeaponEntityIndex);
    }

    [Test]
    public void Build_AWeaponWithNoModelIndex_CarriesItsItemOutward()
    {
        // Core cannot read `items_game.txt` and must not try; what it owes the Scene layer is the
        // item number, which is the whole of what the engine needs to name the model.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticWeapon.Demo(
            item: MediGun, worldModelIndex: null, ownerEntity: 3));

        timeline.PropAt(timeline.LastTick, SyntheticWeapon.WeaponEntityIndex)
            .ShouldNotBeNull()
            .ItemDefinitionIndex
            .ShouldBe(MediGun);
    }
}
