using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>The skin an item is drawn with: `GetSkin()` of its class, over what the item schema says of it (B1002).</summary>
/// <remarks>
/// **Asked of the item and not read off the wire**, because the engine does: a styled weapon — an Australium's gold — keeps
/// `m_nSkin` 0 on the wire, and its style says family 8 or 9. Every rule takes `CEconItemView::GetSkin( iTeam, bViewmodel )`
/// (`econ_item_view.cpp:975`) and falls to the team's own family where that says -1.
/// </remarks>
/// <param name="weapons">What the item schema and the weapon scripts say.</param>
public sealed class ItemSkin(WeaponModels weapons)
{
    /// <summary>The server class of a katana, the one weapon with a `GetSkinOverride` of its own.</summary>
    public const string KatanaClass = "CTFKatana";

    /// <summary>The server class of every canteen.</summary>
    public const string PowerupBottleClass = "CTFPowerupBottle";

    /// <summary>The server class of a campaign's coin or badge.</summary>
    public const string CampaignItemClass = "CTFWearableCampaignItem";

    /// <summary>`WEARABLE_NUM_SKINS` (`tf_wearable_campaign_item.h:32`): the families one style has.</summary>
    private const int CampaignSkinsPerStyle = 4;

    /// <summary>`INVALID_STYLE_INDEX` in the `style_index_t` byte: past every campaign model's families, so its first is drawn.</summary>
    private const int InvalidStyle = 255;

    private readonly AttributeHooks? _hooks = weapons.Items is { } schema ? new AttributeHooks(schema) : null;

    /// <summary>The skin a prop is drawn with.</summary>
    /// <param name="prop">The prop.</param>
    /// <param name="props">The moment's props, for the weapon a wearable is associated with.</param>
    /// <param name="players">The moment's players, for its owner.</param>
    /// <returns>A skin family. A model without it draws its first.</returns>
    /// <remarks>
    /// Anything but a weapon or a wearable keeps its own: a player, a corpse's gear (<see cref="Corpse"/>) and a view model
    /// (<see cref="ViewModel"/>) were asked when they were made. So does an item whose owner this moment does not hold.
    /// </remarks>
    public int Of(SceneProp prop, IReadOnlyList<SceneProp> props, IReadOnlyList<ScenePlayer> players)
    {
        ArgumentNullException.ThrowIfNull(prop);
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(players);

        if (prop.FirstPerson || (prop.WeaponState is null && !prop.TfWearable))
        {
            return prop.Pose.Skin;
        }

        // `if ( !pPlayer ) return 0;`, both classes.
        if ((prop.OwnedBy ?? prop.AttachedTo) is not { } ownedBy)
        {
            return 0;
        }

        if (PlayerLookup.Of(players, ownedBy) is not { } owner)
        {
            return prop.Pose.Skin;
        }

        // "We only show disguise weapon to the enemy team when owner is disguised", in both.
        int team = (Disguise.IsDisguisedToUs(owner) ? owner.DisguiseTeam : owner.Team) ?? 0;

        return prop.WeaponState is null ? Wearable(prop, props, owner, team) : Weapon(prop, owner, team);
    }

    /// <summary>`CTFWeaponBase::GetSkin` (`tf_weaponbase.cpp:4882-4958`).</summary>
    private int Weapon(SceneProp prop, ScenePlayer owner, int team)
    {
        if (string.Equals(prop.ClassName, KatanaClass, StringComparison.Ordinal) && ItemOf(prop, owner) is { IsBloody: true })
        {
            return BloodyKatana(owner.Team);
        }

        return weapons.ItemSkin(prop.ItemDefinitionIndex, prop.Econ, team, viewModel: false) ?? PlayerSkin.ForTeam(team);
    }

    /// <summary>
    /// `CTFKatana::GetSkinOverride` (`tf_weapon_sword.cpp:605-616`): the owner's own team, whatever his disguise. *Not
    /// modeled:* its `!UTIL_IsLowViolence()`, a build of the game this viewer has no setting for.
    /// </summary>
    private static int BloodyKatana(int? team) => team == SceneTeams.Red ? 2 : 3;

    /// <summary>`CTFWearable::GetSkin` (`tf_item_wearable.cpp:627-674`), under its two classes that override it.</summary>
    private int Wearable(SceneProp prop, IReadOnlyList<SceneProp> props, ScenePlayer owner, int team)
    {
        if (ItemOf(prop, owner) is { } item && ByClass(prop.ClassName, item, owner.OwnAttributes) is { } own)
        {
            return own;
        }

        // The weapon it is associated with, first.
        if (prop.WeaponAssociatedWith is { } weapon)
        {
            for (int index = 0; index < props.Count; index++)
            {
                if (props[index] is { } held && held.EntityIndex == weapon.Entity
                    && weapons.ItemSkin(held.ItemDefinitionIndex, held.Econ, team, viewModel: false) is { } skin)
                {
                    return skin;
                }
            }
        }

        return Worn(prop.ItemDefinitionIndex, prop.Econ, prop.TeamNumber ?? team);
    }

    /// <summary>The two wearables that answer for themselves; null for any other, and for the base canteen.</summary>
    private int? ByClass(string? className, SceneItem item, IReadOnlyList<EconAttributeValue>? ownerAttributes) => className switch
    {
        // `CTFWearableCampaignItem::GetSkin` (`tf_wearable_campaign_item.cpp:103-114`): `s_WearableStateInfos[ m_nState ]`'s
        // offset (`:43-58`) into its style's four.
        CampaignItemClass => Math.Clamp(item.CampaignState, 0, CampaignSkinsPerStyle - 1)
            + ((weapons.ItemStyle(item.DefinitionIndex, item.Wire) ?? InvalidStyle) * CampaignSkinsPerStyle),

        // `CTFPowerupBottle::GetSkin` (`tf_item_powerup_bottle.cpp:677-685`): empty or filled and never the team, except the
        // base canteen, `set_weapon_mode` 1, which is `BaseClass::GetSkin()` (B523). *Not built:* `GetWorldModelIndex`'s
        // swap of the base canteen's model while it holds a charge (`:647-674`), Mann vs. Machine alone.
        PowerupBottleClass when WeaponMode(item, ownerAttributes) != 1 => item.NumCharges > 0 ? 1 : 0,
        _ => null,
    };

    /// <summary>`CALL_ATTRIB_HOOK_INT( iMode, set_weapon_mode )` on an item.</summary>
    private int WeaponMode(SceneItem item, IReadOnlyList<EconAttributeValue>? ownerAttributes) =>
        AttributeHooks.RoundFloatToInt(_hooks?.OnOwnedItem(ownerAttributes, item, "set_weapon_mode", 0f) ?? 0f);

    /// <summary>`CEconWearable::GetSkin` (`econ_wearable.cpp:156-168`): its item's, else 0 for red and 1 for anyone else.</summary>
    private int Worn(int? item, EconAttributeWire? econ, int team) =>
        weapons.ItemSkin(item, econ, team, viewModel: false) ?? (team == SceneTeams.Red ? 0 : 1);

    /// <summary>The skin a corpse's copy of a wearable keeps: `pAttachment->m_nSkin = pItem->GetSkin()` (`c_tf_player.cpp:10239`).</summary>
    /// <param name="worn">The wearable, as it stood when the body dropped.</param>
    /// <param name="corpseTeam">The corpse's team, for a wearer who was not held.</param>
    /// <returns>A skin family.</returns>
    public int Corpse(SceneWornItem worn, int corpseTeam)
    {
        int team = worn.WearerTeam ?? corpseTeam;
        int own = worn.OwnTeam ?? team;

        if (worn.Item is not { } item)
        {
            return Worn(worn.ItemDefinitionIndex, null, own);
        }

        return ByClass(item.ClassName, item, worn.WearerAttributes)
            ?? (worn.AssociatedWeapon is { } weapon ? weapons.ItemSkin(weapon.DefinitionIndex, weapon.Wire, team, viewModel: false) : null)
            ?? Worn(item.DefinitionIndex, item.Wire, own);
    }

    /// <summary>`CTFViewModel::GetSkin` (`tf_viewmodel.cpp:362-398`), a player's hands included.</summary>
    /// <param name="held">The view model.</param>
    /// <param name="owner">Its owner, or null when this moment does not hold him.</param>
    /// <returns>A skin family.</returns>
    public int ViewModel(SceneViewmodel held, ScenePlayer? owner)
    {
        if (held.WeaponClassName is not { } weapon || owner is not { } player)
        {
            return held.Skin;
        }

        int team = player.Team ?? 0;

        if (weapons.ItemSkin(held.WeaponItem, held.WeaponEcon, team, viewModel: true) is { } skin)
        {
            return skin;
        }

        // Its switch has red and blue alone, so any other team keeps `m_nSkin`.
        return team is SceneTeams.Red or SceneTeams.Blu && weapons.HasTeamSkinsViewmodel(weapon, player.PlayerClass)
            ? PlayerSkin.ForTeam(team)
            : held.Skin;
    }

    /// <summary>The `c_` weapon in the hands: `GetSkinOverride()`, else the view model's own (`econ_entity.cpp:910-938`, `:1190-1197`).</summary>
    /// <param name="held">The view model.</param>
    /// <param name="owner">Its owner, or null when this moment does not hold him.</param>
    /// <returns>A skin family.</returns>
    public int Attachment(SceneViewmodel held, ScenePlayer? owner) =>
        held.WeaponIsBloody && owner is { } player ? BloodyKatana(player.Team) : ViewModel(held, owner);

    /// <summary>The player's record of the item a prop is.</summary>
    private static SceneItem? ItemOf(SceneProp prop, ScenePlayer owner)
    {
        IReadOnlyList<SceneItem> items = owner.Items ?? [];

        // By index: this runs per item a frame, and an enumerator of the interface is an object.
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index].EntityIndex == prop.EntityIndex)
            {
                return items[index];
            }
        }

        return null;
    }
}
