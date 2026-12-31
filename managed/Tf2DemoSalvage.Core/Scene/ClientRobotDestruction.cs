using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CTFRobotDestruction_Robot`'s fire (`tf_robot_destruction_robot.cpp:263-299`, B1348): sentrydamage_4 50 above him from half his health down.</summary>
/// <remarks>
/// His lean and the jolt of `rd_robot_impact` are not here: `UpdateClientSideAnimation` runs for an entity in the client's
/// animation list alone, which `m_bClientSideAnimation` puts it in, and nothing sets his. The server's controller leans him
/// (`UpdateAnimsThink`, :704) and sends the pose parameters.
/// </remarks>
public sealed class ClientRobot
{
    /// <summary>`PATTACH_ABSORIGIN_FOLLOW`.</summary>
    private const int AbsOriginFollow = 1;

    private const string ClassName = "CTFRobotDestruction_Robot", Table = "DT_TFRobotDestruction_Robot";

    /// <summary>`DAMAGED_ROBOT_PARTICLE_EFFECT`, one of <see cref="ClientBuilding.Systems"/>, which every map loads.</summary>
    private const string Damaged = "sentrydamage_4";

    private int _health, _maxHealth;

    /// <summary>`m_hDamagedParticleEffect`, by its place in the feed.</summary>
    private int? _effect;

    /// <summary>One for a robot, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <returns>It.</returns>
    internal static ClientRobot? For(string? className) => className == ClassName ? new ClientRobot() : null;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        _health = state.Integer(Table + ".m_iHealth") ?? 0;
        _maxHealth = state.Integer(Table + ".m_iMaxHealth") ?? 0;
    }

    /// <summary>`UpdateDamagedEffects`, which `OnDataChanged` ends with.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="robot">The robot.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity robot)
    {
        bool low = _health <= _maxHealth * 0.5;

        if (low && _effect is null)
        {
            _effect = list.Particles.Create(robot.Index, Damaged, AbsOriginFollow, -1, list.FrameTick, whoeverWatches: true, raised: 50f);
        }
        else if (!low && _effect is { } running)
        {
            list.Particles.StopCreated(robot.Index, running, list.FrameTick);
            _effect = null;
        }
    }
}

/// <summary>`CTFRobotDestructionLogic`'s and its player destruction's beep in the last seconds before a team wins (`tf_logic_robot_destruction.cpp:1014-1055`, B1348).</summary>
public sealed class ClientRobotLogic
{
    private const string Table = "DT_TFRobotDestructionLogic";

    /// <summary>`tf_rd_finale_beep_time`.</summary>
    private const string BeepTime = "tf_rd_finale_beep_time";

    /// <summary>What it plays: a beep each second, and another at the last.</summary>
    public const string Beep = "RD.FinaleBeep", LastBeep = "Weapon_Grenade_Det_Pack.Timer";

    private float _blueEnd = float.MaxValue, _redEnd = float.MaxValue, _length;

    /// <summary>`SetNextClientThink`'s; null for none.</summary>
    private float? _nextThink;

    /// <summary>One for either mode's logic, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <returns>It.</returns>
    internal static ClientRobotLogic? For(string? className) =>
        className is "CTFRobotDestructionLogic" or "CTFPlayerDestructionLogic" ? new ClientRobotLogic() : null;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        _blueEnd = state.Number(Table + ".m_flBlueFinaleEndTime") ?? float.MaxValue;
        _redEnd = state.Number(Table + ".m_flRedFinaleEndTime") ?? float.MaxValue;
        _length = state.Number(Table + ".m_flFinaleLength") ?? 0f;
    }

    /// <summary>`OnDataChanged`: `m_flLastTickSoundTime` is 0 for good, so each change in the finale sets the think again.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void DataChanged(ClientEntityList list, float curtime)
    {
        float left = MathF.Min(_blueEnd, _redEnd) - curtime;

        if (left <= _length)
        {
            _nextThink = curtime + (left - Beeps(list));
        }
    }

    /// <summary>`ClientThink`: louder and higher the nearer the end.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="logic">The logic's entity.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Think(ClientEntityList list, ClientEntity logic, float curtime)
    {
        if (!(_nextThink <= curtime))
        {
            return;
        }

        _nextThink = null;
        float left = MathF.Min(_blueEnd, _redEnd) - curtime, beeps = Beeps(list);

        if (left <= beeps && left > 0f)
        {
            _nextThink = curtime + 1f;
            bool last = left <= 1f;

            // `Bias( x, 0.2f )` (`mathlib_base.cpp:1455-1467`), then `RemapValClamped( …, 0, 1, 0.3, 1 )`.
            float bias = (float)Math.Pow(1f - (left / beeps), (float)(Math.Log(0.2f) * -1.4427f));
            float excitement = 0.3f + (0.7f * Math.Clamp(bias, 0f, 1f));

            // The local player makes it, wherever the logic stands: so an own sound is played that is not `FromWeapon`.
            list.AddOwnSound(new OwnSound(logic.Index, string.Empty, last ? LastBeep : Beep)
            {
                Phase = ClientSoundPhase.Simulate,
                Changed = (excitement, last ? 100 : (int)(100f * (1f + excitement))),
            });
        }
    }

    private static float Beeps(ClientEntityList list) =>
        float.TryParse(list.ClientConVars?.Invoke(BeepTime), System.Globalization.CultureInfo.InvariantCulture, out float set) ? set : 10f;
}
