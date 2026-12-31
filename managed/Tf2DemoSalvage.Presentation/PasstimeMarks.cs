using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Pass Time's marks from the host's client as the frame left it: what <see cref="PasstimeReticles"/> asks, gathered (B1349).</summary>
public sealed class PasstimeMarks
{
    private readonly PasstimeReticles _reticles = new();
    private readonly List<PasstimePlayer> _players = [];
    private readonly List<(int Entity, int Team, bool Disabled, Vector3 Center)> _goals = [];

    /// <summary>`EF_NODRAW`.</summary>
    private const int NoDraw = 0x020;

    /// <summary>`gpGlobals->curtime` at the last step.</summary>
    private float? _steppedTo;

    /// <summary>What is seen now.</summary>
    public ImpactEffect Effect => _reticles.Effect;

    /// <summary>Everything gone, as for another level.</summary>
    public void Clear()
    {
        _reticles.Clear();
        _steppedTo = null;
    }

    /// <summary>One frame of them; nothing where the demo is no Pass Time.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="level">The map's geometry, or null for none.</param>
    public void Step(in ImpactFrame frame, MapLevel? level)
    {
        if (frame.Host is not { Entities: { } entities, Frame.Passtime: { } logic, LocalPlayer: { } index } host || level is null)
        {
            Clear();
            return;
        }

        float passed = host.CurTime - (_steppedTo ?? host.CurTime);

        // A jump: the landing mark alone would stand on from before it, as it stands on through a throw.
        // A recording's own clock steps back a little now and then, and that is none.
        if (MathF.Abs(passed) >= 0.5f)
        {
            _reticles.Clear();
        }

        Gather(host, entities, logic);

        FreeCamera view = frame.Viewing;
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = view.Basis();
        (Vector3 eye, Vector3 ahead) = (V(view.Origin), V(forward));
        float wide = MathF.Tan(float.DegreesToRadians(view.FieldOfView) * 0.5f), aspect = view.Aspect;
        IReadOnlyList<SolidBrush> standing = frame.Bullets.DoorsOn(level.BrushModels).Standing;
        ClientEntity? ball = logic.Ball != 0 ? entities.Get(logic.Ball) : null;
        _steppedTo = host.CurTime;

        _reticles.Step(new PasstimeFrame(
            host.CurTime,

            // None for a jump, and none backwards.
            passed is > 0f and < 0.5f ? passed : 0f,
            eye,
            ahead,
            at =>
            {
                Vector3 to = at - eye;
                float depth = Vector3.Dot(to, ahead);

                return depth <= 0f
                    ? null
                    : new Vector2(Vector3.Dot(to, V(right)) / (depth * wide), Vector3.Dot(to, V(up)) * aspect / (depth * wide)).Length();
            },
            index,
            Observing(host, frame.Followed, index),
            _players,
            ball is null ? 0 : logic.Ball,
            logic.BallTeam,
            logic is { Carrier: 0, Target.NoDraw: true },
            ball is null ? default : CenterOf(ball),
            logic.Carrier,
            logic.HomingTarget != 0,
            logic.Player(index)?.PassTarget ?? 0,
            logic.MaxPassRange,
            _goals,
            Throw(entities, logic, index, frame.Followed == index ? ahead : null),
            host.ConVars.Number,
            (from, to, half) => level.Trace(T(from), T(to), (half, half, half), BspLeafTree.MaskPlayerSolid, standing)));
    }

    private void Gather(DemoHost host, ClientEntityList entities, ScenePasstime logic)
    {
        _players.Clear();
        _goals.Clear();

        foreach (ScenePlayer player in host.PlayersNow())
        {
            if (entities.Get(player.EntityIndex) is { } entity)
            {
                ScenePasstimePlayer? his = logic.Player(player.EntityIndex);
                Vector3 feet = new(player.X, player.Y, player.Z);

                _players.Add(new PasstimePlayer(
                    player.EntityIndex, player.Team ?? 0, (player.LifeState ?? 0) == 0, player.Conditions, player.DisguiseTeam ?? 0, PlayerEye.Of(entity),
                    feet + new Vector3(0f, 0f, PlayerHull.CenterHeight(player.Flags)), his?.AskForBallTime ?? 0f, his?.TargetedForPass ?? false));
            }
        }

        // Out of the server's sight the carrier and whom a pass is aimed at keep their mark where they were last (neither `GetBallReticleTarget` nor the pass
        // mark's `Update` asks for dormancy), and have none of their own.
        foreach (int marked in (ReadOnlySpan<int>)[logic.Carrier, logic.Player(host.LocalPlayer ?? 0)?.PassTarget ?? 0])
        {
            if (marked != 0 && !_players.Exists(player => player.Index == marked) && entities.Get(marked) is { } away && (away.Effects & NoDraw) == 0)
            {
                _players.Add(new PasstimePlayer(
                    marked, away.Team, Alive: false, away.Conditions, 0, PlayerEye.Of(away),
                    V(away.AbsOrigin) + new Vector3(0f, 0f, PlayerHull.CenterHeight(0)), 0f, false));
            }
        }

        foreach (ScenePasstimeGoal goal in logic.Goals)
        {
            _goals.Add((goal.EntityIndex, goal.Team, goal.TriggerDisabled, entities.Get(goal.EntityIndex) is { } entity ? CenterOf(entity) : V(goal.Origin)));
        }
    }

    /// <summary>`IsObserver()` of the local player, and whom he watches: SourceTV's is whoever the view follows, a recorder's own his.</summary>
    private static int? Observing(DemoHost host, int? followed, int index)
    {
        if (host.IsHltv)
        {
            return followed ?? 0;
        }

        foreach (ScenePlayer player in host.PlayersNow())
        {
            if (player.EntityIndex == index && player.ObserverMode is not (null or ObserverModes.None))
            {
                return (player.ObserverMode, player.ObserverTarget) is (not ObserverModes.Roaming, { } watched) ? watched : 0;
            }
        }

        return null;
    }

    /// <summary>His throw as he sees it: none for a view that is not from his eyes, which has no mark of where it lands.</summary>
    private static PasstimeThrow? Throw(ClientEntityList entities, ScenePasstime logic, int index, Vector3? looks) =>
        looks is { } forward && logic.Player(index)?.ThrowState is { } state && entities.Get(index) is { } local
            ? new PasstimeThrow(state, local.PlayerClass, forward, V(entities.LocalMotion?.Velocity ?? default))
            : null;

    private static Vector3 CenterOf(ClientEntity entity)
    {
        ((float x, float y, float z), (float pitch, float yaw, float roll)) = (entity.AbsOrigin, entity.AbsAngles);

        return WorldSpaceCenter.Of(new ScenePose { X = x, Y = y, Z = z, Pitch = pitch, Yaw = yaw, Roll = roll }, entity.Collision);
    }

    private static Vector3 V((float X, float Y, float Z) of) => new(of.X, of.Y, of.Z);

    private static (float X, float Y, float Z) T(Vector3 of) => (of.X, of.Y, of.Z);
}
