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
/// (`EffectiveProperties`, what `CL_CopyNewEntity` decodes), 0 where neither states it (the zeroed client entity,
/// `c_baseentity.cpp:3835-3842`; B880 review 5 — review 4 skipped such a re-entry as unknown). `IsNoInterpolationFrame()`
/// holds from that update until the next (`c_baseentity.h:2164-2167`, `c_baseentity.cpp:2198`), so the timeline's answer
/// at every update — and for a player, at every frame — must equal it. That includes each update after a toggling one: a
/// flag stuck until the next toggle fails there. **A track's update need not record a pose** (`RecordProp`'s early
/// returns): `At` answers there from the newest update, so the comparison holds at those too (B880 review 5).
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
        int fromBaseline = 0;

        foreach ((int entity, List<Update> updates) in Oracle(path).Updates)
        {
            foreach ((int tick, bool expected, bool reentered) in updates)
            {
                if (timeline.TrackFor(entity, tick) is not { } track || track.At(tick) is not { } pose)
                {
                    continue;
                }

                compared++;
                flagged += expected ? 1 : 0;
                fromBaseline += reentered ? 1 : 0;
                pose.NoInterpolationFrame.ShouldBe(expected, $"entity {entity}'s track at its update at {tick}");
            }
        }

        TestContext.Out.WriteLine(
            $"{Specimen}: {flagged} toggling of {compared} track updates compared, {fromBaseline} of them re-entries " +
            "whose parity came from the baseline");
        compared.ShouldBeGreaterThan(0, "the denominator: track updates compared");
        flagged.ShouldBeGreaterThan(0, "the denominator: toggling track updates");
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

    /// <summary>
    /// One data update of one entity, whether it toggled the parity, and whether it was a re-entry left to its baseline.
    /// </summary>
    private sealed record Update(int Tick, bool Toggled, bool FromBaseline);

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
                        ticks.Add(command.Tick);

                        foreach (DecodedEntity entity in decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits))
                        {
                            Record(entity, decoder.EffectiveProperties(entity), command.Tick, known, updates);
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

        // An Enter decodes from its baseline, so an absent field is 0 (the zeroed entity); a delta omitting it held it.
        int now = sent ?? (enter || fresh ? 0 : last.Parity);
        bool toggled = !fresh && now != last.Parity;

        // A re-entry whose own wire omits the field took its value from the baseline (or 0): review 4 skipped these.
        bool fromBaseline = enter && !fresh &&
            !entity.Properties.Any(property => property.Definition.Property.Name == ParityName);

        known[index] = (serial, now);

        if (!updates.TryGetValue(index, out List<Update>? list))
        {
            updates[index] = list = [];
        }

        list.Add(new Update(tick, toggled, fromBaseline));
    }
}
