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

    /// <summary>The two tick-encoded times, on the tables production reads them from.</summary>
    private static readonly string[] TimeFields = ["m_flSimulationTime", "m_flAnimTime"];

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

        // **The control for "0 without a buffer"** (B880 review 9, Haiku, the cavecrew reviewer): `--skip-block` leaves the
        // `dem_stringtables` block unrouted, which loses every baseline only it carries (B452) — the count must go nonzero,
        // or the instrument cannot see a missing buffer.
        bool skipBlock = arguments.Contains("--skip-block", StringComparer.Ordinal);
        List<string> positional = [.. arguments.Where(argument => argument != "--skip-block")];
        int traced = positional.Count > 2 ? int.Parse(positional[1], CultureInfo.InvariantCulture) : -1;
        string tracedField = positional.Count > 2 ? positional[2] : string.Empty;

        byte[] bytes = File.ReadAllBytes(path);
        ushort protocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes))];
        DemoSchema schema = SendTableParser.Parse(
            commands.First(command => command.Type == DemoCommandType.DataTables).Payload.Span, protocol);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        NetDecodeState state = new() { NetworkProtocol = protocol };

        EntityStateTable table = new(decoder);
        Dictionary<string, (int Enters, int NoBaseline, int Incomplete)> kinds = [];
        Dictionary<string, (int Declared, int Omitted, int OmittedByABaseline)> named = [];
        Dictionary<string, (int Held, int Lacked)> omittedByField = new(StringComparer.Ordinal);
        List<(int Entity, int Tick)> cycleKept = [];
        int releasedByFullPackets = 0;
        Dictionary<string, (int Declaring, int Omitting)> newTimes = new(StringComparer.Ordinal);

        // **The timeline's own route** (B880 review 8): the `dem_stringtables` block too, which this probe skipped until
        // then, and with it every baseline a recording begun mid-match carries only there (B452).
        foreach (DemoCommand command in commands)
        {
            if ((skipBlock && command.Type == DemoCommandType.StringTables) ||
                DemoStringTables.MessagesOf(command, state) is not { } messages)
            {
                continue;
            }

            foreach (INetMessage message in messages)
            {
                if (BaselineBuilder.Route(message, state, decoder))
                {
                    continue;
                }

                switch (message)
                {
                    case NetTickMessage or SetPauseMessage:
                        table.NoteClock(message, command.Type, command.Tick);
                        break;

                    // A delta before the first full snapshot is dropped unread, as the timeline drops it (B880 review 15, item 13).
                    case PacketEntitiesMessage snapshot when snapshot.LengthBits > 0 && !table.Drops(snapshot):
                        IReadOnlyList<DecodedEntity> decoded = decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits);

                        // **Production's table and its releases** (B880 review 10): a full packet's omissions and a refused
                        // `Enter`'s held object come from `EntityStateTable.WithFullPacketReleases`, and "same serial" is
                        // what the table holds — this probe kept its own serial map until then, a second route.
                        int listedDeletes = decoded.Count(entity => entity.UpdateType == EntityUpdateType.Delete);
                        IReadOnlyList<DecodedEntity> applied = table.WithFullPacketReleases(decoded, snapshot.IsDelta);
                        releasedByFullPackets += snapshot.IsDelta ? 0 : applied.Count(entity => entity.UpdateType == EntityUpdateType.Delete) - listedDeletes;

                        foreach (DecodedEntity entity in applied)
                        {
                            bool same = entity.UpdateType == EntityUpdateType.Enter &&
                                table.TryGet(entity.EntityIndex, out EntityState? holding) &&
                                holding.SerialNumber == entity.SerialNumber;

                            // A refused `Enter` is not a re-entry: the engine keeps the held object (B880 review 11, item 7d).
                            if (!table.Apply(entity, inFullPacket: !snapshot.IsDelta) || entity.UpdateType != EntityUpdateType.Enter)
                            {
                                continue;
                            }

                            string kind = "new";

                            if (same)
                            {
                                kind = snapshot.IsDelta ? "re-entry" : "full restatement";
                            }

                            IReadOnlyList<DecodedProperty> merged = decoder.EffectiveProperties(entity);
                            IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(entity.ClassId);
                            HashSet<int> stated = [.. merged.Select(property => property.Index)];

                            // One answer to "is there a buffer", production's (B880 review 9, Haiku): the per-entity slot
                            // the snapshot named for this class, else the class baseline — `EntityDecoder.LacksBuffer`,
                            // which `EntityStateTable.Apply` refuses on as `CL_CopyNewEntity` errors (`FUN_1800696d0`).
                            // An empty baseline is a buffer that states nothing, not an absent one.
                            bool held = !decoder.LacksBuffer(entity);
                            bool noBaseline = !held;
                            bool incomplete = stated.Count < flat.Count;

                            (int enters, int none, int partial) = kinds.GetValueOrDefault(kind);
                            kinds[kind] = (enters + 1, none + (noBaseline ? 1 : 0), partial + (incomplete ? 1 : 0));

                            // **A new object's times** (B880 review 9, Haiku): `operator new` zeroes it
                            // (`c_baseentity.cpp:3835-3842`), so a time its buffers omit is 0 — per field, of the new
                            // objects whose class declares it, how many state it (the control) and how many omit it.
                            if (kind != "re-entry")
                            {
                                foreach (string timeField in TimeFields)
                                {
                                    int at = -1;

                                    for (int index = 0; index < flat.Count && at < 0; index++)
                                    {
                                        at = flat[index].Property.Name == timeField
                                            && flat[index].OwnerTable is "DT_BaseEntity" or "DT_AnimTimeMustBeFirst" ? index : -1;
                                    }

                                    if (at >= 0)
                                    {
                                        (int declaring, int omitting) = newTimes.GetValueOrDefault(timeField);
                                        newTimes[timeField] = (declaring + 1, omitting + (stated.Contains(at) ? 0 : 1));
                                    }
                                }
                            }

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
                                    (int byHeld, int byLacked) = omittedByField.GetValueOrDefault(field);
                                    omittedByField[field] = held ? (byHeld + 1, byLacked) : (byHeld, byLacked + 1);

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

        output.WriteLine(Path.GetFileName(path) + (skipBlock ? " (CONTROL: dem_stringtables block NOT routed)" : string.Empty));
        output.WriteLine($"RELEASED by full packets: {releasedByFullPackets}");

        foreach ((string field, (int declaring, int omitting)) in newTimes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"NEW-OBJECT {field}: declared by {declaring}, stated by {declaring - omitting}, omitted (held 0) by {omitting}");
        }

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

        output.WriteLine(
            $"CONTROL class baselines at the end: {baselines} of {schema.ServerClasses.Count} classes, "
            + $"stating every flattened property: {complete}");

        // **Classes whose baseline must be there if the route is right** (B452: a POV recording's `CTFPlayer` baseline is
        // only in the block; B245's bonesaw is class 190 on `tf2-2026-pub-pov-clean`).
        foreach (ServerClass mustHold in schema.ServerClasses.Where(
            entry => entry.ClassName is "CTFPlayer" or "CTFBonesaw"))
        {
            output.WriteLine(
                $"CONTROL {mustHold.ClassName} (class {mustHold.Id}): baseline "
                + (decoder.Baseline(mustHold.Id) is { } held ? $"held, {held.Count} properties" : "ABSENT"));
        }

        foreach ((string kind, (int enters, int none, int partial)) in kinds.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"ENTER {kind}: {enters}, with no baseline {none}, leaving a field unstated {partial}");
        }

        foreach (string field in Named)
        {
            (int declared, int missing, int missingByABaseline) = named.GetValueOrDefault(field);
            output.WriteLine(
                $"FIELD {field}: declared on {declared} re-entries, stated by neither on {missing}, "
                + $"{missingByABaseline} of them with the class baseline present (kept)");
        }

        foreach ((string field, (int byHeld, int byLacked)) in omittedByField
            .OrderByDescending(pair => pair.Value.Held + pair.Value.Lacked).Take(10))
        {
            output.WriteLine(
                $"TOP {field}: {byHeld + byLacked} re-entries state it by neither, "
                + $"{byHeld} with the class baseline present, {byLacked} without");
        }

        // **What the kept cycle reaches**: the production timeline's pose at each re-entry whose held buffer omitted
        // `m_flCycle`. `RecordProp` writes `state.Cycle() ?? 0` into the pose, so a forgetting reader drew 0 there; a
        // nonzero pose cycle is a re-entry the keep rule draws differently, and a client-side-animated track starts its
        // own advance from it (`ScenePropTrack.At` takes the keyframe's cycle for such a track).
        DemoTimeline timeline = DemoTimeline.Build(bytes);
        int posed = 0;
        int untracked = 0;
        int nonzero = 0;
        int clientSide = 0;

        foreach ((int entity, int tick) in cycleKept)
        {
            if (timeline.TrackFor(entity, tick) is not { } track || track.Held(tick) is not { } pose)
            {
                untracked++;
                continue;
            }

            posed++;
            nonzero += pose.Cycle != 0f ? 1 : 0;
            clientSide += track.ClientSideAnimated ? 1 : 0;
        }

        // **The positive control for "nonzero 0"**: the same read, `Pose.Cycle` of a recorded keyframe, over every track of
        // the recording. A server-animated prop sends its cycle, so an instrument that can see a cycle at all finds nonzero
        // ones here; if this is 0 too, the instrument is blind, not the subject. (A track's later `At` is no control: it
        // does not advance a client-side cycle, which the scene does.)
        int keyframes = 0;
        int keyframesNonzero = 0;

        foreach (ScenePropTrack track in timeline.Props)
        {
            foreach ((_, ScenePose pose) in track.Keyframes)
            {
                keyframes++;
                keyframesNonzero += pose.Cycle != 0f ? 1 : 0;
            }
        }

        output.WriteLine(
            $"DRAWN re-entries keeping m_flCycle: {cycleKept.Count}, with a track pose {posed}, without one {untracked}, "
            + $"its cycle nonzero {nonzero}, client-side animated {clientSide}");
        output.WriteLine($"CONTROL keyframes over every track: {keyframes}, cycle nonzero {keyframesNonzero}");
    }
}
