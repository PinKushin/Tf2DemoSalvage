using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Tf2DemoSalvage.Core.Net;

/// <summary>
/// Turns what a person typed into the entity they meant — a name, a user id or an index (D153).
/// </summary>
/// <remarks>
/// **Three spellings because a person has three, and only one of them is memorable.** The owner
/// asked for *"a player name or id to first person cam a specific player on boot"*; an entity index
/// is what the viewer already took and is a number nobody knows off the top of their head.
///
/// **Its own type so it can be tested without a demo.** The matching is the part that can be subtly
/// wrong — exact versus partial, case, the SourceTV slot — and a synthetic roster HAS ground truth
/// where a corpus demo only has whoever happens to be in it (D38).
/// </remarks>
public static class PlayerLookup
{
    /// <summary>Which entity the text names.</summary>
    /// <param name="roster">Everybody who played.</param>
    /// <param name="who">A player name, a Steam id (any spelling), a user id, or an entity index.</param>
    /// <returns>The entity index, or null when nobody matches and the text is not a number.</returns>
    /// <remarks>
    /// **Exact before partial, or a name that is a prefix of another can never be chosen.**
    /// `b4nny` would otherwise lose to `b4nnyPog` whenever the latter joined first — and partial
    /// matching cannot simply be dropped, because competitive names carry clan tags and unicode
    /// that nobody will retype.
    ///
    /// **The SourceTV slot is never a match, whatever it is called.** It is not a player, and
    /// spectating it is the fault `docs/findings/29` records: three identical captures of nothing.
    ///
    /// **A number is a user id BEFORE an entity index**, because a user id is what the demo's own
    /// game events carry, and it falls through to the index so the older spelling keeps working.
    /// </remarks>
    public static int? Resolve(IEnumerable<PlayerInfo> roster, string? who)
    {
        ArgumentNullException.ThrowIfNull(roster);

        if (string.IsNullOrWhiteSpace(who))
        {
            return null;
        }

        string wanted = who.Trim();

        List<PlayerInfo> real = [.. roster.Where(player => !player.IsSourceTv)];

        foreach (PlayerInfo player in real)
        {
            if (string.Equals(player.Name, wanted, StringComparison.OrdinalIgnoreCase))
            {
                return player.EntityIndex;
            }
        }

        if (AccountId(wanted) is uint account)
        {
            foreach (PlayerInfo player in real)
            {
                if (AccountId(player.SteamId) == account)
                {
                    return player.EntityIndex;
                }
            }
        }

        foreach (PlayerInfo player in real)
        {
            if (player.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase))
            {
                return player.EntityIndex;
            }
        }

        if (!int.TryParse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
        {
            return null;
        }

        foreach (PlayerInfo player in real)
        {
            if (player.UserId == number)
            {
                return player.EntityIndex;
            }
        }

        return number;
    }

    /// <summary>`UTIL_PlayerByCommandArg` (util_shared.cpp:1072-1143), whom `spec_player` names: a Steam id, `#` and a user id, a part of one name, or a bare user id.</summary>
    /// <param name="players">The players there are, SourceTV's own among them.</param>
    /// <param name="argument">What was typed.</param>
    /// <returns>His entity index, or null for nobody and for more than one.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static int? ByCommandArgument(IReadOnlyCollection<PlayerInfo> players, string argument)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(argument);

        if (argument.Length == 0)
        {
            return null;
        }

        List<PlayerInfo> named = [.. players.Where(player => player.Name.Contains(argument, StringComparison.OrdinalIgnoreCase))];

        // `SetFromStringStrict` takes plain digits of 32 bits as an account, and neither it nor the legacy prefix knows small letters.
        uint? account = uint.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out uint digits) ? digits : AccountId(argument);

        if (argument.StartsWith("[u", StringComparison.Ordinal) || argument.StartsWith('s'))
        {
            account = null;
        }
        int? user = argument[0] == '#' ? UserId(argument[1..]) : null;

        // Every way that finds somebody has to find the same one. Two men with that part of a name are nobody (`UTIL_PlayerByPartialName`).
        HashSet<int> found =
        [
            .. players.Where(player => account is { } id && AccountId(player.SteamId) == id).Take(1).Select(static player => player.EntityIndex),
            .. players.Where(player => player.UserId == user).Take(1).Select(static player => player.EntityIndex),
            .. named.Count == 1 ? [named[0].EntityIndex] : Array.Empty<int>(),
        ];

        // "UserID not preceded by a pound: does not count as ambiguous with higher priority items".
        if (found.Count == 0 && UserId(argument) is { } bare)
        {
            found.UnionWith(players.Where(player => player.UserId == bare).Take(1).Select(static player => player.EntityIndex));
        }

        return found.Count == 1 ? found.Single() : null;

        static int? UserId(string digits) => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : null;
    }

    /// <summary>The Steam account id any of the three spellings names, or null for none.</summary>
    /// <remarks>
    /// **Compared by account, not by text,** because a demo's guid and what a person pastes need
    /// not share a spelling. Valve's own rules (`common/steamid.cpp`, `steamclientpublic.h`):
    /// `[U:%u:%u]` renders the account directly (`steamid.cpp:598`); `STEAM_X:Y:Z` is
    /// `Z * 2 + Y` whatever `X` says (`SteamIDFromSteam2String`, `steamclientpublic.h:856`); a
    /// 64-bit id carries the account in its low 32 bits (`m_unAccountID : 32`,
    /// `steamclientpublic.h:804`). A number that fits in 32 bits is left alone, so a user id or an
    /// entity index is never read as an account.
    /// </remarks>
    private static uint? AccountId(string text)
    {
        if (text.StartsWith("[U:", StringComparison.OrdinalIgnoreCase) && text.EndsWith(']'))
        {
            string[] parts = text[3..^1].Split(':');
            return parts.Length == 2 &&
                uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint id)
                ? id
                : null;
        }

        if (text.StartsWith("STEAM_", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = text[6..].Split(':');
            return parts.Length == 3 &&
                uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint low) &&
                low <= 1 &&
                uint.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out uint high)
                ? (high * 2) + low
                : null;
        }

        return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong steam64) &&
            steam64 > uint.MaxValue
            ? (uint)(steam64 & uint.MaxValue)
            : null;
    }
}
