using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Every `env_lightglow`'s overlay, drawn by `CGlowOverlay::Draw` as `C_LightGlowOverlay` sizes and colors it (B988).</summary>
/// <remarks>
/// <code>
/// CalcSpriteColorAndSize (c_lightglow.cpp:18-54):  size = its own;  one-sided and seen from behind → black
///   outer > max, distance > max:  fade = RemapValClamped( distance, max, outer, 1, 0 )
///   else:                         fade = RemapValClamped( distance, min, max, 0, 1 )
///   color = m_vColor * fade * m_flGlowObstructionScale
/// ClientThink (:202-215):  IsBoxVisible( origin ) → Activate, else Deactivate;  next at 1 to 3 s, the first 0 to 3 s from its creation
/// </code>
/// **The think is the watcher's and not the demo's**, since it asks the view. Each glow's times are drawn from its index and how many it has
/// had. One met again after a jump, its first think behind it, thinks at once: the engine has no such moment, and the glows of the place
/// landed in are what a watcher who had stood there would see.
/// *Not built*: a monitor's view, which draws overlays too (`ViewDrawScene`, `viewrender.cpp:3224`).
/// </remarks>
public sealed class LightGlows
{
    /// <summary>`CGlowOverlay::Draw`'s default material (`glow_overlay.cpp:393`), by the path `CSun::Activate` precaches it under too (`sun.cpp:173-174`).</summary>
    public const string Material = "sprites/light_glow02_add_noz.vmt";

    /// <summary>The longest a glow goes without a think, so a longer step is a jump.</summary>
    private const double LongestWait = 3d;

    private readonly List<ParticleBatch> _batches = [];
    private readonly Dictionary<int, ((float CurTime, float X, float Y, float Z)? Made, double Last, double Next, int Thinks, bool Active)> _thinks = [];

    /// <summary>`C_LightGlowOverlay::CalcSpriteColorAndSize`'s fade.</summary>
    /// <param name="distance">From the view to where the glow was made.</param>
    /// <param name="distances">`m_nMinDist`, `m_nMaxDist` and `m_nOuterMaxDist`.</param>
    /// <returns>0 to 1.</returns>
    public static float Fade(float distance, (int Min, int Max, int OuterMax) distances) =>
        distances.OuterMax > distances.Max && distance > distances.Max
            ? 1f - Through(distance, distances.Max, distances.OuterMax)
            : Through(distance, distances.Min, distances.Max);

    /// <summary>`CGlowOverlay::DrawOverlays` for every light glow.</summary>
    /// <param name="entities">The client's entities.</param>
    /// <param name="seconds">The client's clock, `gpGlobals->curtime`.</param>
    /// <param name="eye">The view origin.</param>
    /// <param name="sprite">`light_glow02_add_noz`, or null where the game is not installed.</param>
    /// <param name="inPvs">`engine->IsBoxVisible` of a point.</param>
    /// <param name="visible">`PixelVisibility_FractionVisible`.</param>
    /// <param name="hdr">`IsHDREnabled()`.</param>
    /// <returns>A batch for each drawn; the list is reused.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<ParticleBatch> Build(
        IEnumerable<ClientEntity> entities, double seconds, Vector3 eye, EngineSprite? sprite, Func<Vector3, bool> inPvs, Func<GlowQuery, float> visible,
        bool hdr = false)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(inPvs);
        ArgumentNullException.ThrowIfNull(visible);

        _batches.Clear();

        if (sprite is not { } material)
        {
            return _batches;
        }

        foreach (ClientEntity entity in entities)
        {
            // Dormant or not: the overlay is in its own list and `ClientThink` runs on. A server that lets a glow go without deleting it, as a
            // round restart can, leaves its light behind in TF2 too.
            if (entity.LightGlow is not { Origin: (float x, float y, float z) } glow)
            {
                continue;
            }

            (float px, float py, float pz) = entity.AbsOrigin;
            Vector3 place = new(px, py, pz);

            if (!Thinks(entity, seconds, place, inPvs))
            {
                continue;
            }

            // `CalcGlowAspect`: one for a sprite with no size either way.
            float aspect = glow.Size is { Horizontal: not 0f, Vertical: not 0f } ? glow.Size.Horizontal / glow.Size.Vertical : 1f;
            float obstruction = visible(new GlowQuery(entity.Index, place, glow.ProxyRadius, aspect));

            if (obstruction <= 0f)
            {
                continue;
            }

            Vector3 toViewer = eye - new Vector3(x, y, z);
            float distance = toViewer.Length();
            (float fx, float fy, float fz) = AngleVectors.Forward(glow.Facing.Pitch, glow.Facing.Yaw);

            if (glow.OneSided && Vector3.Dot(SunGlow.Normalize(toViewer), new Vector3(fx, fy, fz)) < 0f)
            {
                continue;
            }

            Vector3 color = new Vector3(glow.Color.Red, glow.Color.Green, glow.Color.Blue) / 255f;

            SunGlow.Add(
                _batches, eye, SunGlow.Normalize(place - eye), glow.Size, color * Fade(distance, glow.Distances) * obstruction, material,
                hdr ? glow.HdrColorScale : 1f);
        }

        return _batches;
    }

    /// <summary>`ClientThink`: whether the glow is active, asked again when its time has come.</summary>
    private bool Thinks(ClientEntity entity, double seconds, Vector3 place, Func<Vector3, bool> inPvs)
    {
        // Another glow in the same slot was made at another time, so it starts over.
        bool known = _thinks.TryGetValue(
            entity.Index, out ((float CurTime, float X, float Y, float Z)? Made, double Last, double Next, int Thinks, bool Active) was) &&
            was.Made == entity.Created && seconds >= was.Last && seconds - was.Last <= LongestWait;

        // `RandomFloat(0,3.0)`: not active before its first think.
        double next = known ? was.Next : (entity.Created?.CurTime ?? 0f) + (3d * RandomOf(entity.Index, 0));

        if (seconds < next)
        {
            _thinks[entity.Index] = (entity.Created, seconds, next, known ? was.Thinks : 0, known && was.Active);

            return known && was.Active;
        }

        int thinks = known ? was.Thinks + 1 : 1;
        bool active = inPvs(place);

        // `RandomFloat( 1.0, 3.0 )`, from the glow and its think so a replay draws the same.
        _thinks[entity.Index] = (entity.Created, seconds, seconds + 1d + (2d * RandomOf(entity.Index, thinks)), thinks, active);

        return active;
    }

    /// <summary>A number from 0 to 1 that looks drawn at random and is the same for the same glow and think.</summary>
    private static double RandomOf(int entity, int thinks)
    {
        unchecked
        {
            uint mixed = ((uint)entity * 2654435761u) ^ ((uint)thinks * 2246822519u);

            mixed ^= mixed >> 15;
            mixed *= 3266489917u;

            return (mixed ^ (mixed >> 16)) / (double)uint.MaxValue;
        }
    }

    /// <summary>`RemapValClamped( value, a, b, 0, 1 )` (`mathlib.h`): with one bound for both, 1 from it on.</summary>
    private static float Through(float value, int a, int b)
    {
        if (b == a)
        {
            return value >= b ? 1f : 0f;
        }

        return Math.Clamp((value - a) / (b - a), 0f, 1f);
    }
}
