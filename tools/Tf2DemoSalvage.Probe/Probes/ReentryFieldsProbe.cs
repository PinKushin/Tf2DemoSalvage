using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What an <c>Enter</c> leaves unstated: per field, how many same-serial re-entries carry it in neither their
/// baseline nor their wire (B880 review 7, B895).
/// </summary>
/// <remarks>
/// **The question the engine read leaves to the data.** `CL_CopyNewEntity` (engine.dll x64 PE stamp `0x6AC41507`,
/// `FUN_180088f40`) keeps a same-serial object and `RecvTable_Decode` (`FUN_18018b740`) writes only the property
/// indices its buffer names, so a field the chosen baseline and the wire both omit keeps the client's held value.
/// Whether that ever happens is a property of the recordings: how complete the server's baselines are. This counts it,
/// on the production decoder's own merge (`EntityDecoder.EffectiveProperties`, what `EntityStateTable` applies).
///
/// **Kinds, as `EntityStateTable` splits them**: a new object (a new slot or serial — zeroed, so an omitted field is
/// the default either way), a same-serial `Enter` in a delta packet (the re-entry this is about), and a same-serial
/// `Enter` in a full packet (B877's restatement, which the engine recreates). Per kind: how many entered with no
/// baseline at all (the merge returned the wire alone), and how many left at least one flattened property unstated.
///
/// **Its control is the class baselines' own completeness**, printed first: how many of each decoded class
/// baseline's flattened properties it states. A field named on the command line is also traced per re-entry for
/// one entity, so the B245 bonesaw case can be read directly.
///
/// <code>
///   reentry-fields z1800
///   reentry-fields tf2-2026-pub-pov-clean.dem 1138 m_iState
/// </code>
/// </remarks>
public sealed class ReentryFieldsProbe : IProbe
{
    /// <summary>The fields B880 review 7 asks about, counted on every run.</summary>
    private static readonly string[] Named =
        ["m_nNewSequenceParity", "m_nSequence", "m_iState", "m_ubInterpolationFrame", "m_flCycle"];

    /// <summary>The cycle's networked name (`DT_ServerAnimationData`).</summary>
    private const string CycleName = "m_flCycle";

    /// <inheritdoc/>
    public string Name => "reentry-fields";

    /// <inheritdoc/>
    public string Summary =>
        "per field, how many same-serial re-entries state it in neither baseline nor wire: "
        + "reentry-fields <demo> [entity field]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            output.WriteLine("reentry-fields <demo> [entity field]");
            return;
        }

        if (DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine($"No demo named '{arguments[0]}'.");
            return;
        }

        int traced = arguments.Count > 2 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : -1;
        string tracedField = arguments.Count > 2 ? arguments[2] : string.Empty;

        byte[] bytes = File.ReadAllBytes(path);
        ushort protocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes))];
        DemoSchema schema = SendTableParser.Parse(
            commands.First(command => command.Type == DemoCommandType.DataTables).Payload.Span, protocol);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        NetDecodeState state = new() { NetworkProtocol = protocol };

        Dictionary<int, int> serials = [];
        Dictionary<string, (int Enters, int NoBaseline, int Incomplete)> kinds = [];
        Dictionary<string, (int Declared, int Omitted, int OmittedByABaseline)> named = [];
        Dictionary<string, int> omittedByField = new(StringComparer.Ordinal);
        List<(int Entity, int Tick)> cycleKept = [];

        foreach (DemoCommand command in commands.Where(
            command => command.Type is DemoCommandType.Packet or DemoCommandType.Signon))
        {
            foreach (INetMessage message in NetMessageReader.Read(command.Payload.Span, state).Messages)
            {
                switch (message)
                {
                    case CreateStringTableMessage { Name: BaselineBuilder.TableName } create:
                        BaselineBuilder.Replace(create.Entries, decoder);
                        break;

                    case UpdateStringTableMessage update
                        when state.StringTableName(update.TableId) == BaselineBuilder.TableName:
                        BaselineBuilder.Apply(update.Entries, decoder);
                        break;

                    case PacketEntitiesMessage snapshot when snapshot.LengthBits > 0:
                        foreach (DecodedEntity entity in decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits))
                        {
                            if (entity.UpdateType == EntityUpdateType.Delete)
                            {
                                serials.Remove(entity.EntityIndex);
                                continue;
                            }

                            if (entity.UpdateType != EntityUpdateType.Enter)
                            {
                                serials.TryAdd(entity.EntityIndex, -1);
                                continue;
                            }

                            bool same = serials.TryGetValue(entity.EntityIndex, out int serial)
                                && serial == entity.SerialNumber;
                            serials[entity.EntityIndex] = entity.SerialNumber;
                            string kind = "new";

                            if (same)
                            {
                                kind = snapshot.IsDelta ? "re-entry" : "full restatement";
                            }

                            IReadOnlyList<DecodedProperty> merged = decoder.EffectiveProperties(entity);
                            IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(entity.ClassId);
                            HashSet<int> stated = [.. merged.Select(property => property.Index)];
                            bool noBaseline = ReferenceEquals(merged, entity.Properties);
                            bool held = decoder.HoldsTheBaselineOf(entity);
                            bool incomplete = stated.Count < flat.Count;

                            (int enters, int none, int partial) = kinds.GetValueOrDefault(kind);
                            kinds[kind] = (enters + 1, none + (noBaseline ? 1 : 0), partial + (incomplete ? 1 : 0));

                            if (kind != "re-entry")
                            {
                                continue;
                            }

                            for (int index = 0; index < flat.Count; index++)
                            {
                                string field = flat[index].Property.Name;
                                bool omitted = !stated.Contains(index);

                                if (omitted)
                                {
                                    omittedByField[field] = omittedByField.GetValueOrDefault(field) + 1;

                                    if (field == CycleName && held)
                                    {
                                        cycleKept.Add((entity.EntityIndex, command.Tick));
                                    }
                                }

                                if (Named.Contains(field, StringComparer.Ordinal))
                                {
                                    (int declared, int missing, int missingByABaseline) = named.GetValueOrDefault(field);
                                    named[field] = (
                                        declared + 1,
                                        missing + (omitted ? 1 : 0),
                                        missingByABaseline + (omitted && held ? 1 : 0));
                                }

                                if (entity.EntityIndex == traced && field == tracedField)
                                {
                                    string source = omitted ? "NEITHER (held)" : "baseline";

                                    if (entity.Properties.Any(property => property.Index == index))
                                    {
                                        source = "wire";
                                    }

                                    string value = omitted
                                        ? "-"
                                        : merged.First(property => property.Index == index).Value.ToString();
                                    output.WriteLine(
                                        $"  tick {command.Tick}: entity {traced} re-enters, {field} from {source} = {value}"
                                        + (noBaseline ? " (no baseline at all)" : string.Empty));
                                }
                            }
                        }

                        break;
                }
            }
        }

        output.WriteLine(Path.GetFileName(path));

        int baselines = 0;
        int complete = 0;

        foreach (int classId in schema.ServerClasses.Select(entry => entry.Id))
        {
            if (decoder.Baseline(classId) is not { } baseline)
            {
                continue;
            }

            baselines++;
            complete += baseline.Select(property => property.Index).Distinct().Count()
                == decoder.FlattenedFor(classId).Count ? 1 : 0;
        }

        output.WriteLine($"CONTROL class baselines at the end: {baselines}, stating every flattened property: {complete}");

        foreach ((string kind, (int enters, int none, int partial)) in kinds.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"ENTER {kind}: {enters}, with no baseline {none}, leaving a field unstated {partial}");
        }

        foreach (string field in Named)
        {
            (int declared, int missing, int missingByABaseline) = named.GetValueOrDefault(field);
            output.WriteLine(
                $"FIELD {field}: declared on {declared} re-entries, stated by neither on {missing}, "
                + $"{missingByABaseline} of them from a buffer this reader holds (kept)");
        }

        foreach ((string field, int count) in omittedByField.OrderByDescending(pair => pair.Value).Take(10))
        {
            output.WriteLine($"TOP {field}: {count} re-entries state it by neither");
        }

        // **What the kept cycle reaches**: the production timeline's pose at each re-entry whose held buffer omitted
        // `m_flCycle`. `RecordProp` writes `state.Cycle() ?? 0` into the pose, so a forgetting reader drew 0 there; a
        // nonzero pose cycle is a re-entry the keep rule draws differently, and a client-side-animated track starts its
        // own advance from it (`ScenePropTrack.At` takes the keyframe's cycle for such a track).
        DemoTimeline timeline = DemoTimeline.Build(bytes);
        int posed = 0;
        int nonzero = 0;
        int clientSide = 0;

        foreach ((int entity, int tick) in cycleKept)
        {
            if (timeline.TrackFor(entity, tick) is not { } track || track.Held(tick) is not { } pose)
            {
                continue;
            }

            posed++;
            nonzero += pose.Cycle != 0f ? 1 : 0;
            clientSide += track.ClientSideAnimated ? 1 : 0;
        }

        output.WriteLine(
            $"DRAWN re-entries keeping m_flCycle: {cycleKept.Count}, with a track pose {posed}, its cycle nonzero {nonzero}, "
            + $"client-side animated {clientSide}");
    }
}
