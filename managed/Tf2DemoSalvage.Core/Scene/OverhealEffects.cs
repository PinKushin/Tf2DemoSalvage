using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One effect <c>CreateOverhealEffect</c> made on a player.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Team">The team whose pluses he shows: his disguise's, to anyone not on a disguised spy's team.</param>
/// <param name="Made">The tick of the frame that made it.</param>
/// <param name="Stop">The tick of the frame that stopped its emission, or null while it runs.</param>
public readonly record struct OverhealRun(int Entity, int Team, int Made, int? Stop);

/// <summary>A player's overheal pluses, `m_pOverHealedEffect` — <c>C_TFPlayer::UpdateOverhealEffect</c> (B538).</summary>
/// <remarks>
/// The engine's function is quoted in `OverhealEffectsConformanceTests`. **It runs on events, never every frame**, and each
/// run that shows stops the effect there is and makes another, so a cloak, an uncloak or a disguise restarts a friend's
/// pluses. The effect belongs to the player (`C_TFPlayer`, c_tf_player.h), so it is kept on the host's and goes with him.
///
/// *Not built:* `IsEnteringOrExitingFullyInvisible`, a frame's own caller (`c_tf_player.cpp:6083`): the host keeps no
/// `m_flInvisibility`. What it changes is one more restart of a cloaked friend's pluses.
/// </remarks>
public sealed class OverhealEffects
{
    /// <summary>`TF_COND_HEALTH_OVERHEALED`.</summary>
    public const int Overhealed = 23;

    /// <summary>How long a stopped effect still has particles, and how far back a landing steps one: two seconds, the pluses' lives.</summary>
    public const int FadeTicks = 132;

    private (int Team, int Made)? _running;

    /// <summary>The effects stopped less than <see cref="FadeTicks"/> before the last update.</summary>
    private readonly List<OverhealRun> _stopped = [];

    /// <summary>`CreateOverhealEffect`'s system for a team (`c_tf_player.cpp:10096-10115`).</summary>
    /// <param name="team">The team number.</param>
    /// <returns>The particle system's name, or null for a team with none.</returns>
    public static string? EffectName(int? team) => team switch
    {
        SceneTeams.Blu => "overhealedplayer_blue_pluses",
        SceneTeams.Red => "overhealedplayer_red_pluses",
        _ => null,
    };

    /// <summary>Whether a frame's data calls `UpdateOverhealEffect`.</summary>
    /// <param name="was">The conditions before it (`m_nOldConditions`).</param>
    /// <param name="now">The conditions after it.</param>
    /// <returns>Whether a condition whose hook calls it was added or removed.</returns>
    /// <remarks>
    /// `OnAddOverhealed`/`OnRemoveOverhealed` (`tf_player_shared.cpp:7322`, `:6908`), and through `UpdateSpyStateChange`
    /// `OnAddStealthed`/`OnRemoveStealthed` (`:7035`, `:7123`), which both cloaks call and the fading one does not
    /// (`:1595-1597`, `:1950-1952`), and `OnAddDisguised`/`OnRemoveDisguised` (`:3390`, `:7257`).
    /// </remarks>
    internal static bool Updates(PlayerConditions was, PlayerConditions now)
    {
        return Changed(Overhealed) || Changed(PlayerConditions.Stealthed) || Changed(PlayerConditions.StealthedUserBuff) ||
            Changed(PlayerConditions.Disguised);

        bool Changed(int condition) => was.Has(condition) != now.Has(condition);
    }

    /// <summary>`UpdateOverhealEffect`'s <c>bShow</c> and <c>iTeam</c> (`c_tf_player.cpp:10056-10069`).</summary>
    /// <param name="player">The player.</param>
    /// <param name="conditions">The conditions his client holds.</param>
    /// <param name="sameTeam">`InSameTeam( GetLocalTFPlayer() )`: never on SourceTV, whose local player is a spectator.</param>
    /// <returns>The team whose pluses he shows, or null when he shows none.</returns>
    internal static int? ShownTeam(ClientEntity player, PlayerConditions conditions, bool sameTeam)
    {
        if (!conditions.Has(Overhealed) || (conditions.IsStealthed && !sameTeam))
        {
            return null;
        }

        return player.PlayerClass == LoserState.Spy && !sameTeam && conditions.Has(PlayerConditions.Disguised)
            ? player.DisguiseTeam ?? 0
            : player.Team;
    }

    /// <summary>`UpdateOverhealEffect`: the effect there is stopped, and another made where one shows.</summary>
    /// <param name="entity">The player.</param>
    /// <param name="team">The team whose pluses show, or null for none (<see cref="ShownTeam"/>).</param>
    /// <param name="tick">The frame's tick.</param>
    internal void Update(int entity, int? team, int tick)
    {
        _stopped.RemoveAll(run => tick >= run.Stop + FadeTicks);

        // One made and stopped in the same frame emitted nothing: `StopEmission` before its first simulation.
        if (_running is { } running && running.Made != tick)
        {
            _stopped.Add(new OverhealRun(entity, running.Team, running.Made, tick));
        }

        _running = team is { } shown && EffectName(shown) is not null ? (shown, tick) : null;
    }

    /// <summary>Adds what still has particles at a tick: the stopped effects, then the one running.</summary>
    /// <param name="entity">The player.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="into">Where to add them.</param>
    internal void Into(int entity, int tick, IList<OverhealRun> into)
    {
        foreach (OverhealRun run in _stopped)
        {
            if (tick < run.Stop + FadeTicks)
            {
                into.Add(run);
            }
        }

        if (_running is { } running)
        {
            into.Add(new OverhealRun(entity, running.Team, running.Made, null));
        }
    }
}
