using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The five condition bitfields a TF player networks, read the way the engine reads them.
/// </summary>
/// <param name="Cond"><c>m_nPlayerCond</c> OR <c>m_ConditionList</c>'s <c>_condition_bits</c>, conditions 0..31 (B902).</param>
/// <param name="Ex"><c>m_nPlayerCondEx</c>, conditions 32..63.</param>
/// <param name="Ex2"><c>m_nPlayerCondEx2</c>, conditions 64..95.</param>
/// <param name="Ex3"><c>m_nPlayerCondEx3</c>, conditions 96..127.</param>
/// <param name="Ex4"><c>m_nPlayerCondEx4</c>, conditions 128..159.</param>
/// <remarks>
/// **<c>CTFPlayerShared::InCond</c>, <c>tf_player_shared.cpp:1209</c>**, and its
/// <c>CConditionVars</c> constructor at <c>:1041</c>, which picks the variable by range and
/// subtracts that range's base to get the bit. Five variables rather than one because TF has long
/// since passed 32 conditions — 31 of `DT_TFPlayerShared`'s 66 fields live past the first.
///
/// **This project read none of them.** `docs/WIRE-COVERAGE.md` reports `DT_TFPlayerShared` at 0 of
/// 66, and the owner's recording carries `m_nPlayerCond` through `m_nPlayerCondEx3` — measured on
/// the demo, not assumed from the SDK.
///
/// **The other half of the engine's first line is in <see cref="Cond"/> too** (B902):
/// <c>if ( eCond &lt; 32 &amp;&amp; m_ConditionList.InCond( eCond ) ) return true;</c>. This first said the list was a
/// networked `CUtlVector` of records and left it out — wrong: what is networked is one word, `_condition_bits`
/// (`tf_condition.cpp:25-33`), and it is the ONLY place `TF_COND_CRITBOOSTED` is set (`tf_player_shared.cpp:1135-1139`).
/// `EntityState.Conditions` ORs it into the first word.
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification =
        "Ex, Ex2, Ex3 and Ex4 are Valve's own names for these fields — m_nPlayerCondEx and "
        + "the rest, tf_player_shared.cpp:1099. Renaming them to the analyzer's numeric "
        + "convention would break the one property that matters here: a grep for the wire "
        + "name finds the code that reads it. docs/memory/wire-names-are-strings.md.")]
public readonly record struct PlayerConditions(int Cond, int Ex, int Ex2, int Ex3, int Ex4)
{
    /// <summary><c>TF_COND_AIMING</c>, <c>tf_shareddefs.h:690</c> — a sniper aiming, a heavy's minigun spun up.</summary>
    /// <remarks>
    /// **On a heavy it freezes the air-walk.** <c>CTFPlayerAnimState::HandleJumping</c> returns before the air walk
    /// while a heavy has it (<c>tf_playeranimstate.cpp:1439-1440</c>), so <c>m_bInAirWalk</c> is neither set nor
    /// cleared until he stops.
    /// </remarks>
    public const int Aiming = 0;

    /// <summary><c>TF_COND_STUNNED</c>, <c>tf_shareddefs.h:705</c> — "Any type of stun. Check iStunFlags for more info."</summary>
    public const int Stunned = 15;

    /// <summary>`TF_COND_TAUNTING` (`tf_shareddefs.h:697`).</summary>
    public const int Taunting = 7;

    /// <summary>`TF_COND_PHASE` (`tf_shareddefs.h:704`), Bonk! Atomic Punch.</summary>
    public const int Phase = 14;

    /// <summary>`TF_COND_HALLOWEEN_BOMB_HEAD` (`tf_shareddefs.h:743`).</summary>
    public const int HalloweenBombHead = 53;

    /// <summary>`TF_COND_HALLOWEEN_THRILLER` (`tf_shareddefs.h:744`), the forced dance.</summary>
    public const int HalloweenThriller = 54;

    /// <summary>`TF_COND_HALLOWEEN_GIANT` (`tf_shareddefs.h:764`).</summary>
    public const int HalloweenGiant = 74;

    /// <summary>`TF_COND_HALLOWEEN_TINY` (`tf_shareddefs.h:765`).</summary>
    public const int HalloweenTiny = 75;

    /// <summary>`TF_COND_MELEE_ONLY` (`tf_shareddefs.h:775`).</summary>
    public const int MeleeOnly = 85;

    /// <summary>`TF_COND_SWIMMING_CURSE` (`tf_shareddefs.h:776`).</summary>
    public const int SwimmingCurse = 86;

    /// <summary>`TF_COND_HALLOWEEN_KART` (`tf_shareddefs.h:772`).</summary>
    public const int HalloweenKart = 82;

    /// <summary>`TF_COND_HALLOWEEN_GHOST_MODE` (`tf_shareddefs.h:767`).</summary>
    public const int HalloweenGhostMode = 77;

    /// <summary>`TF_COND_COMPETITIVE_WINNER` (`tf_shareddefs.h:806`).</summary>
    public const int CompetitiveWinner = 116;

    /// <summary>`TF_COND_TEAM_GLOWS` (`tf_shareddefs.h:804`): a player just respawned, who sees his team through walls for a while.</summary>
    public const int TeamGlows = 114;

    /// <summary>`TF_COND_COMPETITIVE_LOSER` (`tf_shareddefs.h:807`).</summary>
    public const int CompetitiveLoser = 117;

    /// <summary><c>TF_COND_ZOOMED</c>, <c>tf_shareddefs.h:691</c> — a scoped sniper rifle.</summary>
    /// <remarks>
    /// **It selects a different ATTACK gesture, not just a viewmodel.**
    /// `CTFPlayerAnimState::DoAnimationEvent` fires `ACT_MP_ATTACK_STAND_PRIMARYFIRE_DEPLOYED` for
    /// a zoomed sniper and the ordinary stand activity otherwise
    /// (`tf_playeranimstate.cpp:1013`), so a reader that ignores the zoom plays the wrong
    /// animation for every scoped shot.
    /// </remarks>
    public const int Zoomed = 1;

    /// <summary><c>TF_COND_DISGUISED</c>, <c>tf_shareddefs.h:693</c>.</summary>
    public const int Disguised = 3;

    /// <summary>`TF_COND_STEALTHED`, a cloaked spy.</summary>
    public const int Stealthed = 4;

    /// <summary>`TF_COND_INVULNERABLE`, an übercharge.</summary>
    public const int Invulnerable = 5;

    /// <summary>`CTFPlayerShared::IsStealthed` — `STEALTHED`, `STEALTHED_USER_BUFF` (64) or its fading (66).</summary>
    public bool IsStealthed => Has(Stealthed) || Has(64) || Has(66);

    /// <summary>`CTFPlayerShared::IsInvulnerable` — `INVULNERABLE`, `_HIDE_UNLESS_DAMAGED` (51), `_USER_BUFF` (52), `_CARD_EFFECT` (57).</summary>
    public bool IsInvulnerable => Has(Invulnerable) || Has(InvulnerableHideUnlessDamaged) || Has(52) || Has(57);

    /// <summary>`TF_COND_INVULNERABLE_WEARINGOFF`, an übercharge flickering out (`tf_shareddefs.h:698`).</summary>
    public const int InvulnerableWearingOff = 8;

    /// <summary>`TF_COND_INVULNERABLE_HIDE_UNLESS_DAMAGED`: invulnerable, but `GetSkin` shows it only after damage (B776).</summary>
    public const int InvulnerableHideUnlessDamaged = 51;

    /// <summary><c>TF_COND_DISGUISING</c>, <c>tf_shareddefs.h:692</c> — mid-disguise, not yet one.</summary>
    public const int Disguising = 2;

    /// <summary><c>TF_COND_DISGUISED_AS_DISPENSER</c>, <c>tf_shareddefs.h:739</c>.</summary>
    public const int DisguisedAsDispenser = 49;

    /// <summary><c>TF_COND_BURNING</c>, <c>tf_shareddefs.h:712</c> — alight (B336).</summary>
    /// <remarks>
    /// **What the client does with it is derive a TIME.** `CTFPlayerShared::OnAddBurning` sets
    /// `m_flBurnEffectStartTime = gpGlobals->curtime` when the bit is ADDED
    /// (`tf_player_shared.cpp:7306`) and `OnRemoveBurning` clears it (`:6884`); nothing networks
    /// that time. `CProxyBurnLevel` then ramps `$detailblendfactor` from it, so the fire overlay's
    /// whole shape hangs off the tick this bit turns on.
    /// </remarks>
    public const int Burning = 22;

    /// <summary>`TF_COND_BLEEDING`.</summary>
    public const int Bleeding = 25;

    /// <summary><c>TF_COND_URINE</c>, <c>tf_shareddefs.h:714</c> — jarate'd (B336).</summary>
    /// <remarks>
    /// `CProxyUrineLevel` multiplies the player by `(6,9,2)` on RED and `(7,5,1)` on BLU while this
    /// holds, and by white otherwise — so the proxy runs on 7,570 shipped materials and shows
    /// nothing at all until somebody is hit.
    /// </remarks>
    public const int Urine = 24;

    /// <summary>`TF_COND_STEALTHED_BLINK` (`tf_shareddefs.h:699`) — a cloaked spy bumped or hit, flickering.</summary>
    public const int StealthedBlink = 9;

    /// <summary>`TF_COND_OFFENSEBUFF` (`tf_shareddefs.h:706`) — the Buff Banner's minicrits.</summary>
    public const int OffenseBuff = 16;

    /// <summary>`TF_COND_SHIELD_CHARGE` (`tf_shareddefs.h:707`) — a demoman's shield charge.</summary>
    public const int ShieldCharge = 17;

    /// <summary>`TF_COND_ENERGY_BUFF` (`tf_shareddefs.h:709`) — Crit-a-Cola.</summary>
    public const int EnergyBuff = 19;

    /// <summary>`TF_COND_CRITBOOSTED_DEMO_CHARGE` (`tf_shareddefs.h:725`) — a demoman's charge crit.</summary>
    public const int CritBoostedDemoCharge = 35;

    /// <summary>`TF_COND_SODAPOPPER_HYPE` (`tf_shareddefs.h:726`): `CTFPlayerShared::IsHypeBuffed` (`tf_player_shared.h:527`).</summary>
    public const int SodaPopperHype = 36;

    /// <summary>`TF_COND_CRITBOOSTED_RAGE_BUFF` (`tf_shareddefs.h:734`) — the pyro's rage, crits on a primary weapon only.</summary>
    public const int CritBoostedRageBuff = 44;

    /// <summary>`TF_COND_SNIPERCHARGE_RAGE_BUFF` (`tf_shareddefs.h:736`).</summary>
    public const int SniperChargeRageBuff = 46;

    /// <summary>`TF_COND_CRITBOOSTED` (`tf_shareddefs.h:701`) — the Kritzkrieg's and revenge crits, held by the condition list.</summary>
    public const int CritBoosted = 11;

    /// <summary>`TF_COND_STEALTHED_USER_BUFF` (`tf_shareddefs.h:754`) — any class's cloak.</summary>
    public const int StealthedUserBuff = 64;

    /// <summary>`IsCritBoosted`'s all-weapon conditions on the client, `tf_player_shared.cpp:8058-8069`.</summary>
    private static readonly int[] AllWeaponCrits = [CritBoosted, 33, 34, 35, 37, 38, 39, 40, 56, 105];

    /// <summary>`IsCritBoosted`'s all-weapon conditions, as a list for a reader that must name each (B903).</summary>
    public static IReadOnlyList<int> AllWeaponCritConditions => AllWeaponCrits;

    /// <summary>`CTFPlayerShared::IsCritBoosted`'s all-weapon conditions on the client (`tf_player_shared.cpp:8058-8069`).</summary>
    /// <remarks>
    /// The weapon branches at :8075-8091 need the active weapon and are <see cref="CritBoostGlow.IsCritBoosted"/>'s.
    /// </remarks>
    public bool AllWeaponCritBoosted
    {
        get
        {
            foreach (int condition in AllWeaponCrits)
            {
                if (Has(condition))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// The client's condition bits after a packet: each networked word (`m_nPlayerCond`, `…Ex` to `…Ex4`) takes the
    /// server's value where the server changed it since the last one received, and keeps the client's own otherwise.
    /// </summary>
    /// <remarks>
    /// The first word as decoded also carries the condition list's TF_COND_CRITBOOSTED (B902), which `AddCond` never
    /// sets in `m_nPlayerCond` (`tf_player_shared.cpp:1135-1139`): that bit is the list's, always the server's, and a change
    /// to it alone is not a new `m_nPlayerCond`. *Interpolated:* a PVS re-entry, which writes a word that differs from the
    /// baseline whether or not it changed, is taken as an ordinary packet.
    /// </remarks>
    /// <param name="client">The client's bits before it.</param>
    /// <param name="sent">The server's, as now received.</param>
    /// <param name="last">The server's, as last received.</param>
    /// <returns>The client's bits after it.</returns>
    public static PlayerConditions Received(PlayerConditions client, PlayerConditions sent, PlayerConditions last)
    {
        const int ListBit = 1 << CritBoosted;

        return new(
            ((((sent.Cond ^ last.Cond) & ~ListBit) != 0 ? sent.Cond : client.Cond) & ~ListBit) | (sent.Cond & ListBit),
            sent.Ex != last.Ex ? sent.Ex : client.Ex,
            sent.Ex2 != last.Ex2 ? sent.Ex2 : client.Ex2,
            sent.Ex3 != last.Ex3 ? sent.Ex3 : client.Ex3,
            sent.Ex4 != last.Ex4 ? sent.Ex4 : client.Ex4);
    }

    /// <summary>`TF_COND_TELEPORTED` (`tf_shareddefs.h:696`).</summary>
    public const int Teleported = 6;

    /// <summary>`TF_COND_DISGUISE_WEARINGOFF` (`tf_shareddefs.h:737`).</summary>
    public const int DisguiseWearingOff = 47;

    /// <summary>`TF_COND_MARKEDFORDEATH_SILENT` (`tf_shareddefs.h:738`).</summary>
    public const int MarkedForDeathSilent = 48;

    /// <summary>
    /// These with one set or cleared, the bit `AddCond` and `RemoveCond` write (`tf_player_shared.cpp:1106-1205`). One past the last
    /// variable changes nothing.
    /// </summary>
    /// <param name="condition">An <c>ETFCond</c> value.</param>
    /// <param name="set">Whether to set it.</param>
    /// <returns>The conditions after it.</returns>
    public PlayerConditions With(int condition, bool set)
    {
        if (condition < 0)
        {
            return this;
        }

        int mask = unchecked((int)(1u << (condition % PerVariable)));
        int Changed(int bits) => set ? bits | mask : bits & ~mask;
        return (condition / PerVariable) switch
        {
            0 => this with { Cond = Changed(Cond) },
            1 => this with { Ex = Changed(Ex) },
            2 => this with { Ex2 = Changed(Ex2) },
            3 => this with { Ex3 = Changed(Ex3) },
            4 => this with { Ex4 = Changed(Ex4) },
            _ => this,
        };
    }

    /// <summary>How many conditions one variable carries.</summary>
    private const int PerVariable = 32;

    /// <summary>Whether a condition is set.</summary>
    /// <param name="condition">An <c>ETFCond</c> value.</param>
    /// <returns>Whether its bit is set in the variable that carries it.</returns>
    /// <remarks>
    /// **Unsigned shift, because these are 32-bit fields and bit 31 is a real condition.** Testing
    /// with a signed 1 works for every bit but the top one, where the shift produces
    /// <c>int.MinValue</c> and a naive comparison misreads it — the family
    /// <c>docs/memory/numeric-decoding-traps.md</c> records, where a wrong answer arrives as a
    /// plausible number rather than an error.
    /// </remarks>
    public bool Has(int condition)
    {
        if (condition < 0)
        {
            return false;
        }

        int variable = condition / PerVariable;
        int bit = condition % PerVariable;

        int bits = variable switch
        {
            0 => Cond,
            1 => Ex,
            2 => Ex2,
            3 => Ex3,
            4 => Ex4,

            // Past TF_COND_LAST's range. Answering false rather than throwing: a demo from a
            // future build may carry a condition this reader has never heard of, and refusing to
            // draw the frame over it would be worse than not knowing about it.
            _ => 0,
        };

        return (unchecked((uint)bits) & (1u << bit)) != 0u;
    }
}
