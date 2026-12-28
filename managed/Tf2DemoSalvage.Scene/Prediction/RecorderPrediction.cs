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
    private readonly Func<MapLevel?> _world;

    /// <summary>Guards the caches below: the host's walk ahead predicts on its own thread (<see cref="FrameThrough(int, CommandBuffer, ClientEntityList)"/>).</summary>
    private readonly System.Threading.Lock _gate = new();

    // The movement ConVars as of the tick predicted (B450), rebuilt only when a net_SetConVar has moved them.
    private ServerConVars? _convarsFrom;
    private MovementConVars _convars = MovementConVars.Defaults;

    /// <summary>Valve's defaults, for a host list no host has handed its convars.</summary>
    private static readonly ServerConVars NoConVars = new();

    /// <summary>
    /// Prediction against the map its world is read from. Everything else it reads is the asking host's: its commands,
    /// its entity list and its globals, as `CPrediction` reads the client's own (D283 group G).
    /// </summary>
    /// <param name="world">The loaded map, asked per frame because it is read on its own schedule; null for none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
    public RecorderPrediction(Func<MapLevel?> world)
    {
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
    /// *Interpolated:* the networked state stands for every command re-run (B1107). The client's <c>ItemPostFrame</c> moves it after each
    /// command's movement (<c>tf_weapon_flamethrower.cpp:536-657</c>), on ammo, spin-up and a muzzle trace this port does not run.
    /// </remarks>
    private static bool IsFiring(SceneItem? weapon) => weapon is { ClassName: "CTFFlameThrower", FlameThrowerState: 2 };

    /// <summary>
    /// What prediction leaves on the recorder for the host (B862), as a host's <see cref="ClientEntityList.LocalPrediction"/>
    /// asks it: every command in the host's ring past its last packet's acknowledgement, each with its origin and `curtime`,
    /// run with the list's `skipahead`, `IsPaused()` (B949) and globals.
    /// </summary>
    /// <param name="tick">The whole tick the demo has read through.</param>
    /// <param name="input">The host's own inputs, as `CL_RunPrediction` reads `cl`.</param>
    /// <param name="host">The host's entity list.</param>
    /// <returns>
    /// The frame; one with no command when every command read is acknowledged; null with no packet yet, or when prediction
    /// cannot run: no map, the recorder not alive, or a move this port declines.
    /// </returns>
    /// <remarks>A walk ahead's host asks from its own thread while the frame's asks from the view's, so the prediction is locked.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="host"/> is null.</exception>
    public PredictedFrame? FrameThrough(int tick, CommandBuffer input, ClientEntityList host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return FrameThrough(tick, input, host, host.PredictionSkip);
    }

    /// <summary><see cref="FrameThrough(int, CommandBuffer, ClientEntityList)"/> with `skipahead` given.</summary>
    /// <param name="tick">The whole tick the demo has read through.</param>
    /// <param name="input">The host's own inputs.</param>
    /// <param name="host">The host's entity list.</param>
    /// <param name="skipAhead">`skipahead` for an outstanding count: the list's own in production.</param>
    /// <returns>As the public overload.</returns>
    internal PredictedFrame? FrameThrough(int tick, CommandBuffer input, ClientEntityList host, Func<int, int> skipAhead)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(host);

        if (LastPacket(input.Packets, tick) is not { } packet)
        {
            return null;
        }

        // `outgoing_command − incoming_acknowledged` (`prediction.cpp:1448-1450`).
        IReadOnlyList<RecordedUserCommand> queued = Pending(input, packet.Acknowledged);
        int outstanding = input.LastOutgoing is { } outgoing ? Math.Max(0, outgoing - packet.Acknowledged) : queued.Count;
        if (queued.Count == 0)
        {
            return new PredictedFrame([], outstanding);
        }

        // The engine restores the first `skipahead` commands from their slots, built at the pause they ran at, and runs
        // the rest at this frame's (`prediction.cpp:1434`, `:1714`; B949). We re-run all of them, so each at its own.
        int skip = skipAhead(outstanding);
        bool paused = host.EnginePaused;
        // A slot no prediction filled, or one read again since, holds no run: such a command runs at this frame's pause.
        bool PausedAt(int index, int sequence) => index < skip && input.HasBeenPredicted(sequence) ? input.RanPaused(sequence) : paused;

        if (MovesFrom(packet, queued, PausedAt, host) is not { } next)
        {
            return null;
        }

        // The first is made now: a state it declines is declined whole.
        PredictedMoves moves = new(next);
        return moves.Reaches(0) ? new PredictedFrame(moves, outstanding) : null;
    }

    /// <summary>The host's pending commands' moves, from one packet's state as he has it now.</summary>
    /// <param name="packet">The packet's tick and acknowledgement.</param>
    /// <param name="pending">The commands to re-run, in order (<see cref="Pending(CommandBuffer, int)"/>).</param>
    /// <param name="pausedAt">Whether the command at an index, with a sequence, runs paused.</param>
    /// <param name="host">The host's entity list: its local player, entities, convars, rules and globals.</param>
    /// <returns>
    /// What makes each in order (<see cref="PredictedMoves"/>), which declines one this port cannot follow; or null as for
    /// <see cref="FrameThrough(int, CommandBuffer, ClientEntityList)"/>.
    /// </returns>
    private Func<int, PredictedCommand?>? MovesFrom(
        (int Tick, int Acknowledged) packet,
        IReadOnlyList<RecordedUserCommand> pending,
        Func<int, int, bool> pausedAt,
        ClientEntityList host)
    {
        using System.Threading.Lock.Scope held = _gate.EnterScope();

        if (_world() is not { } level || host.Get(host.LocalPlayer) is not { } own)
        {
            return null;
        }

        // His client entity and his own `m_Providers`, in their order: `CAttributeManager`'s hooks walk that list
        // (`attribute_manager.cpp:224`, `:246`), so the items are the providers' (D295).
        List<SceneItem> items = new(own.Providers.Count);
        foreach (int provider in own.Providers)
        {
            if (host.Get(provider)?.Item is { } item)
            {
                items.Add(item);
            }
        }

        if (RecorderInputs.From(own, host, items) is not { IsAlive: true, MaxSpeed: not null } recorder)
        {
            return null;
        }

        AttributeHooks? hooks = Hooks?.Invoke();

        // The host's own entities as they stand now (D283 group G).
        MovementWorld world = MovementWorld.At(host, level, recorder);
        Hooked? HookedAt(int index) => host.Get(index) is { IsDormant: false, IsPlayer: true } player
            ? new Hooked(new Vector3(player.LocalOrigin.X, player.LocalOrigin.Y, player.LocalOrigin.Z), player.Flags, player.GrapplingHookTarget)
            : null;

        // The host's convars as read so far, as the engine's are global state (D283 group G).
        ServerConVars serverConVars = host.ConVars ?? NoConVars;

        if (!ReferenceEquals(serverConVars, _convarsFrom))
        {
            _convars = MovementConVars.From(serverConVars);
            _convarsFrom = serverConVars;
        }

        TfGameMovement movement = new(world.Trace, _convars, host.MaxClients)
        {
            Items = ItemsOf(recorder, hooks),
            GroundSurface = GroundSurface,

            // Without the eye height CheckWater cannot place its eye point; the networked water level then stands.
            PointContents = recorder.ViewOffsetZ is not null && BrushWater.Now(level, host) is { } contents
                ? point => contents(point.X, point.Y, point.Z)
                : null,
        };
        PredictedPlayer player = Restore(recorder, host.IntervalPerTick, packet.Tick);

        // m_isPassingThroughEnemies is the movement object's own and is not networked; the client carries it from the
        // last CheckStuck. *Interpolated:* the restore takes what that check would conclude here — inside an enemy or not.
        Vector3 maxs = new Vector3(24f, 24f, player.Ducked ? 62f : 82f) * own.ModelScale;

        player.PassingThroughEnemies =
            world.Trace(player.Origin, player.Origin, new Vector3(-24f, -24f, 0f) * own.ModelScale, maxs, MovementWorld.MaskPlayerSolid | EnemyContents(player.Team))
            is { StartSolid: true, BrushEntity: > 0 and int entity } && entity <= host.MaxClients;

        // The movement modes' inputs (B450).
        int flags = recorder.Flags ?? 0;

        // `CPrediction::Update` takes `m_bEnginePaused = engine->IsPaused()` (`prediction.cpp:1714`), and a command run
        // paused moves at a frame time of 0 (`:895`) and leaves his tick base where it was (`:975-978`; B949).
        bool[] paused = new bool[pending.Count];
        for (int i = 0; i < pending.Count; i++)
        {
            paused[i] = pausedAt(i, pending[i].Sequence);
        }

        if (!TryGrapple(HookedAt, recorder, out GrapplingTarget? grapple))
        {
            return null;
        }

        // The host's player carries the active stun and StunMove's own state as the client does (D283 group G).
        // `GetStunFlags()` is 0 without an active stun (`tf_player_shared.h:570`).
        bool stunActive = recorder.StunIndex is >= 0;
        (float ExpireTime, int Amount, int Flags) activeStun = stunActive ? own.ActiveStun : (own.ActiveStun.ExpireTime, own.ActiveStun.Amount, 0);

        player = player with
        {
            // Unsent, his class's: the shots start there, and nothing takes it for his (`ClientEntityList.Moved`).
            ViewOffsetZ = recorder.ViewOffsetZ ??
                ((player.Ducked ? PlayerEye.Ducking(player.PlayerClass) : PlayerEye.Standing(player.PlayerClass)) * own.ModelScale),
            ModelScale = own.ModelScale,
            MatchSummary = host.GameRules.ShowMatchSummary,
            WaterJumpUnknown = WaterJumping(flags, host.FlagLayout),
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
            IsLoser = IsLoserOn(host.GameRules, serverConVars, recorder),

            // The host's weapon carries its own stamp, as the client's does (D283 group G).
            LastDeployTime = recorder.ActiveWeapon is { } active ? host.Get(active)?.LastDeployTime : null,
        };

        player.Jumping = own.PlayerNetworked.Jumping;

        // `StunMove`'s own members, which prediction does not restore: as the last run left them.
        player.StunLerpTarget = own.StunLerpTarget;
        player.LastMovementStunChange = own.LastMovementStunChange;
        player.StunNeedsFadeOut = own.StunNeedsFadeOut;

        return index =>
        {
            if (index >= pending.Count)
            {
                return null;
            }

            using System.Threading.Lock.Scope held = _gate.EnterScope();

            // The weapons of the command before ran after its move (`RunCommand`, `prediction.cpp:925-961`): this one starts from both.
            if (host.LocalAfter(index - 1) is { } left)
            {
                TakeUp(ref player, left, own.ActiveStun);
            }

            RecordedUserCommand command = pending[index];
            float frametime = paused[index] ? 0f : host.IntervalPerTick;

            // `curtime` as the command runs, set from `m_nTickBase` before it (`prediction.cpp:894`, `:1635`): its latch's time.
            int tickBase = player.TickBase;
            player.CurTime = tickBase * host.IntervalPerTick;

            // RunCommand's weapon selection, before the movement (prediction.cpp:903-910); Deploy stamps the time.
            if (command.Command.WeaponSelect is not 0 and int selected && selected != recorder.ActiveWeapon &&
                recorder.Items?.FirstOrDefault(item => item.IsWeapon && item.EntityIndex == selected) is { } weapon)
            {
                recorder = recorder with { ActiveWeapon = selected };
                movement.Items = ItemsOf(recorder, hooks);
                player.ActiveWeaponFiring = IsFiring(weapon);
                player.LastDeployTime = player.CurTime;
                if (host.Get(selected) is { } deployed)
                {
                    deployed.LastDeployTime = player.CurTime;
                }
            }

            if (!movement.ProcessMovement(ref player, command.Command, host.IntervalPerTick, frametime, index == 0, command.Sequence))
            {
                return null;
            }

            PredictedCommand ran = new(
                tickBase, (player.Origin.X, player.Origin.Y, player.Origin.Z), command.Sequence,
                (player.Velocity.X, player.Velocity.Y, player.Velocity.Z), command.Command, paused[index])
            {
                Landing = movement.LandingVolume is { } landed ? (landed, player.Surface?.Name) : null,
                OnGround = player.OnGround,
                EyeHeight = player.ViewOffsetZ,
                LandingPunchRoll = movement.LandingPunchRoll,
                Conditions = player.Conditions,
                Jumping = player.Jumping,
                TauntYaw = movement.TauntYaw,
                VehicleLeanAccel = movement.VehicleLeanAccel,
                TauntMoveSpeed = player.CurrentTauntMoveSpeed,
                KartSounds = movement.KartSounds,
                KartImpact = movement.KartImpact,
            };
            player.TickBase = ran.TickBaseAfter;
            own.StunLerpTarget = player.StunLerpTarget;
            own.LastMovementStunChange = player.LastMovementStunChange;
            own.StunNeedsFadeOut = player.StunNeedsFadeOut;
            return ran;
        };
    }

    /// <summary>What the last command left on the client's player, onto the mover: a weapon may have written each.</summary>
    /// <param name="player">The mover.</param>
    /// <param name="left">What it left.</param>
    /// <param name="stun">`m_ActiveStunInfo`, which prediction does not restore.</param>
    private static void TakeUp(ref PredictedPlayer player, PredictedAfter left, (float ExpireTime, int Amount, int Flags) stun)
    {
        player.Origin = new Vector3(left.Origin.X, left.Origin.Y, left.Origin.Z);
        player.Velocity = new Vector3(left.Velocity.X, left.Velocity.Y, left.Velocity.Z);
        player.OnGround = left.OnGround;
        player.Conditions = left.Conditions;
        player.StunActive = left.Stunned;
        (player.StunExpireTime, player.StunAmount, player.ActiveStunFlags) = left.Stunned ? stun : (stun.ExpireTime, stun.Amount, 0);
    }

    /// <summary>
    /// <c>m_Shared.IsLoser()</c> as the host's prediction asks it (D283 group G): the host's game rules and convars as read
    /// so far, which are the client's globals when prediction runs. No proxy is the engine's null <c>TFGameRules()</c>.
    /// </summary>
    /// <param name="rules">The host's game rules.</param>
    /// <param name="conVars">The host's convars.</param>
    /// <param name="recorder">The recorder.</param>
    /// <returns>Whether the recorder is a loser.</returns>
    internal static bool IsLoserOn(GameRulesState rules, ServerConVars conVars, RecorderInputs recorder) =>
        LoserState.IsLoser(
            alwaysLoser: conVars.GetBool(LoserState.AlwaysLoserConVar),
            matchTypeCompetitive: SceneGameRules.MatchTypeCompetitive(rules.MatchGroup),
            roundState: rules.Exists ? rules.RoundState : null,
            winningTeam: rules.WinningTeam,
            team: recorder.Team,
            playerClass: recorder.PlayerClass,
            conditions: recorder.Conditions,
            disguiseTeam: recorder.DisguiseTeam,
            stunIndex: recorder.StunIndex,
            stunFlags: recorder.StunFlags);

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

    /// <summary>
    /// <c>GetGrapplingHookTarget()</c> resolved; false when the hook's target is one this class cannot place — a hook
    /// projectile, whose position the host does not hand it (B450) — so prediction declines.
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
