using System.Collections.Concurrent;
using System.Threading;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Each player's earliest stated team and class, read off the walk ahead (D217).</summary>
/// <remarks>
/// **An addition above the engine, kept on purpose.** `C_PlayerResource::GetTeam` (`c_playerresource.cpp:172`) returns
/// `m_iTeam[iIndex]` as received and never looks back, so a player sighted before the resource mentions him is unassigned in
/// TF2. The walk plays ahead of what is drawn, so the earliest statement fills that gap once the walk has passed it.
/// Concurrent: the walk's thread writes and the drawing one reads. Keyed by slot and serial, as a newcomer in a slot is
/// another player (B727).
/// </remarks>
public sealed class FirstStatedRoster
{
    private readonly ConcurrentDictionary<(int Slot, int Serial), (int? Team, int? PlayerClass)> _earliest = new();

    /// <summary>Whether a player's team and class are both recorded, so nothing about him need be read again.</summary>
    /// <param name="slot">His entity index.</param>
    /// <param name="serial">His entity's serial.</param>
    /// <returns>Whether both are.</returns>
    internal bool Knows(int slot, int serial) =>
        _earliest.TryGetValue((slot, serial), out (int? Team, int? PlayerClass) known) && known is { Team: not null, PlayerClass: not null };

    /// <summary>Records what a player states now, where nothing earlier was stated.</summary>
    /// <param name="slot">His entity index.</param>
    /// <param name="serial">His entity's serial.</param>
    /// <param name="stated">His team and class, null for one never sent.</param>
    internal void Observe(int slot, int serial, (int? Team, int? PlayerClass) stated)
    {
        _earliest.TryGetValue((slot, serial), out (int? Team, int? PlayerClass) known);
        (int? Team, int? PlayerClass) now = (known.Team ?? stated.Team, known.PlayerClass ?? stated.PlayerClass);
        if (now != known)
        {
            _earliest[(slot, serial)] = now;
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>Grows with every statement recorded, so a reader knows its filled players still stand.</summary>
    public long Version => Interlocked.Read(ref _version);

    private long _version;

    /// <summary>A player with his unstated team and class filled from the earliest statement.</summary>
    /// <param name="player">The player as received.</param>
    /// <returns>The player, unchanged when he states both.</returns>
    public ScenePlayer Fill(ScenePlayer player) =>
        (player.Team is null || player.PlayerClass is null) &&
        _earliest.TryGetValue((player.EntityIndex, player.SerialNumber), out (int? Team, int? PlayerClass) known)
            ? player with { Team = player.Team ?? known.Team, PlayerClass = player.PlayerClass ?? known.PlayerClass }
            : player;
}
