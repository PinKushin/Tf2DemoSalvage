using System;
using System.Numerics;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The local player's third-person camera, stepped where the host's frame calls it (B1042).</summary>
public sealed partial class DemoHost
{
    private const string CheatsConVar = "sv_cheats", KartDistanceConVar = "tf_halloween_kart_cam_dist";

    /// <summary>`TF_COND_TAUNTING`'s camera and its like, copied with the host: a seek into a taunt draws what playing there draws.</summary>
    private readonly TauntCamera _tauntCamera = new();

    // What `OnDataChanged` last saw of the local player: `m_iOldPlayerClass`, `m_iOldSpawnCounter` and the conditions its hooks are
    // diffed against. A new entity's are 0.
    private (ClientEntity? Player, int Class, int SpawnCounter, PlayerConditions Conditions) _cameraSeen;

    /// <summary>
    /// The local player's view as his third-person camera makes it this frame, or null while it is his eyes' own. SourceTV's local
    /// player is the spectator, whose view is `HLTVCamera()`'s (`view.cpp:660-663`), so there it is always null.
    /// </summary>
    public TauntCameraView? ThirdPersonView => _tauntCamera.View;

    /// <summary>`input->CAM_Think()` (`cdll_client_int.cpp:2179`), then `SetUpViews`' `CalcView` and `OverrideView` (`view.cpp:676`, `:704`).</summary>
    private void StepCamera()
    {
        RecorderEyes = null;
        if (_isSourceTv || Entities is not { } list)
        {
            Shake = default;
            return;
        }

        ClientEntity? local = list.Get(_playerSlot + 1);
        TauntCameraInput input = CameraInput(list, local);
        _tauntCamera.Follow(local, input);
        if (local is null)
        {
            Shake = default;
            return;
        }

        bool wasOut = _tauntCamera.IsThirdPerson;
        _tauntCamera.ReceiveMatchSummary(input);
        _tauntCamera.Think(input);
        _tauntCamera.CalcView(input);
        SwitchedView(local, wasOut);
        RecorderEyes = CalcPlayerView(list, local);

        // While he observes nothing calls `CalcShake`, so what it last left stays, as in the engine.
        Shake = (_eyes.Shakes.Offset, _eyes.Shakes.Angle);
    }

    /// <summary>What his eyes keep between frames, copied with the host as the taunt camera is.</summary>
    private RecorderEyes _eyes = new();

    /// <summary>
    /// The recorder's own eyes this frame (B1106): `C_BasePlayer::CalcView`'s `CalcPlayerView`, before `OverrideView`. Null for SourceTV, and
    /// while he observes, when the view is `CalcObserverView`'s.
    /// </summary>
    public EyeView? RecorderEyes { get; private set; }

    /// <summary>`vieweffects`' shake as the last view left it, a tenth of which `CalcViewModelView` gives the hands (`baseviewmodel_shared.cpp:414`).</summary>
    public (Vector3 Offset, float Angle) Shake { get; private set; }

    /// <summary>The recorder's `GetPunchAngle()` as this frame shows it.</summary>
    public Vector3 RecorderPunch =>
        !_isSourceTv && Entities?.Get(_playerSlot + 1) is { } local ? new Vector3(local.ShownPunch[0], local.ShownPunch[1], local.ShownPunch[2]) : default;

    /// <summary>`CBasePlayer::CalcPlayerView` on him, or null where another view is his.</summary>
    /// <remarks>His feet are the demo player's `SetViewOrigin`, the recorded place interpolated to this frame, and not his entity's own origin.</remarks>
    private EyeView? CalcPlayerView(ClientEntityList list, ClientEntity local)
    {
        const int NoClip = 8, None = 0; // MOVETYPE_NOCLIP, MOVETYPE_NONE

        if (Viewpoint is not { } viewpoint || local.ViewOffsetZ is null || Observes(local))
        {
            return null;
        }

        bool stands = local.GroundEntity is { } ground && (ground == 0 || list.Get(ground) is { MoveType: None });
        return _eyes.CalcPlayerView(new RecorderEyesInput(
            new Vector3(viewpoint.Origin.X, viewpoint.Origin.Y, viewpoint.Origin.Z),
            local.Origin[2],
            local.ShownViewOffset[0],
            ClientEntityList.EyeAngles(local, list.LocalViewAngles))
        {
            PunchAngle = RecorderPunch,
            AbsAngles = (local.Angles[0], local.Angles[1], local.Angles[2]),
            AbsVelocity = local.AbsVelocity,
            NoClip = local.MoveType == NoClip,
            StandsStill = stands,
            SmoothStairs = _conVars.GetBool("smoothstairs"),
            RollAngle = _conVars.Number("sv_rollangle"),
            RollSpeed = _conVars.Number("sv_rollspeed"),
            CurTime = CurTime,
            FrameTime = FrameTime,
        });
    }

    /// <summary>`GetObserverMode()` past `OBS_MODE_NONE`.</summary>
    private bool Observes(ClientEntity local) =>
        _table is not null && _table.TryGet(local.Index, out EntityState? state) && state.ObserverMode() is > ObserverModes.None;

    /// <summary>
    /// `C_TFPlayer::OnDataChanged`'s camera, in its order (`c_tf_player.cpp:4455-4589`): the taunt item's distances, a new class, a
    /// respawn, then the conditions a kart and a ghost hang off.
    /// </summary>
    /// <param name="itemChanged">Whether `UpdateTauntItem` ran for him.</param>
    private void CameraDataChanged(bool itemChanged)
    {
        if (_isSourceTv || Entities is not { } list || list.Get(_playerSlot + 1) is not { } local)
        {
            return;
        }

        bool wasOut = _tauntCamera.IsThirdPerson;
        TauntCameraInput input = CameraInput(list, local);
        (ClientEntity? player, int oldClass, int oldSpawn, PlayerConditions old) = _cameraSeen;
        if (!ReferenceEquals(player, local))
        {
            (oldClass, oldSpawn, old) = (0, 0, default);
        }

        if (itemChanged && ClientEntityList.ParsedTauntItem(local) is { } item && list.ItemTauntCamera?.Invoke(item) is { } distances)
        {
            _tauntCamera.TakeItemDistances(distances.Back, distances.Up);
        }

        if (local.PlayerClass != oldClass)
        {
            _tauntCamera.SetAppropriate(input);
        }

        if (local.SpawnCounter != oldSpawn)
        {
            _tauntCamera.HandleTaunting(input);
            _tauntCamera.SetAppropriate(input);
        }

        if (local.Conditions.Has(PlayerConditions.HalloweenGhostMode) && !old.Has(PlayerConditions.HalloweenGhostMode))
        {
            _tauntCamera.SetAppropriate(input);
        }

        if (local.Conditions.Has(PlayerConditions.HalloweenKart) && !old.Has(PlayerConditions.HalloweenKart))
        {
            _tauntCamera.SetTargets(input.Number(KartDistanceConVar), 0f);
        }

        _cameraSeen = (local, local.PlayerClass, local.SpawnCounter, local.Conditions);
        SwitchedView(local, wasOut);
    }

    /// <summary>The `CalcView`s the HUD's flag arrows make as they paint, after the view is drawn (<see cref="ClientEntityList.PaintedCalcViews"/>).</summary>
    private void PaintCamera()
    {
        PaintCompasses();
        _cameraTrace = null;
    }

    private void PaintCompasses()
    {
        if (_isSourceTv || Entities is not { } list || list.Get(_playerSlot + 1) is not { } local)
        {
            return;
        }

        bool wasOut = _tauntCamera.IsThirdPerson;
        int painted = list.PaintedCalcViews?.Invoke(this) ?? 0;
        TauntCameraInput input = painted > 0 ? CameraInput(list, local) : default;
        for (int arrow = 0; arrow < painted; arrow++)
        {
            _tauntCamera.HandleTaunting(input);

            // The whole `CalcView`, whose answer the arrow alone reads: his stairs and his shakes step again.
            _ = CalcPlayerView(list, local);
        }

        SwitchedView(local, wasOut);
    }

    /// <summary>
    /// `C_TFPlayer::ThirdPersonSwitch`'s `UpdateModelIndex` on the weapon he holds (`c_tf_player.cpp:9861-9864`, `:9952-9957`): in third person
    /// it is its world model, whether or not a packet brings it.
    /// </summary>
    private void SwitchedView(ClientEntity local, bool wasOut)
    {
        if (wasOut == _tauntCamera.IsThirdPerson || _table is null || Props is not { Weapons.Step: not null } props ||
            Entities?.Install?.Invoke() is not { } install || local.ActiveWeapon is not { } held ||
            Entities.Get(held) is not { IsTfWeapon: true } weapon || !_table.TryGet(held, out EntityState? state))
        {
            return;
        }

        int? owner = _table.Resolve(state.WeaponOwnerHandle());
        bool firstPerson = InFirstPerson(owner);
        WeaponCall call = new(state, weapon, owner, firstPerson, WeaponContextFor(install));
        string? model = props.Weapons.BeforeLatch(ref call);
        if (firstPerson)
        {
            // Back in his eyes it takes its view model again. What a world view draws is asked anew: the taunt that held a prop is over.
            _ = props.Weapons.AfterUpdate(ref call);
        }
        else
        {
            weapon.Sequence = 0;
            weapon.FirstPersonWorldModel = null;
        }

        if (model is not null && model != weapon.ClientModelIndex)
        {
            weapon.ClientModelIndex = model;
            weapon.ModelPath = model;
            Entities.SetModelPointer(weapon, CurTime);
        }
    }

    /// <summary>`InFirstPersonView()` of a weapon's owner (`c_baseplayer.cpp:1919-1986`), the local player's camera included.</summary>
    private bool InFirstPerson(int? owner) =>
        !_tauntCamera.IsThirdPerson && TfWeaponModels.OwnerInFirstPerson(owner, _table!, _playerSlot, _isSourceTv);

    /// <summary>`sv_cheats`: the watcher's console holds the one there is, the server's sets among them (B1071); with no word there, the server's.</summary>
    /// <param name="watcher">The watcher's ConVars by name.</param>
    /// <returns>Whether cheats are on.</returns>
    internal bool CheatsOn(Func<string, string?>? watcher) =>
        watcher?.Invoke(CheatsConVar) is { } held ? ConVarNumber.GetBool(held) : _conVars.GetBool(CheatsConVar);

    private TauntCameraInput CameraInput(ClientEntityList list, ClientEntity? local)
    {
        SceneGameRules rules = Frame?.Rules ?? SceneGameRules.Unsent;
        TauntCameraInput input = new(
            Alive: local is { LifeState: 0 },
            local?.Conditions ?? default,
            ControlStunned: local is not null && ClientEntityList.IsControlStunned(local, local.Conditions),
            Loser: local is not null && list.IsLoser(local, local.Conditions),
            ReadyToHighFive: local is { ReadyToHighFive: true },
            ForceTauntCam: local?.ForceTauntCam ?? 0,
            local is null ? default : new Vector3(local.Origin[0], local.Origin[1], local.Origin[2] + local.ShownViewOffset[0]),
            (list.EngineViewAngles.Pitch, list.EngineViewAngles.Yaw),
            CurTime,
            FrameTime)
        {
            Medieval = rules.Medieval,
            ShowMatchSummary = rules.ShowMatchSummary,
            Cheats = CheatsOn(list.ClientConVars),
            ConVars = list.ClientConVars,
        };

        // Made only for a camera that is out or about to be, and once a frame: every other frame of a demo traces nothing.
        return _tauntCamera.IsThirdPerson || TauntCamera.Starts(input) ? input with { Trace = _cameraTrace ??= list.CameraTrace?.Invoke(this) } : input;
    }

    /// <summary>What stops the camera this frame. Null between frames: it holds this host, which a snapshot's copy is not.</summary>
    private TauntCameraTrace? _cameraTrace;
}
