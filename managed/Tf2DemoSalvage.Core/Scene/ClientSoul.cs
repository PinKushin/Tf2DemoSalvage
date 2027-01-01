using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The soul that flies from who died at Halloween to who killed him, or helped: `C_HalloweenSoulPack` (`tf_halloween_souls_pickup.cpp`, B1395).</summary>
/// <remarks>
/// <code>
/// OnDataChanged, created    halloween_pickup_active_red, halloween_pickup_active or halloween_pickup_active_green, by the dead man's team;
///                           eb_beam_angry_ring01 and soul_trail; m_flCreationTime = curtime                                            (:90-113, :219-221)
/// ClientThink, always       with a target: along a Catmull-Rom spline from m_vecStartCurvePos to the middle of him, past 2000 units behind
///                           it, by Bias( age / m_flDuration, 0.2 )                                                                     (:172-217)
///                           with none, where the server has it
/// </code>
/// </remarks>
public sealed class ClientSoul
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CHalloweenSoulPack";

    private const int AbsOriginFollow = 1;

    private const string Red = "halloween_pickup_active_red", Blue = "halloween_pickup_active", Green = "halloween_pickup_active_green";
    private const string Ring = "eb_beam_angry_ring01", Trail = "soul_trail";

    private readonly List<int> _running = [];

    private float _created;
    private int? _target;
    private Vector3 _before, _start;

    /// <summary>`m_flDuration`, 2 until it is sent.</summary>
    private float _duration = 2f;

    /// <summary>Where its last think put it; null for one with no target.</summary>
    private Vector3? _at;

    /// <summary>The systems it makes, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = [Red, Blue, Green, Ring, Trail];

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        _target = state.Integer("DT_HalloweenSoulPack.m_hTarget");
        _before = Point(state, "DT_HalloweenSoulPack.m_vecPreCurvePos");
        _start = Point(state, "DT_HalloweenSoulPack.m_vecStartCurvePos");
        _duration = state.Number("DT_HalloweenSoulPack.m_flDuration") ?? _duration;
    }

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="soul">The soul.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity soul, bool created, float curtime)
    {
        if (!created)
        {
            return;
        }

        _created = curtime;

        if (soul.Team switch { SceneTeams.Red => Red, SceneTeams.Blu => Blue, SceneTeams.Spectator => Green, _ => null } is { } glow)
        {
            Start(list, soul, glow);
        }

        Start(list, soul, Ring);
        Start(list, soul, Trail);
    }

    /// <summary>`ClientThink`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="soul">The soul.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="resolve">A handle's entity.</param>
    internal void Think(ClientEntityList list, ClientEntity soul, float curtime, Func<int?, int?> resolve)
    {
        _at = null;

        if (list.Get(resolve(_target) ?? ClientEntity.NoParent) is not { } target)
        {
            return;
        }

        // `Bias` (`mathlib_base.cpp`): pow( x, log( 0.2 ) * -1.4427 ). Not of a clock gone back before it was made, which has no such power.
        float along = Math.Clamp(MathF.Pow(MathF.Max(curtime - _created, 0f) / _duration, MathF.Log(0.2f) * -1.4427f), 0f, 1f);
        (float pitch, float yaw) = list.EyeAnglesOf(target);
        (float sp, float cp) = MathF.SinCos(pitch * (MathF.PI / 180f));
        (float sy, float cy) = MathF.SinCos(yaw * (MathF.PI / 180f));
        Vector3 chest = target.Center;
        _at = CatmullRom(_before, _start, chest, chest + (new Vector3(cp * cy, cp * sy, -sp) * -2000f), along);
        Place(soul);
    }

    /// <summary>Where its think has it again, after a pause's `MoveToLastReceivedPosition`.</summary>
    /// <param name="soul">The soul.</param>
    internal void Place(ClientEntity soul)
    {
        if (_at is { } at)
        {
            (soul.Origin[0], soul.Origin[1], soul.Origin[2]) = (at.X, at.Y, at.Z);
        }
    }

    /// <summary>The destructor.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="soul">The soul.</param>
    internal void Removed(ClientEntityList list, ClientEntity soul)
    {
        foreach (int effect in _running)
        {
            list.Particles.StopCreated(soul.Index, effect, list.FrameTick);
        }

        _running.Clear();
    }

    /// <summary>`Catmull_Rom_Spline` (`mathlib_base.cpp`), from the second point to the third.</summary>
    internal static Vector3 CatmullRom(Vector3 p1, Vector3 p2, Vector3 p3, Vector3 p4, float t) => 0.5f * (
        (t * t * t * (-p1 + (3f * p2) - (3f * p3) + p4)) +
        (t * t * ((2f * p1) - (5f * p2) + (4f * p3) - p4)) +
        (t * (p3 - p1)) +
        (2f * p2));

    private static Vector3 Point(EntityState state, string name) => state.Vector(name) is { } at ? new Vector3(at.X, at.Y, at.Z) : default;

    private void Start(ClientEntityList list, ClientEntity soul, string system) =>
        _running.Add(list.Particles.Create(soul.Index, system, AbsOriginFollow, -1, list.FrameTick, whoeverWatches: true));
}
