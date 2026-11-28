using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// On a real recording, every drawn no-interpolation flag is the one the WIRE implies for the entity's newest update
/// (B880 reviews 3 and 4).
/// </summary>
/// <remarks>
/// **The oracle is the raw update stream, not the timeline** (B880 review 4, the cavecrew reviewer): the test decodes the
/// demo itself and keeps its own last parity per entity from each update's wire properties — never `EntityState`, whose
/// `PreDataUpdate` copy is what is under test. Per data update: a delta that carries `m_ubInterpolationFrame` toggles when
/// it differs from the last known value; a delta that omits it does not (an unchanged field is not sent); a new object's
/// first value is not a toggle (B346); an `Enter` takes its value from the decoder's merge of its baseline and wire
/// (`EffectiveProperties`, what `CL_CopyNewEntity` decodes), and where neither states it a same-serial re-entry keeps the
/// held value (B880 review 6, read: `CL_CopyNewEntity` keeps the object and `RecvTable_Decode` writes only the fields its
/// buffer names — review 5's 0 was wrong). `IsNoInterpolationFrame()` holds from that update until the next
/// (`c_baseentity.h:2164-2167`, `c_baseentity.cpp:2198`), so the timeline's answer at every update — and for a player, at
/// every frame — must equal it. That includes each update after a toggling one: a flag stuck until the next toggle fails
/// there. **A track's update need not record a pose** (`RecordProp`'s early returns): `At` answers there from the newest
/// update, so the comparison holds at those too (B880 review 5).
///
/// **Not an independent check of the baseline rule** (B880 review 6, Fable): the oracle reads the decoder's own
/// `EffectiveProperties` and restates the same first-sighting and kept-on-re-entry rules `EntityState` applies, so a
/// wrong baseline merge or a wrong rule would be wrong on both sides and agree. The rule's evidence is the engine read
/// above and the synthetic `NoInterpolationFrameConformanceTests`; this test checks the `PreDataUpdate` copy at every
/// update, the `Leave` guard, and that the track carries the entity's answer to the drawn pose.
/// </remarks>
public sealed class NoInterpolationFrameCorpusTests
{
    /// <summary>gcor's demo, the one `CLAUDE.md` names for end-to-end validation.</summary>
    private const string Specimen = "z1800";

    /// <summary>The networked parity's name (`baseentity.cpp:273`).</summary>
    private const string ParityName = "m_ubInterpolationFrame";

    /// <summary>
    /// **Every prop track's pose at each update carries the flag the wire implies**, with nonzero denominators.
    /// </summary>
    [Test]
    public void Build_OnARealRecording_FlagsEachTracksUpdateAsTheWireImplies()
    {
        string path = Corpus.Demo(Specimen);
        DemoTimeline timeline = TimelineCache.For(path);
        int compared = 0;
        int flagged = 0;
        Dictionary<UpdateKind, (int Count, int Toggled)> byKind = [];

        foreach ((int entity, List<Update> updates) in Oracle(path).Updates)
        {
            foreach ((int tick, bool expected, UpdateKind kind) in updates)
            {
                if (timeline.TrackFor(entity, tick) is not { } track || track.At(tick) is not { } pose)
                {
                    continue;
                }

                compared++;
                flagged += expected ? 1 : 0;
                (int count, int toggled) = byKind.GetValueOrDefault(kind);
                byKind[kind] = (count + 1, toggled + (expected ? 1 : 0));
                pose.NoInterpolationFrame.ShouldBe(expected, $"entity {entity}'s track at its update at {tick}");
            }
        }

        TestContext.Out.WriteLine(
            $"{Specimen}: {flagged} toggling of {compared} track updates compared; by kind (updates, toggling): " +
            string.Join(", ", byKind.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key} {pair.Value}")));
        compared.ShouldBeGreaterThan(0, "the denominator: track updates compared");
        flagged.ShouldBeGreaterThan(0, "the denominator: toggling track updates");
    }

    /// <summary>
    /// **What the renderer reads, stepped** (B880 review 6): `PropsAt` walked forward a tick at a time over the whole
    /// recording, and every drawn prop's `Pose.NoInterpolationFrame` — what `EntityModels.Autoplay` hands the
    /// transitioner — is the flag of its entity's newest update.
    /// </summary>
    /// <remarks>
    /// **What it holds, and what it does not** (B880 review 7): the stepped sampler's flag agrees with the raw update
    /// stream on a real recording, every drawn frame. It does NOT hold the flag's wake: no drawn prop on `z1800` has a
    /// toggle on a pose-less update, so deleting the wake from `HeldChangesAfter` leaves this green (review 6's sabotage);
    /// the wake is held by the four synthetic cases of
    /// `NoInterpolationFrameConformanceTests.PropsAt_SteppedAcrossAnUpdateThatRecordsNoPose_MatchesColdAndTheNewestUpdatesFlag`.
    /// Its cost in the gate: one straight build and a tick-by-tick walk of the whole recording (16.6 million drawn prop
    /// frames): 2 min 7 s of a 4 min 48 s gcor Corpus run, measured 2026-11-27 with three other `z1800` walks beside it.
    /// </remarks>
    [Test]
    public void PropsAt_SteppedOverARealRecording_DrawsEachPropsNewestUpdatesFlag()
    {
        string path = Corpus.Demo(Specimen);
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        (Dictionary<int, List<Update>> updates, List<int> ticks) = Oracle(path);
        Dictionary<int, int> cursors = [];
        List<SceneProp> props = [];
        int compared = 0;
        int flagged = 0;

        for (int tick = ticks[0]; tick <= ticks[^1]; tick++)
        {
            timeline.PropsAt(tick, props);

            foreach (SceneProp prop in props)
            {
                if (!updates.TryGetValue(prop.EntityIndex, out List<Update>? mine))
                {
                    continue;
                }

                int next = cursors.GetValueOrDefault(prop.EntityIndex);

                while (next < mine.Count && mine[next].Tick <= tick)
                {
                    next++;
                }

                cursors[prop.EntityIndex] = next;

                if (next == 0)
                {
                    continue;
                }

                (int newestTick, bool expected, _) = mine[next - 1];
                compared++;
                flagged += expected ? 1 : 0;
                prop.Pose.NoInterpolationFrame.ShouldBe(
                    expected, $"prop {prop.EntityIndex} drawn at {tick}, newest update at {newestTick}");
            }
        }

        TestContext.Out.WriteLine($"{Specimen}: {flagged} flagged of {compared} drawn prop frames compared, stepped");
        compared.ShouldBeGreaterThan(0, "the denominator: drawn prop frames");
        flagged.ShouldBeGreaterThan(0, "the denominator: flagged drawn prop frames");
    }

    /// <summary>
    /// **Every player frame carries the flag of the player's newest update**, held between updates, with nonzero
    /// denominators.
    /// </summary>
    [Test]
    public void Build_OnARealRecording_FlagsEachPlayerFrameAsItsNewestUpdateImplies()
    {
        string path = Corpus.Demo(Specimen);
        DemoTimeline timeline = TimelineCache.For(path);
        (Dictionary<int, List<Update>> updates, List<int> ticks) = Oracle(path);
        int compared = 0;
        int flagged = 0;
        int toggles = 0;

        // Each player's cursor into its updates: the ticks rise, so the newest at or before one only moves forward.
        Dictionary<int, int> cursors = [];

        foreach (int tick in ticks)
        {
            foreach (ScenePlayer player in timeline.PlayersAt(tick))
            {
                if (!updates.TryGetValue(player.EntityIndex, out List<Update>? mine))
                {
                    continue;
                }

                int next = cursors.GetValueOrDefault(player.EntityIndex);

                while (next < mine.Count && mine[next].Tick <= tick)
                {
                    next++;
                }

                cursors[player.EntityIndex] = next;

                if (next == 0)
                {
                    continue;
                }

                (int newestTick, bool expected, _) = mine[next - 1];
                compared++;
                flagged += expected ? 1 : 0;
                toggles += expected && newestTick == tick ? 1 : 0;
                player.NoInterpolationFrame.ShouldBe(
                    expected, $"player {player.EntityIndex} at {tick}, newest update at {newestTick}");
            }
        }

        TestContext.Out.WriteLine(
            $"{Specimen}: {toggles} toggling player updates, {flagged} flagged of {compared} player frames compared");
        toggles.ShouldBeGreaterThan(0, "the denominator: toggling player updates");
        flagged.ShouldBeGreaterThan(0, "the denominator: flagged player frames");
    }

    /// <summary>One data update of one entity, whether it toggled the parity, and what kind of update it was.</summary>
    private sealed record Update(int Tick, bool Toggled, UpdateKind Kind);

    /// <summary>What an update was, and for a re-entry where its parity came from (B880 review 6's split).</summary>
    private enum UpdateKind
    {
        /// <summary>A delta of an object already held.</summary>
        Delta,

        /// <summary>A new object: a new slot, a new serial, or a delta for a slot never seen.</summary>
        New,

        /// <summary>A same-serial `Enter` in a full packet: a restatement, not a re-entry into the visible set.</summary>
        FullRestatement,

        /// <summary>A same-serial `Enter` in a delta packet whose own wire states the parity.</summary>
        ReEntryWire,

        /// <summary>A re-entry whose wire omits the parity and whose baseline states it.</summary>
        ReEntryBaseline,

        /// <summary>A re-entry neither states it for: the held value is kept.</summary>
        ReEntryHeld,
    }

    /// <summary>Every entity's data updates in order, from the raw stream, and the ticks that carried entities.</summary>
    private static (Dictionary<int, List<Update>> Updates, List<int> Ticks) Oracle(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        ushort protocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes))];
        DemoSchema schema = SendTableParser.Parse(
            commands.First(command => command.Type == DemoCommandType.DataTables).Payload.Span, protocol);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        NetDecodeState state = new() { NetworkProtocol = protocol };

        Dictionary<int, List<Update>> updates = [];
        Dictionary<int, (int Serial, int Parity)> known = [];
        List<int> ticks = [];
        EntityStateTable releases = new(decoder);

        // The timeline's own route (B880 review 8): the `dem_stringtables` block too, where a recording begun mid-match
        // carries baselines it carries nowhere else (B452).
        foreach (DemoCommand command in commands)
        {
            if (DemoStringTables.MessagesOf(command, state) is not { } messages)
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
                    case NetTickMessage netTick:
                        releases.PacketTick = netTick.Tick;
                        break;

                    case PacketEntitiesMessage snapshot when snapshot.LengthBits > 0:
                        ticks.Add(command.Tick);
                        releases.DemoTick = command.Tick;

                        // **A full packet's omissions are destroys, as production applies them** (B880 review 10, Fable):
                        // `EntityStateTable.WithFullPacketReleases` precedes the list with a delete for each, so the next
                        // same-serial `Enter` is `New` here as it is in the timeline, not a `ReEntry`.
                        foreach (DecodedEntity entity in releases.WithFullPacketReleases(
                            decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits), snapshot.IsDelta))
                        {
                            Record(
                                entity, decoder.EffectiveProperties(entity), snapshot.IsDelta, command.Tick, known, updates);
                            releases.Apply(entity, inFullPacket: !snapshot.IsDelta);
                        }

                        break;
                }
            }
        }

        return (updates, ticks);
    }

    /// <summary>
    /// One update's expectation, from its properties (an `Enter`'s merged with its baseline) and the entity's last parity.
    /// </summary>
    private static void Record(
        DecodedEntity entity,
        IReadOnlyList<DecodedProperty> properties,
        bool inDeltaPacket,
        int tick,
        Dictionary<int, (int Serial, int Parity)> known,
        Dictionary<int, List<Update>> updates)
    {
        int index = entity.EntityIndex;

        if (entity.UpdateType == EntityUpdateType.Delete)
        {
            known.Remove(index);
            return;
        }

        // A Leave carries no data and runs no `PreDataUpdate`: the flag holds.
        if (entity.UpdateType == EntityUpdateType.Leave)
        {
            return;
        }

        int? sent = null;

        foreach (DecodedProperty property in properties)
        {
            if (property.Definition.Property.Name == ParityName)
            {
                sent = (int)property.Value.AsInt;
            }
        }

        bool had = known.TryGetValue(index, out (int Serial, int Parity) last);
        bool enter = entity.UpdateType == EntityUpdateType.Enter;

        // A new object — a new slot, a new serial, or a delta for a slot never seen — compares nothing (B346).
        bool fresh = !had || (enter && last.Serial != entity.SerialNumber);
        int serial = enter ? entity.SerialNumber : last.Serial;

        // A new object is zeroed, so an absent field is 0; a kept object — a delta, or a same-serial Enter decoded from its
        // baseline into the same object — holds what neither the baseline nor the wire states (B880 review 6).
        int now = sent ?? (fresh ? 0 : last.Parity);
        bool toggled = !fresh && now != last.Parity;

        bool onWire = entity.Properties.Any(property => property.Definition.Property.Name == ParityName);
        UpdateKind kind = (fresh, enter, inDeltaPacket, onWire, sent) switch
        {
            (true, _, _, _, _) => UpdateKind.New,
            (_, false, _, _, _) => UpdateKind.Delta,
            (_, _, false, _, _) => UpdateKind.FullRestatement,
            (_, _, _, true, _) => UpdateKind.ReEntryWire,
            (_, _, _, _, not null) => UpdateKind.ReEntryBaseline,
            _ => UpdateKind.ReEntryHeld,
        };

        known[index] = (serial, now);

        if (!updates.TryGetValue(index, out List<Update>? list))
        {
            updates[index] = list = [];
        }

        list.Add(new Update(tick, toggled, kind));
    }
}
