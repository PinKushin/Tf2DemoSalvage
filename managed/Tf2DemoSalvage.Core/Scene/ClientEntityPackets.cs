using System;
using System.Collections.Generic;
using System.Numerics;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// `CL_ProcessPacketEntities` for <see cref="ClientEntityList"/> (D283 subscriber 2): a packet's applied entities written
/// into the client entities in two phases, every `PreDataUpdate` and receive first, then every `PostDataUpdate`
/// (`iclientnetworkable.h:68-69`; B873 review 4, item 1).
/// </summary>
/// <param name="list">The client entities.</param>
/// <param name="boneMerged">
/// `IsEffectActive( EF_BONEMERGE )`: the wire's bit or the class's own `Spawn` (<see cref="EntityState.IsBoneMerged"/>'s
/// other half), which only the caller's schema can answer.
/// </param>
/// <param name="animating">Whether a class is a `C_BaseAnimating`: its send table descends from `DT_BaseAnimating`.</param>
/// <param name="models">The model precache, which names each `m_nModelIndex`; null for none.</param>
/// <param name="protocol">The network protocol, which says how a model index is packed (<see cref="ModelPrecache.Unpack"/>).</param>
/// <param name="player">Whether a class is a `C_BasePlayer`: its send table descends from `DT_BasePlayer`.</param>
/// <param name="viewModel">
/// Whether a class is a `C_BaseViewModel`, whose constructor sets `ENTCLIENTFLAG_ALWAYS_INTERPOLATE`: its send table descends
/// from `DT_BaseViewModel`.
/// </param>
/// <param name="projectile">Which TF2 projectile base a class descends from (<see cref="ProjectileKind"/>).</param>
/// <param name="arrow">Which arrow class a class descends from (<see cref="ArrowFamily"/>).</param>
/// <param name="scenes">The <c>Scenes</c> table, which names a scene entity's file.</param>
/// <param name="tfWeapon">Whether a class is a `C_TFWeaponBase`: its send table descends from `DT_TFWeaponBase`.</param>
/// <param name="reloadsSingly">Whether a TF weapon class's constructor sets `m_bReloadsSingly`.</param>
/// <remarks>
/// Holds objects rather than callbacks into its host, so a copy of the host (D283 step 4's snapshot) reads its own copies.
/// `TICK_INTERVAL`, which turns a received tick into `m_flSimulationTime`'s seconds, is the table's clock's, read at each
/// packet since `svc_ServerInfo` may set it after the list is made.
/// </remarks>
public sealed class ClientEntityPackets(
    ClientEntityList list,
    Func<EntityState, bool> boneMerged,
    Func<EntityState, bool>? animating = null,
    ModelPrecache? models = null,
    int protocol = 0,
    Func<EntityState, bool>? player = null,
    Func<EntityState, bool>? viewModel = null,
    Func<EntityState, ProjectileKind>? projectile = null,
    Func<EntityState, ArrowFamily>? arrow = null,
    ScenePrecache? scenes = null,
    Func<EntityState, bool>? tfWeapon = null,
    Func<EntityState, bool>? reloadsSingly = null)
{
    /// <summary>`kRenderFxRagdoll` (`const.h:393`).</summary>
    private const int RenderFxRagdoll = 23;

    /// <summary>`MOVETYPE_NONE`.</summary>
    private const int MoveTypeNone = 0;

    /// <summary>The class `tf_gamerules` networks as, whose table carries `DT_TFGameRules` (`tf_gamerules.cpp`).</summary>
    private const string GameRulesProxyClass = "CTFGameRulesProxy";

    private readonly List<(ClientEntity Entity, bool Created, EntityState State, IReadOnlyList<DecodedProperty> Received)> _written = [];
    private readonly HashSet<int> _mentioned = [];
    private readonly List<(ClientEntity Entity, int? Parent)> _unchanged = [];

    /// <summary>
    /// The entities this packet holds in view without naming them, each with `m_hNetworkMoveParent.Get()`'s index, in
    /// index order: `CL_ReadPreserveEnt`'s (`0x1800a4b90`), one per index the delta walk passes over unchanged.
    /// </summary>
    private void CollectUnchanged(IReadOnlyList<DecodedEntity> applied, EntityStateTable table)
    {
        _mentioned.Clear();
        _unchanged.Clear();
        foreach (DecodedEntity decoded in applied)
        {
            _mentioned.Add(decoded.EntityIndex);
        }

        // By index, as the read walks them: laid out by it rather than sorted, which every packet paid (D292).
        ClientEntity?[] byIndex = _byIndex ??= new ClientEntity?[Schema.EntityDecoder.MaxEntities];
        Array.Clear(byIndex);
        int end = 0;

        foreach (ClientEntity entity in list.All)
        {
            // A dormant entity left the PVS: the frame the read deltas from does not hold it, so no index preserves it.
            if (!entity.IsDormant && !_mentioned.Contains(entity.Index))
            {
                end = Math.Max(end, entity.Index + 1);
                byIndex[entity.Index] = entity;
            }
        }

        for (int index = 0; index < end; index++)
        {
            if (byIndex[index] is { } entity && table.TryGet(index, out EntityState? state) && state.IsVisible)
            {
                _unchanged.Add((entity, table.Resolve(state.MoveParent())));
            }
        }
    }

    /// <summary>Scratch of <see cref="CollectUnchanged"/>, emptied as it starts.</summary>
    [StateCopy.NotCopied]
    private ClientEntity?[]? _byIndex;

    /// <summary>
    /// `CL_ReadPreserveEnt` (`0x1800a4b90`) → `CL_PreserveExistingEntity` (`0x180089510`) → `OnDataUnchangedInPVS`
    /// (vtable `+0x68`) for each unchanged entity below an index: the read walks indices in order, so an unchanged child
    /// links to a parent held from an earlier packet, or entered in this one at a lower index (D283 review round 3).
    /// </summary>
    /// <param name="next">The first unchanged entity not yet preserved.</param>
    /// <param name="index">The index the walk has reached.</param>
    /// <returns>The first unchanged entity not yet preserved after this.</returns>
    /// <remarks>
    /// ponytail: a parent slot whose serial changes this packet still holds the old entity until its enter, which the
    /// engine's handle refuses by serial and this links; that enter's `Create` removes the old entity and unlinks the
    /// child before any `PostDataUpdate`, so the packet ends as the engine's does. A serial on the client entity would
    /// close the window.
    /// </remarks>
    private int PreserveBelow(int next, int index)
    {
        for (; next < _unchanged.Count && _unchanged[next].Entity.Index < index; next++)
        {
            (ClientEntity entity, int? parent) = _unchanged[next];
            list.OnDataUnchangedInPVS(entity, parent);
        }

        return next;
    }

    /// <summary>Applies one packet's entities, after the table has applied them.</summary>
    /// <param name="applied">What the table applied, in its order: a full packet's releases first.</param>
    /// <param name="table">The table holding each entity's received state.</param>
    /// <param name="clock">The clocks a latch reads.</param>
    /// <param name="weaponModel">
    /// A TF weapon's `CTFWeaponBase::UpdateModelIndex`, the first thing its `PostDataUpdate` does (`tf_weaponbase.cpp:3455-3484`):
    /// the model it wants, null when nothing can name one, and whether it is the world model, which `SetSequence( 0 )`s.
    /// Handed per packet by the host, so a copy of the host runs its own (D295). Null leaves the wire's model.
    /// </param>
    /// <param name="flames">What a flame's late point flies through (<see cref="ClientEntityList.FlameTrace"/>), handed the same way.</param>
    /// <remarks>
    /// A `Leave` runs no `PreDataUpdate` (`NotifyShouldTransmit( SHOULDTRANSMIT_END )` only, `c_baseentity.cpp:2073-2134`),
    /// so it writes nothing here; a `Delete` destroys the entity. A new object is the table's
    /// <see cref="EntityState.JustCreated"/>: a new serial, or any `Enter` of a full packet (`CL_CopyNewEntity`,
    /// `0x180088f40`).
    /// </remarks>
    public void Apply(
        IReadOnlyList<DecodedEntity> applied,
        EntityStateTable table,
        ClientFrameClock clock,
        Func<ClientEntity, EntityState, IReadOnlyList<DecodedProperty>, (string? Model, bool World)>? weaponModel = null,
        Func<Func<Vector3, Vector3, float, FlameHit?>?>? flames = null)
    {
        FlameWorld? world = null;
        ArgumentNullException.ThrowIfNull(applied);
        ArgumentNullException.ThrowIfNull(table);
        _written.Clear();
        CollectUnchanged(applied, table);
        int preserved = 0;

        foreach (DecodedEntity decoded in applied)
        {
            int index = decoded.EntityIndex;
            preserved = PreserveBelow(preserved, index);
            if (decoded.UpdateType == EntityUpdateType.Delete)
            {
                list.Remove(index, clock.CurTime);
                continue;
            }

            if (decoded.UpdateType == EntityUpdateType.Leave || !table.TryGet(index, out EntityState? state))
            {
                continue;
            }

            ClientEntity? held = list.Get(index);
            bool created = state.JustCreated || held is null;
            ClientEntity entity = created ? list.Create(index, animating?.Invoke(state) ?? false) : held!;
            if (created)
            {
                entity.ClassName = state.ClassName;
                entity.IsPlayer = player?.Invoke(state) ?? false;
                if (entity.IsPlayer)
                {
                    entity.AddPlayerVars();
                }

                entity.AlwaysInterpolate = viewModel?.Invoke(state) ?? false;
                entity.IsTfWeapon = tfWeapon?.Invoke(state) ?? false;
                if (entity.IsTfWeapon)
                {
                    // The constructors' values a field never sent keeps (`CBaseCombatWeapon::CBaseCombatWeapon`,
                    // `basecombatweapon_shared.cpp`; `CTFWeaponBase::CTFWeaponBase`, `tf_weaponbase.cpp`).
                    entity.Weapon = default(WeaponSent) with { Clip1 = -1, Clip2 = -1, PrimaryAmmoType = -1, SecondaryAmmoType = -1 };
                    entity.WeaponLocal = default(WeaponHeld) with
                    {
                        CurrentSeed = -1,
                        ReloadsSingly = reloadsSingly?.Invoke(state) ?? false,

                        // A sniper rifle's `Spawn` runs `ResetTimers` (`tf_weapon_sniperrifle.cpp:168-195`); no other class
                        // reads the two.
                        UnzoomTime = -1f,
                        RezoomTime = -1f,

                        // A medigun's `WeaponReset` (`tf_weapon_medigun.cpp:286`).
                        CanChangeTarget = true,
                    };

                    // `CBaseCombatWeapon::CBaseCombatWeapon` (`basecombatweapon_shared.cpp:104-106`), the bucket at the
                    // convar's value as the weapon is made.
                    entity.WeaponCrits = default(WeaponCrits) with
                    {
                        TokenBucket = list.ConVars?.Number("tf_weapon_criticals_bucket_default") ?? 300f,
                        Checks = 1,
                    };
                }

                entity.IsMinigun = string.Equals(state.ClassName, "CTFMinigun", StringComparison.Ordinal);
                if (string.Equals(state.ClassName, HealBeamFeed.MedigunClassName, StringComparison.Ordinal))
                {
                    entity.Medigun = new ClientMedigun(index);
                }

                entity.Minigun = entity.IsMinigun ? new ClientMinigun() : null;
                entity.Flamethrower = string.Equals(state.ClassName, "CTFFlameThrower", StringComparison.Ordinal) ? new ClientFlamethrower() : null;

                entity.Sparks = ClientWeaponSparks.For(state.ClassName);
                entity.Held = ClientHeldEffects.For(state.ClassName);
                entity.BuilderTool = ClientBuilderTool.For(state.ClassName);

                entity.FlameManager = string.Equals(state.ClassName, ClientFlameManager.ClassName, StringComparison.Ordinal)
                    ? new ClientFlameManager(clock.CurTime)
                    : null;

                entity.Building = SceneBuilding.IsBuilding(state.ClassName) ? new ClientBuilding() : null;
                entity.Dispenser = ClientDispenser.Is(state.ClassName) ? new ClientDispenser() : null;
                entity.Boss = ClientBoss.For(state.ClassName, clock.CurTime);
                entity.Vortex = ClientVortex.For(state.ClassName, clock.CurTime);
                entity.Duck = string.Equals(state.ClassName, ClientDuck.ClassName, StringComparison.Ordinal) ? new ClientDuck() : null;
                entity.Gift = string.Equals(state.ClassName, ClientGift.ClassName, StringComparison.Ordinal) ? new ClientGift() : null;
                entity.Soul = string.Equals(state.ClassName, ClientSoul.ClassName, StringComparison.Ordinal) ? new ClientSoul() : null;
                if (string.Equals(state.ClassName, "CBonusPack", StringComparison.Ordinal))
                {
                    // Its constructor's `SetCycle( RandomFloat() )` (`entity_bonuspack.cpp:45`). The engine's stream is in no
                    // demo; one of the entity's own turns the same after a jump.
                    Primitives.UniformRandomStream turn = new();
                    turn.SetSeed((state.SerialNumber * 2048) + index);
                    entity.Cycle[0] = turn.RandomFloat(0f, 1f);
                }

                entity.Robot = ClientRobot.For(state.ClassName);
                entity.Dropped = ClientDroppedWeapon.For(state.ClassName);
                entity.RobotLogic = ClientRobotLogic.For(state.ClassName);
                entity.PasstimeLogic = ClientPasstimeLogic.For(state.ClassName);
                entity.IsFlagReturnIcon = string.Equals(state.ClassName, "CCaptureFlagReturnIcon", StringComparison.Ordinal);
                entity.Sentry = state.ClassName == SceneBuilding.SentrygunClass ? new ClientSentry() : null;
                entity.IsGameRules = string.Equals(state.ClassName, GameRulesProxyClass, StringComparison.Ordinal);
                entity.IsSpotlightEnd = string.Equals(state.ClassName, ClientReads.SpotlightEndClass, StringComparison.Ordinal);
                entity.Projectile = projectile?.Invoke(state) ?? ProjectileKind.None;
                entity.Arrow = arrow?.Invoke(state) ?? ArrowFamily.None;
                entity.HasDynamicPropFlags = state.ClassName is { } className && SceneMath.HasDynamicPropFlags(className);
                entity.Scene = string.Equals(state.ClassName, ClientReads.SceneEntityClass, StringComparison.Ordinal)
                    ? new ClientScene()
                    : null;

                entity.ParticleSystem = string.Equals(state.ClassName, ClientParticleSystem.ClassName, StringComparison.Ordinal)
                    ? new ClientParticleSystem()
                    : null;

                entity.LightGlow = string.Equals(state.ClassName, ClientLightGlow.ClassName, StringComparison.Ordinal) ? new ClientLightGlow() : null;
                entity.Dust = string.Equals(state.ClassName, ClientFuncDust.ClassName, StringComparison.Ordinal) ? new ClientFuncDust() : null;
                entity.Precipitation = string.Equals(state.ClassName, ClientPrecipitation.ClassName, StringComparison.Ordinal)
                    ? new ClientPrecipitation(state)
                    : null;
                entity.SmokeStack = string.Equals(state.ClassName, ClientSmokeStackEntity.ClassName, StringComparison.Ordinal)
                    ? new ClientSmokeStackEntity(index)
                    : null;
                entity.SteamJet = string.Equals(state.ClassName, ClientSteamJet.ClassName, StringComparison.Ordinal) ? new ClientSteamJet(index) : null;
                entity.Screen = string.Equals(state.ClassName, ClientVguiScreen.ClassName, StringComparison.Ordinal) ? new ClientVguiScreen() : null;
                entity.WorldText = string.Equals(state.ClassName, ClientWorldText.ClassName, StringComparison.Ordinal) ? new ClientWorldText() : null;
                entity.SmokeVolume = string.Equals(state.ClassName, ClientSmokeVolume.ClassName, StringComparison.Ordinal)
                    ? new ClientSmokeVolume()
                    : null;

                if (string.Equals(state.ClassName, ClientWind.ClassName, StringComparison.Ordinal))
                {
                    list.WindMade(entity);
                }

                entity.SniperDot = string.Equals(state.ClassName, ClientSniperDot.ClassName, StringComparison.Ordinal) ? new ClientSniperDot() : null;

                // Client `Spawn` runs inside `PreDataUpdate` on creation (`c_baseentity.cpp:2171-2173`) and stamps the
                // class's own `m_flSpawnTime` with curtime (`tf_weaponbase_rocket.cpp:144`, `tf_projectile_base.cpp:102`).
                if (entity.Projectile is ProjectileKind.Rocket or ProjectileKind.BaseProjectile)
                {
                    entity.ProjectileSpawnTime = clock.CurTime;
                }
            }

            ClientEntityList.PreDataUpdate(entity, created, clock.CurTime);
            // A new object writes everything over its constructor's values. A kept one takes only what its buffers name: a
            // re-entry its baseline overlaid by its wire (`CL_CopyNewEntity`, `0x180088f40`), a delta its wire.
            IReadOnlyList<DecodedProperty> received =
                decoded.UpdateType == EntityUpdateType.Enter && !created ? table.Received(decoded) : decoded.Properties;
            AnimationSent sent = created ? AnimationSent.Everything : EntityState.AnimationSentBy(received);
            Receive(entity, state, table, sent, ownWeaponModel: weaponModel is not null);
            if (entity.IsAnimating)
            {
                ReceiveAnimating(entity, state, sent);
            }

            if (entity.IsViewModel)
            {
                ReceiveViewModel(entity, state, table, sent, clock.CurTime);
            }

            _written.Add((entity, created, state, received));
        }

        // ponytail: an explicit delete (`ReadDeletions`) sits last in the list, so an unchanged entity above its index is
        // preserved after the remove where the engine preserves first; the remove unlinks either way, so the end state
        // matches. Ordering the explicit deletes after this flush would close it.
        PreserveBelow(preserved, int.MaxValue);

        foreach ((ClientEntity entity, bool created, EntityState state, IReadOnlyList<DecodedProperty> received) in _written)
        {
            // `C_TFPlayer::ValidateModelIndex` runs inside `PostDataUpdate` (`c_baseentity.cpp:2609`), after every entity's
            // receive, so the local player's team it compares against is this packet's.
            if (entity.IsPlayer)
            {
                entity.ModelPath = PlayerModel(entity);
            }

            if (entity.IsTfWeapon && weaponModel is not null)
            {
                UpdateModelIndex(entity, state, received, weaponModel);
            }

            list.PostDataUpdate(entity, created, clock);

            if (entity.FlameManager is { } flame)
            {
                flame.PostDataUpdate(list, FlameOf(state, table), SpawnTimes(state), clock.CurTime, world ??= new FlameWorld(flames));
            }

            if (created)
            {
                entity.Gas = string.Equals(state.ClassName, ClientGas.ClassName, StringComparison.Ordinal) ? GasOf(state, clock.CurTime) : null;
            }
        }

        // Then the walk over the entity list (engine.dll `CL_ProcessPacketEntities`, `0x180089550`, after every
        // `PostDataUpdate`): `SHOULDTRANSMIT_END` for an awake entity the frame no longer holds, `SHOULDTRANSMIT_START` for a
        // dormant one it holds.
        foreach (ClientEntity entity in list.All)
        {
            bool held = table.TryGet(entity.Index, out EntityState? state) && state.IsVisible;
            if (held == entity.IsDormant)
            {
                ClientEntityList.NotifyShouldTransmit(entity, transmit: held);
                if (held)
                {
                    entity.Sentry?.Awake(list, entity);
                }
                else
                {
                    list.SentryShields.Unlink(entity);
                    entity.Minigun?.Dormant(list, entity);
                    entity.Flamethrower?.Dormant(list, entity);
                }
            }
        }
    }

    /// <summary>
    /// `CTFWeaponBase::UpdateModelIndex` (`tf_weaponbase.cpp:3462-3484`): the world model takes `SetSequence( 0 )`, and the
    /// wanted model is set when the client's `m_nModelIndex` differs. When nothing can name one, the wire's stands.
    /// </summary>
    private void UpdateModelIndex(
        ClientEntity entity,
        EntityState state,
        IReadOnlyList<DecodedProperty> received,
        Func<ClientEntity, EntityState, IReadOnlyList<DecodedProperty>, (string? Model, bool World)> weaponModel)
    {
        (string? desired, bool world) = weaponModel(entity, state, received);
        if (world)
        {
            entity.Sequence = 0;
        }

        if (desired is null)
        {
            entity.ModelPath = WireModel(state);
        }
        else if (!string.Equals(desired, entity.ClientModelIndex, StringComparison.Ordinal))
        {
            entity.ClientModelIndex = desired;
            entity.ModelPath = desired;
        }
    }

    /// <summary>
    /// The model the wire's `m_nModelIndex` names; null for none. A rope sends none: the material it draws with stands here for it, by
    /// which the scene loads it (`c_rope.cpp:1294-1309`; B477, B1104).
    /// </summary>
    private string? WireModel(EntityState state) =>
        (state.ModelIndex() ?? state.RopeMaterialIndex()) is { } model ? models?.Path(ModelPrecache.Unpack(model, protocol)) : null;

    /// <summary>
    /// The receive: what `RecvTable_Decode` and the proxies leave in the entity's networked fields. With `ownWeaponModel` a
    /// TF weapon's model is its own `UpdateModelIndex`'s, not the wire's.
    /// </summary>
    private void Receive(ClientEntity entity, EntityState state, EntityStateTable table, AnimationSent sent, bool ownWeaponModel)
    {
        // `DT_SceneEntity` (`c_sceneentity.cpp:44-54`); the name is `GetSceneFileName()`'s table lookup, read on creation.
        if (entity.Scene is { } scene)
        {
            scene.FileName = state.SceneStringIndex() is { } sceneIndex ? scenes?.Path(sceneIndex) : null;
            scene.IsPlayingBack = state.ScenePlayingBack() ?? false;
            scene.Paused = state.ScenePaused() ?? false;
            scene.Actors = state.SceneActors();
        }

        entity.ParticleSystem?.Receive(state);
        entity.LightGlow?.Receive(state);

        // Its own table's index, which `EntityState.ModelIndex` leaves out: the class draws no model (`c_func_dust.cpp:205-208`).
        entity.Dust?.Receive(
            state,
            state.Integer($"{ClientFuncDust.Table}.m_nModelIndex") is { } brush ? models?.Path(ModelPrecache.Unpack(brush, protocol)) : null);

        // `SendPropIntWithMinusOneFlag` sends the index plus one (`smokestack.cpp:41`).
        entity.SmokeStack?.Receive(
            state, state.Integer($"{ClientSmokeStackEntity.Table}.m_iMaterialModel") is > 0 and int smoke ? models?.Path(smoke - 1) : null);
        entity.SteamJet?.Receive(state);
        entity.WorldText?.Receive(state);
        entity.Screen?.Receive(state);
        entity.SmokeVolume?.Receive(state);
        entity.Wind?.Receive(state);
        entity.SniperDot?.Receive(state);

        (float x, float y, float z) = state.Origin() ?? default;
        entity.NetworkOrigin[0] = x;
        entity.NetworkOrigin[1] = y;
        entity.NetworkOrigin[2] = z;

        // A property the class never sends is never received, so the field keeps whatever was last written there: a TF2
        // player's rotation is excluded (`tf_player.cpp:773`). Here only `SetView` and the prediction restore write it;
        // `C_TFPlayer::OnDataChanged`'s echo (`c_tf_player.cpp:4415`) is not ported (docs/RISKS.md, B862 round 8).
        if (state.Angles() is (float pitch, float yaw, float roll))
        {
            entity.NetworkAngles[0] = pitch;
            entity.NetworkAngles[1] = yaw;
            entity.NetworkAngles[2] = roll;
        }

        // `RecvProxy_SimulationTime` (`:344-370`) stores a time; an entity never sent one holds the zeroed field.
        float interval = table.Clock.IntervalPerTick;
        entity.SimulationTime = (state.SimulatedAtTick ?? 0) * interval;

        // `RecvProxy_AnimTime` (`:316-342`) runs only for an update that carries the field, so a client-side entity keeps the
        // time its `FrameAdvance` stamped (`c_baseanimating.cpp:5525`).
        if (sent.AnimationTime)
        {
            entity.AnimTime = (state.AnimatedAtTick ?? 0) * interval;
        }

        // `RecvProxy_IntToMoveParent` turns the wire's invalid handle into `INVALID_EHANDLE_INDEX`, the default's value.
        int? parent = state.MoveParent();
        entity.NetworkMoveParent = parent is null || parent == EntityState.NoHandle ? ClientEntity.NoParent : parent.Value;
        entity.ResolvedMoveParent = table.Resolve(parent);
        int attachment = state.ParentAttachment() ?? 0;
        if (attachment != entity.ParentAttachment)
        {
            entity.ParentAttachment = attachment;
            entity.AttachmentFrame = null;
        }

        if (ProjectileKinds.VelocityTable(entity.Projectile) is { } velocityTable &&
            state.Vector($"{velocityTable}.m_vInitialVelocity") is { } velocity)
        {
            (entity.InitialVelocity[0], entity.InitialVelocity[1], entity.InitialVelocity[2]) = velocity;
        }

        entity.Team = state.Team() ?? 0;
        entity.LifeState = state.LifeState() ?? 0;
        entity.AnimatedEveryTick = state.Integer("DT_BaseEntity.m_bAnimatedEveryTick") is not (null or 0);

        // A player's is the client's own: `C_BasePlayer::PostDataUpdate` sets it for the local one and clears it for the rest (`c_baseplayer.cpp:845-851`).
        entity.SimulatedEveryTick = entity.IsPlayer
            ? entity.Index == list.LocalPlayer
            : state.Integer("DT_BaseEntity.m_bSimulatedEveryTick") is not (null or 0);
        entity.Collision = state.Collision();
        entity.MoveType = state.MoveType ?? MoveTypeNone;
        entity.InterpolationFrame = (byte)state.HeldNoInterpolationParity;
        entity.IsRagdollRenderFx = state.RenderFx() == RenderFxRagdoll;

        // `IsFollowingEntity` (`:3176-3179`) asks the move parent itself when called.
        entity.BoneMergedWithoutMoveType = boneMerged(state) && (state.MoveType ?? MoveTypeNone) == MoveTypeNone;

        // A TF weapon's `m_nModelIndex` is the viewmodel the server's `Equip` set (`basecombatweapon_shared.cpp:1012-1015`);
        // its own `UpdateModelIndex` sets the client's over it before anything reads it (`tf_weaponbase.cpp:3455-3484`).
        if (!(entity.IsTfWeapon && ownWeaponModel))
        {
            entity.ModelPath = WireModel(state);
        }

        // `m_nRenderMode` is received before `m_fEffects` (`baseentity.cpp:277-278`), so the effects proxy's
        // `UpdateVisibility` sees this update's render mode.
        entity.RopeFlags = state.RopeFlags();
        entity.Gift?.Receive(state);
        entity.ForAnother = entity.Gift?.IsForAnotherThan(list.LocalPlayer) ?? false;
        entity.RenderMode = state.RenderMode() ?? RenderModes.Normal;
        entity.RenderAlpha = state.RenderAlpha();

        // `RecvProxy_EffectFlags` (`:417-420`) likewise runs only when the update carries the field, so a flag the client set
        // itself survives until the server next sends `m_fEffects`.
        if (sent.Effects)
        {
            ClientEntityList.SetEffects(entity, state.Effects());
        }

        if (entity.IsPlayer)
        {
            ReceivePlayer(entity, state, table);
            ReceiveOwnAttributes(entity, state);
            entity.OffHandWeapon = table.Resolve(state.OffHandWeaponHandle());
            entity.CloakMeter = state.Number("DT_TFPlayerShared.m_flCloakMeter") ?? entity.CloakMeter;
            entity.DisguiseTarget = table.Resolve(state.DisguiseTargetHandle());
            entity.AirDash = state.AirDash();
            entity.TauntIndex = state.Integer("DT_TFPlayerShared.m_iTauntIndex") ?? 0;
            entity.Observing = (state.ObserverMode() ?? 0, table.Resolve(state.ObserverTargetHandle()));
            entity.NumHealers = state.Integer("DT_TFPlayerShared.m_nNumHealers") ?? entity.NumHealers;
            entity.CritMult = state.Integer("DT_TFPlayerShared.m_iCritMult") ?? entity.CritMult;
            entity.StealthNoAttackExpire = state.Number("DT_TFPlayerSharedLocal.m_flStealthNoAttackExpire") ?? entity.StealthNoAttackExpire;
            entity.FeignDeathReady = state.Integer("DT_TFPlayerShared.m_bFeignDeathReady") is { } feign ? feign != 0 : entity.FeignDeathReady;
            entity.HasPasstimeBall = state.Integer("DT_TFPlayerShared.m_bHasPasstimeBall") is { } ball ? ball != 0 : entity.HasPasstimeBall;
            entity.ViewingCyoaPda = state.Integer("DT_TFPlayer.m_bViewingCYOAPDA") is { } pda ? pda != 0 : entity.ViewingCyoaPda;
            entity.Decapitations = state.Integer("DT_TFPlayerShared.m_iDecapitations") ?? entity.Decapitations;
            entity.KillStreak = state.Integer("m_nStreaks.000") ?? entity.KillStreak;
            entity.RevengeCrits = state.Integer("DT_TFPlayerShared.m_iRevengeCrits") ?? entity.RevengeCrits;
            if (sent.AllowMoveDuringTaunt)
            {
                entity.AllowMoveDuringTaunt = state.AllowMoveDuringTaunt();
            }

            if (sent.NextMeleeCrit)
            {
                entity.NextMeleeCrit = state.Integer(EntityState.NextMeleeCritKey) ?? entity.NextMeleeCrit;
            }
        }

        if (entity.IsGameRules)
        {
            GameRulesState rules = list.GameRules;
            list.GameRules = new GameRulesState(
                state.Integer("DT_TeamplayRoundBasedRules.m_iRoundState") ?? rules.RoundState,
                state.Integer("DT_TeamplayRoundBasedRules.m_iWinningTeam") ?? rules.WinningTeam,
                state.Integer("DT_TFGameRules.m_bPowerupMode") is { } powerup ? powerup != 0 : rules.PowerupMode,
                state.Integer("DT_TFGameRules.m_nMatchGroupType") ?? rules.MatchGroup,
                Exists: true,
                MannVsMachine: state.Integer("DT_TFGameRules.m_bPlayingMannVsMachine") is { } bots ? bots != 0 : rules.MannVsMachine,
                ForceUpgrades: state.Integer("DT_TFGameRules.m_nForceUpgrades") ?? rules.ForceUpgrades,
                MapHoliday: state.Integer(TfWeaponModels.MapHolidayTypeProperty) ?? rules.MapHoliday,
                ShowMatchSummary: state.Integer("DT_TFGameRules.m_bShowMatchSummary") is { } summary ? summary != 0 : rules.ShowMatchSummary);
        }

        if (entity.Projectile != ProjectileKind.None)
        {
            ReceiveProjectile(entity, state, table);
        }

        if (entity.Building is { } building)
        {
            building.Sent = new BuildingSent(
                state.Integer("DT_BaseObject.m_iHealth") ?? 0,
                state.Integer("DT_BaseObject.m_iMaxHealth") ?? 0,
                state.Integer("DT_BaseObject.m_iUpgradeLevel") ?? 0,
                state.Integer("DT_BaseObject.m_bBuilding") is > 0,
                state.Integer("DT_BaseObject.m_bCarryDeploy") is > 0)
            {
                Placing = state.Integer("DT_BaseObject.m_bPlacing") is > 0 && ((state.Integer("DT_BaseObject.m_fObjectFlags") ?? 0) & 2) == 0,
                Box = (Corner("DT_BaseObject.m_vecBuildMins"), Corner("DT_BaseObject.m_vecBuildMaxs")),
                Turns = state.Integer("DT_BaseObject.m_iDesiredBuildRotations") ?? 0,
                Allowed = state.Integer("DT_BaseObject.m_bServerOverridePlacement") is not 0,
                Mini = state.Integer("DT_BaseObject.m_bMiniBuilding") is > 0,
            };

            System.Numerics.Vector3 Corner(string name) => state.Vector(name) is { } corner ? new(corner.X, corner.Y, corner.Z) : default;
        }

        entity.Dispenser?.Receive(state, table, sent.HealingTargets);
        entity.Sentry?.Receive(state);
        entity.Boss?.Receive(state);
        entity.Vortex?.Receive(state);
        entity.Duck?.Receive(state);
        entity.Soul?.Receive(state);
        entity.Robot?.Receive(state);
        entity.Dropped?.Receive(state);
        entity.RobotLogic?.Receive(state);
        entity.PasstimeLogic?.Receive(state, table);
        entity.BallCarrier = state.ClassName == "CPasstimeBall" ? state.Integer("DT_PasstimeBall.m_hCarrier") : null;

        if (state.ClassName is SceneBuilding.SentrygunClass or SceneBuilding.DispenserClass or SceneBuilding.TeleporterClass)
        {
            entity.Builder = table.Resolve(state.Integer("DT_BaseObject.m_hBuilder"));
        }

        if (entity.IsTfWeapon)
        {
            entity.WeaponOwner = table.Resolve(state.WeaponOwnerHandle());
            int weaponState = entity.Weapon.WeaponState;
            ReceiveWeapon(ref entity.Weapon, state, table);
            entity.ResetParity = state.Integer(DemoHost.ResetParityKey) is > 0;
            entity.MedigunResistType = state.Integer("DT_WeaponMedigun.m_nChargeResistType") ?? entity.MedigunResistType;

            // What the client's `WeaponReset` wrote stands until the server sends another; prediction restores its own first.
            if (!sent.WeaponState && !entity.Predictable)
            {
                entity.Weapon.WeaponState = weaponState;
            }

            if (entity.IsMinigun && sent.WeaponCrit)
            {
                entity.CritShot = state.Integer("DT_WeaponMinigun.m_bCritShot") is > 0;
            }
            else if (entity.Flamethrower is not null)
            {
                if (sent.WeaponCrit || entity.Predictable)
                {
                    entity.CritFire = state.Integer("DT_WeaponFlameThrower.m_bCritFire") is > 0;
                }

                if (sent.HitTarget)
                {
                    entity.HitTarget = state.Integer("DT_WeaponFlameThrower.m_bHitTarget") is > 0;
                }

                // Sent to its holder alone, but its baseline is everybody's: another's keeps what `RecalculateHolidays` worked out.
                if (sent.HalloweenSpell)
                {
                    entity.HalloweenFlame = state.Integer("DT_LocalFlameThrower.m_bHasHalloweenSpell") is > 0;
                }

                entity.Flames = (
                    state.Integer("DT_LocalFlameThrower.m_iActiveFlames") ?? 0, state.Integer("DT_LocalFlameThrower.m_iDamagingFlames") ?? 0);
            }

            if (sent.HeldEffect)
            {
                entity.ArrowAlight = state.Integer("DT_WeaponCompoundBow.m_bArrowAlight") is > 0;
                entity.ChargeEffect = state.Integer("DT_ParticleCannon.m_iChargeEffect") ?? 0;
            }

            if (sent.ChargeBegan)
            {
                entity.ChargeBegan = state.Number("DT_ParticleCannon.m_flChargeBeginTime") ?? state.Number("DT_WeaponFlareGun.m_flChargeBeginTime") ?? 0f;
            }

            entity.ExtraWearable = table.Resolve(state.Integer("DT_TFWeaponBase.m_hExtraWearable"));
            entity.InspectStage = state.Integer("DT_TFWeaponBase.m_nInspectStage") ?? entity.InspectStage;
            entity.KillComboCount = state.Integer("DT_TFWeaponBase.m_nKillComboCount") ?? entity.KillComboCount;
            entity.ServerRing = state.Integer("DT_WeaponRaygun.m_bUseNewProjectileCode") is > 0;
            entity.MuzzleFlashParity = state.Integer(MuzzleFlashFeed.ParityKey) ?? 0;
            entity.PipebombCount = state.Integer("DT_PipebombLauncherLocalData.m_iPipebombCount") ?? entity.PipebombCount;
            if (sent.ConsecutiveShots)
            {
                entity.ConsecutiveShots = state.Integer(EntityState.ConsecutiveShotsKey) ?? entity.ConsecutiveShots;
            }

            entity.ObservedCritChance = state.Number("DT_LocalTFWeaponData.m_flObservedCritChance") ?? entity.ObservedCritChance;
        }

        // Every econ entity's item, which a player's hooks read through his `m_Providers` (`CAttributeContainer`,
        // `attribute_manager.cpp:730-745`): a TF weapon, and anything with an attribute container (D283 group G).
        entity.Item = entity.IsTfWeapon || state.Integer(TfWeaponModels.ContainerParityProperty) is not null
            ? ItemFields.ItemOf(entity.Index, state, isWeapon: entity.IsTfWeapon)
            : null;
    }

    /// <summary>What a projectile's trail is chosen by (<see cref="ProjectileSent"/>), a field never sent as the constructor left it.</summary>
    private static void ReceiveProjectile(ClientEntity entity, EntityState state, EntityStateTable table)
    {
        entity.Launcher = table.Resolve(state.Integer(entity.Projectile switch
        {
            ProjectileKind.Pipebomb => "DT_TFProjectile_Pipebomb.m_hLauncher",
            ProjectileKind.Rocket => "DT_TFBaseRocket.m_hLauncher",
            _ => "DT_TFBaseProjectile.m_hLauncher",
        }));
        bool grenade = entity.Projectile is ProjectileKind.Grenade or ProjectileKind.Pipebomb;
        entity.Shot = new ProjectileSent(
            Owner: table.Resolve(state.Integer(TfWeaponModels.OwnerEntityProperty)),
            Critical: (grenade
                ? state.Integer("DT_TFWeaponBaseGrenadeProj.m_bCritical")
                : state.Integer("DT_TFProjectile_Rocket.m_bCritical") ?? state.Integer("DT_TFProjectile_Flare.m_bCritical") ??
                    state.Integer("DT_TFProjectile_Arrow.m_bCritical")) is > 0,
            Deflected: state.Integer(grenade ? "DT_TFWeaponBaseGrenadeProj.m_iDeflected" : "DT_TFBaseRocket.m_iDeflected") ?? 0,
            DeflectOwner: grenade ? table.Resolve(state.Integer("DT_TFWeaponBaseGrenadeProj.m_hDeflectOwner")) : null,
            Thrower: grenade ? table.Resolve(state.Integer("DT_BaseGrenade.m_hThrower")) : null,
            Type: state.Integer("DT_TFProjectile_Pipebomb.m_iType") ?? 0,
            Alight: state.Integer("DT_TFProjectile_Arrow.m_bArrowAlight") is > 0,
            Charged: state.Integer("DT_TFProjectile_EnergyBall.m_bChargedShot") is > 0,
            ColourOne: state.Vector("DT_TFProjectile_EnergyBall.m_vColor1") ?? default,
            ColourTwo: state.Vector("DT_TFProjectile_EnergyBall.m_vColor2") ?? default)
        {
            Fireball = (
                state.Vector("DT_TFProjectile_BallOfFire.m_vecSpawnOrigin") ?? default,
                state.Vector("DT_TFProjectile_BallOfFire.m_vecInitialVelocity") ?? default),
        };
    }

    /// <summary>
    /// A TF weapon's predicted networked fields (B862). A field the demo never sent keeps what the entity holds, as an unpack
    /// leaves a field its update does not name; one it sent once is the last value, which is what the restore before each
    /// unpack (`c_baseentity.cpp:4613-4639`) and the unpack together leave.
    /// </summary>
    private static void ReceiveWeapon(ref WeaponSent weapon, EntityState state, EntityStateTable table)
    {
        weapon.NextPrimaryAttack = state.Number("DT_LocalActiveWeaponData.m_flNextPrimaryAttack") ?? weapon.NextPrimaryAttack;
        weapon.NextSecondaryAttack = state.Number("DT_LocalActiveWeaponData.m_flNextSecondaryAttack") ?? weapon.NextSecondaryAttack;
        weapon.TimeWeaponIdle = state.Number("DT_LocalActiveWeaponData.m_flTimeWeaponIdle") ?? weapon.TimeWeaponIdle;

        // `SendPropIntWithMinusOneFlag` sends each clip plus one (`sendproxy.cpp`), as the HUD reads them.
        weapon.Clip1 = state.Integer("DT_LocalWeaponData.m_iClip1") - 1 ?? weapon.Clip1;
        weapon.Clip2 = state.Integer("DT_LocalWeaponData.m_iClip2") - 1 ?? weapon.Clip2;
        weapon.PrimaryAmmoType = state.Integer("DT_LocalWeaponData.m_iPrimaryAmmoType") ?? weapon.PrimaryAmmoType;
        weapon.SecondaryAmmoType = state.Integer("DT_LocalWeaponData.m_iSecondaryAmmoType") ?? weapon.SecondaryAmmoType;
        weapon.State = state.Integer("DT_BaseCombatWeapon.m_iState") ?? weapon.State;
        weapon.Lowered = state.Integer("DT_TFWeaponBase.m_bLowered") is { } lowered ? lowered != 0 : weapon.Lowered;
        weapon.ReloadMode = state.Integer("DT_TFWeaponBase.m_iReloadMode") ?? weapon.ReloadMode;
        weapon.ReloadedThroughAnimEvent = state.Integer("DT_TFWeaponBase.m_bReloadedThroughAnimEvent") is { } reloaded
            ? reloaded != 0
            : weapon.ReloadedThroughAnimEvent;
        weapon.LastCritCheckTime = state.Number("DT_LocalTFWeaponData.m_flLastCritCheckTime") ?? weapon.LastCritCheckTime;
        weapon.ReloadPriorNextFire = state.Number("DT_LocalTFWeaponData.m_flReloadPriorNextFire") ?? weapon.ReloadPriorNextFire;
        weapon.Energy = state.Number("DT_TFWeaponBase.m_flEnergy") ?? weapon.Energy;
        weapon.EffectBarRegenTime = state.Number("DT_LocalTFWeaponData.m_flEffectBarRegenTime") ?? weapon.EffectBarRegenTime;
        weapon.ChargeBeginTime = state.Number("DT_PipebombLauncherLocalData.m_flChargeBeginTime")
            ?? state.Number("DT_WeaponFlameThrower.m_flChargeBeginTime") ?? weapon.ChargeBeginTime;
        weapon.WeaponState = state.MinigunWeaponState() ?? state.Integer("DT_WeaponFlameThrower.m_iWeaponState") ?? weapon.WeaponState;
        weapon.ChargedDamage = state.Number("DT_SniperRifleLocalData.m_flChargedDamage") ?? weapon.ChargedDamage;
        weapon.Healing = state.Integer("DT_WeaponMedigun.m_bHealing") is { } healing ? healing != 0 : weapon.Healing;
        weapon.Attacking = state.Integer("DT_WeaponMedigun.m_bAttacking") is { } attacking ? attacking != 0 : weapon.Attacking;
        weapon.ChargeRelease = state.Integer("DT_WeaponMedigun.m_bChargeRelease") is { } release ? release != 0 : weapon.ChargeRelease;
        weapon.ChargeLevel = state.Number("DT_LocalTFWeaponMedigunData.m_flChargeLevel")
            ?? state.Number("DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel") ?? weapon.ChargeLevel;
        weapon.HealingTarget = state.Integer("DT_WeaponMedigun.m_hHealingTarget") is { } target ? table.Resolve(target) : weapon.HealingTarget;
        weapon.NoFire = state.Integer("DT_WeaponCompoundBow.m_bNoFire") is { } noFire ? noFire != 0 : weapon.NoFire;
        weapon.ReadyToBackstab = state.Integer("DT_TFWeaponKnife.m_bReadyToBackstab") is { } ready ? ready != 0 : weapon.ReadyToBackstab;
        weapon.DetonateTime = state.Number("DT_WeaponGrenadeLauncher.m_flDetonateTime") ?? weapon.DetonateTime;
        weapon.FirstHit = state.Integer("DT_TFWeaponSlap.m_bFirstHit") is { } firstHit ? firstHit != 0 : weapon.FirstHit;
        weapon.Charging = state.Integer("DT_TFSniperRifleClassic.m_bCharging") is { } charging ? charging != 0 : weapon.Charging;
        weapon.InitLaunchTime = state.Number("DT_TFWeaponRocketPack.m_flInitLaunchTime") ?? weapon.InitLaunchTime;
        weapon.LaunchTime = state.Number("DT_TFWeaponRocketPack.m_flLaunchTime") ?? weapon.LaunchTime;
        weapon.ToggleEndTime = state.Number("DT_TFWeaponRocketPack.m_flToggleEndTime") ?? weapon.ToggleEndTime;
        weapon.LastFireTime = state.Number("DT_LocalTFWeaponData.m_flLastFireTime") ?? weapon.LastFireTime;
    }

    /// <summary>`DT_TFFlameManager`, a field never sent being the constructor's (`tf_flame.cpp:130-155`).</summary>
    private static FlameSent FlameOf(EntityState state, EntityStateTable table)
    {
        float Number(string name, float otherwise = 0f) => state.Number("DT_TFFlameManager." + name) ?? otherwise;
        int Whole(string name) => state.Integer("DT_TFFlameManager." + name) ?? 0;

        return new FlameSent(
            table.Resolve(state.Integer("DT_TFFlameManager.m_hWeapon")),
            table.Resolve(state.Integer("DT_TFFlameManager.m_hAttacker")),
            Whole("m_bIsFiring") != 0,
            state.Integer("DT_TFPointManager.m_nRandomSeed") ?? 0,
            state.Integer("DT_TFPointManager.m_unNextPointIndex") ?? 0,
            Number("m_flSpreadDegree"),
            Number("m_flRedirectedFlameSizeMult", 1f),
            Number("m_flFlameStartSizeMult", 1f),
            Number("m_flFlameEndSizeMult", 1f),
            Number("m_flFlameIgnorePlayerVelocity"),
            Number("m_flFlameReflectionAdditionalLifeTime"),
            Whole("m_iMaxFlameReflectionCount"),
            Whole("m_nShouldReflect"),
            Number("m_flFlameSpeed"),
            Number("m_flFlameLifeTime"),
            Number("m_flRandomLifeTimeOffset"),
            Number("m_flFlameGravity"),
            Number("m_flFlameDrag"),
            Number("m_flFlameUp"));
    }

    private ClientGas GasOf(EntityState state, float curtime)
    {
        (float x, float y, float z) = state.Origin() ?? default;
        return new ClientGas(
            state.Integer("DT_BaseEntity.m_iTeamNum") == SceneTeams.Blu, new Vector3(x, y, z), state.Integer("DT_TFPointManager.m_nRandomSeed") ?? 0,
            state.Integer("DT_TFPointManager.m_unNextPointIndex") ?? 0, SpawnTimes(state), curtime, list.IntervalPerTick);
    }

    private static int[] SpawnTimes(EntityState state)
    {
        int[] ticks = new int[ClientFlameManager.MaxPoints];

        for (int index = 0; index < ticks.Length; index++)
        {
            ticks[index] = state.Integer(SpawnTimeKeys[index]) ?? 0;
        }

        return ticks;
    }

    private static readonly ElementKeys SpawnTimeKeys = new("m_nSpawnTime", ClientFlameManager.MaxPoints);

    private static readonly ElementKeys AmmoKeys = new("m_iAmmo", ClientEntity.MaxAmmoSlots);

    /// <summary>The player's predicted networked fields the weapons read (B862), each kept where never sent, as for a weapon's.</summary>
    private static void ReceivePlayerExclusive(ref PlayerSent player, EntityState state)
    {
        player.NextAttack = state.Number("DT_BCCLocalPlayerExclusive.m_flNextAttack") ?? player.NextAttack;
        player.Jumping = state.Integer("DT_TFPlayerShared.m_bJumping") is { } jumping ? jumping != 0 : player.Jumping;
        player.Fov = state.Integer("DT_BasePlayer.m_iFOV") ?? player.Fov;
        AmmoCounts ammo = player.Ammo;
        for (int slot = 0; slot < ClientEntity.MaxAmmoSlots; slot++)
        {
            ammo[slot] = state.Integer(AmmoKeys[slot]) ?? ammo[slot];
        }

        player.Ammo = ammo;
        player.PunchAngle = Punch(state, "DT_Local.m_vecPunchAngle", PunchAngleKeys) ?? player.PunchAngle;
        player.PunchVelocity = Punch(state, "DT_Local.m_vecPunchAngleVel", PunchVelocityKeys) ?? player.PunchVelocity;
    }

    private static readonly string[] PunchAngleKeys =
        ["DT_Local.m_vecPunchAngle[0]", "DT_Local.m_vecPunchAngle[1]", "DT_Local.m_vecPunchAngle[2]"];

    private static readonly string[] PunchVelocityKeys =
        ["DT_Local.m_vecPunchAngleVel[0]", "DT_Local.m_vecPunchAngleVel[1]", "DT_Local.m_vecPunchAngleVel[2]"];

    /// <summary>
    /// A `DT_Local` angle, one property or three: `playerlocaldata.cpp:38-52` sends it by element in one build and whole in
    /// another. Null where neither was sent, as for every player but the recorder.
    /// </summary>
    private static Vector3? Punch(EntityState state, string whole, string[] elements)
    {
        if (state.Vector(whole) is { } sent)
        {
            return new Vector3(sent.X, sent.Y, sent.Z);
        }

        return state.Number(elements[0]) is { } pitch
            ? new Vector3(pitch, state.Number(elements[1]) ?? 0f, state.Number(elements[2]) ?? 0f)
            : null;
    }

    /// <summary>
    /// `DT_TFPlayer`'s fields the anim state reads. Plain fields the client never writes itself, so the held value is the
    /// received one; the eye angles are interpolated, and `PreDataUpdate` restored their last networked values first, so the
    /// held value is again what the unpack would leave.
    /// </summary>
    private static void ReceivePlayer(ClientEntity entity, EntityState state, EntityStateTable table)
    {
        (float eyePitch, float eyeYaw) = state.EyeAngles() ?? default;
        entity.EyeAngles[0] = eyePitch;
        entity.EyeAngles[1] = eyeYaw;
        entity.Flags = state.Flags() ?? 0;
        entity.WaterLevel = state.WaterLevel() ?? 0;
        entity.RageMeter = state.Number("DT_TFPlayerSharedLocal.m_flRageMeter") ?? 0f;
        entity.RageDraining = state.Integer("DT_TFPlayerSharedLocal.m_bRageDraining") is > 0;
        entity.ModelScale = state.ModelScale() ?? 1f;
        entity.TeleporterTeam = state.Integer("DT_TFPlayerShared.m_nTeamTeleporterUsed") ?? 0;
        entity.EnergyDrinkMeter = state.Number("DT_TFPlayerShared.m_flEnergyDrinkMeter") ?? 0f;
        entity.KingRuneBuffActive = state.Integer("DT_TFPlayerShared.m_bKingRuneBuffActive") is > 0;
        entity.PlayerClass = state.PlayerClass() ?? 0;
        entity.ActiveWeapon = table.Resolve(state.ActiveWeaponHandle());
        entity.Conditions = state.Conditions();
        entity.DeadFlag = state.Integer("DT_PlayerState.deadflag") is > 0;
        entity.Health = state.Integer("DT_BasePlayer.m_iHealth") ?? 0;
        entity.StunFlags = state.StunFlags() ?? 0;
        entity.StunIndex = state.StunIndex() ?? -1;
        entity.InFreezeCam = state.ObserverMode() == ObserverModes.FreezeCam;
        entity.TauntYaw = state.TauntYaw() ?? 0f;
        entity.CustomModelUsesClassAnimations = state.CustomModelUsesClassAnimations();
        entity.CustomModelRotates = state.CustomModelRotates();
        entity.CustomModelRotationSet = state.CustomModelRotationSet();
        entity.CustomModelRotation = state.CustomModelRotation() ?? default;
        entity.ClassModelParity = state.ClassModelParity() ?? 0;
        entity.ActiveTauntSlot = state.ActiveTauntSlot() ?? 0;
        entity.TauntItemDefIndex = state.TauntItemDefIndex() ?? 0;
        entity.ReadyToHighFive = state.Integer("DT_TFPlayer.m_bIsReadyToHighFive") is > 0;
        entity.ForceTauntCam = state.Integer("DT_TFPlayer.m_nForceTauntCam") ?? 0;
        entity.SpawnCounter = state.Integer("DT_TFPlayer.m_iSpawnCounter") ?? 0;
        entity.SaveMeParity = state.Integer("DT_TFPlayer.m_bSaveMeParity") is > 0;
        entity.CurrentTauntMoveSpeed = state.CurrentTauntMoveSpeed();
        entity.VehicleReverseTime = state.VehicleReverseTime();
        entity.KartHealth = state.Integer("DT_TFPlayer.m_iKartHealth") ?? 0;
        entity.KartState = state.Integer("DT_TFPlayer.m_iKartState") ?? 0;
        entity.MaxSpeed = state.MaxSpeed();
        entity.Gravity = state.Gravity() ?? 0f;
        entity.HypeMeter = state.HypeMeter();
        entity.IsMiniBoss = state.Integer("DT_TFPlayer.m_bIsMiniBoss") is > 0;
        entity.BotSkill = state.Integer("DT_TFPlayer.m_nBotSkill") ?? 0;
        entity.PlayerState = state.PlayerState();
        entity.ViewOffsetZ = state.ViewOffsetZ();
        entity.MovementStunAmount = state.MovementStunAmount();
        entity.MovementStunTime = state.MovementStunTime();
        entity.MovementStunParity = state.MovementStunParity();
        entity.HolsterAnimTime = state.Number("DT_TFPlayerShared.m_flHolsterAnimTime") ?? 0f;
        entity.DisguiseTeam = state.DisguiseTeam();
        entity.HeldItem = table.Resolve(state.HeldItemHandle());
        entity.GrapplingHookTarget = table.Resolve(state.GrapplingHookTarget());
        entity.Movement = state.LocalMovement();
        entity.GroundEntity = table.Resolve(state.GroundEntityHandle());
        entity.DisguiseClass = state.DisguiseClass() ?? 0;
        entity.CustomModel = state.CustomModel();
        entity.CustomModelOffset = state.CustomModelOffset() ?? default;
        (entity.Velocity[0], entity.Velocity[1], entity.Velocity[2]) = state.LocalVelocity() ?? default;
        entity.TickBase = state.TickBase() ?? 0;
        ReceivePlayerExclusive(ref entity.PlayerNetworked, state);
        entity.ShowPlayerSent();
    }

    /// <summary>
    /// A player's own attribute list, which his items' hooks read after their own (B862), whoever he is: a hook asks it of any owner
    /// (`CAttributeContainerPlayer::ApplyAttributeFloat`, `attribute_manager.cpp:751-768`, B1305).
    /// </summary>
    private static void ReceiveOwnAttributes(ClientEntity entity, EntityState state) =>
        entity.OwnAttributes = state.EconAttributes(EconAttributeList.Local);

    /// <summary>`C_TFPlayer::ValidateModelIndex`'s model (`c_tf_player.cpp:8988-9022`); null when the install names none.</summary>
    /// <remarks>
    /// Not ported: the spy mask's bodygroup (`:9024-9037`), and the vision filters' model overrides in the base
    /// (`c_baseentity.cpp:2494-2530`). The engine also runs this from `DrawModel` (`c_baseanimating.cpp:3195`), so a local
    /// team that changes between this player's packets changes his model at the next draw; here it waits for his next packet.
    /// </remarks>
    private string? PlayerModel(ClientEntity entity)
    {
        bool enemy = IsEnemyPlayer(entity);
        if (ScenePlayer.IsDrawnAsDispenser(entity.Conditions, enemy, entity.Flags, entity.GroundEntity))
        {
            return ScenePlayer.DispenserModel;
        }

        if (entity.Conditions.Has(PlayerConditions.Disguised) && enemy)
        {
            return list.ClassModel?.Invoke(entity.DisguiseClass);
        }

        if (entity.Conditions.Has(PlayerConditions.HalloweenGhostMode))
        {
            return entity.Team == SceneTeams.Blu ? ScenePlayer.GhostBlu : ScenePlayer.GhostRed;
        }

        // `pClass->GetModelName()`: the custom model when one is set (`tf_playerclass_shared.cpp:136`).
        return entity.CustomModel ?? list.ClassModel?.Invoke(entity.PlayerClass);
    }

    /// <summary>
    /// `C_TFPlayer::IsEnemyPlayer` (`c_tf_player.cpp:5384`): RED against BLU and BLU against RED, by the local player's
    /// `GetTeamNumber()`; false for any other local team. The coaching substitution (`:5391-5397`) is not ported.
    /// </summary>
    private bool IsEnemyPlayer(ClientEntity entity) =>
        list.Get(list.LocalPlayer)?.Team switch
        {
            SceneTeams.Red => entity.Team == SceneTeams.Blu,
            SceneTeams.Blu => entity.Team == SceneTeams.Red,
            _ => false,
        };

    /// <summary>
    /// `DT_BaseAnimating`'s receive. The interpolated arrays take only the elements the update carried: `PreDataUpdate`
    /// restored the last networked values and the unpack writes exactly what the delta names (`c_baseentity.cpp:2164-2167`),
    /// so a field sent without an animation time keeps its old value on the next update. The rest are plain fields.
    /// </summary>
    private static void ReceiveAnimating(ClientEntity entity, EntityState state, AnimationSent sent)
    {
        if (sent.Cycle)
        {
            entity.Cycle[0] = state.Cycle() ?? 0f;
        }

        IReadOnlyList<float> poses = state.PoseParameters();
        for (int i = 0; i < Math.Min(poses.Count, ClientEntity.MaxPoseParameters); i++)
        {
            if (sent.PoseParameter(i))
            {
                entity.PoseParameters[i] = poses[i];
            }
        }

        IReadOnlyList<float> controllers = state.BoneControllers();
        for (int i = 0; i < Math.Min(controllers.Count, ClientEntity.MaxBoneControllers); i++)
        {
            if (sent.Controller(i))
            {
                entity.EncodedControllers[i] = controllers[i];
            }
        }

        // `DT_OverlayVars`: the length proxy resizes before the elements' fields are written (`c_baseanimatingoverlay.cpp:114-119`).
        IReadOnlyList<SceneAnimationLayer> layers = state.AnimationLayerElements();
        ClientEntityList.ResizeLayers(entity, layers.Count);
        for (int element = 0; element < layers.Count; element++)
        {
            SceneAnimationLayer layer = layers[element];
            float[] live = entity.Layers[element].Data;
            WriteIfSent(live, ClientEntity.LayerSequence, layer.Sequence, sent.Layer(element, 0));
            WriteIfSent(live, ClientEntity.LayerCycle, layer.Cycle, sent.Layer(element, 1));
            WriteIfSent(live, ClientEntity.LayerPrevCycle, layer.PrevCycle, sent.Layer(element, 2));
            WriteIfSent(live, ClientEntity.LayerWeight, layer.Weight, sent.Layer(element, 3));
            WriteIfSent(live, ClientEntity.LayerOrder, layer.Order, sent.Layer(element, 4));
        }

        // A player's is his items', never the wire's (`RecalculatePlayerBodygroups` zeroes it).
        if (sent.Body && !entity.IsPlayer)
        {
            entity.BodyWritten();
        }

        // `RecvProxy_Sequence` marks the sequence received (`c_baseanimating.cpp:6540-6543`), and runs only for a carried one,
        // so a client's own `SetSequence( 0 )` (`tf_weaponbase.cpp:3480`) stays until the server restates it.
        if (sent.Sequence && state.AnimationSequence() is { } sequence)
        {
            entity.Sequence = sequence;
            entity.ReceivedSequence = true;
        }

        // `m_flPlaybackRate`, 1 from the constructor until sent (`c_baseanimating.cpp:706`).
        if (sent.PlaybackRate)
        {
            entity.PlaybackRate = state.PlaybackRate() ?? 1f;
        }

        if (sent.NewSequenceParity)
        {
            entity.NewSequenceParity = state.NewSequenceParity() ?? 0;
        }

        if (sent.ResetEventsParity)
        {
            entity.ResetEventsParity = state.ResetEventsParity() ?? 0;
        }

        entity.ClientSideAnimation = state.ClientSideAnimation() is { } clientSide && clientSide != 0;
        entity.ClientSideFrameReset = state.ClientSideFrameReset() is { } frameReset && frameReset != 0;
    }

    /// <summary>
    /// `DT_BaseViewModel`'s receive (`baseviewmodel_shared.cpp:577-596`), a `NOBASE` table, so its model, sequence and rate
    /// are its own. `RecvProxy_SequenceNum` (`:622-633`) restarts the animation on a new sequence: `m_flAnimTime = curtime`
    /// and `SetCycle( 0 )`. It runs for a number that was sent, so one the client put to 0, as the model lacks it, stays 0 (B1070).
    /// </summary>
    private void ReceiveViewModel(ClientEntity entity, EntityState state, EntityStateTable table, AnimationSent sent, float curtime)
    {
        entity.ModelPath = state.ViewmodelModelIndex() is { } model ? models?.Path(ModelPrecache.Unpack(model, protocol)) : null;
        if (sent.Sequence && state.ViewmodelSequence() is { } sequence && sequence != entity.Sequence)
        {
            entity.Sequence = sequence;
            entity.AnimTime = curtime;
            entity.Cycle[0] = 0f;
        }

        entity.PlaybackRate = state.ViewmodelPlaybackRate() ?? 1f;
        entity.AnimationParity = state.ViewmodelAnimationParity() ?? 0;
        entity.MuzzleFlashParity = state.ViewmodelMuzzleFlashParity() ?? 0;
        entity.NewSequenceParity = state.ViewmodelNewSequenceParity() ?? 0;
        entity.ResetEventsParity = state.ViewmodelResetEventsParity() ?? 0;
        entity.ViewModelSlot = state.ViewmodelSlot() ?? 0;
        entity.ViewModelOwner = state.ViewmodelOwner();
        int? shows = state.ViewmodelWeapon();
        if (entity.ViewModelWeapon is { } leaving && leaving != shows)
        {
            list.Get(leaving)?.HandsReleased();
        }

        // `RecvProxy_Weapon` (`:533-548`): "Restart animation at frame 0" when `m_hWeapon.Get()` is another weapon, or one where there was
        // none. A handle to a weapon that is not here is none, before and after.
        bool Here(int? weapon) => table.Resolve(weapon) is { } slot && list.Get(slot) is not null;

        int? handle = state.ViewmodelWeaponHandle();
        if (handle != entity.ViewModelWeaponHandle && (Here(entity.ViewModelWeaponHandle) || Here(handle)))
        {
            entity.Cycle[0] = 0f;
            entity.AnimTime = curtime;
        }

        entity.ViewModelWeaponHandle = handle;
        entity.ViewModelWeapon = shows;
    }

    /// <summary>One field of a layer, written only when the update carried it (<see cref="AnimationSent"/>'s field order).</summary>
    private static void WriteIfSent(float[] live, int field, float value, bool sent)
    {
        if (sent)
        {
            live[field] = value;
        }
    }
}
