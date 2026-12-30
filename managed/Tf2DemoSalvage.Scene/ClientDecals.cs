using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a map's assets hold that the decals read, as data (D214).</summary>
/// <param name="DecalMaterials">Decal material names to their table indices.</param>
/// <param name="Shaders">Each material's shader, by index.</param>
/// <param name="Lightmaps">The lightmap atlas's rectangles, by face.</param>
/// <param name="PlacedProps">The static props, by their index in the map's lump.</param>
public sealed record DecalAssets(
    IReadOnlyDictionary<string, int> DecalMaterials,
    IReadOnlyList<string> Shaders,
    IReadOnlyList<AtlasRect> Lightmaps,
    IReadOnlyDictionary<int, PlacedProp> PlacedProps);

/// <summary>What the client's decals are placed on and with: the loaded map's and the watcher's settings.</summary>
/// <param name="Faces">The map as the decal walk sees it.</param>
/// <param name="Impacts">The decal a struck surface takes.</param>
/// <param name="Assets">The map's loaded materials and static props.</param>
/// <param name="Surfaces">The game's surface properties, or null without a game.</param>
/// <param name="Bodies">The players' models as a host poses them; null for a map with no models.</param>
/// <param name="Appearance">What the installed game says a player looks like.</param>
/// <param name="MaxDecals">`r_decals`, read when the world's pool is made.</param>
/// <param name="MaxModelDecals">`r_maxmodeldecal`.</param>
public sealed record ClientDecalWorld(
    DecalWorld Faces,
    ImpactDecals Impacts,
    DecalAssets Assets,
    VphysicsSurfaceProps? Surfaces,
    HostBodies? Bodies,
    IPlayerAppearance Appearance,
    int MaxDecals,
    int MaxModelDecals)
{
    /// <summary>The map's geometry, which a step in snow is traced on; null for none.</summary>
    public MapLevel? Level { get; init; }

    /// <summary>What the shots are traced against, whose vcollides give a struck entity's face; null for none.</summary>
    public ShotWorld? Shots { get; init; }

    /// <summary>`cl_spraydisable`.</summary>
    public bool SpraysDisabled { get; init; }

    /// <summary>The item schema, which says whose steps leave Halloween's prints; null without an install.</summary>
    public ItemSchema? Items { get; init; }
}

/// <summary>
/// The decals the client holds (D283 group G): the world's (`R_DecalShoot`'s pool) and every model's (`CStudioRender`'s
/// lists), each placed in the frame its event fired, wiped and moved as the engine's data changes do it.
/// </summary>
/// <remarks>
/// <code>
/// CL_FireEvents:  C_TEWorldDecal / C_TEDecal → DecalShoot;  "Impact" and the client's own bullets → Impact →
///                 AddBrushModelDecal | AddDecalToStaticProp | C_TFPlayer::AddDecal
/// OnDataChanged:  RemoveAllDecals on a new disguise class (c_tf_player.cpp:4438), a heal to full or an übercharge (:4474),
///                 a disguise put on or lost (:4591-4600); OnAddStealthed's (tf_player_shared.cpp:6965)
/// instance freed: another model (c_baseentity.cpp:1786), the entity released (:1231)
/// CreateTFRagdoll: SnatchModelInstance — a dead player's marks are his corpse's (c_tf_player.cpp:750)
/// </code>
///
/// **State, not a function of the tick**: the pool is what every shot before it left, the oldest pushed out, so it is copied
/// with the host and a seek that resumes a checkpoint holds the playthrough's (D270).
///
/// *Not built:* `AddDecal`'s Raid-mode refusal, whose mode TF2 does not ship.
/// </remarks>
/// <param name="world">The loaded map's, asked when there is something to place: null before a map, when what fired waits for it.</param>
public sealed class ClientDecals(Func<ClientDecalWorld?> world) : IClientFrameStep
{
    /// <summary>`FL_DUCKING`.</summary>
    private const int Ducking = 1 << 1;

    /// <summary>`TF_VISION_FILTER_PYRO`.</summary>
    private const int PyroVision = 1;

    /// <summary>The world's, its doors' and its other brush models' decals; null before the first with a map loaded.</summary>
    public WorldDecals? World { get; private set; }

    /// <summary>
    /// Every model's decals, a static prop's under <see cref="ModelDecals.StaticPropKey"/> and a corpse's under its drawn index
    /// (<see cref="RagdollProps.FirstCorpseEntityIndex"/>). **One pool for every model**, as `CStudioRender` keeps.
    /// </summary>
    public ModelDecals Models { get; } = new();

    /// <summary>How often a model's hit placed no decal, by reason: the control that a missing decal was refused.</summary>
    public Dictionary<string, int> Refusals { get; } = [];

    /// <summary>The models of entities holding decals, by their key in <see cref="Models"/>, with what a wipe compares.</summary>
    private readonly Dictionary<int, Holder> _holders = [];

    private int _event;
    private int _impact;
    private int _dispatch;
    private int _corpse;

    /// <summary>What a host's client holds.</summary>
    /// <param name="host">The host, or null.</param>
    /// <returns>Its decals; null with no host.</returns>
    public static ClientDecals? Of(DemoHost? host) => host?.Entities?.ClientDecals as ClientDecals;

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.Entities is not { } list)
        {
            return;
        }

        // `ProcessOnDataChangedEvents`, a corpse's creation among them, before `CL_FireEvents`.
        WipeChanged(host, list);
        GiveToCorpses(host, list);
        StepInSnow(host, list);
        Splash(host);
        ShootFired(host, list);
    }

    /// <summary>
    /// The blood of the pieces that landed, `UTIL_DecalTrace( &amp;tr, "Blood" )` with no trace behind it: `te->Decal` on the world at the place of
    /// contact (B1230). In `PhysicsSimulate`, before `CL_FireEvents`.
    /// </summary>
    private void Splash(DemoHost host)
    {
        // `UTIL_ShouldShowBlood` (`util_shared.cpp:841-847`) asks `violence_hblood` alone: no Pyrovision and no truce hides this blood.
        if (ClientPhysics.Of(host)?.Splats is not { Count: > 0 } splats || world() is not { } at ||
            (int)MapClientProps.Number("violence_hblood", host.Entities?.ClientConVars) == 0)
        {
            return;
        }

        World ??= new WorldDecals(at.Faces, at.MaxDecals);

        for (int index = 0; index < splats.Count; index++)
        {
            if (at.Impacts.Named("Blood", SeededDraw.For(SeededDraw.Of(host.PlaybackTick, index))) is { } material)
            {
                World.Shoot(material, splats[index]);
            }
        }
    }

    /// <summary>`SURFACE_SNOW` and `PLAYER_HALFWIDTH` (`c_tf_player.cpp:9062-9063`), and `COORD_EXTENT * 1.74`.</summary>
    private const int Snow = 91;

    private const float FootAside = 10f, FootReach = 2f * 16384f * 1.74f;

    /// <summary>
    /// `C_TFPlayer::FireEvent`'s step past its sound (`c_tf_player.cpp:9075-9124`): for one running and neither cloaked nor
    /// disguised, a puff and a print where it is snow, then Halloween's prints. In `Simulate`, before `CL_FireEvents`.
    /// </summary>
    private void StepInSnow(DemoHost host, ClientEntityList list)
    {
        ClientDecalWorld? asked = null;

        if (list.FiredEvents.Count == 0)
        {
            return;
        }

        SolidBrushEntities? doors = null;

        foreach ((ClientEntity entity, StudioEvent fired) in list.FiredEvents)
        {
            if (fired.Id != StudioEvent.FootstepId || !entity.IsPlayer || (asked ??= world()) is not { Level: { } level } at ||
                host.EstimatedVelocityOf(entity) is not (float x, float y, _) || (MathF.Abs(x) <= 150f && MathF.Abs(y) <= 150f) ||
                host.PlayerOf(entity) is not { } player || player.Conditions.IsStealthed ||
                player.Conditions.Has(PlayerConditions.Disguised))
            {
                continue;
            }

            doors ??= DemoMoments.DoorsOf(host, level.BrushModels);
            BspTrace ground = level.GroundTrace((player.X, player.Y, player.Z), doors.Standing);

            // `t_pSurface`: nothing underfoot leaves nothing.
            if (ground.Fraction >= 1f || at.Surfaces?.GetSurfaceData(at.Impacts.SurfacePropOfTrace(ground)) is not { } surface)
            {
                continue;
            }

            if (surface.GameMaterial == Snow)
            {
                host.Effects.Dispatches.CreateStep(entity.Index, "snow_steppuff01", host.PlaybackTick, (entity.LocalOrigin, entity.LocalAngles));
                Print(host, at, level, doors, entity, player);
            }

            if (HalloweenFootsteps.Of(host, at.Items, player) is { } print)
            {
                host.Effects.Dispatches.CreateStep(
                    entity.Index, print.System, host.PlaybackTick, (entity.LocalOrigin, entity.LocalAngles), print.Colour);
            }
        }
    }

    /// <summary>The print of the foot he steps on, straight down from ten units beside him.</summary>
    private void Print(DemoHost host, ClientDecalWorld at, MapLevel level, SolidBrushEntities doors, ClientEntity entity, ScenePlayer player)
    {
        (float pitch, float yaw, float roll) = entity.LocalAngles;
        (float rx, float ry, float rz) = AngleVectors.Right(pitch, yaw, roll);
        float aside = entity.IsFootprintOnLeft ? -FootAside : FootAside;
        (float X, float Y, float Z) hip = (player.X + (rx * aside), player.Y + (ry * aside), player.Z + (rz * aside));
        BspTrace hit = level.Trace(hip, (hip.X, hip.Y, hip.Z - FootReach), 0f, doors.Standing);

        // `UTIL_DecalTrace` drops a trace that hit nothing (`util_shared.cpp:863-870`); the foot changes all the same.
        if (hit.Fraction < 1f && at.Impacts.Named(entity.IsFootprintOnLeft ? "footprintL_snow" : "footprintR_snow") is { } material)
        {
            (float X, float Y, float Z) end = (hip.X, hip.Y, hip.Z - (FootReach * hit.Fraction));
            World ??= new WorldDecals(at.Faces, at.MaxDecals);
            Models.PerModel = at.MaxModelDecals;
            Place(at, World, material, new ShotImpact(-1, 0, host.PlaybackTick, entity.Index, entity.Team, hip, end, end, hit.Texinfo, hit.Normal)
            {
                StaticProp = hit.StaticProp,
                Brush = hit.BrushEntity >= 0 ? doors.Of(hit.BrushEntity) : null,
            });
        }

        entity.IsFootprintOnLeft = !entity.IsFootprintOnLeft;
    }

    /// <summary>An entity whose model holds decals.</summary>
    /// <param name="entity">The client object the model instance belongs to.</param>
    private sealed class Holder(ClientEntity entity)
    {
        /// <summary>The client object: another in its slot is another model instance, which holds none.</summary>
        public ClientEntity Entity { get; } = entity;

        /// <summary>For a player, the packet his state below was received in.</summary>
        public int Packet { get; set; }

        public int? Health { get; set; }

        public int? DisguiseClass { get; set; }

        public bool Disguised { get; set; }

        public bool Stealthed { get; set; }

        public string? Model { get; set; }

        /// <summary>`m_iHealth`, his own, which `OnDataChanged` compares; the resource's where the demo sends no other.</summary>
        private static int? HealthOf(ScenePlayer player) => player.EntityHealth ?? player.Health;

        /// <summary>Takes a player's state as the last packet left it; a player not drawn keeps the model he had.</summary>
        public void Take(ScenePlayer player, string? model, int packet)
        {
            Packet = packet;
            Health = HealthOf(player);
            DisguiseClass = player.DisguiseClass;
            Disguised = player.Conditions.Has(PlayerConditions.Disguised);
            Stealthed = player.Conditions.IsStealthed;
            Model = model ?? Model;
        }

        /// <summary>Whether going to this state makes `C_TFPlayer` drop his decals.</summary>
        public bool WipedBy(ScenePlayer now, string? model) =>
            (HealthOf(now) is { } health && health > Health && health >= now.MaxHealth) || now.Conditions.IsInvulnerable
            || now.DisguiseClass != DisguiseClass
            || now.Conditions.Has(PlayerConditions.Disguised) != Disguised
            || (now.Conditions.IsStealthed && !Stealthed)
            || (model is not null && Model is not null && !string.Equals(model, Model, StringComparison.OrdinalIgnoreCase));
    }

    private void WipeChanged(DemoHost host, ClientEntityList list)
    {
        // Removing while walking a dictionary is allowed; nothing is added here.
        foreach ((int key, Holder holder) in _holders)
        {
            if (!Models.Holds(key))
            {
                _holders.Remove(key);
            }
            else if (!ReferenceEquals(list.Get(holder.Entity.Index), holder.Entity) || Wiped(host, holder))
            {
                Models.Clear(key);
                _holders.Remove(key);
            }
        }
    }

    /// <summary>Whether a player's `OnDataChanged` this frame drops his decals; false for one no packet reached, and for a corpse.</summary>
    private bool Wiped(DemoHost host, Holder holder)
    {
        if (!holder.Entity.IsPlayer)
        {
            // `SetModelPointer` destroys the instance, decals and all (`c_baseentity.cpp:1782-1791`): a sentry upgraded, say.
            // Not of a corpse, which came by its decals under the player's model it is drawn with.
            return holder.Model is { } held && !string.Equals(held, holder.Entity.ModelPath, StringComparison.OrdinalIgnoreCase)
                || HealedToFull(host, holder);
        }

        if (host.Table is not { } table || !table.TryGet(holder.Entity.Index, out EntityState? state) ||
            state.UpdatedInPacket == holder.Packet || host.PlayerOf(holder.Entity) is not { } now)
        {
            return false;
        }

        string? model = world() is { } at ? PlayerProps.ModelFor(now, at.Appearance) : null;
        bool wiped = holder.WipedBy(now, model);
        holder.Take(now, model, state.UpdatedInPacket);

        return wiped;
    }

    /// <summary>`CreateTFRagdoll`'s `pPlayer->SnatchModelInstance( this )`, for each corpse built this frame.</summary>
    private void GiveToCorpses(DemoHost host, ClientEntityList list)
    {
        IReadOnlyList<SceneRagdoll> corpses = host.Corpses.All;

        for (; _corpse < corpses.Count; _corpse++)
        {
            SceneRagdoll corpse = corpses[_corpse];

            // One released before its event ran was never built (`CorpseFeed`), and `!pPlayer->IsDormant()`.
            if (corpse.LastTick < corpse.FirstTick || corpse.PlayerIndex is not { } player || !Models.Holds(player) ||
                list.Get(player) is not { IsDormant: false } || list.Get(corpse.EntityIndex) is not { } body)
            {
                continue;
            }

            int key = RagdollProps.FirstCorpseEntityIndex + _corpse;
            _holders.Remove(player);

            if (key >= ViewmodelScene.ArmsEntityIndex)
            {
                // Past the indices a corpse is drawn under (`RagdollProps`).
                Models.Clear(player);
                continue;
            }

            Models.Move(player, key);
            _holders[key] = new Holder(body);
        }
    }

    /// <summary>Shoots what fired since the last frame, in the order it fired.</summary>
    private void ShootFired(DemoHost host, ClientEntityList list)
    {
        IReadOnlyList<SceneDecal> events = host.Effects.Decals.All;
        IReadOnlyList<ShotImpact> impacts = DemoMoments.ShotsOf(host)?.Impacts ?? [];
        IReadOnlyList<SceneEffectDispatch> dispatches = host.Effects.Dispatches.All;

        if ((_event == events.Count && _impact == impacts.Count && _dispatch == dispatches.Count) || world() is not { } at)
        {
            return;
        }

        World ??= new WorldDecals(at.Faces, at.MaxDecals);
        Models.PerModel = at.MaxModelDecals;
        Shooting frame = new(host, list, at);

        while (true)
        {
            int eventAt = _event < events.Count ? events[_event].TempEntity : int.MaxValue;
            int impactAt = _impact < impacts.Count ? impacts[_impact].Place : int.MaxValue;
            int dispatchAt = _dispatch < dispatches.Count ? dispatches[_dispatch].TempEntity : int.MaxValue;

            if (eventAt == int.MaxValue && impactAt == int.MaxValue && dispatchAt == int.MaxValue)
            {
                return;
            }

            // A placed mark has the place of the temp entity fired last before it was read, which goes first (B1263).
            int others = Math.Min(impactAt, dispatchAt);

            if (eventAt < others || (eventAt == others && events[_event].Kind != SceneDecalKind.Placed))
            {
                ShootEvent(frame, World, events[_event++]);
            }
            else if (impactAt <= dispatchAt)
            {
                ShootImpact(frame, World, impacts[_impact++]);
            }
            else
            {
                ShootDispatch(frame, dispatches[_dispatch], _dispatch++);
            }
        }
    }

    /// <summary>
    /// Whether an `"Impact"` on an entity leaves it with a trace that struck, but for the rays: false where `Impact` finds no decal or skips a
    /// flesh one (`fx_impact.cpp:127-146`), or `C_TFPlayer::AddDecal` returns before it traces (`c_tf_player.cpp:7883-7906`), and so answers
    /// false (`:181-184`, B795).
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="impacts">The map's decals.</param>
    /// <param name="surfaceProp">`m_nSurfaceProp`.</param>
    /// <param name="damageType">`m_nDamageType`.</param>
    /// <param name="entity">The struck entity, or null.</param>
    /// <returns>Whether it does.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="impacts"/> is null.</exception>
    public static bool Marks(DemoHost host, ImpactDecals impacts, int surfaceProp, int damageType, ClientEntity? entity)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(impacts);

        // The weighted pick chooses among a group's decals, not whether there is one.
        return (entity is not { IsPlayer: true } || host.PlayerOf(entity) is not { } player || !(Hides(player) || player.Conditions.IsInvulnerable)) &&
            impacts.ForEntity(
                surfaceProp, damageType, entity?.RenderMode ?? RenderModes.Normal, static (low, _) => low, IsBloodless(host)) is not null;
    }

    /// <summary>
    /// Whether `Impact` skips a flesh decal now: `IsLocalPlayerUsingVisionFilterFlags( TF_VISION_FILTER_PYRO )` or `IsTruceActive()`
    /// (`fx_impact.cpp:139`); `UTIL_IsLowViolence()` is a build of the game no install here is.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <returns>Whether it does.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public static bool IsBloodless(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return (host.RenderVision.Vision & PyroVision) != 0 || host.Frame?.Rules.TruceActive is true;
    }

    /// <summary>Whether a player takes no mark at all: stealthed, disguised or a giant (`c_tf_player.cpp:7886-7898`).</summary>
    private static bool Hides(ScenePlayer player) =>
        player.Conditions.IsStealthed || player.Conditions.Has(PlayerConditions.Disguised) || player.IsMiniBoss;

    /// <summary>One frame's shooting: its host and map, and its players and what they wear, read once if a player is struck.</summary>
    private sealed record Shooting(DemoHost Host, ClientEntityList List, ClientDecalWorld At)
    {
        /// <summary><see cref="IsBloodless"/>, read once.</summary>
        public bool Bloodless { get; } = IsBloodless(Host);

        private SolidBrushEntities? _doors;

        /// <summary>The brush entities where they stand.</summary>
        public SolidBrushEntities Doors => _doors ??= DemoMoments.DoorsOf(Host, At.Level?.BrushModels);

        private ShotPoses? _poses;

        public ShotPoses Poses => _poses ??= ShotPoses.Of(Host, At.Appearance);
    }

    /// <remarks>
    /// `C_TEWorldDecal` shoots at its origin. `TE_Decal` (`c_te_decal.cpp:119-147`) sends a world decal with a hitbox to that
    /// static prop, and any other to its entity's `AddDecal( start, pos, pos, … doTrace: false )`: a brush model's is shot at
    /// the origin, a studio model's projected down the ray, a tenth longer, with no trace first.
    /// </remarks>
    private void ShootEvent(Shooting frame, WorldDecals pool, SceneDecal decal)
    {
        if (decal.Kind == SceneDecalKind.Player)
        {
            Spray(frame, pool, decal);
            return;
        }

        Vector3 end = new(decal.Origin.X, decal.Origin.Y, decal.Origin.Z);
        Vector3 start = new(decal.Start.X, decal.Start.Y, decal.Start.Z);
        ClientEntity? entity = decal.Kind == SceneDecalKind.Entity && decal.Entity > 0 ? frame.List.Get(decal.Entity) : null;
        ScenePlayer? player = entity is { IsPlayer: true } ? PlayerOf(frame, entity.Index) : null;

        // His gates come before anything asks what the decal is.
        if (player is { } struck && Gate(frame.Host, struck, start, end, decal.Tick, given: true) is { } gated)
        {
            Refuse(gated);
            return;
        }

        if (frame.Host.Effects.Decals.Names.Name(decal.Index) is not { } name || frame.At.Impacts.Materials.Resolve(name) is not { } material)
        {
            return;
        }

        if (decal.Kind == SceneDecalKind.Placed)
        {
            // `r_decals 0` takes none, and the place is in the model's own frame already (`0x1801fce90`, with no origin and no angles).
            if (frame.At.MaxDecals == 0)
            {
                return;
            }

            if (decal.Entity == 0)
            {
                pool.Shoot(material, end, 0, -1, decal.IsPermanent);
            }
            else if (decal.Model is null)
            {
                // `CTEBSPDecal`'s is in the world, and its model is whatever the entity has (`c_te_bspdecal.cpp:87-102`).
                if (frame.Doors.Of(decal.Entity) is { } brush)
                {
                    pool.Shoot(material, brush.ToModel(end), brush.HeadNode, brush.Entity, decal.IsPermanent);
                }
            }
            else if (frame.At.Level?.BrushModels is { } models && SolidBrushEntities.HeadNode(decal.Model, models) is { } head)
            {
                pool.Shoot(material, end, head, decal.Entity, decal.IsPermanent);
            }
        }
        else if (decal.Kind == SceneDecalKind.World || (decal.Entity == 0 && decal.Hitbox == 0))
        {
            pool.Shoot(material, end);
        }
        else if (decal.Entity == 0)
        {
            Refuse(RefusalOfPropEvent(frame.At.Assets, decal.Hitbox - 1, (start, end - start), material));
        }
        else if (entity is not null)
        {
            ShootEntityEvent(frame, pool, entity, player, (start, (end - start) * 1.1f), end, material);
        }
    }

    /// <summary>`TE_PlayerDecal` (`c_te_playerdecal.cpp:205-256`): a player's spray, where this machine has its picture.</summary>
    private void Spray(Shooting frame, WorldDecals pool, SceneDecal decal)
    {
        if (frame.At.SpraysDisabled || frame.At.MaxDecals == 0 || (decal.Entity != 0 && frame.List.Get(decal.Entity) is null) ||
            !frame.Host.Roster.TryGetValue(decal.Player, out PlayerInfo owner) || owner.Logo is not { } logo)
        {
            return;
        }

        if (frame.At.Impacts.Materials.Resolve(PlayerSprays.Material(decal.Player, logo)) is not { } material)
        {
            Refuse("spray not on this machine");
            return;
        }

        Vector3 at = new(decal.Origin.X, decal.Origin.Y, decal.Origin.Z);

        if (decal.Entity == 0)
        {
            pool.Spray(material, at, decal.Player, (0, -1));
        }
        else if (frame.Doors.Of(decal.Entity) is { } brush)
        {
            pool.Spray(material, brush.ToModel(at), decal.Player, (brush.HeadNode, brush.Entity));
        }
        else
        {
            pool.Spray(material, at, decal.Player, brush: null);
        }
    }

    private string? RefusalOfPropEvent(DecalAssets assets, int prop, (Vector3 Start, Vector3 Delta) ray, DecalMaterial material)
    {
        if (!assets.PlacedProps.TryGetValue(prop, out PlacedProp placed))
        {
            return "prop not drawn";
        }

        if (material.Fades)
        {
            return FadingDecal;
        }

        if (!assets.DecalMaterials.TryGetValue(OnModel(material), out int index))
        {
            return $"model material not loaded: {OnModel(material)}";
        }

        // `AddColorDecalToStaticProp` (engine.dll `0x180202670`, which `AddDecalToStaticProp` calls): untraced, the ray as it was
        // given and `noPokeThru` clear.
        return Models.AddClipped(
            ModelDecals.StaticPropKey(prop), InWorld(placed), ray.Start, ray.Delta, Radius(material), index, noPokeThru: false)
            ? null
            : "took no triangle";
    }

    private void ShootEntityEvent(
        Shooting frame,
        WorldDecals pool,
        ClientEntity entity,
        ScenePlayer? player,
        (Vector3 Start, Vector3 Delta) ray,
        Vector3 end,
        DecalMaterial material)
    {
        if (frame.Doors.Of(entity.Index) is { } brush)
        {
            pool.Shoot(material, brush.ToModel(end), brush.HeadNode, brush.Entity);
            return;
        }

        if (material.Fades)
        {
            Refuse(FadingDecal);
            return;
        }

        if (!frame.At.Assets.DecalMaterials.TryGetValue(OnModel(material), out int index))
        {
            Refuse("no decal material");
            return;
        }

        if (frame.At.Bodies?.Skin(frame.Poses, entity.Index) is not { } skin)
        {
            Refuse("no skinned model");
            return;
        }

        if (!Models.Add(entity.Index, skin.Vertices, skin.Bones, ray.Start, ray.Delta, Radius(material), index, skin.Drawn))
        {
            Refuse("took no triangle");
            return;
        }

        Hold(frame, entity, player);
    }

    /// <summary>Remembers an entity whose model took a decal, with what a wipe of it compares.</summary>
    private void Hold(Shooting frame, ClientEntity entity, ScenePlayer? player)
    {
        if (_holders.ContainsKey(entity.Index))
        {
            return;
        }

        Holder holder = new(entity) { Model = entity.ModelPath };

        if (player is { } struck)
        {
            holder.Take(
                struck,
                PlayerProps.ModelFor(struck, frame.At.Appearance),
                frame.Host.Table is { } table && table.TryGet(entity.Index, out EntityState? state) ? state.UpdatedInPacket : 0);
        }
        else
        {
            _ = HealedToFull(frame.Host, holder);
        }

        _holders[entity.Index] = holder;
    }

    private void ShootImpact(Shooting frame, WorldDecals pool, ShotImpact impact)
    {
        // Into water: `ImpactWaterTrace`'s splash and none of the regular effects (`BulletWater`).
        if (impact.WaterEntry is not null)
        {
            return;
        }

        if (impact.Struck is { } struck)
        {
            ShootStruck(frame, impact, struck);
            return;
        }

        if (impact.Solid is { } solid)
        {
            if (solid.Takes(impact))
            {
                ShootSolid(
                    frame, Dispatched(impact, solid.Entity, solid.SurfaceProp), SeededDraw.For(SeededDraw.Of(impact.Shot, impact.Bullet)));
            }

            return;
        }

        if (frame.At.Impacts.For(impact, frame.Bloodless) is not { } material)
        {
            if (impact.StaticProp >= 0)
            {
                Refuse("no decal material");
            }

            return;
        }

        Place(frame.At, pool, material, impact);
    }

    /// <summary>Puts a decal where a trace of the map ended: on a static prop, a brush entity or the world.</summary>
    private void Place(ClientDecalWorld at, WorldDecals pool, DecalMaterial material, ShotImpact impact)
    {
        // A static prop's hit goes to `AddDecalToStaticProp` alone — never into the brushes behind it.
        if (impact.StaticProp >= 0)
        {
            Refuse(RefusalOfProp(at.Assets, impact, material));
            return;
        }

        Vector3 end = new(impact.End.X, impact.End.Y, impact.End.Z);

        if (impact.Brush is { } brush)
        {
            pool.Shoot(material, brush.ToModel(end), brush.HeadNode, brush.Entity);
        }
        else
        {
            pool.Shoot(material, end);
        }
    }

    private void Refuse(string? why)
    {
        if (why is not null)
        {
            Refusals[why] = Refusals.GetValueOrDefault(why) + 1;
        }
    }

    /// <summary>The prop corners a decal shot projects onto, reused across shots and only grown (finding 80); one a thread, as two hosts play.</summary>
    [ThreadStatic]
    private static WorldVertex[]? _propInWorld;

    /// <summary>Places a static prop's decal, or says why not.</summary>
    /// <remarks>
    /// `fx_impact.cpp`'s `Impact` calls `AddDecalToStaticProp( vecStart, traceExt, hitbox − 1, decal, doTrace: true )`, whose
    /// body is engine.dll `0x180202670`: trace the prop, and on a `SOLID_VPHYSICS` one cast again from the hit one unit into the
    /// face with `noPokeThru`, the shape of `C_BaseEntity::AddStudioDecal` (`c_baseentity.cpp:3640`).
    /// </remarks>
    private string? RefusalOfProp(DecalAssets assets, ShotImpact impact, DecalMaterial material)
    {
        if (!assets.PlacedProps.TryGetValue(impact.StaticProp, out PlacedProp placed))
        {
            return "prop not drawn";
        }

        if (material.Fades)
        {
            return FadingDecal;
        }

        if (!assets.DecalMaterials.TryGetValue(OnModel(material), out int index))
        {
            return $"model material not loaded: {OnModel(material)}";
        }

        // Every static prop a trace here stops on is `SOLID_VPHYSICS` (`StaticPropCollision`), so its face is always asked for.
        (Vector3 Start, Vector3 Delta)? into = IntoFace(
            new Vector3(impact.End.X, impact.End.Y, impact.End.Z), new Vector3(impact.Normal.X, impact.Normal.Y, impact.Normal.Z));

        if ((into ?? ServerImpacts.DecalRay(Dispatched(impact, 0, -1))) is not { } ray)
        {
            return "no ray";
        }

        return Models.AddClipped(
            ModelDecals.StaticPropKey(impact.StaticProp), InWorld(placed), ray.Start, ray.Delta, Radius(material), index,
            noPokeThru: into is not null)
            ? null
            : "took no triangle";
    }

    /// <summary>A static prop's corners where the map put it, in this thread's buffer: good until its next prop.</summary>
    private static ArraySegment<WorldVertex> InWorld(PlacedProp placed)
    {
        if (_propInWorld is null || _propInWorld.Length < placed.Shape.Positions.Length)
        {
            _propInWorld = new WorldVertex[placed.Shape.Positions.Length];
        }

        return new ArraySegment<WorldVertex>(_propInWorld, 0, placed.InWorld(_propInWorld));
    }

    /// <summary>The material a decal draws with on a model: its `$modelmaterial`, else its own.</summary>
    private static string OnModel(DecalMaterial material) => material.ModelMaterial ?? material.Draws ?? material.Name;

    /// <summary>`CModelRender::AddDecal`: `max( w, h ) · $decalScale / 2`.</summary>
    private static float Radius(DecalMaterial material) =>
        MathF.Max(material.Width, material.Height) * (material.DecalScale > 0f ? material.DecalScale : 1f) * 0.5f;

    /// <summary>
    /// The client's own bullet, stopped by a player: `FireBullet` calls `UTIL_ImpactTrace` on any struck entity not on the
    /// shooter's team (`tf_player_shared.cpp:10524`), and `C_BaseEntity::ImpactTrace` dispatches `"Impact"` with the trace's
    /// end, start and surface.
    /// </summary>
    /// <remarks>
    /// *Interpolated:* the surface is `flesh`, what TF2's player bones declare, rather than read from the struck hitbox's bone.
    /// </remarks>
    private void ShootStruck(Shooting frame, ShotImpact bullet, int struck)
    {
        if (PlayerOf(frame, struck) is { } victim && victim.Team == bullet.Team)
        {
            return;
        }

        int flesh = frame.At.Surfaces?.GetSurfaceIndex("flesh") ?? -1;

        ShootPlayer(frame, Dispatched(bullet, struck, flesh), SeededDraw.For(SeededDraw.Of(bullet.Shot, bullet.Bullet)));
    }

    /// <summary>The `"Impact"` a client's bullet dispatches on the entity it struck.</summary>
    private static SceneEffectDispatch Dispatched(ShotImpact bullet, int entity, int surfaceProp) =>
        new(bullet.Tick, 0, bullet.End, bullet.Start, default, default, 0, 0f, 0, surfaceProp, 0, bullet.DamageType, 0, entity, 0);

    /// <summary>
    /// `C_BaseEntity::AddDecal` on a studio model that is no player's (`c_baseentity.cpp:3720-3746`): a building's, a
    /// projectile's, a prop's (B964).
    /// </summary>
    /// <param name="frame">The frame's shooting.</param>
    /// <param name="impact">The impact.</param>
    /// <param name="draw">The weighted pick's draw.</param>
    private void ShootSolid(Shooting frame, SceneEffectDispatch impact, Func<float, float, float> draw)
    {
        string? refused = RefusalOfSolid(frame, impact, draw);
        Refuse(refused);

        if (refused is null && frame.List.Get(impact.Entity) is { } entity)
        {
            Hold(frame, entity, player: null);
        }
    }

    private const string Missed = "the ray misses the entity";

    /// <summary>`CModelRender::AddDecal`'s refusal of `$decalFadeDuration` (engine.dll `0x1800edc60`).</summary>
    private const string FadingDecal = "a decal that fades goes on no model";

    /// <remarks>
    /// `AddStudioDecal` traces the entity again down the longer ray, and on a `SOLID_VPHYSICS` one shoots from where that
    /// stopped, one unit into the face it struck: "since we have more accurate info, we can avoid pokethru"
    /// (`c_baseentity.cpp:3618-3654`).
    /// </remarks>
    private string? RefusalOfSolid(Shooting frame, SceneEffectDispatch impact, Func<float, float, float> draw)
    {
        if (ServerImpacts.DecalRay(impact) is not { } ray || frame.At.Bodies is not { } bodies ||
            bodies.Strike(frame.Poses, impact.Entity, ray.Start, ray.Delta) is not { Fraction: < 1f })
        {
            return Missed;
        }

        if (BulletSolids.Placed(frame.Host, impact.Entity) is not { } prop || !BulletSolids.ByItsCollide(prop.Collision))
        {
            return PlaceOnModel(frame, impact, bodies, ray, draw);
        }

        if (frame.At.Shots is not { } shots || ClientShots.Against(shots, prop, ray.Start, ray.Start + ray.Delta) is not { } face)
        {
            return Missed;
        }

        (Vector3 Start, Vector3 Delta)? into = IntoFace(ray.Start + (ray.Delta * face.Fraction), face.Normal);
        return PlaceOnModel(frame, impact, bodies, into ?? ray, draw, noPokeThru: into is not null);
    }

    /// <summary>`betterRay`: from the hit, one unit into the face; null for a trace that began inside, which met no face.</summary>
    private static (Vector3 Start, Vector3 Delta)? IntoFace(Vector3 end, Vector3 normal) =>
        normal == Vector3.Zero ? null : (end, -normal);

    /// <summary>Puts a decal on a struck entity's posed model, or says why not.</summary>
    private string? PlaceOnModel(
        Shooting frame,
        SceneEffectDispatch impact,
        HostBodies bodies,
        (Vector3 Start, Vector3 Delta) ray,
        Func<float, float, float> draw,
        bool noPokeThru = false)
    {
        int renderMode = frame.List.Get(impact.Entity)?.RenderMode ?? RenderModes.Normal;

        if (frame.At.Impacts.ForEntity(impact.SurfaceProp, impact.DamageType, renderMode, draw, frame.Bloodless) is not { } decal)
        {
            return "no decal material";
        }

        if (decal.Fades)
        {
            return FadingDecal;
        }

        if (!frame.At.Assets.DecalMaterials.TryGetValue(OnModel(decal), out int material))
        {
            return "no decal material";
        }

        if (bodies.Skin(frame.Poses, impact.Entity) is not { } skin)
        {
            return "no skinned model";
        }

        return Models.Add(impact.Entity, skin.Vertices, skin.Bones, ray.Start, ray.Delta, Radius(decal), material, skin.Drawn, noPokeThru)
            ? null
            : "took no triangle";
    }

    /// <summary>
    /// `C_BaseObject::OnDataChanged`: "If we were just fully healed, remove all decals" (`c_baseobject.cpp:249-253`). Takes the
    /// building's health as it is now.
    /// </summary>
    private static bool HealedToFull(DemoHost host, Holder holder)
    {
        if (host.Table is not { } table || !table.TryGet(holder.Entity.Index, out EntityState? state) ||
            state.Integer("DT_BaseObject.m_iHealth") is not { } health)
        {
            return false;
        }

        bool healed = health > holder.Health && health == state.Integer("DT_BaseObject.m_iMaxHealth");
        holder.Health = health;
        return healed;
    }

    /// <summary>The server's own `"Impact"` on an entity; on the world it is one of the impacts.</summary>
    private void ShootDispatch(Shooting frame, SceneEffectDispatch dispatch, int index)
    {
        if (dispatch.Entity <= 0 || !string.Equals(frame.Host.EffectName(dispatch.Name), ServerImpacts.ImpactEffect, StringComparison.Ordinal))
        {
            return;
        }

        if (frame.List.Get(dispatch.Entity) is { IsPlayer: false })
        {
            if (ServerImpacts.Impacts(dispatch))
            {
                ShootSolid(frame, dispatch, SeededDraw.For(SeededDraw.Of(-1 - index, 0)));
            }

            return;
        }

        ShootPlayer(frame, dispatch, SeededDraw.For(SeededDraw.Of(-1 - index, 0)));
    }

    private static ScenePlayer? PlayerOf(Shooting frame, int entity)
    {
        foreach (ScenePlayer player in frame.Poses.Players)
        {
            if (player.EntityIndex == entity)
            {
                return player;
            }
        }

        return null;
    }

    private void ShootPlayer(Shooting frame, SceneEffectDispatch impact, Func<float, float, float> draw)
    {
        if (PlayerOf(frame, impact.Entity) is not { } struck || frame.List.Get(impact.Entity) is not { } entity)
        {
            Refuse("no player here");
            return;
        }

        string? refused = RefusalOfPlayer(frame, impact, struck, draw);
        Refuse(refused);

        if (refused is null)
        {
            Hold(frame, entity, struck);
        }
    }

    /// <summary>How far short of the ray's end an invulnerable player's ricochet is.</summary>
    private const float RicochetBack = 8f;

    /// <summary>
    /// What `C_TFPlayer::AddDecal` refuses before the base (`c_tf_player.cpp:7883-7906`): one stealthed, disguised or a giant
    /// takes nothing, and one invulnerable throws `Ricochet( rayEnd - ( vecDir * 8 ), -vecDir )` in its place (B964).
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="player">The player.</param>
    /// <param name="rayStart">`rayStart`.</param>
    /// <param name="rayEnd">`rayEnd`.</param>
    /// <param name="tick">The tick of what struck him.</param>
    /// <param name="given">Whether he was given a decal at all.</param>
    /// <returns>Why he takes none, or null.</returns>
    private static string? Gate(DemoHost host, ScenePlayer player, Vector3 rayStart, Vector3 rayEnd, int tick, bool given)
    {
        if (Hides(player))
        {
            return "stealthed, disguised or a giant";
        }

        if (!player.Conditions.IsInvulnerable)
        {
            return null;
        }

        // `VectorNormalize` leaves a zero vector zero.
        Vector3 along = rayEnd == rayStart ? default : Vector3.Normalize(rayEnd - rayStart);
        Vector3 at = rayEnd - (along * RicochetBack);

        if (given)
        {
            host.Effects.Sparks.Ricochet(tick, (at.X, at.Y, at.Z), (-along.X, -along.Y, -along.Z));
        }

        return "invulnerable";
    }

    /// <summary>Puts an impact's decal on the struck player's model, or says why not, in the engine's order.</summary>
    /// <remarks>
    /// <code>
    /// ImpactCallback:       m_nDamageType against his team, and a spy disguised as the shooter's (B796)
    /// Impact:               GetImpactDecal → DamageDecal → TranslateDecalForGameMaterial; none, or a flesh one skipped
    /// C_TFPlayer::AddDecal: stealthed, TF_COND_DISGUISED, IsMiniBoss(), IsInvulnerable()  (c_tf_player.cpp:7883-7927)
    /// AddStudioDecal:       ClipRayToEntity( ray, MASK_SHOT ), which tests the hitboxes; a miss places nothing
    /// CModelRender::AddDecal: no `$decalFadeDuration` decal; the bones and `m_nBody` now
    /// </code>
    /// **`if ( tr.startsolid ) return;` never refuses here**: `Impact` clears its trace (`fx_impact.cpp:104`) and hands it on
    /// untraced, `AddStudioDecal` filling it only after.
    /// </remarks>
    private string? RefusalOfPlayer(Shooting frame, SceneEffectDispatch impact, ScenePlayer struck, Func<float, float, float> draw)
    {
        if (!ServerImpacts.Impacts(impact.DamageType, struck))
        {
            return "same team";
        }

        if (ServerImpacts.DecalRay(impact) is not { } ray)
        {
            return "no ray";
        }

        // Before the decal's own trace, so one that would miss him sparks too; but `Impact` calls `AddDecal` only for a decal it
        // did not skip, and with an end 8 past the bullet's (`fx_impact.cpp:107-156`).
        Vector3 end = new(impact.Origin.X, impact.Origin.Y, impact.Origin.Z);
        bool given = !struck.Conditions.IsInvulnerable ||
            frame.At.Impacts.ForEntity(
                impact.SurfaceProp, impact.DamageType, frame.List.Get(impact.Entity)?.RenderMode ?? RenderModes.Normal, draw, frame.Bloodless) is not null;

        if (Gate(frame.Host, struck, ray.Start, end + (Vector3.Normalize(end - ray.Start) * RicochetBack), impact.Tick, given) is { } gated)
        {
            return gated;
        }

        BulletTarget target = new(impact.Entity, new Vector3(struck.X, struck.Y, struck.Z), ((struck.Flags ?? 0) & Ducking) != 0)
        {
            Scale = struck.ModelScale ?? 1f,
        };

        if (frame.At.Bodies is not { } bodies ||
            PlayerBulletTrace.ClipRayToEntity(target, ray.Start, ray.Delta, (at, from, delta) => bodies.Hitboxes(frame.Poses, at, from, delta))
                is not < 1f)
        {
            return "the ray misses him";
        }

        return PlaceOnModel(frame, impact, bodies, ray, draw);
    }
}
