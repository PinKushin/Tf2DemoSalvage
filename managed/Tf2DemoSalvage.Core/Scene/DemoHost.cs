using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// TF2's host frame for demo playback (D283, finding 118): `_Host_RunFrame` (engine.dll x64 `0x1801a5eb0`) runs the
/// whole ticks a frame's time holds, each through `_Host_RunFrame_Client` (`0x1801a71a0`) and `CL_ReadPackets`
/// (`0x18008e4f0`), which advances the client tick and reads every packet the playback tick has reached
/// (`CNetChan::ProcessPlayback`, `0x1801d2870`); then it interpolates the client entities once (`OnRenderStart`'s
/// `C_BaseEntity::InterpolateServerEntities`, `cdll_client_int.cpp:2137-2255`).
/// </summary>
/// <remarks>
/// <para>
/// **Two client clocks** (`CClientState::GetTime`, `0x1800a4320`): the client tick times the interval, plus the tick
/// remainder (`cl+0x8c6c`, `0x1805414cc`, which `_Host_RunFrame` writes from the host remainder) unless the client is
/// in simulation (`cl+0x8c64`, `0x1805414c4`). That flag is 1 while the ticks run and is the paused query before the
/// render, so a packet latches at the whole tick and a frame interpolates at the tick plus its remainder.
/// </para>
/// <para>
/// **`net_Tick` slams the client tick** (`CClockDriftMgr::SetServerTick`, `0x180165fa0`): it compares the packet's tick
/// with `clientTick + simTicksThisFrame − 1` and, when that sum is 0 or the two differ by more than
/// <c>(int)(cl_clockdrift_max_ms · 0.001 / interval + 0.5)</c>, sets the client tick to `tick − simTicksThisFrame + 1`.
/// `simTicksThisFrame` (`0x180472a74`) is 1 off the threaded-host path, which is the one taken here, and clock correction
/// is on during `playdemo` (<see cref="ClientClock"/>'s remarks, observed live in B880 review 11).
/// </para>
/// <para>
/// *Interpolated, not read in this build:* `engine->GetLastTimeStamp()` as the last `net_Tick`'s tick times the interval
/// (`CClientState::m_flLastServerTickTime`, by the engine's published shape).
/// </para>
/// <para>
/// Not ported, because nothing here needs it yet: demo pause and timescale, the threaded host, sound, and every client
/// system but entity interpolation. `Host_FilterTime`'s frame-time cap is the viewer clock's
/// (`PlaybackPresenter.MaximumFrameSeconds`, B931), so a frame time reaching here is already capped.
/// </para>
/// </remarks>
public sealed partial class DemoHost : IDisposable
{
    /// <summary>`cl_clockdrift_max_ms`'s default (<see cref="ClientClock"/>).</summary>
    private const float ClockDriftMaxMs = 150f;

    /// <summary>`simTicksThisFrame` off the threaded-host path (`_Host_RunFrame` writes 1 to `0x180472a74`).</summary>
    private const int SimTicksThisFrame = 1;

    private readonly DemoPacketReader _reader;
    private readonly NetDecodeState _state;
    private readonly ClientInterp _client;
    private readonly ServerConVars _conVars = new();
    private readonly Func<DemoSchema, ClientEntityList> _entities;
    private readonly List<INetMessage> _earlyBaselines = [];
    private readonly ModelPrecache _precache = new();
    private readonly ScenePrecache _scenes = new();
    private readonly ClientEvents _events = new();
    private readonly Dictionary<int, string> _classNames = [];
    private readonly DemoPlayer? _view;
    private readonly NameTable _materials = new();
    private readonly EscortPanels _escort = new();
    private PlayerFog _fog = new();
    /// <summary>`DT_Local`'s `m_skybox3d.fog.dirPrimary`, a `SENDINFO_STRUCTELEM` named with its dots.</summary>
    private const string SkyDirectionProperty = "m_skybox3d.fog.dirPrimary";

    /// <summary>The cameras the client holds; a new schema is a new client entity list, so it starts empty again.</summary>
    private PointCameraFeed _cameras = new();
    private ScenePointCamera[] _monitorsDrawn = [];

    private HashSet<object> _shared = new(ReferenceEqualityComparer.Instance);
    private EntityDecoder? _decoder;
    private EntityStateTable? _table;
    private ClientEntityPackets? _packets;
    private double _remainder;
    private bool _fullyConnected;
    private int _playerSlot;

    /// <summary>Whether the connection is a SourceTV relay, from `svc_ServerInfo`.</summary>
    private bool _isSourceTv;
    private int _maxClients;
    private int _viewEntity;

    /// <summary>
    /// `cl.viewangles` before any entity list exists; once one does, the list holds it
    /// (<see cref="ClientEntityList.SetEngineViewAngles"/>). A viewpoint before `dem_datatables` is not copied here: a signon's
    /// `democmdinfo` is taken to be zero, which answers nothing (interpolated, not measured).
    /// </summary>
    private (float Pitch, float Yaw, float Roll) _viewAngles;

    /// <summary>`gpGlobals->framecount`: the host frames run so far.</summary>
    private int _frameCount;

    /// <summary>
    /// `cl.m_bPaused` (`+0x1bc`), which a recorded `svc_SetPause` sets and `cl.IsPaused()` (engine.dll `0x1800a47c0`) answers
    /// (B949). The viewer's own pause (`demo_pause`) is not this: it holds the viewer's frame (D279).
    /// </summary>
    private bool _paused;

    /// <summary>`cl.m_bPaused`: whether a recorded server pause holds this frame (B949).</summary>
    public bool Paused => _paused;

    /// <summary>The `Signon` and `Packet` commands read so far (<see cref="SceneGameEvent.Read"/>).</summary>
    private int _reads;

    /// <summary>The `userinfo` table by slot, as read.</summary>
    private readonly Dictionary<int, PlayerInfo> _roster = [];

    /// <summary>
    /// The `userinfo` table by slot as read so far: who holds each slot now, which `GetPlayerName` and `GetSteamID` answer
    /// from (`engine->GetPlayerInfo`, D283).
    /// </summary>
    public IReadOnlyDictionary<int, PlayerInfo> Roster => _roster;

    /// <summary>What the client counts of Mann vs. Machine's waves.</summary>
    private readonly MannVsMachineTally _tally = new();

    /// <summary>`GetSteamID`'s account of a player by his entity, as `userinfo` has him; 0 for a bot or for none.</summary>
    private uint AccountOf(int entity)
    {
        foreach (PlayerInfo player in _roster.Values)
        {
            if (player.EntityIndex == entity)
            {
                return player.FriendsId;
            }
        }

        return 0;
    }

    /// <summary>`engine->GetLocalPlayer()`: `svc_ServerInfo`'s player slot plus one, or null before one is read.</summary>
    public int? LocalPlayer { get; private set; }

    /// <summary>`engine->IsHLTV()`: `svc_ServerInfo`'s `is_hltv`, false before one is read.</summary>
    public bool IsHltv => _isSourceTv;

    /// <summary>`svc_ServerInfo`'s map name as written, which `engine->GetLevelName()` answers as `maps/NAME.bsp`; null before one.</summary>
    public string? LevelName { get; private set; }

    /// <summary>`svc_ServerInfo`'s host name, which the client's `server_spawn` tells the scoreboard (B1235); null before one.</summary>
    public string? ServerName { get; private set; }

    /// <summary>The roster events read since its last change carry, shared between them.</summary>
    private Dictionary<int, PlayerInfo>? _rosterAtEvent;

    /// <summary>
    /// The world events read since it last changed carry (<see cref="SceneGameEvent.World"/>): forgotten by a frame, a
    /// `net_Tick`, a snapshot and `svc_ServerInfo`, each of which moves something in it.
    /// </summary>
    private EventWorld? _worldAtEvent;

    /// <summary>The `soundprecache` table as read, which names each sound's number.</summary>
    private readonly SoundNames _soundNames = new();

    /// <summary>The precache tables as the callbacks see them (D283 group D).</summary>
    private readonly PrecacheArrivals _precacheArrivals = new();

    /// <summary>The signon's sounds, held until the first packet sound places them (<see cref="HearSounds"/>).</summary>
    private readonly List<SceneSound> _signonSounds = [];

    /// <summary>The first packet sound's tick, or null before one is read.</summary>
    private int? _firstPacketSoundTick;
    private float _interpolation;

    /// <summary>
    /// `command_ack` (`CClientState`, offset `0x8c80`): the last packet's acknowledgement, 0 after `svc_ServerInfo`'s clear;
    /// null only before both, so a packet that names none ends without one (B862).
    /// </summary>
    private int? _commandAck;

    /// <summary>Entity updates applied, so a packet's end can tell whether it carried one: `m_nServerTick == m_nDeltaTick`.</summary>
    private int _entityUpdates;

    /// <summary>Starts playback of a demo's commands.</summary>
    /// <param name="commands">The commands, in file order.</param>
    /// <param name="protocol">The header's network protocol.</param>
    /// <param name="client">The watcher's `cl_interp`, `cl_interp_ratio` and `cl_updaterate`.</param>
    /// <param name="entities">
    /// Makes the client entity list once `dem_datatables` is read: its `ShouldInterpolate` reads the renderer's visibility,
    /// which only the caller knows.
    /// </param>
    /// <param name="view">
    /// `CDemoPlayer`'s view half over the same demo, this host's own: what `SCR_UpdateScreen` interpolates each frame
    /// (finding 68). Null hands the local player no view angles.
    /// </param>
    /// <param name="hud">What the client's HUD carries from frame to frame (<see cref="IHostHud"/>), this host's own; null for none.</param>
    public DemoHost(
        IEnumerable<DemoCommand> commands,
        ushort protocol,
        ClientInterp client,
        Func<DemoSchema, ClientEntityList> entities,
        DemoPlayer? view = null,
        IHostHud? hud = null)
    {
        Hud = hud;
        _reader = new DemoPacketReader(commands);
        _state = new NetDecodeState { NetworkProtocol = protocol };
        _client = client;
        _entities = entities;
        _view = view;
    }

    /// <summary>What the client's HUD has carried to this frame, or null for a host given none.</summary>
    public IHostHud? Hud { get; }

    /// <summary>
    /// `C_TFPlayer::GetLocalTFPlayer()->m_Shared.GetDesiredPlayerClassIndex()`: the class the local player asked for, 0 with
    /// no local player or none sent.
    /// </summary>
    public int LocalDesiredClass => TryLocal(out EntityState? local) ? local!.Integer(ClientReads.DesiredClassProperty) ?? 0 : 0;

    /// <summary>The local player's `m_Shared.GetArenaNumChanges()` (tf_player_shared.cpp:373), 0 with none (B1309).</summary>
    public int LocalArenaChanges => TryLocal(out EntityState? local) ? local!.Integer("DT_TFPlayerShared.m_nArenaNumChanges") ?? 0 : 0;

    /// <summary>The local player's `m_Shared.m_ScoreData`; nothing with none.</summary>
    public SceneLocalScore LocalScore => TryLocal(out EntityState? local) ? SceneLocalScore.Read(local!) : default;

    /// <summary>The local player's `m_Shared.IsShieldEquipped()` (tf_player_shared.cpp:555, B1309).</summary>
    public bool LocalShieldEquipped => TryLocal(out EntityState? local) && local!.Integer("DT_TFPlayerShared.m_bShieldEquipped") is > 0;

    /// <summary>
    /// The local player's `m_aObjects` in its order, less what the client has dormant, as `GetObjectOfType` goes through it (c_tf_player.cpp:7674): what he
    /// built or carries, and his sappers. The server sends it to him alone (tf_player.cpp:723). Null where the demo has none (B1309).
    /// </summary>
    /// <returns>The entities' indices.</returns>
    public IReadOnlyList<int>? LocalObjects()
    {
        if (!TryLocal(out EntityState? local) || !local!.HasElements(OwnObjectsProperty))
        {
            return null;
        }

        List<int> objects = [];

        foreach (int handle in local.WholeElements(OwnObjectsProperty))
        {
            if (_table!.Resolve(handle) is { } index && Entities!.Get(index) is { IsDormant: false })
            {
                objects.Add(index);
            }
        }

        return objects;
    }

    // `SendPropArray2`'s name has quotation marks, as `player_array`'s.
    private const string OwnObjectsProperty = "DT_TFLocalPlayerExclusive.\"player_object_array\"";

    /// <summary>`host_state.interval_per_tick`, from `svc_ServerInfo`.</summary>
    public float IntervalPerTick { get; private set; } = (float)SceneMath.Tf2TickInterval;

    /// <summary>`host_tickcount` (`0x1807571c8`).</summary>
    public int HostTickCount { get; private set; }

    /// <summary>The client tick (`cl+0x1b4`, `0x180538a14`).</summary>
    public int ClientTick { get; private set; }

    /// <summary>The last frame's `gpGlobals->curtime`, which its render draws at (`OnRenderStart`).</summary>
    public float CurTime { get; private set; }

    /// <summary>
    /// `gpGlobals->curtime` of a frame drawn while `demo_pause` holds: `cl.IsPaused()` (engine.dll `0x1800a47c0`) answers for the demo
    /// player's pause too, so `GetTime` (`0x1800a4320`) leaves the tick remainder out.
    /// </summary>
    public float WholeTickTime => ClientTick * IntervalPerTick;

    /// <summary>
    /// The last frame's `gpGlobals->frametime`, which its client-side animation, thinks and simulation advance by: 0 while
    /// a recorded `svc_SetPause` holds (`GetFrameTime`, engine.dll `0x1800a4040`; B949).
    /// </summary>
    public float FrameTime { get; private set; }

    /// <summary>The last `net_Tick`'s tick.</summary>
    public int ServerTick { get; private set; }

    /// <summary>
    /// `g_ClientGlobalVariables.tickcount` (`0x180470a68` in the imported build, finding 118), the last value written: the
    /// client tick at each host tick and by `CL_ReadPackets` unless paused, a packet's `net_Tick` by `ProcessTick`. What the
    /// local player's simulation guard compares (B958).
    /// </summary>
    public int TickCount { get; private set; }

    /// <summary>The demo tick being played (`GetPlaybackTick`, `0x180073230`).</summary>
    public int PlaybackTick => _reader.PlaybackTick(HostTickCount);

    /// <summary>
    /// The demo tick the render interpolates at: the playback tick plus the frame's remainder in ticks, the same fraction
    /// <see cref="RunFrame"/>'s render clock adds to the client tick (`0x1800a4320`).
    /// </summary>
    public double DrawnTick => PlaybackTick + (_remainder / IntervalPerTick);

    /// <summary>
    /// `host_time` (engine.dll `0x1807571c4`), which `_Host_RunFrame` writes at each frame's end from the tick count, the
    /// interval and the remainder (`0x1801a6f4d`-`0x1801a6f68`): demo time, scaled and a movie's own, as the remainder adds up
    /// `host_frametime` (`Host_FilterTime`, `0x1801a1920`). Both the write and the remainder's (`0x1801a6054`) are passed over
    /// while playback is paused (`IsPlaybackPaused`, `+0x38`), when no frame here moves either.
    /// </summary>
    public float HostTime => (HostTickCount * IntervalPerTick) + (float)_remainder;

    /// <summary>Whether `dem_stop` was read.</summary>
    public bool Stopped => _reader.Stopped;

    /// <summary>Whether `dem_synctick` was read, from which the playback tick counts.</summary>
    public bool Synced => _reader.Synced;

    /// <summary>The client entities, once `dem_datatables` is read.</summary>
    public ClientEntityList? Entities { get; private set; }

    /// <summary>The decoder, once `dem_datatables` is read.</summary>
    internal EntityDecoder? Decoder => _decoder;

    /// <summary>
    /// Reads every command to `dem_stop` (or the commands' end) as a skip from the start reads them, a frame at a time:
    /// nothing waits for its tick and prediction does not run (`IsSkipping`).
    /// </summary>
    internal void ReadToEnd()
    {
        _reader.SkipToTick(int.MaxValue);
        while (!Stopped)
        {
            RunFrame(IntervalPerTick);
        }
    }

    /// <summary>
    /// What this frame's `InterpolateViewpoint` set (finding 68): the view `SCR_UpdateScreen` hands the camera and the local
    /// player's `pl.v_angle`, one call a rendered frame on the client's one `demoplayer`; null while it sets nothing.
    /// </summary>
    public RecordedView? Viewpoint { get; private set; }

    /// <summary>
    /// What the HUD, camera and effects read this frame off the entities received (D283 group B): `TFGameRules()`, the
    /// player and objective resources, the teams, the timers, the buildings and the rest are client entities, read where
    /// they stand when drawn. Read again after each packet's entities, the cap pulse stamped at the packet's tick
    /// (the receive stamps it); null before the first. Its players are empty: they are the entity list's (group A).
    /// </summary>
    public HostFrame? Frame { get; private set; }

    /// <summary>The server's replicated convars as read: every `net_SetConVar` so far, Valve's defaults before any.</summary>
    public ServerConVars ConVars { get; private set; } = new();

    /// <summary>
    /// Which read of the demo last set `sv_cheats`, counted from its start, or 0 for none: the watcher sets it too, so when each did
    /// decides (B1071). The same for every host that has read as far.
    /// </summary>
    public int CheatsSetAt { get; private set; }

    /// <summary>
    /// `modelinfo->GetModelIndex( name ) != -1` (<see cref="ModelPrecache.Names"/>): the client makes no entity of its own of a model the server has
    /// not precached (`C_BaseEntity::InitializeAsClientEntity`, `c_baseentity.cpp:1130-1143`).
    /// </summary>
    /// <param name="name">The model, its slashes as the game wrote them.</param>
    /// <returns>True for one precached, and for any before the demo has named one.</returns>
    public bool Precached(string name) => _precache.IsEmpty || _precache.Names(name);

    /// <summary>Whether the server has the spectator GUI open: the last `specgui` `VGUIMenu` read (B516).</summary>
    public bool SpectatorGuiShown { get; private set; }

    /// <summary>The game events, HUD user messages and the demo's own sounds read, kept for the HUD's reach (D283 group C).</summary>
    public HudHeard HudHeard { get; } = new();

    /// <summary>
    /// Every one of the demo's own sounds (`svc_Sounds`) read since the file's start, in tick order,
    /// never forgotten (D283 group G): a played frame takes its span (<see cref="SceneSound.Span"/>), and what a
    /// skip still dispatches and a seek's deck deals reach back further. `CClientState::ProcessSounds` (engine.dll x64
    /// `0x1801f98b0`) queues each and `CL_DispatchSounds` (`0x18008bb10`) hands the queue on once a frame and empties it, so
    /// this is above Valve only in what it retains.
    /// </summary>
    public IReadOnlyList<SceneSound> Sounds => _sounds;

    private readonly ChunkedList<SceneSound> _sounds = [];

    /// <summary>The corpses the received entities have created, in creation order (D283 group F).</summary>
    public CorpseFeed Corpses { get; private set; } = new();

    /// <summary>
    /// The prop tracks' client state (<see cref="PropFeed"/>): its per-class facts so far, the `CTFWearable` classes, whose
    /// model is their creation model validated (`tf_item_wearable.cpp:452-516`), and those that bone-merge themselves.
    /// </summary>
    internal PropFeed? Props { get; private set; }


    /// <summary>
    /// A packet's inputs to the attribute provision and vision step, as it is applied (D283 group G): a received `m_iState`
    /// first, then each entity's facts (<see cref="TfWeaponModels.Packet"/>). Nothing runs before the install's facts exist.
    /// </summary>
    private void ProvisionReceived(List<DecodedEntity> applied)
    {
        if (Entities?.Install?.Invoke() is not { } install || _table is null)
        {
            return;
        }

        TfWeaponModels weapons = Props!.Weapons;
        if (weapons.Step is null)
        {
            // A cache every copy reads and none owns (B870), as every checkpoint shares it.
            _shared.Add(install);
        }

        weapons.UseFacts(install);
        weapons.StatesReceived(applied, _table, Props.CombatWeapons);

        weapons.Packet(applied, WeaponContextFor(install), Props.PredictsForOwner, Props.CombatWeapons);
    }

    /// <summary>What a flame's points fly through now (<see cref="ClientEntityList.FlameTrace"/>).</summary>
    private Func<System.Numerics.Vector3, System.Numerics.Vector3, float, FlameHit?>? Flames() => Entities?.FlameTrace?.Invoke(this);

    /// <summary>The recording as a weapon update on the host finds it: its model state is the host entity's (D295).</summary>
    private WeaponContext WeaponContextFor(IModelFacts install) => new(
        _table!, _precache, _state.NetworkProtocol, _playerSlot, _isSourceTv, _conVars.Lookup(), install, Props!.Weapons, Entities);

    /// <summary>
    /// `CTFWeaponBase::UpdateModelIndex` for one TF weapon in the packet's `PostDataUpdate`s (`tf_weaponbase.cpp:3455-3484`),
    /// with the flags the last render computed; its update is kept for the frame's `OnDataChanged` (<see cref="ProvisionDataChanged"/>).
    /// </summary>
    /// <returns>The model wanted, null when nothing can name one; and whether it is the world model's branch.</returns>
    private (string? Model, bool World) WeaponModel(ClientEntity entity, EntityState state, IReadOnlyList<DecodedProperty> received)
    {
        int? owner = _table!.Resolve(state.WeaponOwnerHandle());
        bool firstPerson = InFirstPerson(owner);
        if (Entities?.Install?.Invoke() is not { } install || Props is not { Weapons.Step: not null })
        {
            return (null, !firstPerson);
        }

        if (state.JustCreated)
        {
            // A new object's `m_nModelIndex` and `m_iCachedModelIndex` are the constructor's (`tf_weaponbase.cpp:335`).
            entity.ModelPath = null;
            entity.ClientModelIndex = null;
            entity.CachedWorldModel = null;
            entity.FirstPersonWorldModel = null;
            entity.UnindexedWorldModel = null;
            entity.StepHands(active: false, broken: false, local: false);
        }

        WeaponCall call = new(state, entity, owner, firstPerson, WeaponContextFor(install));
        TfWeaponModels.NoteViewModel(ref call, received);
        string? desired = Props.Weapons.BeforeLatch(ref call);
        Props.WeaponCalls[entity.Index] = call;
        return (desired, !firstPerson);
    }

    /// <summary>
    /// Each updated entity's `ValidateModelIndex` in its `PostDataUpdate` (`c_baseentity.cpp:2609`), with the flags the last
    /// render computed, and what every later draw chooses among (<see cref="ClientEntity.Vision"/>).
    /// </summary>
    /// <remarks>
    /// A wearable or ammo pack first sets `m_nModelIndex = GetWorldModelIndex()` (`tf_item_wearable.cpp:510-516`,
    /// `c_tf_ammo_pack.cpp:112-118`), whose `m_nWorldModelIndex` is the creating update's model, kept by its creating
    /// `OnDataChanged` (`tf_item_wearable.cpp:796-806`) and untranslated in the creating update's own validation
    /// (<see cref="VisionModels.AtCreation"/>). Every entity but a player then takes an `m_nModelIndexOverrides` entry the
    /// flags select (`c_baseentity.cpp:2494-2532`). A TF weapon's `m_nModelIndex` is its own `UpdateModelIndex`'s
    /// (<see cref="WeaponModel"/>); the pointer is set to the override, or back to `m_nModelIndex`, alone.
    /// </remarks>
    private void ValidateModels(List<DecodedEntity> applied)
    {
        if (Entities is null || _table is null || Props is null)
        {
            return;
        }

        TfWeaponModels weapons = Props.Weapons;
        int protocol = _state.NetworkProtocol;
        foreach (DecodedEntity decoded in applied)
        {
            if (decoded.UpdateType is not (EntityUpdateType.Enter or EntityUpdateType.Delta)
                || !_table.TryGet(decoded.EntityIndex, out EntityState? state)
                || Entities.Get(decoded.EntityIndex) is not { IsPlayer: false } entity)
            {
                continue;
            }

            if (entity.IsTfWeapon)
            {
                entity.Vision = TfWeaponModels.VisionOf(state, null, false, false, null, _precache, protocol, _table);
                if (entity.ClientModelIndex is { } index)
                {
                    entity.ModelPath = TfWeaponModels.ModelIndexOverride(state, _precache, protocol, weapons.VisionFlags) ?? index;
                }

                continue;
            }

            bool translates = weapons.TranslatesEachDraw.Contains(state.ClassId);
            string? creationModel = translates ? weapons.CreationModel(state, entity.ModelPath) : null;
            entity.Vision = TfWeaponModels.VisionOf(
                state,
                creationModel,
                translates,
                weapons.Wearables.Contains(state.ClassId),
                // "" for a wire index no table holds: `SetModelByIndex` of it is the NULL model (B873 review 8, item 3).
                entity.ModelPath ?? string.Empty,
                _precache,
                protocol,
                _table);
            entity.ModelPath = TfWeaponModels.Validated(
                state, entity.ModelPath, entity.Vision, _table, weapons.VisionFlags, weapons.WeaponVisionFlags);
        }
    }

    /// <summary>
    /// An entity's `ValidateModelIndex` at its draw (`c_baseanimating.cpp:3194-3196`): its choices
    /// (<see cref="ClientEntity.Vision"/>) by this render's flags (<see cref="RenderVision"/>).
    /// </summary>
    /// <param name="entity">The entity drawn.</param>
    /// <returns>The model drawn; "" for the NULL pointer, null for none.</returns>
    public string? DrawnModel(ClientEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity.Vision is not { } choices || _table is null)
        {
            return entity.ModelPath;
        }

        (int vision, int weaponVision) = RenderVision;
        return choices.Resolve(
            entity.ModelPath ?? string.Empty, vision, weaponVision, TfWeaponModels.ParachuteActive(choices, _table));
    }

    /// <summary>
    /// `g_nLocalPlayerVisionFlags` and its weapons check as this render computed them, without the watcher's
    /// `tf_spectate_pyrovision` (<see cref="LocalVisionFlags.With"/>); null before the install's facts.
    /// </summary>
    public LocalVisionFlags? VisionFlags => Props?.Weapons.Step?.Flags;

    /// <summary>
    /// `g_nLocalPlayerVisionFlags` and `g_nLocalPlayerVisionFlagsWeaponsCheck` as this render's `UpdateLocalPlayerVisionFlags`
    /// computed them, with the watcher's `tf_spectate_pyrovision` as it read it (<see cref="ClientEntityList.ClientConVars"/>);
    /// 0 before the install's facts.
    /// </summary>
    public (int Vision, int WeaponVision) RenderVision => (Props?.Weapons.VisionFlags ?? 0, Props?.Weapons.WeaponVisionFlags ?? 0);

    /// <summary>
    /// The frame's `OnDataChanged`s as far as provision goes (`attribute_manager.cpp:146-160`, `econ_entity.cpp:285-307`),
    /// each queued entity once in the queue's order, after this render's vision flags (<see cref="RunFrame"/>).
    /// </summary>
    private void ProvisionDataChanged()
    {
        if (Props?.Weapons is not { Step: not null } weapons || Entities is null || _table is null)
        {
            return;
        }

        foreach (ClientEntity queued in Entities.QueuedDataChanges())
        {
            if (queued.IsPlayer && _table.TryGet(queued.Index, out EntityState? player))
            {
                weapons.PlayerChanged(player);
            }

            weapons.DataChanged(queued.Index);

            WeaponDataChanged(queued);
        }

        // A weapon's update not queued this frame — released before it — asks nothing more.
        Props.WeaponCalls.Clear();
        Entities.WeaponsShown.Clear();
        weapons.DataChangedDone();

        // Each player's `m_Providers` is his own: an item's `OnDataChanged` changes its owner's list, queued or not.
        foreach (ClientEntity player in Entities.All)
        {
            if (player.IsPlayer)
            {
                player.Providers = weapons.Providers(player.Index);
            }
        }
    }

    /// <summary>
    /// `C_BaseCombatWeapon::OnDataChanged` after the whole of `PostDataUpdate` (`c_basecombatweapon.cpp:134-164`): the weapon asks its
    /// world model again. A packet need not have brought it: `CTFWeaponBase::SetWeaponVisible` queues one of its own
    /// (`tf_weaponbase.cpp:2747-2750`, `c_baseentity.cpp:2153-2157`), which is how a taunt's prop takes the weapon's place as the taunt starts.
    /// </summary>
    private void WeaponDataChanged(ClientEntity weapon)
    {
        if (!Props!.WeaponCalls.Remove(weapon.Index, out WeaponCall call))
        {
            if (!weapon.IsTfWeapon || Entities!.Install?.Invoke() is not { } install || !_table!.TryGet(weapon.Index, out EntityState? state))
            {
                return;
            }

            call = new WeaponCall(state, weapon, _table.Resolve(state.WeaponOwnerHandle()), firstPerson: false, WeaponContextFor(install));
        }

        call.FirstPerson = InFirstPerson(call.Owner);
        if (Props.Weapons.AfterUpdate(ref call) is { } world)
        {
            weapon.ModelPath = world;
            Entities!.SetModelPointer(weapon, CurTime);
        }
    }

    /// <summary>
    /// Each queued medigun's `CWeaponMedigun::OnDataChanged` (<see cref="ClientMedigun"/>), in the data-change queue, with its
    /// fields as the packets left them; the frame's sound acts are stamped with its playback tick.
    /// </summary>
    private void MedigunsDataChanged()
    {
        if (Entities is not { } list || _table is null)
        {
            return;
        }

        list.FrameTick = PlaybackTick;
        foreach (ClientEntity queued in list.QueuedDataChanges())
        {
            if (queued.Medigun is { } medigun && _table.TryGet(queued.Index, out EntityState? state))
            {
                medigun.DataChanged(list, new MedigunSent(
                    state.Integer(HealBeamFeed.HealingKey) is > 0,
                    _table.Resolve(state.Integer(HealBeamFeed.TargetKey)),
                    _table.Resolve(state.Integer(LastTargetKey)),
                    _table.Resolve(state.Integer(OwnerKey)),
                    state.ItemDefinitionIndex(),
                    state.Integer(ResetParityKey) is > 0,
                    state.Integer(ResistTypeKey) ?? 0));
            }
        }
    }

    /// <summary>`m_hLastHealingTarget` (`tf_weapon_medigun.cpp:155`).</summary>
    private const string LastTargetKey = "DT_WeaponMedigun.m_hLastHealingTarget";

    /// <summary>`m_nChargeResistType` (`tf_weapon_medigun.cpp:154`).</summary>
    private const string ResistTypeKey = "DT_WeaponMedigun.m_nChargeResistType";

    /// <summary>`m_bResetParity` (`tf_weaponbase.cpp:213`).</summary>
    internal const string ResetParityKey = "DT_TFWeaponBase.m_bResetParity";

    /// <summary>`m_hOwnerEntity`.</summary>
    private const string OwnerKey = "DT_BaseEntity.m_hOwnerEntity";

    /// <summary>What the client's mediguns did to their sound patches (D283), frame by frame.</summary>
    public MedigunSoundFeed MedigunSounds { get; } = new();

    /// <summary>What the crit boosts left outside any player: every demo charge's crit, and the effects fading (D283).</summary>
    public CritBoostFeed CritBoosts { get; } = new();

    /// <summary>The bubbles round players whom a resist keeps (B987).</summary>
    public ResistShields Shields { get; } = new();

    /// <summary>An entity as a corpse's gear is walked (<see cref="PlayerChild.Describe"/>).</summary>
    private PlayerChild Child(EntityState state) => PlayerChild.Describe(
        _table!,
        state,
        Props!.Weapons.CreatedModel(state),
        Props.Weapons.Wearables.Contains(state.ClassId),
        Props.MergesItself.Contains(state.ClassId),
        _precache,
        _state.NetworkProtocol);

    /// <summary>
    /// The watcher's settings, whose HUD reach <see cref="HudHeard"/> keeps (D220): the feed that hears this host hands its
    /// own each frame, so a longer `hud_deathnotice_time` keeps what its longer window asks for.
    /// </summary>
    public WindowSettings HudReach { get; set; } = new();

    /// <summary>`m_iCurrentCP`: the point the local player last started touching, or -1.</summary>
    public int TouchedPoint { get; private set; } = -1;

    /// <summary>
    /// The local player's `m_audio` as its last data change handed it to the soundscape system (`Soundscape_Update`), or
    /// null before one carrying an index. The system's own early return on an unchanged index and entity is the mixer's.
    /// </summary>
    public SceneSoundscape? Soundscape { get; private set; }

    /// <summary>
    /// The fog the last <see cref="RenderView"/>'s last `EnableWorldFog` drew through, the main world pass's, or null for none
    /// or not drawn. Under water refracting it is `CRefractionView`'s; the main underwater pass draws with the volume's fog
    /// (<see cref="ViewGates.WorldFogCalls"/>).
    /// </summary>
    public SceneFog? WorldFog { get; private set; }

    /// <summary>The fog the last <see cref="RenderView"/>'s `Enable3dSkyboxFog` drew the 3D sky through, or null for none or not drawn.</summary>
    public SceneFog? SkyFog { get; private set; }

    /// <summary>
    /// The monitors the last <see cref="RenderView"/>'s `DrawMonitors` drew (`viewrender.cpp:3240-3293`), in its order, the last the one left in the
    /// target: every active, non-dormant camera newest-constructed first (<see cref="PointCameraFeed.Walk"/>), less a fogged
    /// one with no local player, which `DrawOneMonitor` returns from before drawing (`:3183-3186`). Each carries the world
    /// fog it drew through in <see cref="ScenePointCamera.DrawnFog"/>: a
    /// fogged camera's through the local player's fog state (<see cref="PlayerFog.Monitor"/>), an unfogged one's the
    /// player's own, null for none.
    /// </summary>
    public IReadOnlyList<ScenePointCamera> MonitorsDrawn => _monitorsDrawn;

    /// <summary>`CTFHudEscort`'s state for a team, as the train watchers received have left it.</summary>
    /// <param name="team">`m_nTeam`.</param>
    /// <returns>The panel's state.</returns>
    public SceneEscort EscortFor(int team) => _escort.For(team);

    /// <summary>`env_tonemap_controller`'s overrides as each received packet left them.</summary>
    public TonemapFeed Tonemap { get; } = new();

    /// <summary>The map's color tables, as this frame weighs them (B1253).</summary>
    public ColorCorrectionFeed ColorCorrection { get; } = new();

    /// <summary>`shadow_control`'s globals as each received packet left them.</summary>
    public ShadowControlFeed ShadowControl { get; } = new();

    /// <summary>The `env_sun` overlays as each received packet left them.</summary>
    public SunFeed Suns { get; } = new();

    /// <summary>The cameras `DrawMonitors` walks, as each received packet left them (B511).</summary>
    public PointCameraFeed PointCameras => _cameras;

    /// <summary>The received entity state, once `dem_datatables` is read.</summary>
    public EntityStateTable? Table => _table;

    /// <summary>
    /// Prediction's inputs as read (D283 group E): each `dem_usercmd` and each packet's acknowledgement, at the tick the
    /// read places it (`EntityStateTable.ReadAt`).
    /// </summary>
    public CommandBuffer Input { get; } = new();

    /// <summary>`MINIMUM_TICK_INTERVAL` (`const.h:32`), a double.</summary>
    private const double MinimumTickInterval = 0.001;

    /// <summary>`sv_client_predict`, which `cl_predict` is bounded by (`cdll_bounded_cvars.cpp:36-48`).</summary>
    private const string ClientPredictConVar = "sv_client_predict";

    /// <summary>`MAXIMUM_TICK_INTERVAL` (`const.h:33`), a double.</summary>
    private const double MaximumTickInterval = 0.1;

    /// <summary>
    /// The longest frame time the host runs: its ticks fit an int at the shortest interval taken, with the largest
    /// remainder (under one interval) added.
    /// </summary>
    private const double LongestFrameTime = (int.MaxValue * MinimumTickInterval) - MaximumTickInterval;

    /// <summary>
    /// Refuses a frame time the host cannot run: NaN poisons the remainder, a negative one runs the remainder backwards,
    /// and one past <see cref="LongestFrameTime"/> (infinity included) saturates the tick count to `int.MaxValue` ticks,
    /// which never returns in practice.
    /// </summary>
    /// <param name="frameTime">The frame time.</param>
    /// <param name="name">The caller's parameter.</param>
    /// <remarks>
    /// The upper bound is a guard, not `Host_FilterTime`'s cap, which the viewer clock applies before a frame time gets
    /// here (`PlaybackPresenter.MaximumFrameSeconds`, B931). It is a constant, not the host's remainder and interval, so
    /// every entry point refuses before it records or replays anything.
    /// </remarks>
    internal static void RequireFrameTime(double frameTime, string name)
    {
        if (frameTime is not (>= 0d and <= LongestFrameTime))
        {
            throw new ArgumentOutOfRangeException(name, frameTime, string.Create(CultureInfo.InvariantCulture, $"A frame time is a number from 0 to {LongestFrameTime} seconds."));
        }
    }

    /// <summary>
    /// Whether `svc_ServerInfo`'s tick interval is one the client takes: `CBaseClientState::ProcessServerInfo`
    /// (engine.dll `0x18006ad70`) refuses one below `MINIMUM_TICK_INTERVAL` or above `MAXIMUM_TICK_INTERVAL`
    /// (`const.h:32-33`) with "Interval_per_tick %f out of range [%f to %f]". The constants are doubles and the float is
    /// widened before the compare (`cvtps2pd`; `comisd` at current x64 engine.dll RVA `0x6bbfc` and `0x6bc06`, each
    /// followed by a `ja`, at `0x6bc00` and `0x6bc0a`), so
    /// `0.1f` is refused.
    /// </summary>
    /// <param name="interval">The interval the message states.</param>
    /// <returns>Whether the host adopts it.</returns>
    /// <remarks>
    /// A NaN is refused: the analysed build's `jc` (`0x18006aee6`) refuses it, the current shipped build's `ja` lets it
    /// through (finding 118), and a NaN interval runs no tick, so a replay to a tick would never end. The engine's refusal fails the message and so the
    /// connection; the host keeps its interval and reads on (not ported).
    /// </remarks>
    internal static bool AcceptsTickInterval(float interval) => (double)interval is >= MinimumTickInterval and <= MaximumTickInterval;

    /// <summary>
    /// A frame's time, made to end on the whole tick it would end a hair short of (B954). The caller works the time out as the way
    /// to a tick, and the float `host_frametime` can round it below what the remainder still needs: the frame then draws at the
    /// tick with the tick itself, and its packet, not run. `demo_gototick` lands on whole ticks, so it has no such frame.
    /// </summary>
    /// <param name="frameTime">The frame's time in seconds.</param>
    /// <param name="within">How far short of a tick, in seconds, still counts as meant for it.</param>
    /// <returns>The time to run: the frame's own unless it ends that little short, then the least float that reaches the tick.</returns>
    internal double TimeOntoWholeTick(double frameTime, double within)
    {
        float time = (float)frameTime;
        double end = _remainder + time;

        // Exact in a double: a whole number of ticks times the float interval.
        double whole = Math.Round(end / IntervalPerTick) * IntervalPerTick;
        double left = whole - end;
        if (left <= 0d || left >= within)
        {
            return frameTime;
        }

        time = (float)(whole - _remainder);
        while (_remainder + time < whole)
        {
            time = MathF.BitIncrement(time);
        }

        return time;
    }

    /// <summary>One host frame (`_Host_RunFrame`).</summary>
    /// <param name="frameTime">The frame's time in seconds, as <see cref="RequireFrameTime"/> takes it.</param>
    public void RunFrame(double frameTime)
    {
        RequireFrameTime(frameTime, nameof(frameTime));

        // The HUD streams are kept for the watcher's HUD reach: above Valve only in what is retained (`HudHeard`).
        HudHeard.Forget(PlaybackTick - WindowReach.HudTicks(HudReach, IntervalPerTick));

        _frameRan = false;
        _playersBuilt = null;

        // A new frame, not rendered yet (RenderView, RenderHeld).
        _rendered = null;
        _preRender = null;

        // `gpGlobals->framecount`, `host_framecount`, once a host frame: `CalcIsAttackCritical` rolls once per value
        // (`tf_weaponbase.cpp`), comparing it with the weapon's last check frame, 0 on a new weapon. So the first frame's
        // count is 1, not 0, and every list takes the host's count, including one built later in the frame (an engine
        // global). Where in the frame it moves is not read (interpolated).
        _frameCount++;
        if (Entities is { } counted)
        {
            counted.FrameCount = _frameCount;
            counted.ConVars = ConVars;
            counted.ForgetFiredEvents();
        }

        // `FRAME_START` runs before the frame's ticks (`CEngine::Frame` before `HostState_Frame`), and there
        // `CheckCLInterpChanged` hands every variable the amount (`cdll_client_int.cpp:2344`, `c_baseentity.cpp:6443-6465`):
        // a bound read by this frame's packets applies from the next frame.
        _interpolation = InterpolationAmountNow();
        // `Host_FilterTime` (`0x1801a1920`) holds `host_frametime` as a float; `_Host_RunFrame` (`0x1801a5eb0`) widens it
        // into the double remainder. Its cap is the viewer clock's (`PlaybackPresenter.MaximumFrameSeconds`, B931).
        _drawnBefore = DrawnTick;
        _remainder += (float)frameTime;

        int ticks = 0;
        if (IntervalPerTick <= _remainder)
        {
            ticks = (int)Math.Floor(_remainder / IntervalPerTick);
            _remainder -= ticks * IntervalPerTick;
        }

        for (int tick = 0; tick < ticks; tick++)
        {
            HostTickCount++;

            // `_Host_RunFrame` (`0x1801a4570` in the imported build, single-threaded host) writes
            // `g_ClientGlobalVariables.tickcount` from the client tick before each tick's `_Host_RunFrame_Client`, paused or not.
            TickCount = ClientTick;
            RunFrameClient();
        }

        // A frame that ran no tick reads anyway only in a timedemo (`IsPlayingTimeDemo`, player vtable `+0x40`,
        // `0x180073d40`) or a skip (`IsSkipping`, `+0x48`, `0x180073d90`); no timedemo is played here.
        if (ticks == 0 && _reader.IsSkipping)
        {
            RunFrameClient();
        }

        // `CL_RunPrediction` after the frame's ticks, skipped only while the demo skips (D205, engine `0x180092710`), then
        // `interpolation_amount`, the remainder over the interval (finding 118, item 5). `cl_predict` is the server's
        // `sv_client_predict` unless that is -1, when TF2's client holds 1: on wherever it is not 0.
        if (Entities is { } predicted)
        {
            predicted.ClientPredicts = _conVars.GetBool(ClientPredictConVar);
            predicted.IntervalPerTick = IntervalPerTick;
            predicted.InterpolationFraction = (float)(_remainder / IntervalPerTick);
            if (!_reader.IsSkipping)
            {
                // Nothing writes `tickcount` between the ticks and this call (`_Host_RunFrame`, `0x1801a4570` in the imported
                // build), so it is the last value written (finding 118).
                Predict(predicted);
            }
        }

        // Paused (B949): `_Host_RunFrame` sets `insimulation = IsPaused()` (`0x1801a6662`-`0x1801a6670`), so `GetTime`
        // (`0x1800a4320`) leaves the remainder out, and `GetFrameTime` (`0x1800a4040`) answers 0.
        FrameTime = _paused ? 0f : (float)frameTime;
        ClientFrameClock frame = new((ClientTick * IntervalPerTick) + (_paused ? 0f : (float)_remainder), _interpolation, LastTimeStamp);
        CurTime = frame.CurTime;
        _frameClock = frame;
        _worldAtEvent = null;

        // `SCR_UpdateScreen` runs `InterpolateViewpoint` before `FRAME_RENDER_START` (finding 68): `SetViewOrigin`,
        // `SetViewAngles`, then `SetLocalViewAngles`, the local player's `pl.v_angle` (engine.dll `0x180072180`, vtable
        // `+0x48`, `+0x58`, `+0x68`). While it answers nothing the engine sets nothing.
        Viewpoint = _view?.InterpolateViewpoint(DrawnTick);
        if (Viewpoint is { } viewpoint && Entities is { } list)
        {
            list.SetView(viewpoint.Origin, viewpoint.Angles, frame.CurTime);
            list.LocalViewAngles = (viewpoint.LocalAngles.Pitch, viewpoint.LocalAngles.Yaw, viewpoint.LocalAngles.Roll);
        }

        // `OnRenderStart`: `UpdateLocalPlayerVisionFlags` once per render (`cdll_client_int.cpp:2151`, its only caller), then
        // the interpolation, the client-side animation, the data-change events and `SimulateEntities` (`:2156`, `:2189`,
        // `:2194`, `:2207`). An `OnDataChanged` that registers a provider is seen by the next render's flags, not this one's.
        // `GetVisionFilterFlags` reads the watcher's `tf_spectate_pyrovision` there (`c_tf_player.cpp:8080-8087`). The render
        // before's flags are what a wearable not validated since chose, which a corpse made this frame copies.
        (int Vision, int WeaponVision) renderBefore = RenderVision;
        Props?.Weapons.UpdateVisionFlags(
            LocalVisionFlags.IsTrue(Entities?.ClientConVars?.Invoke(LocalVisionFlags.SpectatePyrovision)));
        // `engine->IsPaused()` clears `s_bInterpolate` and extrapolation (`c_baseentity.cpp:3226-3229`, `:3257`; B949).
        Entities?.InterpolateServerEntities(frame, interpolate: !_paused, extrapolate: !_paused);

        // `view->OnRenderStart()` (`cdll_client_int.cpp:2184`) runs `SetUpViews` (`view.cpp:503`), whose `GetZFar`
        // (`:598-622`, `:633`) reads `GetFogParams()->farz`, `&m_CurrentFog`: before this frame's data changes and
        // `UpdateFogController` (`:2194`, `:2207`). A player created this frame is a new, zeroed entity whose
        // `DataChanged(created)` has not run yet: its farz is 0, which `GetZFar` does not take (`view.cpp:609-615`).
        float farZ = TryLocal(out _) && Entities!.Get(_playerSlot + 1) is { DataChangeEventCreated: false } ? _fog.Current.FarZ : 0;
        FogFarZ = farZ > 0 ? farZ : null;

        // `input->CAM_Think()` (`:2179`) before it, and its own `CalcView` and `OverrideView` (B1042).
        StepCamera();
        Entities?.BobViewModels(frame, FrameTime, IsHltv);
        Entities?.UpdateClientSideAnimations(frame, FrameTime, ClientTick, _table, _conVars.GetBool(LoserState.AlwaysLoserConVar));

        // `C_BasePlayer::OnDataChanged`, local player only: `Soundscape_Update( m_Local.m_audio )`, then
        // `FogControllerChanged` on a new handle (`c_baseplayer.cpp:1025-1056`).
        bool hasLocal = TryLocal(out EntityState? local);
        if (hasLocal && Entities!.Get(_playerSlot + 1) is { DataChangeEventQueued: true } changed)
        {
            if (SceneSoundscape.Of(local!) is { } audio)
            {
                Entities.WriteSoundMixer(SoundMixerChoice.Started(Soundscape, audio, changed.InFreezeCam));
                Soundscape = audio;
            }

            (int? handle, FogParams? controller) = FogController(local!);
            _fog.DataChanged(handle, controller, changed.DataChangeEventCreated, frame.CurTime);
        }

        ProvisionDataChanged();
        MedigunsDataChanged();
        if (Entities is { } seeing)
        {
            seeing.LocalPyrovision = VisionFlags is { } flags &&
                (flags.With(LocalVisionFlags.IsTrue(seeing.ClientConVars?.Invoke(LocalVisionFlags.SpectatePyrovision))).Vision & VisionModels.PyroFlag) != 0;
        }

        (bool cameraChanged, bool tauntChanged) = Entities?.Get(_playerSlot + 1) is { DataChangeEventQueued: true } updated
            ? (true, updated.TauntItemChanged)
            : default;
        Entities?.ProcessOnDataChangedEvents(frame.CurTime, _received ??= ReceivedOf);

        // Those a player's own `OnDataChanged` queued behind him, as at a taunt's end.
        if (Props is { Weapons.Step: not null } && _table is not null)
        {
            foreach (ClientEntity weapon in Entities?.WeaponsShown ?? [])
            {
                WeaponDataChanged(weapon);
            }
        }

        Entities?.WeaponsShown.Clear();
        if (cameraChanged)
        {
            CameraDataChanged(tauntChanged);
        }

        // `C_TFRagdoll::OnDataChanged( DATA_UPDATE_CREATED )` in the same queue (`cdll_client_int.cpp:2194`): each corpse this
        // frame's packets created, from the player as they all left him (`c_tf_player.cpp:1157-1266`). TF2 builds none created
        // while a demo skips (`:1190-1193`); this builds every one, above Valve (D250), and the host never skips.
        if (_table is { } described)
        {
            // No delegate made in a frame that builds none; none is cached either, as a checkpoint shares delegates (`StateCopy`).
            Corpses.DataChanged(
                described,
                _playerSlot,
                Corpses.Building ? Child : null,
                (renderBefore, RenderVision),
                PlaybackTick,
                Corpses.Building ? player => Entities?.PoseOfTheDead(player, frame) : null,
                Corpses.Building ? SceneRagdoll.FadeTimeOf(Entities?.ClientConVars) : SceneRagdoll.DefaultFadeTime,
                Corpses.Building ? player => Entities?.StartOfTheDead(player, frame) ?? default : null,
                Corpses.Building ? HalloweenOf : null);
        }

        // The place of a brush hung from a model's attachment, which what follows traces against (B942).
        Entities?.PlaceOnAttachments(this);

        // `SimulateEntities`: the think list, then each entity's `Simulate` (`cdll_client_int.cpp:2005-2014`), the local
        // player's running `UpdateFogController` (`c_baseplayer.cpp:2174-2180`). The render's fog is RenderView's.
        Entities?.PerformThinkFunctions(
            frame.CurTime, FrameTime, PlaybackTick, _table is { } table ? table.Resolve : null, frame.Interpolation, Flames, this);
        Corpses.Think(FrameTime, PlaybackTick, player => Entities?.StartOfTheDead(player, frame).Stood);
        Entities?.Banners.CorpsesMade(Corpses.All);
        Entities?.Banners.Think(Entities, Corpses.All, frame.CurTime, PlaybackTick);
        foreach (NearMiss miss in Entities?.NearMisses ?? [])
        {
            Entities!.TempEntities?.NearMiss(this, miss);
        }

        Entities?.Simulate(frame, FrameTime, _received);
        if (Entities is { } flashing)
        {
            ObservePredictedFlashes(flashing);
        }

        if (hasLocal)
        {
            (int? handle, FogParams? controller) = FogController(local!);
            _fog.Update(handle, controller, frame.CurTime);
        }

        // `ResetColorCorrectionWeights`, then each one's `ClientThink` (`cdll_client_int.cpp:2204-2207`, B1253).
        ColorCorrection.Frame(
            Entities?.Get(_playerSlot + 1)?.AbsPlace,
            Entities?.ClientConVars?.Invoke(ColorCorrectionFeed.DisableConVar) is { } off && LocalVisionFlags.IsTrue(off));

        // `PhysicsSimulate()` (`cdll_client_int.cpp:2208`): what the frame's shots strike is where this left it.
        Entities?.Physics?.Frame(this);

        // `engine->FireEvents()` (`cdll_client_int.cpp:2215`), on the frame's clock: `GetTime` adds the remainder outside
        // simulation. Only the player animation event has a receiver here yet.
        _events.RunDue(frame.CurTime, _fullyConnected, this, static (host, effect, tick) => host.Fire(effect, tick));

        // `RecalcBodygroupsIfDirty`, which `C_TFPlayer::DrawModel` starts with (`c_tf_player.cpp:6935`): after the events.
        Entities?.RecalcBodies();

        // The view sets bones up after the events, which is where a minigun's barrel turns and a missing sequence becomes 0.
        Entities?.StandardBlendingRules(FrameTime);

        // `CProxyModelGlowColor::OnBind` as his weapon is drawn, which keeps `m_bChargeGlowing` (`c_tf_player.cpp:2061-2109`).
        if (LocalDemoman is { ChargeGlow: { } glow } demoman && ReceivedOf(demoman) is { } bound)
        {
            glow.Bind(bound, frame.CurTime, Entities!.CritRules.WeaponCrits);
        }

        // `tempents->Update()`, after the events (`cdll_client_int.cpp:2218`): what a syringe strikes is marked and sounds below.
        Entities?.ClientTempModels?.Frame(this);

        // `ParticleMgr()->Simulate( gpGlobals->frametime )` (`cdll_client_int.cpp:2234`), of what a map's own entities hold.
        Entities?.SimulateMapParticles(FrameTime);

        // What this frame's data changes wiped and its events shot, in the order the events fired. Before the sounds, which play
        // the ricochets it made.
        Entities?.ClientDecals?.Frame(this);

        // What this frame's prediction, animation and `Simulate`s played (`ClientEntityList.FiredEvents`): sounds only, each
        // carrying the phase it falls in, so making them here moves none.
        Entities?.ClientSounds?.Frame(this);

        // The HUD paints after the frame; only a frame that ran a tick read anything new for it.
        if (ticks > 0)
        {
            Hud?.HearFrame(this);
        }

        PaintCamera();

        _frameRan = true;
    }

    /// <summary>
    /// `CL_RunPrediction`, and the shots its commands fired and the swings they landed, traced before anything else moves (B945): the engine's
    /// `FX_FireBullets` runs inside the command.
    /// </summary>
    private void Predict(ClientEntityList list)
    {
        // Held for the pass alone: a checkpoint shares delegates, and one kept would ask this host for a resumed copy (B947).
        list.SwingTrace = smack => list.TempEntities?.Struck(this, smack);
        try
        {
            list.RunPrediction(PlaybackTick, TickCount);
        }
        finally
        {
            list.SwingTrace = null;
        }

        foreach (OwnShot shot in list.OwnShots)
        {
            list.TempEntities?.Shoot(this, shot);
        }

        foreach (OwnSmack smack in list.OwnSmacks)
        {
            list.TempEntities?.Smack(this, smack);
        }
    }

    /// <summary>
    /// The local player's view models and weapons through `DoAnimationEvents`' muzzle flash test (`c_baseanimating.cpp:3575-3580`),
    /// whose parity his own prediction raises before the server's arrives (B945). Everyone else's changes only with a packet,
    /// where <see cref="ObserveWeaponFeeds"/> sees it.
    /// </summary>
    private void ObservePredictedFlashes(ClientEntityList list)
    {
        foreach (ClientEntity entity in list.All)
        {
            if (!entity.Predictable)
            {
                continue;
            }

            if (entity.IsViewModel)
            {
                ClientEntity? held = entity.ViewModelWeapon is { } weapon ? list.Get(weapon) : null;
                MuzzleFlashes.ObserveViewmodel(
                    entity.Index, entering: false, entity.MuzzleFlashParity, entity.ViewModelWeapon, entity.ViewModelOwner,
                    held?.Item?.DefinitionIndex, held?.Team ?? 0, PlaybackTick, held?.ChargedShot is true);
            }
            else if (entity.IsTfWeapon)
            {
                MuzzleFlashes.Observe(
                    entity.Index, entering: false, isWeapon: true, entity.MuzzleFlashParity, entity.Item?.DefinitionIndex,
                    entity.Team, PlaybackTick, entity.WeaponOwner, entity.ChargedShot);
            }
        }
    }

    /// <summary>The local player while he is a demoman, the one class the charge glow is stepped for.</summary>
    private ClientEntity? LocalDemoman => Entities?.Get(_playerSlot + 1) is { PlayerClass: LocalChargeGlow.Demoman } local ? local : null;

    /// <summary>The local player's charge-glow cool-down as this frame bound it (<see cref="LocalChargeGlow.Glow"/>); null for none.</summary>
    public float? ChargeGlow => LocalDemoman?.ChargeGlow?.Glow;

    /// <summary>
    /// The fog `CViewRender::RenderView` draws after the last <see cref="RunFrame"/>, on its `curtime` and the local player's
    /// `EyeAngles()` (<see cref="ClientEntityList.LocalEyeAngles"/>), in the engine's order: `DrawMonitors` (`viewrender.cpp:2074-2081`), then the 3D sky's view, which
    /// `AddViewToScene` draws at once (`:2101-2104`, `CSimpleRenderExecutor::AddView` `:924-929`) and whose `DrawInternal`
    /// runs `Enable3dSkyboxFog` (`:4894`), then `ViewDrawScene`'s `EnableWorldFog` (`:2119`, `:4708-4735`). Sets
    /// <see cref="MonitorsDrawn"/>, <see cref="SkyFog"/> and <see cref="WorldFog"/>; each `EnableWorldFog` writes the
    /// blend's normalisation back, so a frame not drawn writes nothing.
    /// </summary>
    /// <param name="gates">
    /// The freeze frame, which draws none of the three (`:2059-2067`); the monitors' test; the 3D sky's visibility, to which
    /// the host adds a local player and `m_skybox3d.area != 255` (`PreRender3dSkyboxWorld`, `:4843-4863`); and how many times
    /// the main view calls `EnableWorldFog` (<see cref="ViewGates.WorldFogCalls"/>), the last of which is published.
    /// A monitor's own view decides its own eye in a fog volume (`DrawOneMonitor`'s `ViewDrawScene`, `:3224`, through
    /// `DrawWorldAndEntities`' `GetVisibleFogVolume`, `:2668`), which the host does not model: every monitor draws through
    /// `EnableWorldFog` (finding 118).
    /// </param>
    public void RenderView(ViewGates gates)
    {
        _preRender = _fog.Drawable;
        Draw(gates);
    }

    /// <summary>
    /// A frame the viewer holds still, D279 (`docs/memory/a-paused-frame-is-frozen.md`, above Valve, which renders every frame):
    /// with the gates last rendered, nothing; with others, what this frame's <see cref="RenderView"/> would have drawn with
    /// them, from the fog state before that render and on a copy of it, so no blend normalisation, sky direction or fog
    /// colour is written back.
    /// </summary>
    public void RenderHeld(ViewGates gates)
    {
        if (gates == _rendered)
        {
            return;
        }

        // A frame run without a render has nothing written back yet: its state now is its state before a render.
        _preRender ??= _fog.Drawable;
        PlayerFog held = _fog;
        _fog = held.Copy();
        _fog.Drawable = _preRender.Value;
        Draw(gates);
        _fog = held;
    }

    /// <summary>
    /// The gates <see cref="RenderView"/> or <see cref="RenderHeld"/> last drew this frame with; null before the frame's first.
    /// </summary>
    private ViewGates? _rendered;

    /// <summary>The fog state before this frame's <see cref="RenderView"/>; null before it, as <see cref="RunFrame"/> leaves it.</summary>
    private (FogParams, (float, float, float), (float, float, float)?)? _preRender;

    /// <summary>The render <see cref="RenderView"/> and <see cref="RenderHeld"/> share.</summary>
    private void Draw(ViewGates gates)
    {
        _rendered = gates;
        if (gates.Frozen)
        {
            _monitorsDrawn = [];
            SkyFog = null;
            WorldFog = null;
            ClearFogColor = null;
            return;
        }

        bool hasLocal = TryLocal(out EntityState? local);
        // `GetFogColor`'s `pbp->EyeVectors` (`viewrender.cpp:1560`, `:1764`): `EyeAngles()`, in the world (B936).
        // `hasLocal` holds the entity at `_playerSlot + 1`, which is `LocalPlayer` wherever either is set.
        (float Pitch, float Yaw) eye = hasLocal && Entities!.Get(Entities.LocalPlayer) is { } player
            ? Entities.LocalEyeAngles(player)
            : default;
        _monitorsDrawn = gates.DrawMonitors ? DrawMonitors(hasLocal, CurTime, eye) : [];
        SkyFog = hasLocal && gates.Skybox3dVisible && local!.Skybox3dArea() != NoSkyArea
            ? _fog.Sky(local.SkyboxFogParams(), eye)
            : null;

        // `ViewDrawScene`'s clear to the fog colour (`:1417-1424`, `SetClearColorToFogColor` `:754-768`) reads the render
        // context's last fog colour before `DrawWorldAndEntities` (`:1434`) adds any view, so before every world fog call.
        ClearFogColor = _fog.FogColor;

        // Each call normalises the blend's direction again; the last is the main world pass's (ViewGates.WorldFogCallsFor).
        WorldFog = null;
        for (int call = 0; hasLocal && call < gates.WorldFogCalls; call++)
        {
            WorldFog = _fog.World(CurTime, eye);
        }
    }

    /// <summary>
    /// `GetZFar`'s fog half (`view.cpp:598-622`): the local player's `m_CurrentFog.farz` as `SetUpViews` read it at this frame's
    /// render start, when the engine takes it: `farz` above 0 (`:609-615`), and `r_farz` below 1, which is the presentation's.
    /// Null with no local player, with a player created this frame (zeroed) or with `farz` at or below 0: the engine then
    /// falls back to `r_mapextents · 1.73205080757f` or `r_farz`, both the presentation's (`TickFeeds.MainViewFarZ`).
    /// </summary>
    public float? FogFarZ { get; private set; }

    /// <summary>
    /// The colour `SetClearColorToFogColor` (`viewrender.cpp:754-768`) would clear the main view to this frame: the render
    /// context's fog colour after the monitors and the 3D sky, which is the previous frame's last when neither set one;
    /// null before any fog was drawn. Used only when `ViewDrawScene` clears to fog (no 3D sky drawn, the sky not visible,
    /// radial vis, `:1417-1424`), which the renderer decides; its HDR scale is the renderer's too. Null on a frozen frame,
    /// which draws no main view. The engine reads it back as <c>unsigned char ucFogColor[3]</c> (`:756-758`); the float to
    /// byte conversion `FogColor3fv` makes is not in the SDK, so it is left to the renderer (`WorldRenderer.RadialVisFogClear`,
    /// through its `FogConstants.StoredByte`), which decides the clear too (`WorldRenderer.ClearsMainViewToFog`).
    /// </summary>
    public (float Red, float Green, float Blue)? ClearFogColor { get; private set; }

    /// <summary>
    /// The local player's area bits as `OnDataChanged` hands them to `SetAreaState` (`c_baseplayer.cpp:1027-1029`, B1214). Null before he has any, and
    /// in a SourceTV demo, where the engine asks none (engine.dll <c>0x180117003</c> tests what <c>IsHLTV</c> returns).
    /// </summary>
    public AreaState? AreaState => IsHltv ? null : LocalAreas;

    /// <summary>
    /// What the engine was told of the map's occluders (B1229). By the local player's area bits whoever recorded: `CollectActiveOccluders`
    /// (engine.dll <c>0x18010b990</c>) reads them with no question of SourceTV.
    /// </summary>
    public OccluderState Occluders => new(LocalAreas, _occluders.Switched, _occluders.MaxOccludeeArea, _occluders.MinOccluderArea);

    private AreaState? LocalAreas => TryLocal(out EntityState? local) ? local!.AreaState() : null;

    private OccluderFeed _occluders = new();

    /// <summary>`m_skybox3d.area`'s "no 3D sky" (`viewrender.cpp:4859`, `playerlocaldata.cpp:243`).</summary>
    private const int NoSkyArea = 255;

    /// <summary>The local player, when the client has him and the table holds his state.</summary>
    private bool TryLocal(out EntityState? local)
    {
        local = null;
        return Entities?.Get(_playerSlot + 1) is not null && _table is not null && _table.TryGet(_playerSlot + 1, out local);
    }

    /// <summary>
    /// `DrawMonitors` before the main view (`viewrender.cpp:2074-2081`, `:3240-3293`): every active, non-dormant camera,
    /// newest-constructed first. A fogged camera draws through a restored copy of the player's fog (`:3183-3235`), and with
    /// no local player is not drawn at all; an unfogged one through `EnableWorldFog` on the player's own, whose blend
    /// normalisation stays, as the engine saves nothing then, or with no player through no fog (`:4713-4734`).
    /// </summary>
    private ScenePointCamera[] DrawMonitors(bool hasLocal, float curtime, (float Pitch, float Yaw) eye)
    {
        // "Early out if no cameras" (`:3248-3251`).
        if (_cameras.Constructed.Count == 0 || _table is not { } table || Entities is not { } list)
        {
            return [];
        }

        ScenePointCamera[] walked = PointCameraFeed.Walk(
            _cameras.Constructed,
            index => table.TryGet(index, out EntityState? camera) ? camera : null,
            index => list.Get(index) is { IsDormant: true });

        List<ScenePointCamera> drawn = new(walked.Length);
        foreach (ScenePointCamera camera in walked)
        {
            if (camera.Fog is null)
            {
                drawn.Add(camera with { DrawnFog = hasLocal ? _fog.World(curtime, eye) : null });
            }
            // The camera's own fields again, not `camera.Fog`: that carries the colour scaled to 0..1, and `GetFogColor`
            // blends the `color32` bytes `DrawOneMonitor` copied (`:3194-3205`, `:1548-1581`).
            else if (hasLocal && table.TryGet(camera.EntityIndex, out EntityState? state) && state.PointCameraFog() is { } own)
            {
                drawn.Add(camera with { DrawnFog = _fog.Monitor(own, curtime, eye) });
            }
        }

        return [.. drawn];
    }

    /// <summary>
    /// The local player's `m_hCtrl`, null for the invalid handle, and the `m_fog` of the controller it resolves to, null for
    /// none (`if ( m_Local.m_PlayerFog.m_hCtrl )`).
    /// </summary>
    private (int? Handle, FogParams? Controller) FogController(EntityState local)
    {
        int? handle = local.FogControllerHandle() is { } raw && raw != EntityState.NoHandle ? raw : null;
        FogParams? controller = _table!.Resolve(handle) is { } slot && _table.TryGet(slot, out EntityState? found)
            ? found.ControllerFog()
            : null;
        return (handle, controller);
    }

    /// <summary>
    /// A due event's `PostDataUpdate( DATA_UPDATE_CREATED )`, which `CL_FireEvents` runs as it fires: the player animation
    /// event here, everything else in the client's receiver (<see cref="ClientEntityList.TempEntities"/>).
    /// </summary>
    private void Fire(DecodedTempEntity effect, int tick)
    {
        if (Entities is null || _table is null || !_classNames.TryGetValue(effect.ClassId, out string? name))
        {
            return;
        }

        if (name == PlayerGestureFeed.EventClassName)
        {
            Entities.PlayerAnimEvent(effect, _table, CurTime, _conVars.GetBool(LoserState.AlwaysLoserConVar), ClientTick);
        }

        FiredTick = tick;
        EntityStateTable table = _table;
        effect = table.Weapons.Now(effect);
        ClientEntityList entities = Entities;
        Effects.Record(
            name,
            effect,
            tick,
            index => ClientReads.IsPlayer(table, index),
            index => ShotShooter.Of(table, index),
            Frame?.RecorderTeam,
            PlaybackTick,
            entities.Get,
            (x, y, z) => ((entities.PointContents?.Invoke(entities)?.Invoke(x, y, z) ?? 0) & ContentsWater) != 0,

            // A skip's long frame shows nothing, so it counts from the tick alone.
            (_reader.IsSkipping ? Math.Max(_drawnBefore, tick) : _drawnBefore, DrawnTick));
        Entities.TempEntities?.Receive(this, name, effect);
    }

    /// <summary><see cref="DrawnTick"/> of the frame before the one that runs.</summary>
    private double _drawnBefore;

    /// <summary>`CONTENTS_WATER` (`bspflags.h`).</summary>
    private const int ContentsWater = 0x20;

    /// <summary>How many temp entities this host has fired: the place of the one firing among them (B505).</summary>
    public int Fired => Effects.Offered;

    /// <summary>
    /// The playback tick the firing temp entity's fire time falls in (`ClientReads.FireTick` at its arrival), the stamp its
    /// record carries. Not <see cref="PlaybackTick"/>: a frame on a whole tick fires an event due inside the tick before it,
    /// so the frame would stamp it a tick late, and only on some frames.
    /// </summary>
    public int FiredTick { get; private set; }

    /// <summary>
    /// Every one-shot temp entity this host fired, by kind, each at the tick its fire time falls in and in fire order, with
    /// the decal, `EffectDispatch` and `ParticleEffectNames` tables as received (D283 group G): what each class's
    /// `PostDataUpdate` reads as it fires, kept whole so a seek back finds it.
    /// </summary>
    public EffectFeeds Effects { get; } = new();

    /// <summary>Every light style's pattern, from the `lightstyles` table as received, kept whole so a seek back finds it.</summary>
    public LightStyleFeed LightStyles { get; } = new();

    /// <summary>Every rope's `SetForce` impulse, as `C_RopeKeyframe::ReceiveMessage` takes it (B478).</summary>
    public RopeImpulseFeed RopeImpulses { get; } = new();

    /// <summary>Every weapon and viewmodel muzzle flash, from the parity counters as received (B415).</summary>
    public MuzzleFlashFeed MuzzleFlashes { get; } = new();

    /// <summary>Every medigun beam, from the medigun's state as received (B396).</summary>
    public HealBeamFeed HealBeams { get; } = new();

    /// <summary>When each entity was dormant or deleted, as the packets said (B478), kept whole so a seek back finds it.</summary>
    public EntityDormancy Dormancy { get; } = new();

    /// <summary>
    /// A received entity's medigun beam and muzzle flash counters, read from the table as the packet left it; for one the
    /// local player predicts, <paramref name="predicted"/>, only its entry's.
    /// </summary>
    internal static void ObserveWeaponFeeds(
        DecodedEntity entity,
        EntityStateTable entities,
        HashSet<int> combatWeapons,
        int tick,
        HealBeamFeed healBeams,
        MuzzleFlashFeed muzzleFlashes,
        bool predicted = false)
    {
        // A predicted entity's parity is not the packet's until his prediction has run over it (`ObservePredictedFlashes`).
        bool flashes = !predicted || entity.UpdateType == EntityUpdateType.Enter;
        if (entity.UpdateType is EntityUpdateType.Leave or EntityUpdateType.Delete)
        {
            healBeams.Leave(entity.EntityIndex, tick);
        }

        if (combatWeapons.Contains(entity.ClassId) &&
            entities.TryGet(entity.EntityIndex, out EntityState? weaponState))
        {
            // Every medigun item is the one server class, the Kritzkrieg and Quick-Fix included.
            if (entity.UpdateType is not (EntityUpdateType.Leave or EntityUpdateType.Delete) &&
                string.Equals(weaponState.ClassName, HealBeamFeed.MedigunClassName, StringComparison.Ordinal))
            {
                healBeams.Observe(
                    entity.EntityIndex,
                    entity.UpdateType == EntityUpdateType.Enter,
                    EntityState.Slot(weaponState.Integer(HealBeamFeed.TargetKey)),
                    weaponState.Integer(HealBeamFeed.ChargeReleaseKey) is 1,
                    weaponState.Integer("DT_BaseEntity.m_iTeamNum") ?? 0,
                    tick,
                    weaponState.ItemDefinitionIndex(),
                    weaponState.Owner(),
                    weaponState.Integer(HealBeamFeed.HealingKey) is { } healingBit ? healingBit != 0 : null);
            }

            muzzleFlashes.Observe(
                entity.EntityIndex,
                entity.UpdateType == EntityUpdateType.Enter,
                isWeapon: flashes,
                weaponState.Integer(MuzzleFlashFeed.ParityKey),
                weaponState.ItemDefinitionIndex(),
                weaponState.Integer("DT_BaseEntity.m_iTeamNum") ?? 0,
                tick,
                weaponState.Owner());
        }

        // **The first-person flash travels in the VIEWMODEL's own counter** (B415), which the server bumps beside the
        // weapon's and sends only to the owner.
        if (flashes && entities.TryGet(entity.EntityIndex, out EntityState? viewmodelState) &&
            viewmodelState.ViewmodelMuzzleFlashParity() is { } viewmodelParity)
        {
            int? flashing = viewmodelState.ViewmodelWeapon();
            EntityState? held = flashing is { } w && entities.TryGet(w, out EntityState? found) ? found : null;

            muzzleFlashes.ObserveViewmodel(
                entity.EntityIndex,
                entity.UpdateType == EntityUpdateType.Enter,
                viewmodelParity,
                flashing,
                viewmodelState.ViewmodelOwner(),
                held?.ItemDefinitionIndex(),
                held?.Integer("DT_BaseEntity.m_iTeamNum") ?? 0,
                tick);
        }
    }

    /// <summary>The `EffectDispatch` string table's name at an index, as `CEffectData::m_iEffectName` is looked up; null for none.</summary>
    /// <param name="index">The index.</param>
    /// <returns>The effect's name.</returns>
    public string? EffectName(int index) => Effects.Dispatches.Names.Name(index);

    /// <summary>`modelinfo->GetModel( index )`'s name, as a temp entity's model index is looked up; null for none.</summary>
    /// <param name="index">The index.</param>
    /// <returns>The model's path.</returns>
    public string? ModelName(int index) => _precache.Path(index);

    /// <summary>Any entity's `GetOwnerEntity()`; null for none.</summary>
    /// <param name="entity">The entity's index.</param>
    /// <returns>Its owner's index.</returns>
    public int? OwnerEntityOf(int entity) =>
        _table is { } table && table.TryGet(entity, out EntityState? state)
            ? table.Resolve(state.Integer(TfWeaponModels.OwnerEntityProperty))
            : null;

    /// <summary>
    /// A copy of the host at the end of a frame, which playing on leaves untouched (D283 step 4; above Valve, whose seek
    /// back reloads the file). It shares the commands, the schema and the caller's callbacks, and copies the rest.
    /// </summary>
    /// <returns>The copy, to resume with <see cref="FromCheckpoint"/>; never played itself.</returns>
    /// <remarks>
    /// Freezes this host's property bags first, so the copy, the next one and every resume share what no write touches
    /// between them (D217 step 4). Lost in the move to the host (<c>f48af040d</c>) until D292: every snapshot of a full
    /// match copied all 689 bags.
    ///
    /// **Only what changed since this host's last whole one is in it** (B1064, <see cref="StateCopy.Since"/>): the physics are 5 MB on `cppl_gavle`,
    /// two of them the cores of what never moves, and were in every snapshot. So a snapshot is not to be read past its own fields, but resumed or hashed.
    /// </remarks>
    public DemoHost Checkpoint()
    {
        CheckpointIsWhole = _whole is null;
        DemoHost copy = StateCopy.Since(this, Shared(), ref _whole, out StateCopy.Changes? changes);
        copy._changes = changes;
        return copy;
    }

    /// <summary>Whether the last <see cref="Checkpoint"/> was a whole one, which later ones are taken against.</summary>
    [field: StateCopy.NotCopied]
    internal bool CheckpointIsWhole { get; private set; }

    /// <summary>This host's last whole checkpoint, by what it copied; null before one, and when the next is to be.</summary>
    [StateCopy.NotCopied]
    private StateCopy.Whole? _whole;

    /// <summary>What a checkpoint has of its own in place of the whole one's; null for a whole one, and for a host that plays.</summary>
    [StateCopy.NotCopied]
    private StateCopy.Changes? _changes;

    /// <summary>What a checkpoint has for something its objects name (<see cref="StateCopy.Changes.Now"/>); for a host that plays, that.</summary>
    internal object? InPlace(object? named) => _changes is { } changes ? changes.Now(named) : named;

    /// <summary>What this checkpoint keeps that nothing counted before it does (<see cref="StateCopy.Footprint"/>).</summary>
    internal long Footprint(HashSet<object> seen, Dictionary<Type, long>? byType = null)
    {
        HashSet<object> share = Shared();
        long bytes = StateCopy.Footprint(this, share, seen, byType);
        foreach (object own in _changes?.Instead.Values ?? Enumerable.Empty<object>())
        {
            bytes += StateCopy.Footprint(own, share, seen, byType);
        }

        return bytes;
    }

    /// <summary>A host resumed from a checkpoint, which stays untouched for the next resume.</summary>
    /// <param name="checkpoint">The checkpoint.</param>
    /// <returns>The host, ready for the frame after the checkpoint's.</returns>
    public static DemoHost FromCheckpoint(DemoHost checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        return StateCopy.Resume(checkpoint, checkpoint.Shared(), checkpoint._changes);
    }

    /// <summary>A hash of everything a copy copies: two hosts in the same state agree (<see cref="StateCopy.Digest"/>).</summary>
    /// <returns>The hash, as hex.</returns>
    internal string Digest() => StateCopy.Digest(this, Shared(), bagValues: true, _changes);

    /// <inheritdoc/>
    public void Dispose()
    {
        _whole = null;
        _reader.Dispose();
    }

    /// <summary>What a copy shares: the schema's graph once read, the commands, the callbacks' owners, and the view's inputs.</summary>
    /// <remarks>
    /// Shared across threads too: a walk's snapshot restored by the playback shares these with the walk's own host, so
    /// nothing a frame runs may write them (held by <c>Shared_AfterPlayingAPovDemo_IsUnchanged</c>).
    /// </remarks>
    internal HashSet<object> Shared()
    {
        HashSet<object> shared = new(_shared, ReferenceEqualityComparer.Instance) { _shared, _reader.Source, _entities };
        if (_view is not null)
        {
            shared.UnionWith(_view.Inputs);
        }

        return shared;
    }

    /// <summary>
    /// `GetInterpolationAmount`'s branch for a demo not recorded locally (`c_baseentity.cpp:5916-5938`):
    /// <c>TICKS_TO_TIME( TIME_TO_TICKS( GetClientInterpAmount() ) + 1 )</c>, `TIME_TO_TICKS` rounding to nearest
    /// (`shareddefs.h:17`); the other branches are the entity's (<see cref="ClientEntityList.InterpolationOf"/>). Not ported:
    /// `AdjustInterpolationAmount`'s NPC minimum (`:5880-5912`).
    /// </summary>
    private float InterpolationAmountNow()
    {
        float amount = (float)_client.Amount(_conVars);
        return IntervalPerTick * ((int)(0.5f + (amount / IntervalPerTick)) + 1);
    }

    /// <summary>`engine->GetLastTimeStamp()` (interpolated; see the remarks).</summary>
    private float LastTimeStamp => ServerTick * IntervalPerTick;

    /// <summary>`cl.m_bPaused` as a message sets it, on the host and the list that reads `engine->IsPaused()` (B949).</summary>
    /// <param name="paused">The new value.</param>
    private void SetPaused(bool paused)
    {
        _paused = paused;
        if (Entities is { } list)
        {
            list.EnginePaused = paused;
        }
    }

    /// <summary>`_Host_RunFrame_Client` as far as `CL_ReadPackets` and `ProcessPlayback`.</summary>
    private void RunFrameClient()
    {
        // `CL_ReadPackets` (`0x18008e4f0`) advances the client tick only `if ( !cl.IsPaused() )`, before it reads (B949).
        if (!_paused)
        {
            ClientTick++;

            // Then publishes it as `tickcount` (`0x180470a68` in the imported build), still inside the unpaused branch.
            TickCount = ClientTick;
        }

        // A removal in a packet stamps its medigun's sound acts with the tick being read.
        if (Entities is { } stamped)
        {
            stamped.FrameTick = PlaybackTick;
        }

        while (_reader.ReadPacket(HostTickCount, _fullyConnected, Process) is { } packet)
        {
            Process(packet);
        }
    }

    /// <summary>`svc_FixAngle`'s handler: a component above 180 comes down by 360 (engine.dll `0x1801f9360`).</summary>
    private static float Wrap180(float angle) => angle > 180f ? angle - 360f : angle;

    /// <summary>Writes `cl.viewangles` where it lives: the entity list once there is one, the host before.</summary>
    private void SetViewAngles((float Pitch, float Yaw, float Roll) angles)
    {
        if (Entities is { } list)
        {
            list.SetEngineViewAngles(angles);
        }
        else
        {
            _viewAngles = angles;
        }
    }

    /// <summary>
    /// Where the recorder's view was a quarter second before his soundscape changed: the room its loops began in, which a seek past that
    /// moment starts them under (B1051). Null for his first soundscape, which begins before any room is measured.
    /// </summary>
    public (float X, float Y, float Z)? SoundscapeFrom { get; private set; }

    private (int Index, int Entity)? _soundscapeRead;

    /// <summary>The recorded view of each packet of the last quarter second, and the one before.</summary>
    private readonly Queue<(int Tick, (float X, float Y, float Z) Origin)> _viewsRead = new();

    /// <summary>Keeps <see cref="SoundscapeFrom"/> as each packet is read, for a skip reads many between two frames.</summary>
    private void NoteSoundscape(DemoCommand command)
    {
        if (command.Type != DemoCommandType.Packet || command.View is not { } view)
        {
            return;
        }

        if (TryLocal(out EntityState? local) && local!.SoundscapeIndex() is { } index and >= 0 && local.SoundscapeEntity() is { } entity and > 0 &&
            _soundscapeRead != (index, entity))
        {
            // Nothing is measured before the first one: it is what asks for the measured room (`dsp_room 1`).
            SoundscapeFrom = _soundscapeRead is null ? null : _viewsRead.Peek().Origin;
            _soundscapeRead = (index, entity);
        }

        _viewsRead.Enqueue((command.Tick, (view.OriginX, view.OriginY, view.OriginZ)));

        // Kept to the one that is old enough for the next packet and what came after it.
        while (_viewsRead.Count > 1 && _viewsRead.ElementAt(1).Tick <= command.Tick + 1 - (WalkLag / IntervalPerTick))
        {
            _viewsRead.Dequeue();
        }
    }

    /// <summary>
    /// How long TF2 takes to notice another room (<c>RoomWalk</c>): a walk of seven frames begun after he is there, and no change within a
    /// quarter second of the last. So the room he spawns in is not yet the current one as its soundscape begins.
    /// </summary>
    private const float WalkLag = 0.25f;

    /// <summary>The room effect's ConVars as the recording has set them so far (B1020).</summary>
    public RecordedRoomConVars RoomConVars { get; private set; }

    /// <summary>
    /// The limits among them set after the demo's opening, and where the recorder's view was as the last was: in that room they stand over the room's own, and a
    /// change of room sets its own over them. Null where there are none.
    /// </summary>
    /// <remarks>ponytail: one place for them all, and coming back to that room counts as never having left. Few demos set one again after their opening.</remarks>
    public (RecordedRoomConVars Values, (float X, float Y, float Z) From)? RoomSet { get; private set; }

    /// <summary>What the server sets, heard by every reader. One instance between two sets, which a reader asking every frame relies on (B848).</summary>
    private void SetConVars(SetConVarMessage conVars, DemoCommand command)
    {
        _conVars.Apply(conVars);
        ConVars = _conVars.Snapshot();
        HudHeard.Add(ReadAt(command), ConVars);

        if (conVars.Variables.Any(static one => string.Equals(one.Key, CheatsConVar, StringComparison.Ordinal)))
        {
            CheatsSetAt = _reads;
        }

        // The list reads the same instance (prediction keys its movement convars on it), handed over as read.
        if (Entities is { } reading)
        {
            reading.ConVars = ConVars;
        }
    }

    /// <summary>One command: `dem_datatables` builds the schema; any other is its messages, in order.</summary>
    private void Process(DemoCommand command)
    {
        if (command.Type == DemoCommandType.Packet)
        {
            _table?.NotePacket(command.Tick);
        }

        if (command.Type == DemoCommandType.DataTables)
        {
            ReadDataTables(command);
            return;
        }

        if (command.Type == DemoCommandType.ConsoleCmd)
        {
            RoomConVars = RoomConVars.After(command.Payload.Span);

            // A limit set once he is there to see: those of the demo's opening are set before any packet, and the first room measured sets its own over them.
            if (default(RecordedRoomConVars).After(command.Payload.Span).HasLimit && _viewsRead.Count > 0)
            {
                RoomSet = ((RoomSet?.Values ?? default).After(command.Payload.Span), _viewsRead.Peek().Origin);
            }

            return;
        }

        // Every `ReadPacket` that returns a command (`LocalVisionHistory.NoteRead`): its ordinal is each event's `Read`.
        if (command.Type is DemoCommandType.Signon or DemoCommandType.Packet)
        {
            _reads++;
        }

        // Prediction's inputs (`CDemoPlayer::ReadPacket`, `0x180072ee0`): the usercmd into the client's ring, the packet's
        // acknowledgement before its messages. With no table nothing is FULL yet.
        int readAt = ReadAt(command);
        if (command.Type == DemoCommandType.UserCmd && command.Prologue.Length >= sizeof(int))
        {
            Input.ReadUserCmd(RecordedUserCommand.From(command with { Tick = readAt }));
            return;
        }

        // `CClientState::PacketStart` (engine.dll `0x1801f9070`): `command_ack` is the packet's acknowledgement.
        int updatesBefore = _entityUpdates;
        if (command.Type == DemoCommandType.Packet && RecordedUserCommand.Acknowledged(command.Prologue.Span) is { } acknowledged)
        {
            _commandAck = acknowledged;
        }

        if (command.Type == DemoCommandType.StringTables)
        {
            _decoder?.TablesReplaced();
            _table?.TablesReplaced();
        }

        foreach (INetMessage message in DemoStringTables.MessagesOf(command, _state) ?? [])
        {
            Process(message, command);
        }

        NoteSoundscape(command);

        // `CClientState::PacketEnd` (`0x1801f9010`): only a packet that carried the entity update moves `last_command_ack`
        // to it, which prediction reads, and hands prediction the acknowledgement with the local player's state as the
        // packet left it (B862). So a delta's own `CL_PreprocessEntities` pass still reads the previous one.
        if (_entityUpdates == updatesBefore || _commandAck is not { } commandAck)
        {
            return;
        }

        Input.ReadPacket(readAt, commandAck);
        if (Entities is { } list && list.Get(list.LocalPlayer) is { } local && _table!.TryGet(list.LocalPlayer, out EntityState? state))
        {
            list.PostNetworkDataReceived(
                commandAck,
                (local.NetworkOrigin[0], local.NetworkOrigin[1], local.NetworkOrigin[2]),
                state.LocalVelocity() ?? default,
                local.TickBase,
                _table.Resolve(state.ObserverTargetHandle()) is not null);
        }
    }

    private void Process(INetMessage message, DemoCommand command)
    {
        if (_decoder is null)
        {
            // The engine's string table keeps the baseline bytes until an entity is created; here the decoder that keeps
            // them waits for `dem_datatables`, so a baseline read first is routed when it arrives.
            if (message is CreateStringTableMessage or UpdateStringTableMessage)
            {
                _earlyBaselines.Add(message);
            }
        }
        else if (BaselineBuilder.Route(message, _state, _decoder))
        {
            return;
        }

        Hear(message, command);

        switch (message)
        {
            case ServerInfoMessage info:
                // `CClientState::ProcessServerInfo` (`0x1801f9720`) clears the client state first (`0x1800a1be0`,
                // *decompiled*): `cl.viewangles`, `command_ack` and `last_command_ack` with it, so this packet's own
                // `PacketEnd` reads 0 rather than what its `PacketStart` set. Its first call, `0x180067060`, also writes 0 to
                // `m_bPaused` (+0x1bc; B949). Then the player slot, and the view entity from it until `svc_SetView`.
                SetViewAngles(default);
                _commandAck = 0;
                SetPaused(false);
                if (Entities is { } cleared)
                {
                    cleared.LastCommandAck = 0;
                }

                _playerSlot = info.PlayerSlot;
                _isSourceTv = info.IsSourceTv;
                LocalPlayer = info.PlayerSlot + 1;
                LevelName = info.Map;
                ServerName = info.ServerName;
                _tally.Clear();

                // A new level: his entity is another, and `CViewEffects::LevelInit` ends the shakes (`view_effects.cpp:192-196`).
                _eyes = new RecorderEyes();
                Shake = default;
                _viewEntity = info.PlayerSlot + 1;
                _maxClients = info.MaxPlayers;
                if (Entities is not null)
                {
                    Entities.LocalPlayer = _playerSlot + 1;
                    Entities.ViewEntity = _viewEntity;
                    Entities.MaxClients = _maxClients;
                }

                if (!AcceptsTickInterval(info.IntervalPerTick))
                {
                    break;
                }

                IntervalPerTick = info.IntervalPerTick;
                if (_table is not null)
                {
                    _table.Clock.IntervalPerTick = IntervalPerTick;
                }

                // Prediction reads `gpGlobals->interval_per_tick`, so the pass before the next delta must see it too.
                if (Entities is not null)
                {
                    Entities.IntervalPerTick = IntervalPerTick;
                }

                // `CBaseClientState::ProcessServerInfo` (`0x18006ad70`, *decompiled*) sets `sv_skyname` to the message's sky, past its
                // checks; a `net_SetConVar` after it has the last word (B1066). A player's recording of his own game sends no other.
                SetConVars(new SetConVarMessage([new("sv_skyname", info.Skybox)]), command);

                return;

            case FixAngleMessage { IsRelative: false } fix:
                // The handler (engine.dll `0x1801f9360`) brings each component above 180 down by 360 before it writes
                // `cl.viewangles`; the wire's are 0 to 360.
                SetViewAngles((Wrap180(fix.Pitch), Wrap180(fix.Yaw), Wrap180(fix.Roll)));
                break;

            case SetViewMessage view:
                _viewEntity = view.EntityIndex;
                if (Entities is not null)
                {
                    Entities.ViewEntity = _viewEntity;
                }

                break;

            case NetTickMessage netTick:
                SetServerTick(netTick.Tick);

                // `CClientState::ProcessTick` writes `tickcount = net_Tick` before the packet's entities (finding 54).
                TickCount = netTick.Tick;
                break;

            case SetPauseMessage pause:
                // `ProcessSetPause` sets `m_bPaused` as the message is read, so a player updated later in the same packet
                // reads it in `PostDataUpdate` (B949).
                SetPaused(pause.Paused);
                break;

            case SetConVarMessage conVars:
                // `CBaseClientState::ProcessSetConVar` sets each value as the message is read.
                SetConVars(conVars, command);
                break;

            // `CHudControlPointIcons::FireGameEvent` as the event is read: the local player's touches only (:874-891).
            case GameEventMessage { Name: { } eventName } heard
                when ClientReads.TouchOf(eventName, heard.Values) is { } touch && touch.Player == _playerSlot + 1:
                TouchedPoint = touch.Area;
                break;

            // `CHudControlPointIcons::Reset` (:753) at `CHud::ResetHUD`.
            case UserMessage { Name: ClientReads.ResetHudMessage }:
                TouchedPoint = -1;
                break;

            // `__MsgFunc_Shake` (`view_effects.cpp:147-157`, B1106), at the packet's curtime.
            case UserMessage shook when ClientReads.ShakeOf(shook) is { } shake:
                _eyes.Shakes.Shake(shake.Command, shake.Amplitude, shake.Frequency, shake.Duration, LastTimeStamp);
                break;

            // `__MsgFunc_VGUIMenu` for `specgui` (B516).
            case UserMessage menu when ClientReads.SpectatorGuiShow(menu) is { } show:
                SpectatorGuiShown = show;
                break;

            // `CL_QueueEvent` for each, on the whole tick: the client is in simulation while it reads packets.
            case TempEntitiesMessage effects when effects.BodyBits > 0 && _decoder is not null:
                QueueEvents(effects);
                break;

            // `ProcessBSPDecal` shoots it as it is read, not as an event (B1263).
            case BspDecalMessage placed:
                Effects.Decals.Record(placed, _precache.Path(placed.ModelIndex), PlaybackTick, Effects.Offered);
                break;

            // The model each `m_nModelIndex` names, in both tables (`ModelPrecache.Path`).
            case CreateStringTableMessage { Name: ModelPrecache.TableName } models:
                _precache.Replace(models.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == ModelPrecache.TableName:
                _precache.Apply(update.Entries);
                break;

            case CreateStringTableMessage { Name: ModelPrecache.DynamicTableName } dynamic:
                _precache.ReplaceDynamic(dynamic.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == ModelPrecache.DynamicTableName:
                _precache.ApplyDynamic(update.Entries);
                break;

            // The scene each `m_nSceneStringIndex` names (`C_SceneEntity::GetSceneFileName`, `c_sceneentity.cpp:78-81`).
            case CreateStringTableMessage { Name: ScenePrecache.TableName } scenes:
                _scenes.Replace(scenes.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == ScenePrecache.TableName:
                _scenes.Apply(update.Entries);
                break;

            // The names `m_iTeamIcons` and `m_iTeamOverlays` index (B709): `GetMaterialNameFromIndex`, `g_pStringTableMaterials`.
            case CreateStringTableMessage { Name: SceneObjectives.MaterialsTable } materials:
                _materials.Replace(materials.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == SceneObjectives.MaterialsTable:
                _materials.Apply(update.Entries);
                break;

            // The names `CTEEffectDispatch`'s `m_iEffectName` indexes (`GetEffectNameFromIndex`).
            case CreateStringTableMessage { Name: EffectDispatchFeed.TableName } effectNames:
                Effects.Dispatches.Names.Replace(effectNames.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == EffectDispatchFeed.TableName:
                Effects.Dispatches.Names.Apply(update.Entries);
                break;

            // The particle systems a `"ParticleEffect"` dispatch's `m_nHitBox` names (`GetParticleSystemNameFromIndex`).
            case CreateStringTableMessage { Name: EffectDispatchFeed.ParticleTableName } particleNames:
                Effects.Dispatches.ParticleNames.Replace(particleNames.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == EffectDispatchFeed.ParticleTableName:
                Effects.Dispatches.ParticleNames.Apply(update.Entries);
                break;

            // The decal names a decal temp entity's `m_nIndex` points into.
            case CreateStringTableMessage { Name: DecalFeed.TableName } decalNames:
                Effects.Decals.Names.Replace(decalNames.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == DecalFeed.TableName:
                Effects.Decals.Names.Apply(update.Entries);
                break;

            // The light style patterns, which animate the world's switchable and flickering lights.
            case CreateStringTableMessage { Name: LightStyleFeed.TableName } styles:
                LightStyles.Replace(styles.Entries);
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == LightStyleFeed.TableName:
                // A signon packet's tick is not a playback tick, so what arrives there holds from the start.
                LightStyles.Apply(update.Entries, command.Type == DemoCommandType.Signon ? null : command.Tick);
                break;

            // **A rope's impulse** (`C_RopeKeyframe::ReceiveMessage`, `c_rope.cpp:2082-2095`, B478): dispatched to the entity
            // at that index, and taken only when the class id is the rope's own.
            case EntityMessage entityMessage when _table is not null && _table.TryGet(entityMessage.EntityIndex, out EntityState? addressed):
                RopeImpulses.Record(entityMessage, addressed.ClassName, addressed.ClassId, command.Tick);
                break;

            default:
                break;
        }

        if (_table is null || _decoder is null || _packets is null)
        {
            return;
        }

        _table.NoteClock(message, command.Type, command.Tick);

        // `CClientState::ProcessPacketEntities` (engine.dll x64 `0x18006ac80`) sets sign-on state 6 on the first full
        // update, whatever it lists.
        _fullyConnected |= message is PacketEntitiesMessage { IsDelta: false };

        if (message is not PacketEntitiesMessage { LengthBits: > 0 } snapshot || _table.Drops(snapshot))
        {
            return;
        }

        IReadOnlyList<DecodedEntity> wire = _decoder.DecodePlayed(snapshot);

        // A full packet destroys every client object first, and with each its provision (`CEconEntity::UpdateOnRemove`,
        // `econ_entity.cpp:274-280`).
        if (!snapshot.IsDelta)
        {
            Props!.Weapons.ReleasedAll();
        }

        List<DecodedEntity> applied = _table.ApplySnapshot(wire, _decoder.RemovedEntities, snapshot.IsDelta).ToList();
        foreach (DecodedEntity released in applied)
        {
            if (released.UpdateType == EntityUpdateType.Delete
                || (_table.TryGet(released.EntityIndex, out EntityState? remade) && remade.JustCreated))
            {
                Props!.Weapons.Released(released.EntityIndex);
            }
        }

        // `cl_predict` as this packet reads it, and before a delta's entities `CL_PreprocessEntities` (engine.dll
        // `0x1800881c0`, from `ProcessPacketEntities`, `0x1801f9620`), which shuts prediction down where it is off (B862).
        if (Entities is { } predicting)
        {
            predicting.ClientPredicts = _conVars.GetBool(ClientPredictConVar);
            predicting.ConVars = ConVars;
            if (snapshot.IsDelta)
            {
                // First `CL_RunPrediction` where `NET_IsMultiplayer() || lastoutgoingcommand == command_ack`: the flag holds
                // while a client plays a demo (read live during `playdemo`, 2026-12-15), so every delta not read by a skip.
                // Then `PreEntityPacketReceived` (`0x1800881dd`, `0x1800881ff`).
                if (!_reader.IsSkipping)
                {
                    Predict(predicting);
                }

                predicting.PreEntityPacketReceived(_commandAck);
            }
            else
            {
                predicting.OnReceivedUncompressedPacket();
            }
        }

        // A packet is read on the server's clock: `CClientState::ProcessTick` (engine.dll x64 `0x1801fb8c0`) sets
        // `gpGlobals->curtime` to `net_Tick · interval` before the packet's entities are read, so a latch's fallback
        // changetime and its prune are the server tick's, not the client tick's.
        // The packet's vision inputs first, as the decode leaves them, then each weapon's `PostDataUpdate` reads them.
        ProvisionReceived(applied);
        _packets.Apply(applied, _table, new ClientFrameClock(LastTimeStamp, _interpolation, LastTimeStamp), WeaponModel, Flames);
        _entityUpdates++;
        ValidateModels(applied);
        // On the client's stamp axis (`StampAt`).
        NoteReceived(applied, StampAt(command));

        // Each corpse its packet creates, built at the frame's data-change events (`RunFrame`, D283 group F), at the tick of
        // the frame that reads it, `ReadAt`: a signon command is read before any frame.
        Corpses.Observe(applied, _table, ReadAt(command));

        // The HUD's entities change as they are received: `RecvProxy_CappingTeam` calls `SetCappingTeam`, which stamps
        // `gpGlobals->curtime` and fires `controlpoint_updatecapping` to the icons (`c_team_objectiveresource.cpp:36-40`,
        // `:324-343`; `hud_controlpointicons.cpp:845-865`). So the frame state is read per packet. The stamp is
        // `gpGlobals->curtime` during the entity read, which `CClientState::ProcessTick` (`0x1801fb8c0`) has set to the
        // packet's `net_Tick`: `LastTimeStamp`, on the server's clock `HudState.CurTime` carries (`DemoHost.CurTime`).
        // The frame's own tick stays the tick the packet is read at (group G step 3, `ReadAt`).
        int read = StampAt(command);
        float stamp = LastTimeStamp;
        EntityStateTable table = _table;
        ClientEntityList? received = Entities;
        Frame = ClientReads.ReadFrame(
            read, table, Frame, ClientReads.LocalTeam(table, _playerSlot),
            index => received?.Get(index) is { IsDormant: true }, index => _precache.Path(ModelPrecache.Unpack(index, _state.NetworkProtocol)),
            _materials, stamp, _tally, AccountOf(LocalPlayer ?? 0), _roster);

        // `C_TeamTrainWatcher::OnDataChanged`'s client-side events, as received, on the same clock as the cap pulse.
        _escort.Note(table, stamp);

        // The entity feeds, observed per received entity and sampled per packet.
        foreach (DecodedEntity entity in applied)
        {
            EntityState? state = table.TryGet(entity.EntityIndex, out EntityState? found) ? found : null;
            Tonemap.Observe(entity.EntityIndex, state, entity.UpdateType);
            ColorCorrection.Observe(entity.EntityIndex, state, entity.UpdateType);
            ShadowControl.Observe(state, entity.UpdateType);
            Suns.Observe(entity.EntityIndex, state, entity.UpdateType);

            // A deletion, or a slot entered under a new serial, ends the old entity and the effects it owns.
            if (Dormancy.Observe(entity.EntityIndex, entity.UpdateType, command.Tick, entity.SerialNumber))
            {
                Effects.Dispatches.StopEmission(entity.EntityIndex, command.Tick);
            }

            ObserveWeaponFeeds(
                entity, table, Props!.CombatWeapons, command.Tick, HealBeams, MuzzleFlashes, Entities?.Get(entity.EntityIndex)?.Predictable is true);
        }

        Tonemap.Sample(read);
        ShadowControl.Sample(read);
        Suns.Sample(read, index => _precache.Path(ModelPrecache.Unpack(index, _state.NetworkProtocol)));
        PointCameras.Sample(
            read,
            index => table.TryGet(index, out EntityState? camera) ? camera : null,
            index => received?.Get(index) is { IsDormant: true });
    }

    /// <summary>
    /// What a packet's entities leave for the frame: each camera's construction or deletion (<see cref="PointCameraFeed"/>),
    /// and the local player's `m_skybox3d.fog.dirPrimary` where the packet wrote it, by the property on the wire or by an
    /// enter's baseline (<see cref="PlayerFog.SkyReceived"/>; `viewrender.cpp:1766-1768`'s write-back lasts only until then),
    /// whether or not the frame draws the sky.
    /// </summary>
    private void NoteReceived(List<DecodedEntity> applied, int tick)
    {
        // `gpGlobals->curtime` for the client's stamps: the client's clock (B880 review 14).
        double seconds = _table!.Clock.CurTickAt(tick) * (double)IntervalPerTick;

        foreach (DecodedEntity entity in applied)
        {
            bool held = _table.TryGet(entity.EntityIndex, out EntityState? observed);
            _cameras.Observe(entity.EntityIndex, held ? observed?.ClassName ?? string.Empty : string.Empty, entity.UpdateType);

            if (held && entity.UpdateType is EntityUpdateType.Enter or EntityUpdateType.Delta)
            {
                _occluders.Observe(entity.EntityIndex, observed!, entity.UpdateType == EntityUpdateType.Enter);
            }

            if (held && entity.UpdateType != EntityUpdateType.Delete && Entities?.Get(entity.EntityIndex) is { } stamped)
            {
                Stamp(stamped, observed!, entity, tick, seconds);
                if (stamped.IsPlayer)
                {
                    StampPlayer(stamped, observed!, entity.UpdateType == EntityUpdateType.Leave, tick);
                }
            }

            if (!held || entity.EntityIndex != _playerSlot + 1 || entity.UpdateType == EntityUpdateType.Delete)
            {
                continue;
            }

            bool written = entity.UpdateType == EntityUpdateType.Enter;
            foreach (DecodedProperty property in entity.Properties)
            {
                written |= property.Definition.Property.Name == SkyDirectionProperty && property.Definition.OwnerTable == "DT_Local";
            }

            if (written)
            {
                _fog.SkyReceived(observed!.SkyboxFogParams().DirPrimary);
            }
        }
    }

    /// <summary>An entity's client stamps at a data update (<see cref="ClientStamps"/>).</summary>
    private static void Stamp(ClientEntity entity, EntityState state, DecodedEntity update, int tick, double seconds)
    {
        (entity.ChamberStartedSeconds, entity.ChamberWasSettled) =
            ClientStamps.Chamber(state, entity.ChamberStartedSeconds, entity.ChamberWasSettled, seconds);
        entity.SpriteScaleRamp = ClientStamps.Ramp(entity.SpriteScaleRamp, state.SpriteScale(), seconds);
        entity.SpriteBrightnessRamp = ClientStamps.Ramp(entity.SpriteBrightnessRamp, state.SpriteBrightness(), seconds);

        if (state.ItemDefinitionIndex() is not null)
        {
            entity.ItemReceived = tick;
        }

        // A PVS re-entry decodes the baseline and then the delta, so it receives `m_fEffects` whether or not the delta names it.
        if (state.JustCreated || update.UpdateType == EntityUpdateType.Enter || ClientStamps.CarriesEffects(update))
        {
            entity.EffectsReceived = tick;
        }
    }

    /// <summary>
    /// What a player's client keeps from an update he received (D283 group G): for the local
    /// player, the screen overlay (`tf_player_shared.cpp:7295-7306`, `:6884`; <see cref="ScreenOverlay"/>), and
    /// `OnDataChanged`'s overhead icons, or `SetDormant`'s on a PVS exit (B765).
    /// </summary>
    private void StampPlayer(ClientEntity player, EntityState state, bool left, int tick)
    {
        PlayerConditions conditions = state.Conditions();

        player.OverheadInputs = ClientReads.HostOverheadInputs(state, _table!, _playerSlot, ConVars, Entities?.ClientConVars);
        player.Overhead ??= new OverheadEffects();
        if (left)
        {
            player.Overhead.Dormant(player.OverheadInputs, tick);
        }
        else
        {
            player.Overhead.DataChanged(player.OverheadInputs, tick);
        }

        if (state.EntityIndex == _playerSlot + 1)
        {
            _screenOverlay = ScreenOverlay.Step(_screenOverlay, _overlayConditions, conditions, ClientReads.TeamOf(state));
            _overlayConditions = conditions;
        }
    }

    /// <summary>
    /// Every player the client holds in the PVS this frame, as a scene player (D283 group G): the wire's fields by the one
    /// builder (<see cref="ClientReads.ReceivedPlayers"/>, D293), placed and posed as the host's frame left him
    /// (<see cref="ClientEntityList.Placed"/>, `UpdateClientSideAnimation`), with what his client keeps: the overhead icons,
    /// the burn clock, the local player's overlay, `EstimateAbsVelocity`, and the local player's predicted motion.
    /// </summary>
    /// <param name="into">The players, cleared first, in entity order.</param>
    public void PlayersInto(IList<ScenePlayer> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        foreach (ScenePlayer player in PlayersNow())
        {
            into.Add(player);
        }
    }

    /// <summary>
    /// <see cref="PlayersInto"/>'s players without a copy: built once for a frame that has run, however many read them (again
    /// when a pause moves them), and anew for each reader inside one, whose packets and events still move them.
    /// </summary>
    /// <returns>The players in entity order, refilled by the next frame.</returns>
    public IReadOnlyList<ScenePlayer> PlayersNow()
    {
        List<ScenePlayer> players = _drawnPlayers ??= [];
        bool paused = Entities?.HoldsPaused == true;
        if (_playersBuilt != paused)
        {
            players.Clear();
            BuildPlayers(players);
            _playersBuilt = _frameRan ? paused : null;
            PlayersBuilds++;
        }

        return players;
    }

    /// <summary>How many times <see cref="PlayersNow"/>'s list was filled: the same number is the same players.</summary>
    [field: StateCopy.NotCopied]
    public long PlayersBuilds { get; private set; }

    private void BuildPlayers(List<ScenePlayer> players)
    {
        if (Entities is not { } list || _table is not { } table)
        {
            return;
        }

        _players.Begin(table, _playerSlot);
        PredictedMotion? predicted = list.LocalMotion;

        foreach (ClientEntity entity in list.All)
        {
            if (!TryPlayer(entity, table, out EntityState? state))
            {
                continue;
            }

            HostPlayerPose? pose = entity.PlayerPose();
            ScenePlayer received = Received(_players, entity, state);
            bool local = entity.Index == list.LocalPlayer;
            (float X, float Y, float Z) velocity = list.EstimateAbsVelocity(entity, _frameClock);

            players.Add(list.Placed(received) with
            {
                HostPose = pose,
                AbsAngles = entity.AbsAngles,
                Yaw = pose?.RenderAngles.Yaw ?? received.Yaw,
                BurningFor = entity.BurnStartSeconds is { } since ? (float)(CurTime - since) : null,
                Speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y)),
                Velocity = local ? predicted?.Velocity ?? received.Velocity : received.Velocity,
                GroundEntity = local && predicted is { } motion
                    ? ClientReads.PredictedGround(received.GroundEntity, motion.OnGround)
                    : received.GroundEntity,
                ViewAngles = local && Viewpoint is { } view ? (view.Angles.Pitch, view.Angles.Yaw) : received.ViewAngles,
            });

            // His `GetViewOffset()` is the interpolated member (`c_baseplayer.cpp:420`, `:1779`), and he alone is sent one.
            if (local && entity.ShownEyeHeight is { } height)
            {
                players[^1] = players[^1] with { ViewOffsetZ = height };
            }
        }

        players.Sort(static (left, right) => left.EntityIndex.CompareTo(right.EntityIndex));
    }

    /// <summary>A player's received half with what his client keeps, from a builder that began this frame.</summary>
    private ScenePlayer Received(ClientReads.ReceivedPlayers players, ClientEntity entity, EntityState state) =>
        players.Of(
            state,
            (entity.Origin[0], entity.Origin[1], entity.Origin[2]),
            new ClientReads.PlayerClientDetail(
                _screenOverlay, entity.Overhead is { Carried.Count: > 0 } icons ? icons.Carried : null));

    /// <summary>
    /// A player as the frame's packets left him, for a data change that reads more of him than his entity holds
    /// (<see cref="CritBoostGlow"/>): his weapon, its item and his health. Null for no player's entity.
    /// </summary>
    private ScenePlayer? ReceivedOf(ClientEntity entity)
    {
        if (_table is not { } table || !table.TryGet(entity.Index, out EntityState? state))
        {
            return null;
        }

        _asked.Begin(table, _playerSlot);

        return Received(_asked, entity, state);
    }

    /// <summary>What a dead player is at Halloween, as his corpse is made (<see cref="SceneRagdoll.Zombie"/>, <see cref="SceneRagdoll.Bombinomicon"/>, B1305).</summary>
    private (bool Zombie, bool Bombinomicon) HalloweenOf(int? index)
    {
        if (Entities is not { } list || list.Get(index ?? ClientEntity.NoParent) is not { IsPlayer: true } player)
        {
            return default;
        }

        bool sees = (RenderVision.Vision & VisionModels.HalloweenFlag) != 0;
        return (
            sees && ReceivedOf(player) is { } received && received.RendersAsZombie(sees),
            (int)MathF.Round(list.PlayerHook(player, "bombinomicon_effect_on_death", 0f), MidpointRounding.ToEven) != 0);
    }

    /// <summary>
    /// The player an animation event fired on, as `C_TFPlayer::FireEvent` reads him (`c_tf_player.cpp:9064-9073`): his
    /// received fields, at `GetAbsOrigin()`, moving at `EstimateAbsVelocity`'s horizontal speed. Null for no player's entity.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The player, or null.</returns>
    public ScenePlayer? PlayerOf(ClientEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (Entities is not { } list || !entity.IsPlayer || ReceivedOf(entity) is not { } received)
        {
            return null;
        }

        (float X, float Y, float Z) velocity = list.EstimateAbsVelocity(entity, _frameClock);
        return list.Placed(received) with { Speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y)) };
    }

    /// <summary>`EstimateAbsVelocity` this frame.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The velocity; null before the first packet's entities.</returns>
    public (float X, float Y, float Z)? EstimatedVelocityOf(ClientEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return Entities?.EstimateAbsVelocity(entity, _frameClock);
    }

    /// <summary>
    /// <see cref="ReceivedOf"/>'s own builder: its players carry no pose, and a detail shared with <see cref="_players"/> would
    /// differ from the drawn one's and be made anew by both every frame.
    /// </summary>
    private readonly ClientReads.ReceivedPlayers _asked = new();

    /// <summary><see cref="ReceivedOf"/>, made once rather than each frame; a copy of the host makes its own.</summary>
    [StateCopy.NotCopied]
    private Func<ClientEntity, ScenePlayer?>? _received;

    /// <summary>Whether an entity is one of <see cref="PlayersInto"/>'s players, with his received state.</summary>
    private static bool TryPlayer(ClientEntity entity, EntityStateTable table, [NotNullWhen(true)] out EntityState? state)
    {
        state = null;

        return entity.IsPlayer && !entity.IsDormant && table.TryGet(entity.Index, out state)
            && string.Equals(state.ClassName, ClientReads.PlayerClass, StringComparison.Ordinal) && state.Origin() is not null;
    }

    /// <summary>Records each held player's team and class, for those not yet recorded (D217).</summary>
    /// <param name="roster">Where to.</param>
    internal void StatedInto(FirstStatedRoster roster)
    {
        if (Entities is not { } list || _table is not { } table)
        {
            return;
        }

        foreach (ClientEntity entity in list.All)
        {
            if (TryPlayer(entity, table, out EntityState? state) && !roster.Knows(entity.Index, state.SerialNumber))
            {
                roster.Observe(entity.Index, state.SerialNumber, ClientReads.Stated(state, table));
            }
        }
    }

    /// <summary>
    /// Each of <see cref="PlayersInto"/>'s players with whom he observes (<see cref="ScenePlayer.ObserverTarget"/>, 0 for
    /// nobody) and nothing else built: what the HUD's carry asks every tick (*measured*: the whole players are 0.2 ms).
    /// </summary>
    /// <param name="into">The pairs, cleared first, in no order.</param>
    public void ObserverTargetsInto(IList<(int Player, int Target)> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();

        if (Entities is not { } list || _table is not { } table)
        {
            return;
        }

        foreach (ClientEntity entity in list.All)
        {
            if (TryPlayer(entity, table, out EntityState? state))
            {
                into.Add((entity.Index, table.Resolve(state.ObserverTargetHandle()) ?? 0));
            }
        }
    }

    /// <summary>
    /// Every player's overheal pluses that still have particles (<see cref="OverhealEffects"/>), a dormant player's included:
    /// his effect is kept with him, only its emission stopped (`OwnerSetDormantTo`, particle_property.cpp:465-475).
    /// </summary>
    /// <param name="into">The effects, cleared first.</param>
    public void OverhealsInto(IList<OverhealRun> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();

        if (Entities is not { } list)
        {
            return;
        }

        foreach (ClientEntity entity in list.All)
        {
            entity.Overheal?.Into(entity.Index, PlaybackTick, into);
        }
    }

    /// <summary>Every crit-boost glow that still has particles, and every `Weapon_General.CritPower` loop (<see cref="CritBoostGlow"/>).</summary>
    /// <param name="glows">The glows, cleared first, a dormant player's included.</param>
    /// <param name="loops">The loops, cleared first.</param>
    public void CritBoostsInto(IList<CritBoostRun> glows, IList<CritPowerLoop> loops)
    {
        ArgumentNullException.ThrowIfNull(glows);
        ArgumentNullException.ThrowIfNull(loops);
        glows.Clear();
        loops.Clear();
        CritBoosts.Into(PlaybackTick, glows);

        if (Entities is not { } list)
        {
            return;
        }

        foreach (ClientEntity entity in list.All)
        {
            entity.CritGlow?.Into(PlaybackTick, glows);
            entity.CritGlow?.LoopInto(entity.Index, loops);
        }
    }

    /// <summary>
    /// Every player the client holds out of the PVS (B725): `UTIL_PlayerByIndex` still returns him, at his last place, with the
    /// overhead icons his think keeps bringing back (B765).
    /// </summary>
    /// <param name="into">The players, cleared first, in entity order.</param>
    public void DormantPlayersInto(IList<SceneDormantPlayer> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();

        if (Entities is not { } list || _table is not { } table)
        {
            return;
        }

        foreach (ClientEntity entity in list.All)
        {
            if (entity.IsPlayer && entity.IsDormant && table.TryGet(entity.Index, out EntityState? state) &&
                string.Equals(state.ClassName, ClientReads.PlayerClass, StringComparison.Ordinal))
            {
                // An origin never received is the zeroed one the entity was allocated with.
                (float X, float Y, float Z) last = state.Origin() ?? default;
                into.Add(new SceneDormantPlayer(entity.Index, last.X, last.Y, last.Z, state.LifeState() is null or 0)
                {
                    OverheadEffects = entity.Overhead is { Carried.Count: > 0 } icons ? icons.Carried : null,
                    PlayerClass = state.PlayerClass(),
                    ModelScale = state.ModelScale(),
                });
            }
        }
    }

    /// <summary><see cref="PlayersNow"/>'s list; null until the first, and in a copied host.</summary>
    [StateCopy.NotCopied]
    private List<ScenePlayer>? _drawnPlayers;

    /// <summary>
    /// Whether <see cref="_drawnPlayers"/> holds the frame that ran last as a paused view draws it, whose entities stand where
    /// they were last received (<see cref="ClientEntityList.HoldPaused"/>), or as it played; null when it holds neither.
    /// </summary>
    [StateCopy.NotCopied]
    private bool? _playersBuilt;

    /// <summary>
    /// Whether a frame has run and the next has not begun, so nothing moves the entities between two readers. Copied: a
    /// checkpoint of a host that has run no frame yet (the playback's first) resumes as one that has not.
    /// </summary>
    private bool _frameRan;

    /// <summary>The players' received half and the copies it shares across frames (D293).</summary>
    private readonly ClientReads.ReceivedPlayers _players = new();

    /// <summary>The frame's clocks, which `EstimateAbsVelocity` reads.</summary>
    private ClientFrameClock _frameClock;

    /// <summary>The local player's screen overlay material, as his condition hooks left it (<see cref="ScreenOverlay"/>).</summary>
    private string? _screenOverlay;

    /// <summary>The local player's conditions at his last update, which the overlay's hooks step from.</summary>
    private PlayerConditions _overlayConditions;

    /// <summary>
    /// Every entity the client's leaf system draws this frame, as a scene prop (D283 group G): in the render list
    /// (`UpdateVisibility`, `c_baseentity.cpp:1370`), not a player or a viewmodel, placed where the host's interpolation put it
    /// and posed as its `FrameAdvance` left it. The identity and the received pose are the one builders'
    /// (<see cref="ReceivedPose.Of"/>, <see cref="ClientReads.PropOf"/>, D293).
    /// </summary>
    /// <remarks>
    /// **A projectile whose `DrawModel` draws nothing yet is here, marked** (<see cref="SceneProp.DrawsNoModel"/>, B1024): it is
    /// in the render list, and its trail starts at its creation (`CTFBaseRocket::OnDataChanged`,
    /// `tf_weaponbase_rocket.cpp:222-229`), not when its model is first drawn.
    /// </remarks>
    /// <param name="into">The props, cleared first, in entity order.</param>
    public void PropsInto(IList<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();

        if (Entities is not { } list || _table is not { } table || Props is not { } feed)
        {
            return;
        }

        int? recorderTeam = Frame?.RecorderTeam;
        int protocol = _state.NetworkProtocol;
        _drawn.Clear();

        foreach (ClientEntity entity in list.All)
        {
            if (entity.IsHandedToAView && !entity.IsPlayer &&
                table.TryGet(entity.Index, out EntityState? state) && state.ViewmodelModelIndex() is null &&
                Prop(entity, state, table, feed, _precache, protocol, recorderTeam) is { } prop)
            {
                _drawn.Add(entity.HidesItsModel(CurTime) ? prop with { DrawsNoModel = true } : prop);
            }
        }

        _drawn.Sort(static (left, right) => left.EntityIndex.CompareTo(right.EntityIndex));
        foreach (SceneProp prop in _drawn)
        {
            into.Add(prop);
        }
    }

    /// <summary>The entity a networked handle names, `CBaseHandle::Get`: null when the slot's occupant has another serial.</summary>
    /// <param name="handle">The handle, or null.</param>
    /// <returns>The entity, dormant or not, or null.</returns>
    public ClientEntity? Named(int? handle) => _table?.Resolve(handle) is { } slot ? Entities?.Get(slot) : null;

    /// <summary>
    /// An entity the leaf system does not draw, as a prop: a holstered weapon `EF_NODRAW` keeps out of the render list, whose
    /// bones a crit glow's hitbox query sets up anyway (`particlesystemquery.cpp:392-417`, B903). Null when it is drawn —
    /// <see cref="PropsInto"/> holds it — or is a player, a viewmodel, or has no place.
    /// </summary>
    /// <param name="index">The entity's slot.</param>
    /// <returns>The prop, or null.</returns>
    public SceneProp? HiddenProp(int index) => Entities?.Get(index) is { IsHandedToAView: false } ? PropAt(index) : null;

    /// <summary>Any entity as a prop, drawn or not, in view or not; null for a player, a viewmodel, or one with no place.</summary>
    /// <param name="index">The entity's slot.</param>
    /// <returns>The prop, or null.</returns>
    public SceneProp? PropAt(int index)
    {
        if (Entities?.Get(index) is not { IsPlayer: false } entity || _table is not { } table ||
            Props is not { } feed || !table.TryGet(index, out EntityState? state) || state.ViewmodelModelIndex() is not null)
        {
            return null;
        }

        return Prop(entity, state, table, feed, _precache, _state.NetworkProtocol, Frame?.RecorderTeam);
    }

    /// <summary>
    /// Every entity in `PARTITION_CLIENT_SOLID_EDICTS`, what a client's trace can meet, players aside (B964): by
    /// `C_BaseEntity::GetCollideType` (`c_baseentity.cpp:3579-3599`), a model, `IsSolid()` and a size. **Whether it is drawn is
    /// not asked**; one the server stopped sending is taken out, "so we won't collide against it" (`:2116-2127`).
    /// </summary>
    /// <param name="into">The props, cleared first, in entity order.</param>
    public void SolidsInto(ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();

        if (Entities is not { } list)
        {
            return;
        }

        foreach (ClientEntity entity in list.All.Where(static entity => entity is { IsPlayer: false, IsDormant: false, Collision.IsMet: true })
            .OrderBy(static entity => entity.Index))
        {
            if (PropAt(entity.Index) is { ModelPath.Length: > 0 } prop)
            {
                into.Add(prop);
            }
        }
    }

    /// <summary>`DT_TFPlayer.m_bFlipViewModels`, the player's `cl_flipviewmodels` as the server copied it (B515).</summary>
    private const string FlipViewModelsProperty = "DT_TFPlayer.m_bFlipViewModels";

    /// <summary>
    /// A player's viewmodel as this frame left it: the one whose `m_hOwner` he is, or, where the client is a player and not
    /// a SourceTV relay, one that names nobody. `C_BaseViewModel::ShouldDraw` (`c_baseviewmodel.cpp:277-291`) matches the owner
    /// under HLTV only: a player's client holds no viewmodel but the one before his eyes. Its cycle is what
    /// `C_BaseViewModel::Interpolate` left (`:166-221`); handing it over is its draw, whose `STUDIO_RENDER` tail catches its
    /// parity up (`:364-369`).
    /// </summary>
    /// <param name="player">The player whose view is shown.</param>
    /// <param name="mainHand">Slot 0, the weapon's hand; false for the off hand, the spy's watch.</param>
    /// <returns>The viewmodel, or null with none on screen.</returns>
    public SceneViewmodel? Viewmodel(int player, bool mainHand)
    {
        if (Entities is not { } list || _table is not { } table)
        {
            return null;
        }

        foreach (ClientEntity entity in list.All)
        {
            if (!entity.IsViewModel || entity.IsDormant || (entity.ViewModelSlot == SceneViewmodel.MainHand) != mainHand ||
                !(entity.ViewModelOwner == player || (entity.ViewModelOwner is null && !IsHltv)) ||
                !table.TryGet(entity.Index, out EntityState? state))
            {
                continue;
            }

            SceneViewmodel held = ViewmodelOf(entity, state, table);
            if (held.IsOnScreen)
            {
                entity.ViewModelDrawn();
                return held;
            }
        }

        return null;
    }

    /// <summary>
    /// A viewmodel with the weapon its `m_hWeapon` names (`baseviewmodel_shared.cpp:567`): the item whose model is hung on the
    /// hands (`econ_entity.cpp:1167`), its attributes and team, and a minigun's barrel or a grenade launcher's chamber (B965).
    /// </summary>
    private SceneViewmodel ViewmodelOf(ClientEntity entity, EntityState state, EntityStateTable table)
    {
        EntityState? carried = entity.ViewModelWeapon is { } weapon && table.TryGet(weapon, out EntityState? named) ? named : null;

        ClientEntity? gun = carried is null ? null : Entities!.Get(carried.EntityIndex);
        string? burst = gun is { HandsBroken: true } ? TfWeaponModels.CaberModel(carried!) : null;
        bool? ownerFlips = entity.ViewModelOwner is { } owner && table.TryGet(owner, out EntityState? holder)
            ? (holder.Integer(FlipViewModelsProperty) ?? 0) != 0
            : null;

        return new SceneViewmodel(entity.ModelPath ?? string.Empty, entity.Sequence, entity.PlaybackRate, entity.ViewModelOwner, entity.ViewModelSlot)
        {
            Drawn = state.IsDrawn,
            Skin = state.Integer($"{EntityState.ViewModelTable}.m_nSkin") ?? 0,
            WeaponIsBloody = carried is not null && ItemFields.IsBloody(carried),
            WeaponItem = carried?.ItemDefinitionIndex(),
            WeaponClassName = carried?.ClassName,
            WeaponEcon = carried is null ? null : ItemFields.Kept(gun?.Received?.Facts.Econ, TfWeaponModels.EconWireOf(carried)),
            WeaponItemTeam = carried is null ? null : ItemFields.ItemTeamOf(carried),
            OwnerFlipsViewModels = ownerFlips,
            EntityIndex = entity.Index,
            NewSequenceParity = entity.NewSequenceParity,
            Cycle = entity.CurrentCycle,
            Bob = entity.Bob,
            AgeSeconds = Math.Max(CurTime - entity.AnimTime, 0f),
            HandsBodyEdits = gun?.HandsBodyEdits ?? [],

            HandsModel = burst,
            HandsBroken = burst is null && gun is { HandsBroken: true },
            BarrelAngle = gun is { IsMinigun: true } ? gun.Barrel.Angle : null,
            Chamber = gun is not null && carried!.ChamberTubes() is { } tubes
                ? (tubes.Current, tubes.Goal, gun.ChamberStartedSeconds)
                : null,
        };
    }

    /// <summary>The frame's props, sorted before they are handed on.</summary>
    private readonly List<SceneProp> _drawn = [];

    /// <summary>One entity's prop, or null for one with no place: neither an origin nor a parent (`RecordProp`'s rule).</summary>
    private SceneProp? Prop(
        ClientEntity entity,
        EntityState state,
        EntityStateTable table,
        PropFeed feed,
        ModelPrecache precache,
        int protocol,
        int? recorderTeam)
    {
        ReceivedProp received = ReceivedProp.Of(entity, state, feed, precache, protocol);

        // An entity that stands as it stood is the same prop, the object included: what a scene remembers of a prop is keyed by it.
        PlacedAt at = entity.Placement;
        if (entity.Drawn is { } stood && stood.Stands(entity, received, table.Edits, at, recorderTeam))
        {
            return stood.Prop;
        }

        int? attachedTo = table.Resolve(received.ParentHandle);
        if (attachedTo is null && !received.HasOrigin)
        {
            return null;
        }

        // `CBaseHandle::Get`: a handle whose slot holds another serial names nothing (B770).
        EntityState? weapon = received.Associated is { } handle && table.TryGet(handle.Entity, out EntityState? held) &&
            held.SerialNumber == handle.Serial
            ? held
            : null;
        int classId = state.ClassId;
        ScenePropFacts facts = received.Facts with
        {
            ModelPath = entity.WorldViewModelPath ?? string.Empty,
            AttachedTo = attachedTo,
            WeaponAssociatedWith = weapon is null ? null : received.Associated,
            AssociatedItem = weapon is null
                ? null
                : (weapon.ItemDefinitionIndex(), ItemFields.Kept(entity.Drawn?.Facts.AssociatedItem?.Econ, ItemFields.EconWire(weapon))),
            Collision = entity.Collision,
            Received = received.Facts.ItemDefinitionIndex is null ? null : entity.ItemReceived,
            EffectsReceived = entity.EffectsReceived,
            Vision = entity.Vision,
            Follows = entity.IsFollowingEntity,

            // `m_hLightingOrigin->GetAbsOrigin()`, asked at the draw (`C_BaseAnimating::OnInternalDrawModel`, `c_baseanimating.cpp:3307-3310`; B272).
            LightingOrigin = received.LitAt is { } lit ? Named(lit)?.AbsOrigin : null,
        };

        // A packet that changed other entities leaves this one's prop too.
        if (entity.Drawn is { } drawn && drawn.Holds(entity, received, facts, at, recorderTeam))
        {
            drawn.Edits = table.Edits;
            return drawn.Prop;
        }

        SceneProp prop = ClientReads.PropOf(
            entity.Index, state.SerialNumber, feed.NoIk.Contains(classId), feed.Weapons.Wearables.Contains(classId), facts,
            entity.Placed(received.Pose), recorderTeam);
        entity.Drawn = new DrawnProp(received, facts, at, recorderTeam, prop) { Edits = table.Edits };
        return prop;
    }

    /// <summary>
    /// The tick a command is placed at as it is read (`EntityStateTable.ReadAt`). Before
    /// `dem_datatables` there is no table, so a fresh one's answer.
    /// </summary>
    internal int ReadAt(DemoCommand command) =>
        _table?.ReadAt(command.Type, command.Tick) ?? BeforeAnyTable.ReadAt(command.Type, command.Tick);

    /// <summary>A command's stamp (<see cref="ReadTicks.StampAt"/>); before `dem_datatables`, as a fresh table answers.</summary>
    internal int StampAt(DemoCommand command) =>
        _table?.StampAt(command.Type, command.Tick) ?? BeforeAnyTable.StampAt(command.Type, command.Tick);

    /// <summary>The read ticks before any packet: never written.</summary>
    private static readonly ReadTicks BeforeAnyTable = new();

    /// <summary>The world a game event's listeners read now, inside a packet's read (<see cref="EventWorld"/>).</summary>
    private EventWorld WorldNow()
    {
        List<ScenePlayer> players = [];
        PlayersInto(players);

        return new EventWorld(LastTimeStamp, players, Frame?.Rules ?? SceneGameRules.Unsent, LocalPlayer ?? 0)
        {
            Resource = Frame?.ScoreboardPlayers, Teams = Frame?.Teams,
        };
    }

    /// <summary>
    /// What the HUD hears of a message as it is read (D283 group C): the roster the listeners resolve names with
    /// (`userinfo`), each game event with that roster, and each user message the HUD keeps.
    /// </summary>
    private void Hear(INetMessage message, DemoCommand command)
    {
        if (message is NetTickMessage or PacketEntitiesMessage or ServerInfoMessage)
        {
            _worldAtEvent = null;
        }

        // A signon's messages carry the command's own tick; a packet's, the tick it is read at.
        int tick = StampAt(command);

        // The precache callbacks fire inside the read (D283 group D, `DataChanged`, `0x1801e6810`).
        bool signon = PrecacheArrivals.AtLevelLoad(command.Type);
        if (message is CreateStringTableMessage created)
        {
            HudHeard.Add(_precacheArrivals.Read(created.Name, created.Entries, replace: true, tick, signon));
        }
        else if (message is UpdateStringTableMessage updated && _state.StringTableName(updated.TableId) is { } updatedName)
        {
            HudHeard.Add(_precacheArrivals.Read(updatedName, updated.Entries, replace: false, tick, signon));
        }

        if (message is UserMessage counted)
        {
            _tally.Hear(counted, _table, AccountOf);
        }

        switch (message)
        {
            case CreateStringTableMessage { Name: RosterBuilder.TableName } roster:
                RosterBuilder.Replace(roster.Entries, _roster);
                _rosterAtEvent = null;
                break;

            case UpdateStringTableMessage update when _state.StringTableName(update.TableId) == RosterBuilder.TableName:
                RosterBuilder.Apply(update.Entries, _roster);
                _rosterAtEvent = null;
                break;

            case GameEventMessage { Name: { } eventName } fired:
                _rosterAtEvent ??= new Dictionary<int, PlayerInfo>(_roster);
                SceneGameEvent heard = new(tick, eventName, Today(fired.Values), _rosterAtEvent)
                {
                    Read = _reads,
                    Vision = RenderVision.Vision,
                    World = _worldAtEvent ??= WorldNow(),
                };
                HudHeard.Add(heard);
                _tally.Hear(eventName, heard.GetInt("index"), _table);
                Entities?.BodiesHear(heard, LastTimeStamp);
                Entities?.Hits.Hear(Entities, heard);
                if (string.Equals(eventName, "recalculate_holidays", StringComparison.Ordinal))
                {
                    Entities?.RecalculateHolidays();
                }

                break;

            case ChatMessage or UserMessage when ClientReads.HudMessageOf(message, tick) is { } kept:
                HudHeard.Add(kept);
                break;

            case UserMessage { Name: SceneUserMessage.DamageName, Fields: { } fields } hurt:
                HudHeard.Add(new SceneUserMessage(tick, hurt.UserMessageType, hurt.Body)
                {
                    Name = hurt.Name, Damage = SceneDamage.Of(fields, hurt.BodyBits, _state.NetworkProtocol, LastTimeStamp),
                });
                break;

            case CreateStringTableMessage { Name: SoundNames.TableName } soundTable:
                _soundNames.Add(soundTable);
                break;

            // Any other table's update falls through: `SoundNames` takes only its own table's, by the name the id resolves to.
            case UpdateStringTableMessage soundUpdate:
                _soundNames.Add(soundUpdate, _state.StringTableName(soundUpdate.TableId));
                break;

            case SoundsMessage { Count: > 0 } played:
                HearSounds(ServerSounds.Of(played, _soundNames, _state.NetworkProtocol, tick, command.Type == DemoCommandType.Signon));
                break;

            // `CClientState::ProcessVoiceData` (engine.dll x64 `0x1801fa0d0`) and `ProcessVoiceInit` (`0x1801fa2b0`), as read:
            // no skip gate. Kept compressed; the channels and the decode are the presenter's.
            case VoiceDataMessage { BodyBits: > 0 } spoken:
                HudHeard.Add(ClientReads.VoiceOf(spoken, tick, HudHeard.VoiceInits.Count - 1, _roster));
                break;

            case VoiceInitMessage init:
                HudHeard.Add(ClientReads.VoiceInitOf(init, tick, _state.NetworkProtocol));
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// `CClientState::ProcessSounds` (engine.dll x64 `0x1801f98b0`): each sound as it is read, for `CL_DispatchSounds`
    /// (`0x18008bb10`) to hand on in order. No skip gate: our seek plays every frame (D270), so `CL_DispatchSound`'s
    /// (`0x18008b7f0`) is never taken here.
    /// </summary>
    /// <remarks>
    /// A signon's sounds are placed at the first packet sound's tick: its tick is the server's
    /// at the moment recording began, not the demo's.
    /// </remarks>
    private void HearSounds(IEnumerable<SceneSound> read)
    {
        foreach (SceneSound sound in read)
        {
            if (!sound.FromSignon && _firstPacketSoundTick is null)
            {
                _firstPacketSoundTick = sound.Tick;

                foreach (SceneSound waiting in _signonSounds)
                {
                    _sounds.Add(waiting with { Tick = sound.Tick });
                }

                _signonSounds.Clear();
            }

            if (!sound.FromSignon)
            {
                _sounds.Add(sound);
            }
            else if (_firstPacketSoundTick is { } first)
            {
                // A signon read after the first packet sound goes where a stable sort by tick puts it: after every
                // held sound at or before that tick. No demo has been seen to carry one.
                SceneSound placed = sound with { Tick = first };
                List<SceneSound> later = [];
                while (_sounds.Count > 0 && _sounds[_sounds.Count - 1].Tick > placed.Tick)
                {
                    later.Add(_sounds[_sounds.Count - 1]);
                    _sounds.RemoveLast();
                }

                _sounds.Add(placed);
                for (int index = later.Count - 1; index >= 0; index--)
                {
                    _sounds.Add(later[index]);
                }
            }
            else
            {
                _signonSounds.Add(sound);
            }
        }
    }

    /// <summary>`CClientState::ProcessTempEntities` to `CL_QueueEvent`: each event, an interpolation window late.</summary>
    /// <remarks>
    /// A body that fails to decode is skipped whole: the rest of the packet does not depend on it.
    /// </remarks>
    private void QueueEvents(TempEntitiesMessage message)
    {
        IReadOnlyList<DecodedTempEntity> decoded;
        try
        {
            decoded = _decoder!.DecodeTempEntities(message.Body.Span, message.Count, message.BodyBits);
        }
        catch (Exception error) when (error is System.IO.InvalidDataException or System.IO.EndOfStreamException)
        {
            // Skipped, not thrown: a malformed effects body costs only its effects.
            return;
        }

        float now = ClientTick * IntervalPerTick;
        float interpolation = (float)_client.Amount(_conVars);
        foreach (DecodedTempEntity effect in decoded)
        {
            _events.Queue(
                effect, now, interpolation, ClientReads.FireTick(PlaybackTick, effect.DelaySeconds, IntervalPerTick, interpolation));
        }
    }

    /// <summary>`CClockDriftMgr::SetServerTick` (`0x180165fa0`) with clock correction on.</summary>
    private void SetServerTick(int tick)
    {
        ServerTick = tick;

        int clientTick = ClientTick + SimTicksThisFrame - 1;
        int maxDriftTicks = (int)((ClockDriftMaxMs * 0.001f / IntervalPerTick) + 0.5f);

        if (clientTick == 0 || Math.Abs(tick - clientTick) > maxDriftTicks)
        {
            ClientTick = tick - SimTicksThisFrame + 1;
        }
    }

    /// <summary>What an event says, with what it names by a number as TF2 numbers it now (B1299, B1300).</summary>
    private IReadOnlyDictionary<string, object?> Today(IReadOnlyDictionary<string, object?> said)
    {
        if (_table is not { } table)
        {
            return said;
        }

        said = table.Weapons.Now(said);

        return table.HasOldObjectNumbers ? ObjectNumbers.Now(said) : said;
    }

    /// <summary>`dem_datatables`: the schema, the decoder, the table and the client entities, then any early baselines.</summary>
    private void ReadDataTables(DemoCommand command)
    {
        DemoSchema schema = SendTableParser.Parse(command.Payload.Span, _state.NetworkProtocol);
        _decoder = new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        _table = EntityStateTable.Of(_decoder, schema, _state.NetworkProtocol);
        _cameras = new PointCameraFeed();
        _occluders = new OccluderFeed();
        _table.Clock.IntervalPerTick = IntervalPerTick;

        // The weapons' client state and the per-class facts the schema decides (D283 group G, step 2b).
        Props = new PropFeed(schema);

        // A new schema makes a new entity list (`Entities`, below): every corpse and wearable goes with the old one.
        Corpses = new CorpseFeed();
        HashSet<int> animating = [];
        HashSet<int> players = [];
        HashSet<int> viewModels = [];
        HashSet<int> tfWeapons = [];
        HashSet<int> reloadsSingly = [];
        Dictionary<int, ProjectileKind> projectiles = [];
        Dictionary<int, ArrowFamily> arrows = [];
        foreach (ServerClass serverClass in schema.ServerClasses)
        {
            _table.SetClassName(serverClass.Id, serverClass.ClassName);
            _classNames[serverClass.Id] = serverClass.ClassName;
            if (SchemaClasses.Inherits(schema, serverClass.TableName, EntityState.AnimatingTable))
            {
                animating.Add(serverClass.Id);
            }

            if (SchemaClasses.Inherits(schema, serverClass.TableName, EntityState.BasePlayerTable))
            {
                players.Add(serverClass.Id);
            }

            // `C_BaseViewModel` is a `C_BaseAnimating` on the client whatever its `NOBASE` table sends.
            if (SchemaClasses.Inherits(schema, serverClass.TableName, EntityState.ViewModelTable))
            {
                viewModels.Add(serverClass.Id);
                animating.Add(serverClass.Id);
            }

            if (SchemaClasses.Inherits(schema, serverClass.TableName, EntityState.TfWeaponTable))
            {
                tfWeapons.Add(serverClass.Id);
                if (SchemaClasses.ReloadsSingly(schema, serverClass.TableName))
                {
                    reloadsSingly.Add(serverClass.Id);
                }
            }

            // The pipebomb's table descends from the grenade's, so the more derived is asked first.
            foreach ((string table, ProjectileKind kind) in ProjectileKinds.Tables)
            {
                if (SchemaClasses.Inherits(schema, serverClass.TableName, table))
                {
                    projectiles[serverClass.Id] = kind;
                    break;
                }
            }

            foreach ((string table, ArrowFamily family) in ProjectileKinds.ArrowTables)
            {
                if (SchemaClasses.Inherits(schema, serverClass.TableName, table))
                {
                    arrows[serverClass.Id] = family;
                    break;
                }
            }
        }

        // Every copy shares the schema and the decoder's caches of it, filled now so no copy writes them.
        _decoder.FlattenEveryClass();
        _shared = StateCopy.Reachable(schema);
        _shared.UnionWith(_decoder.SchemaDerived());
        _shared.Add(_shared);

        // The callbacks hold nothing of the host's, which a copy would share and so read the original's. What the client
        // keeps across a schema, a new list takes over from the old one; before any, `cl.viewangles` is the host's, and the
        // usercmd ring always is.
        ClientEntityList? previous = Entities;
        Entities = _entities(schema);
        if (previous is not null)
        {
            Entities.TakeClientState(previous);
        }
        else
        {
            Entities.SetEngineViewAngles(_viewAngles);
            Entities.Input = Input;
        }

        Entities.LocalPlayer = _playerSlot + 1;
        Entities.MedigunSounds = MedigunSounds;
        Entities.CritBoosts = CritBoosts;
        Entities.Shields = Shields;
        Entities.Particles = Effects.Dispatches;
        Entities.IntervalPerTick = IntervalPerTick;
        Entities.MaxClients = _maxClients;
        Entities.FlagLayout = PlayerFlagLayout.For(schema);
        Entities.FrameCount = _frameCount;
        Entities.EnginePaused = _paused;
        Entities.ViewEntity = _viewEntity;
        Entities.InterpolateAll = _client.All;
        HashSet<int> mergesItself = Props.MergesItself;
        _packets = new ClientEntityPackets(
            Entities,
            state => state.IsBoneMerged || mergesItself.Contains(state.ClassId),
            state => animating.Contains(state.ClassId),
            _precache,
            _state.NetworkProtocol,
            state => players.Contains(state.ClassId),
            state => viewModels.Contains(state.ClassId),
            state => projectiles.GetValueOrDefault(state.ClassId),
            state => arrows.GetValueOrDefault(state.ClassId),
            _scenes,
            state => tfWeapons.Contains(state.ClassId),
            state => reloadsSingly.Contains(state.ClassId));

        foreach (INetMessage early in _earlyBaselines)
        {
            BaselineBuilder.Route(early, _state, _decoder);
        }

        _earlyBaselines.Clear();
    }
}
