using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// The PCF schema on top of the DMX container (B373).
/// </summary>
/// <remarks>
/// **Synthetic (D38)**, so the expected values are the ones these tests wrote. The SHAPE they
/// encode is measured from `particles/rockettrail.pcf`: a `DmeParticleSystemDefinition` holds
/// `emitters`, `initializers`, `operators` and `renderers` as element arrays of
/// `DmeParticleOperator`, each naming its class in `functionName`.
/// </remarks>
[TestFixture]
public sealed class ParticleSystemsConformanceTests
{
    [Test]
    public void Read_ADefinition_SortsItsFunctionsIntoTheArrayThatNamedThem()
    {
        // The same element TYPE appears in all four arrays — a renderer and an operator are both
        // `DmeParticleOperator` — so which list a function belongs to is decided ONLY by which
        // array pointed at it. A reader keying on the type instead would put all four in one bag.
        byte[] file = Fixture();

        IReadOnlyDictionary<string, ParticleSystem> systems = ParticleSystems.Read(file);

        systems.Keys.ShouldBe(["rockettrail", "rockettrail_fire"]);

        ParticleSystem trail = systems["rockettrail"];

        trail.Emitters.Count.ShouldBe(1);
        trail.Emitters[0].Function.ShouldBe("emit_continuously");

        trail.Operators.Count.ShouldBe(1);
        trail.Operators[0].Function.ShouldBe("Movement Basic");

        trail.Renderers.Count.ShouldBe(1);
        trail.Renderers[0].Function.ShouldBe("render_animated_sprites");
    }

    [Test]
    public void Number_AnAbsentParameter_IsTheCallersDefaultAndNeverZero()
    {
        // **The trap this whole accessor exists for.** A `.pcf` omits any parameter left at its
        // default, so reading absence as zero silently rewrites the effect — a `Movement Basic`
        // with no `drag` does not mean drag zero unless zero happens to BE the engine's default.
        // Measured on the real file: `Movement Basic` declares `drag` and `Alpha Fade and Decay`
        // does not, which is exactly this distinction.
        ParticleSystem trail = ParticleSystems.Read(Fixture())["rockettrail"];

        ParticleFunction movement = trail.Operators[0];

        // Declared as 0.25 by the fixture, so it comes back as 0.25 rather than the default.
        movement.Number("drag", 99d).ShouldBe(0.25d, 0.0001d);

        // Not declared at all, so the caller's default survives - and the control is that the
        // default is not zero, which a "return 0 when absent" reader would pass by accident.
        movement.Number("bounce", 7d).ShouldBe(7d);
    }

    [Test]
    public void Spawn_ADefinitionDeclaringARadius_SeedsTheParticleWithIt()
    {
        // **A system's own attributes are the spawn defaults, and ignoring them is a divergence.**
        // `rockettrail` declares `radius 10`; a store defaulting to 1 draws particles a tenth of
        // the size, and no operator corrects it because `Radius Scale` scales what it was given.
        // Measured end to end on the shipped file: the radius went from 1.178 to 11.78 when this
        // was honoured.
        ParticleSystem system = new(
            "trail", [], [], [], [], [],
            new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["radius"] = new DmxValue(DmxAttributeType.Real, 10d),
            });

        ParticleStore store = new();

        int index = ParticleSystems.Spawn(
            system, store, ParticleControlPoint.Unoriented(Vector3.Zero), lives: 1f, seconds: 1f / 66f);

        index.ShouldBe(0);
        store.RadiusOf(0).ShouldBe(10f);
    }

    [Test]
    public void Spawn_AtMaxParticles_RefusesRatherThanGrowing()
    {
        // **`max_particles` is a refusal, not a hint** - the engine sizes its collection from it, so
        // a system at its cap emits nothing. Silently adding would make a trail denser than the
        // effect asks for, which reads as an art choice rather than a bug.
        ParticleSystem system = new(
            "trail", [], [], [], [], [],
            new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["max_particles"] = new DmxValue(DmxAttributeType.Whole, 2d),
            });

        ParticleStore store = new();

        Spawn(system, store).ShouldBe(0);
        Spawn(system, store).ShouldBe(1);

        // The third is refused, and the store is unchanged by the refusal.
        Spawn(system, store).ShouldBe(-1);
        store.Count.ShouldBe(2);
    }

    /// <remarks>
    /// `max_particles` is unpacked at definition +0x238 with the default string `"1000"` (the unpack table at
    /// `0x9e00` in `particles.obj`), and `CParticleCollection::InitStorage` sets `m_nMaxAllowedParticles` (+0x64) to
    /// `min( m_nMaxParticles, 5000 )` — `MAX_PARTICLES_IN_A_SYSTEM`, `particles.h:134`.
    /// </remarks>
    [TestCase(null, 1000)]
    [TestCase(9000d, 5000)]
    [TestCase(5000d, 5000)]
    [TestCase(3d, 3)]
    public void Spawn_UntilRefused_StopsAtTheEngineCollectionSize(double? declared, int expected)
    {
        Dictionary<string, DmxValue> parameters = new(StringComparer.Ordinal);

        if (declared is { } cap)
        {
            parameters["max_particles"] = new DmxValue(DmxAttributeType.Whole, cap);
        }

        ParticleSystem system = new("trail", [], [], [], [], [], parameters);
        ParticleStore store = new();

        int made = 0;

        while (Spawn(system, store) >= 0 && made <= 6000)
        {
            made++;
        }

        made.ShouldBe(expected);
    }

    /// <summary>
    /// A child is the system its `child` points at, by that one's own name: `CParticleSystemDefinition::ParseChildren` (`particles.obj`) takes
    /// `child`, and reads the entry's name nowhere (B1205). The entry here is called `rockettrail_burst`, as a copied effect's keeps the name it was
    /// copied with.
    /// </summary>
    [Test]
    public void Read_AChild_IsTheSystemItPointsAt() =>
        ParticleSystems.Read(Fixture())["rockettrail"].Children[0].Name.ShouldBe("rockettrail_fire");

    /// <summary>`ParseChildren` hands each child to `AddParticleSystem`, so one the root does not list is declared all the same.</summary>
    [Test]
    public void Read_AChildTheRootDoesNotList_IsDeclared() =>
        ParticleSystems.Read(Fixture())["rockettrail_fire"].Name.ShouldBe("rockettrail_fire");

    /// <summary>A `child` that is null, is no definition, or is absent makes no child (`ParseChildren`); two shipped ones are null.</summary>
    [TestCase(-1)]
    [TestCase(1)]
    [TestCase(99)]
    [TestCase(null)]
    public void Read_AChildThatPointsAtNoSystem_IsLeftOut(int? child) =>
        ParticleSystems.Read(Fixture(child))["rockettrail"].Children.ShouldBeEmpty();

    /// <summary>
    /// `preventNameBasedLookup`: the definition goes into the list by id and not into the names (`AddParticleSystem`), and a child that points at it
    /// finds it there. One shipped definition is so.
    /// </summary>
    [Test]
    public void Read_AChildLookedUpById_IsFoundAndHasNoName()
    {
        IReadOnlyDictionary<string, ParticleSystem> systems = ParticleSystems.Read(Fixture(byId: true));

        systems.ContainsKey("rockettrail_fire").ShouldBeFalse();
        systems[systems["rockettrail"].Children[0].Name].Name.ShouldBe("rockettrail_fire");
    }

    /// <summary>Two that are each other's child end: the engine's own would not.</summary>
    [Test]
    public void Read_ASystemThatIsItsOwnChild_Ends() =>
        ParticleSystems.Read(Fixture(child: 0))["rockettrail"].Children[0].Name.ShouldBe("rockettrail");

    [Test]
    public void Read_AChildsDelay_IsKept()
    {
        // `ParticleChildrenInfo_t::m_flDelay`, unpacked from the child element's `delay` (`particles.h:2126`, B564).
        ParticleSystems.Read(Fixture())["rockettrail"].Children.ShouldBe([new ParticleChild("rockettrail_fire", 0.5f)]);
    }

    /// <summary>
    /// One definition with an emitter, an operator, a renderer and a child.
    /// </summary>
    /// <remarks>
    /// Element order matters, because an element array holds INDICES: 0 is the definition, 1-3 the
    /// functions, 4 the child, 5 the system the child is.
    /// </remarks>
    /// <param name="child">The element the child points at, or null for a child without the attribute.</param>
    /// <param name="byId">Whether the child's system sets `preventNameBasedLookup`.</param>
    private static byte[] Fixture(int? child = 5, bool byId = false)
    {
        const int Child = 10, ById = 11;
        string[] strings =
        [
            "DmeParticleSystemDefinition",  // 0
            "DmeParticleOperator",          // 1
            "DmeParticleChild",             // 2
            "emitters",                     // 3
            "operators",                    // 4
            "renderers",                    // 5
            "children",                     // 6
            "functionName",                 // 7
            "drag",                         // 8
            "delay",                        // 9
            "child",                        // 10
            "preventNameBasedLookup",       // 11
        ];

        (int Type, string Name, (int Named, byte Kind, byte[] Payload)[] Attributes)[] elements =
        [
            (0, "rockettrail",
            [
                (3, Array(DmxAttributeType.Element), Indices(1)),
                (4, Array(DmxAttributeType.Element), Indices(2)),
                (5, Array(DmxAttributeType.Element), Indices(3)),
                (6, Array(DmxAttributeType.Element), Indices(4)),
            ]),
            (1, "emit", [(7, (byte)DmxAttributeType.Text, Text("emit_continuously"))]),
            (1, "move",
            [
                (7, (byte)DmxAttributeType.Text, Text("Movement Basic")),
                (8, (byte)DmxAttributeType.Real, BitConverter.GetBytes(0.25f)),
            ]),
            (1, "draw", [(7, (byte)DmxAttributeType.Text, Text("render_animated_sprites"))]),
            (2, "rockettrail_burst",
            [
                (9, (byte)DmxAttributeType.Real, BitConverter.GetBytes(0.5f)),
                .. child is { } at ? new[] { (Child, (byte)DmxAttributeType.Element, BitConverter.GetBytes(at)) } : [],
            ]),
            (0, "rockettrail_fire", byId ? [(ById, (byte)DmxAttributeType.Boolean, [1])] : []),
        ];

        return Build(strings, elements);
    }

    /// <summary>An array attribute's type: its element type plus <c>AT_FIRST_ARRAY_TYPE</c>.</summary>
    private static byte Array(DmxAttributeType of) => (byte)((int)of + 14);

    /// <summary>An element-array payload: a count then that many indices.</summary>
    private static byte[] Indices(params int[] references)
    {
        List<byte> payload = [.. BitConverter.GetBytes(references.Length)];

        foreach (int one in references)
        {
            payload.AddRange(BitConverter.GetBytes(one));
        }

        return [.. payload];
    }

    /// <summary>A string payload: null-terminated, inline.</summary>
    private static byte[] Text(string value) => [.. Encoding.UTF8.GetBytes(value), 0];

    /// <summary>Writes the binary DMX layout measured from TF2's own particle files.</summary>
    private static byte[] Build(
        string[] strings,
        (int Type, string Name, (int Named, byte Kind, byte[] Payload)[] Attributes)[] elements)
    {
        List<byte> file =
        [
            .. Encoding.ASCII.GetBytes("<!-- dmx encoding binary 2 format pcf 1 -->\n"), 0,
        ];

        file.AddRange(BitConverter.GetBytes((ushort)strings.Length));

        foreach (string one in strings)
        {
            file.AddRange(Encoding.UTF8.GetBytes(one));
            file.Add(0);
        }

        file.AddRange(BitConverter.GetBytes(elements.Length));

        foreach ((int type, string name, _) in elements)
        {
            file.AddRange(BitConverter.GetBytes((ushort)type));
            file.AddRange(Encoding.UTF8.GetBytes(name));
            file.Add(0);
            file.AddRange(new byte[16]);
        }

        foreach ((_, _, (int Named, byte Kind, byte[] Payload)[] attributes) in elements)
        {
            file.AddRange(BitConverter.GetBytes(attributes.Length));

            foreach ((int named, byte kind, byte[] payload) in attributes)
            {
                file.AddRange(BitConverter.GetBytes((ushort)named));
                file.Add(kind);
                file.AddRange(payload);
            }
        }

        return [.. file];
    }

    /// <summary>A spawn at the origin, for the tests that are about the CAP rather than placement.</summary>
    private static int Spawn(ParticleSystem system, ParticleStore store) =>
        ParticleSystems.Spawn(
            system, store, ParticleControlPoint.Unoriented(Vector3.Zero), lives: 1f, seconds: 1f / 66f);
}
