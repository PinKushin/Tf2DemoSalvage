using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

// Valve's own exact comparisons, ported as written: a distance that has reached its target, an offset that has reached its goal.
#pragma warning disable S1244

/// <summary>What <see cref="TauntCamera"/> reads of the local player, the rules and the watcher in one step.</summary>
/// <param name="Alive">`IsAlive()`.</param>
/// <param name="Conditions">`m_Shared`'s conditions.</param>
/// <param name="ControlStunned">`m_Shared.IsControlStunned()`.</param>
/// <param name="Loser">`m_Shared.IsLoser()`.</param>
/// <param name="ReadyToHighFive">`m_bIsReadyToHighFive`.</param>
/// <param name="ForceTauntCam">`m_nForceTauntCam`.</param>
/// <param name="Eye">`GetLocalOrigin() + GetViewOffset()`.</param>
/// <param name="ViewAngles">`engine->GetViewAngles`, pitch and yaw.</param>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="FrameTime">`gpGlobals->frametime`.</param>
public readonly record struct TauntCameraInput(
    bool Alive,
    PlayerConditions Conditions,
    bool ControlStunned,
    bool Loser,
    bool ReadyToHighFive,
    int ForceTauntCam,
    Vector3 Eye,
    (float Pitch, float Yaw) ViewAngles,
    float CurTime,
    float FrameTime)
{
    /// <summary>`TFGameRules()->IsInMedievalMode()`.</summary>
    public bool Medieval { get; init; }

    /// <summary>`TFGameRules()->ShowMatchSummary()`.</summary>
    public bool ShowMatchSummary { get; init; }

    /// <summary>`sv_cheats`.</summary>
    public bool Cheats { get; init; }

    /// <summary>The watcher's ConVars by name, null where unset; null for every default.</summary>
    public Func<string, string?>? ConVars { get; init; }

    /// <summary>How far a hull gets through the world; null for no map, where it gets all the way.</summary>
    public TauntCameraTrace? Trace { get; init; }

    /// <summary>`AllowThirdPersonCamera()` (`tf_gamerules.h:703`).</summary>
    internal bool AllowsThirdPerson => Medieval || ShowMatchSummary;

    /// <summary>A ConVar's `GetFloat()`.</summary>
    internal float Number(string name) =>
        ConVars?.Invoke(name) is { } set ? ConVarNumber.GetFloat(set) : EngineConVars.ByName(name).Number;

    /// <summary>A ConVar's `GetBool()`.</summary>
    internal bool IsOn(string name) => ConVarNumber.GetBool(ConVars?.Invoke(name) ?? EngineConVars.ByName(name).Default);
}

/// <summary>`UTIL_TraceHull` for the taunt camera.</summary>
/// <param name="from">The start.</param>
/// <param name="to">The end.</param>
/// <param name="half">Half the hull's side.</param>
/// <param name="debris">Whether it is of `COLLISION_GROUP_DEBRIS`, and not `COLLISION_GROUP_NONE`.</param>
/// <returns>`trace.fraction`.</returns>
public delegate float TauntCameraTrace(Vector3 from, Vector3 to, float half, bool debris);

/// <summary>The local player's view as his third-person camera leaves it (`ClientModeShared::OverrideView`).</summary>
/// <param name="Offset">What is added to the eye.</param>
/// <param name="Angles">The view's angles; `ROLL` is 0.</param>
public readonly record struct TauntCameraView(Vector3 Offset, (float Pitch, float Yaw, float Roll) Angles);

/// <summary>
/// TF2's third-person camera while the local player taunts, is stunned, has lost, or is changed by a Halloween spell (B1042):
/// `C_TFPlayer::HandleTaunting` and `TauntCamInterpolation` (`c_tf_player.cpp:5677-5791`), `CInput`'s camera
/// (`in_camera.cpp:237-711`) and `CThirdPersonManager` (`cam_thirdperson.cpp`).
/// </summary>
/// <remarks>
/// <para>
/// **Engine state, stepped once for each call the engine makes**: <see cref="Think"/> is `CAM_Think`, <see cref="CalcView"/> is
/// `CalcView` and `OverrideView`, and <see cref="HandleTaunting"/> alone is what a painted flag arrow adds
/// (`CTFArrowPanel::GetAngleRotation`, `tf_hud_flagstatus.cpp:180`, calls `CalcView` again), so on a map with two flags the
/// camera leaves three times as fast.
/// </para>
/// <para>
/// **`tf_tauntcam_speed` slides it out and not back.** The way back is `clamp( cur, cur, 0 )`, whose maximum is below its minimum,
/// and `clamp` (`mathlib.h:130`) then answers the maximum: the camera is in his head in one step. Measured in TF2's own film.
/// </para>
/// <para>
/// **Left out, since a demo's watcher cannot reach it**: `cl_thirdperson` (`FCVAR_DEVELOPMENTONLY`), the `thirdperson` command, the
/// camera keys and the mouse. So `WantToUseGameThirdPerson()` is false. `m_flUpOffset` is 0 as in the first level a TF2 plays;
/// `CThirdPersonManager::Init`, at a level's end, makes it 25 for every later one, so there TF2's camera is that much higher.
/// </para>
/// </remarks>
public sealed class TauntCamera
{
    /// <summary>`TF_TAUNTCAM_HULL_MAX` (`c_tf_player.cpp:5529`).</summary>
    private const float TauntHull = 9f;

    /// <summary>`CAM_HULL_OFFSET` (`cam_thirdperson.h:34`).</summary>
    private const float CameraHull = 14f;

    /// <summary>`CAM_MIN_DIST` (`cam_thirdperson.h:26`).</summary>
    private const float MinimumDistance = 30f;

    /// <summary>`CAMERA_OFFSET_LERP_TIME` and `CAMERA_UP_OFFSET_LERP_TIME` (`cam_thirdperson.h:37-38`).</summary>
    private const float LerpTime = 0.5f, UpLerpTime = 0.25f;

    /// <summary>`m_TauntCameraData.m_flLag` (`c_tf_player.cpp:5561`).</summary>
    private const float TauntLag = 1f;

    // `C_TFPlayer`'s, zeroed with a new entity (`c_baseentity.cpp:3835`).
    private ClientEntity? _player;
    private bool _wasTaunting;
    private bool _interpolating;
    private float _targetDistance;
    private float _targetUp;
    private float _distance;
    private float _up;

    // `m_TauntCameraData.m_flDist`, and whether `CInput::m_pCameraThirdData` points at it.
    private float _dataDistance;
    private bool _hasData;

    // `CInput::m_fCameraInThirdPerson`.
    private bool _thirdPerson;

    // `g_ThirdPersonManager`, a global: zero until the level ends.
    private (float Pitch, float Yaw, float Distance) _offsetAngles;
    private Vector3 _desired;
    private float _fraction;
    private float _upFraction;
    private float _targetFraction;
    private float _targetUpFraction;
    private float _lerpTime;
    private float _upLerpTime;
    private bool _overriding;
    private bool _forced;

    private bool _matchSummary;

    /// <summary>`input->CAM_IsThirdPerson()` as it stands now.</summary>
    public bool IsThirdPerson => _thirdPerson;

    /// <summary>The view the last <see cref="CalcView"/> made of the eyes, or null for the eyes' own.</summary>
    public TauntCameraView? View { get; private set; }

    /// <summary>
    /// `C_TFPlayer::UpdateOnRemove` (`c_tf_player.cpp:4196-4206`) for a local player who is gone, whose fields go with him.
    /// </summary>
    /// <param name="player">The local player now, or null for none.</param>
    /// <param name="input">The step's input.</param>
    public void Follow(ClientEntity? player, in TauntCameraInput input)
    {
        if (ReferenceEquals(player, _player))
        {
            return;
        }

        if (_wasTaunting)
        {
            // No conditions: `SetAppropriateCamera` asks the one being removed, whose Halloween spell cannot outlive him.
            TauntCameraInput last = input with { Conditions = default };
            TurnOff(last);
            FinishTurningOff(last);
        }

        _player = player;
        _wasTaunting = _interpolating = false;
        _targetDistance = _targetUp = _distance = _up = _dataDistance = 0f;
        if (player is null)
        {
            View = null;
        }
    }

    /// <summary>
    /// `RecvProxy_MatchSummary` (`tf_gamerules.cpp:1351-1365`): the summary's arrival puts the camera back, before the rules say it shows.
    /// </summary>
    /// <param name="input">The step's input.</param>
    public void ReceiveMatchSummary(in TauntCameraInput input)
    {
        if (input.ShowMatchSummary && !_matchSummary)
        {
            TauntCameraInput before = input with { ShowMatchSummary = false };
            TurnOff(before);
            FinishTurningOff(before);
        }

        _matchSummary = input.ShowMatchSummary;
    }

    /// <summary>
    /// `C_TFPlayer::SetTauntCameraTargets` (`c_tf_player.cpp:11247-11253`), which a kart calls (`tf_player_shared.cpp:5518-5520`).
    /// </summary>
    /// <param name="back">How far behind.</param>
    /// <param name="up">How far above.</param>
    public void SetTargets(float back, float up)
    {
        _targetDistance = back;
        _targetUp = up;
        _interpolating = true;
    }

    /// <summary>
    /// `ParseSharedTauntDataFromEconItemView`'s camera half (`tf_player_shared.cpp:13183-13194`): a taunt item's own distances, each only
    /// where it is not 0.
    /// </summary>
    /// <param name="back">`camera_dist`.</param>
    /// <param name="up">`camera_dist_up`.</param>
    public void TakeItemDistances(float back, float up)
    {
        _targetDistance = back != 0f ? back : _targetDistance;
        _targetUp = up != 0f ? up : _targetUp;
    }

    /// <summary>`CInput::CAM_Think` (`in_camera.cpp:237-566`), and `CAM_CameraThirdThink` (`:603-655`) while a taunt's data is set.</summary>
    /// <param name="input">The step's input.</param>
    public void Think(in TauntCameraInput input)
    {
        if (_hasData)
        {
            if (_thirdPerson)
            {
                Approach(input, 0f, 0f, _dataDistance, TauntLag);
                Position(input, _offsetAngles);
                _offsetAngles.Pitch = ClampRange180(_offsetAngles.Pitch);
                _offsetAngles.Yaw = ClampRange180(_offsetAngles.Yaw);
            }

            return;
        }

        Update(input);
        if (!_thirdPerson)
        {
            return;
        }

        // `cam_idealpitch` is what `SetAppropriateCamera` last wrote there, which is the only way here.
        float pitch = Clamp(input.Number("tf_medieval_cam_idealpitch"), input.Number("c_minpitch"), input.Number("c_maxpitch"));
        float yaw = Clamp(input.Number("cam_idealyaw"), input.Number("c_minyaw"), input.Number("c_maxyaw"));
        float distance = Clamp(input.Number("cam_idealdist"), input.Number("c_mindistance"), input.Number("c_maxdistance"));
        Approach(input, pitch, yaw, distance, input.Number("cam_ideallag"));

        if (input.IsOn("cam_collision"))
        {
            Position(input, _overriding ? _offsetAngles : (input.ViewAngles.Pitch, input.ViewAngles.Yaw, 0f));
        }
    }

    /// <summary>
    /// `C_TFPlayer::CalcView`'s camera (`c_tf_player.cpp:9586-9590`), then `ClientModeShared::OverrideView`
    /// (`clientmode_shared.cpp:434-473`), which leaves <see cref="View"/>.
    /// </summary>
    /// <param name="input">The step's input.</param>
    public void CalcView(in TauntCameraInput input)
    {
        HandleTaunting(input);
        if (!_thirdPerson)
        {
            View = null;
            return;
        }

        Vector3 distance = _desired * DistanceFraction(input.CurTime);
        (float pitch, float yaw) = _overriding ? (_offsetAngles.Pitch, _offsetAngles.Yaw) : input.ViewAngles;
        (Vector3 forward, Vector3 right, Vector3 up) = AngleVectors(pitch, yaw, 0f);
        View = new TauntCameraView((forward * -distance.X) + (right * distance.Y) + (up * distance.Z), (pitch, yaw, 0f));
    }

    /// <summary>`C_TFPlayer::HandleTaunting` (`c_tf_player.cpp:5677-5739`). Its two lists are not each other's opposite.</summary>
    /// <param name="input">The step's input.</param>
    public void HandleTaunting(in TauntCameraInput input)
    {
        bool starts = Starts(input);
        if (!_wasTaunting && starts)
        {
            _wasTaunting = true;
            TurnOn(input);
        }

        // Bonk and the Thriller keep a camera that is already out, and start none.
        bool keeps = starts || input.Conditions.Has(PlayerConditions.Phase) || input.Conditions.Has(PlayerConditions.HalloweenThriller);
        if ((!input.Alive && input.ForceTauntCam < 2) || (_wasTaunting && !keeps))
        {
            _wasTaunting = false;

            // "Clear the vcd slot." (`:5728-5729`)
            _player?.AnimState?.Slots.Reset(GestureSlot.Vcd);
            TurnOff(input);
        }

        Interpolate(input);
    }

    /// <summary>`HandleTaunting`'s first list (`c_tf_player.cpp:5684-5699`).</summary>
    /// <param name="input">The step's input.</param>
    /// <returns>Whether it names what he is in.</returns>
    internal static bool Starts(in TauntCameraInput input)
    {
        PlayerConditions conditions = input.Conditions;
        return conditions.Has(PlayerConditions.Taunting) || input.ControlStunned || input.Loser || input.ReadyToHighFive ||
            input.ForceTauntCam != 0 || conditions.Has(PlayerConditions.HalloweenBombHead) ||
            conditions.Has(PlayerConditions.HalloweenGiant) || conditions.Has(PlayerConditions.HalloweenTiny) ||
            conditions.Has(PlayerConditions.HalloweenGhostMode) || conditions.Has(PlayerConditions.HalloweenKart) ||
            conditions.Has(PlayerConditions.MeleeOnly) || conditions.Has(PlayerConditions.SwimmingCurse);
    }

    /// <summary>
    /// `SetAppropriateCamera` (`c_tf_player.cpp:422-444`): third person for as long as he is a ghost, or in medieval mode for a watcher who
    /// asked for it.
    /// </summary>
    /// <param name="input">The step's input.</param>
    public void SetAppropriate(in TauntCameraInput input)
    {
        _forced = (input.Medieval && input.IsOn("tf_medieval_thirdperson")) ||
            input.Conditions.Has(PlayerConditions.HalloweenGhostMode);
        if (_forced)
        {
            _desired = new Vector3(
                input.Number("tf_medieval_cam_idealdist"), input.Number("tf_medieval_cam_idealdistright"), input.Number("tf_medieval_cam_idealdistup"));
            ToThirdPerson(input);
        }
    }

    /// <summary>`C_TFPlayer::TurnOnTauntCam` (`c_tf_player.cpp:5540-5585`).</summary>
    private void TurnOn(in TauntCameraInput input)
    {
        if (input.ShowMatchSummary)
        {
            return;
        }

        _targetDistance = _targetDistance != 0f ? _targetDistance : input.Number("tf_tauntcam_dist");
        _distance = 0f;
        _up = 0f;
        _dataDistance = _targetDistance;
        if (!input.IsOn("tf_taunt_first_person"))
        {
            _desired = Vector3.Zero;
            _overriding = true;
            ToThirdPerson(input);
            RestartEyes();
        }

        _interpolating = true;
    }

    /// <summary>`C_TFPlayer::TurnOffTauntCam` (`c_tf_player.cpp:5597-5615`).</summary>
    private void TurnOff(in TauntCameraInput input)
    {
        if (input.ShowMatchSummary)
        {
            return;
        }

        if (!_forced)
        {
            _targetDistance = 0f;
            _dataDistance = 0f;
        }

        _overriding = false;
        if (_forced)
        {
            FinishTurningOff(input);
        }
    }

    /// <summary>`C_TFPlayer::TurnOffTauntCam_Finish` (`c_tf_player.cpp:5620-5672`).</summary>
    private void FinishTurningOff(in TauntCameraInput input)
    {
        if (input.ShowMatchSummary)
        {
            return;
        }

        ToFirstPerson();
        RestartEyes();
        _hasData = false;
        _offsetAngles = default;

        // "Force the feet to line up with the view direction post taunt." (`:5652-5657`)
        _player?.AnimState?.ForceAimYaw();
        _interpolating = false;
        SetAppropriate(input);
    }

    /// <summary>`UpdateKillStreakEffects( m_Shared.GetStreak( kTFStreak_Kills ) )` as the camera goes out and comes back (`:5576`, `:5642`).</summary>
    private void RestartEyes()
    {
        if (_player is { KillStreakEyes: { } eyes })
        {
            eyes.CameraSwitched(_player);
        }
    }

    /// <summary>`C_TFPlayer::TauntCamInterpolation` (`c_tf_player.cpp:5745-5791`).</summary>
    private void Interpolate(in TauntCameraInput input)
    {
        if (!_interpolating)
        {
            return;
        }

        float step = input.FrameTime * input.Number("tf_tauntcam_speed");
        _distance = Toward(_distance, _targetDistance, step);
        _up = Toward(_up, _targetUp, step);

        (Vector3 forward, Vector3 _, Vector3 up) = AngleVectors(_offsetAngles.Pitch, _offsetAngles.Yaw, 0f);
        float fraction = input.Trace?.Invoke(input.Eye, input.Eye - (forward * _distance) + (up * _up), TauntHull, debris: true) ?? 1f;
        if (fraction < 1f)
        {
            _distance *= fraction;
        }

        _hasData = true;
        _offsetAngles.Distance = _distance;
        _desired = new Vector3(_distance, 0f, _up);

        if (_distance == _targetDistance && _up == _targetUp && _targetDistance == 0f)
        {
            FinishTurningOff(input);
        }
    }

    /// <summary>One of the two distances' step, `clamp( cur, cur, target )` and all.</summary>
    private static float Toward(float current, float target, float step)
    {
        if (current == target)
        {
            return current;
        }

        float moved = current + (target - current < 0f ? -step : step);
        return Clamp(moved, moved, target);
    }

    /// <summary>`CInput::CAM_ToThirdPerson` (`in_camera.cpp:676-690`).</summary>
    private void ToThirdPerson(in TauntCameraInput input)
    {
        if (!_thirdPerson)
        {
            _thirdPerson = true;
            _offsetAngles = (input.ViewAngles.Pitch, input.ViewAngles.Yaw, MinimumDistance);
        }
    }

    /// <summary>`CInput::CAM_ToFirstPerson` (`in_camera.cpp:698-711`).</summary>
    private void ToFirstPerson()
    {
        _desired = Vector3.Zero;
        _thirdPerson = false;
    }

    /// <summary>`CThirdPersonManager::Update` (`cam_thirdperson.cpp:72-100`).</summary>
    private void Update(in TauntCameraInput input)
    {
        if (!input.Cheats && !input.AllowsThirdPerson)
        {
            if (_thirdPerson)
            {
                ToFirstPerson();
            }

            return;
        }

        if (_overriding || _thirdPerson == _forced || !input.AllowsThirdPerson)
        {
            return;
        }

        if (_forced)
        {
            // `::CAM_ToThirdPerson` (`in_camera.cpp:59-75`).
            _desired = new Vector3(input.Number("cam_idealdist"), input.Number("cam_idealdistright"), input.Number("cam_idealdistup"));
            _overriding = true;
            ToThirdPerson(input);
        }
        else if (!(input.Conditions.Has(PlayerConditions.Phase) || input.Conditions.Has(PlayerConditions.Taunting) || input.ControlStunned ||
            input.Conditions.Has(PlayerConditions.HalloweenGhostMode)))
        {
            // `::CAM_ToFirstPerson` (`:100-118`), where `CanUseFirstPersonCommand` (`c_tf_player.cpp:10329-10344`) allows it.
            ToFirstPerson();
        }
    }

    /// <summary>`CAM_Think` and `CAM_CameraThirdThink`'s move "towards" the ideal, by a share of the way each frame whatever its length.</summary>
    private void Approach(in TauntCameraInput input, float pitch, float yaw, float distance, float lag)
    {
        float share = MathF.Max(1f, 1f + lag);
        (float viewPitch, float viewYaw) = input.ViewAngles;
        if (_offsetAngles.Pitch - viewPitch != pitch)
        {
            _offsetAngles.Pitch = MoveToward(_offsetAngles.Pitch, pitch + viewPitch, share);
        }

        if (_offsetAngles.Yaw - viewYaw != yaw)
        {
            _offsetAngles.Yaw = MoveToward(_offsetAngles.Yaw, yaw + viewYaw, share);
        }

        _offsetAngles.Distance = MathF.Abs(_offsetAngles.Distance - distance) < 2f
            ? distance
            : _offsetAngles.Distance + ((distance - _offsetAngles.Distance) / share);
    }

    /// <summary>
    /// `CThirdPersonManager::PositionCamera` (`cam_thirdperson.cpp:146-208`). The third angle is the distance, which `AngleVectors`
    /// takes for a roll: Valve's, and it turns which way "up" is for the trace.
    /// </summary>
    private void Position(in TauntCameraInput input, (float Pitch, float Yaw, float Roll) angles)
    {
        (Vector3 forward, Vector3 right, Vector3 up) = AngleVectors(angles.Pitch, angles.Yaw, angles.Roll);
        Vector3 back = input.Eye - (forward * _desired.X);
        float fraction = input.Trace?.Invoke(input.Eye, back + (right * _desired.Y) + (up * _desired.Z), CameraHull, debris: false) ?? 1f;
        if (fraction != _targetFraction)
        {
            _lerpTime = input.CurTime;
        }

        _targetFraction = fraction;
        _targetUpFraction = 1f;
        if (_targetFraction < _fraction)
        {
            _fraction = _targetFraction;
            _lerpTime = input.CurTime;
        }

        if (fraction >= 1f)
        {
            return;
        }

        float straight = input.Trace!(input.Eye, back, CameraHull, debris: false);
        if (straight == 1f)
        {
            return;
        }

        if (straight != _targetUpFraction)
        {
            _upLerpTime = input.CurTime;
        }

        _targetUpFraction = straight;
        if (_targetUpFraction < _upFraction)
        {
            _upFraction = straight;
            _upLerpTime = input.CurTime;
        }
    }

    /// <summary>`CThirdPersonManager::GetDistanceFraction` (`cam_thirdperson.cpp:115-144`).</summary>
    private Vector3 DistanceFraction(float curtime)
    {
        if (_overriding)
        {
            return new Vector3(_targetFraction);
        }

        float at = Math.Clamp((curtime - _lerpTime) / LerpTime, 0f, 1f);
        float fraction = _fraction + ((_targetFraction - _fraction) * at);
        if (at == 1f)
        {
            _fraction = _targetFraction;
        }

        at = Math.Clamp((curtime - _upLerpTime) / UpLerpTime, 0f, 1f);
        float upFraction = 1f - (_upFraction + ((_targetUpFraction - _upFraction) * at));
        if (at == 1f)
        {
            _upFraction = _targetUpFraction;
        }

        return new Vector3(fraction, fraction, upFraction);
    }

    /// <summary>`MoveToward` (`in_camera.cpp:192-226`): a share of the way by the shorter turn, the rest once within a degree, in 0 to 360.</summary>
    private static float MoveToward(float current, float goal, float lag)
    {
        if (current != goal)
        {
            if (MathF.Abs(current - goal) > 180f)
            {
                current += current < goal ? 360f : -360f;
            }

            current = MathF.Abs(current - goal) > 1f ? current + ((goal - current) / lag) : goal;
        }

        if (current < 0f)
        {
            return current + 360f;
        }

        return current >= 360f ? current - 360f : current;
    }

    /// <summary>`ClampRange180` (`in_camera.cpp:571-581`).</summary>
    private static float ClampRange180(float value)
    {
        if (value >= 180f)
        {
            return value - 360f;
        }

        return value <= -180f ? value + 360f : value;
    }

    /// <summary>`clamp` (`mathlib.h:130`): the maximum where it is below the minimum.</summary>
    private static float Clamp(float value, float minimum, float maximum) =>
        maximum < minimum ? maximum : MathF.Min(MathF.Max(value, minimum), maximum);

    /// <summary>`AngleVectors`: `AngleMatrix`'s columns, its second the left.</summary>
    internal static (Vector3 Forward, Vector3 Right, Vector3 Up) AngleVectors(float pitch, float yaw, float roll)
    {
        Span<float> m = stackalloc float[ValveMatrix.Length];
        ValveMatrix.AngleMatrix(pitch, yaw, roll, m);
        return (new Vector3(m[0], m[4], m[8]), new Vector3(-m[1], -m[5], -m[9]), new Vector3(m[2], m[6], m[10]));
    }
}
