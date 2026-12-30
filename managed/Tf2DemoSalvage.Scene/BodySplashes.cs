using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A corpse's splash as it falls into water: what `PhysicsSplash` hands its effects (`game/client/physics.cpp:765-899`; B1074).</summary>
/// <param name="Tick">The tick of the frame it fell in.</param>
/// <param name="Center">`centerPoint`, on the surface.</param>
/// <param name="Along">`axes[0]`: from there to one side of its box.</param>
/// <param name="Across">`axes[1]`: and to another.</param>
/// <param name="Normal">The surface's normal, out of the water.</param>
/// <param name="Speed">`impactSpeed`, inches a second.</param>
/// <param name="Slime">Whether it is slime two inches under there.</param>
public sealed record BodySplash(int Tick, Vector3 Center, Vector3 Along, Vector3 Across, Vector3 Normal, float Speed, bool Slime)
{
    /// <summary>`impactSpeed > 150`: water flies up; slower, there are only ripples.</summary>
    public bool Hard => Speed > 150f;

    /// <summary>How many `FX_GunshotSplash` or `FX_GunshotSlimeSplash` it makes, each with a sound of its own: one, and one for each of four corners.</summary>
    public const int HardSplashes = 5;

    /// <summary>`corner[i]`.</summary>
    /// <param name="index">0 to 3.</param>
    /// <returns>It.</returns>
    public Vector3 Corner(int index) => index switch
    {
        0 => Center - Along - Across,
        1 => Center + Along - Across,
        2 => Center + Along + Across,
        _ => Center - Along + Across,
    };
}

/// <summary>`CCollisionEvent::FluidStartTouch` and `PhysicsSplash` (`game/client/physics.cpp:765-950`): every splash of the client's dead (B1074).</summary>
/// <remarks>
/// <code>
/// DeltaTimeSinceLastFluid( pEntity ) &lt; 0.5 → nothing      an entity not in the list is put in it and answers FLUID_TIME_MAX, 2;
///                                                          one in it answers since when it was put there, which a later touch leaves
/// !FVPHYSICS_PART_OF_RAGDOLL → nothing                     a gib is a prop of one piece
/// speed &lt; 25 → nothing
/// </code>
/// So a corpse's first limb splashes, none of the others for half a second, and then each that comes in until two seconds are over.
///
/// **The box is that limb's own hull put at the corpse's origin, unturned**: `RagdollMoved` gives the entity its root's place and no angles after each
/// step, and `CollideGetExtent` is asked for the limb's collide there. Before its first step it stands as the player did.
/// </remarks>
public sealed class BodySplashes
{
    /// <summary>`FLUID_TIME_MAX` (`physics_shared.h:45`), in seconds.</summary>
    private const float Remembered = 2f;

    private const float Gap = 0.5f;
    private const float SlowestSplash = 25f;
    private const int ContentsSlime = 0x10;

    private readonly List<BodySplash> _all = [];

    /// <summary>`m_fluidEvents`.</summary>
    private readonly List<(CorpseBody Body, float At)> _fell = [];

    /// <summary>Every one since the client began, by tick: an index is one for good.</summary>
    public IReadOnlyList<BodySplash> All => _all;

    /// <summary>How many of them this frame made, the last ones.</summary>
    public int Now { get; private set; }

    /// <summary>A new frame: none yet.</summary>
    internal void Begin() => Now = 0;

    /// <summary>A new environment, whose dead are others.</summary>
    internal void Forget() => _fell.Clear();

    /// <summary>`UpdateFluidEvents`, after the frame's step and so after its touches (`physics.cpp:447`, `:471`).</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    internal void End(float curTime)
    {
        for (int index = _fell.Count - 1; index >= 0; index--)
        {
            if (curTime - _fell[index].At > Remembered)
            {
                _fell.RemoveAt(index);
            }
        }
    }

    /// <summary>One of a corpse's bodies came into water.</summary>
    /// <param name="body">The corpse.</param>
    /// <param name="touch">Which body, and how.</param>
    /// <param name="tick">The tick now.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="contents">`GetPointContents`, or null for no map.</param>
    internal void Touch(CorpseBody body, PhysicsFluidTouch touch, int tick, float curTime, Func<float, float, float, int>? contents)
    {
        int known = _fell.FindIndex(fell => ReferenceEquals(fell.Body, body));

        if (known < 0)
        {
            _fell.Add((body, curTime));
        }
        else if (curTime - _fell[known].At < Gap)
        {
            return;
        }

        float speed = touch.Velocity.Length();

        if (body.Gib || speed < SlowestSplash)
        {
            return;
        }

        Quaternion turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, float.DegreesToRadians(body.StoodYaw));
        (Vector3 tangent, Vector3 binormal) = Basis(touch.Normal, turn);
        (float least, float most) = Extent(touch, tangent, turn);
        (float near, float far) = Extent(touch, binormal, turn);
        Vector3 center =
            (((least + most) * 0.5f) + Vector3.Dot(body.Stood, tangent)) * tangent +
            ((((near + far) * 0.5f) + Vector3.Dot(body.Stood, binormal)) * binormal) +
            (touch.Distance * touch.Normal);

        _all.Add(new BodySplash(
            tick, center, (most - least) * 0.5f * tangent, (far - near) * 0.5f * binormal, touch.Normal, speed,
            ((contents?.Invoke(center.X, center.Y, center.Z - 2f) ?? 0) & ContentsSlime) != 0));
        Now++;
    }

    /// <summary>`BestAxisMatchingNormal` of the entity, and the two axes of the surface after it.</summary>
    private static (Vector3 Tangent, Vector3 Binormal) Basis(Vector3 normal, Quaternion turn)
    {
        ReadOnlySpan<Vector3> axes =
            [Vector3.Transform(Vector3.UnitX, turn), Vector3.Transform(Vector3.UnitY, turn), Vector3.Transform(Vector3.UnitZ, turn)];
        int best = 0;

        for (int axis = 1; axis < 3; axis++)
        {
            best = MathF.Abs(Vector3.Dot(axes[axis], normal)) > MathF.Abs(Vector3.Dot(axes[best], normal)) ? axis : best;
        }

        Vector3 binormal = Vector3.Normalize(Vector3.Cross(normal, axes[(best + 1) % 3]));

        return (Vector3.Normalize(Vector3.Cross(binormal, normal)), binormal);
    }

    private static (float Least, float Most) Extent(PhysicsFluidTouch touch, Vector3 direction, Quaternion turn)
    {
        Vector3 along = Vector3.Transform(direction, Quaternion.Conjugate(turn));
        float least = 0f;
        float most = 0f;
        bool any = false;

        foreach (Vector3 point in touch.Ragdoll.Body.Elements[touch.Element].Hull)
        {
            float at = Vector3.Dot(point, along);
            (least, most) = any ? (MathF.Min(least, at), MathF.Max(most, at)) : (at, at);
            any = true;
        }

        return (least, most);
    }
}
