using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>An item entity's networked econ fields, read once for the host and the look-ahead (D283).</summary>
internal static class ItemFields
{
    /// <summary>`m_iTeamNumber` of the item view (econ_item_view.cpp:205): set with the weapon's team (tf_weaponbase.cpp:5886-5895).</summary>
    internal const string ItemTeamProperty = "DT_ScriptCreatedItem.m_iTeamNumber";

    /// <summary>One item entity as a <see cref="SceneItem"/>, with its quality and `m_bDisguiseWearable` (tf_item_wearable.cpp:33).</summary>
    internal static SceneItem ItemOf(int slot, EntityState item, bool isWeapon) =>
        new(slot, item.ClassName, item.ItemDefinitionIndex(), EconWire(item), isWeapon)
        {
            Quality = item.Integer("DT_ScriptCreatedItem.m_iEntityQuality"),
            Level = item.Integer("DT_ScriptCreatedItem.m_iEntityLevel") ?? 0,
            AccountId = unchecked((uint)(item.Integer("DT_ScriptCreatedItem.m_iAccountID") ?? 0)),
            ItemId = ItemIdOf(item),
            TeamNumber = ItemTeamOf(item),
            IsDisguiseWearable = item.Integer("DT_TFWearable.m_bDisguiseWearable") is > 0,
            ChargeBeginTime = item.Number("DT_PipebombLauncherLocalData.m_flChargeBeginTime")
                ?? item.Number("DT_ParticleCannon.m_flChargeBeginTime") ?? 0f,
            PrimaryAmmoType = item.Integer("DT_LocalWeaponData.m_iPrimaryAmmoType"),
            EffectBarRegenTime = item.Number("DT_LocalTFWeaponData.m_flEffectBarRegenTime") ?? 0f,
            LastFireTime = item.Number("DT_LocalTFWeaponData.m_flLastFireTime") ?? 0f,
            Energy = item.Number("DT_TFWeaponBase.m_flEnergy") ?? 0f,
            KillComboClass = item.Integer("DT_TFWeaponBase.m_nKillComboClass") ?? 0,
            KillComboCount = item.Integer("DT_TFWeaponBase.m_nKillComboCount") ?? 0,
            KnifeExists = item.Integer("DT_TFWeaponKnife.m_bKnifeExists") is > 0,
            KnifeMeltTimestamp = item.Number("DT_TFWeaponKnife.m_flKnifeMeltTimestamp") ?? 0f,
            KnifeRegenerateDuration = item.Number("DT_TFWeaponKnife.m_flKnifeRegenerateDuration") ?? 0f,
            MinicritCharge = item.Number("DT_WeaponChargedSMG.m_flMinicritCharge") ?? 0f,
            RocketPackEnabled = item.Integer("DT_TFWeaponRocketPack.m_bEnabled") is > 0,
            NumCharges = item.Integer("DT_TFPowerupBottle.m_usNumCharges") ?? 0,
            IsBloody = IsBloody(item),
            CampaignState = item.Integer("DT_TFWearableCampaignItem.m_nState") ?? 1,
            FlameThrowerState = item.Integer("DT_WeaponFlameThrower.m_iWeaponState") ?? 0,
            ChargeLevel = item.Number("DT_LocalTFWeaponMedigunData.m_flChargeLevel")
                ?? item.Number("DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel") ?? 0f,
            ChargeRelease = item.Integer("DT_WeaponMedigun.m_bChargeRelease") is > 0,
            ChargeResistType = item.Integer("DT_WeaponMedigun.m_nChargeResistType") ?? 0,
        };

    /// <summary>A katana's `m_bIsBloody` (tf_weapon_sword.cpp:41), false for any other weapon.</summary>
    internal static bool IsBloody(EntityState item) => item.Integer("DT_TFWeaponKatana.m_bIsBloody") is > 0;

    /// <summary>An item entity's wire attribute inputs.</summary>
    /// <remarks>
    /// `INVALID_ITEM_ID` is `(itemid_t)-1` (`econ_item_constants.h:443`): both networked halves all-ones. Never-sent reads
    /// as invalid, which routes an era demo — no econ system at all — to the definition's own attributes at resolve time.
    /// </remarks>
    internal static EconAttributeWire EconWire(EntityState state) =>
        new(
            state.EconAttributes(EconAttributeList.Local),
            state.EconAttributes(EconAttributeList.NetworkedForDemos),
            ItemIdOf(state) != SceneItem.InvalidItemId);

    /// <summary>The wire already held while it says the same, else the new one: what a scene remembers of an item's attributes is keyed by the object.</summary>
    internal static EconAttributeWire? Kept(EconAttributeWire? held, EconAttributeWire? now) =>
        held is not null && now is not null && held.HasValidItemId == now.HasValidItemId
        && held.Local.SequenceEqual(now.Local) && held.NetworkedForDemos.SequenceEqual(now.NetworkedForDemos)
            ? held
            : now;

    /// <summary>The item view's `m_iTeamNumber`, `TF_TEAM_RED` (econ_item_view.cpp:264) when unsent.</summary>
    internal static int ItemTeamOf(EntityState state) => state.Integer(ItemTeamProperty) ?? 2;

    /// <summary>`GetItemID()`: the two networked halves, or `INVALID_ITEM_ID` when either is unsent.</summary>
    internal static ulong ItemIdOf(EntityState state) =>
        state.Integer("DT_ScriptCreatedItem.m_iItemIDHigh") is { } high && state.Integer("DT_ScriptCreatedItem.m_iItemIDLow") is { } low
            ? unchecked(((ulong)(uint)high << 32) | (uint)low)
            : SceneItem.InvalidItemId;
}
