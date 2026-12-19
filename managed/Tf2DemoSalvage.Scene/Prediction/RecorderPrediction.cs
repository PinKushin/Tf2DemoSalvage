using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Prediction;

/// <summary>
/// <c>CPrediction</c> for a point-of-view demo's recorder: each frame, his last networked state with every usercmd read
/// since re-run on top (D205).
/// </summary>
/// <remarks>
/// <c>CL_RunPrediction</c> runs during demo playback (engine x64 <c>0x180092710</c>, D205), and <c>_Update</c>
/// (<c>prediction.cpp:1742</c>) restores the last received state, then <c>PerformPrediction</c> (<c>:1570</c>) runs the
/// commands from <c>incoming_acknowledged + 1</c> to the last one made. So it holds after a seek or a rewind exactly as
/// after a packet: nothing is carried between frames.
///
/// **The world it moves through is <see cref="MovementWorld"/>** at the packet's tick: the map, brush entities by TF's
/// filter, buildings, and enemy players, who stand where they were then.
/// </remarks>
public sealed class RecorderPrediction
{
    private readonly DemoTimeline _timeline;
    private readonly Func<MapLevel?> _world;

    /// <summary>Guards the caches below: the host's walk ahead predicts on its own thread (<see cref="FrameThrough(int, CommandBuffer, ClientEntityList)"/>).</summary>
    private readonly System.Threading.Lock _gate = new();

    // The movement ConVars as of the tick predicted (B450), rebuilt only when a net_SetConVar has moved them.
    private ServerConVars? _convarsFrom;
    private MovementConVars _convars = MovementConVars.Defaults;

    /// <summary>Valve's defaults, for a host list no host has handed its convars.</summary>
    private static readonly ServerConVars NoConVars = new();

    private MapLevel? _brushLevel;
    private IReadOnlyList<(ScenePropTrack Track, int HeadNode)> _brushTracks = [];
    private double _askedTick = double.NaN;

    /// <summary>The inputs <see cref="_answer"/> was predicted from, and their version then: null for the timeline's.</summary>
    private CommandBuffer? _askedInput;
    private int _askedVersion;
    private PredictedMotion? _answer;

    /// <summary>The last frame's landings, by command (B172).</summary>
    private readonly List<PredictedLanding> _landings = [];

    /// <summary>The last frame's newest pending command; null when it had none.</summary>
    private int? _lastPending;

    /// <summary>The newest command whose landing has been handed out — <c>IsFirstTimePredicted</c>'s line; null until re-based.</summary>
    private int? _predictedThrough;

    /// <summary>
    /// The landing sounds commands predicted for the FIRST time this frame made (B172): <c>PlayStepSound</c> returns on a
    /// re-prediction (<c>baseplayer_shared.cpp:672-674</c>), so each command's landing plays once, on the frame it is first run.
    /// </summary>
    /// <param name="into">Receives them, oldest first.</param>
    /// <remarks>
    /// A step back in time re-bases the line without playing, as the engine predicts nothing while it skips or seeks
    /// (<c>CL_RunPrediction</c>, D205); so does the first frame.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
    public void TakeLandings(ICollection<PredictedLanding> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (_lastPending is not { } newest)
        {
            return;
        }

        if (_predictedThrough is { } through)
        {
            foreach (PredictedLanding landing in _landings)
            {
                if (landing.Sequence > through)
                {
                    into.Add(landing);
                }
            }
        }

        _predictedThrough = Math.Max(newest, _predictedThrough ?? newest);
    }

    /// <summary>Prediction over a decoded demo and the map its world is read from.</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="world">The loaded map, asked per frame because it is read on its own schedule; null for none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public RecorderPrediction(DemoTimeline timeline, Func<MapLevel?> world)
    {
        _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));
        _world = world ?? throw new ArgumentNullException(nameof(world));
    }

    /// <summary>The item schema's attribute hooks, asked per prediction because the schema loads on its own schedule; null for none.</summary>
    public Func<AttributeHooks?>? Hooks { get; init; }

    /// <summary>The surface data a ground trace stands on (<see cref="TfGameMovement.GroundSurface"/>); null for none.</summary>
    public Func<BspTrace, VphysicsSurface?>? GroundSurface { get; init; }

    /// <summary>
    /// The taunt's movement as <c>C_TFPlayer::UpdateTauntItem</c> (<c>c_tf_player.cpp:4899-4926</c>) and
    /// <c>ParseSharedTauntDataFromEconItemView</c> (<c>tf_player_shared.cpp:13156-13171</c>) set it: off
    /// <c>m_iTauntItemDefIndex</c>'s definition while <c>m_nActiveTauntSlot</c> is <c>LOADOUT_POSITION_INVALID</c>, an absent
    /// attribute reading 0. Null when not known: a loadout slot names the GC inventory's item, which no demo carries; and no
    /// item, or no schema, leaves the client's previous values, which no demo carries either.
    /// </summary>
    /// <param name="recorder">The player.</param>
    /// <param name="hooks">The item schema's lookups; null for none.</param>
    /// <returns>The taunt's movement, or null.</returns>
    public static TauntMovement? TauntMovementOf(RecorderInputs recorder, AttributeHooks? hooks)
    {
        const int InvalidItemDefIndex = 65535;
        ArgumentNullException.ThrowIfNull(recorder);

        if (hooks is null || recorder.ActiveTauntSlot is not -1 ||
            recorder.TauntItemDefIndex is not { } definition || definition == InvalidItemDefIndex)
        {
            return null;
        }

        int Raw(string name) => hooks.DefinitionAttribute(definition, name) ?? 0;

        return new TauntMovement(
            ForceForward: Raw("taunt force move forward") != 0,
            Speed: BitConverter.Int32BitsToSingle(Raw("taunt move speed")),
            Acceleration: BitConverter.Int32BitsToSingle(Raw("taunt move acceleration time")));
    }

    /// <summary>What the movement asks a player's items, as of his networked state.</summary>
    /// <param name="recorder">The player.</param>
    /// <param name="hooks">The attribute hooks; null hooks nothing.</param>
    /// <returns>The hooks on him and his active weapon, and that weapon's <c>OwnerCanJump</c>.</returns>
    /// <remarks>
    /// <c>OwnerCanJump</c> is true but for <c>CTFCompoundBow</c>, false while <c>GetInternalChargeBeginTime()</c> is nonzero
    /// (<c>tf_weapon_compound_bow.cpp:657-660</c>, <c>tf_weaponbase.h:339</c>) — the bow's networked <c>m_flChargeBeginTime</c>.
    /// </remarks>
    public static MovementItems ItemsOf(RecorderInputs recorder, AttributeHooks? hooks)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        SceneItem? active = recorder.ActiveWeaponItem();

        Func<string, float, float> onPlayer = hooks is null
            ? MovementItems.None.OnPlayer
            : (name, value) => hooks.OnOwner(recorder.OwnAttributes, recorder.Items ?? [], name, value);
        Func<string, float, float>? onWeapon = hooks is null || active is null
            ? null
            : (name, value) => hooks.OnOwnedItem(recorder.OwnAttributes, active, name, value);

        return new MovementItems(onPlayer, onWeapon, active is not { ClassName: "CTFCompoundBow", ChargeBeginTime: not 0f });
    }

    /// <summary>
    /// <c>IsFiring()</c>: <c>CTFFlameThrower</c>'s <c>m_iWeaponState == FT_STATE_FIRING</c> (<c>tf_weapon_flamethrower.h:36</c>,
    /// <c>:92</c>), every other weapon the base's false (<c>tf_weaponbase.h:372</c>).
    /// </summary>
    /// <remarks>
    /// *Interpolated:* the networked state stands for every command re-run. The client's <c>ItemPostFrame</c> moves it after each
    /// command's movement (<c>tf_weapon_flamethrower.cpp:536-657</c>), on ammo, spin-up and a muzzle trace this port does not run.
    /// </remarks>
    private static bool IsFiring(SceneItem? weapon) => weapon is { ClassName: "CTFFlameThrower", FlameThrowerState: 2 };

    /// <summary>
    /// The active weapon's <c>m_flLastDeployTime</c> as the client has it: <c>Deploy</c> sets it to <c>gpGlobals-&gt;curtime</c>
    /// (<c>tf_weaponbase.cpp:1319</c>) and no table sends or predicts it (<c>:169-248</c>), so it is the time of the last
    /// command prediction ran that switched to the weapon — <c>RunCommand</c>'s <c>weaponselect</c> (<c>prediction.cpp:903-910</c>),
    /// which <c>SelectItem</c> ignores for the weapon already held.
    /// </summary>
    /// <param name="commands">Every usercmd, in stream order.</param>
    /// <param name="acknowledged">The last command the packet's state includes.</param>
    /// <param name="activeWeapon">The active weapon's entity at the packet.</param>
    /// <param name="activeBefore">The active weapon's entity before a command ran, by its sequence; null when not known.</param>
    /// <param name="tickBase">The tick base of the command after <paramref name="acknowledged"/>.</param>
    /// <param name="intervalPerTick">The tick interval; each command run unpaused advances the tick base by one.</param>
    /// <param name="ranPaused">
    /// Whether a sequence last ran paused, which leaves the tick base where it was (`prediction.cpp:975-978`; B949); null for
    /// none.
    /// </param>
    /// <returns>When it deployed, or null when it did so earlier than <c>CanAirDash</c>'s 0.7 s could ask.</returns>
    /// <remarks>*Interpolated:* a switch is taken to succeed — <c>Weapon_Switch</c> can refuse on <c>CanHolster</c>/<c>CanDeploy</c>.</remarks>
    internal static float? LastDeployTime(
        IReadOnlyList<RecordedUserCommand> commands,
        int acknowledged,
        int activeWeapon,
        Func<int, int?> activeBefore,
        int tickBase,
        float intervalPerTick,
        Func<int, bool>? ranPaused = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(activeBefore);

        int window = (int)MathF.Ceiling(AtomizerDeployWindow / intervalPerTick);

        // The ticks from each command to the one after the acknowledgement: one per sequence between that ran unpaused.
        int behind = 0;
        int next = acknowledged + 1;

        // Bounded in unpaused ticks by the window. Paused ticks are bounded by the list itself: on the host it is the
        // ring's MULTIPLAYER_BACKUP commands, and on the timeline nothing is paused (ranPaused is null).
        for (int index = FirstAfter(commands, acknowledged) - 1; index >= 0; index--)
        {
            RecordedUserCommand command = commands[index];
            for (int sequence = next - 1; sequence >= command.Sequence && behind <= window; sequence--)
            {
                behind += ranPaused?.Invoke(sequence) == true ? 0 : 1;
            }

            next = command.Sequence;

            if (behind > window)
            {
                break;
            }

            if (command.Command.WeaponSelect == activeWeapon && activeBefore(command.Sequence) is { } held && held != activeWeapon)
            {
                // The curtime that command ran at, one multiply of its tick base (`prediction.cpp:894`), never a float
                // subtraction from a later one, which rounds differently at a long-running server's tick base.
                return (tickBase - behind) * intervalPerTick;
            }
        }

        return null;
    }

    /// <summary>The Atomizer's <c>flTimeSinceDeploy &lt; 0.7f</c> (<c>tf_player_shared.cpp:12871</c>).</summary>
    private const float AtomizerDeployWindow = 0.7f;

    /// <summary>The recorder's predicted <c>m_vecVelocity</c> at a moment of playback.</summary>
    /// <param name="tick">The playback position.</param>
    /// <returns>
    /// The velocity, or null when prediction has nothing to add or cannot run: every command read is already in the
    /// last packet, no map, the recorder not alive, or a move this port declines.
    /// </returns>
    public (float X, float Y, float Z)? VelocityAt(double tick) => MotionAt(tick)?.Velocity;

    /// <summary>
    /// The commands and packet acknowledgements prediction reads (D283 group E): the host's, as read, where it is given
    /// one; the timeline's lists, the control, otherwise.
    /// </summary>
    private Inputs Read(CommandBuffer? input) =>
        input is null
            ? new(_timeline.UserCommands, _timeline.PacketAcknowledgements, null)
            : new(input.Commands, input.Packets, input);

    /// <summary>What prediction reads: the commands, the packets' acknowledgements, and the host's ring when there is one.</summary>
    /// <param name="Commands">The usercmds held, in sequence order.</param>
    /// <param name="Packets">The packets' ticks and acknowledgements, in read order.</param>
    /// <param name="Buffer">The host's ring, asked as `PerformPrediction` asks `GetUserCmd`; null for the timeline's lists.</param>
    private readonly record struct Inputs(
        IReadOnlyList<RecordedUserCommand> Commands, IReadOnlyList<(int Tick, int Acknowledged)> Packets, CommandBuffer? Buffer)
    {
        /// <summary>The commands prediction re-runs past an acknowledgement, by now.</summary>
        public IReadOnlyList<RecordedUserCommand> Queued(int acknowledged, int tick) =>
            Buffer is { } ring ? RecorderPrediction.Pending(ring, acknowledged) : RecorderPrediction.Pending(Commands, acknowledged, tick);
    }

    /// <summary>The recorder's predicted velocity and ground at a moment of playback (B768); null as for <see cref="VelocityAt"/>.</summary>
    /// <param name="tick">The playback position.</param>
    /// <param name="input">The landed host's inputs; null reads the timeline's.</param>
    /// <returns>What movement left him with, or null when prediction has nothing to add or cannot run.</returns>
    public PredictedMotion? MotionAt(double tick, CommandBuffer? input = null)
    {
        // The same tick from the same inputs, unchanged since: a restored or rebuilt host, or the timeline in its place,
        // is asked again.
        if (BitConverter.DoubleToInt64Bits(tick) == BitConverter.DoubleToInt64Bits(_askedTick) &&
            ReferenceEquals(input, _askedInput) && (input?.Version ?? 0) == _askedVersion)
        {
            return _answer;
        }

        if (tick < _askedTick)
        {
            _predictedThrough = null;
        }

        _askedTick = tick;
        (_askedInput, _askedVersion) = (input, input?.Version ?? 0);
        _landings.Clear();
        _lastPending = null;
        _answer = Predict((int)Math.Floor(tick), Read(input));

        return _answer;
    }

    /// <summary><see cref="VelocityAt"/>'s answer for a whole tick, asked without touching its cache or its landings.</summary>
    /// <param name="tick">The whole playback tick; every fraction of it predicts the same.</param>
    /// <param name="input">The landed host's inputs; null reads the timeline's.</param>
    /// <returns>The velocity, or null as for <see cref="VelocityAt"/>.</returns>
    /// <remarks>For the seek scan (D233), which asks earlier ticks between two frames and must not reset this frame's.</remarks>
    public (float X, float Y, float Z)? VelocityThrough(int tick, CommandBuffer? input = null)
    {
        Inputs read = Read(input);
        return LastPacket(read.Packets, tick) is { } packet ? PredictFrom(packet, tick, null, null, read, null, TimelineGlobals)?.Velocity : null;
    }

    /// <summary>
    /// What prediction leaves on the recorder for the host (B862): every command read by <paramref name="tick"/> past the
    /// last packet, each with its origin and `curtime`, without touching <see cref="MotionAt"/>'s cache or its landings.
    /// </summary>
    /// <param name="tick">The whole tick the demo has read through.</param>
    /// <param name="input">The asking host's own inputs, as `CL_RunPrediction` reads `cl`; null reads the timeline's.</param>
    /// <returns>
    /// The frame; one with no command when every command read is acknowledged; null with no packet yet or where the port
    /// declines, as for <see cref="VelocityAt"/>.
    /// </returns>
    /// <param name="host">
    /// The asking host's `skipahead` for an outstanding count (<see cref="ClientEntityList.PredictionSkip"/>) and its
    /// `IsPaused()`, which decide each command's frame time (B949); null for the timeline's pause at <paramref name="tick"/>.
    /// </param>
    /// <remarks>A walk ahead's host asks from its own thread while the frame's asks from the view's, so the prediction is locked.</remarks>
    public PredictedFrame? FrameThrough(int tick, CommandBuffer? input = null, (Func<int, int> Skip, bool Paused)? host = null) =>
        Through(tick, input, host, TimelineGlobals);

    /// <summary>
    /// <see cref="FrameThrough(int, CommandBuffer?, ValueTuple{Func{int, int}, bool}?)"/> as a host's
    /// <see cref="ClientEntityList.LocalPrediction"/> asks it: the list's `skipahead`, `IsPaused()` (B949) and globals.
    /// </summary>
    /// <param name="tick">The whole tick the demo has read through.</param>
    /// <param name="input">The host's own inputs.</param>
    /// <param name="host">The host's entity list.</param>
    /// <returns>As the other overload.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public PredictedFrame? FrameThrough(int tick, CommandBuffer input, ClientEntityList host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Through(tick, input, (host.PredictionSkip, host.EnginePaused), new Globals(host.MaxClients, host.IntervalPerTick, host.FlagLayout, host));
    }

    private PredictedFrame? Through(int tick, CommandBuffer? input, (Func<int, int> Skip, bool Paused)? host, Globals globals)
    {
        Inputs read = Read(input);
        if (LastPacket(read.Packets, tick) is not { } packet)
        {
            return null;
        }

        // `outgoing_command − incoming_acknowledged` (`prediction.cpp:1448-1450`): the ring's last outgoing, or for the
        // timeline's lists the commands it reaches.
        IReadOnlyList<RecordedUserCommand> queued = read.Queued(packet.Acknowledged, tick);
        int outstanding = read.Buffer?.LastOutgoing is { } outgoing
            ? Math.Max(0, outgoing - packet.Acknowledged)
            : queued.Count;
        if (queued.Count == 0)
        {
            return new PredictedFrame([], outstanding);
        }

        // The engine restores the first `skipahead` commands from their slots, built at the pause they ran at, and runs
        // the rest at this frame's (`prediction.cpp:1434`, `:1714`; B949). We re-run all of them, so each at its own.
        Func<int, int, bool>? pausedAt = null;
        if (host is { } asking)
        {
            int skip = asking.Skip(outstanding);
            bool paused = asking.Paused;
            CommandBuffer? ring = read.Buffer;
            // A slot no prediction filled, or one read again since, holds no run: such a command runs at this frame's pause.
            pausedAt = (index, sequence) => index < skip && ring?.HasBeenPredicted(sequence) == true ? ring.RanPaused(sequence) : paused;
        }

        List<PredictedCommand> commands = [];
        return PredictFrom(packet, tick, null, commands, read, pausedAt, globals) is not null ? new PredictedFrame(commands, outstanding) : null;
    }

    /// <summary>
    /// The client globals prediction reads: `gpGlobals->maxClients`, `gpGlobals->interval_per_tick`, and the demo's
    /// `m_fFlags` list. A host's list answers them (D283 group G); the timeline answers them until it goes. With the host's
    /// list, whose local player is the entity prediction restores (step 3); null for the timeline's player.
    /// </summary>
    private readonly record struct Globals(int MaxClients, float IntervalPerTick, PlayerFlagLayout FlagLayout, ClientEntityList? Host = null);

    private Globals TimelineGlobals => new(_timeline.MaxClients, _timeline.IntervalPerTick, _timeline.FlagLayout);

    private PredictedMotion? Predict(int tick, Inputs read) =>
        LastPacket(read.Packets, tick) is { } packet ? PredictFrom(packet, tick, _landings, null, read, null, TimelineGlobals) : null;

    /// <summary>The velocity prediction reaches from one packet's state, over the timeline's lists.</summary>
    /// <param name="packet">The packet's tick and acknowledgement.</param>
    /// <param name="tick">The tick whose commands are read; later than the packet's for there to be any.</param>
    /// <returns>The velocity, or null as for <see cref="VelocityAt"/>.</returns>
    public (float X, float Y, float Z)? PredictFrom((int Tick, int Acknowledged) packet, int tick) =>
        PredictFrom(packet, tick, null, null, Read(null), null, TimelineGlobals)?.Velocity;

    /// <summary>The velocity prediction reaches from one packet's state, with every command read by a tick re-run on it.</summary>
    /// <param name="packet">The packet's tick and acknowledgement.</param>
    /// <param name="tick">The tick whose commands are read; later than the packet's for there to be any.</param>
    /// <returns>The velocity, or null as for <see cref="VelocityAt"/>.</returns>
    /// <param name="landings">Receives each command's landing; null for none. Also records the newest pending command.</param>
    /// <remarks>Public so the next packet can be compared with it: its state includes exactly these commands.</remarks>
    /// <param name="commands">Receives each command's latch (<see cref="FrameThrough(int, CommandBuffer, ClientEntityList)"/>); null for none.</param>
    /// <param name="read">The commands and acknowledgements read (<see cref="Read"/>).</param>
    /// <param name="pausedAt">
    /// Whether the command at an index, with a sequence, runs paused (<see cref="FrameThrough(int, CommandBuffer, ClientEntityList)"/>); null for the timeline's
    /// pause at <paramref name="tick"/>.
    /// </param>
    /// <param name="globals">`maxClients`, the interval and the flag list: the asking host's, or the timeline's.</param>
    private PredictedMotion? PredictFrom(
        (int Tick, int Acknowledged) packet,
        int tick,
        List<PredictedLanding>? landings,
        List<PredictedCommand>? commands,
        Inputs read,
        Func<int, int, bool>? pausedAt,
        Globals globals)
    {
        using System.Threading.Lock.Scope held = _gate.EnterScope();

        if ((globals.Host is { } hostList ? hostList.LocalPlayer : _timeline.RecorderEntityIndex) is not { } recorderIndex)
        {
            return null;
        }

        IReadOnlyList<RecordedUserCommand> pending = read.Queued(packet.Acknowledged, tick);

        if (pending.Count == 0 || _world() is not { } level)
        {
            return null;
        }

        if (landings is not null)
        {
            _lastPending = pending[^1].Sequence;
        }

        // The host's ask reads his client entity and his own `m_Providers`, in their order: `CAttributeManager`'s hooks walk
        // that list (`attribute_manager.cpp:224`, `:246`), so the items are the providers' (D295).
        RecorderInputs? inputs = null;
        ClientEntity? own = globals.Host?.Get(recorderIndex);
        if (globals.Host is { } host)
        {
            if (own is not null)
            {
                List<SceneItem> items = new(own.Providers.Count);
                foreach (int provider in own.Providers)
                {
                    if (host.Get(provider)?.Item is { } item)
                    {
                        items.Add(item);
                    }
                }

                inputs = RecorderInputs.From(own, host, items);
            }
        }
        else
        {
            foreach (ScenePlayer each in _timeline.PlayersAt(packet.Tick))
            {
                if (each.EntityIndex == recorderIndex)
                {
                    inputs = RecorderInputs.From(each);
                }
            }
        }

        if (inputs is not { IsAlive: true, MaxSpeed: not null } recorder)
        {
            return null;
        }

        AttributeHooks? hooks = Hooks?.Invoke();
        MovementWorld world;
        Func<int, Hooked?> hookedAt;
        if (globals.Host is { } entities)
        {
            // The host's own entities as they stand now (D283 group G).
            world = MovementWorld.At(entities, level, recorder);
            hookedAt = index => entities.Get(index) is { IsDormant: false, IsPlayer: true } player
                ? new Hooked(new Vector3(player.LocalOrigin.X, player.LocalOrigin.Y, player.LocalOrigin.Z), player.Flags, player.GrapplingHookTarget)
                : null;
        }
        else
        {
            if (!ReferenceEquals(_brushLevel, level))
            {
                _brushTracks = level.BrushModels is { } models ? MovementWorld.BrushTracks(_timeline.Props, models) : [];
                _brushLevel = level;
            }

            world = MovementWorld.At(_timeline, _brushTracks, level, packet.Tick, recorder);
            IReadOnlyList<ScenePlayer> players = _timeline.PlayersAt(packet.Tick);
            hookedAt = index => Find(players, index) is { } player
                ? new Hooked(new Vector3(player.X, player.Y, player.Z), player.Flags, player.GrapplingHookTarget)
                : null;
        }
        // The host's convars as read so far, as the engine's are global state (D283 group G); the timeline's at the tick.
        ServerConVars serverConVars = globals.Host is { } global ? global.ConVars ?? NoConVars : _timeline.ServerConVarsAt(tick);

        if (!ReferenceEquals(serverConVars, _convarsFrom))
        {
            _convars = MovementConVars.From(serverConVars);
            _convarsFrom = serverConVars;
        }

        TfGameMovement movement = new(world.Trace, _convars, globals.MaxClients)
        {
            Items = ItemsOf(recorder, hooks),
            GroundSurface = GroundSurface,

            // Without the eye height CheckWater cannot place its eye point; the networked water level then stands.
            PointContents = recorder.ViewOffsetZ is null || level.Leaves is not { } leaves
                ? null
                : point => leaves.ContentsAt(point.X, point.Y, point.Z),
        };
        PredictedPlayer player = Restore(recorder, globals.IntervalPerTick, packet.Tick);

        // m_isPassingThroughEnemies is the movement object's own and is not networked; the client carries it from the
        // last CheckStuck. *Interpolated:* the restore takes what that check would conclude here — inside an enemy or not.
        Vector3 maxs = new(24f, 24f, player.Ducked ? 62f : 82f);

        player.PassingThroughEnemies =
            world.Trace(player.Origin, player.Origin, new Vector3(-24f, -24f, 0f), maxs, MovementWorld.MaskPlayerSolid | EnemyContents(player.Team))
            is { StartSolid: true, BrushEntity: > 0 and int entity } && entity <= globals.MaxClients;

        // The movement modes' inputs (B450).
        int flags = recorder.Flags ?? 0;
        float packetTime = player.CurTime;

        // `CPrediction::Update` takes `m_bEnginePaused = engine->IsPaused()` (`prediction.cpp:1714`), and a command run
        // paused moves at a frame time of 0 (`:895`) and leaves his tick base where it was (`:975-978`; B949).
        bool timelinePaused = pausedAt is null && _timeline.ServerPausedAt(tick);
        bool[] paused = new bool[pending.Count];
        int lastTickBase = player.TickBase;
        for (int i = 0; i < pending.Count; i++)
        {
            paused[i] = pausedAt?.Invoke(i, pending[i].Sequence) ?? timelinePaused;
            lastTickBase += paused[i] ? 0 : 1;
        }

        // From the integer, never accumulated as a float, which drifts at a long-running server's tick base. It is the tick
        // base after the last command, one past the curtime that command ran at, as before B949: the fade check is this
        // port's own (no engine line), and whether it wants the last command's curtime is not settled.
        float lastCommandTime = lastTickBase * globals.IntervalPerTick;

        Func<int, bool>? ranPaused = read.Buffer is { } ring ? ring.RanPaused : null;

        // The host's player carries the active stun and StunMove's own state as the client does (D283 group G); the
        // timeline's reconstructs the stamp from its packets and declines where the fade is unknown.
        if (!TryGrapple(hookedAt, recorder, out GrapplingTarget? grapple))
        {
            return null;
        }

        bool stunActive = recorder.StunIndex is >= 0;
        (float ExpireTime, int Amount, int Flags) activeStun;
        if (own is not null)
        {
            // `GetStunFlags()` is 0 without an active stun (`tf_player_shared.h:570`).
            activeStun = stunActive ? own.ActiveStun : (own.ActiveStun.ExpireTime, own.ActiveStun.Amount, 0);
        }
        else if (StunExpireTime(packet.Tick, recorder) is { } reconstructed &&
            !StunFadeUnknown(packet.Tick, recorder, reconstructed, lastCommandTime))
        {
            activeStun = (reconstructed, recorder.MovementStunAmount ?? 0, recorder.StunFlags ?? 0);
        }
        else
        {
            return null;
        }

        // The host's weapon carries its own stamp, as the client's does (D283 group G); the timeline's ask rebuilds it.
        float? lastDeployTime = null;
        if (recorder.ActiveWeapon is { } active)
        {
            lastDeployTime = globals.Host is { } weapons
                ? weapons.Get(active)?.LastDeployTime
                : LastDeployTime(
                    read.Commands, packet.Acknowledged, active, sequence => ActiveBefore(read.Packets, sequence), player.TickBase,
                    globals.IntervalPerTick, ranPaused);
        }

        player = player with
        {
            ViewOffsetZ = recorder.ViewOffsetZ ?? 0f,
            WaterJumpUnknown = WaterJumping(flags, globals.FlagLayout),
            StunActive = stunActive,
            StunAmount = activeStun.Amount,
            StunFlags = recorder.StunFlags ?? 0,
            ActiveStunFlags = activeStun.Flags,
            StunExpireTime = activeStun.ExpireTime,
            ActiveWeaponIsMinigun = recorder.WeaponClass == "CTFMinigun",
            HasTheFlag = recorder.HasTheFlag,
            AllowMoveDuringTaunt = recorder.AllowMoveDuringTaunt,
            TauntMovement = TauntMovementOf(recorder, hooks),
            CurrentTauntMoveSpeed = recorder.CurrentTauntMoveSpeed ?? 0f,
            VehicleReverseTime = recorder.VehicleReverseTime ?? float.MaxValue,
            GrapplingHook = grapple,
            IsLoser = globals.Host is { } ruled
                ? IsLoserOn(ruled.GameRules, serverConVars, recorder)
                : IsLoserAt(_timeline, recorder, packet.Tick, tick),
            LastDeployTime = lastDeployTime,
        };

        if (own is not null)
        {
            // `StunMove`'s own members, which prediction does not restore: as the last run left them.
            player.StunLerpTarget = own.StunLerpTarget;
            player.LastMovementStunChange = own.LastMovementStunChange;
            player.StunNeedsFadeOut = own.StunNeedsFadeOut;
        }
        else
        {
            // A stun already running when the packet arrived was seen by every earlier prediction: its lerp target is set.
            player.StunLerpTarget = player.StunActive && player.StunExpireTime > packetTime
                ? Math.Clamp(player.StunAmount, 0, 255) / 255f
                : 0f;
        }

        bool first = true;

        for (int index = 0; index < pending.Count; index++)
        {
            RecordedUserCommand command = pending[index];
            float frametime = paused[index] ? 0f : globals.IntervalPerTick;

            // `curtime` as the command runs, set from `m_nTickBase` before it (`prediction.cpp:894`, `:1635`): its latch's time.
            int tickBase = player.TickBase;
            player.CurTime = tickBase * globals.IntervalPerTick;

            // RunCommand's weapon selection, before the movement (prediction.cpp:903-910); Deploy stamps the time.
            if (command.Command.WeaponSelect is not 0 and int selected && selected != recorder.ActiveWeapon &&
                recorder.Items?.FirstOrDefault(item => item.IsWeapon && item.EntityIndex == selected) is { } weapon)
            {
                recorder = recorder with { ActiveWeapon = selected };
                movement.Items = ItemsOf(recorder, hooks);
                player.ActiveWeaponFiring = IsFiring(weapon);
                player.LastDeployTime = player.CurTime;
                if (globals.Host?.Get(selected) is { } deployed)
                {
                    deployed.LastDeployTime = player.CurTime;
                }
            }

            if (!movement.ProcessMovement(ref player, command.Command, globals.IntervalPerTick, frametime, first, command.Sequence))
            {
                return null;
            }

            PredictedCommand ran = new(
                tickBase, (player.Origin.X, player.Origin.Y, player.Origin.Z), command.Sequence,
                (player.Velocity.X, player.Velocity.Y, player.Velocity.Z), command.Command, paused[index]);
            player.TickBase = ran.TickBaseAfter;
            commands?.Add(ran);

            if (movement.LandingVolume is { } volume)
            {
                landings?.Add(new PredictedLanding(command.Sequence, volume, player.Origin, player.Surface));
            }

            first = false;
        }

        if (own is not null)
        {
            own.StunLerpTarget = player.StunLerpTarget;
            own.LastMovementStunChange = player.LastMovementStunChange;
            own.StunNeedsFadeOut = player.StunNeedsFadeOut;
        }

        return new PredictedMotion((player.Velocity.X, player.Velocity.Y, player.Velocity.Z), player.OnGround);
    }

    /// <summary>
    /// <c>m_Shared.IsLoser()</c> as the packet path sets <see cref="PredictedPlayer.IsLoser"/>: the game rules at the packet,
    /// the server's ConVars at the command tick (as <c>PredictFrom</c> reads them); the rule is <see cref="LoserState.IsLoser"/>.
    /// </summary>
    /// <param name="timeline">The demo's timeline.</param>
    /// <param name="recorder">The recorder.</param>
    /// <param name="packetTick">The packet's tick, for the game rules.</param>
    /// <param name="commandTick">The tick whose commands are read, for the ConVars; `tf_always_loser` is `GetBool`'s (B823).</param>
    /// <returns>Whether the recorder is a loser.</returns>
    /// <remarks>One step, so the packet path's wiring — which ConVars, which ticks — has a test (B823 review 4, Fable).</remarks>
    internal static bool IsLoserAt(DemoTimeline timeline, RecorderInputs recorder, int packetTick, int commandTick) =>
        IsLoser(
            timeline.ServerConVarsAt(commandTick),
            timeline.RulesAt(packetTick).IsMatchTypeCompetitive,
            timeline.RoundStateAt(packetTick),
            timeline.RulesAt(packetTick).WinningTeam,
            recorder);

    /// <summary>
    /// <c>m_Shared.IsLoser()</c> as the host's prediction asks it (D283 group G): the host's game rules and convars as read
    /// so far, which are the client's globals when prediction runs. No proxy is the engine's null <c>TFGameRules()</c>.
    /// </summary>
    /// <param name="rules">The host's game rules.</param>
    /// <param name="conVars">The host's convars.</param>
    /// <param name="recorder">The recorder.</param>
    /// <returns>Whether the recorder is a loser.</returns>
    internal static bool IsLoserOn(GameRulesState rules, ServerConVars conVars, RecorderInputs recorder) =>
        IsLoser(
            conVars,
            SceneGameRules.MatchTypeCompetitive(rules.MatchGroup),
            rules.Exists ? rules.RoundState : null,
            rules.WinningTeam,
            recorder);

    private static bool IsLoser(ServerConVars conVars, bool matchTypeCompetitive, int? roundState, int? winningTeam, RecorderInputs recorder) =>
        LoserState.IsLoser(
            alwaysLoser: conVars.GetBool(LoserState.AlwaysLoserConVar),
            matchTypeCompetitive: matchTypeCompetitive,
            roundState: roundState,
            winningTeam: winningTeam,
            team: recorder.Team,
            playerClass: recorder.PlayerClass,
            conditions: recorder.Conditions,
            disguiseTeam: recorder.DisguiseTeam,
            stunIndex: recorder.StunIndex,
            stunFlags: recorder.StunFlags);

    /// <summary>
    /// The recorder's <c>m_hActiveWeapon</c> before a command ran: as of the last packet that did not yet include it.
    /// </summary>
    private int? ActiveBefore(IReadOnlyList<(int Tick, int Acknowledged)> packets, int sequence)
    {
        int low = 0;
        int high = packets.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (packets[middle].Acknowledged < sequence)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low > 0 && _timeline.RecorderEntityIndex is { } recorder
            ? Find(_timeline.PlayersAt(packets[low - 1].Tick), recorder)?.ActiveWeapon
            : null;
    }

    private static int EnemyContents(int? team) => team switch
    {
        2 => MovementWorld.ContentsBlueTeam,
        3 => MovementWorld.ContentsRedTeam,
        _ => 0,
    };

    /// <summary>
    /// The recorder's last networked state as <c>CPrediction::_Update</c> restores it: position, velocity, flags, and
    /// <c>DT_Local</c>'s duck and jump state where the demo carries it.
    /// </summary>
    /// <param name="recorder">The recorder at the packet.</param>
    /// <param name="intervalPerTick">The tick interval.</param>
    /// <param name="packetTick">The packet's tick, <c>curtime</c>'s fallback when <c>m_nTickBase</c> is unsent.</param>
    /// <returns>The player prediction starts from.</returns>
    internal static PredictedPlayer Restore(RecorderInputs recorder, float intervalPerTick, int packetTick)
    {
        int flags = recorder.Flags ?? 0;
        (float X, float Y, float Z) velocity = recorder.Velocity ?? default;
        bool flDucking = (flags & DuckingFlag) != 0;

        PredictedPlayer player = new()
        {
            Origin = new Vector3(recorder.X, recorder.Y, recorder.Z),
            Velocity = new Vector3(velocity.X, velocity.Y, velocity.Z),
            OnGround = (flags & OnGroundFlag) != 0,
            Ducked = flDucking,
            FlDucking = flDucking,
            MaxSpeed = recorder.MaxSpeed ?? 0f,
            PlayerClass = recorder.PlayerClass ?? 0,
            Conditions = recorder.Conditions,
            PlayerState = recorder.PlayerState,
            WaterLevel = recorder.WaterLevel ?? 0,
            CurTime = packetTick * intervalPerTick,
            TickBase = packetTick,
            Team = recorder.Team,
            EntityIndex = recorder.EntityIndex,
            Gravity = recorder.Gravity,
            HypeMeter = recorder.HypeMeter ?? 0f,
            OwnsPepBrawlerBlaster = recorder.Items?.Any(item => item is { IsWeapon: true, ClassName: "CTFPEPBrawlerBlaster" }) ?? false,
            ActiveWeaponFiring = IsFiring(recorder.ActiveWeaponItem()),

            // m_pSurfaceData is client state from the last prediction, not networked. *Interpolated:* none, so the first
            // command's CheckParameters reads a speed factor of 1 until CategorizePosition finds the ground.
        };

        if (recorder.Movement is not { } local)
        {
            return player;
        }

        return player with
        {
            Ducked = local.Ducked,
            Ducking = local.Ducking,
            InDuckJump = local.InDuckJump,
            DuckTime = local.DuckTime,
            DuckJumpTime = local.DuckJumpTime,
            JumpTime = local.JumpTime,
            FallVelocity = local.FallVelocity,
            AllowAutoMovement = local.AllowAutoMovement,
            BaseVelocity = new Vector3(local.BaseVelocity.X, local.BaseVelocity.Y, local.BaseVelocity.Z),
            AirDash = local.AirDash,
            AirDucked = local.AirDucked,
            DuckTimer = local.DuckTimer,
            CurTime = local.TickBase is { } tickBase ? tickBase * intervalPerTick : player.CurTime,
            TickBase = local.TickBase ?? player.TickBase,
        };
    }

    /// <summary><c>FL_ONGROUND</c> and <c>FL_DUCKING</c> (<c>const.h:148-149</c>), the two bits every era agrees on.</summary>
    private const int OnGroundFlag = 1 << 0;
    private const int DuckingFlag = 1 << 1;

    /// <summary>Whether <c>FL_WATERJUMP</c> is set, in the demo's own flag list (<see cref="PlayerFlagLayout"/>).</summary>
    /// <param name="flags">The recorder's <c>m_fFlags</c>.</param>
    /// <param name="layout">The demo's list.</param>
    /// <returns>Whether it is.</returns>
    internal static bool WaterJumping(int flags, PlayerFlagLayout layout) => (flags & layout.WaterJump) != 0;

    private const int CondStunned = 15;
    private const int StunMovement = 1 << 0;
    private const int StunControls = 1 << 1;

    /// <summary><c>CONTROL_STUN_ANIM_TIME</c> (<c>tf_player_shared.h:202</c>).</summary>
    private const float ControlStunAnimTime = 1.5f;

    /// <summary><c>StunMove</c>'s fade out: <c>RemapValClamped( dt, 0.2, 0.0, … )</c> (<c>tf_gamemovement.cpp:594</c>).</summary>
    private const float StunFadeSeconds = 0.2f;

    /// <summary>
    /// <c>GetGrapplingHookTarget()</c> resolved; false when the hook's target is one this class cannot place — a hook
    /// projectile, whose position the timeline does not hand it (B450) — so prediction declines.
    /// </summary>
    private static bool TryGrapple(Func<int, Hooked?> players, RecorderInputs recorder, out GrapplingTarget? target)
    {
        target = null;

        if (recorder.GrapplingHookTarget is not { } slot)
        {
            return true;
        }

        if (players(slot) is not { } hooked)
        {
            return false;
        }

        Vector3 center = hooked.Center;
        Vector3? direction = null;

        if (hooked.Target is { } theirs)
        {
            if (players(theirs) is not { } theirTarget)
            {
                return false;
            }

            Vector3 toward = theirTarget.Center - center;
            direction = toward.LengthSquared() > 0f ? Vector3.Normalize(toward) : Vector3.Zero;
        }

        target = new GrapplingTarget(center, hooked.Origin, IsPlayer: true, direction);
        return true;
    }

    /// <summary>A player a grappling hook can hold: his origin, <c>m_fFlags</c> and his own hook's target.</summary>
    private readonly record struct Hooked(Vector3 Origin, int? Flags, int? Target)
    {
        /// <summary><c>WorldSpaceCenter()</c>: the middle of his standing or ducked hull.</summary>
        public Vector3 Center => Origin + new Vector3(0f, 0f, PlayerHull.CenterHeight(Flags));
    }

    private static ScenePlayer? Find(IReadOnlyList<ScenePlayer> players, int entityIndex)
    {
        foreach (ScenePlayer each in players)
        {
            if (each.EntityIndex == entityIndex)
            {
                return each;
            }
        }

        return null;
    }

    private static bool MovementStunned(int? stunIndex, PlayerConditions conditions, int? stunFlags) =>
        stunIndex is >= 0 && conditions.Has(CondStunned) && ((stunFlags ?? 0) & StunMovement) != 0;

    private static bool MovementStunned(RecorderInputs player) => MovementStunned(player.StunIndex, player.Conditions, player.StunFlags);

    /// <summary>
    /// <c>m_flStunEnd</c>: the client's curtime when <c>m_iMovementStunParity</c> last changed plus
    /// <c>m_flMovementStunTime</c>, and <c>CONTROL_STUN_ANIM_TIME</c> for a control stun (<c>tf_player_shared.cpp:1440-1449</c>).
    /// The change is found by walking back through the packets; zero when no movement stun is running.
    /// </summary>
    /// <remarks>
    /// *Interpolated:* the client's clock on receiving a packet is taken as the packet's tick, and the control stun's
    /// animation as not yet started (<c>m_iStunAnimState</c> is the client's own).
    /// </remarks>
    private float? StunExpireTime(int packetTick, RecorderInputs recorder)
    {
        if (!MovementStunned(recorder))
        {
            return 0f;
        }

        if (recorder.MovementStunTime is not { } duration || recorder.MovementStunParity is not { } parity)
        {
            return null;
        }

        float extra = ((recorder.StunFlags ?? 0) & StunControls) != 0 ? ControlStunAnimTime : 0f;
        int limit = packetTick - (int)MathF.Ceiling((duration + extra) / _timeline.IntervalPerTick) - 1;

        // The timeline's path only: the host's player carries the stamp (ClientEntityList.StunDataChanged).
        IReadOnlyList<(int Tick, int Acknowledged)> packets = _timeline.PacketAcknowledgements;
        int changed = packetTick;

        for (int index = packets.Count - 1; index >= 0; index--)
        {
            int tick = packets[index].Tick;

            if (tick > packetTick)
            {
                continue;
            }

            if (tick < limit)
            {
                // Older than the stun could be: it expired before this packet.
                break;
            }

            if (Find(_timeline.PlayersAt(tick), recorder.EntityIndex) is not { } then || then.MovementStunParity != parity)
            {
                break;
            }

            changed = tick;
        }

        return (changed * _timeline.IntervalPerTick) + duration + extra;
    }

    /// <summary>
    /// Whether <c>StunMove</c>'s fade out may be running: its start is client state no packet carries, set by whichever
    /// prediction first saw the stun end — so prediction declines inside the fade's 0.2 seconds.
    /// </summary>
    private bool StunFadeUnknown(int packetTick, RecorderInputs recorder, float expireTime, float lastCommandTime)
    {
        if (MovementStunned(recorder))
        {
            return expireTime < lastCommandTime + StunFadeSeconds;
        }

        int before = packetTick - (int)MathF.Ceiling(StunFadeSeconds / _timeline.IntervalPerTick) - 1;

        return Find(_timeline.PlayersAt(before), recorder.EntityIndex) is { } earlier &&
            MovementStunned(earlier.StunIndex, earlier.Conditions, earlier.StunFlags);
    }

    /// <summary>
    /// The commands <c>PerformPrediction</c> runs: <c>incoming_acknowledged + i</c> from <c>i = 1</c>, read by now, in order,
    /// stopping past <c>outgoing_command</c>, once <c>i</c> reaches <c>MULTIPLAYER_BACKUP</c>, and where <c>GetUserCmd</c>
    /// answers NULL (<c>prediction.cpp:1611-1628</c>).
    /// </summary>
    /// <param name="commands">The usercmds held, in sequence order.</param>
    /// <param name="acknowledged">The last command the packet's state includes.</param>
    /// <param name="tick">The playback tick; a usercmd is read when playback reaches its tick.</param>
    /// <returns>The commands to re-run.</returns>
    /// <remarks>
    /// The timeline's lists, the control: "read by now" stands for `outgoing_command`, and the command read as each sequence
    /// for the slot `GetUserCmd` looks in.
    /// </remarks>
    public static IReadOnlyList<RecordedUserCommand> Pending(IReadOnlyList<RecordedUserCommand> commands, int acknowledged, int tick)
    {
        ArgumentNullException.ThrowIfNull(commands);

        List<RecordedUserCommand> pending = [];

        for (int index = FirstAfter(commands, acknowledged), i = 1;
            index < commands.Count && commands[index].Tick <= tick &&
            i < CommandBuffer.MultiplayerBackup && CommandBuffer.Holds(commands[index], acknowledged + i);
            index++, i++)
        {
            pending.Add(commands[index]);
        }

        return pending;
    }

    /// <summary>
    /// <c>PerformPrediction</c>'s loop over the host's ring (<c>prediction.cpp:1611-1628</c>): <c>incoming_acknowledged + i</c>
    /// from <c>i = 1</c>, stopping past <c>outgoing_command</c> (`lastoutgoingcommand`; nothing is choked in playback), once
    /// <c>i</c> reaches <c>MULTIPLAYER_BACKUP</c>, and where <c>GetUserCmd</c> answers NULL.
    /// </summary>
    /// <param name="ring">The host's commands.</param>
    /// <param name="acknowledged">The last command the packet's state includes.</param>
    /// <returns>The commands to re-run, in order.</returns>
    public static IReadOnlyList<RecordedUserCommand> Pending(CommandBuffer ring, int acknowledged)
    {
        ArgumentNullException.ThrowIfNull(ring);

        List<RecordedUserCommand> pending = [];

        for (int i = 1; (long)acknowledged + i <= (ring.LastOutgoing ?? long.MinValue) && i < CommandBuffer.MultiplayerBackup; i++)
        {
            if (ring.Get(acknowledged + i) is not { } command)
            {
                break;
            }

            // Run as `current_command` (prediction.cpp:1614), which a slot read as another sequence is not.
            pending.Add(command with { Sequence = acknowledged + i });
        }

        return pending;
    }

    /// <summary>The first command past the packet's sequence, found by bisection; usercmds rise in both.</summary>
    private static int FirstAfter(IReadOnlyList<RecordedUserCommand> commands, int acknowledged)
    {
        int low = 0;
        int high = commands.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (commands[middle].Sequence <= acknowledged)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static (int Tick, int Acknowledged)? LastPacket(IReadOnlyList<(int Tick, int Acknowledged)> packets, int tick)
    {
        int low = 0;
        int high = packets.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (packets[middle].Tick <= tick)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low == 0 ? null : packets[low - 1];
    }

}
