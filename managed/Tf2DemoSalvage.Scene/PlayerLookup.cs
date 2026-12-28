using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A player by entity among a moment's players.</summary>
public static class PlayerLookup
{
    /// <summary>`MAX_PLAYERS` (`const.h`), 101: the last slot a player can have.</summary>
    private const int MaximumPlayers = 101;

    /// <summary>The player with an entity index, or null.</summary>
    /// <param name="players">The moment's players.</param>
    /// <param name="entity">The entity, or null for nobody.</param>
    /// <returns>Him, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="players"/> is null.</exception>
    /// <remarks>Indexed: `players` is interface-typed, and a `foreach` boxed its enumerator per call (B599).</remarks>
    public static ScenePlayer? Of(IReadOnlyList<ScenePlayer> players, int? entity)
    {
        ArgumentNullException.ThrowIfNull(players);

        // Most of what is drawn is asked about and is past every player's slot (B1092).
        if (entity is not (> 0 and <= MaximumPlayers) || entity is not { } index)
        {
            return null;
        }

        for (int at = 0; at < players.Count; at++)
        {
            if (players[at].EntityIndex == index)
            {
                return players[at];
            }
        }

        return null;
    }
}
