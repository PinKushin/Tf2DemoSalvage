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
/// first value is not a toggle (B346); a re-entry whose wire omits the field (its value then the baseline's) is unknown and
/// skipped. `IsNoInterpolationFrame()` holds from that update until the next (`c_baseentity.h:2164-2167`,
/// `c_baseentity.cpp:2198`), so the timeline's answer at every update — and for a player, at every frame — must equal it.
/// That includes each update after a toggling one: a flag stuck until the next toggle fails there.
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

        foreach ((int entity, List<Update> updates) in Oracle(path).Updates)
        {
            foreach (Update update in updates)
            {
                if (update.Toggled is not { } expected ||
                    timeline.TrackFor(entity, update.Tick) is not { } track ||
                    track.At(update.Tick) is not { } pose)
                {
                    continue;
                }

                compared++;
                flagged += expected ? 1 : 0;
                pose.NoInterpolationFrame.ShouldBe(expected, $"entity {entity}'s track at its update at {update.Tick}");
            }
        }

        TestContext.Out.WriteLine($"{Specimen}: {flagged} toggling of {compared} track updates compared");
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

        foreach (int tick in ticks)
        {
            foreach (ScenePlayer player in timeline.PlayersAt(tick))
            {
                if (!updates.TryGetValue(player.EntityIndex, out List<Update>? mine) ||
                    mine.LastOrDefault(update => update.Tick <= tick) is not { Toggled: { } expected } newest)
                {
                    continue;
                }

                compared++;
                flagged += expected ? 1 : 0;
                toggles += expected && newest.Tick == tick ? 1 : 0;
                player.NoInterpolationFrame.ShouldBe(
                    expected, $"player {player.EntityIndex} at {tick}, newest update at {newest.Tick}");
            }
        }

        TestContext.Out.WriteLine(
            $"{Specimen}: {toggles} toggling player updates, {flagged} flagged of {compared} player frames compared");
        toggles.ShouldBeGreaterThan(0, "the denominator: toggling player updates");
        flagged.ShouldBeGreaterThan(0, "the denominator: flagged player frames");
    }

    /// <summary>One data update of one entity, and whether its wire toggled the parity (null: not knowable here).</summary>
    private sealed record Update(int Tick, bool? Toggled);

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
        Dictionary<int, (int Serial, int? Parity)> known = [];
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
                            Record(entity, command.Tick, known, updates);
                        }

                        break;
                }
            }
        }

        return (updates, ticks);
    }

    /// <summary>One update's expectation, from its wire properties and the entity's last known parity.</summary>
    private static void Record(
        DecodedEntity entity, int tick, Dictionary<int, (int Serial, int? Parity)> known, Dictionary<int, List<Update>> updates)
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

        foreach (DecodedProperty property in entity.Properties)
        {
            if (property.Definition.Property.Name == ParityName)
            {
                sent = (int)property.Value.AsInt;
            }
        }

        bool had = known.TryGetValue(index, out (int Serial, int? Parity) last);
        bool fresh = entity.UpdateType == EntityUpdateType.Enter && (!had || last.Serial != entity.SerialNumber);
        int serial = entity.UpdateType == EntityUpdateType.Enter ? entity.SerialNumber : last.Serial;

        bool? toggled;
        int? now;

        if (fresh)
        {
            // A new object: its first value is not a toggle (B346). Unknown when the wire left it to the baseline.
            toggled = false;
            now = sent;
        }
        else if (sent is { } value)
        {
            toggled = last.Parity is { } was ? was != value : null;
            now = value;
        }
        else if (entity.UpdateType == EntityUpdateType.Delta)
        {
            // An unchanged field is not sent, so the parity held.
            toggled = false;
            now = last.Parity;
        }
        else
        {
            // A re-entry decoded from its baseline: the value is the baseline's, which this oracle does not read.
            toggled = null;
            now = null;
        }

        known[index] = (serial, now);

        if (!updates.TryGetValue(index, out List<Update>? list))
        {
            updates[index] = list = [];
        }

        list.Add(new Update(tick, toggled));
    }
}
