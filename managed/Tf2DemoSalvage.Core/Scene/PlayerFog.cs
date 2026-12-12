using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

// Valve's own exact comparisons, ported as written: `fogparams_t::operator !=`, the -1 transition sentinel, `farz != -1`,
// `CheckAndTransitionColor`'s colour test, `start != startLerpTo`, and the received sky direction's change.
#pragma warning disable S1244

/// <summary>`fogparams_t` (`playernet_vars.h:20-48`), every field, the colours as `color32`s with red in the low byte.</summary>
/// <param name="DirPrimary">`dirPrimary`.</param>
/// <param name="ColorPrimary">`colorPrimary`.</param>
/// <param name="ColorSecondary">`colorSecondary`.</param>
/// <param name="ColorPrimaryLerpTo">`colorPrimaryLerpTo`.</param>
/// <param name="ColorSecondaryLerpTo">`colorSecondaryLerpTo`.</param>
/// <param name="Start">`start`.</param>
/// <param name="End">`end`.</param>
/// <param name="FarZ">`farz`.</param>
/// <param name="MaxDensity">`maxdensity`.</param>
/// <param name="StartLerpTo">`startLerpTo`.</param>
/// <param name="EndLerpTo">`endLerpTo`.</param>
/// <param name="LerpTime">`lerptime`.</param>
/// <param name="Duration">`duration`.</param>
/// <param name="Enable">`enable`.</param>
/// <param name="Blend">`blend`.</param>
/// <param name="Radial">`radial`.</param>
public readonly record struct FogParams(
    (float X, float Y, float Z) DirPrimary,
    uint ColorPrimary,
    uint ColorSecondary,
    uint ColorPrimaryLerpTo,
    uint ColorSecondaryLerpTo,
    float Start,
    float End,
    float FarZ,
    float MaxDensity,
    float StartLerpTo,
    float EndLerpTo,
    float LerpTime,
    float Duration,
    bool Enable,
    bool Blend,
    bool Radial)
{
    /// <summary>`fogparams_t::operator !=` (`baseplayer_shared.cpp:2075-2096`): `dirPrimary` within 0.01 a component.</summary>
    /// <param name="other">The other.</param>
    /// <returns>Whether any field differs.</returns>
    public bool Differs(in FogParams other) =>
        Enable != other.Enable || Blend != other.Blend || Radial != other.Radial ||
        !(MathF.Abs(DirPrimary.X - other.DirPrimary.X) <= 0.01f && MathF.Abs(DirPrimary.Y - other.DirPrimary.Y) <= 0.01f &&
          MathF.Abs(DirPrimary.Z - other.DirPrimary.Z) <= 0.01f) ||
        ColorPrimary != other.ColorPrimary || ColorSecondary != other.ColorSecondary || Start != other.Start ||
        End != other.End || FarZ != other.FarZ || MaxDensity != other.MaxDensity ||
        ColorPrimaryLerpTo != other.ColorPrimaryLerpTo || ColorSecondaryLerpTo != other.ColorSecondaryLerpTo ||
        StartLerpTo != other.StartLerpTo || EndLerpTo != other.EndLerpTo || LerpTime != other.LerpTime ||
        Duration != other.Duration;

    /// <summary>One byte of a `color32`: 0 red, 1 green, 2 blue.</summary>
    internal static float Channel(uint color, int channel) => (color >> (8 * channel)) & 0xFF;
}

/// <summary>
/// The local player's view fog as `C_BasePlayer` keeps it (B139, D283 group B): `m_CurrentFog`, `m_hOldFogController` and
/// `m_Local.m_PlayerFog`'s transition, run by `FogControllerChanged`, `UpdateFogController` and `UpdateFogBlend`
/// (`c_baseplayer.cpp:2767-2873`), and drawn by `EnableWorldFog` (`viewrender.cpp:4708-4736`).
/// </summary>
/// <remarks>
/// Handles are compared raw, null for none: `CBaseHandle`'s equality is its index, which the wire value maps one to one.
/// `if ( m_hCtrl )` is whether the handle resolves, which the caller answers by passing the controller's fog or null.
/// </remarks>
public sealed class PlayerFog
{
    /// <summary>`m_flTransitionTime`'s "none" (`playernet_vars.h:80`).</summary>
    private const float NoTransition = -1f;

    /// <summary>`m_CurrentFog`, zeroed with its entity (`C_BaseEntity::operator new` clears the allocation).</summary>
    private FogParams _current;

    private int? _received;
    private int? _oldController;
    private float _transitionTime = NoTransition;
    private uint _oldColor;
    private float _oldStart;
    private float _oldEnd;
    private uint _newColor;
    private float _newStart;
    private float _newEnd;

    /// <summary>`m_skybox3d.fog.dirPrimary` as last received, null before the first.</summary>
    private (float X, float Y, float Z)? _skyReceived;

    /// <summary>`m_skybox3d.fog.dirPrimary` as the player holds it, with the blend's normalisation written back.</summary>
    private (float X, float Y, float Z) _skyDirection;

    /// <summary>`m_CurrentFog` as the last call left it.</summary>
    public FogParams Current => _current;

    /// <summary>
    /// `OnPreDataChanged`'s `m_hOldFogController = m_hCtrl` (`:799`) and `OnDataChanged`'s
    /// `if ( m_hOldFogController != m_hCtrl ) FogControllerChanged( updateType == DATA_UPDATE_CREATED )` (`:1051-1056`), for
    /// the local player's queued data change. The handle before the frame's packets is the one the last change read: it
    /// changes only by a packet the player is in, and each such frame queues a change.
    /// </summary>
    /// <param name="handle">`m_hCtrl` as received.</param>
    /// <param name="controller">The controller's `m_fog`, or null when the handle resolves to none.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`: a new player object, with its constructor's state.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    public void DataChanged(int? handle, FogParams? controller, bool created, float curtime)
    {
        if (created)
        {
            Reset();
        }

        _oldController = _received;
        _received = handle;
        if (_oldController != handle)
        {
            ControllerChanged(handle, controller, created, curtime);
        }
    }

    /// <summary>`UpdateFogController` (`:2802-2836`), which `Simulate` runs on the local player every frame (`:2174-2180`).</summary>
    /// <param name="handle">`m_hCtrl`.</param>
    /// <param name="controller">The controller's `m_fog`, or null when the handle resolves to none.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    public void Update(int? handle, FogParams? controller, float curtime)
    {
        if (controller is { } fog)
        {
            // "Don't bother copying while we're transitioning, since it'll be stomped in UpdateFogBlend()".
            if (_transitionTime == NoTransition && _oldController == handle && _current.Differs(fog))
            {
                _current = fog;
            }
        }
        else if (_current.FarZ != -1f || _current.Enable)
        {
            _current = _current with { FarZ = -1f, Enable = false };
        }

        Blend(curtime);
    }

    /// <summary>
    /// What `EnableWorldFog` sets (`viewrender.cpp:4708-4736`), with `fog_override` and `cl_leveloverview` at 0 and TF2's
    /// client mode drawing fog (`ClientModeShared::ShouldDrawFog`): `GetFogColor`, `GetFogStart`, `GetFogEnd` at `curtime`.
    /// </summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="eye">
    /// The local player's `EyeAngles()`, `pl.v_angle` (`baseplayer_shared.cpp:303-311`). A parented player's are rotated
    /// through his move parent (`:312-319`), which the host does not do: it holds no parent's world transform (finding 118).
    /// </param>
    /// <returns>
    /// The fog, or null when `enable` is off. An end at or before the start is passed through, as `EnableWorldFog` passes it:
    /// shaderapi's `SetPixelShaderFogParams` handles it (<c>FogConstants</c>).
    /// </returns>
    /// <remarks>
    /// `GetFogColor`'s blend normalises `dirPrimary` into `m_CurrentFog` (`:1562-1564`), so a later `!=` compares the
    /// normalised vector. `GetFogStart`'s and `GetFogEnd`'s own `start = startLerpTo` is inside an `if` its outer `if`
    /// already decided, so it never runs and is not ported.
    /// </remarks>
    public SceneFog? World(float curtime, (float Pitch, float Yaw) eye)
    {
        if (!_current.Enable)
        {
            return null;
        }

        Span<float> primary = [FogParams.Channel(_current.ColorPrimary, 0), FogParams.Channel(_current.ColorPrimary, 1), FogParams.Channel(_current.ColorPrimary, 2)];
        Span<float> secondary = [FogParams.Channel(_current.ColorSecondary, 0), FogParams.Channel(_current.ColorSecondary, 1), FogParams.Channel(_current.ColorSecondary, 2)];

        // `GetFogColorTransition` (`:1503-1518`): `>=`, where the start and end ask `>`.
        if (_current.LerpTime >= curtime)
        {
            float percent = 1.0f - ((_current.LerpTime - curtime) / _current.Duration);
            TransitionColor(percent, primary, _current.ColorPrimaryLerpTo);
            TransitionColor(percent, secondary, _current.ColorSecondaryLerpTo);
        }

        if (_current.Blend)
        {
            _current = _current with { DirPrimary = Normalized(_current.DirPrimary) };
        }

        (float red, float green, float blue) = Color(_current, primary, secondary, eye);
        float start = Lerped(_current.Start, _current.StartLerpTo, curtime);
        float end = Lerped(_current.End, _current.EndLerpTo, curtime);
        return new SceneFog(start, end, red, green, blue, _current.MaxDensity, _current.Radial);
    }

    /// <summary>
    /// What `Enable3dSkyboxFog` sets (`viewrender.cpp:4807-4836`) from the player's `m_skybox3d.fog`, read as it stands with no
    /// transition or lerp: `GetSkyboxFogColor`'s blend (`:1729-1787`), `start`, `end`, `maxdensity`, `radial`.
    /// </summary>
    /// <param name="sky">`m_skybox3d.fog` as received.</param>
    /// <param name="eye">The local player's `EyeAngles()`.</param>
    /// <returns>The fog, or null when `enable` is off.</returns>
    /// <remarks>
    /// The blend writes the normalised `dirPrimary` back into the player's `m_skybox3d.fog` (`:1766-1768`), where it stays
    /// until the wire sends the property again: held here, and replaced only when the received value changes.
    /// </remarks>
    public SceneFog? Sky(FogParams sky, (float Pitch, float Yaw) eye)
    {
        if (_skyReceived != sky.DirPrimary)
        {
            _skyReceived = sky.DirPrimary;
            _skyDirection = sky.DirPrimary;
        }

        if (!sky.Enable)
        {
            return null;
        }

        if (sky.Blend)
        {
            _skyDirection = Normalized(_skyDirection);
        }

        Span<float> primary = [FogParams.Channel(sky.ColorPrimary, 0), FogParams.Channel(sky.ColorPrimary, 1), FogParams.Channel(sky.ColorPrimary, 2)];
        Span<float> secondary = [FogParams.Channel(sky.ColorSecondary, 0), FogParams.Channel(sky.ColorSecondary, 1), FogParams.Channel(sky.ColorSecondary, 2)];
        (float red, float green, float blue) = Color(sky with { DirPrimary = _skyDirection }, primary, secondary, eye);
        return new SceneFog(sky.Start, sky.End, red, green, blue, sky.MaxDensity, sky.Radial);
    }

    /// <summary>A new player's state (`fogplayerparams_t()`, `playernet_vars.h:77-87`, over a zeroed entity).</summary>
    private void Reset()
    {
        _skyReceived = null;
        _skyDirection = default;
        _current = default;
        _received = null;
        _oldController = null;
        _transitionTime = NoTransition;
        _oldColor = 0;
        _oldStart = 0f;
        _oldEnd = 0f;
        _newColor = 0;
        _newStart = 0f;
        _newEnd = 0f;
    }

    /// <summary>`FogControllerChanged` (`:2767-2797`).</summary>
    private void ControllerChanged(int? handle, FogParams? controller, bool snap, float curtime)
    {
        if (controller is not { } fog)
        {
            return;
        }

        _oldColor = _current.ColorPrimary;
        _oldStart = _current.Start;
        _oldEnd = _current.End;
        _newColor = fog.ColorPrimary;
        _newStart = fog.Start;
        _newEnd = fog.End;
        _transitionTime = snap ? NoTransition : curtime;
        _current = fog;
        Update(handle, controller, curtime);
    }

    /// <summary>`UpdateFogBlend` (`:2840-2873`): each channel is a `color32` byte, so `SetR` truncates the blend.</summary>
    private void Blend(float curtime)
    {
        if (_transitionTime == NoTransition)
        {
            return;
        }

        float delta = curtime - _transitionTime;
        if (delta < _current.Duration)
        {
            float scale = delta / _current.Duration;
            _current = _current with
            {
                ColorPrimary = WithRgb(
                    _current.ColorPrimary,
                    (FogParams.Channel(_newColor, 0) * scale) + (FogParams.Channel(_oldColor, 0) * (1.0f - scale)),
                    (FogParams.Channel(_newColor, 1) * scale) + (FogParams.Channel(_oldColor, 1) * (1.0f - scale)),
                    (FogParams.Channel(_newColor, 2) * scale) + (FogParams.Channel(_oldColor, 2) * (1.0f - scale))),
                Start = (_newStart * scale) + (_oldStart * (1.0f - scale)),
                End = (_newEnd * scale) + (_oldEnd * (1.0f - scale)),
            };
        }
        else
        {
            // "Slam the final fog values."
            _current = _current with
            {
                ColorPrimary = WithRgb(_current.ColorPrimary, FogParams.Channel(_newColor, 0), FogParams.Channel(_newColor, 1), FogParams.Channel(_newColor, 2)),
                Start = _newStart,
                End = _newEnd,
            };
            _transitionTime = NoTransition;
        }
    }

    /// <summary>`color32::SetR`/`SetG`/`SetB`: each float to an `unsigned char`, which truncates; alpha kept.</summary>
    private static uint WithRgb(uint color, float red, float green, float blue) =>
        (color & 0xFF000000u) | (byte)red | ((uint)(byte)green << 8) | ((uint)(byte)blue << 16);

    /// <summary>
    /// `CheckAndTransitionColor` (`viewrender.cpp:1481-1501`), with `FLerp( a, b, t ) = a + ( b - a ) * t`: the colour is
    /// compared with the target once, before any channel is written.
    /// </summary>
    private static void TransitionColor(float percent, Span<float> color, uint lerpTo)
    {
        bool differs = color[0] != FogParams.Channel(lerpTo, 0) || color[1] != FogParams.Channel(lerpTo, 1) ||
                       color[2] != FogParams.Channel(lerpTo, 2);
        for (int channel = 0; channel < 3; channel++)
        {
            float target = FogParams.Channel(lerpTo, channel);
            color[channel] = differs ? color[channel] + ((target - color[channel]) * percent) : target;
        }
    }

    /// <summary>`GetFogStart`/`GetFogEnd`'s lerp (`:1579-1631`): toward the target while `lerptime > curtime`.</summary>
    private float Lerped(float value, float lerpTo, float curtime) =>
        _current.LerpTime > curtime && value != lerpTo
            ? value + ((lerpTo - value) * (1.0f - ((_current.LerpTime - curtime) / _current.Duration)))
            : value;

    /// <summary>
    /// `GetFogColor`'s mix (`:1548-1575`): with `blend`, primary and secondary by `0.5 * forward · dirPrimary + 0.5`, a
    /// double expression stored to a float; then `VectorScale( pColor, 1.0f / 255.0f )`. `dirPrimary` is already normalised.
    /// </summary>
    private static (float Red, float Green, float Blue) Color(
        in FogParams fog, ReadOnlySpan<float> primary, ReadOnlySpan<float> secondary, (float Pitch, float Yaw) eye)
    {
        Span<float> color = [primary[0], primary[1], primary[2]];
        if (fog.Blend)
        {
            // `AngleVectors`' forward (`mathlib_base.cpp`): (cp·cy, cp·sy, −sp).
            float pitch = eye.Pitch * (MathF.PI / 180f);
            float yaw = eye.Yaw * (MathF.PI / 180f);
            (float sp, float cp) = MathF.SinCos(pitch);
            (float sy, float cy) = MathF.SinCos(yaw);
            float dot = (cp * cy * fog.DirPrimary.X) + (cp * sy * fog.DirPrimary.Y) + (-sp * fog.DirPrimary.Z);
            float factor = (float)((0.5 * dot) + 0.5);
            for (int channel = 0; channel < 3; channel++)
            {
                color[channel] = (primary[channel] * factor) + (secondary[channel] * (1 - factor));
            }
        }

        const float Scale = 1.0f / 255.0f;
        return (color[0] * Scale, color[1] * Scale, color[2] * Scale);
    }

    /// <summary>
    /// The live `VectorNormalize` (`vector.h:2239-2252`, `_SSE_RSqrtInline` at `:2224-2235`): `rsqrtss` and one Newton step
    /// over the squared length plus `1.0e-10f`, so zero stays zero (<see cref="VectorMath"/>).
    /// </summary>
    private static (float X, float Y, float Z) Normalized((float X, float Y, float Z) vector) =>
        VectorMath.Normalized(vector.X, vector.Y, vector.Z);
}
#pragma warning restore S1244
