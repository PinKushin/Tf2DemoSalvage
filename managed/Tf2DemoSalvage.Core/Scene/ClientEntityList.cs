using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The clocks one client frame reads.</summary>
/// <param name="CurTime">`gpGlobals->curtime`: the frame's interpolation time and the prune's clock.</param>
/// <param name="Interpolation">`GetInterpolationAmount` (`c_baseentity.cpp:5916`), the same for every variable here.</param>
/// <param name="LastTimeStamp">
/// `engine->GetLastTimeStamp()`, the last server tick received, in seconds. `g_flLastPacketTimestamp` is the same value
/// kept so the engine is not asked again (`interpolatedvar.h:46`).
/// </param>
public readonly record struct ClientFrameClock(float CurTime, float Interpolation, float LastTimeStamp);

/// <summary>One `CTFMedicCallerPanel` (B1342).</summary>
/// <param name="Caller">`m_hEntity`.</param>
/// <param name="RemoveAt">`m_flRemoveAt`.</param>
/// <param name="Auto">`CALLER_TYPE_AUTO`: he is hurt, and did not call himself (<see cref="ClientMedigun.UpdateAutoCallers"/>).</param>
public readonly record struct MedicCaller(int Caller, float RemoveAt, bool Auto = false);

/// <summary>
/// The client's entity list and the two lists `C_BaseEntity` keeps for interpolation, `g_InterpolationList` and
/// `g_TeleportList` (`c_baseentity.cpp:6282-6313`): what a packet's entity update does to an entity's history, and what
/// a drawn frame does to every entity on the list (D283 subscriber 2).
/// </summary>
/// <remarks>
/// A packet calls <see cref="PreDataUpdate"/> for an entity, writes the wire's fields into it, then calls
/// <see cref="PostDataUpdate"/>, in that order (`CL_PreprocessEntities`, `CL_PostReadMessages`). A frame calls
/// <see cref="InterpolateServerEntities"/> once, then <see cref="ProcessOnDataChangedEvents"/>.
/// </remarks>
/// <param name="alwaysInterpolates">
/// More entities `ShouldInterpolate()` answers true for before its base clauses; false for none. The engine's own, the
/// view entity and the overrides, are the list's (<see cref="ShouldInterpolate"/>): a test states a listing with this.
/// </param>
/// <param name="modelFacts">
/// A model's studio header, which `OnNewModel` reads (`c_baseanimating.cpp:1021-1189`); null for a path with none, and for
/// every path when no install is given, which is the engine's `GetModelPtr()` null.
/// </param>
public sealed partial class ClientEntityList(Func<ClientEntity, bool> alwaysInterpolates, Func<string, ModelFacts?>? modelFacts = null)
{
    private readonly Dictionary<int, ClientEntity> _entities = [];

    // ponytail: List.Remove is linear in the list's length; the engine's CUtlLinkedList removes in constant time. A
    // match holds a few hundred interpolating entities, so a linked list waits until a measurement shows the cost.
    private readonly List<ClientEntity> _interpolationList = [];
    private readonly List<ClientEntity> _teleportList = [];

    /// <summary>`g_ClientSideAnimationList`, in its order (`c_baseanimating.cpp:149`).</summary>
    private readonly List<ClientEntity> _clientSideAnimationList = [];

    /// <summary>`g_InterpolationList`, in its order.</summary>
    public IReadOnlyList<ClientEntity> InterpolationList => _interpolationList;

    /// <summary>`g_TeleportList`, in its order.</summary>
    public IReadOnlyList<ClientEntity> TeleportList => _teleportList;

    /// <summary>The entity at an index, or null.</summary>
    /// <param name="index">The entity index.</param>
    /// <returns>The entity.</returns>
    public ClientEntity? Get(int index) => _entities.GetValueOrDefault(index);

    /// <summary>`render->GetViewEntity()`: the player slot's entity from `svc_ServerInfo`, then each `svc_SetView`'s.</summary>
    public int ViewEntity { get; set; }

    /// <summary>`cl_interp_all` (`c_baseentity.cpp:62-77`), the watcher's: an entity done interpolating stays listed.</summary>
    public bool InterpolateAll { get; set; }

    /// <summary>
    /// A player class's `GetPlayerClassData( iClass )->GetModelName()`, which only the install's class scripts answer; null
    /// for no install, when no player is named a model (`C_TFPlayer::ValidateModelIndex`).
    /// </summary>
    public Func<int, string?>? ClassModel { get; init; }

    /// <summary>The install's class scripts, asked per event as <see cref="ClassModel"/> is; null for none.</summary>
    public Func<IClassAnimationScripts?>? ClassScripts { get; init; }

    /// <summary>Every player's anim state memory that `DoAnimationEvent` writes: the jump, the air walk, the gestures.</summary>
    public PlayerGestureFeed Gestures { get; } = new();

    /// <summary>
    /// `C_TEPlayerAnimEvent::PostDataUpdate` (`c_tf_player.cpp`), as `CL_FireEvents` runs it: `DoAnimationEvent` for a TF
    /// player who is not dormant, except the stun, pass-time and CYOA PDA events, which the client plays itself.
    /// </summary>
    /// <param name="effect">The decoded `CTEPlayerAnimEvent`.</param>
    /// <param name="table">The entity state as received, which `DoAnimationEvent` reads off the player.</param>
    /// <param name="curTime">`gpGlobals->curtime` as it fires.</param>
    /// <param name="alwaysLoser">The server's `tf_always_loser.GetBool()`, which `IsLoser()` reads.</param>
    /// <param name="tick">The client tick it fires on, which keys a gesture's variant roll (D233).</param>
    internal void PlayerAnimEvent(DecodedTempEntity effect, EntityStateTable table, float curTime, bool alwaysLoser, long tick = 0)
    {
        (int index, int which, int data, int? serial) = PlayerGestureFeed.Fields(effect);

        // A handle names one player, not whoever has his slot now (`m_hPlayer.Get()`, `c_tf_player.cpp:461`).
        if (Get(index) is not { IsPlayer: true, IsDormant: false } target ||
            (serial is { } named && table.Resolve((named << EntityState.EdictBitCount) | index) is null) ||
            which is >= (int)Scene.PlayerAnimEvent.StunBegin and <= (int)Scene.PlayerAnimEvent.CyoaPdaEnd)
        {
            return;
        }

        GestureContext context = ClientReads.PostureOf(effect, table, alwaysLoser, ClassScripts?.Invoke());
        int restarts = Gestures.MainRestarts(index);

        // The air walk as the event reads it, before the event writes anything (`tf_playeranimstate.cpp:1141`).
        GestureContext posture = context with { InAirWalk = Gestures.InAirWalk(index) };
        Gestures.Record(PlayerGestureFeed.EventClassName, effect, curTime, context);
        ApplyMainRestarts(target, Gestures, restarts, curTime);

        // The attack, pre-fire and post-fire events send the held weapon their gesture's own activity
        // (`GetActiveWeapon()->SendWeaponAnim( iGestureActivity )`, `tf_playeranimstate.cpp:1012`, `:1128`, `:1252`).
        if ((Scene.PlayerAnimEvent)which is Scene.PlayerAnimEvent.AttackPrimary or Scene.PlayerAnimEvent.AttackPre or Scene.PlayerAnimEvent.AttackPost &&
            target.ActiveWeapon is { } held && Get(held) is { IsMinigun: true } minigun &&
            MinigunBarrel.TargetVelocity(PlayerGestureEvent.Map((Scene.PlayerAnimEvent)which, posture)?.ActivityName) is { } spun)
        {
            minigun.Barrel = minigun.Barrel with { Target = spun };
        }

        if (target.AnimState is { } animState)
        {
            Func<string, bool>? declared = target.Model?.DeclaresActivity;
            animState.DoAnimationEvent(
                target,
                (Scene.PlayerAnimEvent)which,
                posture with { NData = data },
                activity => TranslateActivity is { } translate && context.Holder is { } holder
                    ? translate(holder, activity, declared)
                    : activity,
                tick);

            // TF's own case for one in his air walk starts the gesture and leaves the rate (`tf_playeranimstate.cpp:1138-1177`).
            if (!posture.InAirWalk && (Scene.PlayerAnimEvent)which is Scene.PlayerAnimEvent.Reload or Scene.PlayerAnimEvent.ReloadLoop or Scene.PlayerAnimEvent.ReloadEnd)
            {
                animState.Slots.Layers[(int)GestureSlot.AttackAndReload].PlaybackRate = ReloadRate(target);
            }

            ActOnFired(curTime);
        }
    }

    /// <summary>How fast a reload's body is played: one over what the weapon's reload takes of its usual time (`multiplayer_animstate.cpp:189-205`, B1378).</summary>
    /// <param name="player">Who reloads.</param>
    /// <returns>`m_flPlaybackRate`.</returns>
    internal float ReloadRate(ClientEntity player)
    {
        float time = 1f;

        if (ActiveWeaponOf(player) is { } weapon)
        {
            time = WeaponHook(weapon, "mult_reload_time", time);
            time = WeaponHook(weapon, "mult_reload_time_hidden", time);
            time = WeaponHook(weapon, "fast_reload", time);
        }

        return time > 0f ? Math.Clamp(1f / time, -4f, 12f) : time;
    }

    /// <summary>
    /// `CMultiPlayerAnimState::RestartMainSequence` (`multiplayer_animstate.cpp:787-795`) for each call the feed counted since
    /// <paramref name="before"/>: `m_flAnimTime = gpGlobals->curtime`, `SetCycle( 0 )`. The feed counts the calls;
    /// the cycle restarts as the anim state's call returns.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="gestures">The feed that counted.</param>
    /// <param name="before">The count before the anim state's call.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    internal static void ApplyMainRestarts(ClientEntity player, PlayerGestureFeed gestures, int before, float curTime)
    {
        if (gestures.MainRestarts(player.Index) != before)
        {
            player.AnimTime = curTime;
            player.Cycle[0] = 0f;
        }
    }

    /// <summary>
    /// `CTFPlayerAnimState::TranslateActivity` (`tf_playeranimstate.cpp:124-153`), answered by the install: the holder, the
    /// activity, and whether the player's model declares a name. Null asks the model for the untranslated activity.
    /// </summary>
    public Func<GestureHolder, string, Func<string, bool>?, string>? TranslateActivity { get; init; }

    /// <summary>The active weapon's `GetPlayerPoseParamList` (`tf_weaponbase.cpp:748-759`), answered by the install; null for none.</summary>
    public Func<GestureHolder, IReadOnlyList<(string Name, float Value)>>? WeaponPoseParameters { get; init; }

    /// <summary>The local player's entity, `IsLocalPlayer()`: the player slot from `svc_ServerInfo`, plus one.</summary>
    public int LocalPlayer { get; set; }

    /// <summary>The menus of an Engineer's and a Spy's tools that are open (<see cref="ClientBuilderTool"/>).</summary>
    public BuilderMenus BuilderMenus { get; internal set; }

    /// <summary>`g_MvMRobotImpactCount`: how many bullets have sounded on Mann vs. Machine's robots (`tf_fx_impacts.cpp:21`, B1338).</summary>
    public int RobotImpacts { get; set; }

    /// <summary>`g_MvMTankImpactCount` (`:22`).</summary>
    public int TankImpacts { get; set; }

    /// <summary>
    /// The signs that stand of those who called while the local player was a living Medic, in order: each `CTFMedicCallerPanel` with its
    /// `m_hEntity` and `m_flRemoveAt` (c_tf_player.cpp:8184-8193, B1342). Never changed in place, so a host's copy keeps its own.
    /// </summary>
    public IReadOnlyList<MedicCaller> MedicCallers { get; internal set; } = [];

    /// <summary>`CTFMedicCallerPanel::OnTick`'s `MarkForDeletion()`s (tf_hud_mediccallers.cpp:260-292).</summary>
    private void ThinkMedicCallers(float curtime)
    {
        if (MedicCallers.Count == 0)
        {
            return;
        }

        ClientEntity? medic = Get(LocalPlayer);
        MedicCaller[] kept = [.. MedicCallers.Where(sign =>
            Get(sign.Caller) is { LifeState: 0 } caller && curtime <= sign.RemoveAt
            && (medic is null
                || (medic.LifeState == 0 && ActiveWeaponOf(medic)?.Weapon.HealingTarget != sign.Caller
                    && (caller.PlayerClass != LoserState.Spy || caller.Team == medic.Team
                        || (caller.Conditions.Has(PlayerConditions.Disguised) && caller.DisguiseTeam == medic.Team)))))];

        if (kept.Length != MedicCallers.Count)
        {
            MedicCallers = kept;
        }
    }

    /// <summary>
    /// `m_iShowingTeam` of the Spy's menu once `spy_pda_reset` has set it, as whose nine classes it shows (tf_hud_menu_spy_disguise.cpp:607-625); null until then,
    /// when it shows RED's. The client fires it as his own prediction takes the tool out by a command of his (tf_weapon_pda.cpp:316-329), and not where the server does.
    /// </summary>
    public int? DisguiseMenuTeam { get; set; }

    /// <summary>`snd_soundmixer` as the local player's data left it (B1019), copied with the list.</summary>
    public SoundMixerChoice SoundMixer { get; private set; }

    /// <summary>How often the client has written it, a write of the same value included: each ends what the watcher typed (B1022).</summary>
    public int SoundMixerWrites { get; private set; }

    /// <summary>Takes a write of `snd_soundmixer`.</summary>
    /// <param name="written">What <see cref="SoundMixerChoice"/> says was written, or null for nothing.</param>
    internal void WriteSoundMixer(SoundMixerChoice? written)
    {
        if (written is { } choice)
        {
            SoundMixer = choice;
            SoundMixerWrites++;
        }
    }

    /// <summary>
    /// `cl_predict->GetInt()`: `sv_client_predict` where the server's is not -1, else the client's, which TF2 forces to 1
    /// (`cdll_bounded_cvars.cpp:36-48`, `cdll_client_int.cpp:1645-1652`), so on wherever the server's is not 0.
    /// </summary>
    public bool ClientPredicts { get; set; }

    /// <summary>
    /// `CPrediction::Update` for the local player (D205, B862): asked by <see cref="RunPrediction(int, int)"/> with the tick the
    /// demo has read through, where `PerformPrediction` would run and after the original data is restored, it answers
    /// what prediction ran; null for no prediction (a SourceTV demo, or no map yet). It is handed the host's
    /// own <see cref="CommandBuffer"/>, as `CL_RunPrediction` reads `cl` (engine.dll `0x180092710`, D283 group E), and
    /// this list, whose pause and restores decide each command's frame time (B949).
    /// </summary>
    public Func<int, CommandBuffer, ClientEntityList, PredictedFrame?>? LocalPrediction { get; init; }

    /// <summary>What the client makes of each temp entity as it fires (D283 group G); null makes nothing.</summary>
    /// <remarks>Copied with the list: what it made is this client's state, and a checkpoint keeps it.</remarks>
    public ITempEntityReceiver? TempEntities { get; init; }

    /// <summary>
    /// What a swing of the local player's meets, while a host predicts (<see cref="ITempEntityReceiver.Struck"/>, B947); null outside it, and
    /// its answer null where nothing can say.
    /// </summary>
    public Func<OwnSmack, SwingStruck?>? SwingTrace { get; set; }

    /// <summary>The sounds the client's entities make each frame (D283 group G), copied with the list; null makes none.</summary>
    public IClientSounds? ClientSounds { get; init; }

    /// <summary>The decals the client holds (D283 group G), copied with the list; null keeps none.</summary>
    public IClientFrameStep? ClientDecals { get; init; }

    /// <summary>The models the client throws, `tempents` (B963), copied with the list; null keeps none.</summary>
    public IClientFrameStep? ClientTempModels { get; init; }

    /// <summary>
    /// The client's physics, `physenv`: its corpses and gibs, and the props a map leaves to each client (B1037). Copied with the list; null keeps none.
    /// </summary>
    public IClientFrameStep? Physics { get; init; }

    /// <summary>
    /// The install's model facts as the client has them loaded: what the attribute provision and vision step reads (D283
    /// group G). Asked, not held, since the install can arrive after the demo; null before one.
    /// </summary>
    public Func<IModelFacts?>? Install { get; init; }

    /// <summary>
    /// The watcher's own cvars, read when the client reads them — `tf_spectate_pyrovision` at each render's
    /// `UpdateLocalPlayerVisionFlags` (`c_tf_player.cpp:8080-8087`); null for defaults.
    /// </summary>
    public Func<string, string?>? ClientConVars { get; init; }

    /// <summary>`IsLocalPlayerUsingVisionFilterFlags( TF_VISION_FILTER_PYRO )` as the last frame's render left it; set by the host.</summary>
    internal bool LocalPyrovision { get; set; }

    /// <summary>The entities whose `OnDataChanged` this frame runs, in <see cref="ProcessOnDataChangedEvents"/>'s order.</summary>
    /// <returns>The queued entities.</returns>
    public IEnumerable<ClientEntity> QueuedDataChanges()
    {
        foreach (ClientEntity entity in _entities.Values)
        {
            if (entity.DataChangeEventQueued)
            {
                yield return entity;
            }
        }
    }

    /// <summary>`gpGlobals->interval_per_tick`.</summary>
    public float IntervalPerTick { get; set; } = (float)SceneMath.Tf2TickInterval;

    /// <summary>`gpGlobals->maxClients`: `cl.m_nMaxClients`, which `CClientState::ProcessServerInfo` takes from the message.</summary>
    public int MaxClients { get; set; }

    /// <summary>The `m_fFlags` list the demo was written with (<see cref="PlayerFlagLayout.For"/>), from the list's schema.</summary>
    public PlayerFlagLayout FlagLayout { get; set; } = PlayerFlagLayout.Current;

    /// <summary>`gpGlobals->interpolation_amount`: the fraction of the next tick the frame has reached (finding 118).</summary>
    public float InterpolationFraction { get; set; }

    /// <summary>
    /// The local player's `pl.v_angle`: what `CDemoPlayer::InterpolateViewpoint` last handed `SetLocalViewAngles`
    /// (finding 68), relative to his move parent; <see cref="LocalEyeAngles"/> turns it into the world.
    /// </summary>
    public (float Pitch, float Yaw, float Roll) LocalViewAngles { get; set; }

    /// <summary>`cl.viewangles` (engine.dll `0x18053f4e4`), what `engine->GetViewAngles` answers: set by <see cref="SetView"/> and <see cref="SetEngineViewAngles"/>.</summary>
    private (float Pitch, float Yaw, float Roll) _engineViewAngles;

    /// <summary>`engine->GetViewAngles`.</summary>
    internal (float Pitch, float Yaw, float Roll) EngineViewAngles => _engineViewAngles;

    /// <summary>
    /// `CPrediction::SetViewOrigin` and `SetViewAngles` (`prediction.cpp:1837-1847`, `:1870-1878`), which
    /// `CDemoPlayer::InterpolateViewpoint` calls every frame it has a view (engine.dll `0x180072180`): the local player's
    /// origin and network origin become the view's, his angles and network angles the view angles
    /// (`C_BasePlayer::SetViewAngles`, `c_baseplayer.cpp:706-710`), and both histories are reset at the frame's `curtime`
    /// (`interpolatedvar.h:740-752`), so the next interpolation draws him at the view whatever prediction latched (B862).
    /// </summary>
    /// <param name="origin">The interpolated view origin.</param>
    /// <param name="angles">The interpolated view angles.</param>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    public void SetView((float X, float Y, float Z) origin, (float Pitch, float Yaw, float Roll) angles, float curtime)
    {
        // `cl.viewangles` takes the angles `SetViewAngles` was handed (engine.dll `0x1800729ab-0x1800729c1`).
        _engineViewAngles = angles;
        if (Get(LocalPlayer) is not { } local)
        {
            return;
        }

        local.Origin[0] = local.NetworkOrigin[0] = origin.X;
        local.Origin[1] = local.NetworkOrigin[1] = origin.Y;
        local.Origin[2] = local.NetworkOrigin[2] = origin.Z;
        local.OriginWatcher.Reset(curtime, local.Origin);
        local.Angles[0] = local.NetworkAngles[0] = angles.Pitch;
        local.Angles[1] = local.NetworkAngles[1] = angles.Yaw;
        local.Angles[2] = local.NetworkAngles[2] = angles.Roll;
        local.WatcherOf(local.Angles)?.Reset(curtime, local.Angles);
    }

    /// <summary>
    /// `cl.viewangles` written without a view: by an absolute `svc_FixAngle` (engine.dll `0x1801f9360`), by `svc_ServerInfo`'s
    /// clear (`0x1800a1be0`), or by the host's copy for a first list (<see cref="TakeClientState"/> for a later one). The
    /// packet's own player update then reads it (`c_baseplayer.cpp:868`) until the next <see cref="SetView"/>.
    /// </summary>
    /// <param name="angles">`cl.viewangles`.</param>
    public void SetEngineViewAngles((float Pitch, float Yaw, float Roll) angles) => _engineViewAngles = angles;

    /// <summary>
    /// Takes over what the engine keeps outside the entity list when a second `dem_datatables` replaces it: the
    /// demo player's `dem_datatables` case only parses the block (engine.dll `0x180072ee0`, *decompiled*, Fable). That is
    /// every member here standing for an engine global: `CClientState`'s `cl.viewangles` and `last_command_ack`;
    /// `CPrediction`'s `m_bOldCLPredictValue`, `m_nCommandsPredicted`, `m_nServerCommandsAcknowledged`,
    /// `m_bPreviousAckHadErrors` and what this port keeps of `m_EntsWithPredictionErrorsInLastAck` (`prediction.h:130-148`);
    /// vstdlib's stream; `snd_soundmixer`; the kill streak eyes' `static bool`; what the HUD's menus of his tools keep; and the usercmd ring, which holds `cmd->hasbeenpredicted`. The rest is the list's own or set by the
    /// host (`gpGlobals->framecount` among them); `ClientEntityListClientStateConformanceTests` holds that partition.
    /// </summary>
    /// <param name="previous">The list being replaced.</param>
    public void TakeClientState(ClientEntityList previous)
    {
        System.ArgumentNullException.ThrowIfNull(previous);
        _engineViewAngles = previous._engineViewAngles;
        LastCommandAck = previous.LastCommandAck;
        _oldClientPredicts = previous._oldClientPredicts;
        _commandsPredicted = previous._commandsPredicted;
        _serverCommandsAcknowledged = previous._serverCommandsAcknowledged;
        _previousAckHadErrors = previous._previousAckHadErrors;
        _fieldsHadErrors = previous._fieldsHadErrors;
        _observing = previous._observing;
        _errorTickBase = previous._errorTickBase;
        RandomStream = previous.RandomStream;
        RandState = previous.RandState;
        Input = previous.Input;
        SoundMixer = previous.SoundMixer;
        SoundMixerWrites = previous.SoundMixerWrites;
        EyeColorsTurn = previous.EyeColorsTurn;
        BuilderMenus = previous.BuilderMenus;
        DisguiseMenuTeam = previous.DisguiseMenuTeam;
        RobotImpacts = previous.RobotImpacts;
        TankImpacts = previous.TankImpacts;
    }

    /// <summary>
    /// `CBasePlayer::EyeAngles()` (`baseplayer_shared.cpp:303-321`), pitch and yaw: `pl.v_angle` without a move parent; with
    /// one, `MatrixAngles( ConcatTransforms( pMoveParent->EntityToWorldTransform(), AngleMatrix( pl.v_angle ) ) )`.
    /// </summary>
    /// <param name="local">The local player.</param>
    /// <returns>His eyes in the world.</returns>
    internal (float Pitch, float Yaw) LocalEyeAngles(ClientEntity local)
    {
        (float pitch, float yaw, float _) = EyeAngles(local, LocalViewAngles);
        return (pitch, yaw);
    }

    /// <summary>
    /// `CBasePlayer::EyeAngles()` (`baseplayer_shared.cpp:303-321`) on a given `pl.v_angle`, roll included: the angles
    /// themselves without a move parent, else `MatrixAngles( ConcatTransforms( pMoveParent->EntityToWorldTransform(),
    /// AngleMatrix( pl.v_angle ) ) )`.
    /// </summary>
    /// <param name="local">The local player.</param>
    /// <param name="viewAngles">His `pl.v_angle`.</param>
    /// <returns>His eyes in the world.</returns>
    public static (float Pitch, float Yaw, float Roll) EyeAngles(ClientEntity local, (float Pitch, float Yaw, float Roll) viewAngles)
    {
        ArgumentNullException.ThrowIfNull(local);
        if (local.MoveParent is not { } parent)
        {
            return viewAngles;
        }

        Span<float> parentFrame = stackalloc float[ValveMatrix.Length];
        Span<float> eyes = stackalloc float[ValveMatrix.Length];
        Span<float> world = stackalloc float[ValveMatrix.Length];
        parent.EntityToWorld(parentFrame);
        ValveMatrix.AngleMatrix(viewAngles.Pitch, viewAngles.Yaw, viewAngles.Roll, eyes);
        ValveMatrix.ConcatTransforms(parentFrame, eyes, world);
        return ValveMatrix.MatrixAngles(world);
    }

    /// <summary>`C_TFPlayer::EyeAngles()` (`c_tf_player.cpp:7280-7290`): the local player's <see cref="LocalEyeAngles"/> outside a kill cam, anyone else's `m_angEyeAngles`.</summary>
    internal (float Pitch, float Yaw) EyeAnglesOf(ClientEntity entity) =>
        entity.Index == LocalPlayer ? LocalEyeAngles(entity) : (entity.EyeAngles[0], entity.EyeAngles[1]);

    /// <summary>
    /// A player where the host draws him and with the eyes it sees through (D283 step 6, group A players, step 5): his
    /// interpolated origin, `GetAbsOrigin()`, and <see cref="EyeAnglesOf"/>, which `CalcInEyeCamView` reads
    /// (`c_baseplayer.cpp:1755-1756`).
    /// </summary>
    /// <param name="player">The player, whose other fields are kept.</param>
    /// <returns>The player placed, or unchanged when the list holds no entity at his index.</returns>
    public ScenePlayer Placed(ScenePlayer player)
    {
        if (Get(player.EntityIndex) is not { } entity)
        {
            return player;
        }

        (float pitch, float yaw) = EyeAnglesOf(entity);
        return player with { X = entity.Origin[0], Y = entity.Origin[1], Z = entity.Origin[2], EyePitch = pitch, EyeYaw = yaw };
    }

    /// <summary>Every entity held; the collection's own type, so a walk of it allocates nothing.</summary>
    public Dictionary<int, ClientEntity>.ValueCollection All => _entities.Values;

    /// <summary>
    /// Every client animation event this host frame fired, in the order the engine calls `FireEvent` (D283 group G): the
    /// walks of <see cref="Simulate"/>, and a gesture cut off or finished. The host clears it as a frame starts.
    /// </summary>
    public IReadOnlyList<(ClientEntity Entity, StudioEvent Event)> FiredEvents => _fired;

    private readonly List<(ClientEntity Entity, StudioEvent Event)> _fired = [];

    /// <summary>What one entity's walk crossed; reused.</summary>
    private readonly List<StudioEvent> _crossed = [];

    /// <summary>A new host frame: the last one's events were its own.</summary>
    internal void ForgetFiredEvents()
    {
        _fired.Clear();
        _ownSounds.Clear();
        WeaponSounds.ForgetActs();
        _ownSyringes.Clear();
        _fireballs.Clear();
        _nearMisses.Clear();
        Particles.BeginFrame();
        _acted = 0;
        _brokenGuitars.Clear();
    }

    /// <summary>A new entity at an index, replacing any there (`DATA_UPDATE_CREATED`).</summary>
    /// <param name="index">The entity index.</param>
    /// <param name="animating">Whether the class is a `C_BaseAnimating`.</param>
    /// <returns>The entity, to be passed to <see cref="PreDataUpdate"/> with created set.</returns>
    public ClientEntity Create(int index, bool animating = false)
    {
        Remove(index);
        ClientEntity entity = new(index, animating) { Fired = _fired, List = this };
        _entities[index] = entity;
        return entity;
    }

    /// <summary>
    /// Deletes an entity: `Release` unlinks it from the hierarchy (`c_baseentity.cpp:1254-1259`), then it leaves both lists
    /// (`~C_BaseEntity`, `UpdateOnRemove`).
    /// </summary>
    /// <param name="index">The entity index.</param>
    /// <param name="curtime">`gpGlobals->curtime`, which a sentry's shield fades from.</param>
    public void Remove(int index, float curtime = 0f)
    {
        if (_entities.Remove(index, out ClientEntity? entity))
        {
            // Its particles go with it; counted again when next asked.
            _particles = null;
            _winds.Remove(index);

            // `~C_SceneEntity` → `UnloadScene` (`c_sceneentity.cpp:64-68`): the actors' events of it cleared.
            entity.Scene?.Unload(this);

            // `CWeaponMedigun::UpdateOnRemove` and its destructor (`tf_weapon_medigun.cpp:459-483`, `:232-256`).
            entity.Medigun?.Removed(this);
            entity.Minigun?.Removed(this);
            entity.Dispenser?.Removed(this);
            entity.Boss?.Removed(this, entity);
            entity.Vortex?.Removed(this, entity);
            entity.Duck?.Removed(this, entity);
            entity.Soul?.Removed(this, entity);
            entity.Sentry?.Removed(this, entity, curtime);
            entity.Flamethrower?.Removed(this, entity);
            entity.Held?.Removed(this, entity);
            entity.BuilderTool?.Removed(this);
            entity.FlameManager?.Removed(this, entity);
            entity.Gas?.Removed(this, entity);
            CritBoostRemoved(entity);
            if (entity.IsPlayer)
            {
                // `C_TFPlayer::UpdateOnRemove` → `RemoveAllCond` (`c_tf_player.cpp:4209-4212`).
                Shields.Removed(this, entity);
                Hits.Removed(entity.Index);
                entity.Kart?.Removed(this, entity);

                // `!m_hEntity`: the next player of his number is not him.
                MedicCallers = MedicCallers.Any(sign => sign.Caller == entity.Index)
                    ? [.. MedicCallers.Where(sign => sign.Caller != entity.Index)]
                    : MedicCallers;
            }

            if (entity.Item is not null)
            {
                // `CTFWearable::UnEquip` (`tf_item_wearable.cpp:758-771`).
                DirtyBody(BodyOwnerOf(entity));
            }

            UnlinkFromHierarchy(entity);
            RemoveFromInterpolationList(entity);
            RemoveFromTeleportList(entity);
            RemoveFromClientSideAnimationList(entity);
        }
    }

    /// <summary>
    /// A deletion's half of the crit boosts (<see cref="CritBoostGlow"/>): a player's `RemoveAllCond` ends his effect and
    /// removes the demo charge with the rest (B906), and a deleted weapon releases the effect on it.
    /// </summary>
    private void CritBoostRemoved(ClientEntity entity)
    {
        if (entity.IsPlayer)
        {
            entity.CritGlow?.Removed(FrameTick, CritBoosts);

            if (entity.SharedConditions.Has(PlayerConditions.CritBoostedDemoCharge))
            {
                CritBoosts.Add(new ChargeCritEdge(FrameTick, entity.Index, Added: false, (entity.Origin[0], entity.Origin[1], entity.Origin[2])));
            }
        }
        else if (entity.IsTfWeapon)
        {
            foreach (ClientEntity player in _entities.Values)
            {
                player.CritGlow?.WeaponRemoved(entity.Index, FrameTick);
            }
        }
    }

    /// <summary>
    /// `RemoveFromClientSideAnimationList`'s list half (`c_baseanimating.cpp:6329-6357`): the last entry moves into the
    /// removed one's slot (`FastRemove`).
    /// </summary>
    private void RemoveFromClientSideAnimationList(ClientEntity entity)
    {
        if (!entity.IsOnClientSideAnimationList)
        {
            return;
        }

        entity.IsOnClientSideAnimationList = false;
        int slot = _clientSideAnimationList.IndexOf(entity);
        _clientSideAnimationList[slot] = _clientSideAnimationList[^1];
        _clientSideAnimationList.RemoveAt(_clientSideAnimationList.Count - 1);
    }

    /// <summary>`PreDataUpdate` (`c_baseentity.cpp:2149-2200`), with `OnPreDataChanged` (`:3303-3307`).</summary>
    /// <param name="entity">The entity about to be written.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    /// <param name="curtime">`gpGlobals->curtime` as the packet is read, which a player's `SharedThink` compares with.</param>
    public static void PreDataUpdate(ClientEntity entity, bool created, float curtime = 0f)
    {
        ArgumentNullException.ThrowIfNull(entity);

        // `C_BaseAnimating::PreDataUpdate` keeps the cycle, sequence, controllers and pose parameters before the base restores
        // them (`c_baseanimating.cpp:4644-4664`).
        entity.OldCycle = entity.Cycle[0];
        entity.OldSequence = entity.Sequence;
        entity.EncodedControllers.CopyTo(entity.OldEncodedControllers, 0);
        entity.PoseParameters.CopyTo(entity.OldPoseParameters, 0);
        AddDataChangeEvent(entity, curtime);

        // "DATA_UPDATE_CREATED always overrides DATA_UPDATE_CHANGED." (`cdll_client_int.cpp:2028-2030`)
        entity.DataChangeEventCreated |= created;

        if (!created)
        {
            foreach (VarMapEntry entry in entity.Vars)
            {
                entry.Watcher.RestoreToLastNetworked(entry.Data);
            }
        }

        entity.NetworkOrigin.CopyTo(entity.OldOrigin, 0);
        entity.NetworkAngles.CopyTo(entity.OldAngles, 0);
        entity.OldAnimTime = entity.AnimTime;
        entity.OldSimulationTime = entity.SimulationTime;
        entity.OldInterpolationFrame = entity.InterpolationFrame;
        entity.OldShouldDraw = entity.ShouldDraw;

        // `C_SceneEntity::PreDataUpdate`, after the base (`c_sceneentity.cpp:364-369`), and `C_BaseObject`'s (`c_baseobject.cpp:153-165`).
        entity.Scene?.PreDataUpdate();
        entity.Building?.PreDataUpdate();
        entity.Sentry?.PreDataUpdate();
    }

    /// <summary>
    /// `AddDataChangeEvent` (`cdll_client_int.cpp:2020-2041`) queues once per entity until `ProcessOnDataChangedEvents`, and only a queuing call
    /// runs `OnPreDataChanged` (`c_baseentity.cpp:2153-2157`, `prediction.cpp:1255-1258`).
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="curtime">`gpGlobals->curtime` as the packet is read; null in prediction, where no `SharedThink` runs here.</param>
    private static void AddDataChangeEvent(ClientEntity entity, float? curtime)
    {
        if (entity.DataChangeEventQueued)
        {
            return;
        }

        entity.DataChangeEventQueued = true;
        entity.OldMoveParent = entity.NetworkMoveParent;
        entity.OldParentAttachment = entity.ParentAttachment;

        // `C_BaseAnimating::OnPreDataChanged` (`c_baseanimating.cpp:4756-4761`).
        entity.LastClientSideFrameReset = entity.ClientSideFrameReset;

        // `C_TFPlayer::OnPreDataChanged` (`c_tf_player.cpp:4390-4393`).
        entity.PrevTauntYaw = entity.TauntYaw;
        entity.PrevTauntItem = (entity.ActiveTauntSlot, entity.TauntItemDefIndex);
        entity.OldObserving = entity.Observing;
        entity.OldWaterLevel = entity.WaterLevel;
        entity.OldSaveMeParity = entity.SaveMeParity;

        // `CTFPlayerShared::OnPreDataChanged` (`tf_player_shared.cpp:1405-1430`), whose `SharedThink` waits for his own `PreThink` in prediction.
        entity.OldMovementStunParity = entity.MovementStunParity;
        entity.SharedThinkTime = curtime ?? entity.SharedThinkTime;
        if (curtime is not null && entity.List is { } list)
        {
            entity.Kart?.Think(list, entity, entity.SharedConditions, entity.CurrentTauntMoveSpeed ?? 0f);
        }
    }

    /// <summary>
    /// `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2051-2067`), from `OnRenderStart` (`:2194`): the queue empties,
    /// so each entity's next packet runs `OnPreDataChanged` again. Of `OnDataChanged`: the base's visibility on creation,
    /// `C_BaseAnimating`'s interpolation half, and a grenade's creation half after it (<see cref="ProjectileKind.Grenade"/>).
    /// </summary>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    /// <param name="received">A player as his fields now stand (`DemoHost`), which a crit boost asks about; null for none.</param>
    public void ProcessOnDataChangedEvents(float curtime, Func<ClientEntity, ScenePlayer?>? received = null)
    {
        // `HudUpdate` → `UpdateAllSystems`, ahead of the frame's render.
        WeaponSounds.Update(curtime);

        // One queued by another's `OnDataChanged` joins the end of the list being walked (`cdll_client_int.cpp:2051-2067`).
        do
        {
            _queuedInUpdate = false;
            ProcessQueued(curtime, received);
        }
        while (_queuedInUpdate);
    }

    /// <summary>Whether <see cref="SetWeaponVisible"/> queued a weapon since the walk of the queue began.</summary>
    private bool _queuedInUpdate;

    private void ProcessQueued(float curtime, Func<ClientEntity, ScenePlayer?>? received)
    {
        foreach (ClientEntity entity in _entities.Values)
        {
            if (!entity.DataChangeEventQueued)
            {
                continue;
            }

            bool created = entity.DataChangeEventCreated;
            if (created)
            {
                // As the frame's interpolation left it, which runs before this (`cdll_client_int.cpp:2156`, `:2194`): a rocket's
                // first place is behind the received one by its velocity times the interpolation (B1024). Local to a move parent.
                entity.Created = (curtime, entity.Origin[0], entity.Origin[1], entity.Origin[2]);
            }

            // The class's own `CreateTrails` (B1025), which reads nothing its base's half below writes.
            if (entity.Projectile != ProjectileKind.None)
            {
                entity.Trails ??= new ProjectileTrails();
                entity.Trails.DataChanged(this, entity, created, received);
            }

            // `C_TFProjectile_Arrow::OnDataChanged` replaces the rocket's and calls no base: on creation it only joins the
            // think list (`c_tf_projectile_arrow.cpp:63-70`); the healing bolt's and the grappling hook's call it (`:209`, `:215`).
            if (entity.Arrow != ArrowFamily.None)
            {
                entity.ThinksAlways |= created;
                entity.DataChangeEventQueued = false;
                entity.DataChangeEventCreated = false;
                continue;
            }

            // `C_BaseEntity::OnDataChanged` (`c_baseentity.cpp`, after `CreateShadow`): `UpdateVisibility` on creation.
            if (created)
            {
                UpdateVisibility(entity);

                // An econ item has its owner's body built again as its item arrives (`econ_entity.cpp:1057-1064`).
                entity.DirtiesOwnerBody |= entity.Item is not null;
            }

            if (entity.IsAnimating)
            {
                AnimatingOnDataChanged(entity, created, curtime);
            }

            // `C_BasePlayer::OnDataChanged` and `C_BaseViewModel::OnDataChanged` make them eligible before the base
            // (`c_baseplayer.cpp:1017-1020`, `c_baseviewmodel.cpp:484`), whose `CheckInitPredictable` follows (`:3312`).
            if ((entity.IsPlayer && entity.Index == LocalPlayer) || entity.IsViewModel)
            {
                entity.PredictionEligible = true;
            }

            CheckInitPredictable(entity);
            entity.LightGlow?.DataChanged(entity);
            entity.Dust?.DataChanged(this, created);
            entity.SmokeStack?.DataChanged(created);
            entity.SteamJet?.DataChanged(entity, created);
            entity.SmokeVolume?.DataChanged(this, created);
            entity.Wind?.DataChanged();
            entity.Building?.DataChanged(this, entity);
            entity.Dispenser?.DataChanged(this, entity);
            entity.Boss?.DataChanged(this, entity, created);
            entity.Vortex?.DataChanged(this, entity);
            entity.Duck?.DataChanged(this, entity, created);
            entity.Gift?.DataChanged(this, created);
            entity.Soul?.DataChanged(this, entity, created, curtime);
            entity.Robot?.DataChanged(this, entity);
            entity.Dropped?.DataChanged(this, entity);
            entity.RobotLogic?.DataChanged(this, curtime);
            entity.Sentry?.DataChanged(this, entity, curtime);

            // `CTFWeaponBase::OnDataChanged`, after the base: `if ( GetPredictable() && !ShouldPredict() )
            // ShutdownPredictable()` (`tf_weaponbase.cpp:3509-3512`, `c_baseentity.cpp:4547-4556`), an owner no longer his.
            if (entity.IsTfWeapon && entity.Predictable && entity.WeaponOwner != LocalPlayer)
            {
                ShutdownPredictable(entity);
            }

            // `if ( m_bResetParity != m_bOldResetParity ) WeaponReset()` (`tf_weaponbase.cpp:3520-3523`), of what the client keeps
            // and no packet tells: the minigun's barrel, and a melee weapon's swing in the air (`tf_weaponbase_melee.cpp:73-81`).
            if (entity.ResetParity != entity.OldResetParity)
            {
                entity.OldResetParity = entity.ResetParity;
                entity.Barrel = default;
                entity.WeaponUnpredicted = entity.WeaponUnpredicted with { SmackTime = -1f };
                entity.Minigun?.Reset(this, entity);
                entity.Flamethrower?.Reset(this, entity);
                entity.Held?.Reset(this, entity);
            }

            entity.Flamethrower?.DataChanged(this, entity);
            entity.Held?.DataChanged(this, entity, curtime);
            entity.Medigun?.UpdateAutoCallers(this, entity, received, curtime);
            entity.BuilderTool?.DataChanged(this, entity);
            entity.FlameManager?.DataChanged(this, entity);

            if (entity.IsMinigun)
            {
                MinigunDataChanged(entity, created);
            }

            // `C_TFPlayer::OnDataChanged`, after the base, on an update that is not the creation (`c_tf_player.cpp:4455-4458`).
            if (entity.IsPlayer && entity.TauntItemChanged)
            {
                UpdateTauntItem(entity);
            }

            // `m_Shared.OnDataChanged()`, after that branch closes, so the creation runs it too (`c_tf_player.cpp:4589`): inside
            // `if ( !IsHLTV() )` (`:4557`), which is false only for SourceTV's own local player (`c_baseplayer.cpp:527-530`).
            if (entity.IsPlayer)
            {
                // Before it, his call for a medic (`:4550`); after it, his water (`:4612`).
                int? most = entity.SaveMeParity == entity.OldSaveMeParity ? null : received?.Invoke(entity)?.MaxHealth;
                entity.OwnEffects ??= new PlayerEffects();
                entity.OwnEffects.DataChanged(this, entity, most, curtime);
                StunDataChanged(entity, curtime);
                ConditionsDataChanged(entity, received, curtime);
                entity.OwnEffects.WaterChanged(this, entity, curtime);
                ObserverDataChanged(entity);
            }

            if (created && entity.Projectile is ProjectileKind.Grenade or ProjectileKind.Pipebomb)
            {
                // `C_TFWeaponBaseGrenadeProj::OnDataChanged` (`tf_weaponbase_grenadeproj.cpp:179-199`): the origin only.
                SeedSpawnHistory(entity, curtime, rotation: false);

                // `C_TFGrenadePipebombProjectile::OnDataChanged`, after the base (`tf_weapon_grenade_pipebomb.cpp:246`).
                if (entity.Projectile == ProjectileKind.Pipebomb)
                {
                    entity.ProjectileSpawnTime = curtime;
                }
            }

            if (created && string.Equals(entity.ClassName, "CTFAmmoPack", StringComparison.Ordinal))
            {
                // `C_TFAmmoPack::OnDataChanged` (`c_tf_ammo_pack.cpp:82-88`): where it is, once, as if 0.15 seconds ago (B1089).
                InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
                origin.ClearHistory();
                origin.AddToHead(LastSimulationChangeTime(entity, curtime) - 0.15f, entity.Origin, flushNewer: false);
            }

            entity.DataChangeEventQueued = false;
            entity.DataChangeEventCreated = false;
        }
    }

    /// <summary>
    /// What `CTFMinigun::OnDataChanged` (`tf_weapon_minigun.cpp:1124-1146`) does to the barrel after its base's: `WeaponSoundUpdate`'s stop of an idle gun still
    /// turning, which only a gun with spin sounds takes (`:1383-1402`).
    /// </summary>
    /// <param name="minigun">The weapon.</param>
    /// <param name="created">Whether this update created it.</param>
    /// <remarks>
    /// **The local player's own winds here with his state.** The server sends him none of his events, and `WindUp` and
    /// `WindDown` (`:757-795`, `:855-894`), which send the STAND activities whatever his posture, are prediction's, which
    /// this port refuses: both move `m_iWeaponState` across `AC_STATE_IDLE`, so the received state says the same a ping
    /// later. Created already firing, his next predicted shot sends `STAND_PRIMARYFIRE`.
    /// </remarks>
    private void MinigunDataChanged(ClientEntity minigun, bool created)
    {
        int state = minigun.Weapon.WeaponState;
        bool wound = state > MinigunBarrel.Idle;
        if (minigun.WeaponOwner == LocalPlayer && wound != minigun.PrevMinigunState > MinigunBarrel.Idle && (!created || state == MinigunBarrel.Firing))
        {
            minigun.Barrel = minigun.Barrel with { Target = wound ? MinigunBarrel.FullSpinVelocity : 0f };
        }

        minigun.PrevMinigunState = state;
        if (!wound && minigun.Barrel is { Velocity: > 0f, Target: > 0f } && WeaponAttribute(minigun, "minigun_no_spin_sounds") != 1)
        {
            minigun.Barrel = minigun.Barrel with { Target = 0f };
        }

        minigun.Minigun?.DataChanged(this, minigun);
    }

    /// <summary>
    /// What `StandardBlendingRules` keeps on an entity, once a frame after the events, for everything drawn:
    /// `SetSequence( 0 )` on a sequence the model lacks (`c_baseanimating.cpp:1967-1970`), and `CTFMinigun`'s own
    /// `UpdateBarrelMovement` (`tf_weapon_minigun.cpp:1068-1074`). The predicting recorder's own barrel is turned by his
    /// commands (<see cref="TurnHeldBarrel"/>).
    /// </summary>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <remarks>
    /// *Interpolated:* the engine calls it as it sets the entity's bones up, so one drawn and out of view stands still
    /// there. Here it runs, because what a view drew is not the demo's (as <see cref="ClientEntity.KeepBoneState"/>).
    /// </remarks>
    public void StandardBlendingRules(float frameTime)
    {
        foreach (ClientEntity entity in _entities.Values)
        {
            if (!(entity.HasRenderHandle || entity.IsViewModel))
            {
                continue;
            }

            if (entity.Model is { SequenceCount: > 0 and int count } && (entity.Sequence == -1 || entity.Sequence >= count))
            {
                // `SetSequence` to a different number (`c_baseanimating.cpp:5304-5313`).
                entity.Sequence = 0;
                if (entity.ClientSideAnimation)
                {
                    ClientSideAnimationChanged(entity);
                }
            }

            if (entity.IsMinigun && !(entity.Predictable && entity.WeaponOwner == LocalPlayer))
            {
                UpdateBarrelMovement(entity, frameTime);
            }
        }
    }

    /// <summary>
    /// `CTFMinigun::ItemPreFrame` (`tf_weapon_minigun.cpp:1196-1200`), which `C_BasePlayer::PreThink` reaches for the active
    /// weapon once a command, from `m_flNextAttack` on (`baseplayer_shared.cpp:161-195`); only a command's first prediction
    /// turns it (`:1098-1101`).
    /// </summary>
    private void TurnHeldBarrel(ClientEntity local, PredictedCommand command)
    {
        if (local.ActiveWeapon is { } held && Get(held) is { IsMinigun: true } minigun &&
            command.ChangeTime(IntervalPerTick) >= local.PlayerNetworked.NextAttack)
        {
            UpdateBarrelMovement(minigun, command.Paused ? 0f : IntervalPerTick);
        }
    }

    /// <summary>
    /// What `WindUp` and `WindDown` do on the client beside the prediction's fields (`tf_weapon_minigun.cpp:749-782`, `:848-894`): the
    /// barrel's target speed, and `WeaponSoundUpdate` for the state just set, which no first-time guard holds back: a command run
    /// again asks for the sound that already plays.
    /// </summary>
    /// <param name="minigun">The local player's minigun, its state already set.</param>
    /// <param name="target">`m_flBarrelTargetVelocity`.</param>
    /// <param name="stopsFiring">Whether it winds down from firing, which a gun with no spin sounds ends with a sound of its own.</param>
    /// <exception cref="ArgumentNullException"><paramref name="minigun"/> is null.</exception>
    public void WindBarrel(ClientEntity minigun, float target, bool stopsFiring)
    {
        ArgumentNullException.ThrowIfNull(minigun);
        minigun.Barrel = minigun.Barrel with { Target = target };
        if (stopsFiring)
        {
            minigun.Minigun?.PlayStopFiringSound(this, minigun, ClientSoundPhase.TempEntities);
        }

        minigun.Minigun?.Update(this, minigun, ClientSoundPhase.TempEntities);
    }

    private void UpdateBarrelMovement(ClientEntity minigun, float frameTime)
    {
        BarrelSpin spin = minigun.Barrel;
#pragma warning disable S1244 // Valve's own exact compare: `if ( m_flBarrelCurrentVelocity != m_flBarrelTargetVelocity )` (`:1103`).
        bool fast = spin.Velocity != spin.Target && WeaponAttribute(minigun, "mod_minigun_can_holster_while_spinning") != 0;
#pragma warning restore S1244
        minigun.Barrel = MinigunBarrel.Step(spin, fast, frameTime);

        // "if we've stopped rotating, turn off the wind-down sound" (`:1110-1114`).
        if (spin.Velocity is not 0f && minigun.Barrel.Velocity is 0f)
        {
            minigun.Minigun?.Update(this, minigun, ClientSoundPhase.TempEntities);
        }
    }

    /// <summary>`CTFWeaponBase::ApplyFireDelay( 1 )` (`tf_weaponbase.cpp:1895-1930`), but for a flare gun's double haste.</summary>
    internal float FireDelay(ClientEntity weapon)
    {
        // `TF_COND_RUNE_HASTE`, `_RUNE_KING`, `_KING_BUFFED` and `_POWERUPMODE_DOMINANT` (`tf_shareddefs.h`).
        const int RuneHaste = 91, RuneKing = 109, KingBuffed = 113, Dominant = 129;

        float delay = WeaponHook(weapon, "mult_postfiredelay", 1f) - (WeaponHook(weapon, "kill_combo_fire_rate_boost", 0f) * weapon.KillComboCount);

        if (PlayerAt(weapon.WeaponOwner)?.Conditions is not { } conditions)
        {
            return delay;
        }

        if (conditions.Has(RuneHaste))
        {
            return delay * (conditions.Has(Dominant) ? 0.75f : 0.5f);
        }

        return conditions.Has(RuneKing) || conditions.Has(KingBuffed) ? delay * 0.75f : delay;
    }

    /// <summary>
    /// `CALL_ATTRIB_HOOK_INT` on a weapon from 0: its item's own, then its owner's list; 0 without an install. No other item of his: "Don't allow
    /// weapons to provide to other weapons" (`attribute_manager.cpp:467-473`) compares provider types, and every econ entity, a hat too, is
    /// `PROVIDER_WEAPON` (`econ_entity.cpp:240`), which the server sends as `m_ProviderType` 1 (B1380).
    /// </summary>
    internal int WeaponAttribute(ClientEntity weapon, string attributeClass) =>
        (int)MathF.Round(WeaponHook(weapon, attributeClass, 0f), MidpointRounding.ToEven);

    /// <summary>`CALL_ATTRIB_HOOK_FLOAT` on a weapon, as <see cref="WeaponAttribute"/>; the value handed in without an install.</summary>
    internal float WeaponHook(ClientEntity weapon, string attributeClass, float value)
    {
        if (Install?.Invoke() is not { } install)
        {
            return value;
        }

        ClientEntity? owner = weapon.WeaponOwner is { } held ? Get(held) : null;
        return install.AttributeHook(
            attributeClass, value, [new(weapon.Item?.DefinitionIndex, weapon.Item?.Wire, null), new(null, null, owner?.OwnAttributes)]);
    }

    /// <summary>`CALL_ATTRIB_HOOK_FLOAT` on a player: his own list, then every item that provides to him; the value handed in without an install.</summary>
    internal float PlayerHook(ClientEntity player, string attributeClass, float value)
    {
        if (Install?.Invoke() is not { } install)
        {
            return value;
        }

        List<AttributeSource> sources = [new(null, null, player.OwnAttributes)];
        foreach (int provider in player.Providers)
        {
            if (Get(provider)?.Item is { } item)
            {
                sources.Add(new(item.DefinitionIndex, item.Wire, null));
            }
        }

        return install.AttributeHook(attributeClass, value, sources);
    }

    /// <summary>`CTFPlayerAnimState::GetGesturePlaybackRate` (`tf_playeranimstate.cpp:1414-1422`), less Valve's own item-testing bots.</summary>
    private float GesturePlaybackRate(ClientEntity player) => PlayerHook(player, "mult_gesture_time", 1f);

    /// <summary>`TF_IsHolidayActive( kHoliday_HalloweenOrFullMoon )`; false with no game rules or no install.</summary>
    internal bool HalloweenOrFullMoon() =>
        GameRules.Exists && ConVars is { } server && Install?.Invoke() is { } install && install.HalloweenOrFullMoon(server.Value, GameRules.MapHoliday);

    /// <summary>
    /// `CTFFlameThrower::FireGameEvent` on `recalculate_holidays`, which a server fires as each round is set up (`tf_gamerules.cpp:4950`):
    /// `CalculateHalloweenSpell` (`tf_weapon_flamethrower.cpp:2133-2142`, `:2170-2176`) for every flamethrower the client has, dormant or not (B1033).
    /// </summary>
    internal void RecalculateHolidays()
    {
        foreach (ClientEntity entity in _entities.Values)
        {
            if (entity.Flamethrower is not null)
            {
                entity.HalloweenFlame = HalloweenOrFullMoon() && WeaponAttribute(entity, "halloween_green_flames") > 0;
            }
        }
    }

    /// <summary>`CALL_ATTRIB_HOOK_FLOAT_ON_OTHER` on a player from 0, which only the item schema answers; null for no install.</summary>
    public Func<ScenePlayer, string, float>? PlayerAttribute { get; init; }

    /// <summary>
    /// `enginetrace->GetPointContents` with the entities of the list given, where they stand as it is asked; null for no map. The list is given each
    /// time, since every checkpoint's copy shares this and has entities of its own (B1033).
    /// </summary>
    public Func<ClientEntityList, Func<float, float, float, int>?>? PointContents { get; init; }

    /// <summary>`MASK_WATER` (`bspflags.h:112`) at a place now, for a frame's use; with no map nothing is water.</summary>
    /// <returns>Whether a place is in it.</returns>
    internal Func<System.Numerics.Vector3, bool> Water()
    {
        const int Mask = 0x20 | 0x4000 | 0x10; // CONTENTS_WATER, CONTENTS_MOVEABLE, CONTENTS_SLIME
        return PointContents?.Invoke(this) is { } contents ? at => (contents(at.X, at.Y, at.Z) & Mask) != 0 : static _ => false;
    }

    /// <summary>
    /// `enginetrace->GetPointContents_Collideable( … ) &amp; CONTENTS_SOLID` of a brush model, `*N`, standing unturned at the map's origin: what a
    /// dust volume asks of itself (B990). Null for no map, where nothing is solid.
    /// </summary>
    public Func<string, System.Numerics.Vector3, bool>? SolidInModel { get; init; }

    /// <summary>`ParticleMgr()->Simulate( gpGlobals->frametime )` for the effects of the old kind that map entities hold (B990).</summary>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    internal void SimulateMapParticles(float frameTime)
    {
        System.Numerics.Vector3 wind = Windspeed();

        foreach (ClientEntity entity in _entities.Values)
        {
            if (entity.Dust is { } dust)
            {
                int before = dust.Motes.Count;

                dust.Simulate(frameTime, wind);
                ParticlesMade(dust.Motes.Count - before);
            }

            entity.SmokeStack?.Update(this, entity, frameTime);
            entity.SteamJet?.Update(this, entity, frameTime);
            entity.SmokeVolume?.Update(this, frameTime);
        }
    }

    /// <summary>`GetWindspeedAtTime` (`env_wind_shared.cpp:363-375`): the first `env_wind`'s wind, whatever the time asked; none without one.</summary>
    /// <returns>Units a second.</returns>
    public System.Numerics.Vector3 Windspeed() =>
        _winds.Count > 0 && _entities[_winds[0]].Wind is { } wind ? wind.Current : System.Numerics.Vector3.Zero;

    /// <summary>
    /// `s_windControllers` (`env_wind_shared.cpp:84-98`): each `env_wind`, the first made first. Not the entities' own order, where a dictionary
    /// gives the place of one that left to the next made.
    /// </summary>
    private readonly List<int> _winds = [];

    /// <summary>`CEnvWindShared`'s constructor, onto its list's tail.</summary>
    /// <param name="entity">The `env_wind`.</param>
    internal void WindMade(ClientEntity entity)
    {
        entity.Wind = new ClientWind();
        _winds.Add(entity.Index);
    }

    /// <summary>`MAX_TOTAL_PARTICLES` (`particle_iterators.h:21`), what `CParticleMgr` allows every effect of the old kind together.</summary>
    private const int MaximumParticles = 2048;

    /// <summary>`CParticleMgr::AllocParticle` (`particlemgr.cpp:1173-1184`): how many more may be made.</summary>
    /// <returns>0 at the limit.</returns>
    /// <remarks>*Not counted*: impacts' and sparks', which are the view's here.</remarks>
    internal int ParticleRoom()
    {
        if (_particles is not { } held)
        {
            held = 0;

            foreach (ClientEntity entity in _entities.Values)
            {
                held += (entity.Dust?.Motes.Count ?? 0) + (entity.SmokeStack?.Puffs.Count ?? 0) + (entity.SteamJet?.Puffs.Count ?? 0) +
                    (entity.SmokeVolume?.Puffs.Count ?? 0);
            }

            _particles = held;
        }

        return Math.Max(0, MaximumParticles - held);
    }

    /// <summary>`m_nCurrentParticlesAllocated`; null after an entity left, until next asked.</summary>
    private int? _particles;

    /// <summary>What an effect made, or let go of when below zero, once it is in the effect's own list.</summary>
    /// <param name="count">How many.</param>
    internal void ParticlesMade(int count) => _particles += count;

    /// <summary>`CONTROL_STUN_ANIM_TIME` (`tf_player_shared.h:202`).</summary>
    internal const float ControlStunAnimTime = 1.5f;

    /// <summary>
    /// `CTFPlayerShared::OnDataChanged`'s stun half (`tf_player_shared.cpp:1440-1450`): when the parity moved, the fade and
    /// the end are stamped from this curtime, a control stun's end 1.5 s later (`CONTROL_STUN_ANIM_TIME`,
    /// `tf_player_shared.h:202`) while its animation has not begun (`m_iStunAnimState == STUN_ANIM_NONE`), and
    /// `UpdateLegacyStunSystem` mirrors the networked amount and flags into the active stun (`:7458-7463`).
    /// </summary>
    /// <param name="player">The player updated.</param>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    internal static void StunDataChanged(ClientEntity player, float curtime)
    {
        // Unsent is the zeroed entity's 0.
        if ((player.OldMovementStunParity ?? 0) == (player.MovementStunParity ?? 0))
        {
            return;
        }

        player.StunFade = curtime + (player.MovementStunTime ?? 0f);
        bool animates = player.StunAnim == StunAnimState.None && IsControlStunned(player, player.Conditions);
        float end = player.StunFade + (animates ? ControlStunAnimTime : 0f);
        player.ActiveStun = (end, player.MovementStunAmount ?? 0, player.StunFlags);
    }

    /// <summary>
    /// The rest of `CTFPlayerShared::OnDataChanged` (`tf_player_shared.cpp:1452-1500`) for what the effects on a player hang
    /// off: `SyncConditions` against the conditions held before the frame's first packet, `OnDisguiseChanged`, then
    /// `InvisibilityThink`'s safety net. `CreateOverhealEffect` reads every condition as all of the words left them, so the
    /// order of the hooks inside one frame does not show.
    /// </summary>
    /// <param name="player">The player updated.</param>
    /// <param name="received">The player as his fields now stand.</param>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    private void ConditionsDataChanged(ClientEntity player, Func<ClientEntity, ScenePlayer?>? received, float curtime)
    {
        PlayerConditions was = player.SharedConditions;
        PlayerConditions landed = PlayerConditions.Received(was, player.Conditions, player.SentConditions);
        PlayerConditions now = landed;
        bool local = player.Index == LocalPlayer;
        WeaponConditions(player, was, landed, curtime);
        if (was.Has(PlayerConditions.HalloweenKart) && !landed.Has(PlayerConditions.HalloweenKart))
        {
            player.AnimState?.ResetTilt();
        }

        if (was.Has(PlayerConditions.Disguised) != landed.Has(PlayerConditions.Disguised))
        {
            // `SetBodygroupsDirty()` (`c_tf_player.cpp:4591-4597`).
            player.BodyDirty = true;

            // `OnRemoveDisguised`'s, for whom he was disguised as (`tf_player_shared.cpp:7217-7263`); a predictable spy's
            // returns first (`:7220`).
            if (was.Has(PlayerConditions.Disguised) && !player.Predictable)
            {
                player.OwnEffects?.StopCall(this, player);
                DirtyBody(PlayerAt(player.DisguiseTarget));
            }
        }

        if (local)
        {
            // Run in `OnPreDataChanged`, on the player as the frame before left him, which the glow keeps.
            player.ChargeGlow ??= new LocalChargeGlow();
            player.ChargeGlow.Think(player.SharedThinkTime);
        }

        // `OnConditionAdded`/`OnConditionRemoved` for 35 (`:1618`, `:1908`), as the data lands (B906).
        bool charging = landed.Has(PlayerConditions.CritBoostedDemoCharge);
        if (charging != was.Has(PlayerConditions.CritBoostedDemoCharge))
        {
            CritBoosts.Add(new ChargeCritEdge(FrameTick, player.Index, charging, (player.Origin[0], player.Origin[1], player.Origin[2])));
        }

        // `OnAddSodaPopperHype` and `OnRemoveSodaPopperHype` (`:7619-7637`): his own ears alone.
        bool hyped = landed.Has(PlayerConditions.SodaPopperHype);
        if (local && hyped != was.Has(PlayerConditions.SodaPopperHype))
        {
            AddOwnSound(new OwnSound(player.Index, string.Empty, hyped ? "DisciplineDevice.PowerUp" : "DisciplineDevice.PowerDown"));
        }

        // `m_nOldDisguiseClass != GetDisguiseClass() || m_nOldDisguiseTeam != GetDisguiseTeam()` (`:1476`).
        (int Class, int Team) disguise = (player.DisguiseClass, player.DisguiseTeam ?? 0);
        bool updates = OverhealEffects.Updates(was, now) || disguise != player.SharedDisguise;

        // `InvisibilityThink` (`:7979-7988`): "shouldn't happen", a player not a spy who is cloaked is uncloaked here, which
        // `OnRemoveStealthed` hears (`:7123`). Until his class arrives he is taken for no class.
        if (player.PlayerClass is not (0 or LoserState.Spy) && now.Has(PlayerConditions.Stealthed))
        {
            now = now with { Cond = now.Cond & ~(1 << PlayerConditions.Stealthed) };
            updates = true;
        }

        if (updates && !local)
        {
            // `C_BaseEntity::InSameTeam` (`c_baseentity.cpp:3910`): on nobody's team with no local player.
            bool sameTeam = Get(LocalPlayer) is { } watcher && watcher.Team == player.Team;
            player.Overheal ??= new OverhealEffects();
            player.Overheal.Update(player.Index, OverhealEffects.ShownTeam(player, now, sameTeam), FrameTick);
        }

        player.ConditionParticles ??= new ConditionParticles();
        player.ConditionParticles.DataChanged(this, player, was, landed, now, disguise != player.SharedDisguise, curtime);

        Shields.DataChanged(this, player, was, now, disguise != player.SharedDisguise);
        if (player.Kart is not null || HalloweenKart.Has(now))
        {
            player.Kart ??= new HalloweenKart();
            player.Kart.DataChanged(this, player, was, now);
        }

        player.CritGlow ??= new CritBoostGlow();
        player.CritGlow.DataChanged(
            new CritBoostUpdate(
                was, landed, now, player.HolsterAnimTime, player.SharedThinkTime, FrameTick, local, Get(LocalPlayer)?.Team ?? 0),
            player,
            received,
            CritRules,
            CritBoosts);

        player.SharedConditions = now;
        player.SentConditions = player.Conditions;
        player.SharedDisguise = disguise;
    }

    /// <summary>
    /// `C_TFPlayer::UpdateTauntItem` (`c_tf_player.cpp:4899-4926`) with `ParseSharedTauntDataFromEconItemView`'s move and turn
    /// acceleration times (`tf_player_shared.cpp:13168-13181`), the two values the anim state reads: a view `Init` from
    /// `m_iTauntItemDefIndex` while `m_nActiveTauntSlot` is `LOADOUT_POSITION_INVALID`, an absent attribute reading 0. A
    /// loadout slot names the GC inventory's item, which no demo carries, and an invalidated view parses nothing: both keep
    /// the previous value, as a view left as it was re-parses to the same one.
    /// </summary>
    /// <param name="player">The player whose taunt item changed.</param>
    private void UpdateTauntItem(ClientEntity player)
    {
        if (ParsedTauntItem(player) is { } item)
        {
            player.TauntMoveAccelerationTime = Attribute("taunt move acceleration time");
            player.TauntTurnAccelerationTime = Attribute("taunt turn acceleration time");

            float Attribute(string name) => BitConverter.Int32BitsToSingle(ItemDefinitionAttribute?.Invoke(item, name) ?? 0);
        }
    }

    /// <summary>The taunt item whose data `UpdateTauntItem` parses, by its definition; null for none a demo can name.</summary>
    internal static int? ParsedTauntItem(ClientEntity player)
    {
        const int LoadoutPositionInvalid = -1;
        const int InvalidItemDefIndex = 65535;

        return player.ActiveTauntSlot == LoadoutPositionInvalid && player.TauntItemDefIndex != InvalidItemDefIndex
            ? player.TauntItemDefIndex
            : null;
    }

    /// <summary>A taunt item's `camera_dist` and `camera_dist_up` (`tf_item_schema.cpp:860-867`), each 0 where it names none; null for no items.</summary>
    public Func<int, (float Back, float Up)>? ItemTauntCamera { get; init; }

    /// <summary>
    /// The normal of what stands within 64 units under a player in a kart (`tf_playeranimstate.cpp:447-453`): `MASK_SOLID`,
    /// `COLLISION_GROUP_PLAYER_MOVEMENT`, past himself. A null answer for nothing met, and null for no map (B899). Asked for once in a
    /// frame that has a kart, with the first of them, and what it hands back answers for them all.
    /// </summary>
    public Func<ClientEntityList, ClientEntity, Func<ClientEntity, System.Numerics.Vector3?>?>? KartGround { get; init; }

    /// <summary>What a blueprint is set down on, for the player who holds it (B1370): asked once a frame for each. Null for no map.</summary>
    public Func<ClientEntityList, ClientEntity, BlueprintTrace?>? BlueprintWorld { get; init; }

    /// <summary>What the taunt camera is kept out of on a host (B1042): asked only in a frame whose camera is out. Null for no map.</summary>
    public Func<DemoHost, TauntCameraTrace?>? CameraTrace { get; init; }

    /// <summary>
    /// How many times this frame's HUD calls the local player's `CalcView` as it paints: once for each flag arrow
    /// (`CTFArrowPanel::GetAngleRotation`, `tf_hud_flagstatus.cpp:167-180`). Null for none.
    /// </summary>
    public Func<DemoHost, int>? PaintedCalcViews { get; init; }

    /// <summary>
    /// `CClientThinkList::PerformThinkFunctions`, from `SimulateEntities` before any `Simulate` (`cdll_client_int.cpp:2005`):
    /// every entity at `CLIENT_THINK_ALWAYS`, dormant or not (`client_thinklist.cpp:186-220`, `:266-300`). The projectiles that
    /// think here are the arrows and the Dragon's Fury's; the grappling hook's think is its rope
    /// (`c_tf_projectile_arrow.cpp:273-276`), not drawn here.
    /// </summary>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    /// <param name="frameTime">The frame's `gpGlobals->frametime`, which a scene's clock advances by.</param>
    /// <param name="tick">The frame's whole tick, which an overhead icon a think adds is made at.</param>
    /// <param name="resolve">`CHandle::Get` over the entities as the packets left them, for a think that reads a handle; null finds none.</param>
    /// <param name="interpolation">`GetInterpolationAmount( 0 )` this frame, which a fireball waits.</param>
    /// <param name="flames">What a flame flies through (<see cref="FlameTrace"/>), or null.</param>
    /// <param name="host">The host whose list this is, which <see cref="LaserEnds"/> is asked with; null for a list alone.</param>
    public void PerformThinkFunctions(
        float curtime,
        float frameTime = 0f,
        int tick = 0,
        Func<int?, int?>? resolve = null,
        float interpolation = 0f,
        Func<Func<System.Numerics.Vector3, System.Numerics.Vector3, float, FlameHit?>?>? flames = null,
        DemoHost? host = null)
    {
        FlameWorld? world = null;
        TauntCameraTrace? brushes = null;
        Func<ClientEntity, ClientEntity, ClientEntity?, System.Numerics.Vector3?>? lasers = null;
        Func<int, System.Numerics.Vector3, System.Numerics.Vector3, (System.Numerics.Vector3 End, bool Player)>? shots = null;
        SentryShields.Think(curtime);

        foreach (ClientEntity entity in _entities.Values)
        {
            if (entity.ThinksAlways && entity.Arrow == ArrowFamily.Arrow)
            {
                ArrowThink(entity, curtime);
            }

            entity.Trails?.Think(this, entity, curtime, InterpolationOf(entity, 0, interpolation));

            if (entity.Trails is not null && string.Equals(entity.ClassName, ProjectileTrails.FireballClass, StringComparison.Ordinal))
            {
                FireballThink(entity, curtime);
            }

            // A player's `ClientThink` for his overhead icons, dormant or not (`c_tf_player.cpp:6109-6111`, B765).
            entity.Overhead?.Think(entity.OverheadInputs, tick);

            // And for his kill streak's eyes (`:6074`, B1056): before the icons there, which neither reads of the other.
            if (entity.IsPlayer)
            {
                entity.OwnEffects?.Think(this, entity);
                entity.KillStreakEyes ??= new KillStreakEyes();
                entity.KillStreakEyes.Think(this, entity);

                // `UpdateMVMEyeGlowEffect`'s own first test (`:10614`), asked before one is made.
                if (GameRules.MannVsMachine)
                {
                    entity.RobotEyes ??= new RobotEyes();
                    entity.RobotEyes.Think(this, entity);
                }
            }

            // `C_SceneEntity::ClientThink`, at `CLIENT_THINK_ALWAYS` from its creation (`c_sceneentity.cpp:317`, `:995-998`).
            entity.Scene?.DoThink(this, frameTime);

            // `CWeaponMedigun::ClientThink` (`tf_weapon_medigun.cpp:2274-2349`), at `CLIENT_THINK_ALWAYS` while its
            // `OnDataChanged` keeps it there.
            entity.Medigun?.Think(this);

            if (entity.Sentry is { Aims: true } sentry)
            {
                sentry.Think(this, entity, frameTime, resolve ?? (static _ => null), lasers ??= LaserEnds?.Invoke(host));
            }

            if (entity.Held is { Zaps: true } zaps)
            {
                zaps.Think(this, entity, shots ??= ShotLines?.Invoke(host));
            }

            // `C_TFPointManager::ClientThink`, always from its creation (`tf_point_manager.cpp:170-179`, `:223-229`).
            entity.FlameManager?.Think(this, entity, curtime, world ??= new FlameWorld(flames));

            if (entity.Gas is { } gas)
            {
                gas.Think(this, entity, curtime, host is null ? null : brushes ??= CameraTrace?.Invoke(host));
            }

            // `ClientEffectsThink`, a context think his own commands run.
            entity.Sparks?.Think(this, entity);

            // `C_ParticleSystem::ClientThink`, where its `PostDataUpdate` asked for one (`c_particle_system.cpp:119-176`).
            entity.ParticleSystem?.Think(this, entity, curtime, resolve ?? (static _ => null));

            entity.Screen?.Think(this, entity, curtime);
            entity.Boss?.Think(this, entity, curtime, frameTime);
            entity.Vortex?.Think(this, entity, curtime);
            entity.Soul?.Think(this, entity, curtime, resolve ?? (static _ => null));
            entity.RobotLogic?.Think(this, entity, curtime);
            entity.PasstimeLogic?.Think(this, resolve ?? (static _ => null));

            // `C_Func_Dust::ClientThink`, always from its creation (`c_func_dust.cpp:164`, `:180-202`).
            entity.Dust?.Think(this, frameTime);

            // `C_EnvWind::ClientThink` (`c_effects.cpp:1237-1242`).
            entity.Wind?.Think(curtime);
        }

        ThinkMedicCallers(curtime);
    }

    /// <summary>`ClientKillStreakBuffThink`'s `static bool bAlternate` (`tf_player_shared.cpp:6536`), one for every player (<see cref="KillStreakEyes"/>).</summary>
    internal bool EyeColorsTurn { get; set; }

    /// <summary>What the mediguns' sound patches did (<see cref="ClientMedigun"/>), handed by the host.</summary>
    public MedigunSoundFeed MedigunSounds { get; set; } = new();

    /// <summary>
    /// What a flame's points fly through on a host (B1023), asked at most once a frame or packet: a box of a half extent swept from a place
    /// to another, as `UTIL_TraceRay` under `MASK_SOLID` and `COLLISION_GROUP_DEBRIS`, which no player or building stops. Null for no map.
    /// </summary>
    public Func<DemoHost, Func<System.Numerics.Vector3, System.Numerics.Vector3, float, FlameHit?>?>? FlameTrace { get; init; }

    /// <summary>
    /// On a host, where a wrangled sentry's laser ends (`c_obj_sentrygun.cpp:412-440`, B1310): the sentry, its enemy, and the player it aims itself
    /// at or null. Asked at most once a frame, with the first such sentry. Null for no map, and for a sentry with no such muzzle.
    /// </summary>
    public Func<DemoHost?, Func<ClientEntity, ClientEntity, ClientEntity?, System.Numerics.Vector3?>?>? LaserEnds { get; init; }

    /// <summary>
    /// On a host, `UTIL_TraceLine( …, MASK_SHOT &amp; ~CONTENTS_HITBOX, player )` (`tf_weapon_mechanical_arm.cpp:392`, B1310): a player it passes over, its
    /// start and its end, to where it stopped and whether that was on a player. Null for no map.
    /// </summary>
    public Func<DemoHost?, Func<int, System.Numerics.Vector3, System.Numerics.Vector3, (System.Numerics.Vector3 End, bool Player)>?>? ShotLines { get; init; }

    /// <summary>
    /// `C_BaseAnimating::GetAttachment( number, matrix )` (`c_baseanimating.cpp:2148-2158`) of an entity on a host: the attachment's
    /// place in the world, twelve floats, from bones set up on demand; null where it answers false. The entity's index, then the
    /// attachment's number, from 1. Null for no map, whose models hold the bones.
    /// </summary>
    public Func<DemoHost, int, int, float[]?>? AttachmentToWorld { get; init; }

    /// <summary>
    /// Asks where the attachment of each brush hung from one stands this frame, which every trace of the brush then reads
    /// (<see cref="ClientEntity.AbsOrigin"/>; B942). `GetParentToWorldTransform` (`c_baseentity.cpp:4330-4338`) asks it as the
    /// brush's place is next wanted after its parent moved, and keeps the answer until the parent moves again.
    /// </summary>
    /// <param name="host">The host whose list this is.</param>
    /// <remarks>
    /// Run once the frame's animation is where its bones are asked for, before anything is traced in `SimulateEntities`. A trace
    /// before that, prediction's among them, meets it where the last frame left it, as it meets the prop it hangs from.
    /// *Not here yet*: any other entity hung from an attachment, whose parent is most often a player, whom
    /// <see cref="AttachmentToWorld"/> does not pose. Drawn, it is placed by its own draw (`ParentChain`).
    /// </remarks>
    internal void PlaceOnAttachments(DemoHost host)
    {
        foreach (ClientEntity entity in All)
        {
            entity.AttachmentFrame = null;
            if (entity is { ParentAttachment: > 0, IsDormant: false, MoveParent: { } parent, ModelPath: ['*', ..] } &&
                AttachmentToWorld?.Invoke(host, parent.Index, entity.ParentAttachment) is { } placed)
            {
                // `AngleMatrix( vAngles, vOrigin, tempMatrix )` (`:4337`): an origin and angles, so the parent's model scale is left out.
                (float pitch, float yaw, float roll) = ValveMatrix.MatrixAngles(placed);
                float[] frame = new float[ValveMatrix.Length];
                ValveMatrix.AngleMatrix(pitch, yaw, roll, frame);
                (frame[3], frame[7], frame[11]) = (placed[3], placed[7], placed[11]);
                entity.AttachmentFrame = frame;
            }
        }
    }

    /// <summary>The miniguns' and flamethrowers' sound patches (B1023).</summary>
    public SoundPatches WeaponSounds { get; } = new();

    /// <summary>What the crit boosts left outside any player (<see cref="CritBoostGlow"/>), handed by the host.</summary>
    public CritBoostFeed CritBoosts { get; set; } = new();

    /// <summary>The bubbles round players whom a resist keeps (B987), handed by the host.</summary>
    public ResistShields Shields { get; set; } = new();

    /// <summary>The banners on soldiers' backs (B1397).</summary>
    public BuffBanners Banners { get; } = new();

    /// <summary>The shields round wrangled sentries (B1310).</summary>
    public SentryShields SentryShields { get; } = new();

    /// <summary>The words and numbers over those who are hit and healed (B1308).</summary>
    internal HitEffects Hits { get; } = new();

    /// <summary>Where an entity's `ParticleProp()` keeps what its animation events create (B963), handed by the host.</summary>
    internal EffectDispatchFeed Particles { get; set; } = new();

    /// <summary>What the install answers of a player's active weapon for his crit boost; nothing by default.</summary>
    public CritWeaponRules CritRules { get; init; }

    /// <summary>The playback tick of the frame running, which a medigun's sound act and a crit boost are stamped with; set by the host.</summary>
    public int FrameTick { get; set; }

    /// <summary>What each scene file holds, by the name the `Scenes` table gives it; null when the scenes cannot be read.</summary>
    public Func<string, SceneTaunt?>? ScenePlans { get; init; }

    /// <summary>
    /// `CEconItemView::FindAttribute` on a view `Init` from a definition alone: the named attribute's 32 raw bits, or null when
    /// the definition does not carry it or no item schema is loaded.
    /// </summary>
    public Func<int, string, int?>? ItemDefinitionAttribute { get; init; }

    /// <summary>`NEAR_MISS_THRESHOLD` (`c_tf_projectile_arrow.cpp:36`).</summary>
    private const float NearMissThreshold = 120f;

    /// <summary>
    /// `C_TFProjectile_Arrow::ClientThink` (`c_tf_projectile_arrow.cpp:98-140`) for a networked arrow, which is never bone
    /// attached (`AttachEntityToBone`'s callers are client-created arrows only), so the `m_pAttachedTo` branch never runs.
    /// A stopped think still finishes this call, as the engine's does.
    /// </summary>
    private void ArrowThink(ClientEntity arrow, float curtime)
    {
        if (!arrow.NearMiss && curtime > arrow.NextNearMissCheck)
        {
            CheckNearMiss(arrow);
            arrow.NextNearMissCheck = curtime + 0.05f;
        }

        if (arrow.MoveType == MoveTypeNone)
        {
            arrow.Trails?.Struck(this, arrow);
        }

        if (arrow.IsDormant && (arrow.Effects & ClientEntity.NoDrawEffect) == 0)
        {
            SetEffects(arrow, arrow.Effects | ClientEntity.NoDrawEffect);
        }
    }

    /// <summary>`CheckNearMiss` (`:146-158`): a stationary arrow settles the check; a near miss also stops the think.</summary>
    private void CheckNearMiss(ClientEntity arrow)
    {
        if (arrow.MoveType == MoveTypeNone)
        {
            arrow.NearMiss = true;
            return;
        }

        if (PerformNearMiss(arrow, "Weapon_Arrow.Nearmiss", NearMissThreshold))
        {
            arrow.ThinksAlways = false;
            arrow.NearMiss = true;
        }
    }

    /// <summary>
    /// `CTFProjectile_BallOfFire::ClientThink`'s last branch (`tf_projectile_dragons_fury.cpp:532-536`): every fireball but the local player's own
    /// asks until it has its answer, 0.05 seconds or more after it last did, 200 units off.
    /// </summary>
    private void FireballThink(ClientEntity fireball, float curtime)
    {
        if (fireball.Shot.Owner != LocalPlayer && !fireball.NearMiss && curtime - fireball.LastNearMissCheck >= 0.05f)
        {
            fireball.NearMiss = PerformNearMiss(fireball, "Weapon_DragonsFury.Nearmiss", 200f);
            fireball.LastNearMissCheck = curtime;
        }
    }

    /// <summary>The projectiles that passed near the local player this frame, whose sound a trace has yet to allow; forgotten as the next begins.</summary>
    public IReadOnlyList<NearMiss> NearMisses => _nearMisses;

    private readonly List<NearMiss> _nearMisses = [];

    /// <summary>`MOVETYPE_NONE`.</summary>
    private const int MoveTypeNone = 0;

    /// <summary>
    /// `UTIL_BPerformNearMiss` (`cdll_util.cpp:1327-1378`), its answer: both outcomes of its trace return true, so the trace
    /// only chooses whether the near-miss sound plays, which <see cref="ITempEntityReceiver.NearMiss"/> does. A networked arrow is never parented (the server
    /// parents only the grappling hook, `tf_projectile_arrow.cpp:1436`), nor is a player, so each origin is its abs origin.
    /// </summary>
    private bool PerformNearMiss(ClientEntity arrow, string sound, float threshold)
    {
        // `!pLocalPlayer || !pLocalPlayer->IsAlive()`; `IsAlive` is `m_lifeState == LIFE_ALIVE`.
        if (Get(LocalPlayer) is not { IsPlayer: true } local || local.LifeState != 0 || local.Team == arrow.Team)
        {
            return false;
        }

        // `AngleVectors( GetAbsAngles(), &forward )` (`mathlib_base.cpp`), and the point 200 units ahead.
        float pitch = float.DegreesToRadians(arrow.Angles[0]);
        float yaw = float.DegreesToRadians(arrow.Angles[1]);
        (float sp, float cp) = MathF.SinCos(pitch);
        (float sy, float cy) = MathF.SinCos(yaw);
        float[] forward = [cp * cy, cp * sy, -sp];
        float[] from = arrow.Origin;
        float[] player = local.Origin;
        float[] to = [from[0] + (forward[0] * 200f), from[1] + (forward[1] * 200f), from[2] + (forward[2] * 200f)];

        // Moving away: stop checking.
        if (DistanceSquared(to, player) > DistanceSquared(from, player))
        {
            return true;
        }

        // `CalcClosestPointOnLineSegment` (`mathlib_base.cpp`): `CalcClosestPointToLineT`, clamped to the segment.
        float[] direction = [to[0] - from[0], to[1] - from[1], to[2] - from[2]];
        float divisor = Dot(direction, direction);
        float t = divisor < 0.00001f ? 0f : (Dot(direction, player) - Dot(direction, from)) / divisor;
        t = Math.Clamp(t, 0f, 1f);
        float[] closest = [from[0] + (direction[0] * t), from[1] + (direction[1] * t), from[2] + (direction[2] * t)];
        if (MathF.Sqrt(DistanceSquared(player, closest)) > threshold)
        {
            return false;
        }

        System.Numerics.Vector3 start = new(from[0], from[1], from[2]);
        _nearMisses.Add(new NearMiss(arrow.Index, arrow.Shot.Owner, start, start + (new System.Numerics.Vector3(forward[0], forward[1], forward[2]) * 400f), sound));
        return true;
    }

    private static float Dot(float[] a, float[] b) => (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]);

    private static float DistanceSquared(float[] a, float[] b)
    {
        float x = a[0] - b[0];
        float y = a[1] - b[1];
        float z = a[2] - b[2];
        return (x * x) + (y * y) + (z * z);
    }

    /// <summary>
    /// `C_BaseAnimating::OnDataChanged` (`c_baseanimating.cpp:4968-5060`), its interpolation half: `ResetLatched` on creation
    /// (`:5004-5006`; the model-changed half never fires, `ValidateModelIndex` having already set the model), then a
    /// client-side entity's flipped `m_bClientSideFrameReset` runs `ResetClientsideFrame`, `SetCycle( 0 )` (`:5022-5029`,
    /// `c_baseanimating.h:348`). Not ported: the ragdoll and restored-sequence branches, whose entities the client builds.
    /// </summary>
    private static void AnimatingOnDataChanged(ClientEntity entity, bool created, float curtime)
    {
        if (created)
        {
            ResetLatched(entity, curtime);
        }

        if (entity.ClientSideAnimation && entity.ClientSideFrameReset != entity.LastClientSideFrameReset)
        {
            entity.Cycle[0] = 0f;
        }
    }

    /// <summary>
    /// The creation half of `C_TFBaseRocket::PostDataUpdate` (`tf_weaponbase_rocket.cpp:187-216`), the same in
    /// `C_TFBaseProjectile` (`tf_projectile_base.cpp:257-286`), and of `C_TFWeaponBaseGrenadeProj::OnDataChanged` without the
    /// rotation: the histories cleared, an origin a second back by `m_vInitialVelocity`, then the current one. The rotation
    /// takes the current angles twice, both stamped a second back (`:263`, `:269`).
    /// </summary>
    private static void SeedSpawnHistory(ClientEntity entity, float curtime, bool rotation)
    {
        float changeTime = LastSimulationChangeTime(entity, curtime);
        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        InterpolatedVar angles = entity.WatcherOf(entity.Angles)!;
        origin.ClearHistory();
        if (rotation)
        {
            angles.ClearHistory();
        }

        float[] behind = new float[3];
        for (int axis = 0; axis < 3; axis++)
        {
            behind[axis] = entity.Origin[axis] - entity.InitialVelocity[axis];
        }

        origin.AddToHead(changeTime - 1f, behind, flushNewer: false);
        if (rotation)
        {
            angles.AddToHead(changeTime - 1f, entity.Angles, flushNewer: false);
        }

        origin.AddToHead(changeTime, entity.Origin, flushNewer: false);
        if (rotation)
        {
            angles.AddToHead(changeTime - 1f, entity.Angles, flushNewer: false);
        }
    }

    /// <summary>`GetLastChangeTime( LATCH_SIMULATION_VAR )` (`c_baseentity.cpp:5964-5992`): the simulation time, or curtime for none.</summary>
    private static float LastSimulationChangeTime(ClientEntity entity, float curtime)
    {
#pragma warning disable S1244 // Valve's own exact compare: `if ( st == 0.0f )` (`:5982`).
        return entity.SimulationTime == 0f ? curtime : entity.SimulationTime;
#pragma warning restore S1244
    }

    /// <summary>
    /// `OnDataUnchangedInPVS` (`c_baseentity.cpp:2662-2668`), for an entity a packet holds but did not change:
    /// `HierarchySetParent( m_hNetworkMoveParent )`, so a parent that resolves since the entity's last delta links now.
    /// `MarkMessageReceived` is not ported.
    /// </summary>
    /// <param name="entity">The unchanged entity.</param>
    /// <param name="parent">`m_hNetworkMoveParent.Get()` now, an index, or null.</param>
    public void OnDataUnchangedInPVS(ClientEntity entity, int? parent)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.ResolvedMoveParent = parent;
        HierarchySetParent(entity, parent is { } index ? Get(index) : null);
    }

    /// <summary>`PostDataUpdate` (`c_baseentity.cpp:2538-2657`), the interpolation half.</summary>
    /// <param name="entity">The entity the wire just wrote.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    /// <param name="clock">The frame's clocks.</param>
    public void PostDataUpdate(ClientEntity entity, bool created, ClientFrameClock clock)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.MoveToLastReceivedPosition(created && entity.IsRagdollRenderFx);

#pragma warning disable S1244 // Valve's own exact compares (`:2570-2573`): any change at all is a change.
        bool animTimeChanged = entity.AnimTime != entity.OldAnimTime;
        bool simTimeChanged = entity.SimulationTime != entity.OldSimulationTime;
#pragma warning restore S1244
        bool originChanged = !entity.OldOrigin.AsSpan().SequenceEqual(entity.Origin);
        bool anglesChanged = !entity.OldAngles.AsSpan().SequenceEqual(entity.Angles);

        // A predictable only stores the last networked value; prediction latches it (`:2578-2598`).
        if (animTimeChanged && !entity.Predictable)
        {
            OnLatchInterpolatedVariables(entity, ClientEntity.LatchAnimationVar, clock);
        }

        if ((originChanged || anglesChanged || simTimeChanged) && !entity.Predictable)
        {
            OnLatchInterpolatedVariables(entity, ClientEntity.LatchSimulationVar, clock);
        }

        // `HierarchySetParent( m_hNetworkMoveParent )` (`:2604`), after the latch: the latch saw the previous links.
        HierarchySetParent(entity, entity.ResolvedMoveParent is { } parent ? Get(parent) : null);

        // `ValidateModelIndex` (`:2609`).
        SetModelPointer(entity, clock.CurTime);

        if (created)
        {
            ResetLatched(entity, clock.CurTime);
        }

        // `CheckInitPredictable( "PostDataUpdate" )` (`:2622`), after the latch above saw it unpredictable (B959).
        CheckInitPredictable(entity);

        if (entity.Teleported || entity.IsNoInterpolationFrame)
        {
            AddToTeleportList(entity);
        }

        // "if we changed parents" and "if ShouldDraw state changes, recalculate visibility" (`:2646-2656`).
        if (entity.OldMoveParent != entity.NetworkMoveParent || entity.OldShouldDraw != entity.ShouldDraw)
        {
            UpdateVisibility(entity);
        }

        if (entity.IsAnimating)
        {
            AnimatingPostDataUpdate(entity, clock.CurTime);
        }

        // `C_BasePlayer::PostDataUpdate`, after the base: the local player's rotation is the engine's view angles
        // (`c_baseplayer.cpp:865-883`), before `PostNetworkDataReceived` saves the original, and on creation his
        // `pl.v_angle` too (`:871`).
        if (entity.IsPlayer && entity.Index == LocalPlayer)
        {
            if (created)
            {
                LocalViewAngles = _engineViewAngles;
            }

            SetLocalAngles(entity, _engineViewAngles);

            // `if ( !m_bWasFreezeFraming && GetObserverMode() == OBS_MODE_FREEZECAM )` (`:885-888`), and the mixer with it.
            WriteSoundMixer(SoundMixerChoice.Updated(created, entity.FreezeFrameStart is not null, entity.InFreezeCam));
            entity.FreezeFrameStart = entity.InFreezeCam ? entity.FreezeFrameStart ?? clock.CurTime : null;
        }

        // Its tail, every player: "If we are updated while paused, allow the player origin to be snapped by the server"
        // (`c_baseplayer.cpp:957-961`; B949), on `IsPaused()` or a changed `m_ubInterpolationFrame` as the update found it
        // (`bForceEFNoInterp`, `:843`). The teleport list does not cover the second: a later packet in the same frame copies
        // the counter forward, and `ProcessTeleportList` then drops him without a reset (`c_baseentity.cpp:3067-3079`).
        if (entity.IsPlayer && (EnginePaused || entity.IsNoInterpolationFrame))
        {
            ResetLatched(entity, clock.CurTime);
        }

        // `C_BaseViewModel::PostDataUpdate` latches its animation variables after the base, predictable or not
        // (`c_baseviewmodel.cpp:488-492`).
        if (entity.IsViewModel)
        {
            OnLatchInterpolatedVariables(entity, ClientEntity.LatchAnimationVar, clock);
        }

        // The rocket's and base projectile's own `PostDataUpdate`, after `BaseClass::PostDataUpdate` (`:189`, `:259`).
        if (created && entity.Projectile is ProjectileKind.Rocket or ProjectileKind.BaseProjectile)
        {
            SeedSpawnHistory(entity, clock.CurTime, rotation: true);
        }

        // `C_SceneEntity::PostDataUpdate`, after the base (`c_sceneentity.cpp:260-361`).
        entity.Scene?.PostDataUpdate(this, created, ScenePlans, clock.CurTime);

        // `C_ParticleSystem::PostDataUpdate`, after the base (`c_particle_system.cpp:84-114`).
        entity.ParticleSystem?.PostDataUpdate(this, entity, created);
    }

    /// <summary>
    /// `C_BaseEntity::SetModelPointer` (`c_baseentity.cpp:1782-1792`) of <see cref="ClientEntity.ModelPath"/>: when the model
    /// changes, `OnNewModel`, then `UpdateVisibility`.
    /// </summary>
    /// <param name="entity">The entity, its path already the one to hold.</param>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    internal void SetModelPointer(ClientEntity entity, float curtime)
    {
        if (!string.Equals(entity.ModelPath, entity.LoadedModelPath, StringComparison.Ordinal))
        {
            OnNewModel(entity, curtime);
            UpdateVisibility(entity);
        }
    }

    /// <summary>
    /// `C_BaseAnimating::OnNewModel`'s interpolation half (`c_baseanimating.cpp:1021-1189`). With no studio header it
    /// returns before any of it (`:1042-1043`, `:1070-1072`); with one it ends in `UpdateRelevantInterpolatedVars` (`:1186`).
    /// </summary>
    private void OnNewModel(ClientEntity entity, float curtime)
    {
        AnimatingOnNewModel(entity, curtime);

        // `C_TFPlayer::OnNewModel` after `BaseClass::OnNewModel()` (`c_tf_player.cpp:5345-5361`).
        entity.AnimState?.OnNewModel(entity, Gestures);

        // `C_ObjectSentrygun::OnNewModel` (`c_obj_sentrygun.cpp:609-613`).
        entity.Building?.NewModel(this, entity);
        entity.Sentry?.NewModel();
    }

    private void AnimatingOnNewModel(ClientEntity entity, float curtime)
    {
        entity.LoadedModelPath = entity.ModelPath;

        // `CTFMinigun::OnNewModel` (`tf_weapon_minigun.cpp:1052-1060`); zero already for anything else.
        entity.Barrel = default;

        // `m_SequenceTransitioner.RemoveAll()` (`c_baseanimating.cpp:1026`), header or not.
        entity.Transitions.Clear();

        // "" is the NULL model (`SetModelByIndex` of an index no table holds), which has no studio header to read.
        entity.Model = entity.ModelPath is { Length: > 0 } path ? modelFacts?.Invoke(path) : null;

        // `C_BaseAnimatingOverlay::OnNewModel` after the base, header or not: "Clear out animation layers", the live
        // values only (`c_baseanimatingoverlay.cpp:554-566`, `C_AnimationLayer::Reset`, `client/animationlayer.h:64-76`).
        foreach (VarMapEntry layer in entity.Layers)
        {
            Array.Clear(layer.Data);
            layer.Data[ClientEntity.LayerOrder] = SceneAnimationLayers.MaximumOverlays;
        }

        if (!entity.IsAnimating || entity.Model is not { } model)
        {
            return;
        }

        // `m_iv_flPoseParameter.SetMaxCount( numposeparams )` and each one's loop (`:1124-1138`); a server entity's
        // parameters are not zeroed (`IsServerEntity`, `:1134`).
        InterpolatedVar poses = entity.WatcherOf(entity.PoseParameters)!;
        poses.SetMaxCount(model.PoseParameterLoops.Count, curtime, entity.PoseParameters);
        for (int i = 0; i < Math.Min(model.PoseParameterLoops.Count, poses.MaxCount); i++)
        {
            poses.SetLooping(model.PoseParameterLoops[i], i);
        }

        // The controllers: `SetMaxCount`, each one's loop by its rotation, then `SetBoneController( i, 0.0 )` writes the
        // live value only (`:1140-1149`).
        int controllers = Math.Min(model.BoneControllers.Count, ClientEntity.MaxBoneControllers);
        InterpolatedVar encoded = entity.WatcherOf(entity.EncodedControllers)!;
        encoded.SetMaxCount(controllers, curtime, entity.EncodedControllers);
        for (int i = 0; i < controllers; i++)
        {
            encoded.SetLooping(model.BoneControllers[i].Rotates, i);
            entity.EncodedControllers[i] = ModelBoneController.EncodedZero(model.BoneControllers, i);
        }

        // `InitModelEffects()` (`:1151`).
        InitModelEffects(entity);

        // "If we didn't have a model before, then we might need to go in the interpolation list now." (`:1156-1158`)
        if (ShouldInterpolate(entity))
        {
            AddToInterpolationList(entity);
        }

        // `ShouldResetSequenceOnNewModel` (`:6548-6551`), then `SetSequence` (`:1170-1178`). **Never a view model** (`baseviewmodel_shared.h:166`,
        // B1070): the next weapon's draw can have the last one's number, and is then not sent. Nor a number the new model lacks (`:1172-1175`); a count of 0
        // is a model whose animations are not known here.
        if ((!entity.ReceivedSequence && !entity.IsViewModel) || (model.SequenceCount > 0 && entity.Sequence >= model.SequenceCount))
        {
            entity.Sequence = 0;
        }

        UpdateRelevantInterpolatedVars(entity);
    }

    /// <summary>
    /// `C_BaseAnimating::UpdateRelevantInterpolatedVars` (`c_baseanimating.cpp:872-884`): with a studio header the
    /// animating variables are added, the cycle excluded from automatic interpolation for client-side animation; without
    /// one they are removed. `CStudioHdr::SequencesAvailable` (`studio.cpp:794-808`, called at `c_baseanimating.cpp:876`)
    /// is false only for a header with include models whose virtual model does not compose; that case is not ported, and
    /// whether the model cache ever fails to compose one is not read. A predicted one has none: the recorder, his view
    /// models and his weapons (B1227). A demo plays no client-created entity, and one marked for deletion is not updated.
    /// </summary>
    private static void UpdateRelevantInterpolatedVars(ClientEntity entity)
    {
        if (entity.Model is not null && !entity.Predictable)
        {
            entity.AddBaseAnimatingInterpolatedVars();
        }
        else
        {
            entity.RemoveBaseAnimatingInterpolatedVars();
        }
    }

    /// <summary>`C_BaseAnimating::PostDataUpdate` after the base (`c_baseanimating.cpp:4685-4750`), its interpolation half.</summary>
    private void AnimatingPostDataUpdate(ClientEntity entity, float curtime)
    {
        // `AddToClientSideAnimationList` and `RemoveFromClientSideAnimationList` (`:6316-6364`) each act only on a
        // change of membership; a join computes the entry's flags, then each runs `UpdateRelevantInterpolatedVars`.
        if (entity.ClientSideAnimation)
        {
            entity.Cycle[0] = entity.OldCycle;
            if (!entity.IsOnClientSideAnimationList)
            {
                entity.IsOnClientSideAnimationList = true;
                _clientSideAnimationList.Add(entity);
                ClientSideAnimationChanged(entity);
                UpdateRelevantInterpolatedVars(entity);
            }
        }
        else if (entity.IsOnClientSideAnimationList)
        {
            RemoveFromClientSideAnimationList(entity);
            UpdateRelevantInterpolatedVars(entity);
        }

        // "Cycle change? Then re-render" (`:4697-4735`): the flags again when the sequence, a pose parameter or a
        // controller differs from what `PreDataUpdate` kept.
#pragma warning disable S1244 // Valve's own exact compares (`:4701`, `:4711`, `:4721`).
        bool animationChanged = entity.OldCycle != entity.Cycle[0] ||
            !entity.OldEncodedControllers.AsSpan().SequenceEqual(entity.EncodedControllers) ||
            !entity.OldPoseParameters.AsSpan().SequenceEqual(entity.PoseParameters);
#pragma warning restore S1244
        if ((animationChanged || entity.OldSequence != entity.Sequence) && entity.ClientSideAnimation)
        {
            ClientSideAnimationChanged(entity);
        }

        // "reset prev cycle if new sequence", unless the model is a static prop or there is no header (`:4737-4749`).
        if (entity.NewSequenceParity != entity.PrevNewSequenceParity && entity.Model is { StaticProp: false })
        {
            entity.WatcherOf(entity.Cycle)!.Reset(curtime, entity.Cycle);
        }
    }

    /// <summary>
    /// `InterpolateServerEntities` (`c_baseentity.cpp:3219-3265`): the teleport list, then every entity on the
    /// interpolation list.
    /// </summary>
    /// <param name="clock">The frame's clocks.</param>
    /// <param name="interpolate">`s_bInterpolate`: `cl_interpolate`, not a timedemo, not paused.</param>
    /// <param name="extrapolate">`cl_extrapolate` and not paused.</param>
    public void InterpolateServerEntities(ClientFrameClock clock, bool interpolate, bool extrapolate)
    {
        float? lastTimeStamp = extrapolate ? clock.LastTimeStamp : null;
        ProcessTeleportList(clock.CurTime);

        // ProcessInterpolatedList (`:3123-3136`): an entity can leave the list while it is walked, so walk a copy.
        foreach (ClientEntity entity in _interpolationList.ToArray())
        {
            Interpolate(entity, clock, interpolate, lastTimeStamp);
        }
    }

    /// <summary>
    /// The frame TF2 draws while its demo is paused (B399, B944): `InterpolateServerEntities` with `s_bInterpolate` false
    /// (`c_baseentity.cpp:3226-3229`) runs `BaseInterpolatePart1`'s `MoveToLastReceivedPosition( false )` on each entity of
    /// the interpolation list (`:2843-2849`, `:3020-3027`), which then draws at its last received origin and angles; a
    /// viewmodel works its cycle out again, at the whole tick (<see cref="ViewModelCycle"/>, B951), and every other
    /// interpolated value keeps the last frame's. Held while the viewer is paused and given back by
    /// <see cref="ReleasePaused"/> before the next frame runs, so the viewer's pause changes nothing played (D279), and the
    /// animation events walk on from the cycle played (B541). The
    /// engine's frame also takes each entity off the list, which this leaves, for the same reason.
    /// </summary>
    /// <param name="curtime">A paused frame's `gpGlobals->curtime`: the client tick with no remainder (<see cref="DemoHost.WholeTickTime"/>).</param>
    public void HoldPaused(float curtime)
    {
        if (_pausedHold is not null)
        {
            return;
        }

        _pausedHold = [];
        foreach (ClientEntity entity in _interpolationList)
        {
            _pausedHold.Add((entity, [.. entity.Origin], [.. entity.Angles], entity.Cycle[0]));
            entity.MoveToLastReceivedPosition(false);
            entity.Boss?.HoldPaused(entity);
            entity.Soul?.Place(entity);
            if (entity.IsViewModel)
            {
                entity.Cycle[0] = ViewModelCycle(entity, curtime, paused: true);
            }
        }
    }

    /// <summary>Gives back what <see cref="HoldPaused"/> moved; nothing when nothing is held.</summary>
    /// <returns>Whether anything was held.</returns>
    public bool ReleasePaused()
    {
        if (_pausedHold is not { } held)
        {
            return false;
        }

        foreach ((ClientEntity entity, float[] origin, float[] angles, float cycle) in held)
        {
            origin.CopyTo(entity.Origin, 0);
            angles.CopyTo(entity.Angles, 0);
            entity.Cycle[0] = cycle;
        }

        _pausedHold = null;
        return true;
    }

    /// <summary>Whether the entities stand as <see cref="HoldPaused"/> put them.</summary>
    internal bool HoldsPaused => _pausedHold is not null;

    /// <summary>The origins, angles and cycles <see cref="HoldPaused"/> moved, or null when nothing is held.</summary>
    private List<(ClientEntity Entity, float[] Origin, float[] Angles, float Cycle)>? _pausedHold;

    /// <summary>
    /// What `CPrediction::Update` leaves on the local player (D205, B862): each command's origin latched at its `curtime`
    /// as `RunSimulation` latches it (`prediction.cpp:1195-1282`), the final predicted time (`:1650-1653`), and the velocity
    /// `FinishMove` wrote, which `EstimateAbsVelocity` reads.
    /// </summary>
    /// <param name="tick">The whole tick the demo has read through, which <see cref="LocalPrediction"/> is asked with.</param>
    /// <param name="tickCount">
    /// `gpGlobals->tickcount`, which his simulation guard compares (`c_baseplayer.cpp:2351-2355`) and prediction never sets
    /// (<see cref="DemoHost.TickCount"/>).
    /// </param>
    /// <remarks>
    /// First the reset an acknowledgement with errors asks for (<see cref="PostNetworkDataReceived"/>).
    /// **Not ported:** `CheckError`'s own `ResetLatched` from `NotePredictionError` (`prediction.cpp:128-200`,
    /// `c_baseplayer.cpp:2641-2660`), and the frames the port declines (<c>RecorderPrediction</c>), which latch nothing where
    /// the engine would have predicted. Only his origin is set from the command; every other latched variable, his and every
    /// other predictable's, keeps its networked value, as the restore leaves it for what this port does not predict.
    /// </remarks>
    public void RunPrediction(int tick, int tickCount) => RunPrediction(tick, tickCount, null);

    /// <summary>
    /// <see cref="RunPrediction(int, int)"/> with the frame's prediction asked of <paramref name="predict"/>, after the original
    /// data is restored (`prediction.cpp:1781-1784`) and before `ComputeFirstCommandToExecute` spends the acknowledgement
    /// its `skipahead` is counted from, so it reads what the packet left on every predictable.
    /// </summary>
    /// <param name="predict">The frame's prediction; null, or a null answer, when the port declines to run it.</param>
    /// <remarks>Every call is at tick count 0, so a second call is a second pass at the same tick.</remarks>
    internal void RunPrediction(Func<PredictedFrame?>? predict) => RunPrediction(0, 0, predict ?? NoPrediction);

    /// <summary>
    /// The commands whose landing this frame's prediction ran for the first time (<see cref="PredictedCommand.Landing"/>),
    /// oldest first: the local player's landing sounds. Empty in a frame that ran no prediction, a skip's.
    /// </summary>
    public IReadOnlyList<PredictedCommand> Landings => _landingsFrame == FrameCount ? _landings : [];

    private readonly List<PredictedCommand> _landings = [];

    /// <summary>
    /// What the local player's weapons sounded in the commands this frame's prediction ran for the first time (B945), oldest
    /// first; forgotten with <see cref="FiredEvents"/> as the next frame begins.
    /// </summary>
    public IReadOnlyList<OwnSound> OwnSounds => _ownSounds;

    private readonly List<OwnSound> _ownSounds = [];

    /// <summary>
    /// The shots the last prediction pass fired, a command run again among them (<see cref="OwnShot.FirstTime"/>). One
    /// pass's and not the frame's: each is traced against the world its pass ran in (<see cref="ITempEntityReceiver.Shoot"/>).
    /// </summary>
    public IReadOnlyList<OwnShot> OwnShots => _ownShots;

    private readonly List<OwnShot> _ownShots = [];

    /// <summary>A predicted command's shot.</summary>
    /// <param name="shot">The shot.</param>
    public void AddOwnShot(OwnShot shot) => _ownShots.Add(shot);

    /// <summary>`gpGlobals->tickcount` in the last prediction pass, which no command moves and an entity's think waits by.</summary>
    public int PredictionTickCount { get; private set; }

    /// <summary>The swings that landed in the last prediction pass, kept as <see cref="OwnShots"/> are.</summary>
    public IReadOnlyList<OwnSmack> OwnSmacks => _ownSmacks;

    private readonly List<OwnSmack> _ownSmacks = [];

    /// <summary>A swing landing in a predicted command.</summary>
    /// <param name="smack">The swing.</param>
    public void AddOwnSmack(OwnSmack smack) => _ownSmacks.Add(smack);

    /// <summary>A sound of a command predicted for the first time.</summary>
    /// <param name="sound">The sound.</param>
    public void AddOwnSound(OwnSound sound)
    {
        // His airblast (`FireAirBlast`, `tf_weapon_flamethrower.cpp:965-1022`): `StopFlame`, then `StartFlame`'s effect with its sound.
        if (sound is { FromWeapon: true, Script: null } && Get(sound.Weapon) is { Flamethrower: { } flame } gun)
        {
            flame.OwnAirBlast(this, gun);
        }

        _ownSounds.Add(sound);
    }

    /// <summary>The syringes the local player's commands fired for the first time this frame (B1032), kept as <see cref="OwnSounds"/> are.</summary>
    public IReadOnlyList<OwnSyringe> OwnSyringes => _ownSyringes;

    private readonly List<OwnSyringe> _ownSyringes = [];

    /// <summary>A syringe of a command predicted for the first time.</summary>
    /// <param name="syringe">The syringe.</param>
    public void AddOwnSyringe(OwnSyringe syringe) => _ownSyringes.Add(syringe);

    /// <summary>The Dragon's Fury shots whose think asked for their client half this frame (B1032), kept as <see cref="OwnSounds"/> are.</summary>
    public IReadOnlyList<ClientFireball> Fireballs => _fireballs;

    private readonly List<ClientFireball> _fireballs = [];

    /// <summary>A fireball's think asking for its client half.</summary>
    /// <param name="fireball">The fireball.</param>
    internal void AddFireball(ClientFireball fireball) => _fireballs.Add(fireball);

    /// <summary>
    /// The local player's `m_vecVelocity` and whether `GetGroundEntity()` holds one, as this frame's prediction left them
    /// on him, or as the packet left them where none ran; null with no local player.
    /// </summary>
    public PredictedMotion? LocalMotion =>
        Get(LocalPlayer) is { } local
            ? new PredictedMotion((local.Velocity[0], local.Velocity[1], local.Velocity[2]), local.GroundEntity is not null)
            : null;

    /// <summary>The <see cref="FrameCount"/> <see cref="_landings"/> were predicted in.</summary>
    private int _landingsFrame;

    /// <summary>The ask that declines, so a null one given to the test form never reaches <see cref="LocalPrediction"/>.</summary>
    private static readonly Func<PredictedFrame?> NoPrediction = () => null;

    /// <summary>
    /// Both forms: <paramref name="predict"/> when given, else <see cref="LocalPrediction"/> asked with
    /// <paramref name="tick"/>. No delegate is held on the list: a checkpoint shares delegates (`StateCopy.Immutable`), so
    /// one closed over this list would ask a resumed copy's prediction of the list it was copied from.
    /// </summary>
    private void RunPrediction(int tick, int tickCount, Func<PredictedFrame?>? predict)
    {
        // A frame that reads a delta predicts twice (`0x1800881c0`, then the frame's end), and the first pass is the first
        // to run a command just read: what it played is the frame's as much as the second's.
        if (_landingsFrame != FrameCount)
        {
            _landings.Clear();
            _landingsFrame = FrameCount;
        }

        PredictionTickCount = tickCount;
        _ownShots.Clear();
        _ownSmacks.Clear();
        if (Get(LocalPlayer) is not { } local)
        {
            return;
        }

        // "Always using current view angles no matter what" (`prediction.cpp:1750-1754`); with `cl_predict` off, his
        // `pl.v_angle` as well, and nothing more (`:1761-1768`).
        SetLocalAngles(local, _engineViewAngles);
        if (!ClientPredicts)
        {
            LocalViewAngles = _engineViewAngles;
            return;
        }

        // Nothing asks whether he is predictable (`:1742-1788`, `:1570-1698`): the pass runs for whatever is, and
        // `Perform` decides whether a command reaches him (B958).

        // Prediction starts from what the packet left, never from an interpolated value (`:1454-1455`, `:1476-1478`,
        // `:1781-1784`): for a field this port does not simulate, the original data and every predicted frame agree.
        foreach (ClientEntity entity in All)
        {
            if (!entity.Predictable)
            {
                continue;
            }

            foreach (VarMapEntry entry in entity.Vars)
            {
                entry.Original?.CopyTo(entry.Data, 0);
            }
        }

        // The copied fields: `RestoreOriginalEntityState` (`:1781-1784`), then `ComputeFirstCommandToExecute`'s restore.
        // The engine skips the first without a new world update (`received_new_world_update`, `:1716-1726`), where the second
        // always restores a whole slot, so the order of the two decides nothing; and here every acknowledgement comes with
        // one (`PostNetworkDataReceived` runs only at the end of an entity update), so the flag decides no branch either.
        RestorePredictedFrame(-1);
        PredictedFrame? frame = predict is null ? LocalPrediction?.Invoke(tick, Input, this) : predict();
        int skip = FirstCommandToExecute(local, frame?.Outstanding ?? 0);

        // `PerformPrediction` returns false when its `i`, `1 + skipahead`, starts past `MULTIPLAYER_BACKUP` (`:1692-1695`),
        // which only the shift's skip can, after an acknowledgement that went back; its loop runs nothing, and `_Update`
        // returns before the view angles (`:1787-1788`).
        if (skip + 1 > CommandBuffer.MultiplayerBackup)
        {
            return;
        }

        if (frame is not null)
        {
            _skipped = skip;
            Perform(local, frame, skip, tickCount);
            (_skipped, _ran) = (0, -1);
        }

        // "Overwrite predicted angles with the actual view angles" (`:1790-1791`), whether or not a command ran.
        SetLocalAngles(local, _engineViewAngles);
    }

    /// <summary>
    /// `PerformPrediction`'s loop (`prediction.cpp:1611-1679`) from <paramref name="skip"/>, at <paramref name="tickCount"/>,
    /// the `gpGlobals->tickcount` his simulation guard compares, which prediction never changes.
    /// </summary>
    private void Perform(ClientEntity local, PredictedFrame predicted, int skip, int tickCount)
    {
        // Before he is predictable his command reaches him only through a predictable carried on him: its
        // `PhysicsSimulate` simulates its move parent first (`physics_main_shared.cpp:1794-1797`), and his
        // `m_nSimulationTick` guard (`c_baseplayer.cpp:2351-2355`), which `RunSimulation` resets only on predictables
        // (`prediction.cpp:1213-1220`), lets one command through a tick, across every pass at that tick (B958). Of the three
        // kinds this port predicts, only a TF weapon has a move parent, and it is its owner.
        bool reachesHim = local.Predictable;
        if (!reachesHim)
        {
            foreach (ClientEntity entity in All)
            {
                reachesHim |= entity.Predictable && entity.MoveParent == local;
            }
        }

        // His `m_flCurrentTauntMoveSpeed`, restored to what was acknowledged and moved on by each command (B1097).
        float tauntSpeed = local.CurrentTauntMoveSpeed ?? 0f;

        // `PerformPrediction`'s loop (`:1611-1679`): command `i` from `1 + skipahead`, its results in slot `i − 1`, and none
        // past the outgoing command (`:1617-1618`). Each move is made as the loop comes to it, after the weapons of the one before.
        int index = -1;
        foreach (PredictedCommand moved in predicted.Commands.Take(predicted.Outstanding))
        {
            index++;

            // A skipped command is never visited: his state stays the slot the restore put back (`:1455`, `:1478`). A run
            // command's is what it left, which this port holds as that command's recorded motion: `FinishMove` writes it to
            // both origins (`prediction.cpp:710`, `:721`).
            if (index < skip)
            {
                tauntSpeed = moved.TauntMoveSpeed ?? tauntSpeed;
                continue;
            }

            // `curtime` is his tick base as the command starts (`:1635`). While he is predictable that is the recorded one,
            // since every pass restores him; before, nothing restores him, so it is where his networked one and the commands
            // that reached him left it.
            PredictedCommand command = local.Predictable
                ? moved
                : moved with { TickBase = local.TickBase, CurTime = null };
            float changeTime = command.ChangeTime(IntervalPerTick);

            // `RunSimulation` resets the guard on every predictable for each command (`:1213-1220`), him included once he
            // is one; his `PhysicsSimulate` then runs only where it does not hold the tick (`c_baseplayer.cpp:2351-2355`).
            // Only his guard is held: the port simulates no other entity through `PhysicsSimulate`.
            if (local.Predictable)
            {
                local.SimulationTick = -1;
            }

            // Every predictable has its `OnDataChanged` this frame, whatever the packets brought (`:1255-1258`): so his weapons ask for their
            // models again, as a taunt's prop taken by one he no longer holds has to be given back.
            foreach (ClientEntity entity in All)
            {
                if (entity.Predictable)
                {
                    AddDataChangeEvent(entity, curtime: null);
                }
            }

            bool runsHim = reachesHim && local.SimulationTick != tickCount;
            if (runsHim)
            {
                local.SimulationTick = tickCount;

                // His `SharedThink` is his command's own (`tf_player_shared.cpp:1425-1430`, `C_TFPlayer::UpdateTimers`, `c_tf_player.cpp:6149-6152`).
                local.SharedThinkTime = changeTime;
                local.Kart?.Think(this, local, local.SharedConditions, tauntSpeed);
                tauntSpeed = command.TauntMoveSpeed ?? tauntSpeed;

                // ponytail: his origin is the command's recorded result, which assumes the commands before it ran from his
                // restored state. Before he is predictable that holds only for the first command to reach him; a later
                // one (a later tick in the same window, with a skip) runs from where the earlier left him. Movement run on
                // the host replaces the recorded result with group G step 3b+3c, before group G merges.
                Moved(local, command);
                HalloweenKart.Moved(this, local, command);

                // `SetTauntYaw` (`tf_player_shared.cpp:13201-13209`), whose `SetLocalAngles` the pass's end writes over, and
                // `Vehicle_LeanAccel`: what the move left the anim state, a command run again among them (B899).
                if (command.TauntYaw is { } tauntYaw)
                {
                    local.PrevTauntYaw = local.TauntYaw;
                    local.TauntYaw = tauntYaw;
                }

                if (command.VehicleLeanAccel is { } lean)
                {
                    local.AnimState?.VehicleLeanAccel(lean, command.Paused ? 0f : IntervalPerTick);
                }

                // His `PhysicsSimulate` runs the command (`RunCommand`, `prediction.cpp:882-980`) at its curtime, its
                // effects only the first time it is predicted (`:1208`, `:1632`, `:1675`).
                bool firstTime = command.Sequence is not { } sequence || !Input.HasBeenPredicted(sequence);
                if (firstTime)
                {
                    TurnHeldBarrel(local, command);
                }

                CommandSimulation?.Invoke(this, command, firstTime);
                _ran = index;

                // `PlayStepSound` plays in prediction only `IsFirstTimePredicted` (`baseplayer_shared.cpp:673-676`).
                if (firstTime && command.Landing is not null)
                {
                    _landings.Add(command);
                }
            }

            // `cmd->hasbeenpredicted = true` for every walked command, whether it reached him or not (`:1675`).
            if (command.Sequence is { } predictedNow)
            {
                Input.MarkPredicted(predictedNow, command.Paused);
            }

            ClientFrameClock latch = new(changeTime, IntervalPerTick, changeTime);

            // Every predictable, him first (`:1223-1277`); only a player-simulated one is skipped, and only a beam is
            // (`beam_shared.cpp:570`), which this list does not hold.
            if (local.Predictable)
            {
                OnLatchInterpolatedVariables(local, ClientEntity.LatchSimulationVar | ClientEntity.LatchAnimationVar, latch, omitLastNetworked: true);
            }

            foreach (ClientEntity entity in All)
            {
                if (entity.Predictable && entity != local)
                {
                    OnLatchInterpolatedVariables(
                        entity, ClientEntity.LatchSimulationVar | ClientEntity.LatchAnimationVar, latch, omitLastNetworked: true);
                }
            }

            // `RunCommand` advances his tick base (`:975-978`), only where it ran.
            if (runsHim)
            {
                local.TickBase = command.TickBaseAfter;
            }

            // `StorePredictionResults( i − 1 )` (`:1646`), then `m_nCommandsPredicted = i` (`:1648`).
            foreach (ClientEntity entity in All)
            {
                if (entity.Predictable)
                {
                    entity.StorePredicted(index);
                }
            }

            _commandsPredicted = index + 1;

            // `m_nFinalPredictedTick = m_nTickBase` at the outgoing command (`:1650-1653`): his tick base after it, one tick
            // past the time it ran at, or at it when it ran paused (`if ( gpGlobals->frametime > 0 ) m_nTickBase++`,
            // `:975-978`; B949), or where his networked one stands when no command reached him (B958); none when the loop
            // stops short.
            if (index == predicted.Outstanding - 1)
            {
                local.FinalPredictedTime = local.TickBase * IntervalPerTick;
            }
        }
    }

    /// <summary>What a command's move left on him: both origins, his velocity, his ground, his conditions and whether he is jumping.</summary>
    private static void Moved(ClientEntity local, PredictedCommand command)
    {
        (local.Origin[0], local.Origin[1], local.Origin[2]) = command.Origin;
        (local.NetworkOrigin[0], local.NetworkOrigin[1], local.NetworkOrigin[2]) = command.Origin;
        local.Velocity[0] = command.Velocity.X;
        local.Velocity[1] = command.Velocity.Y;
        local.Velocity[2] = command.Velocity.Z;

        // The move's `SetGroundEntity` into the predicted `m_hGroundEntity` (`c_baseplayer.cpp:405`).
        if (command.OnGround is { } grounded)
        {
            local.GroundEntity = ClientReads.PredictedGround(local.GroundEntity, grounded);
        }

        // `SetViewOffset` as he ducks (`gamemovement.cpp`), into the predicted `m_vecViewOffset` (`c_baseentity.cpp:505`).
        // One that was never sent stays unsent: the mover had to assume it.
        if (local.ViewOffsetZ is { } sent)
        {
            local.ViewOffsetZ = command.EyeHeight ?? sent;
        }

        // The boost is the client's condition list's and no move's: the mover may hold it from a slot older than the packet.
        if (command.Conditions is { } conditions)
        {
            local.Conditions = conditions.With(PlayerConditions.CritBoosted, local.Conditions.Has(PlayerConditions.CritBoosted));
        }

        local.PlayerNetworked.Jumping = command.Jumping ?? local.PlayerNetworked.Jumping;
    }

    /// <summary>
    /// What an outstanding command left on the local player, his weapons having run after its move: what the next move starts from
    /// (`RunCommand`, `prediction.cpp:925-961`; B947). A command just run left it on him, and one skipped in its slot.
    /// </summary>
    /// <param name="index">The command's place among the outstanding.</param>
    /// <returns>It, or null where this pass neither ran that command on him nor holds its slot.</returns>
    public PredictedAfter? LocalAfter(int index)
    {
        if (index < 0 || Get(LocalPlayer) is not { } local)
        {
            return null;
        }

        PredictedSlot? slot = index < _skipped && local.Predictable ? local.PredictedFrame(index) : null;
        if ((index == _ran ? local.SavePredictedSlot() : slot) is not { } after)
        {
            return null;
        }

        PlayerSent player = after.Fields.Player;
        return new PredictedAfter(after.NetworkOrigin, after.Velocity, after.GroundEntity is not null, player.Conditions, player.StunIndex >= 0);
    }

    /// <summary>How many of this pass's commands are restored from their slots, while it runs.</summary>
    private int _skipped;

    /// <summary>The last command this pass ran on the local player, -1 for none.</summary>
    private int _ran = -1;

    /// <summary>`SetLocalAngles` on <paramref name="entity"/>'s `m_angRotation`.</summary>
    private static void SetLocalAngles(ClientEntity entity, (float Pitch, float Yaw, float Roll) angles) =>
        (entity.Angles[0], entity.Angles[1], entity.Angles[2]) = angles;

    /// <summary>
    /// Where this client's vstdlib stream is (`random.h:17-115`), which a predicted crit roll reseeds only when its seed
    /// changes (`tf_weaponbase.cpp:1685-1689`). One per client and never restored by prediction, as the engine's global is;
    /// on the list so two hosts sharing one weapon machine each keep their own (B862).
    /// </summary>
    public RandomStreamPosition RandomStream { get; set; }

    /// <summary>
    /// The state of the C library's `rand()`, which `Vector::Random` draws from (`vector.h:556-562`) and not from vstdlib's stream; 1 until
    /// drawn, as a program that calls no `srand` has it. *Interpolated:* a real client has drawn from it for other things, which nothing records.
    /// </summary>
    public uint RandState { get; set; } = 1;

    /// <summary>`minVal + ((float)rand() / VALVE_RAND_MAX) * (maxVal - minVal)`, by Microsoft's `rand()`.</summary>
    /// <param name="minimum">`minVal`.</param>
    /// <param name="maximum">`maxVal`.</param>
    /// <returns>The number.</returns>
    public float Rand(float minimum, float maximum)
    {
        return minimum + ((float)RandInt() / RandMost * (maximum - minimum));
    }

    /// <summary>`VALVE_RAND_MAX`.</summary>
    internal const int RandMost = 0x7fff;

    /// <summary>`rand()`, Microsoft's.</summary>
    /// <returns>0 to <see cref="RandMost"/>.</returns>
    internal int RandInt()
    {
        RandState = unchecked((RandState * 214013u) + 2531011u);
        return (int)((RandState >> 16) & RandMost);
    }

    /// <summary>
    /// `last_command_ack` (`CClientState`, engine.dll offset `0x8c7c`); 0 until a packet that carried the entity update ends.
    /// Client state, so a list built for a new schema takes it over (<see cref="TakeClientState"/>) and `svc_ServerInfo`
    /// clears it (`0x1800a1be0`, *decompiled*).
    /// </summary>
    public int LastCommandAck { get; set; }

    /// <summary>`m_bPreviousAckHadErrors` (`prediction.cpp:435`, `:474`).</summary>
    private bool _previousAckHadErrors;

    /// <summary>`pLocalPlayer->GetObserverTarget() != nullptr` as of that packet, which keeps the reset to the erring entity (`:1508`).</summary>
    private bool _observing;

    /// <summary>The networked tick base of the packet the errors came in, whose time the reset is stamped at (`:1505`).</summary>
    private int _errorTickBase;

    /// <summary>
    /// `CClientState::PacketEnd` (engine.dll `0x1801f9010`) for a packet that carried the entity update, into
    /// `CPrediction::PostNetworkDataReceived` (`prediction.cpp:415-560`): `command_ack − last_command_ack` commands
    /// acknowledged, and where that is above 0 the local player's networked state checked against the state his prediction
    /// left after the newest of them (`C_BaseEntity::PostNetworkDataReceived`, `c_baseentity.cpp:4666-4717`). A component of
    /// `m_vecNetworkOrigin` more than `2 / 32` off, or of `m_vecVelocity` more than 0.5 (`:487`, `:498`, `:519`;
    /// `predictioncopy.cpp:900-934`), is an error, which the next <see cref="RunPrediction(int, int)"/> answers.
    /// </summary>
    /// <param name="commandAck">`command_ack`: the packet's acknowledged sequence (`CClientState::PacketStart`, `0x1801f9070`).</param>
    /// <param name="origin">His networked `m_vecOrigin`.</param>
    /// <param name="velocity">His networked `m_vecVelocity`.</param>
    /// <param name="tickBase">His networked `m_nTickBase`.</param>
    /// <param name="observing">Whether he has an observer target.</param>
    /// <remarks>
    /// The count is added to `m_nServerCommandsAcknowledged`, and the check reads that sum's slot whatever filled it: an
    /// acknowledgement past the commands last predicted is compared with what an earlier frame, or `InitPredictable`, left.
    /// His other networked fields and his weapons' are compared too (<see cref="ClientEntity.FieldsAgree"/>), and a difference runs the
    /// commands again. **Not ported:** the reset of the histories with it, and the other fields the engine compares (B946); and `CheckError`'s view smoothing (`prediction.cpp:128-200`, `NotePredictionError`), which a demo
    /// never shows.
    /// </remarks>
    public void PostNetworkDataReceived(
        int commandAck, (float X, float Y, float Z) origin, (float X, float Y, float Z) velocity, int tickBase, bool observing = false)
    {
        int acknowledged = commandAck - LastCommandAck;
        LastCommandAck = commandAck;
        _serverCommandsAcknowledged += acknowledged;

        // Each acknowledgement starts clean (`prediction.cpp:435-437`): a second packet before the next `_Update` replaces
        // the first's errors with its own.
        _previousAckHadErrors = false;
        _fieldsHadErrors = false;

        // His networked `m_nTickBase` came with the packet (`c_baseplayer.cpp:403`; B949), so the original holds it.
        if (Get(LocalPlayer) is { } received)
        {
            received.TickBase = tickBase;
        }

        // Each predictable's `PostNetworkDataReceived` first saves its data as the original (`c_baseentity.cpp:4675`).
        if (ClientPredicts)
        {
            foreach (ClientEntity entity in All)
            {
                if (!entity.Predictable)
                {
                    continue;
                }

                foreach (VarMapEntry entry in entity.Vars)
                {
                    entry.Original ??= new float[entry.Data.Length];
                    entry.Data.CopyTo(entry.Original, 0);
                }

                entity.OriginalPredicted = entity.SavePredictedSlot();
                _fieldsHadErrors |= _serverCommandsAcknowledged > 0 && !entity.FieldsAgree(_serverCommandsAcknowledged - 1);
            }
        }

        if (Get(LocalPlayer) is not { } local)
        {
            return;
        }

        // The slot is the sum's (`c_baseentity.cpp:4694`), whatever last filled it.
        if (ClientPredicts && _serverCommandsAcknowledged > 0 && local.Predictable &&
            local.PredictedFrame(_serverCommandsAcknowledged - 1) is { } slot &&
            (Differs(slot.NetworkOrigin, origin, CoordTolerance) || Differs(slot.Velocity, velocity, VelocityTolerance) ||
             slot.TickBase != tickBase))
        {
            _previousAckHadErrors = true;
            _observing = observing;
            _errorTickBase = tickBase;
        }

        // `cl_predict` changed since the last acknowledgement: turned on, `ReinitPredictables` (`prediction.cpp:578-590`,
        // `:250-270`); either way both counts zeroed.
        if (ClientPredicts != (_oldClientPredicts ?? ClientPredicts))
        {
            if (ClientPredicts)
            {
                foreach (ClientEntity entity in All)
                {
                    CheckInitPredictable(entity);
                }
            }

            _commandsPredicted = 0;
            _serverCommandsAcknowledged = 0;
        }

        _oldClientPredicts = ClientPredicts;
    }

    /// <summary>
    /// `m_bOldCLPredictValue` (`prediction.cpp:590`); null until the first acknowledgement, where `CPrediction::Init`'s
    /// `cl_predict` (`:116`) is the value then.
    /// </summary>
    private bool? _oldClientPredicts;

    /// <summary>
    /// `CPrediction::PreEntityPacketReceived`, from `CL_PreprocessEntities` (engine.dll `0x1800881c0`) before a DELTA packet's
    /// entities are read (`ProcessPacketEntities`, `0x1801f9620`; a full packet calls `OnReceivedUncompressedPacket`
    /// instead): with `cl_predict` off, `ShutdownPredictables` (`prediction.cpp:304-310`, `:204-244`). Each predictable's
    /// `ShutdownPredictable` (`c_baseentity.cpp:4547-4556`) drops its predicted frames and `SetPredictable( false )`; its
    /// interpolation history is kept, and the network latches it again from this packet on. With it on, each predictable's
    /// `PreEntityPacketReceived( command_ack − last_command_ack )` (`c_baseentity.cpp:4613-4639`; the count from
    /// `0x1800881ef`): where that acknowledges a command, its non-networked fields from the newest acknowledged command's
    /// slot and its networked ones from the original; otherwise everything from the original. So the unpack compares
    /// against the last packet's networked values.
    /// </summary>
    /// <param name="commandAck">This packet's `command_ack`; null where it carries none, which acknowledges nothing.</param>
    /// <remarks>
    /// The slot is `commands_acknowledged − 1` by this packet's own count, while the slots count from the last `_Update`: after
    /// another packet with no prediction between (a skip runs none), it is an older command's slot, as in the engine.
    /// </remarks>
    public void PreEntityPacketReceived(int? commandAck = null)
    {
        if (ClientPredicts)
        {
            // "No local player object?" (`prediction.cpp:312-315`).
            if (Get(LocalPlayer) is null)
            {
                return;
            }

            int acknowledged = (commandAck ?? 0) - LastCommandAck;
            foreach (ClientEntity entity in All)
            {
                if (!entity.Predictable || entity.OriginalPredicted is not { } original)
                {
                    continue;
                }

                if (acknowledged > 0 && entity.PredictedFrame(acknowledged - 1) is { } slot)
                {
                    entity.RestorePredicted(slot, PredictionCopy.NonNetworkedOnly);
                    entity.RestorePredicted(original, PredictionCopy.NetworkedOnly);
                }
                else
                {
                    entity.RestorePredicted(original, PredictionCopy.Everything);
                }
            }

            return;
        }

        foreach (ClientEntity entity in All)
        {
            ShutdownPredictable(entity);
        }
    }

    /// <summary>`C_BaseEntity::ShutdownPredictable` (`c_baseentity.cpp:4547-4556`): its slots destroyed, no longer predictable.</summary>
    private static void ShutdownPredictable(ClientEntity entity)
    {
        entity.DestroyPredicted();
        SetPredictable(entity, false);
    }

    /// <summary>`C_BaseAnimating::SetPredictable` (`c_baseanimating.cpp:857-862`): what is predicted is not interpolated.</summary>
    private static void SetPredictable(ClientEntity entity, bool state)
    {
        entity.Predictable = state;
        if (entity.IsAnimating)
        {
            UpdateRelevantInterpolatedVars(entity);
        }
    }

    /// <summary>
    /// `C_BaseEntity::CheckInitPredictable` (`c_baseentity.cpp:2674-2713`) for the three this port predicts: the local player
    /// (`C_BasePlayer::OnDataChanged` makes him eligible, `c_baseplayer.cpp:1014-1020`; `ShouldPredict` is `IsLocalPlayer`),
    /// his view models (`c_baseviewmodel.cpp:484`; `CTFViewModel::ShouldPredict`, an owner that is the local player), and
    /// his TF weapons (eligible from the constructor, `tf_weaponbase.cpp:289`; `CTFWeaponBase::ShouldPredict`, `:3433-3441`).
    /// It needs eligibility (`:2686-2698`; the predictable-ID route is for client-created entities, which this port has none
    /// of) and a local player (`:2681-2684`), which a view model's owner does not imply: its handle is read as a slot
    /// without resolving it, so it can name him before his entity exists.
    /// </summary>
    private void CheckInitPredictable(ClientEntity entity)
    {
        // `IsIntermediateDataAllocated` (`:2706`): once, until a shutdown destroys the slots.
        if (ClientPredicts && !entity.Predictable && Get(LocalPlayer) is not null && (entity.PredictionEligible || entity.IsTfWeapon) &&
            ((entity.IsPlayer && entity.Index == LocalPlayer) ||
             (entity.IsViewModel && entity.ViewModelOwner == LocalPlayer) ||
             (entity.IsTfWeapon && entity.WeaponOwner == LocalPlayer)))
        {
            // `InitPredictable` (`:4561-4585`): its `PostNetworkDataReceived( 0 )` saves the original, then every slot
            // takes a copy.
            SetPredictable(entity, true);
            foreach (VarMapEntry entry in entity.Vars)
            {
                entry.Original ??= new float[entry.Data.Length];
                entry.Data.CopyTo(entry.Original, 0);
            }

            entity.InitPredicted();
        }
    }

    /// <summary>`coordTolerance`, `2.0f / ( 1 &lt;&lt; COORD_FRACTIONAL_BITS )` (`c_baseentity.cpp:487`, `coordsize.h:17`).</summary>
    private const float CoordTolerance = 2f / (1 << 5);

    /// <summary>`m_vecVelocity`'s tolerance (`c_baseentity.cpp:498`).</summary>
    private const float VelocityTolerance = 0.5f;

    /// <summary>
    /// `ComputeFirstCommandToExecute`'s `skipahead` (`prediction.cpp:1434`) as this frame's prediction will take it,
    /// without its restores: the outstanding commands it restores from their slots rather than runs (B949, so prediction
    /// can run those at the frame time their slot was built at).
    /// </summary>
    /// <param name="outstanding">`outgoing_command − incoming_acknowledged`.</param>
    /// <returns>The count of leading commands restored.</returns>
    public int PredictionSkip(int outstanding)
    {
        if (_serverCommandsAcknowledged == 0)
        {
            return Math.Min(Math.Max(0, outstanding - 1), _commandsPredicted);
        }

        return RestoresPredicted ? _commandsPredicted - _serverCommandsAcknowledged : 0;
    }

    /// <summary>`ComputeFirstCommandToExecute`'s second branch: no errors, and the acknowledged commands were all predicted.</summary>
    private bool RestoresPredicted =>
        !_previousAckHadErrors && !_fieldsHadErrors && _commandsPredicted > 0 && _serverCommandsAcknowledged <= _commandsPredicted;

    /// <summary>
    /// Whether the last acknowledgement found a weapon, a muzzle flash counter or a player's other field not as predicted, which has every command after it
    /// run again from the packet's state: a clip a reload's animation event refilled, or a shot of a command the prediction
    /// refuses (B945). *Not ported (B946):* the histories the engine's error also resets, since a refused command, which the
    /// engine predicts, is an error here alone.
    /// </summary>
    private bool _fieldsHadErrors;

    /// <summary>`CPredictionCopy::CompareVector` with a tolerance (`predictioncopy.cpp:912-929`): any component past it.</summary>
    private static bool Differs((float X, float Y, float Z) predicted, (float X, float Y, float Z) networked, float tolerance) =>
        MathF.Abs(predicted.X - networked.X) > tolerance || MathF.Abs(predicted.Y - networked.Y) > tolerance ||
        MathF.Abs(predicted.Z - networked.Z) > tolerance;

    /// <summary>
    /// `CPrediction::ComputeFirstCommandToExecute` (`prediction.cpp:1434-1565`), with `cl_pred_optimize 2`, the default
    /// (`:46`). Without a new world update, or one that acknowledged nothing, every command but the newest is skipped, at
    /// most as many as the last frame ran, and their last one's slot restored (`:1445-1462`). With one and no errors, the
    /// last frame's final slot is restored and the slots shifted by the commands acknowledged, so only newer commands run
    /// (`:1471-1492`). With errors, at `GetTimeBase() − TICK_INTERVAL`, every predictable's history is reset to its last
    /// received state, or only the local player's while he has an observer target (`:1495-1553`): `ResetLatched` is
    /// `Interp_Reset` alone (`c_baseentity.cpp:5879-5885`), seeded from the state the original's restore left, and moves
    /// nothing. Then the counts and the errors are zeroed (`:1559-1562`).
    /// </summary>
    /// <param name="local">The local player.</param>
    /// <param name="outstanding">`outgoing_command − incoming_acknowledged` (<see cref="PredictedFrame.Outstanding"/>).</param>
    /// <returns>`skipahead`: how many commands are restored rather than run.</returns>
    private int FirstCommandToExecute(ClientEntity local, int outstanding)
    {
        int skip = PredictionSkip(outstanding);
        if (_serverCommandsAcknowledged == 0)
        {
            RestorePredictedFrame(skip - 1);
        }
        else if (RestoresPredicted)
        {
            RestorePredictedFrame(_commandsPredicted - 1);
            foreach (ClientEntity entity in All)
            {
                if (entity.Predictable)
                {
                    entity.ShiftPredicted(_serverCommandsAcknowledged, _commandsPredicted);
                }
            }
        }
        else if (_previousAckHadErrors)
        {
            float curtime = (_errorTickBase * IntervalPerTick) - IntervalPerTick;
            foreach (ClientEntity entity in All)
            {
                if (entity.Predictable && (!_observing || entity == local))
                {
                    ResetLatched(entity, curtime);
                }
            }
        }

        _commandsPredicted = 0;
        _previousAckHadErrors = false;
        _fieldsHadErrors = false;
        _serverCommandsAcknowledged = 0;
        return skip;
    }

    /// <summary>
    /// `RestoreEntityToPredictedFrame` (`prediction.cpp:1395-1425`): every predictable's copied fields from slot
    /// <paramref name="slot"/>, or from the original for `SLOT_ORIGINALDATA`, -1 (`c_baseentity.h:825`).
    /// </summary>
    private void RestorePredictedFrame(int slot)
    {
        foreach (ClientEntity entity in All)
        {
            if (!entity.Predictable)
            {
                continue;
            }

            if (slot >= 0 && entity.PredictedFrame(slot) is { } held)
            {
                entity.RestorePredicted(held, PredictionCopy.Everything);
            }
            else if (entity.OriginalPredicted is { } original)
            {
                entity.RestorePredicted(original, PredictionCopy.Everything);
            }
        }
    }

    /// <summary>`m_nCommandsPredicted`: how many commands the last frame ran, set by each (`prediction.cpp:1648`).</summary>
    private int _commandsPredicted;

    /// <summary>`m_nServerCommandsAcknowledged`: the commands acknowledged since the last `_Update` (`:434`, `:1562`).</summary>
    private int _serverCommandsAcknowledged;

    /// <summary>
    /// `CPrediction::OnReceivedUncompressedPacket` (`prediction.cpp:276-283`), which `ProcessPacketEntities` calls for a full
    /// packet (engine.dll `0x1801f9620`): nothing counts as predicted or acknowledged. Its `m_nPreviousStartFrame = -1` makes
    /// the next frame a new world update, which decides nothing here (<see cref="RunPrediction(int, int)"/>).
    /// </summary>
    public void OnReceivedUncompressedPacket()
    {
        _commandsPredicted = 0;
        _serverCommandsAcknowledged = 0;
    }

    /// <summary>
    /// The usercmd ring the commands came from, which holds each one's `cmd->hasbeenpredicted` (`prediction.cpp:1632`,
    /// `:1675`): on the command, so a full packet leaves it alone and a list built for a new schema shares the host's ring.
    /// A list no host gives one predicts into its own.
    /// </summary>
    public CommandBuffer Input { get; set; } = new();

    /// <summary>
    /// What each command runs on the predictables (`CPrediction::RunCommand`, `prediction.cpp:882-980`), after the start of
    /// the frame's restore and before its latch and store; the flag is `IsFirstTimePredicted` (`:1632`). Null runs nothing.
    /// </summary>
    public Action<ClientEntityList, PredictedCommand, bool>? CommandSimulation { get; set; }

    /// <summary>
    /// The game rules as the proxy last sent them (B862): `m_iRoundState`, `m_iWinningTeam`
    /// (`teamplayroundbased_gamerules.cpp:87-89`) and `m_bPowerupMode` (`tf_gamerules.cpp:1467`).
    /// </summary>
    public GameRulesState GameRules { get; set; } = new(0, 0, false);

    /// <summary>The server's replicated convars as the host last read them; null where no host sets them.</summary>
    public Net.ServerConVars? ConVars { get; set; }

    /// <summary>`gpGlobals->framecount`: the host's frames so far, which the crit roll checks once each (B862).</summary>
    public int FrameCount { get; set; }

    /// <summary>`engine->IsPaused()`: a recorded `svc_SetPause` holds the client (B949). The host sets it as it reads one.</summary>
    public bool EnginePaused { get; set; }

    /// <summary>
    /// `C_BaseEntity::EstimateAbsVelocity` (`c_baseentity.cpp:5852-5864`): the local player's `GetAbsVelocity()` — networked,
    /// or what prediction wrote (<see cref="RunPrediction(int, int)"/>) — anyone else's origin history differentiated at the frame's
    /// time. Its own `CInterpolationContext` allows extrapolation, and its last timestamp is the one the context stack
    /// restored: `InterpolateServerEntities`' context is gone by then and no other is open (`cdll_client_int.cpp:2154-2189`),
    /// so it is the initial 0 (`interpolatedvar.cpp:24`).
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="clock">The frame's clocks.</param>
    /// <returns>The velocity.</returns>
    /// <remarks>
    /// Not ported: `GetAbsVelocity()` rotating a parented local player's velocity into the world (`CalcAbsoluteVelocity`).
    /// </remarks>
    internal (float X, float Y, float Z) EstimateAbsVelocity(ClientEntity entity, ClientFrameClock clock)
    {
        if (entity.Index == LocalPlayer)
        {
            return (entity.Velocity[0], entity.Velocity[1], entity.Velocity[2]);
        }

        Span<float> velocity = stackalloc float[3];
        entity.OriginWatcher.SmoothVelocity(
            clock.CurTime, InterpolationOf(entity, ClientEntity.LatchSimulationVar, clock.Interpolation), velocity, extrapolation: 0f);
        return (velocity[0], velocity[1], velocity[2]);
    }

    /// <summary>
    /// `CalcViewModelBobHelper` for every viewmodel, as `SetUpViews` reaches it for those before the eyes (`view.cpp:767`,
    /// `CBasePlayer::CalcViewModelView`, `baseplayer_shared.cpp:1570`): with a weapon at the speed of the weapon's owner
    /// (`tf_weaponbase.cpp:4830`), and the off hand's with a model and no weapon at the caller's (`tf_viewmodel.cpp:77-79`), who is the local
    /// player. Nothing while the frame stands still (`tf_weaponbase.cpp:4735`). A player's own client asks nothing of his life; SourceTV's camera
    /// leaves the eyes of the dead (`hltvcamera.cpp:307-312`).
    /// </summary>
    /// <remarks>
    /// **Every player's, not the watched one's alone** (B1216, above Valve, D270): the state is the sum of what was stepped, so whom the
    /// watcher watched, and from when, would be in it, and a seek could not land on what playing there shows. Each is as if watched
    /// from the start.
    ///
    /// *Left*, as in TF2: the first step, and one after a viewmodel was dormant, adds the whole time before it at that moment's speed.
    /// A viewer at another frame rate samples that speed elsewhere, so where a player runs just then the phases differ.
    ///
    /// *Interpolated:* the speed. The engine reads `GetLocalVelocity().Length2D()`, for another player the network origin's change
    /// over the simulation time's (`C_BasePlayer::PostDataUpdate`); this is <see cref="EstimateAbsVelocity"/>, his own for the local player.
    /// </remarks>
    /// <param name="clock">The frame's clocks.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="isSourceTv">Whether the client is a SourceTV relay's, whose viewmodels name their owners.</param>
    public void BobViewModels(ClientFrameClock clock, float frameTime, bool isSourceTv)
    {
        if (frameTime <= 0f)
        {
            return;
        }

        foreach (ClientEntity entity in _entities.Values)
        {
            if (!entity.IsViewModel || entity.IsDormant)
            {
                continue;
            }

            ClientEntity? weapon = entity.ViewModelWeapon is { } held ? Get(held) : null;

            if (weapon is null && (entity.ViewModelSlot == SceneViewmodel.MainHand || string.IsNullOrEmpty(entity.ModelPath)))
            {
                continue;
            }

            int? caller = isSourceTv ? entity.ViewModelOwner : LocalPlayer;

            if ((weapon is null ? caller : weapon.WeaponOwner) is not { } owner ||
                Get(owner) is not { IsPlayer: true } player ||
                (isSourceTv && player.LifeState != 0))
            {
                continue;
            }

            (float x, float y, _) = EstimateAbsVelocity(player, clock);
            entity.Bob = entity.Bob.Step(MathF.Sqrt((x * x) + (y * y)), clock.CurTime);
        }
    }

    /// <summary>
    /// `C_BaseAnimating::UpdateClientSideAnimations` (`c_baseanimating.cpp:6368-6381`), which `OnRenderStart` runs after
    /// `InterpolateServerEntities` (`cdll_client_int.cpp:2156`, `:2189`): each list entry whose flags hold
    /// `FCLIENTANIM_SEQUENCE_CYCLE` runs `UpdateClientSideAnimation` (`:5134-5146`), which for a sequence other than −1
    /// latches the animation variables, then `FrameAdvance( 0.0f )`. A player's override (`c_tf_player.cpp:4275-4303`) runs
    /// his anim state first, whatever his sequence, with his received `m_angEyeAngles`.
    /// </summary>
    /// <remarks>
    /// The local player's are his `EyeAngles()` instead (`:4279-4284`): `pl.v_angle` outside a kill cam
    /// (`c_tf_player.cpp:7280-7290`, `baseplayer_shared.cpp:303-321`; `g_nKillCamMode` is never assigned on the client),
    /// rotated into the world by a move parent: <see cref="LocalEyeAngles"/>. Not ported: the active weapon's
    /// `UpdateAllViewmodelAddons`.
    /// </remarks>
    /// <param name="clock">The frame's clocks.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="tick">The whole tick the frame is on, which keys a player's variant roll (D233).</param>
    /// <param name="entities">The entity table, which a player's main sequence reads; null runs his pose parameters alone.</param>
    /// <param name="alwaysLoser">The server's `tf_always_loser.GetBool()`.</param>
    public void UpdateClientSideAnimations(
        ClientFrameClock clock, float frameTime, long tick = 0, EntityStateTable? entities = null, bool alwaysLoser = false)
    {
        Func<ClientEntity, System.Numerics.Vector3?>? under = null;
        Func<ClientEntity, float>? gestureRate = null;
        foreach (ClientEntity entity in _clientSideAnimationList)
        {
            if (!entity.AdvancesSequenceCycle)
            {
                continue;
            }

            if (entity.AnimState is { } animState)
            {
                System.Numerics.Vector3? ground =
                    entity.Conditions.Has(PlayerConditions.HalloweenKart) ? (under ??= KartGround?.Invoke(this, entity))?.Invoke(entity) : null;
                AnimStateFrame? frame = entities is not null &&
                    ClientReads.PlayerBodyOf(entity.Index, entities, alwaysLoser, ClassScripts?.Invoke()) is { } body
                        ? new AnimStateFrame(
                            body,
                            Gestures,
                            clock.CurTime,
                            tick,
                            TranslateActivity,
                            WeaponPoseParameters,
                            ground,
                            ClientReads.ChargesPasstimeThrow(entity.Index, entities, clock.CurTime, entity.ThrowAnim.State != ThrowAnimState.None),
                            gestureRate ??= GesturePlaybackRate)
                        : null;
                (float Pitch, float Yaw) eyes = EyeAnglesOf(entity);
                animState.Update(entity, EstimateAbsVelocity(entity, clock), (frameTime, clock.CurTime), eyes, frame);
                ActOnFired(clock.CurTime);
            }

            if (entity.Sequence != -1)
            {
                OnLatchInterpolatedVariables(entity, ClientEntity.LatchAnimationVar, clock);
                FrameAdvance(entity, clock.CurTime);
            }
        }
    }

    /// <summary>`C_BaseAnimating::FrameAdvance( 0.0f )` (`c_baseanimating.cpp:5464-5549`).</summary>
    /// <remarks>`GetServerIntendedCycle` is −1 on every client class (`c_baseanimating.h:430-431`), so its branch never runs.</remarks>
    private static void FrameAdvance(ClientEntity entity, float curtime)
    {
        if (entity.Model is not { } model)
        {
            return;
        }

        float interval = curtime - entity.AnimTime;
        if (interval <= 0.001f)
        {
            return;
        }

#pragma warning disable S1244 // Valve's own test of the float as a bool: `if ( !m_flAnimTime )` (`:5487`).
        if (entity.AnimTime == 0f)
#pragma warning restore S1244
        {
            interval = 0f;
        }

        float cycle = entity.Cycle[0] + (interval * SequenceCycleRate(entity) * entity.PlaybackRate);
        entity.AnimTime = curtime;
        entity.Cycle[0] = SceneMath.FrameAdvanceCycle(cycle, model.SequenceLooping?.Invoke(entity.Sequence) ?? false);
    }

    /// <summary>
    /// `GetSequenceCycleRate( GetModelPtr(), GetSequence() )` on the live pose parameters (`c_baseanimating.cpp:5258-5267`):
    /// with no header `SequenceDuration` is 0.1 s (`:5590-5594`), so 10 cycles a second; the same where the facts cannot say.
    /// </summary>
    private static float SequenceCycleRate(ClientEntity entity) =>
        entity.Model?.SequenceCycleRate?.Invoke(entity.Sequence, entity.PoseParameters) ?? NoHeaderCycleRate;

    /// <summary>`1 / SequenceDuration` with no studio header, whose duration is 0.1 s (`c_baseanimating.cpp:5590-5594`).</summary>
    private const float NoHeaderCycleRate = 10f;

    /// <summary>
    /// `ClientSideAnimationChanged` (`c_baseanimating.cpp:5110-5127`): the list entry's flags from
    /// `ComputeClientSideAnimationFlags`, `C_DynamicProp`'s where the class has it (`c_props.cpp:104-117`). The sequence
    /// transitioner's half is not ported here.
    /// </summary>
#pragma warning disable S1244 // Valve's own exact compare: `GetSequenceCycleRate(...) != 0.0f` (`c_props.cpp:109`).
    private static void ClientSideAnimationChanged(ClientEntity entity) =>
        entity.AdvancesSequenceCycle =
            !entity.HasDynamicPropFlags || (entity.Sequence != -1 && SequenceCycleRate(entity) != 0f);
#pragma warning restore S1244

    /// <summary>
    /// `ResizeAnimationLayerCallback` (`c_baseanimatingoverlay.cpp:67-111`), the `m_AnimOverlay` length proxy, which the
    /// unpack runs before the elements' fields: every layer variable removed, the vectors grown or cut at the tail, then
    /// every element re-added at the head with `m_bNeedsToInterpolate` set. A new element is a constructed
    /// `C_AnimationLayer` (zeros; the order, which its constructor leaves unset, as unused) with a new, empty watcher.
    /// </summary>
    /// <param name="entity">The entity being written.</param>
    /// <param name="length">The vector's new length.</param>
    internal static void ResizeLayers(ClientEntity entity, int length)
    {
        List<VarMapEntry> layers = entity.Layers;
        if (length == layers.Count)
        {
            return;
        }

        foreach (VarMapEntry layer in layers)
        {
            entity.RemoveVar(layer.Data);
        }

        if (length < layers.Count)
        {
            layers.RemoveRange(length, layers.Count - length);
        }

        List<VarMapEntry> readded = [];
        for (int element = 0; element < length; element++)
        {
            float[] data = element < layers.Count ? layers[element].Data : new float[ClientEntity.LayerFields];
            if (element >= layers.Count)
            {
                data[ClientEntity.LayerOrder] = SceneAnimationLayers.MaximumOverlays;
            }

            InterpolatedVar watcher = element < layers.Count ? layers[element].Watcher : new InterpolatedVar(ClientEntity.LayerFields);
            readded.Add(entity.AddVar(watcher, data, ClientEntity.LatchAnimationVar, ClientEntity.LayerKindArray));
        }

        layers.Clear();
        layers.AddRange(readded);
    }

    /// <summary>
    /// `SimulateEntities` (`cdll_client_int.cpp:2000-2016`), after the interpolation in `OnRenderStart` (`:2156`, `:2207`):
    /// each entity's `Simulate`, its interpolation half. `C_BaseAnimating::Simulate` (`c_baseanimating.cpp:5160-5172`) runs
    /// `DoAnimationEvents` when the frame has time, whose overlay half checks the layers (`c_baseanimatingoverlay.cpp:428-441`),
    /// then resets the history of a no-interpolation frame.
    /// </summary>
    /// <param name="clock">The frame's clocks.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="received">A player as his fields now stand, whom a sentry rocket's own effect asks about; null for none.</param>
    public void Simulate(ClientFrameClock clock, float frameTime, Func<ClientEntity, ScenePlayer?>? received = null)
    {
        foreach (ClientEntity entity in _entities.Values)
        {
            // A pipebomb's own (`tf_weapon_grenade_pipebomb.cpp:345-372`), whose base's half below reads nothing of it. The iterator
            // skips a dormant entity (`cliententitylist.cpp:497-510`), so a sticky armed out of sight pulses on its first frame back.
            if (!entity.IsDormant)
            {
                entity.Trails?.Simulate(this, entity, clock.CurTime);
                entity.Building?.Simulate(this, entity, frameTime);
            }

            if (!entity.IsAnimating)
            {
                continue;
            }

            if (!entity.IsDormant)
            {
                StartModelEffects(entity, received);
            }

            // `!pStudioHdr || !pStudioHdr->SequencesAvailable()` returns before the check (`:430-431`).
            if (frameTime != 0f && entity.Model is { } model)
            {
                DoAnimationEvents(entity, model);
                CheckForLayerChanges(entity, model, clock);
                DoOverlayEvents(entity, model);
                ActOnFired(clock.CurTime);
            }

            // His bones are set up after this, by the draw or by a bullet's trace (`CL_FireEvents` follows the simulation).
            entity.KeepBoneState(clock.CurTime);

            if (entity.IsNoInterpolationFrame)
            {
                ResetLatched(entity, clock.CurTime);
            }
        }
    }

    /// <summary>
    /// `C_BaseAnimating::DoAnimationEvents` (`c_baseanimating.cpp:3550-3735`): nothing for no sequence, an entity without a
    /// render handle that is no view model, a sequence the model lacks, or one without events, each before the parity is
    /// taken; then the walk (<see cref="AnimationEventFiring.Fired"/>).
    /// </summary>
    /// <remarks>Not ported: the muzzle flash (`:3575-3580`), and `IsMenuModel`, which no demo holds.</remarks>
    private void DoAnimationEvents(ClientEntity entity, ModelFacts model)
    {
        if (entity.Sequence < 0 || entity.Sequence >= model.SequenceCount || !(entity.HasRenderHandle || entity.IsViewModel) ||
            model.SequenceEvents?.Invoke(entity.Sequence) is not { Count: > 0 } events)
        {
            return;
        }

        bool reset = entity.ResetEventsParity != entity.PrevResetEventsParity;
        entity.PrevResetEventsParity = entity.ResetEventsParity;
        _crossed.Clear();
        entity.EventState = AnimationEventFiring.Fired(events, entity.Sequence, entity.EventState, entity.Cycle[0], reset, _crossed);
        entity.Fire(_crossed);
    }

    /// <summary>
    /// `C_BaseAnimatingOverlay::DoAnimationEvents` after its base (`c_baseanimatingoverlay.cpp:443-548`), visible or not: each
    /// overlay's walk — a player's gesture slots, anyone else's networked layers.
    /// </summary>
    private void DoOverlayEvents(ClientEntity entity, ModelFacts model)
    {
        IReadOnlyList<AnimationLayer>? gestures = entity.AnimState?.Slots.Layers;
        int count = gestures?.Count ?? entity.Layers.Count;
        _crossed.Clear();
        for (int layer = 0; layer < count; layer++)
        {
            (int sequence, float cycle) = gestures is not null
                ? (gestures[layer].Sequence, gestures[layer].Cycle)
                : ((int)entity.Layers[layer].Data[ClientEntity.LayerSequence], entity.Layers[layer].Data[ClientEntity.LayerCycle]);

            // Past the count is skipped (`:445-448`); below zero is sequence 0 (`CStudioHdr::pSeqdesc`, `studio.cpp:932-949`).
            if (sequence >= model.SequenceCount || model.SequenceEvents?.Invoke(Math.Max(0, sequence)) is not { Count: > 0 } events)
            {
                continue;
            }

            bool loops = model.SequenceLooping?.Invoke(sequence) ?? false;
            if (!AnimationEventFiring.Overlay(events, loops, cycle, ref entity.OverlayEventCycles[layer], _crossed))
            {
                break;
            }
        }

        entity.Fire(_crossed);
    }

    /// <summary>
    /// `CheckForLayerChanges` (`c_baseanimatingoverlay.cpp:207-290`): where the bracket's head and the entry before it play
    /// different sequences, the two older entries are rewritten in place to the head's sequence ("fake up previous cycle
    /// values"), the element loops as the head's sequence does, and it is interpolated again at once. Bone setup calls it
    /// again (`:325`); with the entries already rewritten, that second call finds nothing.
    /// </summary>
    private void CheckForLayerChanges(ClientEntity entity, ModelFacts model, ClientFrameClock clock)
    {
        for (int element = 0; element < entity.Layers.Count; element++)
        {
            VarMapEntry layer = entity.Layers[element];
            InterpolatedVar watcher = layer.Watcher;

            // `GetInterpolationInfo( currentTime, &iHead, &iPrev1, &iPrev2 )` with the watcher's own amount (`:892-905`).
            float interpolation = InterpolationOf(entity, ClientEntity.LatchAnimationVar, clock.Interpolation);
            if (!watcher.Info(clock.CurTime - interpolation, out InterpolationInfo info) ||
                info.Older < 0 || info.Newer < 0)
            {
                continue;
            }

            Span<float> head = watcher.ValuesAt(info.Newer);
            Span<float> previous = watcher.ValuesAt(info.Older);
            if ((int)head[ClientEntity.LayerSequence] == (int)previous[ClientEntity.LayerSequence])
            {
                continue;
            }

            int sequence = (int)head[ClientEntity.LayerSequence];
            bool loops = model.SequenceLooping?.Invoke(sequence) ?? false;

            previous[ClientEntity.LayerSequence] = head[ClientEntity.LayerSequence];
            previous[ClientEntity.LayerCycle] = head[ClientEntity.LayerPrevCycle];
            previous[ClientEntity.LayerWeight] = head[ClientEntity.LayerWeight];

            if (info.Oldest >= 0)
            {
                float t0 = watcher.ChangeTimeAt(info.Newer);
                float t1 = watcher.ChangeTimeAt(info.Older);
                float t2 = watcher.ChangeTimeAt(info.Oldest);
                float num = Math.Abs(t0 - t1) > 0.001f ? (t2 - t1) / (t0 - t1) : 0f;
                float from = head[ClientEntity.LayerPrevCycle];
                float to = head[ClientEntity.LayerCycle];

                Span<float> oldest = watcher.ValuesAt(info.Oldest);
                oldest[ClientEntity.LayerSequence] = head[ClientEntity.LayerSequence];
                oldest[ClientEntity.LayerCycle] = loops ? SceneMath.LoopingLerp(from, to, num) : from + ((to - from) * num);
                oldest[ClientEntity.LayerWeight] = head[ClientEntity.LayerWeight];
            }

            // `SetLooping` sets the struct's one flag, which only the cycle's blend reads.
            watcher.SetLooping(loops, ClientEntity.LayerCycle);
            watcher.Interpolate(clock.CurTime, interpolation, layer.Data, watcher.Looping, layer.Kinds.Span, extrapolation: null);

            // "reset event indexes" (`:281`).
            entity.OverlayEventCycles[element] = (float)(head[ClientEntity.LayerPrevCycle] - 0.01d);
        }
    }

    /// <summary>
    /// `engine->IsPlayingDemoALocallyRecordedDemo()` (*disassembled*, `engine.dll` of 2026-12 `0x180072900`): the demo's header names a server whose name
    /// begins with "localhost", a listen server's own recording (B861).
    /// </summary>
    public bool LocallyRecorded { get; init; }

    /// <summary>`GetInterpolationAmount( flags )` of an entity that is not predicted (`c_baseentity.cpp:5916-5961`, B861).</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="flags">The variable's `LATCH_*` flags.</param>
    /// <param name="amount">The amount of one not simulated every tick: `GetClientInterpAmount()` in whole ticks and one.</param>
    /// <returns>That, or one tick for what a locally recorded demo's server moved or animated every tick.</returns>
    internal float InterpolationOf(ClientEntity entity, int flags, float amount) =>
        LocallyRecorded &&
        ((entity.AnimatedEveryTick && entity.SimulatedEveryTick) ||
            ((flags & ClientEntity.LatchAnimationVar) != 0 && entity.AnimatedEveryTick) ||
            ((flags & ClientEntity.LatchSimulationVar) != 0 && entity.SimulatedEveryTick))
                ? IntervalPerTick
                : amount;

    /// <summary>`OnLatchInterpolatedVariables` (`c_baseentity.cpp:2806-2836`) with `GetLastChangeTime` (`:5964-5992`).</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="flags">`LATCH_*` flags.</param>
    /// <param name="clock">The frame's clocks.</param>
    /// <param name="omitLastNetworked">`INTERPOLATE_OMIT_UPDATE_LAST_NETWORKED`, prediction's latch (`prediction.cpp:1276`).</param>
    private void OnLatchInterpolatedVariables(ClientEntity entity, int flags, ClientFrameClock clock, bool omitLastNetworked = false)
    {
        float changeTime = LastSimulationChangeTime(entity, clock.CurTime);
        if ((flags & ClientEntity.LatchAnimationVar) != 0)
        {
            changeTime = entity.AnimTime;
        }

        // A predictable's change time is `curtime` (`:5966-5968`), and its amount one tick (`GetInterpolationAmount`, `:5925-5928`).
        if (entity.Predictable)
        {
            changeTime = clock.CurTime;
        }

        float? lastTimeStamp = omitLastNetworked ? null : clock.LastTimeStamp;
        if ((flags & ClientEntity.LatchSimulationVar) != 0)
        {
            entity.ShowPlayerSent();
        }

        foreach (VarMapEntry entry in entity.Vars)
        {
            if ((entry.Type & flags) != 0
                && entry.Watcher.NoteChanged(
                    clock.CurTime,
                    changeTime,
                    entity.Predictable ? IntervalPerTick : InterpolationOf(entity, entry.Type, clock.Interpolation),
                    entry.Data,
                    lastTimeStamp))
            {
                entry.NeedsToInterpolate = true;
            }
        }

        if (ShouldInterpolate(entity))
        {
            AddToInterpolationList(entity);
        }
    }

    /// <summary>
    /// `C_BaseEntity::ShouldInterpolate` (`c_baseentity.cpp:3029-3053`): an override or the view entity; else nothing
    /// without an index or a model; else a render handle; else a move child that should.
    /// </summary>
    /// <param name="entity">The entity asked about.</param>
    /// <returns>Whether a latch lists it.</returns>
    /// <remarks>
    /// Walked with a visited set rather than the engine's recursion: `SetParent` refuses a cycle and a demo's parent
    /// handles do not have to, so a cycle here is an answer, not a hang.
    /// </remarks>
    internal bool ShouldInterpolate(ClientEntity entity)
    {
        // Every latch asks, and nearly every entity answers for itself.
        if (InterpolatesItself(entity) is { } itself)
        {
            return itself;
        }

        HashSet<ClientEntity> asked = new(ReferenceEqualityComparer.Instance);
        Stack<ClientEntity> pending = new([entity]);
        while (pending.TryPop(out ClientEntity? next))
        {
            if (!asked.Add(next))
            {
                continue;
            }

            if (InterpolatesItself(next) is { } answer)
            {
                if (answer)
                {
                    return true;
                }

                continue;
            }

            foreach (ClientEntity child in next.MoveChildren)
            {
                pending.Push(child);
            }
        }

        return false;
    }

    /// <summary><see cref="ShouldInterpolate"/> before the move children: null when they decide.</summary>
    private bool? InterpolatesItself(ClientEntity entity)
    {
        // The overrides first, then the base's view clause: the local player's (`c_baseplayer.cpp:1426-1437`; its
        // HLTV camera man clause is not ported), and `C_SpotlightEnd`'s.
        if (alwaysInterpolates(entity)
            || (entity.IsPlayer && entity.Index == LocalPlayer)
            || entity.IsSpotlightEnd
            || entity.Index == ViewEntity)
        {
            return true;
        }

        if (entity.Index == 0 || string.IsNullOrEmpty(entity.LoadedModelPath))
        {
            return false;
        }

        if (entity.HasRenderHandle)
        {
            return true;
        }

        return entity.MoveChildren.Count == 0 ? false : null;
    }

    /// <summary>`UpdateVisibility` (`c_baseentity.cpp:1422-1431`): a render handle exactly while drawn and awake.</summary>
    /// <remarks>A TF weapon's own then has its owner's body built again (`tf_weaponbase.cpp:3267-3278`), its flag read by <see cref="RecalcBodies"/>.</remarks>
    private static void UpdateVisibility(ClientEntity entity)
    {
        entity.HasRenderHandle = entity.ShouldDraw && !entity.IsDormant;

        // `C_BaseAnimating::UpdateVisibility` after its base (`c_baseanimating.cpp:3161-3182`).
        entity.List?.UpdateModelEffects(entity);
        entity.DirtiesOwnerBody |= entity.IsTfWeapon;
    }

    /// <summary>`SetEffects` (`baseentity_shared.cpp:198-227`), which `RecvProxy_EffectFlags` calls (`c_baseentity.cpp:417-420`).</summary>
    /// <param name="entity">The entity being written.</param>
    /// <param name="effects">`m_fEffects`.</param>
    public static void SetEffects(ClientEntity entity, int effects)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (effects != entity.Effects)
        {
            entity.Effects = effects;
            UpdateVisibility(entity);
        }
    }

    /// <summary>
    /// `NotifyShouldTransmit` (`c_baseentity.cpp:2073-2134`): `SHOULDTRANSMIT_START` wakes the entity, `SHOULDTRANSMIT_END`
    /// unlinks it from the hierarchy and makes it dormant; `SetDormant` recomputes the handle (`:4015-4024`). A
    /// `C_BaseAnimating` that starts takes its events from where it stands (`c_baseanimating.cpp:4664-4679`).
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="transmit">True for `SHOULDTRANSMIT_START`.</param>
    public static void NotifyShouldTransmit(ClientEntity entity, bool transmit)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!transmit)
        {
            UnlinkFromHierarchy(entity);
        }

        entity.IsDormant = !transmit;
        UpdateVisibility(entity);
        if (transmit)
        {
            if (entity.IsPlayer)
            {
                // `C_TFPlayer::NotifyShouldTransmit`'s way in: `SetBodygroupsDirty()` (`c_tf_player.cpp:4338-4340`).
                entity.BodyDirty = true;
            }

            entity.PrevResetEventsParity = entity.ResetEventsParity;
            entity.EventState = entity.EventState with { Sequence = entity.Sequence };
        }
    }

    /// <summary>`HierarchySetParent` (`c_baseentity.cpp:2385-2408`): unlinked from the old parent, linked under the new.</summary>
    private static void HierarchySetParent(ClientEntity entity, ClientEntity? parent)
    {
        if (ReferenceEquals(parent, entity.MoveParent))
        {
            return;
        }

        entity.MoveParent?.MoveChildren.Remove(entity);
        entity.MoveParent = parent;

        // The old parent's attachment carries it no more (`InvalidatePhysicsRecursive`, `:2401`).
        entity.AttachmentFrame = null;
        parent?.MoveChildren.Add(entity);
    }

    /// <summary>`UnlinkFromHierarchy` (`c_baseentity.cpp:2460-2488`): off its parent, and every child off it, recursively.</summary>
    private static void UnlinkFromHierarchy(ClientEntity entity)
    {
        HierarchySetParent(entity, null);
        while (entity.MoveChildren.Count > 0)
        {
            UnlinkFromHierarchy(entity.MoveChildren[0]);
        }
    }

    /// <summary>`ResetLatched` (`:5879-5885`) through `Interp_Reset` (`:5866-5877`).</summary>
    private static void ResetLatched(ClientEntity entity, float curtime)
    {
        foreach (VarMapEntry entry in entity.Vars)
        {
            entry.Watcher.Reset(curtime, entry.Data);
        }
    }

    /// <summary>
    /// `ProcessTeleportList` (`:3056-3082`). An entity flagged no-interpolation stays on the list and is reset every frame
    /// until the next packet's `PreDataUpdate` copies the frame counter.
    /// </summary>
    private void ProcessTeleportList(float curtime)
    {
        foreach (ClientEntity entity in _teleportList.ToArray())
        {
            if (entity.Teleported || entity.IsNoInterpolationFrame)
            {
                entity.OldMoveParent = entity.NetworkMoveParent;
                entity.OldParentAttachment = entity.ParentAttachment;
                entity.MoveToLastReceivedPosition(true);
                ResetLatched(entity, curtime);
            }
            else
            {
                RemoveFromTeleportList(entity);
            }
        }
    }

    /// <summary>
    /// `C_BaseViewModel::Interpolate` (`c_baseviewmodel.cpp:166-221`) around <see cref="BaseInterpolate"/>: the parity restart
    /// first, then the cycle extrapolated from `m_flAnimTime` on curtime, or for a predicted viewmodel on the local player's
    /// final predicted time plus the frame's part of a tick.
    /// </summary>
    private void Interpolate(ClientEntity entity, ClientFrameClock clock, bool interpolate, float? lastTimeStamp)
    {
        if (!entity.IsViewModel)
        {
            BaseInterpolate(entity, clock, interpolate, lastTimeStamp);
            return;
        }

        // `UpdateAnimationParity` (`:460-477`): a predicting viewmodel changes its own animations, so only a parity the
        // server bumped restarts one.
        if (entity.OldAnimationParity != entity.AnimationParity && !entity.Predictable)
        {
            entity.Cycle[0] = 0f;
            entity.AnimTime = clock.CurTime;
        }

        BaseInterpolate(entity, clock, interpolate, lastTimeStamp);
        entity.Cycle[0] = ViewModelCycle(entity, clock.CurTime, EnginePaused);
    }

    /// <summary>
    /// The cycle `C_BaseViewModel::Interpolate` leaves (`c_baseviewmodel.cpp:173-218`): the time since `m_flAnimTime`, never below 0,
    /// at its sequence's rate, looped or held at 0.999 past the end.
    /// </summary>
    /// <param name="entity">The viewmodel.</param>
    /// <param name="now">`gpGlobals->curtime`.</param>
    /// <param name="paused">`engine->IsPaused()`: a pause recorded in the demo, or the viewer's own.</param>
    /// <returns>The cycle.</returns>
    private float ViewModelCycle(ClientEntity entity, float now, bool paused)
    {
        float elapsed = now - entity.AnimTime;
        if (entity.Predictable)
        {
            float curtime = Get(LocalPlayer)?.FinalPredictedTime ?? now;
            // "Adjust for interpolated partial frame" only `if ( !engine->IsPaused() )` (`:184-187`; B949).
            elapsed = curtime - entity.AnimTime + (paused ? 0f : InterpolationFraction * IntervalPerTick);
        }

        float cycle = MathF.Max(elapsed, 0f) * SequenceCycleRate(entity) * entity.PlaybackRate;
        if (cycle >= 1f)
        {
            cycle = entity.Model?.SequenceLoops?.Invoke(entity.Sequence) == true ? cycle % 1f : 0.999f;
        }

        return cycle;
    }

    /// <summary>`C_BaseEntity::Interpolate` (`:2914-2938`) through `BaseInterpolatePart1` (`:2838-2872`).</summary>
    private void BaseInterpolate(ClientEntity entity, ClientFrameClock clock, bool interpolate, float? lastTimeStamp)
    {
        if (entity.IsFollowingEntity || !interpolate)
        {
            entity.MoveToLastReceivedPosition(false);
            RemoveFromInterpolationList(entity);
            return;
        }

        // `C_BaseAnimating::Interpolate` (`c_baseanimating.cpp:4457-4493`): the cycle loops as its sequence does. Its
        // `m_pRagdoll` return is for a client-side ragdoll, which this list does not hold.
        if (entity.IsAnimating && !entity.ClientSideAnimation)
        {
            entity.WatcherOf(entity.Cycle)!.SetLooping(entity.Model?.SequenceLoops?.Invoke(entity.Sequence) ?? false, 0);
        }

        // A predictable is sampled at the local player's final predicted time, one tick behind it, with its own one-tick
        // amount (`:2853-2862`, `:5925-5928`).
        if (entity.Predictable && Get(LocalPlayer)?.FinalPredictedTime is { } final)
        {
            clock = clock with
            {
                CurTime = final - IntervalPerTick + (InterpolationFraction * IntervalPerTick),
                Interpolation = IntervalPerTick,
            };
        }

        // `cl_interp_all` keeps it listed (`:2869-2870`).
        if (InterpInterpolate(entity, clock, lastTimeStamp) && !InterpolateAll && !entity.AlwaysInterpolate)
        {
            RemoveFromInterpolationList(entity);
        }
    }

    /// <summary>`Interp_Interpolate` (`c_baseentity.cpp:861-893`).</summary>
    private bool InterpInterpolate(ClientEntity entity, ClientFrameClock clock, float? lastTimeStamp)
    {
        bool noMoreChanges = true;
        if (clock.CurTime < entity.LastInterpolationTime)
        {
            for (int i = 0; i < entity.InterpolatedEntries; i++)
            {
                entity.Vars[i].NeedsToInterpolate = true;
            }
        }

        entity.LastInterpolationTime = clock.CurTime;

        for (int i = 0; i < entity.InterpolatedEntries; i++)
        {
            VarMapEntry entry = entity.Vars[i];
            if (!entry.NeedsToInterpolate)
            {
                continue;
            }

            if (entry.Watcher.Interpolate(
                clock.CurTime,
                InterpolationOf(entity, entry.Type, clock.Interpolation),
                entry.Data,
                entry.Watcher.Looping,
                entry.Kinds.Span,
                lastTimeStamp))
            {
                entry.NeedsToInterpolate = false;
            }
            else
            {
                noMoreChanges = false;
            }
        }

        return noMoreChanges;
    }

    private void AddToInterpolationList(ClientEntity entity)
    {
        if (!entity.IsOnInterpolationList)
        {
            _interpolationList.Add(entity);
            entity.IsOnInterpolationList = true;
        }
    }

    private void RemoveFromInterpolationList(ClientEntity entity)
    {
        if (entity.IsOnInterpolationList)
        {
            _interpolationList.Remove(entity);
            entity.IsOnInterpolationList = false;
        }
    }

    private void AddToTeleportList(ClientEntity entity)
    {
        if (!entity.IsOnTeleportList)
        {
            _teleportList.Add(entity);
            entity.IsOnTeleportList = true;
        }
    }

    private void RemoveFromTeleportList(ClientEntity entity)
    {
        if (entity.IsOnTeleportList)
        {
            _teleportList.Remove(entity);
            entity.IsOnTeleportList = false;
        }
    }
}
