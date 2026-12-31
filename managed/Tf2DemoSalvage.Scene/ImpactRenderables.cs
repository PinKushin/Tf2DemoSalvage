using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// One view's legacy impact particles as the engine files them (B734): each emitter its own translucent renderable, the
/// simple singleton's particles one renderable drawn at the start of the translucent pass, and the client-side quads after
/// the view.
/// </summary>
/// <remarks>
/// - **An emitter is a `CParticleEffectBinding`**, a leaf-system renderable whose <c>IsTransparent</c> is always true
///   (`particlemgr.cpp:220`), collated by its box and sorted in its leaf by the box's centre (`clientleafsystem.cpp:1758-1783`);
///   its <c>DrawModel</c> draws its particles material by material (`particlemgr.cpp:296-485`).
/// - **`AddSimpleParticle` feeds the simple singleton**, which <c>DrawParticleSingletons</c> draws whole before the leaf
///   walk of every view's translucent pass, uncollated (`viewrender.cpp:4570`, `particles_ez.cpp:138-159`). The 3D sky draws
///   the skybox singleton, which nothing here feeds.
/// - **A `CFXQuad` is a `CClientSideEffect`**, drawn by <c>DrawEffects</c> after the view and unsorted
///   (`viewrender.cpp:1462-1463`).
/// </remarks>
public sealed class ImpactRenderables
{
    /// <summary>
    /// The first renderable number an emitter takes: below every entity's (<see cref="PlacedBatches.Of"/>) and every particle
    /// effect's ordinal, so no neighbour shares it.
    /// </summary>
    private const int FirstRenderable = int.MinValue / 2;

    private readonly List<(TranslucentPlacement? Placement, string Material, List<DetailSpriteVertex> Corners, bool OnViewModel)> _entries = [];
    private readonly Dictionary<string, List<DetailSpriteVertex>> _singleton = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DetailSpriteVertex>> _quads = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ParticleBatch> _batches = [];
    private readonly Func<string, List<DetailSpriteVertex>> _cornersFor;
    private readonly Func<string, List<DetailSpriteVertex>> _singletonFor;
    private int _used;
    private int _start;
    private int _renderable;
    private bool _handed;
    private TranslucentPlacement? _placement;
    private bool _onViewModel;

    /// <summary>A view's renderables, built each frame.</summary>
    public ImpactRenderables()
    {
        _cornersFor = CornersFor;
        _singletonFor = material => Pooled(_singleton, material);
    }

    /// <summary>How many emitters the view did not collate.</summary>
    public int Culled { get; private set; }

    /// <summary>Starts a view's frame, keeping the lists.</summary>
    public void Begin()
    {
        _used = 0;
        _handed = false;
        _renderable = FirstRenderable;
        Culled = 0;

        foreach (List<DetailSpriteVertex> corners in _singleton.Values)
        {
            corners.Clear();
        }

        foreach (List<DetailSpriteVertex> corners in _quads.Values)
        {
            corners.Clear();
        }
    }

    /// <summary>One effect's emitters, singleton particles and quads, from the view's camera.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="sees">Whether the view collates a box; null collates every emitter (no view walk ran).</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <param name="clientEffects">
    /// Whether the view runs <c>DrawEffects</c> — the main view and a monitor's, through <c>ViewDrawScene</c>
    /// (`viewrender.cpp:1462-1463`, `:3224`); a water view and the 3D sky do not.
    /// </param>
    /// <param name="singletons">Whether the view draws the simple singleton: every view but the 3D sky (`viewrender.cpp:4570`).</param>
    public void Add(
        ImpactEffect effect,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf,
        bool clientEffects,
        bool singletons)
    {
        ArgumentNullException.ThrowIfNull(effect);

        for (int e = 0; e < effect.Emitters.Count; e++)
        {
            ImpactEmitter emitter = effect.Emitters[e];

            if (emitter.Particles.Count == 0)
            {
                continue;
            }

            if (emitter.Singleton)
            {
                if (singletons)
                {
                    ImpactDraw.BuildEmitter(emitter, eye, forward, right, up, _singletonFor);
                }

                continue;
            }

            (Vector3 Min, Vector3 Max) box = emitter.RenderBox();

            if (Collates(box, emitter.SortOrigin, sees, placeOf))
            {
                ImpactDraw.BuildEmitter(emitter, eye, forward, right, up, _cornersFor);
            }
        }

        if (clientEffects)
        {
            ImpactDraw.Quads(effect, _quads);
            ImpactDraw.Lines(effect, eye, _quads);
        }
    }

    /// <summary>A map's dust volume, a `CParticleEffectBinding` as an emitter is (B990).</summary>
    /// <param name="dust">The volume.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Add(
        ClientFuncDust dust,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf)
    {
        ArgumentNullException.ThrowIfNull(dust);

        if (dust.Motes.Count > 0 && Collates(dust.Box ?? BoxOf(dust.Motes, static mote => mote.Position), dust.SortOrigin, sees, placeOf))
        {
            ImpactDraw.Dust(dust, eye, forward, right, up, CornersFor(ClientFuncDust.Material));
        }
    }

    /// <summary>A map's smoke stack, likewise (B990).</summary>
    /// <param name="stack">The stack.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <param name="sphere">Whether its material's shader is `ParticleSphere`.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Add(
        ClientSmokeStackEntity stack,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf,
        bool sphere)
    {
        ArgumentNullException.ThrowIfNull(stack);

        if (stack is { Material: { } material, Puffs.Count: > 0 } &&
            Collates(BoxOf(stack.Puffs, static puff => puff.Position), stack.SortOrigin, sees, placeOf))
        {
            ImpactDraw.Smoke(stack, eye, forward, right, up, sphere, CornersFor(material));
        }
    }

    /// <summary>A map's steam jet, likewise (B990).</summary>
    /// <param name="jet">The jet.</param>
    /// <param name="colors">Its light (<see cref="ImpactDraw.SteamColors"/>).</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Add(
        ClientSteamJet jet,
        IReadOnlyList<Vector3> colors,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf)
    {
        ArgumentNullException.ThrowIfNull(jet);

        if (jet.Puffs.Count > 0 && Collates(jet.Box, jet.SortOrigin, sees, placeOf))
        {
            ImpactDraw.Steam(jet, colors, eye, forward, right, up, CornersFor(jet.Material));
        }
    }

    /// <summary>A text hung in the world, a renderable of its own (B1201).</summary>
    /// <param name="text">The text.</param>
    /// <param name="origin">Its entity's `GetAbsOrigin()`.</param>
    /// <param name="angles">Its entity's `GetAbsAngles()`.</param>
    /// <param name="right">The view's right.</param>
    /// <param name="up">The view's up.</param>
    /// <param name="seconds">`gpGlobals->curtime`, which turns a rainbow.</param>
    /// <param name="conVars">The watcher's console variables, or null for their defaults.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Add(
        ClientWorldText text,
        (float X, float Y, float Z) origin,
        (float Pitch, float Yaw, float Roll) angles,
        Vector3 right,
        Vector3 up,
        float seconds,
        Func<string, string?>? conVars,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Text.IsEmpty)
        {
            return;
        }

        StudioBox local = WorldTextDraw.BoxOf(text);
        (float minX, float minY, float minZ, float maxX, float maxY, float maxZ) = WorldSpaceBounds.Placed(local, origin, angles);
        Vector3 at = new(origin.X, origin.Y, origin.Z);

        // `SortEntities` takes the middle of the box as it is unturned (`clientleafsystem.cpp:1770-1776`).
        Vector3 middle = at + (new Vector3(local.MinX + local.MaxX, local.MinY + local.MaxY, local.MinZ + local.MaxZ) * 0.5f);

        if (Collates((new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ)), at, sees, placeOf, middle))
        {
            WorldTextDraw.Build(text, at, angles, right, up, WorldTextDraw.HueAt(seconds, conVars), CornersFor(WorldTextFonts.MaterialOf(text.Font)));
        }
    }

    /// <summary>The ring over a dropped flag, a renderable of its own (B1351).</summary>
    /// <param name="flag">The flag it hangs over.</param>
    /// <param name="roundState">`State_Get()`; null for no game rules.</param>
    /// <param name="at">The ring's origin.</param>
    /// <param name="right">The view's right.</param>
    /// <param name="up">The view's up.</param>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    /// <param name="conVars">The watcher's console variables, or null for their defaults.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    public void Add(
        in SceneFlag flag,
        int? roundState,
        Vector3 at,
        Vector3 right,
        Vector3 up,
        float seconds,
        Func<string, string?>? conVars,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf)
    {
        if (FlagReturnRing.Draws(flag, roundState, right) && Collates(FlagReturnRing.BoxOf(at), at, sees, placeOf))
        {
            FlagReturnRing.Build(flag, at, right, up, seconds, FlagReturnRing.SizeOf(conVars), _cornersFor);
        }
    }

    /// <summary>A dispenser's gauge, a renderable of its own (B1315).</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="place">Its attachment, posed.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Add(
        ClientVguiScreen screen,
        ParticleControlPoint place,
        Vector3 eye,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf)
    {
        ArgumentNullException.ThrowIfNull(screen);

        if (!VguiScreenDraw.FacesAway(place, eye) && Collates(VguiScreenDraw.BoxOf(screen, place), place.At, sees, placeOf))
        {
            VguiScreenDraw.Build(screen, place, _cornersFor);
        }
    }

    /// <summary>A map's smoke volume, likewise (B990).</summary>
    /// <param name="volume">The volume.</param>
    /// <param name="at">Where its entity is, which moves its box and not its puffs.</param>
    /// <param name="cells">Its cells.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="sees">Whether the view collates a box; null collates every one.</param>
    /// <param name="placeOf">The view's place for a collated box; null places none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Add(
        ClientSmokeVolume volume,
        Vector3 at,
        IReadOnlyList<SmokeCell> cells,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf)
    {
        ArgumentNullException.ThrowIfNull(volume);

        if (volume is { Material: { } material, Puffs.Count: > 0, Density: > 0f } &&
            Collates((volume.Box.Min + at, volume.Box.Max + at), at, sees, placeOf))
        {
            ImpactDraw.Volume(volume, cells, eye, forward, right, up, CornersFor(material));
        }
    }

    /// <summary>The face of a spy's watch, `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (`c_vguiscreen.cpp:213-219`, B1318): no view collates it.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="place">Its attachment, posed, as the view models' camera sees it.</param>
    /// <param name="eye">The view's origin.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void AddToViewModel(ClientVguiScreen screen, ParticleControlPoint place, Vector3 eye)
    {
        ArgumentNullException.ThrowIfNull(screen);

        place = VguiScreenDraw.ThroughAngles(place);

        if (!VguiScreenDraw.FacesAway(place, eye))
        {
            _placement = null;
            _start = _used;
            _onViewModel = true;
            VguiScreenDraw.Build(screen, place, _cornersFor);
            _onViewModel = false;
        }
    }

    /// <summary>`GrowBBoxFromParticlePositions` (`particlemgr.cpp:638-651`), for an effect that sets no box: a stack, and a frozen volume of dust.</summary>
    private static (Vector3 Min, Vector3 Max) BoxOf<T>(IReadOnlyList<T> particles, Func<T, Vector3> position)
    {
        Vector3 min = position(particles[0]);
        Vector3 max = min;

        for (int at = 1; at < particles.Count; at++)
        {
            min = Vector3.Min(min, position(particles[at]));
            max = Vector3.Max(max, position(particles[at]));
        }

        return (min, max);
    }

    /// <summary>Whether the view collates a box; where it does, what is built next is placed by it.</summary>
    private bool Collates(
        (Vector3 Min, Vector3 Max) box, Vector3 sortOrigin, Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? placeOf, Vector3? middle = null)
    {
        if (sees is not null && !sees(box))
        {
            Culled++;
            return false;
        }

        Vector3 centre = middle ?? ((box.Min + box.Max) * 0.5f);

        _placement = placeOf is null
            ? null
            : new TranslucentPlacement(
                placeOf(box), (centre.X, centre.Y, centre.Z), _renderable++, (sortOrigin.X, sortOrigin.Y, sortOrigin.Z));
        _start = _used;
        return true;
    }

    /// <summary>A client-side effect's corners — a tracer line's — drawn after the view with the quads.</summary>
    /// <param name="material">The material.</param>
    /// <param name="corners">The corners, copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="corners"/> is null.</exception>
    public void AddClientEffect(string material, IReadOnlyList<DetailSpriteVertex> corners)
    {
        ArgumentNullException.ThrowIfNull(corners);

        List<DetailSpriteVertex> into = Pooled(_quads, material);

        for (int at = 0; at < corners.Count; at++)
        {
            into.Add(corners[at]);
        }
    }

    /// <summary>Whether this frame built anything for the view.</summary>
    public bool Any
    {
        get
        {
            for (int at = 0; at < _used; at++)
            {
                if (_entries[at].Corners.Count > 0)
                {
                    return true;
                }
            }

            foreach (List<DetailSpriteVertex> corners in _singleton.Values)
            {
                if (corners.Count > 0)
                {
                    return true;
                }
            }

            foreach (List<DetailSpriteVertex> corners in _quads.Values)
            {
                if (corners.Count > 0)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>The view's batches: the singleton's, each emitter's, then the quads'.</summary>
    /// <param name="materials">Every particle material, by name.</param>
    /// <returns>
    /// The batches, valid until the next <see cref="Begin"/>, and the same ones if asked again before it: their corners are made the shader's once.
    /// </returns>
    public IReadOnlyList<ParticleBatch> Batches(IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        ArgumentNullException.ThrowIfNull(materials);

        if (_handed)
        {
            return _batches;
        }

        _handed = true;
        _batches.Clear();

        foreach ((string name, List<DetailSpriteVertex> corners) in _singleton)
        {
            if (corners.Count > 0 && materials.TryGetValue(name, out ParticleMaterial material))
            {
                material.ToShader(corners);
                _batches.Add(new ParticleBatch(corners, material, Pass: ParticlePass.Singletons));
            }
        }

        for (int at = 0; at < _used; at++)
        {
            (TranslucentPlacement? placement, string name, List<DetailSpriteVertex> corners, bool onViewModel) = _entries[at];

            if (corners.Count > 0 && materials.TryGetValue(name, out ParticleMaterial material))
            {
                if (onViewModel)
                {
                    // `DrawSetColor` weighs every material of a panel's, whether or not it states `$vertexcolor` (`VguiRenderer`).
                    material = material with { Unlit = (true, true) };
                }

                material.ToShader(corners);
                _batches.Add(new ParticleBatch(corners, material, placement, onViewModel ? ParticlePass.ViewModel : ParticlePass.Translucent));
            }
        }

        foreach ((string name, List<DetailSpriteVertex> corners) in _quads)
        {
            if (corners.Count > 0 && materials.TryGetValue(name, out ParticleMaterial material))
            {
                material.ToShader(corners);

                // `clienteffects->DrawEffects` comes after `DisableFog()` (`viewrender.cpp:1437`, `:1463`; B1109).
                _batches.Add(new ParticleBatch(corners, material with { NoFog = true }));
            }
        }

        return _batches;
    }

    /// <summary>The current emitter's corners for a material: its own entry, started on the material's first particle.</summary>
    private List<DetailSpriteVertex> CornersFor(string material)
    {
        for (int at = _start; at < _used; at++)
        {
            if (string.Equals(_entries[at].Material, material, StringComparison.OrdinalIgnoreCase))
            {
                return _entries[at].Corners;
            }
        }

        if (_entries.Count == _used)
        {
            _entries.Add((null, material, [], false));
        }

        List<DetailSpriteVertex> corners = _entries[_used].Corners;

        corners.Clear();
        _entries[_used] = (_placement, material, corners, _onViewModel);
        _used++;

        return corners;
    }

    private static List<DetailSpriteVertex> Pooled(Dictionary<string, List<DetailSpriteVertex>> into, string material)
    {
        if (!into.TryGetValue(material, out List<DetailSpriteVertex>? corners))
        {
            into[material] = corners = [];
        }

        return corners;
    }
}
