using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a player did in a wave or in all of them, `C_TF_PlayerResource`'s arrays and `PlayerScoreboardStats_t` beside them (c_tf_playerresource.h).</summary>
/// <param name="Damage">`GetDamage`.</param>
/// <param name="DamageAssist">`GetDamageAssist`.</param>
/// <param name="DamageBoss">`GetDamageBoss`: to tanks.</param>
/// <param name="Healing">`GetHealing`.</param>
/// <param name="HealingAssist">`GetHealingAssist`.</param>
/// <param name="DamageBlocked">`GetDamageBlocked`.</param>
/// <param name="CurrencyCollected">`GetCurrencyCollected`.</param>
/// <param name="BonusPoints">`GetBonusPoints`.</param>
public readonly record struct SceneScoreStats(
    int Damage, int DamageAssist, int DamageBoss, int Healing, int HealingAssist, int DamageBlocked, int CurrencyCollected, int BonusPoints)
{
    /// <summary>These and those.</summary>
    /// <param name="other">Those.</param>
    /// <returns>The sum.</returns>
    public SceneScoreStats Plus(in SceneScoreStats other) => new(
        Damage + other.Damage, DamageAssist + other.DamageAssist, DamageBoss + other.DamageBoss, Healing + other.Healing,
        HealingAssist + other.HealingAssist, DamageBlocked + other.DamageBlocked, CurrencyCollected + other.CurrencyCollected, BonusPoints + other.BonusPoints);
}

/// <summary>`CPlayerWaveSpendingStats` (tf_mann_vs_machine_stats.h:189): what a player spent.</summary>
/// <param name="BuyBacks">`nCreditsSpentOnBuyBacks`.</param>
/// <param name="Bottles">`nCreditsSpentOnBottles`.</param>
/// <param name="Upgrades">`nCreditsSpentOnUpgrades`, bottles left out.</param>
public readonly record struct SceneSpending(int BuyBacks, int Bottles, int Upgrades)
{
    /// <summary>These and those.</summary>
    /// <param name="other">Those.</param>
    /// <returns>The sum.</returns>
    public SceneSpending Plus(in SceneSpending other) => new(BuyBacks + other.BuyBacks, Bottles + other.Bottles, Upgrades + other.Upgrades);
}

/// <summary>What the recorder spent by wave, `GetLocalSpending` (tf_mann_vs_machine_stats.cpp:1068).</summary>
/// <param name="Wave">`m_iCurrentWaveIdx`, from 0.</param>
/// <param name="Current">In that wave.</param>
/// <param name="Previous">In the one before.</param>
/// <param name="Before">In all before, the previous one with them.</param>
public readonly record struct SceneWaveSpending(int Wave, SceneSpending Current, SceneSpending Previous, SceneSpending Before)
{
    /// <summary>`GetSpending` (:878-921): that wave's, or of -1 every earlier one's; of any other nothing.</summary>
    /// <param name="wave">The wave, from 0.</param>
    /// <returns>What he spent.</returns>
    public SceneSpending Of(int wave) =>
        wave switch
        {
            _ when wave == Wave => Current,
            -1 => Before,
            _ when wave == Wave - 1 => Previous,
            _ => default,
        };

    /// <summary>`GetPlayerActiveUpgradeCosts( his )` (:1098): what the upgrades he has now cost.</summary>
    public int Active { get; init; }

    /// <summary>`GetBuyBackSpending`, `GetBottleSpending` and `GetUpgradeSpending` of nobody (:924-1050): this wave's and all earlier ones', of everyone who is still here.</summary>
    public SceneSpending Team { get; init; }

    /// <summary>`GetPlayerActiveUpgradeCosts( 0 )`: of everyone who is still here.</summary>
    public int TeamActive { get; init; }
}

/// <summary>
/// What the client counts by itself of Mann vs. Machine's waves, from events and messages as it reads them (B1235): `C_TF_PlayerResource`'s totals of the
/// waves over (c_tf_playerresource.cpp:325-368) and `C_MannVsMachineStats`' spending (tf_mann_vs_machine_stats.cpp:112-290). The server sends neither again,
/// so the host keeps them, as the client does, and a checkpoint has them.
/// </summary>
internal sealed class MannVsMachineTally
{
    /// <summary>`eMannVsMachineEvent` (tf_mann_vs_machine_stats.h:33-44).</summary>
    private const int BoughtInstantRespawn = 3, BoughtBottle = 4, BoughtUpgrade = 5, ActiveUpgrades = 6;

    private readonly Dictionary<int, SceneScoreStats> _before = [];
    private readonly Dictionary<uint, SceneSpending> _current = [];
    private readonly Dictionary<uint, SceneSpending> _previous = [];
    private readonly Dictionary<uint, SceneSpending> _allPrevious = [];

    // `m_teamActiveUpgrades`.
    private readonly Dictionary<uint, int> _active = [];

    /// <summary>Which of the recording's levels this is: each has an objective resource of its own, which panels tell it by (tf_hud_mann_vs_machine_victory.cpp:1844).</summary>
    public int Level { get; private set; }

    /// <summary>`m_aPlayerScoreStats[ playerIndex ]`.</summary>
    /// <param name="slot">The player.</param>
    /// <returns>His totals of the waves over.</returns>
    public SceneScoreStats Before(int slot) => _before.GetValueOrDefault(slot);

    /// <summary>What the recorder spent, and what everyone did.</summary>
    /// <param name="account">His account; 0 for none.</param>
    /// <param name="wave">`m_iCurrentWaveIdx`.</param>
    /// <param name="present">The accounts of those who are here, each once (<see cref="ClientReads.AccountsHere"/>); null for nobody.</param>
    /// <returns>It.</returns>
    public SceneWaveSpending Spending(uint account, int wave, IEnumerable<uint>? present = null)
    {
        SceneSpending team = default;
        int active = 0;

        foreach (uint player in present ?? [])
        {
            team = team.Plus(_current.GetValueOrDefault(player)).Plus(_allPrevious.GetValueOrDefault(player));
            active += _active.GetValueOrDefault(player);
        }

        SceneWaveSpending his = account == 0
            ? new SceneWaveSpending { Wave = wave }
            : new SceneWaveSpending(wave, _current.GetValueOrDefault(account), _previous.GetValueOrDefault(account), _allPrevious.GetValueOrDefault(account))
            {
                Active = _active.GetValueOrDefault(account),
            };

        return his with { Team = team, TeamActive = active };
    }

    /// <summary>A new level: both entities are made anew.</summary>
    public void Clear()
    {
        Level++;
        _before.Clear();
        ResetSpending();
    }

    /// <summary>`CTFHudMannVsMachineScoreboard::FireGameEvent` (tf_hud_mann_vs_machine_scoreboard.cpp:150-180), against the resource as it stands.</summary>
    /// <param name="name">The event's name.</param>
    /// <param name="index">Its `index`: a player's slot from 0.</param>
    /// <param name="table">The entities as read so far; null before any.</param>
    public void Hear(string name, int index, EntityStateTable? table)
    {
        if (ClientReads.ResourceOf(table) is not { } resource)
        {
            return;
        }

        switch (name)
        {
            case "mvm_wave_complete":
                foreach ((int slot, SceneScoreStats now) in ClientReads.ScoreStats(resource))
                {
                    _before[slot] = Before(slot).Plus(now);
                }

                break;
            case "mvm_reset_stats":
                _before.Clear();
                break;
            case "player_connect_client":
                _before.Remove(index + 1);
                break;
            default:
                break;
        }
    }

    /// <summary>The user messages `C_MannVsMachineStats` takes, none without it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="table">The entities as read so far; null before any.</param>
    /// <param name="accountOf">A player's account by his entity; 0 for none.</param>
    public void Hear(UserMessage message, EntityStateTable? table, Func<int, uint> accountOf)
    {
        if (message.Name?.StartsWith("MVM", StringComparison.Ordinal) is not true || table?.OfClass("CMannVsMachineStats").FirstOrDefault() is not { } stats)
        {
            return;
        }

        ReadOnlySpan<byte> body = message.Body.Span;
        int wave = SceneWaveStats.CurrentOf(stats);

        switch (message.Name)
        {
            case "MVMStatsReset":
                ResetSpending();
                break;
            case "MVMResetPlayerWaveSpendingStats" when body.Length >= 1:
                NewWave(body[0] != wave);
                break;
            case "MVMResetPlayerUpgradeSpending" when body.Length >= 1:
                uint refunded = accountOf(body[0]);

                foreach (Dictionary<uint, SceneSpending> kept in (Dictionary<uint, SceneSpending>[])[_current, _previous, _allPrevious])
                {
                    if (kept.TryGetValue(refunded, out SceneSpending spent))
                    {
                        kept[refunded] = spent with { Upgrades = 0 };
                    }
                }

                break;
            case "MVMLocalPlayerWaveSpendingValue" when body.Length >= SpendingBytes:
                Spend(body, wave);
                break;
            default:
                break;
        }
    }

    // A SteamID of eight bytes, whose lower four are the account, then the wave, the kind and the cost.
    private const int SpendingBytes = 12;

    /// <summary>`MVMLocalPlayerWaveSpendingValue` (:112-160), sent of every player. A wave that is neither this nor the last is not kept (:878-921).</summary>
    private void Spend(ReadOnlySpan<byte> body, int wave)
    {
        uint account = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(body);
        int cost = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(body[10..]);
        bool now = body[8] == wave;

        if (!now && body[8] != wave - 1)
        {
            return;
        }

        if (body[9] == ActiveUpgrades)
        {
            // **TF2's own, kept**: the server tells it of wave 0 always (:836), so from the third wave on it is dropped above and the last one told stands.
            _active[account] = cost;
            return;
        }

        Dictionary<uint, SceneSpending> kept = now ? _current : _previous;
        SceneSpending spent = kept.GetValueOrDefault(account);
        kept[account] = body[9] switch
        {
            BoughtInstantRespawn => spent with { BuyBacks = spent.BuyBacks + cost },
            BoughtBottle => spent with { Bottles = spent.Bottles + cost },
            BoughtUpgrade => spent with { Upgrades = spent.Upgrades + cost },
            _ => spent,
        };
    }

    /// <summary>`ClearCurrentPlayerWaveSpendingStats` (:845-875): a new wave keeps what was spent in the last, the same one begun again forgets it.</summary>
    private void NewWave(bool advanced)
    {
        if (advanced)
        {
            _previous.Clear();

            foreach ((uint account, SceneSpending spent) in _current)
            {
                _previous[account] = spent;
                _allPrevious[account] = _allPrevious.GetValueOrDefault(account).Plus(spent);
            }
        }

        _current.Clear();
    }

    private void ResetSpending()
    {
        _current.Clear();
        _previous.Clear();
        _allPrevious.Clear();
        _active.Clear();
    }
}
