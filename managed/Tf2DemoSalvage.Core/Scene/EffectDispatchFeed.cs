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

    /// <summary>Whether it came reliably (a zero count), which a demo skip still queues (B504).</summary>
    public bool Reliable { get; init; }

    /// <summary>`m_flMagnitude`, 0 unless sent — what `ShakeRopes` shakes by (`c_rope.cpp:860`, B478).</summary>
    public float Magnitude { get; init; }

    /// <summary>`m_flRadius`, 0 unless sent — how far `ShakeRopes` reaches (`c_rope.cpp:859`, B478).</summary>
    public float Radius { get; init; }

    /// <summary>
    /// For an `"Impact"` on an entity the host fired, the struck entity as `ImpactCallback` read it then
    /// (<see cref="StruckEntity.Of"/>); null where the client had no entity at that index — the callback returns
    /// (`tf_fx_impacts.cpp:32`) — and for every other dispatch, and on the timeline's path, which reads no client entity (D283).
    /// </summary>
    public StruckEntity? Struck { get; init; }

    /// <summary>The playback tick of the host frame that fired it (<see cref="SceneExplosion.FrameTick"/>); null on the timeline's path.</summary>
    public int? FrameTick { get; init; }

    /// <summary>The tick of the frame it lands in: <see cref="FrameTick"/>, or <see cref="Tick"/> off the host.</summary>
    public int LandsAt => FrameTick ?? Tick;
}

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

    /// <summary>Each entity's owned `"ParticleEffect"` dispatches not yet stopped, by index: what its `ParticleProp()` holds.</summary>
    private readonly Dictionary<int, List<int>> _running = [];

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
    /// <param name="reliable">Whether it came reliably.</param>
    /// <param name="frameTick">The firing host frame's playback tick, or null off the host.</param>
    /// <param name="entity">The host's client entity at an index, read for an `"Impact"` on an entity; null off the host.</param>
    /// <returns><c>true</c> when it was a dispatch and was recorded.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public bool Record(
        string className,
        DecodedTempEntity effect,
        int tick,
        int tempEntity = 0,
        bool reliable = false,
        int? frameTick = null,
        Func<int, ClientEntity?>? entity = null)
    {
        ArgumentNullException.ThrowIfNull(className);
        ArgumentNullException.ThrowIfNull(effect);

        if (!string.Equals(className, EventClassName, StringComparison.Ordinal))
        {
            return false;
        }

        SceneEffectDispatch dispatch = Decode(effect, tick) with { TempEntity = tempEntity, Reliable = reliable, FrameTick = frameTick };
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
            if (!_running.TryGetValue(dispatch.Entity, out List<int>? running))
            {
                _running[dispatch.Entity] = running = [];
            }

            running.Add(_effects.Count - 1);
        }

        return true;
    }

    /// <summary>
    /// `ParticleProp()->StopEmission()`: stops every effect the entity at this index still runs, at this tick — a stop sent
    /// to it, or its deletion.
    /// </summary>
    /// <param name="entity">The entity's index.</param>
    /// <param name="tick">The tick it stopped on.</param>
    public void StopEmission(int entity, int tick)
    {
        if (_running.Remove(entity, out List<int>? running))
        {
            foreach (int index in running)
            {
                _stops[index] = tick;
            }
        }
    }

    /// <summary>One `CTEEffectDispatch` as a dispatch: the timeline's record and the host's fire read it alike (D293).</summary>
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
