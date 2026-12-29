using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What TF2's particle data actually is, measured before anything is built against it (B373).
/// </summary>
/// <remarks>
/// **A rocket draws its model and none of its effects, and the question is how big that gap is.**
/// `C_TFProjectile_Rocket::CreateTrails` (`c_tf_projectile_rocket.cpp:48`) asks for named systems —
/// `rockettrail`, `rockettrail_underwater`, `rockettrail_airstrike`, `critical_rocket_red` — and
/// those names index `.pcf` files the game ships. This counts them rather than guessing, because
/// "a particle system is a big subsystem" is an assertion until somebody measures the denominator.
///
/// <code>
///   particles                 the files and how much they hold
///   particles rockettrail     which file declares one system
/// </code>
/// </remarks>
public sealed class ParticleProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "particles";

    /// <inheritdoc/>
    public string Summary =>
        "the particle files TF2 ships and the systems they declare: particles [system substring]";

    /// <summary>The material flags that turn a non-<c>SpriteCard</c> shader's blending on (B734).</summary>
    private static readonly string[] BlendingFlags = ["$translucent", "$additive", "$vertexalpha"];

    /// <summary>One system's functions, each with every parameter it declares.</summary>
    /// <remarks>
    /// **A colour printed as `.Number` reads as zero and says nothing**, which is how `Color Random`'s two
    /// bounds once came out as unset rather than unprinted — so a vector type is printed as its lanes.
    /// </remarks>
    private static void Print(TextWriter output, ParticleSystem system)
    {
        List<(string Kind, IReadOnlyList<ParticleFunction> Functions)> kinds =
        [
            ("emitter", system.Emitters),
            ("initializer", system.Initializers),
            ("operator", system.Operators),
            ("constraint", system.Constraints),
            ("renderer", system.Renderers),
        ];

        // The definition's own attributes (material, radius, max_particles), which every spawn starts from.
        output.WriteLine("    definition");
        PrintParameters(output, system.Parameters, "      ");

        foreach ((string kind, IReadOnlyList<ParticleFunction> functions) in kinds)
        {
            foreach (ParticleFunction function in functions)
            {
                output.WriteLine($"    {kind} {function.Function}");
                PrintParameters(output, function.Parameters, "      ");
            }
        }
    }

    /// <summary>The operators that write the kill list (+0x276c, `builtin_particle_ops.obj`): the only ways a particle ends.</summary>
    private static readonly HashSet<string> Killers = new(StringComparer.Ordinal)
    {
        "Lifespan Decay", "Lifespan Minimum Velocity Decay", "Cull Random", "Cull when crossing plane",
        "Cull relative to model", "Alpha Fade and Decay",
    };

    /// <summary>`particles functions`: every function with its uses; with a name, or `*` for all, each parameter it states, how often, and its commonest values.</summary>
    private static void PrintFunctions(TextWriter output, GameArchives store, string? named)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<(string Kind, ParticleFunction Function)> all = [];

        foreach (string path in ParticleManifest.Files(store.Read))
        {
            foreach ((string one, ParticleSystem system) in
                store.Read(path) is { Length: > 0 } raw ? ParticleSystems.Read(raw) : new Dictionary<string, ParticleSystem>())
            {
                if (!seen.Add(one))
                {
                    continue;
                }

                if (named is not (null or "*") &&
                    system.Emitters.Concat(system.Initializers).Concat(system.Operators).Concat(system.Forces)
                        .Concat(system.Constraints).Concat(system.Renderers)
                        .Any(function => string.Equals(function.Function, named, StringComparison.OrdinalIgnoreCase)))
                {
                    output.WriteLine($"    {path}: {one}");
                }

                all.AddRange(system.Emitters.Select(static function => ("emitter", function)));
                all.AddRange(system.Initializers.Select(static function => ("initializer", function)));
                all.AddRange(system.Operators.Select(static function => ("operator", function)));
                all.AddRange(system.Forces.Select(static function => ("force", function)));
                all.AddRange(system.Constraints.Select(static function => ("constraint", function)));
                all.AddRange(system.Renderers.Select(static function => ("renderer", function)));
            }
        }

        output.WriteLine($"  {seen.Count} systems, {all.Count} functions");

        foreach (IGrouping<(string Kind, string Function), ParticleFunction> uses in all
            .GroupBy(static one => (one.Kind, one.Function.Function), static one => one.Function)
            .Where(group => named is null or "*" || string.Equals(group.Key.Function, named, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static group => group.Key.Kind, StringComparer.Ordinal).ThenByDescending(static group => group.Count()))
        {
            output.WriteLine($"  {uses.Count(),5} {uses.Key.Kind} {uses.Key.Function}");

            if (named is null)
            {
                continue;
            }

            foreach (IGrouping<string, DmxValue> stated in uses
                .SelectMany(static function => function.Parameters)
                .Where(static one => one.Key is not ("functionName" or "name") && one.Value.Elements is null)
                .GroupBy(static one => one.Key, static one => one.Value, StringComparer.Ordinal)
                .OrderBy(static group => group.Key, StringComparer.Ordinal))
            {
                IEnumerable<string> commonest = stated
                    .GroupBy(static value => value.Type is DmxAttributeType.Real or DmxAttributeType.Whole or DmxAttributeType.Boolean
                        ? value.Number.ToString("0.####", CultureInfo.InvariantCulture)
                        : value.Vector.ToString("0.##", CultureInfo.InvariantCulture))
                    .OrderByDescending(static group => group.Count())
                    .Take(7)
                    .Select(static group => $"{group.Key} x{group.Count()}");

                output.WriteLine($"        {stated.Count(),5} '{stated.Key}': {string.Join(", ", commonest)}");
            }
        }
    }

    /// <summary>Every scalar, vector or text attribute, sorted; element arrays are skipped.</summary>
    private static void PrintParameters(TextWriter output, IReadOnlyDictionary<string, DmxValue> parameters, string indent)
    {
        foreach ((string parameter, DmxValue value) in parameters
            .Where(one => one.Key is not ("functionName" or "name") && one.Value.Elements is null)
            .OrderBy(one => one.Key, StringComparer.Ordinal))
        {
            bool vector = value.Type
                is DmxAttributeType.Colour or DmxAttributeType.Vector3
                or DmxAttributeType.Vector4 or DmxAttributeType.Angle;

            string shown = vector
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"({value.Vector.X:0.##} {value.Vector.Y:0.##} {value.Vector.Z:0.##} {value.Vector.W:0.##})")
                : value.Text ?? string.Create(
                    CultureInfo.InvariantCulture, $"{value.Number:0.####}");

            output.WriteLine($"{indent}{parameter} = {shown} ({value.Type})");
        }
    }

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } game)
        {
            output.WriteLine("No TF2 install found, so there is nothing to measure.");
            return;
        }

        string filter = arguments.Count > 0 ? arguments[0] : string.Empty;

        // **Every archive, because a `.pcf` can live in any of them** — and a probe that opens one
        // by hand and reports "not found" is answering about itself
        // (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control`).
        List<string> archives =
        [
            .. Directory.EnumerateFiles(game, "*_dir.vpk").OrderBy(one => one, StringComparer.Ordinal),
        ];

        output.WriteLine($"{archives.Count} archives in {game}");

        long files = 0;
        long bytes = 0;
        List<(string Archive, string Path, long Size)> found = [];

        foreach (string archive in archives)
        {
            VpkArchive open = VpkArchive.Open(archive);

            foreach (string path in open.Paths)
            {
                if (!path.EndsWith(".pcf", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                files++;

                long size = open.TryFind(path, out VpkEntry entry) ? entry.Size : 0;

                bytes += size;
                found.Add((Path.GetFileName(archive), path, size));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {files} .pcf files, {bytes / 1024d / 1024d:0.0} MB total"));

        // **The largest few, because a format's cost is carried by its biggest files** and a count
        // alone cannot say whether this is a weekend or a month.
        foreach ((string archive, string path, long size) in found
            .OrderByDescending(one => one.Size)
            .Take(8))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"    {size / 1024d:0} KB  {path}  ({archive})"));
        }

        if (found.Count == 0)
        {
            output.WriteLine("  none — which for a game that draws rocket trails means this probe " +
                "is looking in the wrong place, not that TF2 ships no particles.");
            return;
        }

        // **The format's own header, read rather than assumed.** A `.pcf` is a DMX file and its
        // first line is plain text naming the encoding and version, which decides how much of a
        // reader is needed: a binary DMX is a different job from a keyvalues one.
        (string _, string sample, long _) = found.OrderByDescending(one => one.Size).First();

        foreach (string archive in archives)
        {
            VpkArchive open = VpkArchive.Open(archive);

            if (open.ReadFile(sample) is not { Length: > 64 } bytesOf)
            {
                continue;
            }

            string header = Encoding.ASCII.GetString(bytesOf, 0, 64).Split('\0')[0];

            output.WriteLine($"  header of {Path.GetFileName(sample)}: {header}");
            break;
        }

        if (filter.Length == 0)
        {
            return;
        }

        // **One system in full, every function with every parameter.** The `.pcf` is shipped data and states
        // what a closed renderer or emitter is parameterised by, which is the strongest source short of the
        // binary (`docs/memory/nothing-is-closed.md`). Reaching for this rather than guessing is how
        // `emit_instantaneously` was found to be what an explosion actually uses.
        if (filter.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Count < 2)
            {
                output.WriteLine("Usage: particles system <system name>");
                return;
            }

            GameArchives store = GameArchives.Open(game);
            Dictionary<string, ParticleSystem> everything = new(StringComparer.OrdinalIgnoreCase);

            foreach (string path in ParticleManifest.Files(store.Read))
            {
                if (store.Read(path) is { Length: > 0 } raw)
                {
                    foreach ((string one, ParticleSystem declared) in ParticleSystems.Read(raw))
                    {
                        everything.TryAdd(one, declared);
                    }
                }
            }

            if (!everything.TryGetValue(arguments[1], out ParticleSystem? asked))
            {
                output.WriteLine($"  '{arguments[1]}' is in none of the manifest's files.");
                return;
            }

            Print(output, asked);

            foreach (string child in asked.Children.Select(c => c.Name))
            {
                output.WriteLine($"  --- child '{child}'");

                if (everything.TryGetValue(child, out ParticleSystem? kid))
                {
                    Print(output, kid);
                }
            }

            return;
        }

        // **Every function the manifest's systems use, and what each states** (B971): a name an operator reads and no file states
        // is a name misread, which no unit test that writes the same name can see.
        if (filter.Equals("functions", StringComparison.OrdinalIgnoreCase))
        {
            PrintFunctions(output, GameArchives.Open(game), arguments.Count > 1 ? arguments[1] : null);
            return;
        }

        // **Which systems declare an initializer that never runs, or one that runs later than it is declared** (B1072).
        if (filter.Equals("initializers", StringComparison.OrdinalIgnoreCase))
        {
            GameArchives store = GameArchives.Open(game);
            HashSet<string> all = new(StringComparer.OrdinalIgnoreCase);
            (int skipping, int moved) = (0, 0);

            foreach ((string one, ParticleSystem declared) in ParticleManifest.Files(store.Read)
                .SelectMany(path => store.Read(path) is { Length: > 0 } raw ? ParticleSystems.Read(raw) : new Dictionary<string, ParticleSystem>())
                .Where(pair => all.Add(pair.Key)))
            {
                ParticleFunction[] running = ParticleInitializers.Running(declared.Initializers);
                ParticleFunction[] never = [.. declared.Initializers.Except(running)];
                skipping += never.Length > 0 ? 1 : 0;
                moved += never.Length == 0 && !running.SequenceEqual(declared.Initializers) ? 1 : 0;

                if (never.Length > 0)
                {
                    output.WriteLine($"  {one}: never {string.Join(", ", never.Select(static function => function.Function))}");
                }
            }

            output.WriteLine($"  of {all.Count} systems {skipping} have one that never runs, and {moved} more run theirs in another order");
            return;
        }

        // **Which bursts state no per-frame cap, by its −1** (B970): each made nothing while −1 was read as a cap.
        if (filter.Equals("uncapped", StringComparison.OrdinalIgnoreCase))
        {
            GameArchives store = GameArchives.Open(game);
            HashSet<string> all = new(StringComparer.OrdinalIgnoreCase);
            SortedSet<string> uncapped = new(StringComparer.OrdinalIgnoreCase);
            (int scaleStated, int countStated) = (0, 0);

            foreach (string path in ParticleManifest.Files(store.Read))
            {
                foreach ((string one, ParticleSystem declared) in
                    store.Read(path) is { Length: > 0 } raw ? ParticleSystems.Read(raw) : new Dictionary<string, ParticleSystem>())
                {
                    ParticleFunction[] bursts = [.. declared.Emitters.Where(static emitter => emitter.Function == "emit_instantaneously")];
                    if (all.Add(one) && bursts.Any(static emitter => emitter.Number("maximum emission per frame", 0d) < 0d))
                    {
                        uncapped.Add(one);
                    }

                    // The control for the two absences below: how often each key is stated at all.
                    scaleStated += bursts.Count(static emitter => emitter.Parameters.ContainsKey("emission count scale control point"));
                    countStated += bursts.Count(static emitter => emitter.Parameters.ContainsKey("num_to_emit"));

                    if (bursts.Any(static emitter => emitter.Number("emission count scale control point", -1d) >= 0d))
                    {
                        output.WriteLine($"  scaled by a control point: {one}");
                    }

                    if (bursts.Any(static emitter => !emitter.Parameters.ContainsKey("num_to_emit")))
                    {
                        output.WriteLine($"  no num_to_emit stated: {one}");
                    }
                }
            }

            output.WriteLine($"  bursts stating `emission count scale control point`: {scaleStated}, `num_to_emit`: {countStated}");
            output.WriteLine($"  {uncapped.Count} of {all.Count} systems have a burst with a negative cap");
            output.WriteLine("  " + string.Join(", ", uncapped));
            return;
        }

        // **Which systems can kill a particle at all** (B557 row 3). `CParticleCollection::Simulate` has no age kill: a
        // particle dies only through an operator that writes the kill list (+0x276c), and in `particles.lib` six do —
        // `C_OP_Decay`, `C_OP_VelocityDecay`, `C_OP_Cull`, `C_OP_PlaneCull`, `C_OP_ModelCull`, `C_OP_FadeAndKill`.
        if (filter.Equals("killers", StringComparison.OrdinalIgnoreCase))
        {
            GameArchives store = GameArchives.Open(game);
            Dictionary<string, ParticleSystem> loaded = new(StringComparer.OrdinalIgnoreCase);

            foreach (string path in ParticleManifest.Files(store.Read))
            {
                if (store.Read(path) is { Length: > 0 } raw)
                {
                    foreach ((string one, ParticleSystem declared) in ParticleSystems.Read(raw))
                    {
                        loaded.TryAdd(one, declared);
                    }
                }
            }

            IReadOnlyDictionary<string, IParticleOperator> known = ParticleOperators.All();
            int none = 0;
            int implemented = 0;
            int unimplemented = 0;
            int noneThatMake = 0;
            List<string>? makers = null;
            Dictionary<string, int> makerOperators = new(StringComparer.Ordinal);
            Dictionary<string, int> uses = new(StringComparer.Ordinal);

            foreach (string killer in Killers)
            {
                uses[killer] = 0;
            }

            foreach (ParticleSystem system in loaded.Values)
            {
                List<string> declared = [.. system.Operators.Select(one => one.Function).Where(Killers.Contains)];

                foreach (string one in declared)
                {
                    uses[one]++;
                }

                if (declared.Count == 0)
                {
                    none++;

                    // The ones that make particles at all: an emitter, or initial particles.
                    if (system.Emitters.Count > 0 ||
                        (system.Parameters.TryGetValue("initial_particles", out DmxValue initial) && initial.Number > 0d))
                    {
                        noneThatMake++;
                        (makers ??= []).Add(system.Name);

                        foreach (string one in system.Operators.Select(function => function.Function))
                        {
                            makerOperators[one] = makerOperators.GetValueOrDefault(one) + 1;
                        }
                    }
                }
                else if (declared.Any(known.ContainsKey))
                {
                    implemented++;
                }
                else
                {
                    unimplemented++;
                }
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {loaded.Count} systems: {none} declare no killer, {implemented} an implemented one, " +
                $"{unimplemented} only unimplemented ones; of the {none}, {noneThatMake} make particles"));

            output.WriteLine($"    e.g. {string.Join(", ", (makers ?? []).Order(StringComparer.Ordinal).Take(25))}");

            // `emission_rate` unpacks with the default "100" (`DmxElementUnpackInit<C_OP_ContinuousEmitter>`, +0x40), and
            // `ParticleEffect` reads an undeclared rate as 0: how many continuous emitters leave it out.
            int emitters = loaded.Values.SelectMany(one => one.Emitters).Count(one => one.Function == "emit_continuously");
            int rateless = loaded.Values.SelectMany(one => one.Emitters)
                .Count(one => one.Function == "emit_continuously" && !one.Parameters.ContainsKey("emission_rate"));

            output.WriteLine($"    emit_continuously: {emitters}, {rateless} of them declaring no emission_rate");

            // The operators those systems declare: a name the 2013 `particles.lib` does not know may kill in TF2's own.
            output.WriteLine("    their operators: " + string.Join(" | ", makerOperators
                .OrderByDescending(one => one.Value)
                .Select(one => string.Create(CultureInfo.InvariantCulture, $"{one.Key} {one.Value}"))));

            foreach ((string killer, int count) in uses.OrderByDescending(one => one.Value))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    {count,5}  {killer}{(known.ContainsKey(killer) ? string.Empty : "  (not implemented)")}"));
            }

            foreach (string named in arguments.Skip(1))
            {
                if (loaded.TryGetValue(named, out ParticleSystem? asked))
                {
                    output.WriteLine($"    {named}: [{string.Join(", ", asked.Operators.Select(one => one.Function))}]");
                }
            }

            return;
        }

        // **One burst run through the PRODUCTION path, tick by tick** (B415). `ParticleEffects.Bursts` then `Build`,
        // exactly as `MainForm.StepExplosions` and `DrawParticles` call them, with every child's live count and
        // every material's corner count printed. Built because a picture of an explosion showed one small streak
        // where eight children should be drawing, and "which of them is missing" is a count, not a look.
        //
        // **Every material is given a stand-in**, so the corner counts say what WOULD be drawn; whether the viewer
        // resolved a texture for it is a separate question and is printed separately, from the same archives.
        if (filter.Equals("burst", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Count < 2)
            {
                output.WriteLine("Usage: particles burst <system name> [ticks]");
                return;
            }

            GameArchives store = GameArchives.Open(game);
            Dictionary<string, ParticleSystem> loaded = new(StringComparer.OrdinalIgnoreCase);

            foreach (string path in ParticleManifest.Files(store.Read))
            {
                if (store.Read(path) is { Length: > 0 } raw)
                {
                    foreach ((string one, ParticleSystem declared) in ParticleSystems.Read(raw))
                    {
                        loaded.TryAdd(one, declared);
                    }
                }
            }

            if (!loaded.TryGetValue(arguments[1], out ParticleSystem? blast))
            {
                output.WriteLine($"  '{arguments[1]}' is in none of the manifest's files.");
                return;
            }

            int ticks = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 11;
            const float interval = 1f / 66f;

            // The same object and the same step `ParticleEffects.Bursts` makes, so the counts are production's.
            ParticleEffect effect = new(blast, loaded);
            ParticleControlPoint at = new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

            for (int tick = 0; tick < ticks; tick++)
            {
                effect.Step(at, interval);
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"  '{blast.Name}' after {ticks} ticks ({ticks * interval:0.###} s):"));

            // The root draws too: `critgun_weaponmodel_blu`'s lightning is the root's own sprites (B903), which a walk of
            // the children alone never printed.
            foreach (ParticleEffect child in (IEnumerable<ParticleEffect>)[effect, .. effect.Children])
            {
                string material = ParticleEffects.MaterialOf(child.System);

                // The quads each renderer WOULD build, through the production builders `Gather` dispatches to.
                // Camera 220 units out along +X looking back — the shape of the viewer's own shot.
                List<string> drawn = [];

                foreach (ParticleFunction renderer in child.System.Renderers)
                {
                    List<DetailSpriteVertex> corners = [];

                    if (renderer.Function == "render_animated_sprites")
                    {
                        ParticleSprites.Build(
                            child.Particles, -Vector3.UnitY, Vector3.UnitZ, corners, [],
                            (float)renderer.Number("animation rate", 0.1d),
                            renderer.Number("use animation rate as FPS", 0d) != 0d,
                            renderer.Number("animation_fit_lifetime", 0d) != 0d);
                    }
                    else if (renderer.Function == "render_sprite_trail")
                    {
                        ParticleSpriteTrails.Build(
                            child.Particles, new Vector3(220f, 0f, 0f), corners, [],
                            (float)renderer.Number("animation rate", 0.1d),
                            (float)renderer.Number("min length", 0d),
                            (float)renderer.Number("max length", 2000d),
                            (float)renderer.Number("length fade in time", 0d));
                    }

                    drawn.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{renderer.Function} {corners.Count / ParticleSprites.CornersPerParticle} quads"));
                }

                // A sample of what the live particles actually are, so "drew nothing" can be told apart from
                // "drew something too small or too faint to see".
                string first = child.Particles.Count == 0
                    ? "none alive"
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"first: radius {child.Particles.RadiusOf(0):0.##} alpha {child.Particles.AlphaOf(0):0.###} " +
                        $"trail {child.Particles.TrailLengthOf(0):0.###} " +
                        $"speed {(child.Particles.PositionOf(0) - child.Particles.PreviousOf(0)).Length() / interval:0.#} u/s " +
                        $"life {child.Particles.LifetimeOf(0):0.###}");

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    '{child.System.Name}' [{material}] vmt " +
                    $"{(store.Read("materials/" + material + ".vmt") is { Length: > 0 } ? "found" : "MISSING")}: " +
                    $"{child.Particles.Count} alive; {string.Join(", ", drawn)}; {first}"));
            }

            return;
        }

        // **What the viewer now loads, and what it costs** (B415). `MapAssets` used to open
        // `particles/rockettrail.pcf` alone, so `explosion.pcf` was absent and every explosion resolved to a
        // system that had never been read. This walks Valve's own manifest through the same two production calls
        // `MapAssets` makes — `ParticleManifest.Files` then `ParticleSystems.Read` — and times it, because
        // "load a hundred files at map load" is a claim about startup that nobody had measured.
        if (filter.Equals("manifest", StringComparison.OrdinalIgnoreCase))
        {
            GameArchives content = GameArchives.Open(game);
            IReadOnlyList<string> listed = ParticleManifest.Files(content.Read);

            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

            Dictionary<string, ParticleSystem> all = new(StringComparer.OrdinalIgnoreCase);
            int read = 0;
            long bytesRead = 0;
            List<string> absent = [];

            foreach (string path in listed)
            {
                if (content.Read(path) is not { Length: > 0 } raw)
                {
                    absent.Add(path);
                    continue;
                }

                read++;
                bytesRead += raw.Length;

                foreach ((string named, ParticleSystem one) in ParticleSystems.Read(raw))
                {
                    if (!all.ContainsKey(named))
                    {
                        all[named] = one;
                    }
                }
            }

            clock.Stop();

            // **The MATERIAL count is the number that decides whether eager loading is affordable**, not the
            // system count: `MapAssets` resolves one texture per distinct material name, and a `.vtf` decode plus
            // a GPU upload is orders of magnitude dearer than a DMX parse. Counted rather than assumed.
            HashSet<string> distinct = new(StringComparer.OrdinalIgnoreCase);

            foreach (ParticleSystem one in all.Values)
            {
                if (ParticleEffects.MaterialOf(one) is { Length: > 0 } material)
                {
                    distinct.Add(material);
                }
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  manifest lists {listed.Count}, {read} read ({bytesRead / 1024d / 1024d:0.0} MB), " +
                $"{absent.Count} absent, {all.Count} systems, {distinct.Count} distinct materials, " +
                $"{clock.ElapsedMilliseconds} ms to parse"));

            foreach (string one in absent)
            {
                output.WriteLine($"    absent: {one}");
            }

            IEnumerable<string> Users(string material) => all
                .Where(one => string.Equals(ParticleEffects.MaterialOf(one.Value), material, StringComparison.OrdinalIgnoreCase))
                .Select(static one => one.Key);

            // Their shaders, and which state an `$alpha`: an `UnlitGeneric` is weighed by its own and a `SpriteCard` is not (B1105).
            foreach (IGrouping<string, (string Name, float Alpha)> shader in distinct
                .Select(name => (Name: name, Vmt: content.Read($"materials/{name}.vmt") is { Length: > 0 } vmt ? VmtMaterial.Load(vmt, content.Read) : null))
                .GroupBy(
                    static one => one.Vmt?.Shader ?? "(no file)",
                    static one => (one.Name, ParticleMaterial.Of(one.Vmt, null, [], SpriteBlend.Translucent).Alpha),
                    StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(static shader => shader.Count()))
            {
                output.WriteLine($"    {shader.Count()} {shader.Key}; an $alpha other than one: " +
                    string.Join(", ", shader.Where(static one => MathF.Abs(one.Alpha - 1f) > 0.0001f).Select(one => $"{one.Name} {one.Alpha:0.##} ({string.Join(' ', Users(one.Name))})")));
            }

            // **The names the explosion work needs, asked of the merged set.** Each is a name Valve's code or a
            // shipped weapon script spells, and an absence here is the whole feature not drawing.
            foreach (string needed in new[]
            {
                "ExplosionCore_Wall", "ExplosionCore_MidAir", "ExplosionCore_MidAir_underwater",
                "rockettrail", "flaregun_destroyed",
            })
            {
                if (!all.TryGetValue(needed, out ParticleSystem? system))
                {
                    output.WriteLine($"    '{needed}': NOT LOADED");
                    continue;
                }

                // **The material and the renderer, because a system that loads and draws wrongly looks like a
                // system that does not load.** An explosion made of hard-edged quads is a blend or a sheet that
                // did not reach the draw, not a definition that is missing.
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    '{needed}': material '{ParticleEffects.MaterialOf(system)}', " +
                    $"{system.Renderers.Count} renderers, {system.Children.Count} children, " +
                    $"{system.Initializers.Count} initializers, {system.Operators.Count} operators"));

                foreach (ParticleFunction renderer in system.Renderers)
                {
                    output.WriteLine($"        renderer {renderer.Function}");
                }

                foreach (string child in system.Children.Select(c => c.Name))
                {
                    if (!all.TryGetValue(child, out ParticleSystem? kid))
                    {
                        output.WriteLine($"        child '{child}' NOT LOADED");
                        continue;
                    }

                    // **The RENDERER each child names, because only one of them is implemented.**
                    // `ParticleEffects.Gather` looks for `render_animated_sprites` and passes null otherwise, so
                    // a child declaring anything else draws with defaults — whole-texture UVs and no sheet —
                    // which is exactly what a hard-edged opaque quad looks like.
                    // **The EMITTER too, because `ParticleEffect.Emit` implements exactly one of them.** An
                    // explosion is a burst, and `emit_instantaneously` is a different function from
                    // `emit_continuously` — a child declaring it emits nothing at all here, which looks
                    // identical to a child whose material failed to resolve.
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"        child '{child}' material '{ParticleEffects.MaterialOf(kid)}'" +
                        $"  renderers [{string.Join(", ", kid.Renderers.Select(one => one.Function))}]" +
                        $"  emitters [{string.Join(", ", kid.Emitters.Select(one => one.Function))}]"));
                }
            }

            return;
        }

        // **Which OPERATORS the effects a rocket needs actually use, ranked.** The SDK ships
        // `particles.h` and no operator implementations, so every one is a closed-binary read
        // (B373) — and there is no point starting with the ones TF2 ships but this project never
        // reaches. `functionName` is the class each operator element names.
        if (filter.Equals("operators", StringComparison.OrdinalIgnoreCase))
        {
            Dictionary<string, int> used = new(StringComparer.Ordinal);
            int systems = 0;

            foreach (string archive in archives)
            {
                VpkArchive open = VpkArchive.Open(archive);

                foreach ((string _, string path, long _) in found.Where(
                    one => one.Archive == Path.GetFileName(archive)))
                {
                    if (open.ReadFile(path) is not { } raw)
                    {
                        continue;
                    }

                    foreach (DmxElement element in DmxFile.Read(raw))
                    {
                        if (element.Type == "DmeParticleSystemDefinition")
                        {
                            systems++;
                        }

                        if (element.Type != "DmeParticleOperator" ||
                            !element.Attributes.TryGetValue("functionName", out DmxValue function) ||
                            function.Text is not { Length: > 0 } named)
                        {
                            continue;
                        }

                        used[named] = used.TryGetValue(named, out int already) ? already + 1 : 1;
                    }
                }
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {systems} particle systems across {found.Count} files, " +
                $"{used.Count} distinct operators"));

            foreach ((string named, int count) in used
                .OrderByDescending(one => one.Value)
                .Take(20))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"    {count,5}  {named}"));
            }

            // **What each one is PARAMETERISED by, which is the strongest source short of the
            // binary.** The implementations are closed, so a name alone would have to be guessed
            // at — but the attributes a real operator carries constrain it hard: an operator with
            // `lifetime_min` and `lifetime_max` picks a value in a range, and one with
            // `gravity` and `drag` integrates a velocity.
            foreach (string archive in archives)
            {
                VpkArchive open = VpkArchive.Open(archive);

                if (open.ReadFile("particles/rockettrail.pcf") is not { } trail)
                {
                    continue;
                }

                HashSet<string> shown = new(StringComparer.Ordinal);

                foreach (IReadOnlyDictionary<string, DmxValue> bag in DmxFile.Read(trail)
                    .Where(one => one.Type == "DmeParticleOperator")
                    .Select(one => one.Attributes))
                {
                    if (!bag.TryGetValue("functionName", out DmxValue what) ||
                        what.Text is not { Length: > 0 } named ||
                        !shown.Add(named))
                    {
                        continue;
                    }

                    output.WriteLine($"    {named}");

                    foreach ((string attribute, DmxValue value) in bag
                        .Where(one => one.Key is not ("functionName" or "name"))
                        .OrderBy(one => one.Key, StringComparer.Ordinal))
                    {
                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"        {attribute} ({value.Type}) = " +
                            $"{value.Text ?? value.Number.ToString("0.###", CultureInfo.InvariantCulture)}"));
                    }
                }

                break;
            }

            return;
        }

        // **The sheet resource in a real `.vtf`, because its payload format is not published.**
        // `CSheet` is forward-declared in `particles.h` and defined nowhere in the SDK, so the
        // structure has to come from the FILES — the same route the compact ledges took
        // (`docs/findings/51`). The container IS published: `vtf.h:531` gives
        // `ResourceEntryInfo { uint32 eType; uint32 resData; }` after `numResources`, the id is
        // `MK_VTF_RSRC_ID( 0x10, 0, 0 )`, and the HIGH BYTE of `eType` is flags — so
        // `RSRCF_HAS_NO_DATA_CHUNK` (`0x02 << 24`) means `resData` IS the data rather than an
        // offset, and reading the offset unconditionally returns garbage.
        if (filter.Equals("sheet", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string archive in archives)
            {
                VpkArchive open = VpkArchive.Open(archive);

                // **The texture the MATERIAL names, not the material's own name.**
                // `effects/rocketrailsmoke.vmt` is a `SpriteCard` whose `$basetexture` is
                // `effects/smoke/smokelit` — asking for a `.vtf` beside the `.vmt` finds nothing,
                // which is how this probe first reported "not found" for a texture that ships.
                if (open.ReadFile("materials/effects/smoke/smokelit.vtf") is not
                    { Length: > 96 } vtf)
                {
                    continue;
                }

                int version = BitConverter.ToInt32(vtf, 8);
                int headerSize = BitConverter.ToInt32(vtf, 12);

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  rocketrailsmoke.vtf: {vtf.Length} bytes, version 7.{version}, " +
                    $"header {headerSize}"));

                if (version < 3)
                {
                    output.WriteLine("    below 7.3, so it carries no resources at all.");
                    return;
                }

                // **The header's tail, dumped rather than indexed.** `numResources` sits after the
                // 7.2 fields and three pad bytes, and getting that offset wrong reports zero
                // resources for a file that has them — which it did, at 0x4C. The bytes settle it.
                output.WriteLine("    --- header tail, 0x38 to 0x58 ---");

                for (int row = 0; row < 2; row++)
                {
                    int from = 0x38 + (row * 16);

                    string hex = string.Join(' ', vtf.Skip(from).Take(16)
                        .Select(one => one.ToString("x2", CultureInfo.InvariantCulture)));

                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture, $"      0x{from:x2}  {hex}"));
                }

                // Both candidate offsets, so the right one is chosen by which is plausible rather
                // than by which was assumed.
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"      numResources at 0x44 = {BitConverter.ToInt32(vtf, 0x44)}, " +
                    $"at 0x48 = {BitConverter.ToInt32(vtf, 0x48)}, " +
                    $"at 0x4C = {BitConverter.ToInt32(vtf, 0x4C)}"));

                int resources = BitConverter.ToInt32(vtf, 0x44);

                if (resources is < 0 or > 32)
                {
                    output.WriteLine("    that count is not plausible; the offset is still wrong.");
                    return;
                }

                output.WriteLine($"    {resources} resources");

                // Entries follow numResources, after its own four bytes of padding.
                for (int index = 0; index < resources && 0x50 + (index * 8) + 8 <= vtf.Length; index++)
                {
                    int at = 0x50 + (index * 8);

                    uint type = BitConverter.ToUInt32(vtf, at);
                    uint data = BitConverter.ToUInt32(vtf, at + 4);

                    uint id = type & 0x00FFFFFF;
                    uint flags = (type >> 24) & 0xFF;

                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"      id 0x{id:x6} flags 0x{flags:x2} data {data}" +
                        $"{((flags & 0x02) != 0 ? "  (IS the data, no chunk)" : "  (offset)")}"));

                }

                // **The PRODUCTION reader, on the file the walk above just described.** The
                // structure came out of these bytes, so a probe that read them a second time by
                // hand would only agree with itself; `VtfSheet` is what the viewer calls, and this
                // is the only thing that can catch it disagreeing
                // (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
                int width = BitConverter.ToUInt16(vtf, 0x10);
                int height = BitConverter.ToUInt16(vtf, 0x12);

                IReadOnlyList<SheetSequence> read = VtfSheet.Read(vtf);

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    VtfSheet.Read: {read.Count} sequences, texture {width}x{height}"));

                foreach (SheetSequence sequence in read)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"      sequence {sequence.Id}: clamp {sequence.Clamp}, " +
                        $"{sequence.Frames.Count} frames, total time {sequence.TotalTime:0.##}"));

                    // **Every frame, not the first four.** The cap this loop used to carry is what
                    // made a five-frame sequence print as four and put an open question into the
                    // finding — the INSTRUMENT's limit read as the format's, which is the fault
                    // `docs/memory/instrument-bugs-outnumber-decoder-bugs.md` collects.
                    for (int frame = 0; frame < sequence.Frames.Count; frame++)
                    {
                        SheetFrame one = sequence.Frames[frame];

                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"        frame {frame}: duration {one.Duration:0.##}  " +
                            $"uv ({one.U0:0.####} {one.V0:0.####})-({one.U1:0.####} {one.V1:0.####})" +
                            $"  = px ({one.U0 * width:0}, {one.V0 * height:0})-" +
                            $"({one.U1 * width:0}, {one.V1 * height:0})"));
                    }
                }

                // **What the SYSTEM says about the sheet, which is the parity question.** The frames
                // exist in the texture; which one a particle shows is decided by the renderer's own
                // parameters, and `render_animated_sprites` is in the closed client. The `.pcf` is
                // shipped data and states them, so this prints every parameter rather than the ones
                // already guessed at — `docs/memory/nothing-is-closed.md#shipped-data-settles-what-closed-code-cannot`.
                // **A second walk over EVERY archive, because the `.pcf` is not in the texture
                // one.** Reusing the archive that held `smokelit.vtf` printed nothing at all and
                // read as "the renderer declares no parameters" — the same shape as
                // `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control`, one archive deep.
                foreach (IReadOnlyDictionary<string, ParticleSystem> systems in archives
                    .Select(one => VpkArchive.Open(one).ReadFile("particles/rockettrail.pcf"))
                    .Where(one => one is not null)
                    .Select(one => ParticleSystems.Read(one!))
                    .Where(one => one.ContainsKey("rockettrail")))
                {
                    ParticleSystem trail = systems["rockettrail"];

                    // **Initializers as well as the renderer, because which SEQUENCE a particle
                    // plays is set at birth and the renderer only reads it.** Printing the renderer
                    // alone would have left the sequence number looking like a constant 0 — the
                    // definition's default — when an initializer may pick one per particle.
                    // The children too, because their particles are on screen beside the parent's
                    // and nothing had ever printed what they declare.
                    List<(string, IReadOnlyList<ParticleFunction>)> kinds =
                    [
                        ("renderer", trail.Renderers),
                        ("initializer", trail.Initializers),
                        ("operator", trail.Operators),
                    ];

                    foreach (string childName in trail.Children.Select(c => c.Name))
                    {
                        if (systems.TryGetValue(childName, out ParticleSystem? child))
                        {
                            kinds.Add(($"CHILD {childName} emitter", child.Emitters));
                            kinds.Add(($"CHILD {childName} initializer", child.Initializers));
                        }
                    }

                    foreach ((string kind, IReadOnlyList<ParticleFunction> functions) in kinds)
                    {
                        foreach (ParticleFunction function in functions)
                        {
                            output.WriteLine($"    {kind} {function.Function}");

                            foreach (KeyValuePair<string, DmxValue> parameter in function.Parameters)
                            {
                                // **A colour printed as `.Number` reads as zero and says nothing.**
                                // `Color Random`'s two bounds came out "0" and "0" that way, which
                                // looked like an unset parameter rather than an unprinted one — the
                                // instrument answering about itself again.
                                bool vector = parameter.Value.Type
                                    is DmxAttributeType.Colour or DmxAttributeType.Vector3
                                    or DmxAttributeType.Vector4 or DmxAttributeType.Angle;

                                string shown = vector
                                    ? string.Create(
                                        CultureInfo.InvariantCulture,
                                        $"({parameter.Value.Vector.X:0.##} {parameter.Value.Vector.Y:0.##} {parameter.Value.Vector.Z:0.##} {parameter.Value.Vector.W:0.##})")
                                    : string.Create(
                                        CultureInfo.InvariantCulture,
                                        $"{parameter.Value.Number:0.####}");

                                output.WriteLine(
                                    $"      {parameter.Key} = {shown} ({parameter.Value.Type})");
                            }
                        }
                    }
                }

                return;
            }

            output.WriteLine("  materials/effects/rocketrailsmoke.vtf not found.");
            return;
        }

        // **Which shipped definitions could be opaque renderables** (B734). `CParticleCollection::IsTranslucent` is the
        // definition's material's `IMaterial::IsTranslucent()` or any child's (client.dll `FUN_1808e2a50`, bit 3 of
        // +0x2724), and a definition naming no material gets `vgui/white` (`FUN_1808dcab0`). `SpriteCard` enables alpha
        // blending in every branch (`spritecard.cpp:255-267`), so only another shader with no blending flag can be opaque.
        if (filter.Equals("translucency", StringComparison.OrdinalIgnoreCase))
        {
            GameArchives store = GameArchives.Open(game);
            Dictionary<string, ParticleSystem> loaded = new(StringComparer.OrdinalIgnoreCase);

            foreach (string path in ParticleManifest.Files(store.Read))
            {
                if (store.Read(path) is { Length: > 0 } raw)
                {
                    foreach ((string one, ParticleSystem declared) in ParticleSystems.Read(raw))
                    {
                        loaded.TryAdd(one, declared);
                    }
                }
            }

            Dictionary<string, int> byShader = new(StringComparer.OrdinalIgnoreCase);
            List<string> unflagged = [];

            // On `UnlitGeneric` a particle's color reaches the pixel only under `$vertexcolor` (B1030).
            SortedDictionary<string, List<string>> untinted = new(StringComparer.OrdinalIgnoreCase);
            int tinted = 0;
            int named = 0;

            foreach (ParticleSystem system in loaded.Values)
            {
                string material = ParticleEffects.MaterialOf(system);

                named += system.Parameters.TryGetValue("material", out DmxValue stated) && stated.Text is { Length: > 0 } ? 1 : 0;

                if (store.Read("materials/" + material + ".vmt") is not { Length: > 0 } vmt)
                {
                    byShader["(missing)"] = byShader.GetValueOrDefault("(missing)") + 1;
                    continue;
                }

                VmtMaterial parsed = VmtMaterial.Parse(vmt);
                byShader[parsed.Shader] = byShader.GetValueOrDefault(parsed.Shader) + 1;

                if (ParticleMaterial.Of(parsed, null, [], default).Unlit is { } takes)
                {
                    if (takes.Color)
                    {
                        tinted++;
                    }
                    else if (untinted.TryGetValue(material, out List<string>? users))
                    {
                        users.Add(system.Name);
                    }
                    else
                    {
                        untinted[material] = [system.Name];
                    }
                }

                bool flagged = parsed.Shader.Contains("SpriteCard", StringComparison.OrdinalIgnoreCase) ||
                    BlendingFlags.Any(key => parsed.Value(key) is { Length: > 0 } v && v != "0") ||
                    (parsed.Value("$alpha") is { } alpha && float.TryParse(alpha, NumberStyles.Float, CultureInfo.InvariantCulture, out float a) && a < 1f);

                if (!flagged)
                {
                    unflagged.Add($"{system.Name} [{material}, {parsed.Shader}]");
                }
            }

            output.WriteLine(
                $"  {loaded.Count} systems, {named} naming a material; by shader: " +
                string.Join(", ", byShader.OrderByDescending(one => one.Value).Select(one => one.Key + " " + one.Value.ToString(CultureInfo.InvariantCulture))));
            output.WriteLine($"  on UnlitGeneric {tinted} systems state $vertexcolor; the materials that do not:");

            foreach ((string material, List<string> users) in untinted)
            {
                output.WriteLine($"    {material}: {string.Join(", ", users)}");
            }

            // `view model effect` (definition +0x214) files an effect `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (`particlemgr.cpp:1277`).
            List<string> viewModel = [.. loaded.Values
                .Where(one => one.Parameters.TryGetValue("view model effect", out DmxValue flag) && flag.Number != 0d)
                .Select(one => one.Name)
                .Order(StringComparer.Ordinal)];

            output.WriteLine($"  {viewModel.Count} declare 'view model effect': {string.Join(", ", viewModel)}");
            output.WriteLine($"  {unflagged.Count} on a non-SpriteCard material with no blending flag and $alpha >= 1:");

            foreach (string one in unflagged.Order(StringComparer.Ordinal))
            {
                output.WriteLine($"    {one}");
            }

            return;
        }

        // **What every shipped `SpriteCard` actually declares**, because two open items in B373 are
        // only worth building if some material uses them. `$modblend` is the precedent: it is
        // declared in three VMTs, read by nothing, and its correct implementation is nothing
        // (`docs/findings/12-shader-parity.md`). A census of REQUESTS is the only thing that can
        // tell those apart from a real gap
        // (`docs/memory/the-denominator-decides-what-can-be-lost.md#a-census-of-requests-beats-a-list-of-features`).
        if (filter.Equals("materials", StringComparison.OrdinalIgnoreCase))
        {
            string[] keys =
            [
                "$dualsequence", "$additive2ndtexture", "$texture2", "$sequence_blend_mode",
                "$extractgreenalpha", "$maxlumframeblend1", "$maxlumframeblend2", "$ramptexture",
                "$additive", "$addoverblend", "$addself", "$blendframes", "$overbrightfactor",
                "$orientation", "$depthblend", "$nocull",
            ];

            Dictionary<string, int> declared = new(StringComparer.OrdinalIgnoreCase);

            foreach (string key in keys)
            {
                declared[key] = 0;
            }

            int cards = 0;
            int materials = 0;

            foreach (string archive in archives)
            {
                VpkArchive open = VpkArchive.Open(archive);

                foreach (string path in open.Paths)
                {
                    if (!path.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) ||
                        open.ReadFile(path) is not { Length: > 0 } raw)
                    {
                        continue;
                    }

                    materials++;

                    VmtMaterial material = VmtMaterial.Parse(raw);

                    if (!material.Shader.Contains("SpriteCard", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    cards++;

                    foreach (string key in keys.Where(one => material.Value(one) is { Length: > 0 }))
                    {
                        declared[key]++;
                    }
                }
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {cards} SpriteCard materials of {materials} shipped"));

            foreach (string key in keys)
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"    {key,-22} {declared[key],5}"));
            }

            return;
        }

        // **The simulator run on Valve's OWN definition, end to end.** The synthetic tests prove
        // each operator does what its parameters say; this proves the layers join — a real `.pcf`
        // through `DmxFile`, `ParticleSystems`, a `ParticleStore` and the operators, with the
        // numbers coming from the file rather than from a fixture
        // (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
        if (filter.Equals("simulate", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string archive in archives)
            {
                VpkArchive open = VpkArchive.Open(archive);

                if (open.ReadFile("particles/rockettrail.pcf") is not { } raw)
                {
                    continue;
                }

                IReadOnlyDictionary<string, ParticleSystem> systems = ParticleSystems.Read(raw);

                if (!systems.TryGetValue("rockettrail_!", out ParticleSystem? trail) &&
                    !systems.TryGetValue("rockettrail", out trail))
                {
                    output.WriteLine("  no rockettrail system in the file.");
                    return;
                }

                IReadOnlyDictionary<string, IParticleOperator> known = ParticleOperators.All();

                int applied = 0;
                int unknown = 0;

                foreach (string named in trail.Operators.Select(one => one.Function))
                {
                    if (known.ContainsKey(named))
                    {
                        applied++;
                    }
                    else
                    {
                        unknown++;
                        output.WriteLine($"    NOT IMPLEMENTED: '{named}'");
                    }
                }

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  '{trail.Name}': {applied} of {trail.Operators.Count} operators implemented, " +
                    $"{unknown} not"));

                // **The real runtime**, emitting at the system's own rate rather than one a step:
                // emit, operate, reap, with the emitter moving as a rocket would.
                // **With the whole file, so children resolve.** Passing the trail alone is the
                // control: it gives a rocket smoke and no glow, and the counts below say which.
                ParticleEffect effect = new(trail, systems);
                ParticleStore store = effect.Particles;
                const float step = 1f / 66f;

                for (int tick = 0; tick < 20; tick++)
                {
                    // Flying down +X with the world axes as its own, so a local-frame speed of
                    // (0 0 -10) reads as straight down and is recognisable in the output.
                    effect.Step(
                        new ParticleControlPoint(
                            new Vector3(tick * 4f, 0f, 0f),
                            Vector3.UnitX,
                            Vector3.UnitY,
                            Vector3.UnitZ),
                        step);
                }

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  after 20 steps: {store.Count} alive, " +
                    $"first alpha {(store.Count > 0 ? store.AlphaOf(0) : 0f):0.###}, " +
                    $"first radius {(store.Count > 0 ? store.RadiusOf(0) : 0f):0.###}"));

                // **The two initializers that have no other witness.** A sphere spawn shows as
                // spread ACROSS the flight axis — the emitter walks down +X, so any Y or Z extent
                // came from the sphere and from the local-frame speed, and zero would mean the
                // initializer never ran. Rotation shows as a spread of angles; every particle at
                // the same angle is a trail drawn as a grid.
                float acrossLeast = float.MaxValue;
                float acrossMost = float.MinValue;
                float turnLeast = float.MaxValue;
                float turnMost = float.MinValue;

                for (int one = 0; one < store.Count; one++)
                {
                    acrossLeast = Math.Min(acrossLeast, store.PositionOf(one).Z);
                    acrossMost = Math.Max(acrossMost, store.PositionOf(one).Z);
                    turnLeast = Math.Min(turnLeast, store.RotationOf(one));
                    turnMost = Math.Max(turnMost, store.RotationOf(one));
                }

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  spread across the flight axis: {acrossMost - acrossLeast:0.###} units; " +
                    $"rotation {float.RadiansToDegrees(turnLeast):0.#} to " +
                    $"{float.RadiansToDegrees(turnMost):0.#} degrees"));

                // **Each child by name, with its own material and its own particle count.** A
                // child that resolved but never emitted looks identical to one that was never
                // resolved, from the parent's side — so both numbers are printed.
                foreach (ParticleEffect child in effect.Children)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"    child '{child.System.Name}': {child.Particles.Count} alive, " +
                        $"material '{ParticleEffects.MaterialOf(child.System)}'"));
                }

                if (effect.Children.Count == 0)
                {
                    output.WriteLine("    no children resolved");
                }

                List<DetailSpriteVertex> corners = [];

                // **The real sheet and the renderer's real parameters**, so this reports what the
                // viewer would draw rather than what a default would. A `0..1` span here means the
                // sheet did not reach the builder, whatever the reader said in isolation — and that
                // is exactly what it reported the first time it ran, because the search below was
                // `open` alone. The `.pcf` is in `tf2_misc_dir.vpk` and the texture is in
                // `tf2_textures_dir.vpk`, so a one-archive search finds the definition and none of
                // its material (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control`).
                IReadOnlyList<SheetSequence> sheet = [];

                foreach (string other in archives)
                {
                    if (VpkArchive.Open(other).ReadFile("materials/effects/smoke/smokelit.vtf")
                        is { Length: > 96 } texture)
                    {
                        sheet = VtfSheet.Read(texture);
                        break;
                    }
                }

                ParticleFunction? draws = trail.Renderers.FirstOrDefault(one =>
                    string.Equals(one.Function, "render_animated_sprites", StringComparison.Ordinal));

                ParticleSprites.Build(
                    store,
                    Vector3.UnitX,
                    Vector3.UnitZ,
                    corners,
                    sheet,
                    (float)(draws?.Number("animation rate", 0.1d) ?? 0.1d),
                    (draws?.Number("use animation rate as FPS", 0d) ?? 0d) != 0d,
                    (draws?.Number("animation_fit_lifetime", 0d) ?? 0d) != 0d);

                // **The span of ONE QUAD, not of the whole batch, and that distinction is the
                // control.** Across 45 particles sitting on different frames the batch covers the
                // full width either way, so a batch-wide 0..1 proves nothing. A single quad must
                // cover ONE TILE — a quarter of the width — and a builder that ignored the sheet
                // would put 1.0 here while the batch figure looked identical.
                float widest = 0f;
                float mostBlend = 0f;
                float apart = 0f;

                for (int at = 0; at + ParticleSprites.CornersPerParticle <= corners.Count;
                     at += ParticleSprites.CornersPerParticle)
                {
                    float least = float.MaxValue;
                    float most = float.MinValue;

                    for (int corner = 0; corner < ParticleSprites.CornersPerParticle; corner++)
                    {
                        DetailSpriteVertex one = corners[at + corner];

                        least = Math.Min(least, one.U);
                        most = Math.Max(most, one.U);
                        mostBlend = Math.Max(mostBlend, one.Blend);

                        // How far the frame being mixed TOWARD sits from the one showing. Zero on
                        // every particle would mean both coordinate sets name the same frame, which
                        // is a crossfade that fades to itself.
                        apart = Math.Max(apart, Math.Abs(one.NextU - one.U));
                    }

                    widest = Math.Max(widest, most - least);
                }

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  ParticleSprites: {corners.Count} corners for {store.Count} particles " +
                    $"({ParticleSprites.CornersPerParticle} each), {sheet.Count} sequences, " +
                    $"widest single quad {widest:0.####} of u, frames up to {apart:0.###} apart, " +
                    $"largest blend {mostBlend:0.###}"));

                return;
            }

            output.WriteLine("  particles/rockettrail.pcf not found.");
            return;
        }

        // **The bytes themselves, because the SDK ships dmxloader's HEADERS and not its
        // implementation.** `dmattributetypes.h` gives the attribute type enum — the schema — and
        // `src/dmxloader/*.cpp` is absent, so the binary LAYOUT has to come from a file. The header
        // line is plain text and everything after it is the string table.
        if (filter.Equals("dump", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string archive in archives)
            {
                VpkArchive open = VpkArchive.Open(archive);

                if (open.ReadFile("particles/rockettrail.pcf") is not { Length: > 512 } raw)
                {
                    continue;
                }

                int start = Array.IndexOf(raw, (byte)0) + 1;

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  rockettrail.pcf: {raw.Length} bytes, header ends at {start}"));

                // **Walk the string table so the ELEMENT layout can be seen.** `binary 2` writes a
                // uint16 count and then that many null-terminated strings; everything after them is
                // the element section, and its shape is what a reader has to get right.
                int count = BitConverter.ToUInt16(raw, start);
                int after = start + 2;

                for (int index = 0; index < count && after < raw.Length; index++)
                {
                    after = Array.IndexOf(raw, (byte)0, after) + 1;
                }

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    string table: {count} strings, ends at {after}; " +
                    $"next int32 = {BitConverter.ToInt32(raw, after)} (element count)"));

                // **The reader against the real file, which is the only thing that can say the
                // layout above was read correctly.** A synthetic fixture proves the reader agrees
                // with the test that wrote it; this proves it agrees with Valve.
                IReadOnlyList<DmxElement> parsed = DmxFile.Read(raw);

                output.WriteLine($"    DmxFile.Read: {DmxFile.Census(parsed)}");

                // **The schema layer against the same file**, which is what a simulator consumes.
                IReadOnlyDictionary<string, ParticleSystem> systems = ParticleSystems.Read(raw);

                output.WriteLine($"    ParticleSystems.Read: {systems.Count} systems");

                foreach (ParticleSystem system in systems.Values.Take(2))
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"      '{system.Name}': {system.Emitters.Count} emitters, " +
                        $"{system.Initializers.Count} initializers, " +
                        $"{system.Operators.Count} operators, " +
                        $"{system.Renderers.Count} renderers, " +
                        $"{system.Children.Count} children"));

                    foreach (ParticleFunction one in system.Operators.Take(3))
                    {
                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"        operator '{one.Function}' " +
                            $"gravity {one.Vector("gravity", default).Z:0.##} " +
                            $"drag {one.Number("drag", -1d):0.##}"));
                    }
                }

                foreach (DmxElement element in parsed
                    .Where(one => one.Type == "DmeParticleSystemDefinition")
                    .Take(3))
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"      '{element.Name}': {element.Attributes.Count} attributes"));

                    foreach ((string name, DmxValue value) in element.Attributes
                        .Where(one => one.Value.Type is DmxAttributeType.Text
                            or DmxAttributeType.Real or DmxAttributeType.Whole))
                    {
                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"        {name} ({value.Type}) = " +
                            $"{value.Text ?? value.Number.ToString("0.##", CultureInfo.InvariantCulture)}"));
                    }
                }

                for (int row = 0; row < 6; row++)
                {
                    int at = after + 4 + (row * 16);

                    if (at + 16 > raw.Length)
                    {
                        break;
                    }

                    string hex = string.Join(
                        ' ', raw.Skip(at).Take(16).Select(one => one.ToString("x2", CultureInfo.InvariantCulture)));

                    string text = string.Concat(raw.Skip(at).Take(16)
                        .Select(one => one is >= 0x20 and < 0x7F ? (char)one : '.'));

                    output.WriteLine($"    {at,6}  {hex}  {text}");
                }

                return;
            }

            output.WriteLine("  particles/rockettrail.pcf not found in any archive.");
            return;
        }

        // **Which file declares a named system**, since `CreateTrails` asks by name and the name is
        // all the engine carries. The names are stored as plain strings in the file, so a byte
        // search answers without a DMX reader — enough to say where to look, not what it means.
        byte[] wanted = Encoding.ASCII.GetBytes(filter);
        int declaring = 0;

        foreach (string archive in archives)
        {
            VpkArchive open = VpkArchive.Open(archive);

            foreach ((string _, string path, long _) in found.Where(
                one => one.Archive == Path.GetFileName(archive)))
            {
                if (open.ReadFile(path) is not { } content ||
                    content.AsSpan().IndexOf(wanted) < 0)
                {
                    continue;
                }

                declaring++;
                output.WriteLine($"    '{filter}' appears in {path}");
            }
        }

        output.WriteLine($"  '{filter}' named by {declaring} of {found.Count} files");
    }
}
