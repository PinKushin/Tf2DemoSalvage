using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The portal MONOCULUS, MERASMUS or Helltower opens: `C_TeleportVortex` and `C_Hightower_TeleportVortex` (`teleport_vortex.cpp`, B1399).</summary>
/// <remarks>
/// <code>
/// Spawn                    a timer of 5 seconds, whatever the server's is                                         (:110-149)
/// OnDataChanged, m_iState  1: eyeboss_tp_vortex and its sound;  any other but 0: eyeboss_aura_angry and its own, and the book, which the
///                          server draws then, plays flip_stimulated                                               (:483-531)
/// ClientThink              the book's rise: an S curve over the first and the last tenth of the timer              (:423-443)
/// BuildTransformations     bone 0 at ( 5, 0, 5 × sin( 2 × curtime ) ), up to 500 below while it rises, and facing the local player while he lives  (:447-479)
/// destructor               StopEmission                                                                           (:78-93)
/// </code>
/// </remarks>
public sealed class ClientVortex
{
    /// <summary>`VORTEXSTATE_ACTIVE_EYEBALL_MOVED`.</summary>
    private const int Moved = 1;

    /// <summary>`PATTACH_ABSORIGIN`.</summary>
    private const int AbsOrigin = 0;

    /// <summary>`m_lifeTimer.Start( 5.0f )` over `vortex_fade_fraction_denom`.</summary>
    private const float Life = 5f, Ramp = Life / 10f;

    /// <summary>`vortex_book_offset`, `vortex_float_amp` and `vortex_float_osc_speed`, and how deep it starts.</summary>
    private const float Ahead = 5f, Bob = 5f, BobSpeed = 2f, Deep = -500f;

    private const string Hole = "eyeboss_tp_vortex", Aura = "eyeboss_aura_angry", OpenAnimation = "flip_stimulated";

    private readonly float _spawned;
    private int _state, _oldState;
    private int? _effect;

    private ClientVortex(float curtime) => _spawned = curtime;

    /// <summary>The systems it makes, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = [Hole, Aura];

    /// <summary>Its two sounds, for the level's precache.</summary>
    public static IReadOnlyList<string> Scripts { get; } = ["Halloween.TeleportVortex.EyeballMovedVortex", "Halloween.TeleportVortex.EyeballDiedVortex"];

    /// <summary>What it last wrote over bone 0: its place, and its rotation where the local player lives; null before its first think.</summary>
    public RootBone? Root { get; private set; }

    /// <summary>One for a portal's class, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <param name="curtime">`gpGlobals->curtime`, at which it spawns.</param>
    /// <returns>It.</returns>
    internal static ClientVortex? For(string? className, float curtime) =>
        className is "CTeleportVortex" or "CHightower_TeleportVortex" ? new ClientVortex(curtime) : null;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state) =>
        _state = state.Integer("DT_TeleportVortex.m_iState") ?? state.Integer("DT_Hightower_TeleportVortex.m_iState") ?? 0;

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="vortex">The portal.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity vortex)
    {
        if (_state == _oldState)
        {
            return;
        }

        _oldState = _state;

        if (_state == 0)
        {
            return;
        }

        if (_state != Moved && vortex.Model?.LookupSequence?.Invoke(OpenAnimation) is int sequence and not 0)
        {
            vortex.ResetSequence(sequence);
            vortex.Cycle[0] = 0f;
        }

        (float X, float Y, float Z) at = vortex.AbsOrigin;
        _effect = list.Particles.Create(
            vortex.Index, _state == Moved ? Hole : Aura, AbsOrigin, -1, list.FrameTick, at: (at, vortex.AbsAngles), whoeverWatches: true);
        list.AddOwnSound(new OwnSound(vortex.Index, string.Empty, Scripts[_state == Moved ? 0 : 1]) { FromWeapon = true, Phase = ClientSoundPhase.DataChanged });
    }

    /// <summary>`ClientThink`, and what the frame's `BuildTransformations` makes of it.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="vortex">The portal.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Think(ClientEntityList list, ClientEntity vortex, float curtime)
    {
        float elapsed = curtime - _spawned;
        float up = elapsed switch
        {
            <= Ramp => Curve(elapsed / Ramp),
            >= Life - Ramp => Curve(1f - ((elapsed - Life + Ramp) / Ramp)),
            _ => 1f,
        };

        Root = new RootBone(new Vector3(Ahead, 0f, (Bob * MathF.Sin(BobSpeed * curtime)) + (Deep * (1f - up))), Facing(list.PlayerAt(list.LocalPlayer), vortex));
    }

    /// <summary>The destructor.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="vortex">The portal.</param>
    internal void Removed(ClientEntityList list, ClientEntity vortex)
    {
        if (_effect is { } effect)
        {
            list.Particles.StopCreated(vortex.Index, effect, list.FrameTick);
            _effect = null;
        }
    }

    /// <summary>`SCurve`.</summary>
    private static float Curve(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    /// <summary>`VectorMatrix` of the way to him, as a rotation; null with nobody alive to face.</summary>
    private static Quaternion? Facing(ClientEntity? local, ClientEntity vortex)
    {
        if (local is not { LifeState: 0 })
        {
            return null;
        }

        Vector3 way = V(local.AbsOrigin) - V(vortex.AbsOrigin);

        // On the very spot the engine turns it by a matrix it never filled.
        if (!(way.Length() > 0.1f))
        {
            return null;
        }

        Vector3 forward = Vector3.Normalize(way);

        // `VectorVectors` (`mathlib_base.cpp`), whose right is of no length only straight up or down.
        Vector3 right = forward is { X: 0f, Y: 0f } ? -Vector3.UnitY : Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));

        return Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            forward.X, forward.Y, forward.Z, 0f, -right.X, -right.Y, -right.Z, 0f, up.X, up.Y, up.Z, 0f, 0f, 0f, 0f, 1f));

        static Vector3 V((float X, float Y, float Z) of) => new(of.X, of.Y, of.Z);
    }
}

/// <summary>What a class's `BuildTransformations` writes over bone 0's local transform before the skeleton is built.</summary>
/// <param name="At">`pos[0]`.</param>
/// <param name="Turn">`q[0]`; null leaves the animation's.</param>
public readonly record struct RootBone(Vector3 At, Quaternion? Turn);
