using System;
using System.Globalization;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What an animation event writes on the entity that fired it (B963): `FireEvent`, but the sounds and the effects.</summary>
public sealed partial class ClientEntityList
{
    /// <summary>The Heavy's fists, the one weapon that refuses to be hidden.</summary>
    private const string FistsClass = "CTFFists";

    /// <summary>How many of <see cref="FiredEvents"/> have written what they write.</summary>
    private int _acted;

    /// <summary>
    /// The state half of `FireEvent` for every event fired since the last call. Called as each entity's walk ends, so an
    /// entity simulated after it finds what it wrote, as `SimulateEntities`' own order has it (`cdll_client_int.cpp:2005`).
    /// </summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    private void ActOnFired(float curtime)
    {
        for (; _acted < _fired.Count; _acted++)
        {
            (ClientEntity entity, StudioEvent fired) = _fired[_acted];
            if (entity.IsPlayer)
            {
                PlayerFireEvent(entity, fired.Id, curtime);
            }

            BodygroupEvent(entity, fired);
        }
    }

    /// <summary>`C_BaseAnimating::FireEvent`'s body group events (`c_baseanimating.cpp:4144-4196`), which every class here leaves to it.</summary>
    private static void BodygroupEvent(ClientEntity entity, StudioEvent fired)
    {
        switch (fired.Id)
        {
            case AnimationEventList.EnableBodygroup:
                entity.EditBody(fired.Options, 1);
                break;

            case AnimationEventList.DisableBodygroup:
                entity.EditBody(fired.Options, 0);
                break;

            case AnimationEventList.BodygroupSetValue:
                // `nexttoken` by the space, then `atoi`, 0 for none.
                string[] tokens = fired.Options.Split(' ', 3);
                entity.EditBody(tokens[0], tokens.Length > 1 && int.TryParse(tokens[1], CultureInfo.InvariantCulture, out int value) ? value : 0);
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// `RecalcBodygroupsIfDirty` (`c_tf_player.cpp:6917-6924`) for the owners of what changed: a player's items build his body
    /// from 0 again, so what his events set is gone. Called once a frame, before it is drawn.
    /// </summary>
    /// <remarks>
    /// Not here: the dirt of the local player's own observer target changing (`:4755-4784`, `:9940-9962`) and of a change of
    /// the Halloween vision (`:8126`).
    /// </remarks>
    internal void RecalcBodies()
    {
        foreach (ClientEntity item in _entities.Values)
        {
            if (item.DirtiesOwnerBody)
            {
                item.DirtiesOwnerBody = false;
                BodyOwnerOf(item)?.BodyWritten();
            }
        }
    }

    /// <summary>The player an item is on: a weapon's owner, or who a wearable is attached to.</summary>
    private ClientEntity? BodyOwnerOf(ClientEntity item)
    {
        ClientEntity? owner = Get((item.IsTfWeapon ? item.WeaponOwner : item.NetworkMoveParent) ?? ClientEntity.NoParent);
        return owner is { IsPlayer: true } ? owner : null;
    }

    /// <summary>The game events a player's body is built again on (`C_TFPlayer::FireGameEvent`, `c_tf_player.cpp:10975-11025`).</summary>
    /// <param name="heard">The event, as its packet is read.</param>
    internal void BodiesHear(SceneGameEvent heard)
    {
        switch (heard.Name)
        {
            case "post_inventory_application":
                Get(heard.PlayerForUserId(heard.GetInt("userid")))?.BodyWritten();
                break;

            case "hltv_changed_target":
                Get(heard.GetInt("obs_target"))?.BodyWritten();
                Get(heard.GetInt("old_target"))?.BodyWritten();
                break;

            case "hltv_changed_mode" when heard.GetInt("oldmode") == ObserverModes.InEye || heard.GetInt("newmode") == ObserverModes.InEye:
                Get(heard.GetInt("obs_target"))?.BodyWritten();
                break;

            default:
                break;
        }
    }

    /// <summary>`C_TFPlayer::FireEvent` (`c_tf_player.cpp:9064-9203`), what it sets on the client.</summary>
    private void PlayerFireEvent(ClientEntity player, int id, float curtime)
    {
        switch (id)
        {
            case AnimationEventList.HideWeapon:
                // `disable_weapon_hiding_for_animations` on the weapon keeps it in his hands (`:9136-9141`).
                if (ActiveWeaponOf(player) is { } hidden && WeaponAttribute(hidden, "disable_weapon_hiding_for_animations") == 0)
                {
                    SetWeaponVisible(hidden, visible: false, curtime);
                }

                break;

            case AnimationEventList.UnhideWeapon:
                if (!IsControlStunned(player, player.Conditions) && ActiveWeaponOf(player) is { } shown)
                {
                    SetWeaponVisible(shown, visible: true, curtime);
                }

                break;

            case AnimationEventList.TauntEnableMove:
                player.AllowMoveDuringTaunt = true;
                break;

            case AnimationEventList.TauntDisableMove:
                player.AllowMoveDuringTaunt = false;
                break;

            default:
                break;
        }
    }

    /// <summary>`GetActiveWeapon()`.</summary>
    private ClientEntity? ActiveWeaponOf(ClientEntity player) => player.ActiveWeapon is { } held ? Get(held) : null;

    /// <summary>
    /// `CTFWeaponBase::SetWeaponVisible` (`tf_weaponbase.cpp:2735-2755`): `EF_NODRAW` on the weapon, which stays until the
    /// server next sends `m_fEffects`, then an update made up for it. "Intentionally never hiding the fists"
    /// (`tf_weapon_fists.cpp:237-243`).
    /// </summary>
    /// <remarks>
    /// Not here: the Frontier Justice's guitar breaking as it is hidden (`tf_weapon_shotgun.cpp:230-258`), and a watch's view
    /// model (`tf_weapon_invis.cpp:119`), which no caller here can name, a watch never being the active weapon.
    /// </remarks>
    private static void SetWeaponVisible(ClientEntity weapon, bool visible, float curtime)
    {
        if (!visible && string.Equals(weapon.ClassName, FistsClass, StringComparison.Ordinal))
        {
            return;
        }

        SetEffects(weapon, visible ? weapon.Effects & ~ClientEntity.NoDrawEffect : weapon.Effects | ClientEntity.NoDrawEffect);
        UpdateVisibility(weapon);
        PreDataUpdate(weapon, created: false, curtime);
    }

    /// <summary>
    /// What `SyncConditions` (`tf_player_shared.cpp:1504-1538`) does to the held weapon as conditions change, in their order:
    /// a taunt's end shows it (`:4110-4115`), a stun that takes the controls or the round hides it (`:7341-7369`,
    /// `tf_weaponbase.cpp:4696-4703`), a kart hides it and its end shows it (`:5532-5535`, `:5573-5576`). Then a loser's is
    /// hidden whatever changed (`:1489-1492`).
    /// </summary>
    private void WeaponConditions(ClientEntity player, PlayerConditions was, PlayerConditions landed, float curtime)
    {
        if (ActiveWeaponOf(player) is not { IsTfWeapon: true } weapon)
        {
            return;
        }

        bool Added(int condition) => landed.Has(condition) && !was.Has(condition);
        bool Removed(int condition) => was.Has(condition) && !landed.Has(condition);

        if (Removed(PlayerConditions.Taunting))
        {
            SetWeaponVisible(weapon, visible: true, curtime);
        }

        if (Added(PlayerConditions.Stunned) && (IsControlStunned(player, landed) ||
            LoserState.IsLoserStateStunned(landed, player.StunIndex, player.StunFlags)))
        {
            SetWeaponVisible(weapon, visible: false, curtime);
        }

        if (Added(PlayerConditions.HalloweenKart) || Removed(PlayerConditions.HalloweenKart))
        {
            SetWeaponVisible(weapon, visible: !landed.Has(PlayerConditions.HalloweenKart), curtime);
        }

        if ((IsLoser(player, landed) || landed.Has(PlayerConditions.CompetitiveLoser)) &&
            (weapon.Effects & ClientEntity.NoDrawEffect) == 0)
        {
            SetWeaponVisible(weapon, visible: false, curtime);
        }
    }

    /// <summary>`m_Shared.IsLoser()` on the client's own copy of the rules (<see cref="LoserState.IsLoser"/>).</summary>
    private bool IsLoser(ClientEntity player, PlayerConditions conditions) =>
        LoserState.IsLoser(
            ConVars?.GetBool(LoserState.AlwaysLoserConVar) ?? false,
            SceneGameRules.MatchTypeCompetitive(GameRules.MatchGroup),
            GameRules.Exists ? GameRules.RoundState : null,
            GameRules.Exists ? GameRules.WinningTeam : null,
            player.Team,
            player.PlayerClass,
            conditions,
            player.DisguiseTeam,
            player.StunIndex,
            player.StunFlags);

    /// <summary>
    /// `m_Shared.IsControlStunned()` (`tf_player_shared.cpp:9952-9961`): an active stun (`GetActiveStunInfo`, on the client
    /// `m_iStunIndex &gt;= 0`, `:7474-7475`), `TF_COND_STUNNED`, and `TF_STUN_CONTROLS`.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="conditions">His conditions.</param>
    /// <returns>Whether the stun takes his controls.</returns>
    internal static bool IsControlStunned(ClientEntity player, PlayerConditions conditions) =>
        player.StunIndex >= 0 && conditions.Has(PlayerConditions.Stunned) && (player.StunFlags & StunControls) != 0;

    /// <summary>`TF_STUN_CONTROLS` (`tf_shareddefs.h`).</summary>
    private const int StunControls = 1 << 1;
}
