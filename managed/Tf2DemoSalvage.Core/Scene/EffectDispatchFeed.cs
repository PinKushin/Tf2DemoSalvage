using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One `CTEEffectDispatch`: a named client effect and its `CEffectData` (B415).</summary>
/// <param name="Tick">The tick its packet arrived on.</param>
/// <param name="Name">`m_iEffectName`, into the <c>EffectDispatch</c> string table.</param>
/// <param name="Origin">`m_vOrigin`.</param>
/// <param name="Start">`m_vStart`.</param>
/// <param name="Normal">`m_vNormal`.</param>
/// <param name="Angles">`m_vAngles`, degrees.</param>
/// <param name="Flags">`m_fFlags`.</param>
/// <param name="Scale">`m_flScale`, 0 unless sent.</param>
/// <param name="Attachment">`m_nAttachmentIndex`.</param>
/// <param name="SurfaceProp">`m_nSurfaceProp`, a `short`: the sent value less one (`RecvProxy_ShortSubOne`); −1 unless sent.</param>
/// <param name="Material">`m_nMaterial`.</param>
/// <param name="DamageType">`m_nDamageType`.</param>
/// <param name="HitBox">`m_nHitBox`.</param>
/// <param name="Entity">`entindex` through `RecvProxy_EntIndex`; 0, the world, unless sent.</param>
/// <param name="Colour">`m_nColor`.</param>
/// <param name="CustomColours">`m_bCustomColors`: whether <paramref name="ColourOne"/> and <paramref name="ColourTwo"/> apply.</param>
/// <param name="ColourOne">`m_CustomColors.m_vecColor1`, 0 to 1.</param>
/// <param name="ColourTwo">`m_CustomColors.m_vecColor2`, 0 to 1.</param>
/// <param name="HasControlPoint1">`m_bControlPoint1`: whether <paramref name="ControlPoint1"/> applies.</param>
/// <param name="ControlPoint1">`m_ControlPoint1.m_vecOffset`, which `ParticleEffectCallback` sets as control point 1.</param>
public readonly record struct SceneEffectDispatch(
    int Tick,
    int Name,
    (float X, float Y, float Z) Origin,
    (float X, float Y, float Z) Start,
    (float X, float Y, float Z) Normal,
    (float X, float Y, float Z) Angles,
    int Flags,
    float Scale,
    int Attachment,
    int SurfaceProp,
    int Material,
    int DamageType,
    int HitBox,
    int Entity,
    int Colour,
    bool CustomColours = false,
    (float X, float Y, float Z) ColourOne = default,
    (float X, float Y, float Z) ColourTwo = default,
    bool HasControlPoint1 = false,
    (float X, float Y, float Z) ControlPoint1 = default)
{
    /// <summary>Its 1-based place among every temp entity the demo carried — `CL_FireEvents`' order (B505); 0 when unknown.</summary>
    public int TempEntity { get; init; }

    /// <summary>`m_flMagnitude`, 0 unless sent — what `ShakeRopes` shakes by (`c_rope.cpp:860`, B478).</summary>
    public float Magnitude { get; init; }

    /// <summary>`m_flRadius`, 0 unless sent — how far `ShakeRopes` reaches (`c_rope.cpp:859`, B478).</summary>
    public float Radius { get; init; }

    /// <summary>
    /// For an `"Impact"` on an entity the host fired, the struck entity as `ImpactCallback` read it then
    /// (<see cref="StruckEntity.Of"/>); null where the client had no entity at that index — the callback returns
    /// (`tf_fx_impacts.cpp:32`) — and for every other dispatch.
    /// </summary>
    public StruckEntity? Struck { get; init; }

    /// <summary>The playback tick of the host frame that fired it (<see cref="SceneExplosion.FrameTick"/>).</summary>
    public int? FrameTick { get; init; }

    /// <summary>The system's name, for one the client created itself (<see cref="EffectDispatchFeed.Created"/>); null for one sent.</summary>
    public string? System { get; init; }

    /// <summary>For one an animation event created on a view model, what places and renames it; null for any other entity.</summary>
    public ViewModelEffect? OnViewModel { get; init; }

    /// <summary>The player whose eyes the view must be in for the client to have made it at all; null for one made whoever watches.</summary>
    public int? InEyesOf { get; init; }

    /// <summary>
    /// Whether it is made however the view is, a condition's on a player (B987): drawn in his own eyes too, unless its definition says a view
    /// from its point 0 does not draw it.
    /// </summary>
    public bool WhoeverWatches { get; init; }

    /// <summary>Whether a map's `C_ParticleSystem` made it (B986).</summary>
    public bool Standing { get; init; }

    /// <summary>How many seconds that one's `SkipToTime` moves it on as it is made; 0 for none.</summary>
    public float Skip { get; init; }

    /// <summary>Its further control points, each following an entity's `GetAbsOrigin()` and angles; null for none (B986).</summary>
    public IReadOnlyList<(int Point, int Entity)>? Points { get; init; }

    /// <summary>`AddControlPoint`'s `vecOriginOffset` for each of <see cref="Points"/>, of which only a height is used (B1308).</summary>
    public float PointsRaised { get; init; }

    /// <summary>For one an item's animation event created, the player it is on, whose eyes it is not drawn from either; else null.</summary>
    public int? Bearer { get; init; }

    /// <summary>For one a weapon keeps on itself, its attachment by name, asked of the model drawn; null where <see cref="Attachment"/> says it.</summary>
    public string? AttachmentName { get; init; }

    /// <summary>`Create`'s `vecOriginOffset` for one that follows an entity's origin, of which only a height is used (B1097).</summary>
    public float Raised { get; init; }

    /// <summary>The same for one that follows an attachment, of which only what is along its forward is used (`particle_property.cpp:620-623`, B1343).</summary>
    public float Ahead { get; init; }

    /// <summary>Whether it is a flamethrower's flame, drawn along the points of the manager at <see cref="Entity"/> while that one holds it.</summary>
    public bool Flame { get; init; }

    /// <summary>
    /// Whether it is a kill streak's glow, whose `CUSTOM_COLOR_CP1` its player's <see cref="KillStreakEyes.Color"/> moves each frame while it
    /// runs (B1056).
    /// </summary>
    public bool EyeGlow { get; init; }

    /// <summary>For a wrangled sentry's beam, `SetControlPoint( 2, … )`: its point 1 is its sentry's <see cref="ClientSentry.LaserEnd"/> (B1310); else null.</summary>
    public (float X, float Y, float Z)? Laser { get; init; }

    /// <summary>For one whose maker moves its point itself, where it has been; else null.</summary>
    public EffectTrack? Track { get; init; }

    /// <summary>Whether `StopEmissionAndDestroyImmediately` has taken it, particles and all.</summary>
    public bool Removed { get; init; }

    /// <summary>
    /// For one a projectile's class made on it (<see cref="ProjectileTrails"/>), when the client made the projectile
    /// (<see cref="ClientEntity.Created"/>), which tells it from a later entity in its place; else null.
    /// </summary>
    public (float CurTime, float X, float Y, float Z)? Projectile { get; init; }
}

/// <summary>What a view model's particle event needs that only the install and the view know (B963).</summary>
/// <param name="Owner">`m_hOwner`: the player whose eyes see it.</param>
/// <param name="WeaponClass">`GetOwningWeapon()`'s class, whose `ModifyEventParticles` names the system.</param>
/// <param name="Item">That weapon's item, or null.</param>
/// <param name="Team">Its `GetTeamNumber()`.</param>
/// <param name="Attachment">
/// The attachment by name: `CBaseViewModel::LookupAttachment` asks the weapon model on the hands (`baseviewmodel_shared.cpp:638-644`).
/// </param>
public readonly record struct ViewModelEffect(int Owner, string? WeaponClass, int? Item, int Team, string? Attachment);

/// <summary>What `ImpactCallback` reads of the entity an `"Impact"` names, as it fires (`tf_fx_impacts.cpp:30-49`).</summary>
/// <param name="Team">`GetTeamNumber()`.</param>
/// <param name="DisguiseTeam">`GetDisguiseTeam()` for a player `InCond( TF_COND_DISGUISED )`; null for anyone else, whom it never asks.</param>
public readonly record struct StruckEntity(int Team, int? DisguiseTeam)
{
    /// <summary>The struck entity's state, or null when the client has none at that index.</summary>
    /// <param name="entity">The client's entity at the dispatch's `entindex`, or null.</param>
    /// <returns>The state, or null.</returns>
    public static StruckEntity? Of(ClientEntity? entity)
    {
        if (entity is null)
        {
            return null;
        }

        return new StruckEntity(
            entity.Team, entity.IsPlayer && entity.Conditions.Has(PlayerConditions.Disguised) ? entity.DisguiseTeam : null);
    }
}

/// <summary>Every `CTEEffectDispatch` a demo carries, in fire order, and the table naming them (B415).</summary>
/// <remarks>
/// `DT_TEEffectDispatch` is one data table, `DT_EffectData` (`effect_dispatch_data.cpp:36`). **An unsent field is a
/// zero the server left out, received through its proxy** — not `CEffectData`'s constructor. So an unsent `entindex`
/// is the world (`RecvProxy_EntIndex(0)`), which is how every world impact arrives: TF's `ImpactCallback` returns on a
/// null entity (`tf_fx_impacts.cpp:32`), so a constructor's `INVALID_EHANDLE` would draw no world bullet hole at all.
/// An unsent `m_nSurfaceProp` is −1 through `RecvProxy_ShortSubOne`, and an unsent `m_flScale` is 0.
/// </remarks>
public sealed class EffectDispatchFeed
{
    /// <summary>The server class this reads.</summary>
    public const string EventClassName = "CTEEffectDispatch";

    /// <summary>The string table <c>m_iEffectName</c> points into.</summary>
    public const string TableName = "EffectDispatch";

    /// <summary>The effect name `CBaseEntity::ImpactTrace` dispatches.</summary>
    public const string ImpactName = "Impact";

    /// <summary>`PARTICLE_DISPATCH_FROM_ENTITY`, particle_parse.h:37.</summary>
    private const int FromEntity = 1 << 0;

    /// <summary>`PARTICLE_DISPATCH_RESET_PARTICLES`, particle_parse.h:38.</summary>
    private const int ResetParticles = 1 << 1;

    private readonly ChunkedList<SceneEffectDispatch> _effects = [];

    private readonly ChunkedList<int?> _stops = [];

    private readonly ChunkedList<SceneEffectDispatch> _created = [];

    private readonly ChunkedList<int?> _createdStops = [];

    /// <summary>
    /// Each entity's effects not yet stopped, by index into <see cref="All"/> or <see cref="Created"/>: what its
    /// `ParticleProp()` holds.
    /// </summary>
    private readonly Dictionary<int, List<(bool Created, int Index)>> _running = [];

    /// <summary>
    /// Every effect the client created on an entity itself (`ParticleProp()->Create`, B963), in tick order: apart from
    /// <see cref="All"/> because a frame simulates before it fires the temp entities due inside it.
    /// </summary>
    public IReadOnlyList<SceneEffectDispatch> Created => _created;

    /// <summary>Each created effect's stop tick, as <see cref="Stops"/> is a dispatch's.</summary>
    public IReadOnlyList<int?> CreatedStops => _createdStops;

    /// <summary>Every dispatch, in tick order.</summary>
    public IReadOnlyList<SceneEffectDispatch> All => _effects;

    /// <summary>
    /// Each dispatch's stop tick as the client has met it so far, by index: null while nothing has stopped it, and for every
    /// dispatch but an entity's own `"ParticleEffect"`.
    /// </summary>
    /// <remarks>
    /// <code>
    /// // particle_parse.cpp:500-519  StopParticleEffects( pEntity ) → DispatchEffect( "ParticleEffectStop", data )
    /// // c_particle_system.cpp:269   ParticleEffectStopCallback: pEnt->ParticleProp()->StopEmission()   — every effect it owns
    /// // c_particle_system.cpp:193   PARTICLE_DISPATCH_RESET_PARTICLES: StopEmission() before Create
    /// </code>
    /// **The owner's deletion ends them too** (<see cref="StopEmission"/>, which the host calls as it deletes), and an index
    /// used again after it is another entity, whose stops are not these. Dormancy is not a stop: it hides the effect
    /// (`OwnerSetDormantTo`). An effect from no entity is `CNewParticleEffect::Create( NULL, … )`, nobody's to stop. A stop
    /// is written when it happens, never in advance: a frame reads only stops at or before its own tick.
    /// </remarks>
    public IReadOnlyList<int?> Stops => _stops;

    /// <summary>The <c>EffectDispatch</c> table: an effect's name by its index.</summary>
    public NameTable Names { get; } = new();

    /// <summary>The string table a <c>"ParticleEffect"</c> dispatch's `m_nHitBox` points into.</summary>
    public const string ParticleTableName = "ParticleEffectNames";

    /// <summary>The <c>ParticleEffectNames</c> table — `GetParticleSystemNameFromIndex`.</summary>
    public NameTable ParticleNames { get; } = new();

    /// <summary>Takes one decoded temp entity if it is an effect dispatch.</summary>
    /// <param name="className">The class the effect's id resolved to.</param>
    /// <param name="effect">The decoded effect.</param>
    /// <param name="tick">The tick its packet arrived on.</param>
    /// <param name="tempEntity">Its place among all the demo's temp entities, or 0.</param>
    /// <param name="frameTick">The firing host frame's playback tick, or null off the host.</param>
    /// <param name="entity">The host's client entity at an index, read for an `"Impact"` on an entity; null off the host.</param>
    /// <returns><c>true</c> when it was a dispatch and was recorded.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public bool Record(
        string className,
        DecodedTempEntity effect,
        int tick,
        int tempEntity = 0,
        int? frameTick = null,
        Func<int, ClientEntity?>? entity = null)
    {
        ArgumentNullException.ThrowIfNull(className);
        ArgumentNullException.ThrowIfNull(effect);

        if (!string.Equals(className, EventClassName, StringComparison.Ordinal))
        {
            return false;
        }

        SceneEffectDispatch dispatch = Decode(effect, tick) with { TempEntity = tempEntity, FrameTick = frameTick };
        string? name = Names.Name(dispatch.Name);

        if (entity is not null && dispatch.Entity > 0 && string.Equals(name, ImpactName, StringComparison.Ordinal))
        {
            dispatch = dispatch with { Struck = StruckEntity.Of(entity(dispatch.Entity)) };
        }

        if (string.Equals(name, "ParticleEffectStop", StringComparison.Ordinal) ||
            (string.Equals(name, "ParticleEffect", StringComparison.Ordinal) && (dispatch.Flags & (FromEntity | ResetParticles)) == (FromEntity | ResetParticles)))
        {
            StopEmission(dispatch.Entity, tick);
        }

        _effects.Add(dispatch);
        _stops.Add(null);

        if (string.Equals(name, "ParticleEffect", StringComparison.Ordinal) && (dispatch.Flags & FromEntity) != 0)
        {
            Run(dispatch.Entity, created: false, _effects.Count - 1, ParticleNames.Name(dispatch.HitBox), tick);
        }

        return true;
    }

    /// <summary>`ParticleProp()->Create( name, attachType, attachment )` on an entity, with what its maker does to it at once.</summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="system">The system.</param>
    /// <param name="attach">`ParticleAttachment_t`.</param>
    /// <param name="attachment">The attachment, one-based; −1 for none.</param>
    /// <param name="tick">The tick of the frame creating it.</param>
    /// <param name="viewModel">What a view model's needs, else null.</param>
    /// <param name="at">`GetAbsOrigin()` and the angles `GetVectors` turns by, where one that does not follow stays.</param>
    /// <param name="bearer">The player an item is on, or null.</param>
    /// <param name="skip"><see cref="SceneEffectDispatch.Skip"/> for a map's own, which is then <see cref="SceneEffectDispatch.Standing"/>; else null.</param>
    /// <param name="points"><see cref="SceneEffectDispatch.Points"/>.</param>
    /// <param name="inEyesOf"><see cref="SceneEffectDispatch.InEyesOf"/>.</param>
    /// <param name="whoeverWatches"><see cref="SceneEffectDispatch.WhoeverWatches"/>.</param>
    /// <param name="projectile"><see cref="SceneEffectDispatch.Projectile"/>.</param>
    /// <param name="colours">`CUSTOM_COLOR_CP1` and `CUSTOM_COLOR_CP2`, or null for neither.</param>
    /// <param name="named"><see cref="SceneEffectDispatch.AttachmentName"/>.</param>
    /// <param name="flame"><see cref="SceneEffectDispatch.Flame"/>.</param>
    /// <param name="eyeGlow"><see cref="SceneEffectDispatch.EyeGlow"/>.</param>
    /// <param name="raised"><see cref="SceneEffectDispatch.Raised"/>.</param>
    /// <param name="color">`SetControlPoint( 1, … )`, or null for none.</param>
    /// <param name="pointsRaised"><see cref="SceneEffectDispatch.PointsRaised"/>.</param>
    /// <param name="laser"><see cref="SceneEffectDispatch.Laser"/>.</param>
    /// <param name="ahead"><see cref="SceneEffectDispatch.Ahead"/>.</param>
    /// <param name="track"><see cref="SceneEffectDispatch.Track"/>.</param>
    /// <returns>Its place in <see cref="Created"/>, for <see cref="StopCreated"/>.</returns>
    internal int Create(
        int entity,
        string system,
        int attach,
        int attachment,
        int tick,
        ViewModelEffect? viewModel = null,
        ((float X, float Y, float Z) Origin, (float X, float Y, float Z) Angles) at = default,
        int? bearer = null,
        float? skip = null,
        IReadOnlyList<(int Point, int Entity)>? points = null,
        bool whoeverWatches = false,
        (float CurTime, float X, float Y, float Z)? projectile = null,
        ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? colours = null,
        string? named = null,
        bool flame = false,
        int? inEyesOf = null,
        bool eyeGlow = false,
        float raised = 0f,
        (float X, float Y, float Z)? color = null,
        float pointsRaised = 0f,
        (float X, float Y, float Z)? laser = null,
        float ahead = 0f,
        EffectTrack? track = null)
    {
        Create(new SceneEffectDispatch(
            tick, -1, at.Origin, default, default, at.Angles, FromEntity, 0f, attachment, -1, 0, attach, -1, entity, 0,
            CustomColours: colours is not null, ColourOne: colours?.One ?? default, ColourTwo: colours?.Two ?? default,
            HasControlPoint1: color is not null, ControlPoint1: color ?? default)
        {
            Bearer = bearer,
            Projectile = projectile,
            System = system,
            OnViewModel = viewModel,
            Standing = skip is not null,
            Skip = skip ?? 0f,
            Points = points,
            PointsRaised = pointsRaised,
            WhoeverWatches = whoeverWatches,
            AttachmentName = named,
            Flame = flame,
            InEyesOf = inEyesOf,
            EyeGlow = eyeGlow,
            Raised = raised,
            Ahead = ahead,
            Laser = laser,
            Track = track,
        });
        int index = _created.Count - 1;
        Run(entity, created: true, index, system, tick);

        return index;
    }

    /// <summary>
    /// `C_LocalTempEntity::AddParticleEffect` (`c_te_legacytempents.cpp:630-649`): a system following a projectile the client made itself (B1032),
    /// which <see cref="StopEmission"/> stops where it strikes or is freed.
    /// </summary>
    /// <param name="entity">The temporary entity's index, free of every networked one's.</param>
    /// <param name="system">The system.</param>
    /// <param name="tick">The tick of the frame making it.</param>
    /// <param name="born"><see cref="SceneEffectDispatch.Projectile"/>.</param>
    /// <param name="colours">`CUSTOM_COLOR_CP1` and `CUSTOM_COLOR_CP2`, or null for neither.</param>
    /// <param name="player">The player it was made for, whose eyes alone see it or every view but those; null for one every view sees.</param>
    /// <param name="fromHisEyes">Which of the two.</param>
    public void CreateOnTempEntity(
        int entity,
        string system,
        int tick,
        (float CurTime, float X, float Y, float Z) born,
        ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? colours = null,
        int? player = null,
        bool fromHisEyes = false) =>
        Create(
            entity, system, AbsOriginFollow, attachment: -1, tick, projectile: born, colours: colours, bearer: player,
            inEyesOf: fromHisEyes ? player : null);

    /// <summary>`ParticleProp()->StopEmission( pEffect )`: stops one effect the entity still runs.</summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="index">Its place in <see cref="Created"/>, as its creation answered.</param>
    /// <param name="tick">The tick it stopped on.</param>
    internal void StopCreated(int entity, int index, int tick)
    {
        if (_running.TryGetValue(entity, out List<(bool Created, int Index)>? running) && running.Remove((true, index)))
        {
            Stop((true, index), tick);
        }
    }

    /// <summary>`ParticleProp()->StopEmissionAndDestroyImmediately( pEffect )`.</summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="index">Its place in <see cref="Created"/>.</param>
    /// <param name="tick">The tick.</param>
    internal void DestroyCreated(int entity, int index, int tick)
    {
        StopCreated(entity, index, tick);
        _created[index] = _created[index] with { Removed = true };
    }

    /// <summary>What <see cref="Orphan"/> was told of this frame and will be updated: one update, then it is over and gone.</summary>
    private readonly HashSet<(int Entity, string System)> _orphans = [];

    /// <summary>A new host frame: the last one's update is done, and what fires from here is this one's.</summary>
    internal void BeginFrame()
    {
        _orphans.Clear();
        FrameStart = _effects.Count;
    }

    /// <summary>
    /// The place in <see cref="All"/> of the frame's first dispatch, what is before it having fired in frames gone. The feed outlives an
    /// entity list, which a second `dem_datatables` replaces, so the place is kept here and not by what reads it.
    /// </summary>
    public int FrameStart { get; private set; }

    /// <summary>
    /// A creation whose control point has no attachment to be at. `UpdateControlPoint` stops every effect of its name as it is
    /// made (`particle_property.cpp:155`, `:608-617`), and again at its one update (`particlemgr.cpp:1844-1848`), after the
    /// frame's other events: those made between the two stop as well.
    /// </summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="system">The system.</param>
    /// <param name="tick">The tick of the frame making it.</param>
    /// <param name="updates">Whether its control point is updated once made.</param>
    internal void Orphan(int entity, string system, int tick, bool updates)
    {
        if (updates)
        {
            _orphans.Add((entity, system.ToUpperInvariant()));
        }

        StopParticles(entity, system, null, tick);
    }

    /// <summary>A step's effect at a player's feet, which stays where it was made (`c_tf_player.cpp:9079`, `:9230-9254`).</summary>
    /// <param name="player">The player's index.</param>
    /// <param name="system">The system.</param>
    /// <param name="tick">The tick of the frame creating it.</param>
    /// <param name="at">His `GetAbsOrigin()` and angles.</param>
    /// <param name="colour">`SetControlPoint( 1, … )`, or null for none.</param>
    /// <param name="inHisEyes">
    /// Whether it is the one `OnEmitFootstepSound` makes while he is not drawn (`tf_player_shared.cpp:12160-12188`), rather
    /// than his animation's own.
    /// </param>
    /// <remarks>
    /// Not among his running effects, which would hold every step he ever took: each is over in a moment, no event names one to
    /// stop, and what his deletion stops is an emission already done.
    /// </remarks>
    public void CreateStep(
        int player,
        string system,
        int tick,
        ((float X, float Y, float Z) Origin, (float X, float Y, float Z) Angles) at,
        (float X, float Y, float Z)? colour = null,
        bool inHisEyes = false) =>
        Create(new SceneEffectDispatch(
            tick, -1, at.Origin, default, default, at.Angles, FromEntity, 0f, -1, -1, 0,
            inHisEyes ? CustomOrigin : AbsOrigin, -1, player, 0,
            HasControlPoint1: colour is not null, ControlPoint1: colour ?? default)
        {
            System = system,
            InEyesOf = inHisEyes ? player : null,
        });

    /// <summary>`PATTACH_ABSORIGIN`, `PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_CUSTOMORIGIN`.</summary>
    private const int AbsOrigin = 0, AbsOriginFollow = 1, CustomOrigin = 2;

    private void Create(SceneEffectDispatch created)
    {
        _created.Add(created);
        _createdStops.Add(null);
    }

    private void Run(int entity, bool created, int index, string? system, int tick)
    {
        if (!_running.TryGetValue(entity, out List<(bool Created, int Index)>? running))
        {
            _running[entity] = running = [];
        }

        running.Add((created, index));

        if (system is not null && _orphans.Contains((entity, system.ToUpperInvariant())))
        {
            StopParticles(entity, system, null, tick);
        }
    }

    /// <summary>
    /// `StopParticlesNamed( name )`, or `StopParticlesWithNameAndAttachment( name, attachment )` given one
    /// (`particle_property.cpp:359-422`): stops the entity's running effects of that system.
    /// </summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="system">The system.</param>
    /// <param name="attachment">The attachment, or null for any.</param>
    /// <param name="tick">The tick of the frame stopping them.</param>
    /// <param name="named">For a view model, whose effects hold theirs by name: the attachment's, or null for any.</param>
    internal void StopParticles(int entity, string system, int? attachment, int tick, string? named = null)
    {
        if (!_running.TryGetValue(entity, out List<(bool Created, int Index)>? running))
        {
            return;
        }

        running.RemoveAll(effect =>
        {
            SceneEffectDispatch held = effect.Created ? _created[effect.Index] : _effects[effect.Index];
            bool stops = string.Equals(held.System ?? ParticleNames.Name(held.HitBox), system, StringComparison.OrdinalIgnoreCase) &&
                (attachment is null || held.Attachment == attachment) &&
                (named is null || string.Equals(held.OnViewModel?.Attachment, named, StringComparison.OrdinalIgnoreCase));
            if (stops)
            {
                Stop(effect, tick);
            }

            return stops;
        });
    }

    private void Stop((bool Created, int Index) effect, int tick) =>
        (effect.Created ? _createdStops : _stops)[effect.Index] = tick;

    /// <summary>
    /// `ParticleProp()->StopEmission()`: stops every effect the entity at this index still runs, at this tick — a stop sent
    /// to it, or its deletion.
    /// </summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="tick">The tick it stopped on.</param>
    public void StopEmission(int entity, int tick)
    {
        if (_running.Remove(entity, out List<(bool Created, int Index)>? running))
        {
            foreach ((bool Created, int Index) effect in running)
            {
                Stop(effect, tick);
            }
        }
    }

    /// <summary>One `CTEEffectDispatch` as a dispatch.</summary>
    /// <param name="effect">The decoded effect.</param>
    /// <param name="tick">The tick it fires on.</param>
    /// <returns>The dispatch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="effect"/> is null.</exception>
    public static SceneEffectDispatch Decode(DecodedTempEntity effect, int tick)
    {
        ArgumentNullException.ThrowIfNull(effect);

        Fields fields = new();

        foreach (DecodedProperty property in effect.State)
        {
            fields.Read(property.Definition.Property.Name, property.Value);
        }

        return fields.At(tick);
    }

    /// <summary>The fields as they arrive, starting from zero through each proxy.</summary>
    private struct Fields()
    {
        private (float X, float Y, float Z) _origin;
        private (float X, float Y, float Z) _start;
        private (float X, float Y, float Z) _normal;
        private (float X, float Y, float Z) _angles;
        private int _name;
        private int _flags;
        private float _scale;
        private int _attachment;
        private int _surfaceProp = -1;
        private int _material;
        private int _damageType;
        private int _hitBox;
        private int _entity;
        private int _colour;
        private bool _customColours;
        private (float X, float Y, float Z) _colourOne;
        private (float X, float Y, float Z) _colourTwo;
        private bool _hasControlPoint1;
        private (float X, float Y, float Z) _controlPoint1;
        private float _magnitude;
        private float _radius;

        public void Read(string name, PropertyValue value)
        {
            switch (name)
            {
                case "m_vOrigin[0]": _origin.X = value.AsFloat; break;
                case "m_vOrigin[1]": _origin.Y = value.AsFloat; break;
                case "m_vOrigin[2]": _origin.Z = value.AsFloat; break;
                case "m_vStart[0]": _start.X = value.AsFloat; break;
                case "m_vStart[1]": _start.Y = value.AsFloat; break;
                case "m_vStart[2]": _start.Z = value.AsFloat; break;
                case "m_vNormal": _normal = value.AsVector; break;
                case "m_vAngles": _angles = value.AsVector; break;
                case "m_iEffectName": _name = (int)value.AsInt; break;
                case "m_fFlags": _flags = (int)value.AsInt; break;
                case "m_flScale": _scale = value.AsFloat; break;
                case "m_flMagnitude": _magnitude = value.AsFloat; break;
                case "m_flRadius": _radius = value.AsFloat; break;
                case "m_nAttachmentIndex": _attachment = (int)value.AsInt; break;
                case "m_nSurfaceProp": _surfaceProp = unchecked((short)((int)value.AsInt - 1)); break;
                case "m_nMaterial": _material = (int)value.AsInt; break;
                case "m_nDamageType": _damageType = (int)value.AsInt; break;
                case "m_nHitBox": _hitBox = (int)value.AsInt; break;
                case "entindex": _entity = Math.Max(-1, (int)value.AsInt); break;
                case "m_nColor": _colour = (int)value.AsInt; break;
                case "m_bCustomColors": _customColours = value.AsInt != 0; break;
                case "m_CustomColors.m_vecColor1": _colourOne = value.AsVector; break;
                case "m_CustomColors.m_vecColor2": _colourTwo = value.AsVector; break;
                case "m_bControlPoint1": _hasControlPoint1 = value.AsInt != 0; break;
                case "m_ControlPoint1.m_vecOffset[0]": _controlPoint1.X = value.AsFloat; break;
                case "m_ControlPoint1.m_vecOffset[1]": _controlPoint1.Y = value.AsFloat; break;
                case "m_ControlPoint1.m_vecOffset[2]": _controlPoint1.Z = value.AsFloat; break;
                default: break;
            }
        }

        public readonly SceneEffectDispatch At(int tick) =>
            new(tick, _name, _origin, _start, _normal, _angles, _flags, _scale, _attachment, _surfaceProp, _material,
                _damageType, _hitBox, _entity, _colour, _customColours, _colourOne, _colourTwo, _hasControlPoint1,
                _controlPoint1)
            {
                Magnitude = _magnitude,
                Radius = _radius,
            };
    }
}
