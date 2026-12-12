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
    /// <summary>`fogparams_t::operator !=` (`baseplayer_shared.cpp:2077-2097`): `dirPrimary` within 0.01 a component.</summary>
    /// <param name="other">The other.</param>
    /// <returns>Whether any field differs.</returns>
    public bool Differs(in FogParams other) =>
        Enable != other.Enable || Blend != other.Blend || Radial != other.Radial ||
        !VectorsAreEqual(DirPrimary, other.DirPrimary, 0.01f) ||
        ColorPrimary != other.ColorPrimary || ColorSecondary != other.ColorSecondary || Start != other.Start ||
        End != other.End || FarZ != other.FarZ || MaxDensity != other.MaxDensity ||
        ColorPrimaryLerpTo != other.ColorPrimaryLerpTo || ColorSecondaryLerpTo != other.ColorSecondaryLerpTo ||
        StartLerpTo != other.StartLerpTo || EndLerpTo != other.EndLerpTo || LerpTime != other.LerpTime ||
        Duration != other.Duration;

    /// <summary>One byte of a `color32`: 0 red, 1 green, 2 blue.</summary>
    internal static float Channel(uint color, int channel) => (color >> (8 * channel)) & 0xFF;

    /// <summary>
    /// One byte of a `color32` as the fog draws it: `GetFogColor`'s `VectorScale( pColor, 1.0f / 255.0f )`
    /// (`viewrender.cpp:1581`), a multiply, which a division misses by an ulp on some bytes.
    /// </summary>
    internal static float Scaled(uint color, int channel) => Channel(color, channel) * (1.0f / 255.0f);

    /// <summary>
    /// `VectorsAreEqual` (`vector.h:1303-1310`) as written: x and y are unequal only when `&gt; tolerance`, z equal only when
    /// `&lt;= tolerance`, so a NaN in x or y compares equal and a NaN in z does not.
    /// </summary>
    private static bool VectorsAreEqual((float X, float Y, float Z) a, (float X, float Y, float Z) b, float tolerance) =>
#pragma warning disable S1940 // The engine's own `>` and `<=`, which a NaN answers differently.
        !(MathF.Abs(a.X - b.X) > tolerance) && !(MathF.Abs(a.Y - b.Y) > tolerance) && MathF.Abs(a.Z - b.Z) <= tolerance;
#pragma warning restore S1940
}

/// <summary>
/// The local player's view fog as `C_BasePlayer` keeps it (B139, D283 group B): `m_CurrentFog`, `m_hOldFogController` and
/// `m_Local.m_PlayerFog`'s transition, run by `FogControllerChanged`, `UpdateFogController` and `UpdateFogBlend`
/// (`c_baseplayer.cpp:2767-2873`), and drawn by `EnableWorldFog` (`viewrender.cpp:4708-4735`).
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

    /// <summary>`m_skybox3d.fog.dirPrimary` as the player holds it, with the blend's normalisation written back.</summary>
    private (float X, float Y, float Z) _skyDirection;

    /// <summary>A copy to draw a held frame on, so its write-back is thrown away (<see cref="DemoHost.RenderHeld"/>).</summary>
    internal PlayerFog Copy() => (PlayerFog)MemberwiseClone();

    /// <summary>
    /// What a render writes back: `m_CurrentFog` (its normalised `dirPrimary`), the held sky direction and the fog colour.
    /// Read before a render and put back on a copy, it draws the frame again as it stood (<see cref="DemoHost.RenderHeld"/>).
    /// </summary>
    internal (FogParams Current, (float X, float Y, float Z) Sky, (float Red, float Green, float Blue)? Colour) Drawable
    {
        get => (_current, _skyDirection, FogColor);
        set => (_current, _skyDirection, FogColor) = value;
    }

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
    /// What `EnableWorldFog` sets (`viewrender.cpp:4708-4735`), with `fog_override` and `cl_leveloverview` at 0 and TF2's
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
    public SceneFog? World(float curtime, (float Pitch, float Yaw) eye) => Set(Drawn(ref _current, curtime, eye));

    /// <summary>
    /// The material system's fog colour as the last fog that set one left it: `EnableWorldFog` and `Enable3dSkyboxFog` call
    /// `FogColor3fv` only when their fog is on (`viewrender.cpp:4720-4725`, `:4817-4827`); null before any. It persists across
    /// frames, as the render context's does, and is not the player's, so a new player keeps it.
    /// </summary>
    public (float Red, float Green, float Blue)? FogColor { get; private set; }

    /// <summary>`FogColor3fv` when a fog is drawn.</summary>
    private SceneFog? Set(SceneFog? fog)
    {
        if (fog is { } drawn)
        {
            FogColor = (drawn.Red, drawn.Green, drawn.Blue);
        }

        return fog;
    }

    /// <summary>
    /// A fogged monitor's world fog: `DrawOneMonitor` (`viewrender.cpp:3168-3238`, `USE_MONITORS` for TF, `:65-66`) saves
    /// `m_CurrentFog`, overwrites `enable`, `start`, `end`, `farz`, `maxdensity`, `radial` and `colorPrimary`'s red, green
    /// and blue from the camera, draws the monitor through `EnableWorldFog`, and restores the saved copy. So the camera's
    /// colour still transitions toward the player's `colorPrimaryLerpTo`, blends with his `colorSecondary` by his
    /// `dirPrimary`, and its start and end lerp toward his `*LerpTo`; and nothing the draw writes back persists.
    /// </summary>
    /// <param name="camera">
    /// The camera's fog fields (<see cref="EntityState.PointCameraFog"/>): `start`, `end`, `maxdensity`, `radial` and the
    /// red, green and blue of `colorPrimary`; the rest are not read.
    /// </param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="eye">The local player's `EyeAngles()`.</param>
    /// <returns>The monitor's fog: `enable` is set, so there always is one.</returns>
    public SceneFog Monitor(in FogParams camera, float curtime, (float Pitch, float Yaw) eye)
    {
        FogParams fog = _current with
        {
            Enable = true,
            Start = camera.Start,
            End = camera.End,
            FarZ = camera.End,
            MaxDensity = camera.MaxDensity,
            Radial = camera.Radial,
            ColorPrimary = (_current.ColorPrimary & 0xFF000000u) | (camera.ColorPrimary & 0x00FFFFFFu),
        };
        return Set(Drawn(ref fog, curtime, eye)) ?? throw new InvalidOperationException("A monitor's fog has enable set, so it is drawn.");
    }

    /// <summary>`EnableWorldFog` over one `fogparams_t`, which the blend's normalisation writes back into.</summary>
    private static SceneFog? Drawn(ref FogParams fog, float curtime, (float Pitch, float Yaw) eye)
    {
        if (!fog.Enable)
        {
            return null;
        }

        Span<float> primary = [FogParams.Channel(fog.ColorPrimary, 0), FogParams.Channel(fog.ColorPrimary, 1), FogParams.Channel(fog.ColorPrimary, 2)];
        Span<float> secondary = [FogParams.Channel(fog.ColorSecondary, 0), FogParams.Channel(fog.ColorSecondary, 1), FogParams.Channel(fog.ColorSecondary, 2)];

        // `GetFogColorTransition` (`:1503-1518`): `>=`, where the start and end ask `>`.
        if (fog.LerpTime >= curtime)
        {
            float percent = 1.0f - ((fog.LerpTime - curtime) / fog.Duration);
            TransitionColor(percent, primary, fog.ColorPrimaryLerpTo);
            TransitionColor(percent, secondary, fog.ColorSecondaryLerpTo);
        }

        if (fog.Blend)
        {
            fog = fog with { DirPrimary = Normalized(fog.DirPrimary) };
        }

        (float red, float green, float blue) = Color(fog, primary, secondary, eye);
        float start = Lerped(fog, fog.Start, fog.StartLerpTo, curtime);
        float end = Lerped(fog, fog.End, fog.EndLerpTo, curtime);
        return new SceneFog(start, end, red, green, blue, fog.MaxDensity, fog.Radial);
    }

    /// <summary>
    /// What `Enable3dSkyboxFog` sets (`viewrender.cpp:4806-4837`) from the player's `m_skybox3d.fog`, read as it stands with no
    /// transition or lerp: `GetSkyboxFogColor`'s blend (`:1729-1786`), `start`, `end`, `maxdensity`, `radial`.
    /// </summary>
    /// <param name="sky">`m_skybox3d.fog` as received.</param>
    /// <param name="eye">The local player's `EyeAngles()`.</param>
    /// <returns>The fog, or null when `enable` is off.</returns>
    /// <remarks>
    /// The blend writes the normalised `dirPrimary` back into the player's `m_skybox3d.fog` (`:1766-1768`), where it stays
    /// until the wire writes the property again (<see cref="SkyReceived"/>): `sky.DirPrimary` is not read.
    /// </remarks>
    public SceneFog? Sky(FogParams sky, (float Pitch, float Yaw) eye)
    {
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
        return Set(new SceneFog(sky.Start, sky.End, red, green, blue, sky.MaxDensity, sky.Radial));
    }

    /// <summary>
    /// The wire's write of `m_skybox3d.fog.dirPrimary` (`RecvPropVector`, `c_baseplayer.cpp:193`), as the packet carrying it
    /// is read, whether or not anything is drawn: it replaces the held direction, changed or not (an entering entity's
    /// baseline writes every field).
    /// </summary>
    /// <param name="direction">The direction as received.</param>
    public void SkyReceived((float X, float Y, float Z) direction) => _skyDirection = direction;

    /// <summary>
    /// A new player's state (`fogplayerparams_t()`, `playernet_vars.h:77-87`, over a zeroed entity). The held sky direction
    /// is not reset: the enter that creates the player has already written it (<see cref="SkyReceived"/>).
    /// </summary>
    private void Reset()
    {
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

    /// <summary>
    /// `SetR`/`SetG`/`SetB( byte )` (`networkvar.h:388`): MSVC x64 takes a float to an `unsigned char` by `cvttss2si` to an
    /// int, truncating toward zero, and keeps its low byte, so -5.5 stores 251. C# leaves a float to `byte` outside 0..255
    /// unspecified in an unchecked context (net10 x64 happened to give 251, observed). Float to int truncates as
    /// `cvttss2si` does within the int's range, and int to `byte` keeps the low byte; beyond ±2^31 the two differ (.NET
    /// saturates, `cvttss2si` gives 0x80000000), which a blend of bytes reaches only at a scale past eight million (a duration of microseconds against a curtime
    /// seconds off): not handled. Alpha kept.
    /// </summary>
    private static uint WithRgb(uint color, float red, float green, float blue) =>
        (color & 0xFF000000u) | LowByte(red) | (LowByte(green) << 8) | (LowByte(blue) << 16);

    private static uint LowByte(float value) => unchecked((uint)(byte)(int)value);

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

    /// <summary>`GetFogStart`/`GetFogEnd`'s lerp (`:1585-1655`): toward the target while `lerptime > curtime`.</summary>
    private static float Lerped(in FogParams fog, float value, float lerpTo, float curtime) =>
        fog.LerpTime > curtime && value != lerpTo
            ? value + ((lerpTo - value) * (1.0f - ((fog.LerpTime - curtime) / fog.Duration)))
            : value;

    /// <summary>
    /// `GetFogColor`'s mix (`:1548-1581`): with `blend`, primary and secondary by `0.5 * forward · dirPrimary + 0.5`, a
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
