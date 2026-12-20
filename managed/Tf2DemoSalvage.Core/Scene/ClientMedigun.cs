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
    private bool _heal;
    private bool _detach;
    private bool _disrupt;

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
            if (!_disrupt && debuffed)
            {
                _disrupt = true;
                Add(list, MedigunSoundAct.DisruptStart, ClientSoundPhase.DataChanged);
            }
            else if (_disrupt)
            {
                _disrupt = false;
                Add(list, MedigunSoundAct.DisruptStop, ClientSoundPhase.DataChanged);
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
            _heal = true;
            Add(list, MedigunSoundAct.HealStart, ClientSoundPhase.Simulate);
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

        if (_heal)
        {
            _heal = false;
            Add(list, MedigunSoundAct.HealStop, ClientSoundPhase.Network);
        }

        if (_detach)
        {
            _detach = false;
            Add(list, MedigunSoundAct.DetachStop, ClientSoundPhase.Network);
        }

        if (_disrupt)
        {
            _disrupt = false;
            Add(list, MedigunSoundAct.DisruptStop, ClientSoundPhase.Network);
        }
    }

    /// <summary>`StopHealSound( heal, noTarget, detach )`; the "no target" buzz is not ported.</summary>
    private void StopHealSound(ClientEntityList list, bool heal, bool detach, ClientSoundPhase phase)
    {
        if (heal && _heal)
        {
            _heal = false;
            Add(list, MedigunSoundAct.HealStop, phase);
            if (!detach)
            {
                _detach = true;
                Add(list, MedigunSoundAct.DetachStart, phase);
            }
        }

        if (detach && _detach)
        {
            _detach = false;
            Add(list, MedigunSoundAct.DetachStop, phase);
        }

        if (_disrupt)
        {
            _disrupt = false;
            Add(list, MedigunSoundAct.DisruptStop, phase);
        }
    }

    private bool LocalIsOwner(ClientEntityList list) => _sent.Owner is { } owner && owner == list.LocalPlayer;

    private void Add(ClientEntityList list, MedigunSoundAct act, ClientSoundPhase phase)
    {
        int local = list.LocalPlayer;
        bool targetIsLocal = _sent.Target == local;
        bool lastIsLocal = _sent.LastTarget == local;

        // A detach sounds from `m_hHealingTarget`, else `m_hLastHealingTarget` (`:2046-2050`); a heal from the target alone.
        bool entityIsLocal = act == MedigunSoundAct.DetachStart && _sent.Target is null ? lastIsLocal : targetIsLocal;

        list.MedigunSounds.Add(new SceneMedigunSound(
            list.FrameTick, Index, act, phase, _sent.Item, _sent.Owner, LocalIsOwner(list), entityIsLocal, targetIsLocal || lastIsLocal));
    }
}
