using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The look-ahead's answer: each <c>(class name, item)</c> pair, and every model an item entity's wire named.
/// </summary>
/// <remarks>
/// **The wire models are what the client draws for a wearable** (D283 group D): the server resolves a worn item with the
/// wearer's backpack style and networks the model (`CEconWearable::InternalSetPlayerDisplayModel`, econ_wearable.cpp:66-99;
/// `UpdateModelToClass`, econ_entity.cpp:382-420, server only), and `CTFWearable::GetWorldModelIndex` draws that index
/// (tf_item_wearable.cpp:453-509). An attribute style (`item style override`, `style changes on strange level`) needs no
/// list of its own: `GetItemStyle` (econ_item_view.cpp:731-783) is shared code that asks those attributes before the
/// backpack, so the server's networked model already carries it.
/// </remarks>
public sealed class CarriedItems : HashSet<(string ClassName, int Item)>
{
    /// <summary>The demo's network protocol; 0 for no demo.</summary>
    public int NetworkProtocol { get; init; }

    /// <summary>The names of its server's classes (<c>dem_datatables</c>): which TF2 wrote it, where one protocol spans years (B380).</summary>
    public HashSet<string> ServerClasses { get; } = [];

    /// <summary>The class baselines the recording lacks and that were made (<see cref="EntityDecoder.MadeBaselines"/>, B1320), which a mended copy is given.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<DecodedProperty>> MadeBaselines { get; internal set; } = new Dictionary<int, IReadOnlyList<DecodedProperty>>();

    /// <summary>The demo's kills, and what of them is worth a look (D300 step 2), in the order they begin.</summary>
    public IReadOnlyList<Highlight> Highlights { get; internal set; } = [];

    /// <summary>Every model an item entity's <c>m_iWorldModelIndex</c> or <c>m_nModelIndex</c> named, through the precache tables.</summary>
    public HashSet<string> WireModels { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every model any entity's model index named: <c>m_iWorldModelIndex</c>, else <c>m_nModelIndex</c>, else a rope's
    /// <c>m_iRopeMaterialModelIndex</c> (D283 group G 3c): the entity-named <c>DynamicModels</c> entries D287 holds from
    /// level load are among them.
    /// </summary>
    public HashSet<string> EntityModels { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every material a rope was drawn with (<c>C_RopeKeyframe::OnDataChanged</c>, c_rope.cpp:1294-1325).</summary>
    public HashSet<string> RopeMaterials { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every custom model a player carried (<c>SetCustomModel</c>, tf_playerclass_shared.cpp:95-101; B763).</summary>
    public HashSet<string> CustomModels { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every Studio model an entity drew while attached to another (its <c>moveparent</c>, resolved by handle and serial,
    /// B231), with every model its <c>ValidateModelIndex</c> can choose at a draw (<see cref="VisionModels.Reachable"/>,
    /// c_baseentity.cpp:2494-2532): what must load skinned, never baked (<c>WornModels</c>, B548). A TF weapon's own among them:
    /// one of 2007 or 2008 has no item, so nothing else names it (B1070).
    /// </summary>
    public HashSet<string> AttachedModels { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Holds a model an attached entity can draw, when it is a Studio model with a path.</summary>
    /// <param name="model">The model; null or "" for none.</param>
    /// <remarks>
    /// Studio only: a brush entity has no skeleton to merge onto, and asking for one forces a pointless skinned load of map
    /// geometry. And a path: "" is the NULL model, and asking the loader for it reports a missing model (it once crashed
    /// <c>PakFile.ReadFile</c>).
    /// </remarks>
    internal void Wear(string? model)
    {
        if (model is { Length: > 0 } path && SceneMath.Classify(path) == SceneModelKind.Studio)
        {
            AttachedModels.Add(path);
        }
    }

    /// <summary>
    /// Every sound an <c>svc_Sounds</c> started, named through the <c>soundprecache</c> table as read so far, once each and
    /// in the order first played: what the level load decodes (<c>DemoSounds.Precache</c>; D86, D87). A stop plays nothing,
    /// and an unresolved number names nothing.
    /// </summary>
    /// <remarks>
    /// **The played list, not the table** (D283 group G 3c): the engine precaches every table entry
    /// (<c>CBaseEntity::PrecacheSound</c>, SoundEmitterSystem.cpp:1507), but its audio cache streams (*recalled, not read*);
    /// this viewer decodes whole, and the table decoded is 2.36 GB on a modern match against a 512 MB cap (finding 118, "the eighth").
    ///
    /// **Up front because Valve refuses to load audio later** (D87, B163): <c>SoundEmitterSystem.cpp:1497</c> is
    /// <c>if ( !CBaseEntity::IsPrecacheAllowed() )</c> followed by <c>Assert( !"CBaseEntity::PrecacheSound:  too late" )</c>.
    /// Measured 2026-08-25: of eleven slow frames, six were the sound step at 27-91 ms against posing and drawing at 1.7-2.6
    /// ms, and only one decode logged a stall, because a frame starting three sounds pays three decodes each under the
    /// 30 ms threshold. **Names, not paths**: a name may be a script (<c>SoundScript</c>), resolved by the caller as at play.
    /// </remarks>
    public IReadOnlyList<string> PlayedSounds => _played;

    private readonly List<string> _played = [];

    private readonly HashSet<string> _playedOnce = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Holds a sound the server played, unless it is a stop, names nothing, or was held already.</summary>
    /// <param name="sound">The sound.</param>
    internal void Play(SceneSound sound)
    {
        if (!sound.IsStop && sound.Name is { Length: > 0 } name && _playedOnce.Add(name))
        {
            _played.Add(name);
        }
    }

    /// <summary>Whether any player was ever in <c>TF_COND_HALLOWEEN_GHOST_MODE</c> (B767).</summary>
    public bool HasGhosts { get; internal set; }

    /// <summary>
    /// Every weapon a player held: its item, its entity class and the holder's class, the three
    /// <c>GetPlayerDisplayModel</c> reads (econ_entity.cpp:1167); the active weapon dereferenced as <c>GetActiveWeapon</c>
    /// does, by handle and serial.
    /// </summary>
    public HashSet<(int? Item, string? WeaponClass, int PlayerClass)> HeldWeapons { get; } = [];

    /// <summary>
    /// Every taunt item a player's <c>m_iTauntItemDefIndex</c> named, with his class: its prop takes the place of the weapon
    /// in his hand (<c>CTFWeaponBase::GetWorldModelIndex</c>, tf_weaponbase.cpp:3567-3595), and no entity names it (B957).
    /// </summary>
    public HashSet<(int Item, int PlayerClass)> TauntItems { get; } = [];

    /// <summary>
    /// The models a weapon's class names by itself, which no item or entity does (<c>TfWeaponModels</c>): held in the hand,
    /// so loaded with their bones (B957). The server precaches each.
    /// </summary>
    public static IReadOnlyList<string> NamedByClass => TfWeaponModels.NamedByClass;

    /// <summary>
    /// Every font a `point_worldtext` was drawn with (<see cref="ClientWorldText.Font"/>, B1201), so a demo without one loads no sheet: they are 1.4 to
    /// 5.6 MB each, and a script can make a text no map places.
    /// </summary>
    public HashSet<int> WorldTextFonts { get; } = [];

    /// <summary>
    /// The Caber's two models while one is held, else none: an old demo's server precached neither under today's name, and the
    /// host then draws the name (<see cref="ClientEntity.UnindexedWorldModel"/>).
    /// </summary>
    public IReadOnlyList<string> CaberModels => Holds(TfWeaponModels.StickBombClass) ? TfWeaponModels.CaberModels : [];

    /// <summary>Whether a player held a weapon of a server class.</summary>
    /// <param name="weaponClass">The class.</param>
    /// <returns>Whether <see cref="HeldWeapons"/> has one.</returns>
    public bool Holds(string weaponClass) => HeldWeapons.Any(held => string.Equals(held.WeaponClass, weaponClass, StringComparison.Ordinal));

    /// <summary>
    /// Every item entity's definition with its wire attributes, read when it is created and whenever an update touches an
    /// attribute: what its war paint is composited from when the client makes it (B754), held from level load (D287).
    /// </summary>
    public HashSet<(int Item, EconAttributeWire Wire)> ItemWires { get; } = [];

    /// <summary>
    /// Every distinct item a player carried (<c>m_hMyWeapons</c>, then <c>m_hMyWearables</c>, while he has a weapon) or
    /// disguised with (<c>m_hDisguiseWeapon</c>), as a frame's player lists them: what the HUD's item panels can show.
    /// </summary>
    public IEnumerable<SceneItem> Carried => _carried.Values;

    /// <summary>The items, one per everything a panel reads of one (<c>TfItemView.From</c>) and its class.</summary>
    private readonly Dictionary<CarriedKey, SceneItem> _carried = [];

    /// <summary>Each slot's state and version when it was last made into an item, so an unchanged one is not made again.</summary>
    private readonly Dictionary<(int Slot, bool IsWeapon), (EntityState State, long Version)> _made = [];

    /// <summary>Adds the item in a slot, unless the slot is unchanged since it was last read.</summary>
    /// <param name="slot">The item's entity slot.</param>
    /// <param name="item">The item's entity.</param>
    /// <param name="isWeapon">Whether it is carried as a weapon.</param>
    internal void Carry(int slot, EntityState item, bool isWeapon)
    {
        if (_made.TryGetValue((slot, isWeapon), out (EntityState State, long Version) made)
            && ReferenceEquals(made.State, item) && made.Version == item.Version)
        {
            return;
        }

        _made[(slot, isWeapon)] = (item, item.Version);
        SceneItem carried = ItemFields.ItemOf(slot, item, isWeapon);
        _carried.TryAdd(
            new CarriedKey(
                carried.ClassName, carried.DefinitionIndex, carried.Quality, carried.Level, carried.AccountId, carried.ItemId,
                carried.TeamNumber, carried.Wire, isWeapon),
            carried);
    }

    private readonly record struct CarriedKey(
        string? ClassName, int? Definition, int? Quality, int Level, uint AccountId, ulong ItemId, int TeamNumber,
        EconAttributeWire Wire, bool IsWeapon);
}

/// <summary>
/// Every <c>(class name, m_iItemDefinitionIndex)</c> a recording's entities ever carry: D287's look-ahead, the one step
/// above Valve that holds each worn item's models from level load (finding 118, "Group D, the plan after the measurements").
/// </summary>
/// <remarks>
/// **The host's own decode steps, and nothing else** (<c>DemoHost.ReadDataTables</c> and its packet path):
/// <c>SendTableParser</c>, <c>EntityDecoder</c>, an <c>EntityStateTable</c> given the server class names, the baselines
/// routed by <c>BaselineBuilder.Route</c> (early ones once the schema arrives), and each snapshot applied. No host frame.
/// Measured with the `item-pass` probe: 1.6 s on z1800 and 3.2 s on a 2026 match.
/// </remarks>
public static class ItemLookAhead
{
    /// <summary>The pairs, over a whole demo file: its header's protocol and every command after it.</summary>
    /// <param name="file">The demo's bytes, header included.</param>
    /// <returns>Each distinct pair.</returns>
    /// <exception cref="System.IO.InvalidDataException">The file is not a demo.</exception>
    /// <exception cref="System.IO.EndOfStreamException">The file is shorter than a header.</exception>
    public static CarriedItems Collect(ReadOnlyMemory<byte> file)
    {
        // The header first, so a short file throws the header's own exception rather than the slice's.
        ushort protocol = (ushort)DemoHeader.Parse(file.Span).NetworkProtocol;

        return Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), protocol);
    }

    /// <summary>The pairs, over every command.</summary>
    /// <param name="commands">The demo's commands, from after its header.</param>
    /// <param name="protocol">The demo's network protocol.</param>
    /// <returns>Each distinct pair.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="commands"/> is null.</exception>
    public static CarriedItems Collect(IEnumerable<DemoCommand> commands, ushort protocol)
    {
        ArgumentNullException.ThrowIfNull(commands);

        NetDecodeState state = new() { NetworkProtocol = protocol };
        EntityDecoder? decoder = null;
        EntityStateTable? table = null;
        PropFeed? feed = null;
        List<INetMessage> early = [];
        CarriedItems pairs = new() { NetworkProtocol = protocol };
        ModelPrecache precache = new();
        SoundNames soundNames = new();
        HighlightFinder highlights = new();

        foreach (DemoCommand command in commands)
        {
            if (command.Type == DemoCommandType.DataTables)
            {
                DemoSchema schema = SendTableParser.Parse(command.Payload.Span, protocol);
                decoder = new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
                table = EntityStateTable.Of(decoder, schema, protocol);
                feed = new PropFeed(schema);
                pairs.MadeBaselines = decoder.MadeBaselines;
                highlights.Layout = PlayerFlagLayout.For(schema);
                foreach (ServerClass serverClass in schema.ServerClasses)
                {
                    table.SetClassName(serverClass.Id, serverClass.ClassName);
                    pairs.ServerClasses.Add(serverClass.ClassName);
                }

                foreach (INetMessage baseline in early)
                {
                    BaselineBuilder.Route(baseline, state, decoder);
                }

                early.Clear();
                continue;
            }

            if (command.Type == DemoCommandType.StringTables)
            {
                decoder?.TablesReplaced();
                table?.TablesReplaced();
            }

            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                // The two model tables, so an index resolves to the name it had then.
                switch (message)
                {
                    case CreateStringTableMessage { Name: ModelPrecache.TableName } created:
                        precache.Replace(created.Entries);
                        break;
                    case CreateStringTableMessage { Name: ModelPrecache.DynamicTableName } created:
                        precache.ReplaceDynamic(created.Entries);
                        break;
                    case UpdateStringTableMessage updated when state.StringTableName(updated.TableId) == ModelPrecache.TableName:
                        precache.Apply(updated.Entries);
                        break;
                    case UpdateStringTableMessage updated when state.StringTableName(updated.TableId) == ModelPrecache.DynamicTableName:
                        precache.ApplyDynamic(updated.Entries);
                        break;
                    default:
                        break;
                }

                // The sounds played, named as the host names them (`DemoHost`'s `svc_Sounds` case).
                switch (message)
                {
                    case CreateStringTableMessage { Name: SoundNames.TableName } created:
                        soundNames.Add(created);
                        break;
                    case UpdateStringTableMessage updated:
                        soundNames.Add(updated, state.StringTableName(updated.TableId));
                        break;
                    case SoundsMessage { Count: > 0 } played:
                        foreach (SceneSound sound in ServerSounds.Of(
                            played, soundNames, protocol, command.Tick, command.Type == DemoCommandType.Signon))
                        {
                            pairs.Play(sound);
                        }

                        break;
                    default:
                        break;
                }

                highlights.Note(message, message is UpdateStringTableMessage changed ? state.StringTableName(changed.TableId) : null, table, command.Tick);

                if (decoder is null || table is null)
                {
                    if (message is CreateStringTableMessage or UpdateStringTableMessage)
                    {
                        early.Add(message);
                    }

                    continue;
                }

                if (BaselineBuilder.Route(message, state, decoder))
                {
                    continue;
                }

                table.NoteClock(message, command.Type, command.Tick);
                if (message is not PacketEntitiesMessage { LengthBits: > 0 } snapshot || table.Drops(snapshot))
                {
                    continue;
                }

                IReadOnlyList<DecodedEntity> wire = decoder.DecodePlayed(snapshot);
                foreach (DecodedEntity applied in table.ApplySnapshot(wire, decoder.RemovedEntities, snapshot.IsDelta))
                {
                    highlights.Came(applied.EntityIndex, inSight: applied.UpdateType is EntityUpdateType.Enter or EntityUpdateType.Delta);

                    if (!table.TryGet(applied.EntityIndex, out EntityState? entity))
                    {
                        continue;
                    }

                    // The model the wire names, the index the client reads: a weapon's world
                    // model, else its model, else a rope's material (c_rope.cpp:1294-1309).
                    string? model = (entity.WorldModelIndex() ?? entity.ModelIndex() ?? entity.RopeMaterialIndex()) is { } index
                        ? precache.Path(ModelPrecache.Unpack(index, protocol))
                        : null;
                    if (model is { Length: > 0 })
                    {
                        pairs.EntityModels.Add(model);
                        if (entity.Rope() is not null)
                        {
                            pairs.RopeMaterials.Add(model);
                        }
                    }

                    if (feed is not null && applied.UpdateType is EntityUpdateType.Enter or EntityUpdateType.Delta
                        && applied.EntityIndex != 0)
                    {
                        NoteAttached(entity, model, feed, precache, protocol, table, pairs);
                    }

                    if (string.Equals(entity.ClassName, ClientWorldText.ClassName, StringComparison.Ordinal))
                    {
                        pairs.WorldTextFonts.Add(ClientWorldText.FontOf(entity));
                    }

                    if (entity.ItemDefinitionIndex() is { } item && entity.ClassName is { } name)
                    {
                        pairs.Add((name, item));

                        // The wire as created, and again when an update carries an attribute element (B234, B754): a walk
                        // of the whole bag on every positional delta buys nothing.
                        if (applied.UpdateType == EntityUpdateType.Enter
                            || applied.Properties.Any(static property => property.Definition.ElementScoped))
                        {
                            pairs.ItemWires.Add((item, ItemFields.EconWire(entity)));
                        }

                        // An item entity is never a rope, so its model is the first two choices.
                        if (model is { Length: > 0 })
                        {
                            pairs.WireModels.Add(model);
                        }
                    }
                }

                // Every player each snapshot, not only the changed ones: his weapon can change hands or items while he
                // sends nothing, as a frame reads him.
                foreach (EntityState player in table.OfClass(PlayerClassName))
                {
                    Observe(player, table, pairs);
                    highlights.Moved(player, command.Tick);
                }
            }
        }

        pairs.Highlights = highlights.Found();
        return pairs;
    }

    /// <summary>The class every player entity has.</summary>
    private const string PlayerClassName = "CTFPlayer";

    /// <summary>
    /// An update's models when the entity is attached: the host's own `ValidateModelIndex` inputs (<c>DemoHost.ValidateModels</c>),
    /// with a wearable's or ammo pack's <c>m_nWorldModelIndex</c> noted at its creating update whether attached or not
    /// (tf_item_wearable.cpp:796-806).
    /// </summary>
    private static void NoteAttached(
        EntityState entity, string? model, PropFeed feed, ModelPrecache precache, int protocol, EntityStateTable table,
        CarriedItems pairs)
    {
        TfWeaponModels weapons = feed.Weapons;
        bool translates = weapons.TranslatesEachDraw.Contains(entity.ClassId);
        string? createdWire = entity.JustCreated ? model : null;
        string? creationModel = translates ? weapons.CreationModel(entity, createdWire) : null;
        if (table.Resolve(entity.AttachmentHandle()) is null)
        {
            return;
        }

        bool tfWeapon = feed.PredictsForOwner.Contains(entity.ClassId);
        VisionModels? vision = tfWeapon
            ? TfWeaponModels.VisionOf(entity, null, false, false, null, precache, protocol, table)
            : TfWeaponModels.VisionOf(
                entity, creationModel, translates, weapons.Wearables.Contains(entity.ClassId), model ?? string.Empty, precache,
                protocol, table);
        foreach (string? path in (string?[])[model, .. vision?.Reachable() ?? []])
        {
            pairs.Wear(path);
        }
    }

    /// <summary>What a player's state names for the level load: his custom model, his taunt item, a ghost, and the weapon in hand.</summary>
    private static void Observe(EntityState player, EntityStateTable table, CarriedItems pairs)
    {
        if (player.CustomModel() is { } custom)
        {
            pairs.CustomModels.Add(custom);
        }

        // -1 is "no taunt item" on the wire.
        if (player.Integer(TfWeaponModels.TauntItemProperty) is > 0 and int taunt)
        {
            pairs.TauntItems.Add((taunt, player.PlayerClass() ?? 0));
        }

        pairs.HasGhosts |= player.Conditions().Has(PlayerConditions.HalloweenGhostMode);

        // `GetActiveWeapon()`: the handle's slot when its serial matches the occupant (B231); a slot with no weapon in it
        // still counts as one held, with no item or class, as a frame's player does.
        if (table.Resolve(player.ActiveWeaponHandle()) is { } slot)
        {
            EntityState? active = table.TryGet(slot, out EntityState? held) ? held : null;
            pairs.HeldWeapons.Add((active?.ItemDefinitionIndex(), active?.ClassName, player.PlayerClass() ?? 0));
        }

        // The items a frame's player carries (`CarriedItems`: none listed without a weapon) and his disguise
        // weapon (`m_Shared.GetDisguiseWeapon()`, tf_hud_playerstatus.cpp:457).
        IReadOnlyList<int> weapons = player.MyWeapons();
        if (weapons.Count > 0)
        {
            foreach ((IReadOnlyList<int> slots, bool isWeapon) in new[] { (weapons, true), (player.MyWearables(), false) })
            {
                foreach (int itemSlot in slots)
                {
                    if (table.TryGet(itemSlot, out EntityState? item))
                    {
                        pairs.Carry(itemSlot, item, isWeapon);
                    }
                }
            }
        }

        if (EntityState.Slot(player.Integer("DT_TFPlayerShared.m_hDisguiseWeapon")) is { } disguise
            && table.TryGet(disguise, out EntityState? disguised))
        {
            pairs.Carry(disguise, disguised, isWeapon: true);
        }
    }
}
