using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What one shipped particle system declares: each function with its parameters, and its children (B1023).</summary>
/// <remarks>Read by the production <see cref="ParticleSystems.Read"/>, the names as the reader registers them.</remarks>
public sealed class ParticleSystemProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "particle-system";

    /// <inheritdoc/>
    public string Summary => "what particle systems of a .pcf declare, children included: particle-system <file.pcf> <system>... [brief], or <system> run for a second of it, or <part of a name> elements for each definition of it";

    /// <summary>A name's definitions as the file holds them, one name being free to have several (B1098): the element each child points at tells which.</summary>
    private static void ShowElements(TextWriter output, IReadOnlyList<DmxElement> elements, string part)
    {
        const string Definition = "DmeParticleSystemDefinition";
        IReadOnlyList<int> listed = elements[0].Attributes.TryGetValue("particleSystemDefinitions", out DmxValue array) ? array.Elements ?? [] : [];

        output.WriteLine($"{elements.Count(static element => element.Type == Definition)} definitions, {listed.Count} listed by the root");

        for (int index = 0; index < elements.Count; index++)
        {
            DmxElement element = elements[index];
            if (element.Type != Definition || !element.Name.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            IEnumerable<string> children = (element.Attributes.TryGetValue("children", out DmxValue named) ? named.Elements ?? [] : [])
                .Select(child => $"{elements[child].Name}={PointedAt(elements, elements[child])?.Name ?? "external"}");

            output.WriteLine(
                $"#{index} {element.Name} listed at {string.Join(',', listed.Select(static (at, place) => (at, place)).Where(pair => pair.at == index).Select(static pair => pair.place))} "
                + $"by name {!(element.Attributes.TryGetValue("preventNameBasedLookup", out DmxValue prevents) && prevents.Number > 0d)} children {string.Join(' ', children)}");
        }
    }

    /// <summary>The element a child's `child` attribute names by index, or null for one outside the file.</summary>
    private static DmxElement? PointedAt(IReadOnlyList<DmxElement> elements, DmxElement child) =>
        child.Attributes.TryGetValue("child", out DmxValue system) && system.Type == DmxAttributeType.Element && system.Number >= 0d && system.Number < elements.Count
            ? elements[(int)system.Number]
            : null;

    /// <summary>Each child of every shipped file whose own name is not that of the system it points at (B1098).</summary>
    private static void Renamed(TextWriter output, GameContent game)
    {
        int children = 0, external = 0, renamed = 0;
        HashSet<(string File, string System)> parents = [];
        foreach (string path in ParticleManifest.Files(game.Archives.Read))
        {
            IReadOnlyList<DmxElement> elements = game.Archives.Read(path) is { } bytes ? DmxFile.Read(bytes) : [];
            List<DmxElement> definitions = [.. elements.Where(static element => element.Type == "DmeParticleSystemDefinition")];
            int byId = definitions.Count(static element => element.Attributes.TryGetValue("preventNameBasedLookup", out DmxValue prevents) && prevents.Number > 0d);
            int twice = definitions.Count - definitions.DistinctBy(static element => element.Name, StringComparer.OrdinalIgnoreCase).Count();
            if (byId > 0 || twice > 0)
            {
                output.WriteLine($"{path}: {byId} looked up by id, {twice} of a name declared before");
            }

            foreach (DmxElement parent in elements)
            {
                foreach (int child in (parent.Attributes.TryGetValue("children", out DmxValue named) ? named.Elements ?? [] : []).Where(at => at >= 0 && at < elements.Count))
                {
                    children++;
                    if (PointedAt(elements, elements[child]) is not { } system)
                    {
                        external++;
                        output.WriteLine($"{path} {parent.Name}: {elements[child].Name} points at {(elements[child].Attributes.TryGetValue("child", out DmxValue at) ? at.ToString() : "nothing")}");
                    }
                    else if (!string.Equals(system.Name, elements[child].Name, StringComparison.OrdinalIgnoreCase))
                    {
                        renamed++;
                        parents.Add((path, parent.Name));
                        output.WriteLine($"{path} {parent.Name}: {elements[child].Name} is {system.Name}");
                    }
                }
            }
        }

        int unusual = parents.Count(static parent => parent.File.Contains("unusual", StringComparison.OrdinalIgnoreCase) || parent.System.Contains("unusual", StringComparison.OrdinalIgnoreCase));
        output.WriteLine(
            $"{children} children, {external} that point at nothing in their file, {renamed} of another name in {parents.Count} effects, {unusual} of them unusual effects' by file or name");
    }

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments is ["renamed"])
        {
            Renamed(output, ProbeInstall.Game(output));
            return;
        }

        if (ProbeInstall.Folder(output) is null || arguments.Count < 2)
        {
            output.WriteLine(Summary);
            return;
        }

        GameContent game = ProbeInstall.Game(output);
        if (game.Archives.Read("particles/" + arguments[0]) is not { } bytes)
        {
            output.WriteLine($"particles/{arguments[0]}: not found.");
            return;
        }

        if (arguments[^1] == "elements")
        {
            ShowElements(output, DmxFile.Read(bytes), arguments[1]);
            return;
        }

        IReadOnlyDictionary<string, ParticleSystem> systems = ParticleSystems.Read(bytes);
        if (arguments[^1] == "run" && systems.TryGetValue(arguments[1], out ParticleSystem? asked))
        {
            Play(output, new ParticleEffect(asked, systems));
            return;
        }

        bool brief = arguments[^1] == "brief";
        Queue<string> wanted = new(arguments.Skip(1).Take(arguments.Count - (brief ? 2 : 1)));
        HashSet<string> shown = [];

        while (wanted.TryDequeue(out string? name))
        {
            if (!shown.Add(name))
            {
                continue;
            }

            if (!systems.TryGetValue(name, out ParticleSystem? system))
            {
                output.WriteLine($"{name}: not declared here.");
                continue;
            }

            output.WriteLine($"{name}  children: {string.Join(", ", system.Children.Select(static child => child.Name))}");
            Show(output, "system", system.Parameters, brief);
            foreach ((string kind, IReadOnlyList<ParticleFunction> functions) in new[]
                     {
                         ("emitter", system.Emitters), ("initializer", system.Initializers), ("operator", system.Operators),
                         ("force", system.Forces), ("constraint", system.Constraints), ("renderer", system.Renderers),
                     })
            {
                foreach (ParticleFunction function in functions)
                {
                    Show(output, $"{kind} {function.Function}", function.Parameters, brief);
                }
            }

            foreach (ParticleChild child in system.Children)
            {
                wanted.Enqueue(child.Name);
            }
        }
    }

    /// <summary>A second of the effect at the world's origin, a tick a frame: every fourth frame's particles of it and its children.</summary>
    private static void Play(TextWriter output, ParticleEffect effect)
    {
        for (int frame = 1; frame <= 66; frame++)
        {
            effect.Step(ParticleControlPoint.Unset, 0.015f);
            if (frame % 4 == 1)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{frame * 0.015f:F3} s  {Line(effect)}"));
            }
        }

        static string Line(ParticleEffect one) => string.Join("  |  ", new[] { Of(one) }.Concat(one.Children.Select(Line)));

        static string Of(ParticleEffect one) => string.Create(
            CultureInfo.InvariantCulture,
            $"{one.System.Name} {one.Particles.Count}{(one.Particles.Count == 0 ? string.Empty : $": at {one.Particles.PositionOf(0):F1}, radius {one.Particles.RadiusOf(0):F1}, alpha {one.Particles.DrawnAlphaOf(0):F2}")}");
    }

    private static void Show(TextWriter output, string what, IReadOnlyDictionary<string, DmxValue> parameters, bool brief) =>
        output.WriteLine(brief
            ? $"  {what}"
            : $"  {what}: {string.Join("; ", parameters.Where(static one => one.Value.Type != DmxAttributeType.Element).Select(static one => $"{one.Key}={Text(one.Value)}"))}");

    private static string Text(DmxValue value) => value.Type switch
    {
        DmxAttributeType.Real or DmxAttributeType.Whole or DmxAttributeType.Boolean => string.Create(CultureInfo.InvariantCulture, $"{value.Number:0.####}"),
        DmxAttributeType.Vector3 or DmxAttributeType.Vector4 or DmxAttributeType.Colour or DmxAttributeType.Angle =>
            string.Create(CultureInfo.InvariantCulture, $"({value.Vector.X:0.###} {value.Vector.Y:0.###} {value.Vector.Z:0.###} {value.Vector.W:0.###})"),
        _ => value.Text ?? value.Type.ToString(),
    };
}
