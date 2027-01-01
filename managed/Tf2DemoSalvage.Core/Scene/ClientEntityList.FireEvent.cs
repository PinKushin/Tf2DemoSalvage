using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What an animation event writes on the entity that fired it (B963): `FireEvent`, but the sounds and the effects.</summary>
public sealed partial class ClientEntityList
{
    /// <summary>The Heavy's fists, the one weapon that refuses to be hidden.</summary>
    private const string FistsClass = "CTFFists";

    /// <summary>The Frontier Justice, whose taunt is played on a guitar.</summary>
    private const string RevengeClass = "CTFShotgun_Revenge";

    /// <summary>`TF_CLASS_ENGINEER`, and the taunt of the weapon held.</summary>
    private const int Engineer = 9, TauntBaseWeapon = 0;

    /// <summary>The engineers whose guitar broke this host frame, which the client's thrown models take.</summary>
    public IReadOnlyList<ClientEntity> BrokenGuitars => _brokenGuitars;

    private readonly List<ClientEntity> _brokenGuitars = [];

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

            if (entity.Boss is { KeepsEvents: true } boss)
            {
                boss.FireEvent(this, entity, fired.Id);
                continue;
            }

            BodygroupEvent(entity, fired);
            ParticleEvent(entity, fired);
        }
    }

    /// <summary>`GetAttachTypeFromString`'s names in `ParticleAttachment_t` order (`particle_parse.cpp:37-61`).</summary>
    private static readonly string[] AttachTypes =
        ["start_at_origin", "follow_origin", "start_at_customorigin", "start_at_attachment", "follow_attachment", "follow_rootbone"];

    /// <summary>`PATTACH_ABSORIGIN` and `PATTACH_POINT`, each a place short of the type that follows.</summary>
    private const int AttachAbsOrigin = 0, AttachAbsOriginFollow = 1, AttachPoint = 3, AttachPointFollow = 4;

    /// <summary>`GetAttachTypeFromString` (`particle_parse.cpp:33-61`): −1 for a name it does not know.</summary>
    private static int AttachTypeOf(string named) => Array.FindIndex(AttachTypes, name => string.Equals(name, named, StringComparison.OrdinalIgnoreCase));

    /// <summary>`TF_CLASS_SCOUT`.</summary>
    private const int Scout = 1;

    /// <summary>`C_BaseAnimating::FireEvent`'s two particle events (`c_baseanimating.cpp:3893-3985`), which every class here leaves to it.</summary>
    private void ParticleEvent(ClientEntity entity, StudioEvent fired)
    {
        bool creates = fired.Id == AnimationEventList.CreateParticleEffect;
        string[] tokens = creates || fired.Id == AnimationEventList.RemoveParticleEffect
            ? fired.Options.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : [];
        if (tokens.Length < (creates ? 2 : 1))
        {
            return;
        }

        string system = ModifyEventParticles(entity, tokens[0]);
        int attach = creates ? AttachTypeOf(tokens[1]) : 0;
        string? name = tokens.ElementAtOrDefault(creates ? 2 : 1);

        if (attach < 0)
        {
            return;
        }

        int? attachment = null;
        ViewModelEffect? viewModel = null;
        if (entity.IsViewModel)
        {
            // Asked of the weapon model on the hands, which the client side alone knows: by name, as it is placed.
            if (Get(entity.ViewModelWeapon ?? ClientEntity.NoParent) is not { } weapon || entity.ViewModelOwner is not { } owner)
            {
                return;
            }

            viewModel = new ViewModelEffect(owner, weapon.ClassName, weapon.Item?.DefinitionIndex, weapon.Team, name);
        }
        else if (name is not null)
        {
            if (!FindAttachment(entity, name, out int number))
            {
                return;
            }

            attachment = number;
        }

        if (!creates)
        {
            // −1 stated is −1 left out: every one of the name (`:3976-3984`).
            attachment = attachment == -1 ? null : attachment;
            Particles.StopParticles(entity.Index, system, attachment, FrameTick, entity.IsViewModel && name != "-1" ? name : null);
            return;
        }

        CreateOn(entity, system, attach, attachment, keeps: false, viewModel);
    }

    /// <summary>
    /// A weapon's `ParticleProp()->Create( system, PATTACH_POINT_FOLLOW, attachment )`: on the gun in his hands where his eyes are the view, else on the world's
    /// (<see cref="WeaponEffect"/>); none shows on a model without the attachment.
    /// </summary>
    /// <param name="entity">The weapon.</param>
    /// <param name="system">The system.</param>
    /// <param name="attachment">The attachment's name.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    public void CreateFollowing(ClientEntity entity, string system, string attachment)
    {
        ArgumentNullException.ThrowIfNull(entity);
        new WeaponEffect().Start(this, entity, system, attachment);
    }

    /// <summary>`C_TFPlayer::ModifyEventParticles` (`c_tf_player.cpp:11231-11245`): a scout's third jump puffs otherwise.</summary>
    /// <remarks>A view model's is its weapon's, which reads the item schema, so it is asked where the effect is placed.</remarks>
    private static string ModifyEventParticles(ClientEntity entity, string system) =>
        entity is { IsPlayer: true, PlayerClass: Scout, AirDash: > 1 } && system == "doublejump_puff" ? "doublejump_puff_alt" : system;

    /// <summary>`C_BaseAnimating::FireEvent`'s body group events (`c_baseanimating.cpp:4144-4196`), which every class here leaves to it.</summary>
    private void BodygroupEvent(ClientEntity entity, StudioEvent fired)
    {
        switch (fired.Id)
        {
            case AnimationEventList.WeaponBodygroupSetValue when entity.IsViewModel:
                // `CEconEntity::InternalFireEvent` (`econ_entity.cpp:1330-1345`), on the weapon the viewmodel shows.
                (string hands, int shown) = GroupAndValue(fired.Options);
                Get(entity.ViewModelWeapon ?? ClientEntity.NoParent)?.EditHandsBody(hands, shown);
                break;

            case AnimationEventList.WeaponBodygroupSetValue when entity.IsPlayer:
                // `GetAppropriateWorldOrViewModel()` (`c_tf_player.cpp:9178-9185`): what he holds, seen from outside.
                (string held, int at) = GroupAndValue(fired.Options);
                ActiveWeaponOf(entity)?.EditBody(held, at);
                break;

            case AnimationEventList.EnableBodygroup:
                entity.EditBody(fired.Options, 1);
                break;

            case AnimationEventList.DisableBodygroup:
                entity.EditBody(fired.Options, 0);
                break;

            case AnimationEventList.BodygroupSetValue:
                (string group, int value) = GroupAndValue(fired.Options);
                entity.EditBody(group, value);
                break;

            default:
                break;
        }
    }

    /// <summary>`nexttoken` by the space, then `atoi`, 0 for none (`c_baseanimating.cpp:4166-4188`).</summary>
    private static (string Group, int Value) GroupAndValue(string options)
    {
        string[] tokens = options.Split(' ', 3);
        return (tokens[0], tokens.Length > 1 && int.TryParse(tokens[1], CultureInfo.InvariantCulture, out int value) ? value : 0);
    }

    /// <summary>
    /// `RecalcBodygroupsIfDirty` (`c_tf_player.cpp:6917-6924`) for the owners of what changed: a player's items build his body
    /// from 0 again, so what his events set is gone. Called once a frame, before it is drawn.
    /// </summary>
    /// <remarks>
    /// Not here: the dirt of the recorder's own camera leaving his eyes for a taunt and coming back (`:9940-9962`), and of a
    /// change of the Halloween vision (`:8126`).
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

            if (item.BodyDirty)
            {
                item.BodyWritten();
            }
        }
    }

    /// <summary>`SetBodygroupsDirty()`, for a player there may not be.</summary>
    private static void DirtyBody(ClientEntity? player)
    {
        if (player is not null)
        {
            player.BodyDirty = true;
        }
    }

    /// <summary>
    /// A player as his corpse is made from him, his body built again first if anything this frame called for it
    /// (`CreateTFRagdoll`, `c_tf_player.cpp:790-793`): a weapon put away as he died takes back what his reload had set.
    /// </summary>
    /// <param name="index">The player.</param>
    /// <param name="clock">The frame's clocks.</param>
    /// <returns>His pose; null for none.</returns>
    /// <remarks>
    /// **His pose parameters are interpolated anew** (`GetRagdollInitBoneArrays`, `c_baseanimating.cpp:4774-4793`; B1227), at `curtime` and 0.05 seconds
    /// before: this frame's own, which `UpdateClientSideAnimation` wrote, are ahead of both. The recorder's are not interpolated, as he is predicted, and
    /// his cycle is set back instead (`ForceSetupBonesAtTimeFakeInterpolation`, `c_baseplayer.cpp:2666-2686`).
    /// </remarks>
    internal HostPlayerPose? PoseOfTheDead(int index, ClientFrameClock clock)
    {
        if (Get(index) is not { } player)
        {
            return null;
        }

        if (player.BodyDirty || _entities.Values.Any(item => item.DirtiesOwnerBody && ReferenceEquals(BodyOwnerOf(item), player)))
        {
            player.BodyWritten();
        }

        if (player.PlayerPose() is not { } pose)
        {
            return null;
        }

        int count = pose.PoseParameters.Count;
        float cycle = index == LocalPlayer ? (10f + pose.Cycle - (player.PlaybackRate * LimbSwing.Seconds)) % 1f : pose.Cycle;

        // The pose before is taken first (`c_baseanimating.cpp:4780-4781`).
        float interpolation = InterpolationOf(player, ClientEntity.LatchAnimationVar, clock.Interpolation);
        LimbSwing swing = new(
            player.PoseParametersAt(clock.CurTime - LimbSwing.Seconds, interpolation)[..count],
            player.PoseParametersAt(clock.CurTime, interpolation)[..count],
            cycle);
        return pose with { Bones = pose.Bones with { Swing = swing } };
    }

    /// <summary>
    /// Where the dead man is drawn and how he moved, which his corpse starts at (B1094) and every limb of it with (B1093):
    /// `GetRagdollInitBoneArrays` poses him at `curtime` and 0.05 seconds before (`c_baseanimating.cpp:4775-4782`,
    /// `c_tf_player.cpp:911`), and `RagdollApplyAnimationAsVelocity` gives each body the difference.
    /// </summary>
    /// <param name="index">The player; null for none found.</param>
    /// <param name="clock">The frame's clocks.</param>
    /// <returns>His place, and units a second; no place and no motion for nobody, or one who is dormant, whose corpse poses itself twice where the server put it.</returns>
    /// <remarks>
    /// **His place is most of what differs between the two poses**: `ForceSetupBonesAtTime` interpolates him again, while his cycle, his
    /// fading sequences and his render angles are the same in both. `m_vecRagdollVelocity`, which can have the killing blow in it, moves no
    /// whole corpse. The local player's is his velocity (`C_BasePlayer::ForceSetupBonesAtTimeFakeInterpolation`, `c_baseplayer.cpp:2666-2686`).
    /// His limbs' own is <see cref="PoseOfTheDead"/>'s. *Not carried*: foot IK and autoplay sequences, which take the time; nor a move parent's turn, which
    /// no player of TF2's is seen to have.
    /// </remarks>
    internal ((float X, float Y, float Z)? Stood, (float X, float Y, float Z) Motion) StartOfTheDead(int? index, ClientFrameClock clock)
    {
        const float BoneDt = LimbSwing.Seconds;
        if (Get(index ?? ClientEntity.NoParent) is not { IsDormant: false } player)
        {
            return default;
        }

        if (player.Index == LocalPlayer)
        {
            return (player.RenderOrigin(player.AbsOrigin), (player.Velocity[0], player.Velocity[1], player.Velocity[2]));
        }

        // Asked anew, and not extrapolated where the frame's own may be: no `CInterpolationContext` is open here (`interpolatedvar.h:67-68`,
        // `c_baseentity.cpp:3255-3259`). `Interpolate` leaves `m_vecOrigin` as it is when there is no history.
        Span<float> now = [player.Origin[0], player.Origin[1], player.Origin[2]];
        Span<float> before = [now[0], now[1], now[2]];
        float interpolation = InterpolationOf(player, ClientEntity.LatchSimulationVar, clock.Interpolation);
        player.OriginWatcher.Interpolate(clock.CurTime, interpolation, now, default, default, extrapolation: null);
        player.OriginWatcher.Interpolate(clock.CurTime - BoneDt, interpolation, before, default, default, extrapolation: null);
        return (
            player.RenderOrigin(player.MoveParent is null ? (now[0], now[1], now[2]) : player.AbsOrigin),
            ((now[0] - before[0]) / BoneDt, (now[1] - before[1]) / BoneDt, (now[2] - before[2]) / BoneDt));
    }

    /// <summary>The player an item is on: a weapon's owner, or who a wearable is attached to.</summary>
    private ClientEntity? BodyOwnerOf(ClientEntity item)
    {
        ClientEntity? owner = Get((item.IsTfWeapon ? item.WeaponOwner : item.NetworkMoveParent) ?? ClientEntity.NoParent);
        return owner is { IsPlayer: true } ? owner : null;
    }

    /// <summary>
    /// The local player watching someone else, or into or out of someone's eyes: both he watched and he watches have their
    /// bodies built again (`C_TFPlayer::OnDataChanged`, `c_tf_player.cpp:4701-4787`).
    /// </summary>
    private void ObserverDataChanged(ClientEntity player)
    {
        ((int oldMode, int? oldTarget), (int mode, int? target)) = (player.OldObserving, player.Observing);
        bool eyes = oldMode != mode && (oldMode == ObserverModes.InEye || mode == ObserverModes.InEye);
        if (player.Index != LocalPlayer || (oldTarget == target && !eyes))
        {
            return;
        }

        if (oldTarget != target)
        {
            DirtyBody(PlayerAt(oldTarget));
        }

        DirtyBody(PlayerAt(target));
    }

    /// <summary>`ToTFPlayer` of a handle resolved.</summary>
    internal ClientEntity? PlayerAt(int? index) => Get(index ?? ClientEntity.NoParent) is { IsPlayer: true } player ? player : null;

    /// <summary>The game events a player's body is built again on, and the one his bubble pulses by (`C_TFPlayer::FireGameEvent`, `c_tf_player.cpp:10975-11136`).</summary>
    /// <param name="heard">The event, as its packet is read.</param>
    /// <param name="curtime">`gpGlobals->curtime` then.</param>
    internal void BodiesHear(SceneGameEvent heard, float curtime = 0f)
    {
        switch (heard.Name)
        {
            case "post_inventory_application":
                DirtyBody(PlayerAt(heard.PlayerForUserId(heard.GetInt("userid"))));
                break;

            case "hltv_changed_target":
                DirtyBody(PlayerAt(heard.GetInt("obs_target")));
                DirtyBody(PlayerAt(heard.GetInt("old_target")));
                break;

            case "hltv_changed_mode" when heard.GetInt("oldmode") == ObserverModes.InEye || heard.GetInt("newmode") == ObserverModes.InEye:
                DirtyBody(PlayerAt(heard.GetInt("obs_target")));
                break;

            // `m_flLastResistTime` (`:11129-11136`), which his bubble pulses by.
            case "damage_resisted":
                Shields.Resisted(heard.GetInt("entindex"), FrameTick);
                break;

            case "deploy_buff_banner" when PlayerAt(heard.PlayerForUserId(heard.GetInt("buff_owner"))) is { } bearer:
                Banners.Deployed(this, bearer, curtime);
                break;

            // `CTFRocketPack::FireGameEvent` (`tf_weapon_rocketpack.cpp:351-365`).
            case "rocketpack_landed" when PlayerAt(heard.PlayerForUserId(heard.GetInt("userid"))) is { } landed:
                foreach (ClientEntity pack in _entities.Values)
                {
                    if (pack.WeaponOwner == landed.Index)
                    {
                        pack.Held?.StopTrails(this);
                    }
                }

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

    /// <summary>
    /// `ShouldEjectBrass()` (`tf_weaponbase.h:591`): not a sniper rifle whose shots carry Jarate, its `jarate_duration` above
    /// zero (`tf_weapon_sniperrifle.cpp:1228-1304`).
    /// </summary>
    /// <param name="weapon">The weapon.</param>
    /// <returns>Whether it throws its shell.</returns>
    public bool EjectsBrass(ClientEntity weapon)
    {
        ArgumentNullException.ThrowIfNull(weapon);
        return weapon.ClassName?.StartsWith("CTFSniperRifle", StringComparison.Ordinal) != true || WeaponAttribute(weapon, "jarate_duration") <= 0;
    }

    /// <summary>`GetActiveWeapon()`.</summary>
    internal ClientEntity? ActiveWeaponOf(ClientEntity player) => player.ActiveWeapon is { } held ? Get(held) : null;

    /// <summary>
    /// `CTFWeaponBase::SetWeaponVisible` (`tf_weaponbase.cpp:2735-2755`): `EF_NODRAW` on the weapon, which stays until the
    /// server next sends `m_fEffects`, then an update made up for it. "Intentionally never hiding the fists"
    /// (`tf_weapon_fists.cpp:237-243`).
    /// </summary>
    /// <remarks>
    /// Not here: a watch's view model (`tf_weapon_invis.cpp:119`), which no caller here can name, a watch never being the
    /// active weapon.
    /// </remarks>
    private void SetWeaponVisible(ClientEntity weapon, bool visible, float curtime)
    {
        if (!visible && string.Equals(weapon.ClassName, FistsClass, StringComparison.Ordinal))
        {
            return;
        }

        // `CTFShotgun_Revenge::SetWeaponVisible` (`tf_weapon_shotgun.cpp:230-258`): hidden in its own taunt, the guitar breaks.
        if (!visible && string.Equals(weapon.ClassName, RevengeClass, StringComparison.Ordinal) &&
            Get(weapon.WeaponOwner ?? ClientEntity.NoParent) is { IsPlayer: true, PlayerClass: Engineer, TauntIndex: TauntBaseWeapon } strummer &&
            strummer.Conditions.Has(PlayerConditions.Taunting))
        {
            _brokenGuitars.Add(strummer);
        }

        SetEffects(weapon, visible ? weapon.Effects & ~ClientEntity.NoDrawEffect : weapon.Effects | ClientEntity.NoDrawEffect);
        UpdateVisibility(weapon);
        PreDataUpdate(weapon, created: false, curtime);
        _queuedInUpdate = true;
        WeaponsShown.Add(weapon);
    }

    /// <summary>The weapons <see cref="SetWeaponVisible"/> queued since the host last asked the queued ones for their models.</summary>
    internal List<ClientEntity> WeaponsShown { get; } = [];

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
    internal bool IsLoser(ClientEntity player, PlayerConditions conditions) =>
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
