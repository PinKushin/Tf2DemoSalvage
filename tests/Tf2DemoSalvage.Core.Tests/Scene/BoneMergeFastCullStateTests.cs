using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Reading <c>EF_BONEMERGE_FASTCULL</c> (0x080, <c>const.h:291</c>) off <c>m_fEffects</c> — the wire's half of whether a
/// bone-merged entity stands at its parent's centre (B69). The class half is <c>SchemaClasses.BoneMergesItself</c>.
/// </summary>
public sealed class BoneMergeFastCullStateTests
{
    [Test]
    public void IsBoneMergeFastCull_EffectsCarryingTheBit_IsTrue()
    {
        Entity(effects: 0x001 | 0x080).IsBoneMergeFastCull.ShouldBeTrue();
    }

    /// <summary>The control: <c>EF_BONEMERGE</c> and every other bit without 0x080 is not it.</summary>
    [Test]
    public void IsBoneMergeFastCull_EffectsWithoutTheBit_IsFalse()
    {
        Entity(effects: 0x001 | 0x020 | 0x100).IsBoneMergeFastCull.ShouldBeFalse();
    }

    /// <summary>
    /// **Through the demo to the prop the scene draws**: the wire's bit reaches <c>SceneProp.BoneMergeFastCull</c>
    /// at the tick it was stated, and a later update without it takes it away.
    /// </summary>
    [Test]
    public void PropsAt_AnEntityStatingFastCull_CarriesItOntoTheProp()
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoOfEffects(
            1f / 66.67f, (100, 0x001 | 0x080), (200, 0x001)));

        Prop(played, tick: 150).BoneMergeFastCull.ShouldBeTrue();
        Prop(played, tick: 250).BoneMergeFastCull.ShouldBeFalse("the control: the bit was taken away");
    }

    /// <summary>
    /// **The class half**: a combat weapon that sends no <c>m_fEffects</c> still fast-culls, because
    /// <c>CBaseCombatWeapon::Spawn</c> adds the bit on the client (<c>basecombatweapon_shared.cpp:229</c>).
    /// </summary>
    [Test]
    public void BoneMergeFastCull_AWeaponSendingNoEffects_IsSetByItsClass()
    {
        const int Owner = 2;
        const int Weapon = 50;

        // `EF_BONEMERGE` alone on the wire, so it hangs off its owner and only the class can say fast-cull.
        PlayedDemo played = PlayedDemo.Build(SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Owner, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, team: 2)),
                new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(System.StringComparer.Ordinal)
                {
                    ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(13),
                    ["m_fEffects"] = PropertyValue.FromInt(0x001),
                    // A handle is slot and serial; the fixture gives each entity its slot as its serial.
                    ["m_hOwnerEntity"] = PropertyValue.FromInt(Owner | (Owner << 11)),
                }),
            ],
            [],
            [],
            []));

        SceneProp weapon = played.PropAt(SyntheticEffects.PlayersTick, Weapon).ShouldNotBeNull();
        weapon.BoneMergeFastCull.ShouldBeTrue();
    }

    /// <summary>
    /// The host's `IsFollowingEntity()` reaches the prop (`c_baseentity.cpp:3176-3179`, B1206): merged, of no move type and with a move parent. A map's
    /// `prop_dynamic` can be merged with a parent and be `MOVETYPE_PUSH`, 7 (`props.cpp:228`); an owner is no move parent.
    /// </summary>
    [TestCase(true, 0, true)]
    [TestCase(true, 7, false)]
    [TestCase(false, 0, false)]
    public void Follows_AMergedEntity_AsksItsMoveTypeAndItsMoveParent(bool parented, int moveType, bool follows)
    {
        const int Owner = 2, Weapon = 50, NoHandle = (1 << 21) - 1;

        PlayedDemo played = PlayedDemo.Build(SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Owner, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, team: 2)),
                new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(System.StringComparer.Ordinal)
                {
                    ["m_fEffects"] = PropertyValue.FromInt(0x001),
                    ["m_hOwnerEntity"] = PropertyValue.FromInt(Owner | (Owner << 11)),
                    ["moveparent"] = PropertyValue.FromInt(parented ? Owner | (Owner << 11) : NoHandle),
                    ["movetype"] = PropertyValue.FromInt(moveType),
                }),
            ],
            [],
            [],
            []));

        SceneProp weapon = played.PropAt(SyntheticEffects.PlayersTick, Weapon).ShouldNotBeNull();
        (weapon.BoneMerged, weapon.Follows).ShouldBe((true, follows));
    }

    /// <summary>
    /// **A receive of <c>m_fEffects</c>, not a change of it** (B69 h): the server's flags written back restore a fast-cull
    /// bit the client removed, so the same value sent again dates the prop as surely as a new one; an update without it
    /// does not. The creation is the first, as the client's <c>Spawn</c> sets the bit then.
    /// </summary>
    [Test]
    public void EffectsReceived_AnUpdateResendingTheSameEffects_IsDatedAndOneWithoutThemIsNot()
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoOfEffects(
            1f / 66.67f, (100, 0x081), (200, null), (300, 0x081)));

        Prop(played, tick: 150).EffectsReceived.ShouldBe(100);
        Prop(played, tick: 250).EffectsReceived.ShouldBe(100, "the control: an update without m_fEffects");
        Prop(played, tick: 350).EffectsReceived.ShouldBe(300);
    }

    /// <summary>
    /// **A PVS re-entry writes the server's flags back whether or not its delta names them** (B69 review): entering the PVS
    /// the client decodes the entity's baseline and then the delta into it (<c>CL_CopyNewEntity</c>; the engine is closed, the
    /// order is the documented enter-PVS path, demboyz <c>DemFormat.md</c>), so <c>m_fEffects</c> is received at the re-entry
    /// and a fast-cull bit a created effect removed comes back. The re-entry here carries no <c>m_fEffects</c> of its own.
    /// The control: a plain delta without <c>m_fEffects</c> dates nothing (<see cref="EffectsReceived_AnUpdateResendingTheSameEffects_IsDatedAndOneWithoutThemIsNot"/>).
    /// </summary>
    [TestCase(EntityUpdateType.Enter, 300)]
    [TestCase(EntityUpdateType.Delta, 100)]
    public void EffectsReceived_APvsReEntryWithoutEffectsInItsDelta_IsDated(EntityUpdateType third, int dated)
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoOfEffectUpdates(
            1f / 66.67f,
            (100, 0x081, EntityUpdateType.Enter),
            (200, null, third == EntityUpdateType.Enter ? EntityUpdateType.Leave : EntityUpdateType.Delta),
            (300, null, third)));

        Prop(played, tick: 350).EffectsReceived.ShouldBe(dated);
    }

    /// <summary>
    /// **An item's every update is dated** (B69: a weapon re-decides its particle systems on each, `tf_weaponbase.cpp:3525`);
    /// anything else's is not, so its facts keep only changes.
    /// </summary>
    [Test]
    public void Received_AnItemAndAPlainProp_DatesOnlyTheItem()
    {
        PlayedDemo plain = PlayedDemo.Build(SyntheticPlayer.DemoOfEffects(1f / 66.67f, (100, 0x081), (200, null)));

        Prop(plain, tick: 250).Received.ShouldBeNull("the control: not an item");

        const int Owner = 2;
        const int Weapon = 50;

        PlayedDemo item = PlayedDemo.Build(SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Owner, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, team: 2)),
                new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(System.StringComparer.Ordinal)
                {
                    ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(13),
                    ["m_fEffects"] = PropertyValue.FromInt(0x001),
                    ["m_hOwnerEntity"] = PropertyValue.FromInt(Owner | (Owner << 11)),
                }),
            ],
            [],
            [],
            []));

        item.PropAt(SyntheticEffects.PlayersTick, Weapon).ShouldNotBeNull().Received.ShouldBe(SyntheticEffects.PlayersTick);
    }

    private static SceneProp Prop(PlayedDemo played, int tick)
    {
        List<SceneProp> props = [];
        played.PropsAt(tick, props);

        return props.ShouldHaveSingleItem();
    }

    private static EntityState Entity(int effects)
    {
        EntityState state = new(entityIndex: 4, classId: 1, serialNumber: 1, className: "CTFRocketLauncher");

        state.Set("DT_BaseEntity.m_fEffects", PropertyValue.FromInt(effects));

        return state;
    }
}
