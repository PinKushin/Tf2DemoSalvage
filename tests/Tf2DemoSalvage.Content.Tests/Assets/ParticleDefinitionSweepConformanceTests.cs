using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>Every shipped particle definition read through the compact parameters, against the DMX reader's own (finding 80).</summary>
/// <remarks>
/// **The oracle is the old form itself**: <see cref="DmxFile.Read"/>'s attribute dictionaries, which the definitions used to
/// carry as they were. Every parameter of every definition and every function, in every file the manifest names, must read
/// back the same value through <see cref="ParticleParameterDictionary"/>, with nothing added and nothing lost.
/// </remarks>
[TestFixture]
public sealed class ParticleDefinitionSweepConformanceTests
{
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void Read_EveryManifestDefinition_ReadsEveryParameterAsTheDmxReaderDid()
    {
        GameArchives archives = GameArchives.Open(GameInstall.Require());
        int definitions = 0;
        int parameters = 0;

        foreach (string path in ParticleManifest.Files(archives.Read))
        {
            if (archives.Read(path) is not { Length: > 0 } file)
            {
                continue;
            }

            IReadOnlyList<DmxElement> elements = DmxFile.Read(file);
            IReadOnlyDictionary<string, ParticleSystem> systems = ParticleSystems.Read(file);

            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            // A repeated name keeps the LATER one (B555), but no shipped file repeats one (ParticleDuplicateNamesDiagnostic),
            // so the first met is the only one; the guard only skips what the dictionary could not hold twice.
            foreach (DmxElement definition in elements.Where(element => element.Type == "DmeParticleSystemDefinition"))
            {
                if (!seen.Add(definition.Name) || !systems.TryGetValue(definition.Name, out ParticleSystem? system))
                {
                    continue;
                }

                definitions++;
                parameters += Same(system.Parameters, definition.Attributes, $"{path}:{definition.Name}");

                foreach ((string array, IReadOnlyList<ParticleFunction> functions) in new[]
                {
                    ("emitters", system.Emitters), ("initializers", system.Initializers), ("operators", system.Operators),
                    ("renderers", system.Renderers), ("constraints", system.Constraints), ("forces", system.Forces),
                })
                {
                    List<DmxElement> declared = definition.Attributes.TryGetValue(array, out DmxValue value) && value.Elements is { } references
                        ? [.. references.Where(at => at >= 0 && at < elements.Count).Select(at => elements[at]).Where(one => one.Type == "DmeParticleOperator")]
                        : [];

                    functions.Count.ShouldBe(declared.Count, $"{path}:{definition.Name} {array}");

                    for (int at = 0; at < functions.Count; at++)
                    {
                        parameters += Same(functions[at].Parameters, declared[at].Attributes, $"{path}:{definition.Name} {array}[{at}]");
                    }
                }
            }
        }

        definitions.ShouldBeGreaterThan(5000, "the control: the manifest declares thousands of systems");
        parameters.ShouldBeGreaterThan(0);
        TestContext.Out.WriteLine($"{definitions} definitions, {parameters} parameters compared");
    }

    /// <summary>The shipped effect that showed B1205: its entry called `taunt_flip_land_stars` is the ring of dust.</summary>
    [Test]
    public void Read_TheTauntsLanding_HasTheRingOfDust()
    {
        IReadOnlyDictionary<string, ParticleSystem> systems =
            ParticleSystems.Read(GameArchives.Open(GameInstall.Require()).Read("particles/taunt_fx.pcf").ShouldNotBeNull());

        systems["taunt_flip_land"].Children.Select(static child => child.Name).ShouldBe(
            ["taunt_flip_land_dust2", "taunt_flip_land_dust", "taunt_flip_land_ring"]);
    }

    /// <remarks>
    /// **A shared definition must not be written by playing it** (finding 80): one copy serves every map, so a write would
    /// leak between them. The store is hashed, every system the rocket reaches is stepped for five seconds, and hashed again.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void Step_EveryDefinitionARocketReaches_LeavesTheStoreUnchanged()
    {
        GameArchives archives = GameArchives.Open(GameInstall.Require());
        Dictionary<string, ParticleSystem> store = new(StringComparer.OrdinalIgnoreCase);

        foreach (string path in ParticleManifest.Files(archives.Read))
        {
            if (archives.Read(path) is { Length: > 0 } file)
            {
                foreach ((string name, ParticleSystem one) in ParticleSystems.Read(file))
                {
                    store.TryAdd(name, one);
                }
            }
        }

        string before = Hash(store);
        ParticleSystem trail = store.First(pair => pair.Key.StartsWith("rockettrail", StringComparison.OrdinalIgnoreCase)).Value;
        ParticleEffect effect = new(trail, store);

        for (int tick = 0; tick < 330; tick++)
        {
            effect.Step(ParticleControlPoint.Unoriented(new Vector3(tick, 0f, 0f)), 1f / 66f);
        }

        effect.Particles.Count.ShouldBeGreaterThan(0, "the control: the trail emitted, so its definitions were read");
        Hash(store).ShouldBe(before);
    }

    /// <remarks>
    /// **Every attribute a function here asks for is one the shipped files state** (B971). Two fades asked for `fade_out_time_max` where
    /// every file says `fade out time max`, and their own tests wrote the name they read. So each function the files use is run
    /// once over parameters that note what is asked of them. *The control* is that the fade is among those asked.
    /// </remarks>
    [Test]
    public void Step_EveryFunctionTheFilesUse_AsksOnlyForAttributesTheyState()
    {
        GameArchives archives = GameArchives.Open(GameInstall.Require());
        Dictionary<string, HashSet<string>> stated = new(StringComparer.Ordinal);
        Dictionary<string, Asked> asked = new(StringComparer.Ordinal);
        List<ParticleSystem> systems = [];

        foreach (string path in ParticleManifest.Files(archives.Read))
        {
            systems.AddRange(archives.Read(path) is { Length: > 0 } file ? ParticleSystems.Read(file).Values : []);
        }

        foreach (ParticleSystem system in systems)
        {
            foreach (ParticleFunction one in system.Emitters.Concat(system.Initializers).Concat(system.Operators).Concat(system.Constraints)
                .Concat(system.Forces))
            {
                if (!stated.TryGetValue(one.Function, out HashSet<string>? names))
                {
                    stated[one.Function] = names = new HashSet<string>(StringComparer.Ordinal);
                }

                names.UnionWith(one.Parameters.Keys);
            }
        }

        ParticleSystem all = new(
            "all",
            Noted(systems.SelectMany(static one => one.Emitters)),
            Noted(systems.SelectMany(static one => one.Initializers)),
            [],
            [],
            [],
            new Dictionary<string, DmxValue>(StringComparer.Ordinal) { ["initial_particles"] = new(DmxAttributeType.Whole, 1d) })
        {
            Constraints = Noted(systems.SelectMany(static one => one.Constraints)),
            Forces = Noted(systems.SelectMany(static one => one.Forces)),
        };

        new ParticleEffect(all).Step(ParticleControlPoint.Unset, 1f / 66f);

        // Each operator alone, since none runs once another has ended the last particle; `Movement Basic` is what runs the constraints.
        foreach (ParticleFunction one in Noted(systems.SelectMany(static one => one.Operators)))
        {
            new ParticleEffect(all with { Emitters = [], Initializers = [], Operators = [one] })
                .Step(ParticleControlPoint.Unset, 1f / 66f);
        }

        asked["Alpha Fade Out Random"].Names.ShouldContain("fade out time max", "the control: the operators ran");
        asked["Constrain distance to control point"].Names.ShouldContain("maximum distance", "the control: the constraints ran");
        asked.SelectMany(static one => one.Value.Names, static (one, name) => (Function: one.Key, Name: name))
            .Where(one => !stated[one.Function].Contains(one.Name))
            .ShouldBeEmpty();

        List<ParticleFunction> Noted(IEnumerable<ParticleFunction> functions)
        {
            List<ParticleFunction> noted = [];

            foreach (string name in functions.Select(static one => one.Function).Distinct(StringComparer.Ordinal))
            {
                Asked parameters = new();
                asked.Add(name, parameters);
                noted.Add(new ParticleFunction(name, name, parameters));
            }

            return noted;
        }
    }

    /// <summary>Parameters that state nothing and note each name asked for.</summary>
    private sealed class Asked : IReadOnlyDictionary<string, DmxValue>
    {
        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

        public int Count => 0;

        public IEnumerable<string> Keys => [];

        public IEnumerable<DmxValue> Values => [];

        public DmxValue this[string key] => throw new KeyNotFoundException(key);

        public bool ContainsKey(string key) => TryGetValue(key, out _);

        public bool TryGetValue(string key, out DmxValue value)
        {
            Names.Add(key);
            value = default;

            return false;
        }

        public IEnumerator<KeyValuePair<string, DmxValue>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, DmxValue>>().GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static int Same(IReadOnlyDictionary<string, DmxValue> compact, IReadOnlyDictionary<string, DmxValue> oracle, string where)
    {
        compact.Count.ShouldBe(oracle.Count, where);

        foreach ((string name, DmxValue value) in oracle)
        {
            compact.TryGetValue(name, out DmxValue found).ShouldBeTrue($"{where} {name}");
            Text(found).ShouldBe(Text(value), $"{where} {name}");
        }

        return oracle.Count;
    }

    private static string Text(DmxValue value) => string.Create(
        CultureInfo.InvariantCulture,
        $"{value.Type}|{value.Number:R}|{value.Text}|{value.Vector}|{string.Join(',', value.Elements ?? [])}");

    private static string Hash(IReadOnlyDictionary<string, ParticleSystem> store)
    {
        StringBuilder all = new();

        foreach ((string name, ParticleSystem system) in store.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            all.Append(name);

            foreach (IReadOnlyDictionary<string, DmxValue> bag in new[] { system.Parameters }
                .Concat(system.Emitters.Concat(system.Initializers).Concat(system.Operators).Concat(system.Renderers).Concat(system.Constraints)
                    .Select(function => function.Parameters)))
            {
                foreach ((string key, DmxValue value) in bag.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    all.Append(key).Append('=').Append(Text(value)).Append(';');
                }
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
    }
}
