using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Prediction;

/// <summary>
/// What `CPrediction::RunCommand` (`prediction.cpp:882-980`) does to the local player's weapons, for the weapon classes
/// whose frame functions are `CTFWeaponBase`'s and `CBaseCombatWeapon`'s alone (B862, layer 2c): the button state, the
/// holster, busy and post frames, reloading, idling, and the view model sequence each of those sends.
/// </summary>
/// <remarks>
/// <para>
/// **A command that reaches a path not ported is REFUSED, not approximated**: the weapons keep what the restore left, which
/// is the last packet's or the last predicted command's state, and only the button state moves. The command runs on value
/// copies and commits only when no refusal was reached. Refused: firing (`PrimaryAttack`, `SecondaryAttack`, layer 3), a
/// weapon switch, `DoClassSpecialSkill` for a spy, demoman or engineer, an off-hand or passive weapon, an effect bar timer,
/// an inspect, underwater fire, metal ammo, an automatic weapon (`auto_fires_full_clip`, `auto_fires_when_full`,
/// `can_overload`), `last_shot_crits`, an activity outside the shared list, and a weapon class outside
/// <see cref="Supported"/>.
/// </para>
/// <para>
/// **Not ported, and not refused, because nothing this port holds reads what they write:** `WeaponSound` (no predicted
/// weapon sound plays yet), `DoAnimationEvent` on the player, `UpdateItemChargeMeters`, the reload bodygroup, `SetViewModel`,
/// `m_iConsecutiveShots`, and a view model animation event's `AE_WPN_INCREMENTAMMO`.
/// </para>
/// <para>
/// **Interpolated:** the weapon is asked for its sequences through its view model's model, with its pose parameters empty;
/// `m_iWeaponMode` is the primary mode; `m_nViewModelIndex` is 0; a player hook's providers are his weapons, not his
/// wearables; movement leaves `m_nButtons` as the command set it.
/// </para>
/// </remarks>
/// <param name="scripts">The weapon scripts.</param>
/// <param name="hooks">The attribute hooks; null for none, every hook returning its value.</param>
/// <param name="items">The item schema, for the hands' activities; null for none.</param>
public sealed class TfWeaponPrediction(TfWeaponData scripts, AttributeHooks? hooks, ItemSchema? items)
{
    /// <summary>
    /// The classes run: `CTFShotgun` and its subclasses without a frame function of their own, the scattergun family with
    /// its `Reload` and `FinishReload` (`tf_weapon_shotgun.cpp:299-307`, `:414-428`), the pistols and the SMG
    /// (`tf_weapon_shotgun.h`, `tf_weapon_pistol.h`, `tf_weapon_smg.h`).
    /// </summary>
    public static readonly FrozenSet<string> Supported = new[]
    {
        "CTFShotgun", "CTFShotgun_Soldier", "CTFShotgun_HWG", "CTFShotgun_Pyro", "CTFShotgunBuildingRescue", "CTFScatterGun",
        "CTFPEPBrawlerBlaster", "CTFPistol", "CTFPistol_Scout", "CTFPistol_ScoutSecondary", "CTFSMG",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ScatterGuns = new[] { "CTFScatterGun", "CTFPEPBrawlerBlaster" }.ToFrozenSet(StringComparer.Ordinal);

    private const int LifeAlive = 0;

    private readonly TfWeaponData _scripts = scripts;
    private readonly AttributeHooks? _hooks = hooks;
    private readonly ItemSchema? _items = items;

    /// <summary>The weapon fields neither networked nor predicted, which persist from one run to the next as the engine's do.</summary>
    private readonly Dictionary<int, Unpredicted> _held = [];

    /// <summary>`ShouldAutoReload()`: the watcher's `cl_autoreload`, 1 by default.</summary>
    public Func<bool> AutoReload { get; init; } = static () => true;

    /// <summary>One command, as <see cref="ClientEntityList.CommandSimulation"/> runs it.</summary>
    /// <param name="list">The entities.</param>
    /// <param name="command">The command.</param>
    /// <param name="firstTime">`IsFirstTimePredicted`, which only effects read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is null.</exception>
    public void Run(ClientEntityList list, PredictedCommand command, bool firstTime)
    {
        ArgumentNullException.ThrowIfNull(list);
        _ = firstTime;

        if (list.Get(list.LocalPlayer) is not { } player || command.Command is not { } usercmd)
        {
            return;
        }

        // `SelectItem` of the active weapon is a no-op (`Weapon_ShouldSelectItem`, `baseplayer_shared.cpp:1009`); any
        // other is a switch, refused below.
        bool switches = usercmd.WeaponSelect != 0 && usercmd.WeaponSelect != player.ActiveWeapon;

        // `UpdateButtonState` (`baseplayer_shared.cpp:752-765`), which every command runs.
        ref PlayerHeld buttons = ref player.PlayerLocal;
        buttons.ButtonLast = buttons.Buttons;
        buttons.Buttons = (int)usercmd.Buttons;
        int changed = buttons.ButtonLast ^ buttons.Buttons;
        buttons.ButtonPressed = changed & buttons.Buttons;
        buttons.ButtonReleased = changed & ~buttons.Buttons;

        if (!switches && Prepare(list, player, command.ChangeTime, SharedRandom.CommandSeed(usercmd.CommandNumber)) is { } run && run.Run())
        {
            run.Commit();
        }
    }

    /// <summary>
    /// `CBasePlayer::ItemPreFrame` (`baseplayer_shared.cpp:161-195`), whose holster frames are `CheckEffectBarRegen`
    /// (`tf_weaponbase.cpp:2647-2652`) and whose active `ItemPreFrame` changes nothing here; then what `CTFPlayer::ItemPostFrame`
    /// runs before the active weapon (`tf_player_shared.cpp:11617-11680`), only while alive (`c_baseplayer.cpp:2082-2097`).
    /// </summary>
    /// <returns>The active weapon's command, or null when nothing runs or a refusal is reached.</returns>
    private WeaponCommand? Prepare(ClientEntityList list, ClientEntity player, float now, int seed)
    {
        List<ClientEntity> weapons = [.. list.All.Where(entity => entity.IsTfWeapon && entity.WeaponOwner == player.Index)];
        ClientEntity? active = weapons.FirstOrDefault(weapon => weapon.Index == player.ActiveWeapon);

        if (weapons.Any(weapon => weapon != active && weapon.Weapon.EffectBarRegenTime != 0f)
            || player.LifeState != LifeAlive
            || player.OffHandWeapon is not null
            || weapons.Any(weapon => weapon.Item is { } item && Int(OnItem(player, item, "is_passive_weapon", 0f)) != 0))
        {
            return null;
        }

        ClientEntity? viewModel = ViewModelOf(list, player, 0);
        if (active is not { Item: { ClassName: { } className } item, InspectStage: -1 } || !Supported.Contains(className)
            || _scripts.WeaponInfo(className, player.PlayerClass) is not { } script
            || viewModel?.Model is not { SelectWeightedSequence: { } select, FindTransitionSequence: { } transition, SequenceDuration: { } duration, ActivityTotalWeight: { } weight })
        {
            return null;
        }

        return new WeaponCommand(this, list, player, active, item, script, new SequenceFacts(select, transition, duration, weight), now, seed);
    }

    private float OnItem(ClientEntity player, SceneItem item, string attributeClass, float value) =>
        _hooks?.OnOwnedItem(player.OwnAttributes, item, attributeClass, value) ?? value;

    private static ClientEntity? ViewModelOf(ClientEntityList list, ClientEntity player, int slot) =>
        list.All.FirstOrDefault(entity => entity.ViewModelOwner == player.Index && entity.ViewModelSlot == slot);

    private static int Int(float value) => AttributeHooks.RoundFloatToInt(value);

    /// <summary>`m_iReloadStartClipAmount`, `m_IdealActivity` and `m_nIdealSequence`.</summary>
    private readonly record struct Unpredicted(int ReloadStartClipAmount, int IdealActivity, int IdealSequence);

    /// <summary>The weapon's model's answers the animation reads.</summary>
    private sealed record SequenceFacts(
        Func<string, int, ulong, int> SelectWeightedSequence,
        Func<int, int, int> FindTransitionSequence,
        Func<int, IReadOnlyList<float>, float> SequenceDuration,
        Func<string, long> ActivityTotalWeight);

    /// <summary>One command's run on copies of the player's and his active weapon's state.</summary>
    private sealed class WeaponCommand
    {
        private const int InAttack = 1 << 0, InAttack2 = 1 << 11, InReload = 1 << 13; // in_buttons.h:14, :25, :27
        private const int ReloadStart = 0, Reloading = 1, ReloadingContinue = 2, ReloadFinish = 3; // tf_weaponbase.h:61-67
        private const int EffectNoDraw = 0x020; // EF_NODRAW, const.h
        private const int ClassDemoman = 4, ClassSpy = 8, ClassEngineer = 9; // TF_CLASS_*, tf_shareddefs.h
        private const int ActTransition = 2; // ai_activity.h

        private static readonly int ActVmDraw = SharedActivities.IndexOf("ACT_VM_DRAW");
        private static readonly int ActVmIdle = SharedActivities.IndexOf("ACT_VM_IDLE");
        private static readonly int ActVmIdleLowered = SharedActivities.IndexOf("ACT_VM_IDLE_LOWERED");
        private static readonly int ActVmIdleToLowered = SharedActivities.IndexOf("ACT_VM_IDLE_TO_LOWERED");
        private static readonly int ActVmLoweredToIdle = SharedActivities.IndexOf("ACT_VM_LOWERED_TO_IDLE");

        private readonly TfWeaponPrediction _owner;
        private readonly ClientEntityList _list;
        private readonly ClientEntity _player;
        private readonly ClientEntity _weapon;
        private readonly SceneItem _item;
        private readonly string _className;
        private readonly TfWeaponScript _script;
        private readonly SequenceFacts _facts;
        private readonly float _now;
        private readonly int _seed;
        private readonly List<Action> _viewModelSends = [];

        private WeaponSent _sent;
        private WeaponHeld _local;
        private PlayerSent _playerSent;
        private PlayerHeld _buttons;
        private int _sequence;
        private Unpredicted _unpredicted;
        private bool _refused;

        public WeaponCommand(
            TfWeaponPrediction owner, ClientEntityList list, ClientEntity player, ClientEntity weapon, SceneItem item,
            TfWeaponScript script, SequenceFacts facts, float now, int seed)
        {
            _owner = owner;
            _list = list;
            _player = player;
            _weapon = weapon;
            _item = item;
            _className = item.ClassName ?? string.Empty;
            _script = script;
            _facts = facts;
            _now = now;
            _seed = seed;
            _sent = weapon.Weapon;
            _local = weapon.WeaponLocal;
            _sequence = weapon.Sequence;
            _playerSent = player.PlayerNetworked;
            _buttons = player.PlayerLocal;
            _unpredicted = owner._held.GetValueOrDefault(weapon.Index);
        }

        /// <summary>`CBasePlayer::ItemPostFrame`'s dispatch (`baseplayer_shared.cpp:268-288`); false when refused.</summary>
        public bool Run()
        {
            if (_sent.PrimaryAmmoType == TfWeaponData.AmmoMetal || WeaponHook("auto_fires_full_clip") || WeaponHook("can_overload"))
            {
                return false;
            }

            // "cache buttons because some weapons' ItemPostFrame could change m_nButtons against other weapons".
            int cached = _buttons.Buttons;
            if (_now < _playerSent.NextAttack)
            {
                ItemBusyFrame();
            }
            else
            {
                ItemPostFrame();
            }

            _buttons.Buttons = cached;
            return !_refused;
        }

        /// <summary>Writes the copies back, then sends the view model what the command sent it, in order.</summary>
        public void Commit()
        {
            _weapon.Weapon = _sent;
            _weapon.WeaponLocal = _local;
            _weapon.Sequence = _sequence;
            _player.PlayerNetworked = _playerSent;
            _player.PlayerLocal = _buttons;
            _owner._held[_weapon.Index] = _unpredicted;
            foreach (Action send in _viewModelSends)
            {
                send();
            }
        }

        private bool Refuse()
        {
            _refused = true;
            return true;
        }

        /// <summary>`CTFWeaponBase::ItemBusyFrame` (`tf_weaponbase.cpp:2377-2438`).</summary>
        private void ItemBusyFrame()
        {
            if ((_buttons.Buttons & InAttack2) != 0 && !_local.InAttack2)
            {
                // `DoClassSpecialSkill` (`tf_player_shared.cpp:12311-12384`) acts only for these three.
                if (_player.PlayerClass is ClassSpy or ClassDemoman or ClassEngineer && Refuse())
                {
                    return;
                }

                _local.InAttack2 = true;
            }
            else if ((_buttons.Buttons & InAttack2) == 0 && _local.InAttack2)
            {
                _local.InAttack2 = false;
            }

            if ((_buttons.Buttons & InAttack) != 0 && _sent.Clip1 > 0)
            {
                bool abort = false;
                if (_local.ReloadsSingly)
                {
                    if (_sent.ReloadMode != ReloadStart)
                    {
                        _sent.ReloadMode = ReloadStart;
                        abort = true;
                    }
                }
                else if (_local.InReload && _now >= _sent.ReloadPriorNextFire)
                {
                    abort = true;
                }

                if (abort)
                {
                    AbortReload();
                    _local.InReload = false;
                    _playerSent.NextAttack = _now;
                    _sent.NextPrimaryAttack = Math.Max(_now, _sent.ReloadPriorNextFire);
                    _sent.TimeWeaponIdle = _now + _script.Primary.TimeIdle;
                }
            }

            CheckEffectBarRegen();
        }

        /// <summary>`CTFWeaponBase::ItemPostFrame` (`tf_weaponbase.cpp:2443-2497`).</summary>
        private void ItemPostFrame()
        {
            bool needsReload = NeedsReloadForAmmo1(MaxClip1());
            if (_owner.AutoReload() && UsesClipsForAmmo1() && (_buttons.Buttons & (InAttack | InAttack2)) == 0 && needsReload)
            {
                _buttons.Buttons |= InReload;
            }

            if (_local.InAttack && (_buttons.Buttons & InAttack) == 0)
            {
                _local.InAttack = false;
            }

            if (_local.InAttack2 && (_buttons.Buttons & InAttack2) == 0)
            {
                _local.InAttack2 = false;
            }

            CheckEffectBarRegen();
            if (_refused || _sent.Lowered)
            {
                return;
            }

            BaseItemPostFrame();
            if (!_refused && _local.ReloadsSingly)
            {
                ReloadSinglyPostFrame();
            }
        }

        /// <summary>`CBaseCombatWeapon::ItemPostFrame` (`basecombatweapon_shared.cpp:1692-1821`).</summary>
        private void BaseItemPostFrame()
        {
            _local.FireDuration = (_buttons.Buttons & InAttack) != 0 ? _local.FireDuration + _list.IntervalPerTick : 0f;
            if (UsesClipsForAmmo1())
            {
                CheckReload();
            }

            if ((_buttons.Buttons & InAttack2) != 0)
            {
                if (_sent.SecondaryAmmoType >= 0 && AmmoCount(_sent.SecondaryAmmoType) <= 0)
                {
                    if (_local.NextEmptySoundTime < _now)
                    {
                        _sent.NextSecondaryAttack = _local.NextEmptySoundTime = _now + 0.5f;
                    }
                }
                else if (_player.WaterLevel == 3 || _player.PlayerClass == ClassDemoman || _sent.NextSecondaryAttack <= _now)
                {
                    // Underwater, a demo shield's `CanPerformSecondaryAttack` (`tf_weaponbase.cpp:5851-5860`), or `SecondaryAttack`.
                    Refuse();
                    return;
                }
            }

            if ((_buttons.Buttons & InAttack) != 0 && _sent.NextPrimaryAttack <= _now)
            {
                if (_script.MeleeWeapon || !((UsesClipsForAmmo1() && _sent.Clip1 <= 0) || (!UsesClipsForAmmo1() && AmmoCount(_sent.PrimaryAmmoType) <= 0)))
                {
                    // Underwater, or `PrimaryAttack`.
                    Refuse();
                    return;
                }

                HandleFireOnEmpty();
            }

            if (_refused)
            {
                return;
            }

            if ((_buttons.Buttons & InReload) != 0 && _sent.NextPrimaryAttack <= _now && UsesClipsForAmmo1() && !_local.InReload)
            {
                Reload();
                _local.FireDuration = 0f;
            }

            // `CanReload()` is true without `auto_fires_full_clip` (`:1579-1587`).
            if ((_buttons.Buttons & (InAttack | InAttack2 | InReload)) == 0 && !ReloadOrSwitchWeapons() && !_local.InReload)
            {
                WeaponIdle();
            }
        }

        /// <summary>`CBaseCombatWeapon::HandleFireOnEmpty` (`:1823-1840`).</summary>
        private void HandleFireOnEmpty()
        {
            if (_local.FireOnEmpty)
            {
                ReloadOrSwitchWeapons();
                _local.FireDuration = 0f;
                return;
            }

            if (_local.NextEmptySoundTime < _now)
            {
                _local.NextEmptySoundTime = _now + 0.5f;
            }

            _local.FireOnEmpty = true;
        }

        /// <summary>`CBaseCombatWeapon::ReloadOrSwitchWeapons` (`:1376-1409`).</summary>
        private bool ReloadOrSwitchWeapons()
        {
            _local.FireOnEmpty = false;
            if (!HasAnyAmmo() && _sent.NextPrimaryAttack < _now && _sent.NextSecondaryAttack < _now)
            {
                // `SwitchToNextBestWeapon`.
                return (_script.ItemFlags & TfWeaponScript.NoAutoSwitchEmpty) == 0 && Refuse();
            }

            return UsesClipsForAmmo1() && _sent.Clip1 == 0 && (_script.ItemFlags & TfWeaponScript.NoAutoReload) == 0
                && _sent.NextPrimaryAttack < _now && _sent.NextSecondaryAttack < _now && Reload();
        }

        /// <summary>`CTFWeaponBase::CheckReload` (`tf_weaponbase.cpp:6466-6504`): `CBaseCombatWeapon::CheckReload` (`:2140-2192`).</summary>
        private void CheckReload()
        {
            if (!_local.InReload || _sent.NextPrimaryAttack > _now)
            {
                return;
            }

            if (!_local.ReloadsSingly)
            {
                FinishReload();
                _sent.NextPrimaryAttack = _now;
                _sent.NextSecondaryAttack = _now;
                _local.InReload = false;
                return;
            }

            if ((_buttons.Buttons & (InAttack | InAttack2)) != 0 && _sent.Clip1 > 0)
            {
                _local.InReload = false;
            }
            else if (AmmoCount(_sent.PrimaryAmmoType) <= 0)
            {
                FinishReload();
            }
            else if (_sent.Clip1 < MaxClip1())
            {
                _sent.Clip1++;
                RemoveAmmo(1, _sent.PrimaryAmmoType);
                Reload();
            }
            else
            {
                FinishReload();
                _sent.NextPrimaryAttack = _now;
                _sent.NextSecondaryAttack = _now;
            }
        }

        /// <summary>
        /// `CTFScatterGun::FinishReload` (`tf_weapon_shotgun.cpp:414-428`), which calls no base; else `CTFWeaponBase::FinishReload`
        /// (`tf_weaponbase.cpp:6434-6461`) over `CBaseCombatWeapon::FinishReload` (`basecombatweapon_shared.cpp:2197-2224`).
        /// </summary>
        private void FinishReload()
        {
            if (ScatterGuns.Contains(_className))
            {
                if (UsesClipsForAmmo1() && !_local.ReloadsSingly)
                {
                    _sent.Clip1 += Math.Min(MaxClip1() - _sent.Clip1, AmmoCount(_sent.PrimaryAmmoType));

                    // "Takes a whole clip worth of ammo to reload, causing us to lose whatever was chambered."
                    RemoveAmmo(MaxClip1(), _sent.PrimaryAmmoType);
                }

                return;
            }

            if (UsesClipsForAmmo1())
            {
                int primary = Math.Min(MaxClip1() - _sent.Clip1, AmmoCount(_sent.PrimaryAmmoType));
                _sent.Clip1 += primary;
                RemoveAmmo(primary, _sent.PrimaryAmmoType);
            }

            if (_script.MaxClip2 != -1)
            {
                int secondary = Math.Min(_script.MaxClip2 - _sent.Clip2, AmmoCount(_sent.SecondaryAmmoType));
                _sent.Clip2 += secondary;
                RemoveAmmo(secondary, _sent.SecondaryAmmoType);
            }

            if (_local.ReloadsSingly)
            {
                _local.InReload = false;
            }

            // `last_shot_crits` adds or removes `TF_COND_CRITBOOSTED` on the player.
            if (WeaponHook("last_shot_crits"))
            {
                Refuse();
            }
        }

        /// <summary>`CTFWeaponBase::AbortReload` (`:1841-1853`) over `CBaseCombatWeapon::AbortReload` (`:2229-2235`).</summary>
        private void AbortReload()
        {
            _local.InReload = false;
            _sent.ReloadMode = ReloadStart;
        }

        /// <summary>`CTFScatterGun::Reload`'s attribute, then `CTFWeaponBase::Reload` (`tf_weaponbase.cpp:1800-1836`).</summary>
        private bool Reload()
        {
            if (ScatterGuns.Contains(_className) && Int(OnWeapon("set_scattergun_no_reload_single", 0f)) == 1)
            {
                _local.ReloadsSingly = false;
            }

            if (_sent.ReloadMode == ReloadStart && (AmmoCount(_sent.PrimaryAmmoType) <= 0 || _sent.Clip1 >= MaxClip1()))
            {
                return false;
            }

            if (_local.ReloadsSingly)
            {
                return ReloadSingly();
            }

            DefaultReload(MaxClip1(), _script.MaxClip2, "ACT_VM_RELOAD");
            return true;
        }

        /// <summary>`CTFWeaponBase::ReloadSingly` (`:1935-2095`).</summary>
        private bool ReloadSingly()
        {
            if (_sent.NextPrimaryAttack > _now)
            {
                return false;
            }

            // `auto_fires_when_full` fires instead.
            if (WeaponHook("auto_fires_when_full") && (_sent.Clip1 == MaxClip1() || AmmoCount(_sent.PrimaryAmmoType) <= 0))
            {
                return !Refuse();
            }

            switch (_sent.ReloadMode)
            {
                case ReloadStart:
                    SetReloadTimer(SendWeaponAnim("ACT_RELOAD_START") ? SequenceDuration() : _script.Primary.TimeReloadStart);
                    _sent.ReloadMode = Reloading;
                    _unpredicted = _unpredicted with { ReloadStartClipAmount = _sent.Clip1 };
                    return true;
                case Reloading:
                    if (_sent.TimeWeaponIdle > _now)
                    {
                        return false;
                    }

                    _sent.ReloadedThroughAnimEvent = false;
                    SetReloadTimer(SendWeaponAnim("ACT_VM_RELOAD") ? SequenceDuration() : _script.Primary.TimeReload);
                    _sent.ReloadMode = ReloadingContinue;
                    return true;
                case ReloadingContinue:
                    if (_sent.TimeWeaponIdle > _now)
                    {
                        return false;
                    }

                    IncrementAmmo();
                    _sent.ReloadMode = _sent.Clip1 == MaxClip1() || AmmoCount(_sent.PrimaryAmmoType) <= 0 ? ReloadFinish : Reloading;
                    return true;
                default:
                    SendWeaponAnim("ACT_RELOAD_FINISH");
                    _sent.ReloadMode = ReloadStart;
                    return true;
            }
        }

        /// <summary>`CTFWeaponBase::IncrementAmmo` (`:2097-2117`).</summary>
        private void IncrementAmmo()
        {
            if (!_sent.ReloadedThroughAnimEvent && AmmoCount(_sent.PrimaryAmmoType) > 0 && _sent.Clip1 < MaxClip1())
            {
                _sent.Clip1++;
                RemoveAmmo(1, _sent.PrimaryAmmoType);
            }
        }

        /// <summary>`CTFWeaponBase::DefaultReload` (`:2195-2243`).</summary>
        private void DefaultReload(int clipSize1, int clipSize2, string activity)
        {
            bool reloadPrimary = NeedsReloadForAmmo1(clipSize1);
            bool reloadSecondary = _script.MaxClip2 != -1 && Math.Min(clipSize2 - _sent.Clip2, AmmoCount(_sent.SecondaryAmmoType)) != 0;
            if (!reloadPrimary && !reloadSecondary)
            {
                return;
            }

            // "We consider the reload finished 0.2 sec before the anim is".
            float reloadTime;
            if (SendWeaponAnim(activity))
            {
                reloadTime = SequenceDuration() - 0.2f;
            }
            else
            {
                reloadTime = reloadSecondary ? _script.Secondary.TimeReload : _script.Primary.TimeReload;
            }

            SetReloadTimer(reloadTime);
            _local.InReload = true;
        }

        /// <summary>`CTFWeaponBase::SetReloadTimer` (`:2266-2345`).</summary>
        private void SetReloadTimer(float reloadTime)
        {
            float baseReloadTime = reloadTime;
            reloadTime = OnWeapon("mult_reload_time", reloadTime);
            reloadTime = OnWeapon("mult_reload_time_hidden", reloadTime);
            reloadTime = OnWeapon("fast_reload", reloadTime);
            reloadTime = OnPlayer("hwn_mult_reload_time", reloadTime);

            int rune = TfAmmo.CarryingRuneType(_player.Conditions);
            if (rune == TfAmmo.RuneHaste)
            {
                reloadTime *= _player.Conditions.Has(TfAmmo.PowerupModeDominant) ? 0.50f : 0.20f;
            }
            else if (rune == TfAmmo.RuneKing || _player.Conditions.Has(TfAmmo.KingBuffed))
            {
                reloadTime *= 0.75f;
            }

            if (_player.NumHealers == 1)
            {
                reloadTime = OnPlayer("mult_reload_time_while_healed", reloadTime);
            }

            reloadTime = Math.Max(reloadTime, 0.00001f);
            float rate = baseReloadTime / reloadTime;
            foreach (ClientEntity? viewModel in (ClientEntity?[])[ViewModelOf(_list, _player, 0), ViewModelOf(_list, _player, 1)])
            {
                if (viewModel is not null)
                {
                    _viewModelSends.Add(() => viewModel.PlaybackRate = rate);
                }
            }

            _sent.ReloadPriorNextFire = _sent.NextPrimaryAttack;
            float time = _now + reloadTime;
            _playerSent.NextAttack = time;
            _sent.NextPrimaryAttack = Math.Max(time, _sent.ReloadPriorNextFire);
            _sent.TimeWeaponIdle = time;
        }

        /// <summary>`CTFWeaponBase::ReloadSinglyPostFrame` (`:2657-2674`).</summary>
        private void ReloadSinglyPostFrame()
        {
            if (_sent.TimeWeaponIdle > _now)
            {
                return;
            }

            if ((_sent.Clip1 == 0 && AmmoCount(_sent.PrimaryAmmoType) > 0) || _sent.ReloadMode != ReloadStart)
            {
                Reload();
            }
        }

        /// <summary>`CTFWeaponBase::WeaponIdle` (`:2758-2796`), with `WeaponShouldBeLowered` (`:2679-2690`).</summary>
        private void WeaponIdle()
        {
            int ideal = _unpredicted.IdealActivity;
            bool lowered = _sent.Lowered && (ideal == ActVmIdleLowered || ideal == ActVmIdle || ideal == ActVmIdleToLowered || ideal == ActVmLoweredToIdle);
            if (lowered)
            {
                if ((_local.Activity != ActVmIdleLowered && _local.Activity != ActVmIdleToLowered && _local.Activity != ActTransition)
                    || _now > _sent.TimeWeaponIdle)
                {
                    SendWeaponAnim("ACT_VM_IDLE_LOWERED");
                }
            }
            else if (_local.Activity == ActVmIdleLowered)
            {
                SendWeaponAnim("ACT_VM_IDLE");
            }
            else if (_now > _sent.TimeWeaponIdle && !(_local.ReloadsSingly && _sent.ReloadMode != ReloadStart))
            {
                SendWeaponAnim("ACT_VM_IDLE");
                _sent.TimeWeaponIdle = _now + SequenceDuration();
            }
        }

        /// <summary>
        /// `CTFWeaponBase::SendWeaponAnim` (`:783-814`) with no inspect, `CBaseCombatWeapon::SendWeaponAnim` (`:1213-1229`)
        /// and `SetIdealActivity` (`:2393-2427`).
        /// </summary>
        private bool SendWeaponAnim(string activity)
        {
            if (_refused)
            {
                return false;
            }

            ItemSchema? schema = _owner._items;
            int? definition = _item.DefinitionIndex;
            string translated = ViewModelActivities.Translate(
                activity,
                definition is { } hands && schema?.AttachesToHands(hands) is true,
                definition is { } overridden && schema is not null ? name => schema.ActivityOverride(overridden, _player.Team, name) : null,
                _className == "CTFPistol_ScoutSecondary" ? 1 : _owner._scripts.WeaponType(_className, _player.PlayerClass) ?? 0,
                definition is { } slot && schema is not null ? schema.AnimSlot(slot) : -1);
            int ideal = SharedActivities.IndexOf(translated);
            if (ideal < 0)
            {
                return !Refuse();
            }

            // `SelectWeightedSequence` draws its roll from `SharedRandomInt` in prediction (`animation.cpp:311-314`).
            long total = _facts.ActivityTotalWeight(translated);
            int roll = total > 0 ? SharedRandom.RandomInt(_seed, "SelectWeightedSequence", 0, (int)total - 1) : 0;
            int idealSequence = _facts.SelectWeightedSequence(translated, _sequence, (ulong)roll);
            if (idealSequence == -1)
            {
                return false;
            }

            _unpredicted = _unpredicted with { IdealActivity = ideal, IdealSequence = idealSequence };
            int next = _facts.FindTransitionSequence(_sequence, idealSequence);
            bool visible = ViewModelOf(_list, _player, 0) is { } viewModel && (viewModel.Effects & EffectNoDraw) == 0;
            if (ideal != ActVmDraw && visible && next != idealSequence)
            {
                _local.Activity = ActTransition;
                _sequence = next;
            }
            else
            {
                _local.Activity = ideal;
                _sequence = idealSequence;
            }

            SendViewModelAnim(_sequence);
            _sent.TimeWeaponIdle = _now + SequenceDuration();
            return true;
        }

        /// <summary>`CBaseCombatWeapon::SendViewModelAnim` (`:1113-1136`), less `SetViewModel`.</summary>
        private void SendViewModelAnim(int sequence)
        {
            if (sequence >= 0 && ViewModelOf(_list, _player, 0) is { } viewModel)
            {
                float now = _now;
                _viewModelSends.Add(() => viewModel.SendViewModelMatchingSequence(sequence, now));
            }
        }

        /// <summary>`SequenceDuration()` of the weapon's sequence.</summary>
        private float SequenceDuration() => _facts.SequenceDuration(_sequence, []);

        /// <summary>`CheckEffectBarRegen` (`:6544-6562`) returns at once only for a zero timer.</summary>
        private void CheckEffectBarRegen()
        {
            if (_sent.EffectBarRegenTime != 0f)
            {
                Refuse();
            }
        }

        /// <summary>`CTFWeaponBase::NeedsReloadForAmmo1` (`:2154-2170`).</summary>
        private bool NeedsReloadForAmmo1(int clipSize1) =>
            UsesClipsForAmmo1() && Math.Min(clipSize1 - _sent.Clip1, AmmoCount(_sent.PrimaryAmmoType)) != 0;

        /// <summary>`CBaseCombatWeapon::HasAnyAmmo` (`basecombatweapon_shared.cpp:1239-1247`) and its halves.</summary>
        private bool HasAnyAmmo()
        {
            if (_sent.PrimaryAmmoType < 0 && _sent.SecondaryAmmoType < 0)
            {
                return true;
            }

            bool hasPrimary = (UsesClipsForAmmo1() && _sent.Clip1 > 0) || AmmoCount(_sent.PrimaryAmmoType) > 0;
            bool hasSecondary = (_script.MaxClip2 != -1 && _sent.Clip2 > 0) || AmmoCount(_sent.SecondaryAmmoType) > 0;
            return hasPrimary || hasSecondary;
        }

        private bool UsesClipsForAmmo1() => MaxClip1() != -1;

        private int MaxClip1() => TfAmmo.MaxClip1(OnWeapon, _className, _script.MaxClip1, _player.Conditions);

        /// <summary>`GetAmmoCount`: 0 for an index outside the slots (`basecombatcharacter_shared.cpp:173`).</summary>
        private int AmmoCount(int ammoType) => ammoType is >= 0 and < ClientEntity.MaxAmmoSlots ? _playerSent.Ammo[ammoType] : 0;

        /// <summary>`RemoveAmmo` (`basecombatcharacter_shared.cpp:129`): nothing for no count, never below zero.</summary>
        private void RemoveAmmo(int count, int ammoType)
        {
            if (count <= 0 || ammoType is < 0 or >= ClientEntity.MaxAmmoSlots)
            {
                return;
            }

            AmmoCounts ammo = _playerSent.Ammo;
            ammo[ammoType] = Math.Max(ammo[ammoType] - count, 0);
            _playerSent.Ammo = ammo;
        }

        private bool WeaponHook(string attributeClass) => Int(OnWeapon(attributeClass, 0f)) != 0;

        private float OnWeapon(string attributeClass, float value) => _owner.OnItem(_player, _item, attributeClass, value);

        private float OnPlayer(string attributeClass, float value) =>
            _owner._hooks?.OnOwner(
                _player.OwnAttributes,
                _list.All.Where(entity => entity.IsTfWeapon && entity.WeaponOwner == _player.Index).Select(entity => entity.Item).OfType<SceneItem>(),
                attributeClass,
                value) ?? value;
    }
}
