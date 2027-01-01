using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A medigun's networked fields as its `OnDataChanged` reads them.</summary>
/// <param name="Healing">`m_bHealing`.</param>
/// <param name="Target">`m_hHealingTarget`, resolved; null for none.</param>
/// <param name="LastTarget">`m_hLastHealingTarget`, resolved; null for none.</param>
/// <param name="Owner">`m_hOwnerEntity`, resolved; null for none.</param>
/// <param name="Item">The item definition; null for none.</param>
/// <param name="ResetParity">`m_bResetParity`.</param>
/// <param name="ResistType">`m_nChargeResistType`.</param>
internal readonly record struct MedigunSent(
    bool Healing, int? Target, int? LastTarget, int? Owner, int? Item, bool ResetParity, int ResistType);

/// <summary>
/// `C_WeaponMedigun`'s sound half (`tf_weapon_medigun.cpp`): the heal loop, the detach, the disrupt loop and the Vaccinator's
/// toggle, as `OnDataChanged`, `ClientThink`, `WeaponReset`, `UpdateOnRemove` and the destructor make and destroy them.
/// </summary>
/// <remarks>
/// <code>
/// OnDataChanged: BaseClass (CTFWeaponBase): m_bResetParity changed → WeaponReset: m_bPlayingSound = false, StopHealSound()
///                resist type changed → old = it; local medic → EmitSound( Toggle )                       (:2196-2205)
///                m_bHealing: !disrupt &amp;&amp; target debuffed → create disrupt; else if disrupt → destroy it  (:2207-2222)
///                else: think never; m_bPlayingSound = false; StopHealSound( true, false, false )          (:2224-2229)
///                m_bHealing || IsCarriedByLocalPlayer → think always                                     (:2246-2249)
/// ClientThink:   no local player → return; owner missing, dead or dormant → think never, not playing, StopHealSound()
///                target &amp;&amp; !m_bPlayingSound → playing; StopHealSound( false, false, true ); create the heal loop (:2274-2329)
/// StopHealSound( heal, noTarget, detach ): heal → destroy it, and unless detach create the detach; detach → destroy it;
///                the disrupt is always destroyed                                                          (:2036-2080)
/// UpdateOnRemove: m_bPlayingSound → not playing, StopHealSound(); the destructor destroys what is left    (:459-483, :232-256)
/// </code>
/// A new detach does not destroy the one before it, which plays on to its end. Not ported: the local medic's "no target"
/// buzz (`:2232-2240`), which needs `CanAttack`; `StopHealSound`'s stop of it is therefore nothing.
/// </remarks>
public sealed class ClientMedigun
{
    /// <summary>`TF_COND_HEALING_DEBUFF` (`tf_shareddefs.h`).</summary>
    internal const int HealingDebuff = 118;

    private MedigunSent _sent;
    private bool _oldResetParity;
    private int _oldResistType;
    private bool _playingSound;

    // Each patch as `SoundCreate` made it, or null when none plays.
    private SceneMedigunSound? _heal;
    private SceneMedigunSound? _detach;
    private SceneMedigunSound? _disrupt;

    /// <summary>A medigun just created: nothing playing, the constructor's zeroes.</summary>
    /// <param name="index">Its entity index.</param>
    internal ClientMedigun(int index) => Index = index;

    /// <summary>The medigun's entity index.</summary>
    public int Index { get; }

    /// <summary>Whether its think is at `CLIENT_THINK_ALWAYS`.</summary>
    internal bool ThinksAlways { get; private set; }

    /// <summary>`OnDataChanged`, with the fields as the packets left them.</summary>
    /// <param name="list">The client's entities, for the local player and the target.</param>
    /// <param name="sent">The medigun's fields.</param>
    internal void DataChanged(ClientEntityList list, MedigunSent sent)
    {
        _sent = sent;

        // `CTFWeaponBase::OnDataChanged` first (`tf_weaponbase.cpp:3520-3523`); `OnPreDataChanged` kept the old parity.
        if (sent.ResetParity != _oldResetParity)
        {
            _oldResistType = 0;
            _playingSound = false;
            StopHealSound(list, heal: true, detach: true, ClientSoundPhase.DataChanged);
        }

        _oldResetParity = sent.ResetParity;

        if (_oldResistType != sent.ResistType)
        {
            _oldResistType = sent.ResistType;
            if (LocalIsOwner(list))
            {
                Add(list, MedigunSoundAct.Toggle, ClientSoundPhase.DataChanged);
            }
        }

        if (sent.Healing)
        {
            bool debuffed = sent.Target is { } target && list.Get(target) is { IsPlayer: true } player &&
                player.Conditions.Has(HealingDebuff);
            if (_disrupt is null && debuffed)
            {
                _disrupt = Add(list, MedigunSoundAct.DisruptStart, ClientSoundPhase.DataChanged);
            }
            else
            {
                Stop(list, ref _disrupt, MedigunSoundAct.DisruptStop, ClientSoundPhase.DataChanged);
            }
        }
        else
        {
            ThinksAlways = false;
            _playingSound = false;
            StopHealSound(list, heal: true, detach: false, ClientSoundPhase.DataChanged);
        }

        if (sent.Healing || LocalIsOwner(list))
        {
            ThinksAlways = true;
        }
    }

    /// <summary>`m_flAutoCallerCheckTime`.</summary>
    private float _autoCheckAt;

    /// <summary>`m_iAutoCallers`: who has been called for, until he is well again.</summary>
    private readonly HashSet<int> _autoCallers = [];

    /// <summary>
    /// The end of `OnDataChanged`, and `UpdateMedicAutoCallers` (`tf_weapon_medigun.cpp:2254-2268`, `:2487-2563`, B1372): four times a second a living
    /// teammate, or who is dressed as one, at 75 percent of his health or under and within 1000 units of the local Medic calls for him by himself, once
    /// until he is over it. Not whom the medigun heals. On by default since 2026-12-15.
    /// </summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="medigun">This medigun.</param>
    /// <param name="received">A player as the packets have him, whose most health is the player resource's.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void UpdateAutoCallers(ClientEntityList list, ClientEntity medigun, Func<ClientEntity, ScenePlayer?>? received, float curtime)
    {
        if (medigun.WeaponOwner != list.LocalPlayer || list.PlayerAt(list.LocalPlayer) is not { PlayerClass: PlayerEffects.Medic } medic ||
            Setting(list, "hud_medicautocallers") == 0 || curtime <= _autoCheckAt)
        {
            return;
        }

        int threshold = Setting(list, "hud_medicautocallersthreshold");

        for (int index = 1; index <= MaxPlayers; index++)
        {
            if (index == medic.Index || index == medigun.Weapon.HealingTarget || list.PlayerAt(index) is not { LifeState: 0 } player ||
                (player.Team != medic.Team && !(player.PlayerClass == LoserState.Spy && player.Conditions.Has(PlayerConditions.Disguised) &&
                    player.DisguiseTeam == medic.Team)) ||
                received?.Invoke(player)?.MaxHealth is not { } most)
            {
                continue;
            }

            if (ConVarNumber.Truncate((float)player.Health / most * 100f) > threshold)
            {
                _autoCallers.Remove(index);
            }
            else if (!_autoCallers.Contains(index) && Vector3.DistanceSquared(At(player), At(medic)) < 1000000f)
            {
                (player.OwnEffects ??= new PlayerEffects()).Call(list, player, most, curtime, auto: true);
                _autoCallers.Add(index);
            }
        }

        _autoCheckAt = curtime + 0.25f;

        static Vector3 At(ClientEntity player) => new(player.AbsOrigin.X, player.AbsOrigin.Y, player.AbsOrigin.Z);
    }

    /// <summary>`MAX_PLAYERS`.</summary>
    private const int MaxPlayers = 101;

    private static int Setting(ClientEntityList list, string name) =>
        list.ClientConVars?.Invoke(name) is { } set ? ConVarNumber.GetInt(set) : (int)EngineConVars.ByName(name).Number;

    /// <summary>`ClientThink`, from the think list.</summary>
    /// <param name="list">The client's entities.</param>
    internal void Think(ClientEntityList list)
    {
        if (!ThinksAlways || list.Get(list.LocalPlayer) is not { IsPlayer: true })
        {
            return;
        }

        if (_sent.Owner is not { } owner || list.Get(owner) is not { IsPlayer: true } medic || medic.DeadFlag || medic.IsDormant)
        {
            ThinksAlways = false;
            _playingSound = false;
            StopHealSound(list, heal: true, detach: true, ClientSoundPhase.Simulate);
            return;
        }

        if (_sent.Target is { } target && list.Get(target) is not null && !_playingSound)
        {
            _playingSound = true;
            StopHealSound(list, heal: false, detach: true, ClientSoundPhase.Simulate);
            _heal = Add(list, MedigunSoundAct.HealStart, ClientSoundPhase.Simulate);
        }
    }

    /// <summary>`UpdateOnRemove`, then the destructor's destroys.</summary>
    /// <param name="list">The client's entities.</param>
    internal void Removed(ClientEntityList list)
    {
        if (_playingSound)
        {
            _playingSound = false;
            StopHealSound(list, heal: true, detach: true, ClientSoundPhase.Network);
        }

        Stop(list, ref _heal, MedigunSoundAct.HealStop, ClientSoundPhase.Network);
        Stop(list, ref _detach, MedigunSoundAct.DetachStop, ClientSoundPhase.Network);
        Stop(list, ref _disrupt, MedigunSoundAct.DisruptStop, ClientSoundPhase.Network);
    }

    /// <summary>`StopHealSound( heal, noTarget, detach )`; the "no target" buzz is not ported.</summary>
    private void StopHealSound(ClientEntityList list, bool heal, bool detach, ClientSoundPhase phase)
    {
        if (heal && _heal is not null)
        {
            Stop(list, ref _heal, MedigunSoundAct.HealStop, phase);
            if (!detach)
            {
                _detach = Add(list, MedigunSoundAct.DetachStart, phase);
            }
        }

        if (detach)
        {
            Stop(list, ref _detach, MedigunSoundAct.DetachStop, phase);
        }

        Stop(list, ref _disrupt, MedigunSoundAct.DisruptStop, phase);
    }

    private bool LocalIsOwner(ClientEntityList list) => _sent.Owner is { } owner && owner == list.LocalPlayer;

    /// <summary>`SoundDestroy` of a patch, if one plays: its start's act, now.</summary>
    private static void Stop(ClientEntityList list, ref SceneMedigunSound? patch, MedigunSoundAct act, ClientSoundPhase phase)
    {
        if (patch is { } started)
        {
            list.MedigunSounds.Add(started with { Tick = list.FrameTick, Act = act, Phase = phase });
            patch = null;
        }
    }

    private SceneMedigunSound Add(ClientEntityList list, MedigunSoundAct act, ClientSoundPhase phase)
    {
        int local = list.LocalPlayer;
        bool targetIsLocal = _sent.Target == local;
        bool lastIsLocal = _sent.LastTarget == local;

        // A detach sounds from `m_hHealingTarget`, else `m_hLastHealingTarget` (`:2046-2050`); a heal from the target alone.
        bool entityIsLocal = act == MedigunSoundAct.DetachStart && _sent.Target is null ? lastIsLocal : targetIsLocal;

        // `GetHealSound` names the healer's loop only with a target, `GetDetachSound` with a target or a last one (`:1117`, `:1147`).
        bool targeted = _sent.Target is not null || (act == MedigunSoundAct.DetachStart && _sent.LastTarget is not null);

        SceneMedigunSound sound = new(
            list.FrameTick, list.FrameTick, Index, act, phase, _sent.Item, _sent.Owner, LocalIsOwner(list) && targeted, entityIsLocal,
            targetIsLocal || lastIsLocal, local, OriginOf(list, _sent.Owner ?? Index), OriginOf(list, local));
        list.MedigunSounds.Add(sound);
        return sound;
    }

    private static (float X, float Y, float Z) OriginOf(ClientEntityList list, int index) =>
        list.Get(index) is { } entity ? (entity.Origin[0], entity.Origin[1], entity.Origin[2]) : default;
}
