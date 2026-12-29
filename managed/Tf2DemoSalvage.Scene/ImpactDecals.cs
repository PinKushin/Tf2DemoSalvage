using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which decal a bullet leaves on the world, from the surface it struck (B415).</summary>
/// <remarks>
/// The client's chain, from `FireBullet`'s `UTIL_ImpactTrace( &amp;trace, nDamageType )`:
///
/// <code>
/// UTIL_ImpactTrace:   no entity, or surface.flags &amp; SURF_SKY, or fraction == 1, or SURF_NODRAW  → nothing
/// ImpactTrace:        DispatchEffect( "Impact" ) with m_nSurfaceProp = trace.surface.surfaceProps
/// ParseImpactData:    iMaterial = physprops-&gt;GetSurfaceData( m_nSurfaceProp )-&gt;game.material
/// Impact:             GetImpactDecal → DamageDecal ("Impact.Concrete" for the world) → TranslateDecalForGameMaterial
///                     → GetDecalIndexForName (a weighted pick) → AddDecal → AddBrushModelDecal → DecalShoot at endpos
/// </code>
///
/// **A brush surface's `surfaceProps` is its texdata's**: `CMod_LoadTextures` (`engine.dll` `0x18016eb00`) finds each
/// texdata's world material and stores `GetSurfaceIndex` of its `$surfaceprop`, which is −1 for a material without one
/// and reads as surface zero.
/// </remarks>
public sealed class ImpactDecals
{
    private readonly DecalEmitters _emitters;
    private readonly DecalMaterials _materials;
    private readonly IReadOnlyList<BspTexinfo> _texinfo;
    private readonly char[] _gameMaterials;
    private readonly Func<int, char> _surfacePropMaterial;

    /// <summary>`DMG_SLASH`: `DamageDecal` answers `"ManhackCut"` for exactly this damage type.</summary>
    private const int SlashDamage = 1 << 2;

    /// <summary>A resolver over one map.</summary>
    /// <param name="emitters">The game's decal groups.</param>
    /// <param name="materials">Decal names to materials.</param>
    /// <param name="texinfo">The map's texinfos.</param>
    /// <param name="gameMaterials">Each texdata's `game.material`.</param>
    /// <param name="surfacePropMaterial">A surfaceprop index's `game.material` — `GetSurfaceData( i )->game.material`.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public ImpactDecals(
        DecalEmitters emitters,
        DecalMaterials materials,
        IReadOnlyList<BspTexinfo> texinfo,
        char[] gameMaterials,
        Func<int, char>? surfacePropMaterial = null)
    {
        ArgumentNullException.ThrowIfNull(emitters);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(texinfo);
        ArgumentNullException.ThrowIfNull(gameMaterials);

        _emitters = emitters;
        _materials = materials;
        _texinfo = texinfo;
        _gameMaterials = gameMaterials;
        _surfacePropMaterial = surfacePropMaterial ?? (static _ => '\0');
    }

    /// <summary>Decal names to materials — the <c>decalprecache</c> table's names resolve here too.</summary>
    public DecalMaterials Materials => _materials;

    /// <summary>Reads everything the chain needs out of a map and the game.</summary>
    /// <param name="map">The map's bytes.</param>
    /// <param name="archives">The game's content.</param>
    /// <param name="surfaces">The game's surface properties.</param>
    /// <returns>The resolver; one that answers nothing when the game ships no decal list.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ImpactDecals Load(ReadOnlyMemory<byte> map, GameArchives archives, VphysicsSurfaceProps surfaces)
    {
        ArgumentNullException.ThrowIfNull(archives);
        ArgumentNullException.ThrowIfNull(surfaces);

        PakFile pak = PakFile.ReadFrom(map);
        IReadOnlyList<BspMaterial> texdata = BspMaterials.Read(map);
        char[] gameMaterials = new char[texdata.Count];
        int[] surfaceProps = new int[texdata.Count];
        int[] secondProps = new int[texdata.Count];

        for (int index = 0; index < gameMaterials.Length; index++)
        {
            VmtMaterial? vmt = MapAssets.ReadVmt(texdata[index].Name, pak, archives);
            int surface = vmt?.Value("$surfaceprop") is { } name ? surfaces.GetSurfaceIndex(name) : -1;

            surfaceProps[index] = surface;

            // A displacement tree's slot 1: engine.dll `FUN_18016d520` writes `$surfaceprop` into BOTH slots and then
            // lets `$surfaceprop2`, where the material has one, replace slot 1.
            secondProps[index] = vmt?.Value("$surfaceprop2") is { } second ? surfaces.GetSurfaceIndex(second) : surface;
            gameMaterials[index] = (char)(surfaces.GetSurfaceData(surface)?.GameMaterial ?? 0);
        }

        byte[]? script = archives.Read(DecalEmitters.ScriptPath);

        return new ImpactDecals(
            DecalEmitters.Parse(script ?? []),
            DecalMaterials.Over(path => pak.ReadFile(path) ?? archives.Read(path)),
            BspMaterials.ReadTexinfo(map),
            gameMaterials,
            surfaceProp => (char)(surfaces.GetSurfaceData(surfaceProp)?.GameMaterial ?? 0))
        {
            _surfaceProps = surfaceProps,
            _secondProps = secondProps,
        };
    }

    /// <summary>Each texdata's surfaceprop index — `CMod_LoadTextures`' `GetSurfaceIndex`, −1 for none.</summary>
    private int[] _surfaceProps = [];

    /// <summary>Each texdata's `$surfaceprop2` index, −1 for none.</summary>
    private int[] _secondProps = [];

    /// <summary>`trace.surface.surfaceProps` for a world trace: a brush side's texinfo, or terrain's slot.</summary>
    /// <param name="trace">The trace.</param>
    /// <returns>The surface index, −1 for none.</returns>
    /// <remarks>
    /// Terrain takes `GetSurfaceProps( SURFPROP2 ? 1 : 0 )` (engine.dll `FUN_18016f290`), the slots holding the
    /// material's `$surfaceprop` and `$surfaceprop2` — slot 1 falling back to `$surfaceprop` (`FUN_18016d520`).
    /// </remarks>
    public int SurfacePropOfTrace(BspTrace trace)
    {
        if (trace.StaticProp >= 0)
        {
            return trace.StudioSurfaceProp;
        }

        return trace.DisplacementTexdata >= 0
            ? TerrainProp(trace.DisplacementTexdata, trace.SurfaceProp2)
            : SurfacePropOfTexinfo(trace.Texinfo);
    }

    private int TerrainProp(int texdata, bool second)
    {
        int[] slot = second ? _secondProps : _surfaceProps;

        return texdata < slot.Length ? slot[texdata] : -1;
    }

    /// <summary>The surfaceprop a bullet struck — `trace.surface.surfaceProps`, or the server's own for its impacts.</summary>
    /// <param name="impact">The bullet.</param>
    /// <returns>The surface index, −1 when the texture declares none (which reads as surface zero).</returns>
    public int SurfacePropOf(ShotImpact impact)
    {
        if (impact.FromServer)
        {
            return impact.SurfaceProp;
        }

        if (impact.Solid is { } solid)
        {
            return solid.SurfaceProp;
        }

        if (impact.StaticProp >= 0)
        {
            return impact.StudioSurfaceProp;
        }

        return impact.DisplacementTexdata >= 0
            ? TerrainProp(impact.DisplacementTexdata, impact.SurfaceProp2)
            : SurfacePropOfTexinfo(impact.Texinfo);
    }

    /// <summary>The surfaceprop a bullet's impact SOUND takes — <see cref="SurfacePropOf"/>, but for a server impact that named none.</summary>
    /// <param name="impact">The bullet.</param>
    /// <returns>The surface index, −1 for none.</returns>
    /// <remarks>
    /// `PlayImpactSound` (`fx_impact.cpp:378-381`): `if ( tr.DidHit() &amp;&amp; ( pEntity != tr.m_pEnt || nServerSurfaceProp == 0 ) )
    /// nServerSurfaceProp = tr.surface.surfaceProps` — a server impact whose surfaceprop is 0 sounds as the client's trace
    /// found it, a static prop by its `$surfaceprop`. Only the sound: `Impact` and `PerformCustomEffects` take
    /// `ParseImpactData`'s material, the server's, with no such fallback. A server world impact is kept only where its trace
    /// hit, and the world trace's entity is the world's, so only the 0 half applies. *Not carried:* terrain's slot, so a
    /// server impact on terrain with surfaceprop 0 keeps it. *Interpolated (B797):* the prop is the server's hitbox, the
    /// surface whatever our world trace struck first — a brush in front leaves none (surface 0), another prop in front gives
    /// its own — where the engine's trace is against the named prop alone.
    /// </remarks>
    public int SoundSurfacePropOf(ShotImpact impact)
    {
        if (!impact.FromServer || impact.SurfaceProp != 0)
        {
            return SurfacePropOf(impact);
        }

        int traced = impact.StaticProp >= 0 ? impact.StudioSurfaceProp : SurfacePropOfTexinfo(impact.Texinfo);

        return traced >= 0 ? traced : impact.SurfaceProp;
    }

    /// <summary>`trace.surface.surfaceProps` for a world trace that hit a texinfo.</summary>
    /// <param name="texinfo">The texinfo the trace reported.</param>
    /// <returns>The surface index, −1 when the texture declares none or the texinfo is out of range.</returns>
    public int SurfacePropOfTexinfo(int texinfo)
    {
        if (texinfo < 0 || texinfo >= _texinfo.Count)
        {
            return -1;
        }

        int texdata = _texinfo[texinfo].Texdata;

        return texdata >= 0 && texdata < _surfaceProps.Length ? _surfaceProps[texdata] : -1;
    }

    /// <summary>
    /// Whether `Impact` has a decal for the surface and does not skip it (`fx_impact.cpp:127-146`), which is all it asks before its own trace.
    /// A nodraw surface keeps no mark of it, and nor does a material that will not load, but it is no refusal (B795).
    /// </summary>
    /// <param name="impact">The bullet.</param>
    /// <param name="bloodless">Whether `Impact` skips a flesh decal (<see cref="Bleeds"/>).</param>
    /// <returns>False where `GetDecalIndexForName` has none, or it is skipped.</returns>
    public bool Takes(ShotImpact impact, bool bloodless) =>
        Surface(impact) is { } surface &&
        DamageDecal(impact.DamageType, impact.Brush?.RenderMode ?? RenderModes.Normal, surface.GameMaterial) is { } decal &&
        _emitters.Translate(decal, surface.GameMaterial) is { Length: > 0 } group &&
        !(bloodless && Bleeds(group)) && _emitters.Pick(group, static (low, _) => low) is not null;

    /// <summary>The decal a bullet leaves where the world stopped it, or null for none.</summary>
    /// <param name="impact">The bullet.</param>
    /// <param name="random">`random->RandomFloat( min, max )` for the weighted pick.</param>
    /// <param name="bloodless">Whether `Impact` skips a flesh decal (<see cref="Bleeds"/>).</param>
    /// <returns>The material, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="random"/> is null.</exception>
    public DecalMaterial? For(ShotImpact impact, Func<float, float, float> random, bool bloodless = false)
    {
        ArgumentNullException.ThrowIfNull(random);

        if (Surface(impact) is not { } surface ||
            (surface.Flags & (SurfaceProperties.Sky | SurfaceProperties.NoDraw)) != 0)
        {
            return null;
        }

        return DamageDecal(impact.DamageType, impact.Brush?.RenderMode ?? RenderModes.Normal, surface.GameMaterial) is { } decal
            ? Picked(_emitters.Translate(decal, surface.GameMaterial), random, bloodless)
            : null;
    }

    /// <summary><see cref="For(ShotImpact, Func{float, float, float}, bool)"/> with a draw seeded by the bullet — <see cref="SeededDraw"/>.</summary>
    /// <param name="impact">The bullet.</param>
    /// <param name="bloodless">Whether `Impact` skips a flesh decal (<see cref="Bleeds"/>).</param>
    /// <returns>The material, or null.</returns>
    public DecalMaterial? For(ShotImpact impact, bool bloodless = false) =>
        For(impact, SeededDraw.For(SeededDraw.Of(impact.Shot, impact.Bullet)), bloodless);

    /// <summary>`GetDecalIndexForName` for a decal named outright: a footprint in snow, of one material; blood, of six.</summary>
    /// <param name="group">The decal's name.</param>
    /// <param name="random">`random->RandomFloat( min, max )` for the weighted pick; null for a name with one material.</param>
    /// <returns>The material, or null for a decal the game does not list.</returns>
    public DecalMaterial? Named(string group, Func<float, float, float>? random = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        return Picked(group, random ?? (static (low, _) => low), bloodless: false);
    }

    /// <summary>
    /// `CBaseEntity::DamageDecal` (`baseentity_shared.cpp:708-722`): null for `kRenderTransAlpha`, `"BulletProof"` for glass of any
    /// other mode but the normal, `"ManhackCut"` for exactly `DMG_SLASH`, else `"Impact.Concrete"`.
    /// </summary>
    private static string? DamageDecal(int damageType, int renderMode, char gameMaterial) => renderMode switch
    {
        RenderModes.TransAlpha => null,
        not RenderModes.Normal when gameMaterial == 'G' => "BulletProof",
        _ => damageType == SlashDamage ? "ManhackCut" : DecalEmitters.ImpactConcrete,
    };

    /// <summary>One of a decal group's materials, or null for none.</summary>
    private DecalMaterial? Picked(string group, Func<float, float, float> random, bool bloodless) =>
        group.Length > 0 && !(bloodless && Bleeds(group)) && _emitters.Pick(group, random) is { } file
            ? _materials.Resolve(file)
            : null;

    /// <summary>
    /// `V_strstr( pchDecalName, "Flesh" )`: a decal `Impact` skips for a watcher in Pyrovision and during a truce
    /// (`fx_impact.cpp:137-146`).
    /// </summary>
    private static bool Bleeds(string group) => group.Contains("Flesh", StringComparison.Ordinal);

    /// <summary>The decal a bullet leaves on an entity, from the surfaceprop the server named, or null for none.</summary>
    /// <param name="surfaceProp">The dispatch's `m_nSurfaceProp`.</param>
    /// <param name="damageType">The dispatch's `m_nDamageType`.</param>
    /// <param name="renderMode">The struck entity's `m_nRenderMode`.</param>
    /// <param name="random">`random->RandomFloat( min, max )` for the weighted pick.</param>
    /// <param name="bloodless">Whether `Impact` skips a flesh decal (<see cref="Bleeds"/>).</param>
    /// <returns>The material, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="random"/> is null.</exception>
    /// <remarks>
    /// <see cref="DamageDecal"/>, then `TranslateDecalForGameMaterial` by the surfaceprop's game material, as for the world.
    /// </remarks>
    public DecalMaterial? ForEntity(
        int surfaceProp, int damageType, int renderMode, Func<float, float, float> random, bool bloodless = false)
    {
        ArgumentNullException.ThrowIfNull(random);

        char material = _surfacePropMaterial(surfaceProp);

        return DamageDecal(damageType, renderMode, material) is { } decal
            ? Picked(_emitters.Translate(decal, material), random, bloodless)
            : null;
    }

    /// <summary>What `PerformCustomEffects` reads of the struck surface: its game material and its flags.</summary>
    /// <param name="impact">The bullet.</param>
    /// <returns>The surface, or null for terrain.</returns>
    /// <remarks>
    /// **The material is the dispatch's own for a server impact** — `ParseImpactData` reads it from `m_nSurfaceProp` —
    /// and the struck texinfo's for a client bullet, as its trace's `surface.surfaceProps` gives it. The flags are always
    /// the trace's.
    /// </remarks>
    public (char GameMaterial, SurfaceProperties Flags)? Surface(ShotImpact impact)
    {
        // A solid entity's, by the struck hitbox's bone; `SURF_HITBOX` is no flag any reader here tests (B964).
        if (impact.Solid is { } solid)
        {
            return (_surfacePropMaterial(solid.SurfaceProp), SurfaceProperties.None);
        }

        // A static prop's `**studio**` surface: no flags, and the model's `$surfaceprop` — −1 for none, which reads as
        // surface zero (B421). The server's impact on one names its surfaceprop itself (B797).
        if (impact.StaticProp >= 0)
        {
            return (_surfacePropMaterial(impact.FromServer ? impact.SurfaceProp : impact.StudioSurfaceProp), SurfaceProperties.None);
        }

        // Terrain's `**displacement**` surface: flags zero (`FUN_18016f290`), and its material's surfaceprop slot.
        if (!impact.FromServer && impact.DisplacementTexdata >= 0)
        {
            return (_surfacePropMaterial(TerrainProp(impact.DisplacementTexdata, impact.SurfaceProp2)), SurfaceProperties.None);
        }

        if (impact.Texinfo < 0 || impact.Texinfo >= _texinfo.Count)
        {
            return null;
        }

        BspTexinfo surface = _texinfo[impact.Texinfo];
        char gameMaterial;

        if (impact.FromServer)
        {
            gameMaterial = _surfacePropMaterial(impact.SurfaceProp);
        }
        else
        {
            gameMaterial = surface.Texdata >= 0 && surface.Texdata < _gameMaterials.Length
                ? _gameMaterials[surface.Texdata]
                : '\0';
        }

        return (gameMaterial, surface.Flags);
    }

    /// <summary>Every material an impact could draw with, for loading with the map.</summary>
    /// <returns>The drawn materials' names: a Subrect's atlas, not the Subrect.</returns>
    public IReadOnlyCollection<string> Drawn()
    {
        HashSet<string> drawn = new(StringComparer.OrdinalIgnoreCase);

        foreach (string file in _emitters.Files())
        {
            // A decal's `$modelmaterial` too, which draws it on a model (B415).
            if (_materials.Resolve(file)?.ModelMaterial is { } model)
            {
                drawn.Add(model);
            }

            if (_materials.Resolve(file)?.Draws is { } name)
            {
                drawn.Add(name);
            }
        }

        return drawn;
    }
}
