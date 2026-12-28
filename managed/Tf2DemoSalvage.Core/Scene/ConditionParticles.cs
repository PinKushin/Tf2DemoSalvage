using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The particles a player's conditions put on him: the client's half of `CTFPlayerShared::OnConditionAdded` and
/// `OnConditionRemoved` (`tf_player_shared.cpp:1571-2230`), kept where the engine keeps each `m_p…Effect` (B987).
/// </summary>
/// <remarks>
/// Each body is quoted by its lines beside its case in <see cref="Added"/> and <see cref="Removed"/>, and in
/// `ConditionParticlesConformanceTests`. Run from <see cref="ClientEntityList"/>'s `CTFPlayerShared::OnDataChanged`, on the words the
/// frame's packets left.
///
/// **Not here, because it is elsewhere**: the crit glow (<see cref="CritBoostGlow"/>), the overheal's pluses
/// (<see cref="OverhealEffects"/>), what stands over his head (<see cref="OverheadEffects"/>) and the screen's overlay
/// (<see cref="ScreenOverlay"/>). *Not built*: the taunt's own effect, which its item names from the watcher's inventory; what only
/// Mann vs. Machine's bots do (`bot_radio_waves`, no sparkle after a teleport); the karts'; a respawn's end of the Eyelander's eye
/// (`c_tf_player.cpp:7932`), whose condition his death took already.
/// </remarks>
internal sealed class ConditionParticles
{
    /// <summary>Each `HPARTICLEFFECT` of `C_TFPlayer` this keeps.</summary>
    private enum Slot
    {
        Burning, Teleporter, SpeedBoost, RadiusHeal, MegaHeal, Urine, Milk, Gas, Offense, Defense, Regeneration, NoHealing, Stunned, Sapped,
        Disguising, PhaseStanding, RunePlague, King, KingRune, Eye,
    }

    /// <summary>`PATTACH_ABSORIGIN`, `_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOrigin = 0, AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>`TF_STUN_NO_EFFECTS`, `TF_STUN_BY_TRIGGER` (`tf_shareddefs.h:1338`, `:1340`).</summary>
    private const int StunNoEffects = 1 << 5, StunByTrigger = 1 << 7;

    /// <summary>The conditions with a case of their own here, by `ETFCond` (`tf_shareddefs.h:688-822`).</summary>
    internal const int Teleported = 6, FeignDeath = 13, Phase = 14, DemoBuff = 18, RadiusHeal = 20, DefenseBuff = 26, MadMilk = 27, MegaHeal = 28,
        RegenOnDamageBuff = 29, NoHealingDamageBuff = 31, SpeedBoost = 32, DefenseBuffNoCritBlock = 42, DefenseBuffHigh = 45, Sapped = 50,
        HalloweenBombHead = 53, RadiusHealOnDamage = 55, KartDash = 83, PasstimeInterception = 106, RuneKing = 109, RunePlague = 110, Plague = 112, KingBuffed = 113,
        Gas = 123;

    /// <summary>`TF_COND_LAST` rounded up to the words that carry them.</summary>
    private const int Words = 5, PerWord = 32;

    /// <summary>`MAX_DECAPITATIONS`: the eye's brightest.</summary>
    private const int BrightestEye = 4;

    /// <summary>`TF_CLASS_MEDIC`.</summary>
    private const int Medic = 5;

    /// <summary>Each held effect's place in the client's created effects.</summary>
    private readonly Dictionary<Slot, int> _held = [];

    /// <summary>`m_iOldDecapitations`.</summary>
    private int _decapitations;

    /// <summary>`m_bPulseRadiusHeal`.</summary>
    private bool _healing;

    /// <summary>`CTFPlayerShared::OnDataChanged` as far as these effects go, with `C_TFPlayer::OnDataChanged`'s king before it.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    /// <param name="was">His conditions before the frame's packets.</param>
    /// <param name="landed">His conditions as they left them.</param>
    /// <param name="now">The same once `InvisibilityThink` has uncloaked one who cannot be cloaked.</param>
    /// <param name="disguised">Whether his disguise's class or team changed.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    public void DataChanged(
        ClientEntityList list, ClientEntity player, PlayerConditions was, PlayerConditions landed, PlayerConditions now, bool disguised, float curtime)
    {
        Player him = new(list, player, landed);

        FadeStun(him, curtime);
        Pulse(him);
        UpdateKing(him);

        for (int condition = 0; was != landed && condition < Words * PerWord; condition++)
        {
            bool has = landed.Has(condition);

            if (has == was.Has(condition))
            {
                continue;
            }

            // `m_flBurnEffectStartTime` (`:7306`, `:6884`), by the same `curtime` the skin's glow is then read by (B1092).
            if (condition == PlayerConditions.Burning)
            {
                player.BurnStartSeconds = has ? curtime : null;
            }

            if (has)
            {
                Added(him, condition);
            }
            else
            {
                Removed(him, condition);
            }
        }

        if (disguised)
        {
            UpdateSpyState(him);
        }

        if (now != landed)
        {
            UpdateSpyState(him with { Conditions = now });
        }

        Think(him);
    }

    /// <summary>`OnConditionAdded`.</summary>
    private void Added(in Player him, int condition)
    {
        switch (condition)
        {
            // `:7294-7311`. The recorder under Pyrovision has none on himself.
            case PlayerConditions.Burning:
                if (!(him.IsLocal && him.List.LocalPyrovision))
                {
                    Start(him, Slot.Burning, him.IsRed ? "burningplayer_red" : "burningplayer_blue");
                }

                break;

            // `:6556-6562`.
            case Teleported:
                UpdateTeleported(him);
                break;

            // `:4351-4364`: "No speedlines at all for stealth or feign death".
            case SpeedBoost:
                if (!him.Conditions.Has(PlayerConditions.Stealthed) && !him.Conditions.Has(FeignDeath))
                {
                    Start(him, Slot.SpeedBoost, "speed_boost_trail");
                }

                break;

            // `:6343-6376`.
            case RadiusHeal:
                AddRadiusHeal(him);
                break;

            // `OnAddRadiusHealOnDamage`, and the Amputator's taunt (`OnAddTaunting`, `:4540`, `:4001-4011`): the ring comes at the next pulse.
            case RadiusHealOnDamage:
                _healing = true;
                break;

            case PlayerConditions.Taunting:
                _healing |= him.Entity.TauntIndex == 0 && him.List.ActiveWeaponOf(him.Entity) is { } weapon &&
                    him.List.WeaponAttribute(weapon, "enables_aoe_heal") == 1;
                break;

            // `:6410-6427`.
            case MegaHeal:
                Start(him, Slot.MegaHeal, him.IsRed ? "medic_megaheal_red" : "medic_megaheal_blue");
                break;

            // `:3590-3598`, `:3809-3814`: control point 1 on him too.
            case PlayerConditions.Urine:
                Start(him, Slot.Urine, "peejar_drips", onHimTwice: true);
                break;

            case MadMilk:
                Start(him, Slot.Milk, "peejar_drips_milk", onHimTwice: true);
                break;

            // `:7642-7655`: "You'll only have the drip effect from the opposing team".
            case Gas:
                if (!him.Conditions.Has(PlayerConditions.Burning))
                {
                    Start(him, Slot.Gas, him.IsBlue ? "gas_can_drips_red" : "gas_can_drips_blue", onHimTwice: true);
                }

                break;

            // The banners, one effect each (`:4188-4270`).
            case PlayerConditions.OffenseBuff:
                Start(him, Slot.Offense, him.SoldierBuff);
                break;

            case DefenseBuff or DefenseBuffNoCritBlock or DefenseBuffHigh:
                Start(him, Slot.Defense, him.SoldierBuff);
                break;

            case RegenOnDamageBuff:
                Start(him, Slot.Regeneration, him.SoldierBuff);
                break;

            case NoHealingDamageBuff:
                Start(him, Slot.NoHealing, him.SoldierBuff);
                break;

            case PlayerConditions.Stunned:
                AddStun(him);
                break;

            // `:4404-4413`.
            case Sapped:
                Start(him, Slot.Sapped, "sapper_sentry1_fx", "head");
                break;

            case PlayerConditions.Disguising:
                AddDisguising(him);
                break;

            // `:3377-3392`: the smoke is let go of and not stopped.
            case PlayerConditions.Disguised:
                _held.Remove(Slot.Disguising);
                UpdateSpyState(him);
                break;

            // `:7029-7036`. The recorder's own runs as he is predicted and not at the sync (`bFirstPrediction`, `:6957`); no condition is
            // predicted here, so his runs at the sync.
            case PlayerConditions.Stealthed or PlayerConditions.StealthedUserBuff:
                him.List.Particles.StopParticles(him.Entity.Index, "balloontoss_drip", null, him.List.FrameTick);
                UpdateSpyState(him);
                break;

            // `:3536-3540`, `:6151-6155`.
            case Phase or PlayerConditions.ShieldCharge:
                UpdatePhase(him);
                break;

            // `:5731-5734`.
            case PasstimeInterception:
                Start(him, Slot.PhaseStanding, "warp_version");
                break;

            // `:6263-6269`.
            case DemoBuff:
                UpdateEye(him, him.Entity.Decapitations);
                break;

            // `:5780-5784`, with no test of one held.
            case RunePlague:
                _held.Remove(Slot.RunePlague);
                Start(him, Slot.RunePlague, "powerup_plague_carrier");
                break;

            default:
                break;
        }
    }

    /// <summary>`OnConditionRemoved`.</summary>
    private void Removed(in Player him, int condition)
    {
        switch (condition)
        {
            // `:6857-6873`: steam where he stood, for one who went into water.
            case PlayerConditions.Burning:
                if (him.Entity.OldWaterLevel > 0)
                {
                    him.List.Particles.Create(
                        him.Entity.Index, "water_burning_steam", AbsOrigin, -1, him.List.FrameTick, at: (him.Entity.AbsOrigin, him.Entity.AbsAngles),
                        whoeverWatches: true);
                }

                Stop(him, Slot.Burning);
                break;

            case Teleported:
                UpdateTeleported(him);
                break;

            // `:4379-4386`; a kart's dash ends it too (`:5385-5390`).
            case SpeedBoost or KartDash:
                Stop(him, Slot.SpeedBoost);
                break;

            case RadiusHeal:
                Stop(him, Slot.RadiusHeal);
                break;

            case MegaHeal:
                Stop(him, Slot.MegaHeal);
                break;

            case PlayerConditions.Urine:
                Stop(him, Slot.Urine);
                break;

            case MadMilk:
                Stop(him, Slot.Milk);
                break;

            case Gas:
                Stop(him, Slot.Gas);
                break;

            case PlayerConditions.OffenseBuff:
                Stop(him, Slot.Offense);
                break;

            // Any of the three ends the one effect (`:2001`).
            case DefenseBuff or DefenseBuffNoCritBlock or DefenseBuffHigh:
                Stop(him, Slot.Defense);
                break;

            case RegenOnDamageBuff:
                Stop(him, Slot.Regeneration);
                break;

            case NoHealingDamageBuff:
                Stop(him, Slot.NoHealing);
                break;

            case PlayerConditions.Stunned:
                Stop(him, Slot.Stunned);
                break;

            case Sapped:
                Stop(him, Slot.Sapped);
                break;

            case PlayerConditions.Disguising:
                Stop(him, Slot.Disguising);
                break;

            // `:7236-7257`: a predictable spy's own returns first.
            case PlayerConditions.Disguised:
                if (!him.Entity.Predictable)
                {
                    UpdateSpyState(him);
                }

                break;

            case PlayerConditions.Stealthed or PlayerConditions.StealthedUserBuff:
                UpdateSpyState(him);
                break;

            case Phase or PlayerConditions.ShieldCharge or PasstimeInterception:
                Stop(him, Slot.PhaseStanding);
                break;

            case DemoBuff:
                UpdateEye(him, 0);
                break;

            case RunePlague:
                Stop(him, Slot.RunePlague);
                break;

            // `:5066`, `:6477`: `EndKingBuffRadiusEffect` ends both.
            case RuneKing or KingBuffed:
                EndKing(him);
                break;

            // `OnRemoveRadiusHealOnDamage`, `OnRemoveTaunting` (`tf_player_shared.cpp:4545`, `:4050`).
            case RadiusHealOnDamage or PlayerConditions.Taunting:
                StopHealing(him);
                break;

            // `:5456`: `ParticleProp()->StopEmission()`, everything on him. Each handle is null once its effect has faded.
            case PlayerConditions.HalloweenGhostMode:
                him.List.Particles.StopEmission(him.Entity.Index, him.List.FrameTick);
                _held.Clear();
                break;

            default:
                break;
        }
    }

    /// <summary>`UpdateSpyStateChange` (`c_tf_player.cpp:10014-10050`), what of it is these.</summary>
    private void UpdateSpyState(in Player him)
    {
        UpdateTeleported(him);

        if (him.Conditions.IsStealthed)
        {
            Stop(him, Slot.SpeedBoost);
            Stop(him, Slot.RadiusHeal);
        }
    }

    /// <summary>`UpdateRecentlyTeleportedEffect` (`c_tf_player.cpp:5104-5168`).</summary>
    private void UpdateTeleported(in Player him)
    {
        if (!ShowsTeleported(him))
        {
            Stop(him, Slot.Teleporter);

            return;
        }

        int? team = him.Conditions.Has(PlayerConditions.Disguised) ? him.Entity.DisguiseTeam : him.Entity.Team;
        string? system = team switch
        {
            SceneTeams.Red => "player_recent_teleport_red",
            SceneTeams.Blu => "player_recent_teleport_blue",
            _ => null,
        };

        if (system is not null)
        {
            Start(him, Slot.Teleporter, system);
        }
    }

    /// <summary>`ShouldShowRecentlyTeleported` (`tf_player_shared.cpp:6578-6615`): a spy's gives away whose teleporter he took.</summary>
    private static bool ShowsTeleported(in Player him)
    {
        if (him.Conditions.IsStealthed || !him.Conditions.Has(Teleported))
        {
            return false;
        }

        if (him.Entity.PlayerClass != LoserState.Spy)
        {
            return true;
        }

        bool ownTeams = him.Entity.TeleporterTeam == him.Entity.Team;

        return him.Conditions.Has(PlayerConditions.Disguised) && him.Entity.DisguiseTeam != him.Entity.Team
            ? !ownTeams && (him.IsLocal || him.Entity.Team != him.LocalTeam)
            : ownTeams;
    }

    /// <summary>`OnAddRadiusHeal` (`:6343-6376`).</summary>
    private void AddRadiusHeal(in Player him)
    {
        if (him.Conditions.IsStealthed)
        {
            Stop(him, Slot.RadiusHeal);

            return;
        }

        bool asOurs = him.Entity.PlayerClass == LoserState.Spy && him.Conditions.Has(PlayerConditions.Disguised) && him.Entity.DisguiseTeam == him.LocalTeam;
        int? team = asOurs ? him.LocalTeam : him.Entity.Team;

        Start(him, Slot.RadiusHeal, team == SceneTeams.Red ? "medic_healradius_red_buffed" : "medic_healradius_blue_buffed");
    }

    /// <summary>`OnAddStunned` (`:7341-7364`).</summary>
    private void AddStun(in Player him)
    {
        ClientEntity player = him.Entity;

        if ((ClientEntityList.IsControlStunned(player, him.Conditions) ||
                LoserState.IsLoserStateStunned(him.Conditions, player.StunIndex, player.StunFlags)) &&
            (player.StunFlags & StunNoEffects) == 0)
        {
            bool frightened = (player.StunFlags & StunByTrigger) != 0 || him.Conditions.Has(HalloweenBombHead);

            Start(him, Slot.Stunned, frightened ? "yikes_fx" : "conc_stars", "head");
        }
    }

    /// <summary>
    /// `ConditionThink`'s end of the stars (`:3212-3226`), once an update as <see cref="Pulse"/>: a control stun past its fade, whose end is
    /// `CONTROL_STUN_ANIM_TIME` on, or a stun that says it has none.
    /// </summary>
    private void FadeStun(in Player him, float curtime)
    {
        ClientEntity player = him.Entity;

        if (_held.ContainsKey(Slot.Stunned) && player.StunIndex >= 0 &&
            ((player.StunFlags & StunNoEffects) != 0 ||
                (ClientEntityList.IsControlStunned(player, him.Conditions) && curtime > player.ActiveStun.ExpireTime - ClientEntityList.ControlStunAnimTime)))
        {
            Stop(him, Slot.Stunned);
        }
    }

    /// <summary>`OnAddDisguising` (`:3351-3372`): a predictable spy's own returns while the conditions are synced.</summary>
    private void AddDisguising(in Player him)
    {
        if (!him.Entity.Predictable && !him.IsLocal && (!him.Conditions.IsStealthed || !him.IsEnemy))
        {
            _held.Remove(Slot.Disguising);
            Start(him, Slot.Disguising, him.IsRed ? "spy_start_disguise_red" : "spy_start_disguise_blue");
        }
    }

    /// <summary>`UpdatePhaseEffects` (`:13245-13275`): the shimmer of one standing.</summary>
    /// <remarks>`GetAbsVelocity()` is networked to the recorder alone, so anybody else stands as the client has it.</remarks>
    private void UpdatePhase(in Player him)
    {
        float most = him.Entity.MaxSpeed ?? 0f;
        float[] velocity = him.Entity.Velocity;
        float speed = (velocity[0] * velocity[0]) + (velocity[1] * velocity[1]) + (velocity[2] * velocity[2]);

        if (him.Conditions.Has(PlayerConditions.ShieldCharge) || speed >= most * most * 0.1f)
        {
            Stop(him, Slot.PhaseStanding);
        }
        else if (him.Entity.EnergyDrinkMeter < 100f)
        {
            Start(him, Slot.PhaseStanding, "warp_version");
        }
    }

    /// <summary>The king's ring in Mannpower (`c_tf_player.cpp:4491-4533`), and the king's own (`tf_player_shared.cpp:14433-14456`).</summary>
    private void UpdateKing(in Player him)
    {
        if (!him.List.GameRules.PowerupMode)
        {
            return;
        }

        if (!him.Conditions.Has(KingBuffed))
        {
            // `else if ( m_pKingBuffRadiusEffect ) EndKingBuffRadiusEffect()`, which ends both.
            if (_held.ContainsKey(Slot.King))
            {
                EndKing(him);
            }
        }
        else
        {
            int? team = him.Entity.Team;

            if (him.Entity.PlayerClass == LoserState.Spy && him.Conditions.Has(PlayerConditions.Disguised) &&
                (him.IsLocal || him.Entity.Team != him.LocalTeam))
            {
                team = him.Entity.DisguiseTeam;
            }

            Start(him, Slot.King, team == SceneTeams.Red ? "powerup_king_red" : "powerup_king_blue");
        }
    }

    /// <summary>`EndKingBuffRadiusEffect` (`:6323-6337`).</summary>
    private void EndKing(in Player him)
    {
        Stop(him, Slot.King);
        Stop(him, Slot.KingRune);
    }

    /// <summary>
    /// `SharedThink`'s rings, `PulseMedicRadiusHeal` and `PulseKingRuneBuff` (`:3167-3168`, `:14365-14381`, `:14387-14457`), which
    /// `OnPreDataChanged` runs once an update for anybody not predicted (`:1427-1430`).
    /// </summary>
    private void Pulse(in Player him)
    {
        // "If we're set to heal, make sure it's still valid" (`:14293-14298`), for good once it is not.
        if (_healing && (him.Entity.DeadFlag || (him.Entity.PlayerClass != Medic && !him.Conditions.Has(RadiusHealOnDamage))))
        {
            StopHealing(him);
        }

        // In his own team's color.
        if (_healing)
        {
            Start(him, Slot.RadiusHeal, him.IsRed ? "medic_healradius_red_buffed" : "medic_healradius_blue_buffed");
        }

        if (him.Entity.DeadFlag || him.Conditions.IsStealthed || !him.Conditions.Has(RuneKing))
        {
            return;
        }

        if (him.Entity.KingRuneBuffActive && !him.Conditions.Has(Plague))
        {
            Start(him, Slot.KingRune, him.IsRed ? "powerup_king_red" : "powerup_king_blue");
        }
        else
        {
            EndKing(him);
        }
    }

    /// <summary>`Heal_Radius( false )` (`:14245-14271`).</summary>
    private void StopHealing(in Player him)
    {
        _healing = false;
        Stop(him, Slot.RadiusHeal);
    }

    /// <summary>`ClientDemoBuffThink` (`:6507-6517`), and the recorder's shimmer when bonked, his alone (`:14096-14099`).</summary>
    private void Think(in Player him)
    {
        int heads = him.Entity.Decapitations;

        if (him.Conditions.Has(DemoBuff) && heads > 0 && heads != _decapitations)
        {
            _decapitations = heads;
            UpdateEye(him, heads);
        }

        if (him.IsLocal && him.Conditions.Has(Phase))
        {
            UpdatePhase(him);
        }
    }

    /// <summary>`UpdateDemomanEyeEffect` (`c_tf_player.cpp:10349-10386`).</summary>
    private void UpdateEye(in Player him, int heads)
    {
        Stop(him, Slot.Eye);

        if (heads > 0)
        {
            Start(him, Slot.Eye, $"eye_powerup_green_lvl_{Math.Min(heads, BrightestEye)}", "eyeglow_L");
        }
    }

    /// <summary>`if ( !m_pEffect ) m_pEffect = ParticleProp()->Create( … )`; an attachment nobody has makes none.</summary>
    private void Start(in Player him, Slot slot, string system, string? attachment = null, bool onHimTwice = false)
    {
        if (_held.ContainsKey(slot))
        {
            return;
        }

        int? at = attachment is null ? -1 : him.Entity.Model?.LookupAttachment?.Invoke(attachment);

        if (attachment is not null && at is not > 0)
        {
            return;
        }

        _held[slot] = him.List.Particles.Create(
            him.Entity.Index, system, attachment is null ? AbsOriginFollow : PointFollow, at!.Value, him.List.FrameTick,
            points: onHimTwice ? [(1, him.Entity.Index)] : null, whoeverWatches: true);
    }

    /// <summary>`if ( m_pEffect ) { ParticleProp()->StopEmission( m_pEffect ); m_pEffect = NULL; }`.</summary>
    private void Stop(in Player him, Slot slot)
    {
        if (_held.Remove(slot, out int held))
        {
            him.List.Particles.StopCreated(him.Entity.Index, held, him.List.FrameTick);
        }
    }

    /// <summary>`m_pOuter` and what is asked of him.</summary>
    private readonly record struct Player(ClientEntityList List, ClientEntity Entity, PlayerConditions Conditions)
    {
        public bool IsLocal => Entity.Index == List.LocalPlayer;

        public int? LocalTeam => List.Get(List.LocalPlayer)?.Team;

        public bool IsRed => Entity.Team == SceneTeams.Red;

        public bool IsBlue => Entity.Team == SceneTeams.Blu;

        public bool IsEnemy => (LocalTeam, Entity.Team) is (SceneTeams.Red, SceneTeams.Blu) or (SceneTeams.Blu, SceneTeams.Red);

        /// <summary>`GetSoldierBuffEffectName` (`tf_player_shared.cpp:4158-4183`).</summary>
        public string SoldierBuff
        {
            get
            {
                if (!IsBlue)
                {
                    return "soldierbuff_red_soldier";
                }

                return List.GameRules.MannVsMachine ? "soldierbuff_mvm" : "soldierbuff_blue_soldier";
            }
        }
    }
}
