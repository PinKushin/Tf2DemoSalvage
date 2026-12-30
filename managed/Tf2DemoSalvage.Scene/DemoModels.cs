using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Every model a demo will ever show, worked out before anything is drawn.</summary>
/// <remarks>
/// **This was <c>MainForm.DemoModelPaths</c> and <c>WornModelPaths</c>** (B188, D90) — a question
/// about a demo and an install, asked from a window that had neither to do with it.
///
/// **The whole set is resolved up front because the loader is a dictionary, not an on-demand read.**
/// <see cref="MapAssets"/> is handed this set at map load and packs exactly what is in it, so a
/// model missing from it packs to nothing for ever. Loading during playback would grow the material
/// table and force a re-upload mid-match, which is the cost the up-front pass exists to avoid.
/// </remarks>
public static class DemoModels
{
    /// <summary>
    /// What the HUD's item panels can attach for any item a player carries (B779 review 19, B812): the class panel's
    /// `EquipItem` model (`TfPlayerModelPanel.DisplayModel`) for every class and team, its world attachments, and a paint-kit
    /// weapon's StatTrak module.
    /// </summary>
    /// <remarks>
    /// **Carried, not held**: the class panel equips the first valid item of the loadout (`HoldFirstValidItem`), which can be
    /// a weapon the player never drew, so no held-weapon walk (`WeaponModels.AllIn`) names it — measured with the
    /// `hud-model-loads` probe on `20150119_2240_cp_process_final_(ovo)_blu.dem`: the recorder's spy revolver,
    /// `c_revolver.mdl`, missing. The item panels (freeze panel, spectator) show an item a player carries too.
    /// </remarks>
    /// <param name="items">Every item a player carried or disguised with (<see cref="CarriedItems.Carried"/>).</param>
    /// <param name="schema">The schema.</param>
    /// <param name="paths">The list.</param>
    internal static void AddCarriedItemModels(IEnumerable<SceneItem> items, ItemSchema schema, HashSet<string> paths)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(paths);

        // **Each model-deciding item resolved once**, keyed only after the item view is made (review 19 item 4: a rejected
        // row must not stand for its definition), on what decides the panels' models: the definition, its style, whether it
        // is a paint kit and whether its strings come from the definition.
        HashSet<SceneItem> visited = new(ReferenceEqualityComparer.Instance);
        HashSet<(int Definition, int? Style, bool PaintKit, bool Iterates)> resolved = [];

        foreach (SceneItem item in items)
        {
            AddCarried(item, schema, visited, resolved, paths);
        }
    }

    private static void AddCarried(
        SceneItem item,
        ItemSchema schema,
        HashSet<SceneItem> visited,
        HashSet<(int, int?, bool, bool)> resolved,
        HashSet<string> paths)
    {
        if (!visited.Add(item) || item.DefinitionIndex is null || Hud.TfItemView.From(item, schema) is not { } view
            || !resolved.Add((view.DefinitionIndex, view.Style(schema), view.IsPaintKit(schema), view.IteratesDefinition)))
        {
            return;
        }

        AddItemModels(view, schema, paths);
    }

    /// <summary>
    /// What a panel can ask for one item: the class panel's `EquipItem` model (`TfPlayerModelPanel.DisplayModel`) for every
    /// class and team, its extra wearable, the item panel's model (`TfEmbeddedItemModelPanel.PanelModel`), the world
    /// attachments (plain and festive — `AttachedModelsFor` with `festivized` is the plain list plus the festive one), and a
    /// paint-kit weapon's StatTrak module.
    /// </summary>
    /// <param name="view">The item.</param>
    /// <param name="schema">The schema.</param>
    /// <param name="paths">The list.</param>
    internal static void AddItemModels(Hud.TfItemView view, ItemSchema schema, HashSet<string> paths)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(paths);

        int definition = view.DefinitionIndex;

        foreach (int team in CarriedTeams)
        {
            for (int playerClass = 0; playerClass <= LastClass; playerClass++)
            {
                AddPath(Hud.TfPlayerModelPanel.DisplayModel(schema, view, playerClass, team), paths);
            }

            foreach (AttachedModel attached in schema.AttachedModelsFor(definition, team, festivized: true))
            {
                if ((attached.DisplayFlags & AttachedModel.WorldModel) != 0)
                {
                    AddPath(attached.Model, paths);
                }
            }
        }

        AddPath(schema.ExtraWearableModel(definition), paths);
        AddPath(Hud.TfEmbeddedItemModelPanel.PanelModel(schema, view), paths);
        AddPath(view.StatTrakModule(schema), paths);
    }

    private static void AddPath(string? path, HashSet<string> paths)
    {
        if (path is { Length: > 0 })
        {
            paths.Add(path);
        }
    }

    /// <summary>
    /// Every model a HUD panel can ask for, in both of B195's lists alike (B779 reviews 19-20): the HUD layouts' models, each
    /// class's stock weapon, and every carried item's panel models. One method, called the same way by both lists; within one
    /// load — from <c>BeginLevelLoad</c> at the start of every map read, mapless and failing ones included, to
    /// <c>EndLevelLoad</c> after its <c>Apply</c> — they read the same HUD view (<see cref="GameContent.LevelHudArchives"/>)
    /// and the same carried walk, so they agree on it. Outside a load they read the HUD as it is at each call.
    /// </summary>
    private static void AddPanelModels(CarriedItems items, GameContent game, HashSet<string> paths)
    {
        // **The HUD's own models, which no track names** (B812): the engine's panels load them from the install on demand
        // (basemodelpanel.cpp:407, mdlpanel.cpp:185); ours read this preload. Read from the HUD the viewer draws — the chosen
        // one over the stock files, as fixed for this level's load (`GameContent.LevelHudArchives`, reviews 20 and 22).
        paths.UnionWith(Hud.HudPanelModels.Named(game.LevelHudArchives.Read));

        if (game.Weapons.Items is not { } schema)
        {
            return;
        }

        // **Each class's stock weapon**, which the class panel holds when nothing carried can be held
        // (`HoldFirstValidItem`, tf_playermodelpanel.cpp:290-298) — measured missing before: the spy's `c_revolver.mdl` on
        // `20150119_2240_cp_process_final_(ovo)_blu.dem`, carried by nobody.
        for (int playerClass = 1; playerClass <= LastClass; playerClass++)
        {
            if (Hud.TfPlayerModelPanel.FallbackItem(schema, playerClass) is { } stock)
            {
                AddItemModels(stock, schema, paths);
            }
        }

        paths.UnionWith(CarriedPanelModels(items, schema));
    }

    /// <summary>
    /// Every carried item's panel models over a demo, resolved once per look-ahead and schema and handed to both of B195's
    /// lists (review 21: `Needed` at the map read and `ToPack` at the precache each walked every frame — about 0.5 s of f12's
    /// load).
    /// </summary>
    /// <param name="items">The demo's look-ahead.</param>
    /// <param name="schema">The schema.</param>
    /// <returns>The paths; the same set for every ask with this look-ahead and schema.</returns>
    internal static IReadOnlySet<string> CarriedPanelModels(CarriedItems items, ItemSchema schema)
    {
        // A lock, so the map read and the precache never both resolve: the second waits for the first's result.
        lock (CarriedLock)
        {
            if (CarriedByLookAhead.TryGetValue(items, out CarriedWalk? known) && ReferenceEquals(known.Schema, schema))
            {
                return known.Paths;
            }
            HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
            AddCarriedItemModels(items.Carried, schema, paths);
            CarriedByLookAhead.AddOrUpdate(items, new CarriedWalk(schema, paths));

            return paths;
        }
    }

    /// <summary>The paths held for a look-ahead, or null when none were made — what a test reads to see one resolve serve both lists.</summary>
    /// <param name="items">The demo's look-ahead.</param>
    /// <returns>The held paths, or null.</returns>
    internal static IReadOnlySet<string>? CarriedWalked(CarriedItems items)
    {
        lock (CarriedLock)
        {
            return CarriedByLookAhead.TryGetValue(items, out CarriedWalk? known) ? known.Paths : null;
        }
    }

    /// <summary>One look-ahead's paths, and the schema they were resolved with.</summary>
    private sealed record CarriedWalk(ItemSchema Schema, IReadOnlySet<string> Paths);

    /// <summary>The paths, held as long as their look-ahead is.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CarriedItems, CarriedWalk> CarriedByLookAhead = new();

    private static readonly System.Threading.Lock CarriedLock = new();

    /// <summary>No team (the item panels' `GetPlayerDisplayModel( class, 0 )`), RED and BLU.</summary>
    private static readonly int[] CarriedTeams = [0, 2, 3];

    /// <summary>The highest player class index; zero is "no class".</summary>
    private const int LastClass = 9;

    /// <summary>Pack every model a demo will show, before anything is drawn.</summary>
    /// <param name="models">Where packed models live.</param>
    /// <param name="precached">The demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null when none is open.</param>
    /// <param name="items">D287's look-ahead over the demo's entities (<see cref="DecodedDemo.Items"/>).</param>
    /// <param name="game">What the install provides, or null when it is not available.</param>
    /// <param name="render">The render log.</param>
    /// <exception cref="ArgumentNullException"><paramref name="models"/>, <paramref name="items"/> or <paramref name="render"/> is null.</exception>
    /// <remarks>
    /// **This was `MainForm.PrecacheModels`** (B208), and it is the exact twin of
    /// `Presentation.DemoSounds.Precache` — same guards, same narrow catch, same timing line. Its
    /// twin moved out of the window on 2026-08-26 and this one was left behind, which is the worse
    /// kind of miss: an asymmetry that afterwards looks deliberate.
    ///
    /// **It lives in `Scene` while its twin lives in `Presentation`, and that is not an
    /// inconsistency.** Each sits with its collaborators — this needs `EntityModelSet` and
    /// `GameContent`, both here; the sound one needs `SoundCache` from `Audio`, which only
    /// `Presentation` can see. Composing downward is D92.
    ///
    /// **The guards are here rather than at the call site**, so a future caller does not have to
    /// rediscover that precaching needs both a demo and an open install.
    ///
    /// **The exceptions are caught rather than thrown**, and narrowly: a model that will not read is
    /// a defect in that file or in our reading of it, and must not take the whole demo down with it.
    /// A failure costs the precache and nothing else — anything missed is packed on sight exactly as
    /// before, which is slower rather than broken.
    ///
    /// **Up front is the engine's own timing** (D86). `CBaseEntity::PrecacheModel` is guarded by
    /// `IsPrecacheAllowed()` and warns on an out-of-order precache, because Source loads models at
    /// level load and not on sight. Packing when a prop first became visible is what cost 385 ms in
    /// a single frame here, and an asynchronous load would only move the hitch rather than remove
    /// it — the first appearance would still wait.
    ///
    /// **The list is <see cref="Needed"/>, the one the asset loader read** (B195: one list, so nothing packs without
    /// geometry or loads without a pack). It is the precache tables' list, as the engine's is (D283 group D), and no
    /// longer a walk of what the recording shows: the owner, *"its literally called a PREchache"*.
    /// </remarks>
    public static void Precache(
        EntityModelSet models, IReadOnlyList<PrecacheArrival>? precached, CarriedItems items, GameContent? game, ILogger render)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(render);

        if (precached is null || game is null)
        {
            return;
        }

        try
        {
            long packedAt = Stopwatch.GetTimestamp();

            HashSet<string> packing = Needed(precached, items, game);

            // **And the level's inline models, which are the map's and not a file** (B933 part 1): `Map_LoadModel`
            // (engine-2011.dll 0x1013ab80) builds every `*N` with the world, and `FindModel` (0x1013b050) answers one without a
            // load. Not on `Needed`, which is the asset loader's file list (B195). Only `*N`: `maps/<map>.bsp`, also a brush
            // name, is the world, which the world pass draws and `BrushModels` builds no entity model for.
            packing.UnionWith(precached
                .Where(arrival => arrival.Table == ModelPrecache.TableName)
                .Select(arrival => arrival.Name)
                .Where(name => name.StartsWith(BrushModels.SubmodelPrefix)));

            // **Said out loud because an attachment that is never packed looks exactly like an
            // attachment the schema does not declare** — both draw nothing. The renderer's own
            // "posed before its geometry was uploaded" names the model but not why, and the two
            // causes are a missing pack and a missing upload.
            int attachments = game.Weapons.AllAttachmentsIn(items).Distinct(StringComparer.OrdinalIgnoreCase).Count();

            models.Precache(packing);

            double packedSeconds =
                (Stopwatch.GetTimestamp() - packedAt) / (double)Stopwatch.Frequency;

            // Stryker disable all : the String mutator wraps the interpolated literal in a
            // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
            // and Safe Mode then drops every mutation in this method — B410.
            render.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"precached models in {packedSeconds * 1000d:0} ms " +
                    $"({models.Count} packed of {packing.Count} offered, " +
                    $"{attachments} of them item attachments, " +
                    $"{models.Vertices.Count} vertices)"));

            // Stryker restore all
        }
        catch (Exception failure) when (
            failure is InvalidDataException or ArgumentException or KeyNotFoundException)
        {
            render.LogWarning(failure, "precaching models");
        }
    }

    /// <summary>Every studio model the level loads: the precache tables', the items', the HUD panels', and the client's gibs.</summary>
    /// <param name="precached">The demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null when none is open.</param>
    /// <param name="items">D287's look-ahead over the demo's entities (<see cref="DecodedDemo.Items"/>).</param>
    /// <param name="game">What the install provides.</param>
    /// <param name="lookAhead">Whether to add D287's step (<see cref="LookAhead"/>); false only to test the engine's timing.</param>
    /// <returns>Distinct model paths, compared without regard to case.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="game"/> is null.</exception>
    /// <remarks>
    /// **The precache tables are the list, as they are the engine's** (D283 group D, finding 118; D89). `SetModel`
    /// (engine.dll x64 <c>0x1800a3d10</c>) loads every <c>modelprecache</c> entry with <c>RES_PRELOAD</c> as it arrives, and a
    /// client <c>PrecacheModel</c> is only a lookup (<c>c_baseentity.cpp:4730-4733</c>), so what the server precached is
    /// what the client holds: every class model, every viewmodel, the arrows and the dispenser, a robot, the ghosts, the
    /// server's gibs, whether or not this recording shows them. This replaced a walk of the demo (props, viewmodels,
    /// held weapons, the class roster), which named only what the recording showed. The owner: *"its literally called a
    /// PREchache"*.
    ///
    /// **Only the entries the engine loads as the signon arrives** (<see cref="TableModels"/>): one without <c>RES_PRELOAD</c>
    /// (only index 0 measured) loads on first use, a mid-match one in the frame that reads it, and every <c>DynamicModels</c>
    /// entry through the dynamic loader, all through <see cref="ModelLoader"/>, so none is listed here.
    /// D287 preloads the dynamic ones above Valve (<see cref="LookAhead"/>), style models included.
    ///
    /// The three sources the tables do not hold: D287's items (<see cref="LookAhead"/>, loaded through the dynamic loader in
    /// the engine), the HUD panels'
    /// models (<c>FindOrLoadModel</c>, <c>basemodelpanel.cpp:407</c>), and the break lists the client builds itself for a
    /// player's drawn model (<see cref="AddClientGibs"/>).
    /// </remarks>
    public static HashSet<string> Needed(
        IReadOnlyList<PrecacheArrival>? precached, CarriedItems items, GameContent game, bool lookAhead = true)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(game);

        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        // The engine's panels have no condition on a demo (B779 review 21 item 3); this reads only the install's HUD files
        // and schema, and the look-ahead's carried items, which are none without a demo.
        AddPanelModels(items, game, paths);

        if (precached is null)
        {
            return paths;
        }

        paths.UnionWith(TableModels(precached, SceneModelKind.Studio, signonOnly: true));
        AddClientGibs(items, game, paths);

        if (lookAhead)
        {
            paths.UnionWith(LookAhead(precached, items, game));
        }

        return paths;
    }

    /// <summary>
    /// D287's one step above Valve: every model the dynamic loader would read during the recording, held from level load so
    /// none draws a frame late. Everything else about how each is loaded and drawn stays the engine's.
    /// </summary>
    /// <param name="precached">The demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>).</param>
    /// <param name="items">D287's look-ahead over the demo's entities (<see cref="DecodedDemo.Items"/>).</param>
    /// <param name="game">What the install provides.</param>
    /// <returns>Distinct model paths, compared without regard to case.</returns>
    /// <remarks>
    /// Without it, each of these loads through <see cref="ModelLoader"/> as the engine's does: a <c>DynamicModels</c> entry
    /// a frame or more after an entity first names it, anything else in the frame that asks.
    /// </remarks>
    public static HashSet<string> LookAhead(IReadOnlyList<PrecacheArrival> precached, CarriedItems items, GameContent game)
    {
        ArgumentNullException.ThrowIfNull(precached);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(game);

        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        // **Every `DynamicModels` entry an entity of the recording names** (finding 118): the items' and any other entity's,
        // as the look-ahead's entity pass saw them. Only those: the engine reads an entry when an entity references it, so
        // one no entity names is never loaded, and holding it would be heap the engine does not spend (z1800 registers 20
        // such, f12 3). And what an attached one draws only for a watcher of some vision, whether or not this
        // one has it, where TF2 reads it as he does: a fallen hat asks for its model once and never again (B1232).
        HashSet<string> dynamic = Dynamic(precached);
        paths.UnionWith(items.EntityModels.Concat(items.AttachedModels).Where(dynamic.Contains));

        // **The extra models an item hangs on itself, which appear in no track and no string
        // table.** `attached_models` names them in the item schema and the entity networks only its
        // item index — measured on the shipped schema, 325 definitions declare at least one.
        foreach (string attachment in game.Weapons.AllAttachmentsIn(items))
        {
            paths.Add(attachment);
        }

        // **What an ITEM names for ITSELF, which no table need carry** (B379): a weapon's client class sets its item's model
        // (`TfWeaponModels`), so the model that reaches the renderer need not be on the wire. Measured on `20130518_0313_cp_granary_blu_blu`: 34 of the 66 models that packed no
        // geometry at all were absent from this set and named by no track — every one a
        // `models/player/items/…` cosmetic, thirteen of them undrawn on each frame, while the asset
        // load reported `ASKED FOR 166; HAVE 166; MISSING 0` and was telling the truth.
        foreach (string worn in game.Weapons.AllWornIn(items))
        {
            paths.Add(worn);
        }

        // What takes a held weapon's place, or its style's model (B957).
        paths.UnionWith(game.Weapons.AllHeldBesides(items));

        // **And every model an item entity's wire named** (D283 group D): what the client draws for a wearable, the style the
        // server chose included (<see cref="CarriedItems"/>). These are the `DynamicModels` entries the engine loads when an
        // entity names one; D287 holds them from level load.
        paths.UnionWith(WireModels(items));

        return paths;
    }

    /// <summary>The studio models the look-ahead saw on an item entity's wire.</summary>
    private static IEnumerable<string> WireModels(CarriedItems items) =>
        items.WireModels.Where(name => SceneMath.Classify(name) == SceneModelKind.Studio);

    /// <summary>The models of one kind the engine loads as they arrive: <c>modelprecache</c> entries with <c>RES_PRELOAD</c>.</summary>
    /// <param name="precached">The demo's arrivals.</param>
    /// <param name="kind">Studio for <see cref="Needed"/>, sprite for <see cref="Sprites"/>; a brush entry (<c>*N</c>) is neither, and <see cref="Precache"/> takes every one.</param>
    /// <param name="signonOnly">
    /// Only the signon's, which the engine loads while the level loads; a later studio arrival loads in the frame that reads
    /// it (<see cref="ModelLoader.Arrive"/>, D286).
    /// </param>
    /// <returns>The names, in the order they arrived.</returns>
    /// <remarks>
    /// `SetModel` (engine.dll x64 <c>0x1800a3d10</c>, build before 11336148) loads a <c>modelprecache</c> entry only when its
    /// user data carries <c>RES_PRELOAD</c>; anything else, and every <c>DynamicModels</c> entry, loads on first use. The
    /// dynamic ones are the items worn (<c>econ_item_inventory.cpp:391</c>), which D287's look-ahead lists instead.
    /// </remarks>
    private static IEnumerable<string> TableModels(IReadOnlyList<PrecacheArrival> precached, SceneModelKind kind, bool signonOnly) =>
        precached
            .Where(arrival => arrival.Preload && arrival.Table == ModelPrecache.TableName && (arrival.Signon || !signonOnly))
            .Select(arrival => arrival.Name)
            .Where(name => name.Length > 0 && SceneMath.Classify(name) == kind);

    /// <summary>Every studio model the demo's <c>DynamicModels</c> table names, which the engine loads through its queue.</summary>
    /// <param name="precached">The demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null when none is open.</param>
    /// <returns>Distinct model paths, compared without regard to case; empty with no demo.</returns>
    /// <remarks>
    /// `CModelInfoClient::GetModel` (engine.dll x64 <c>0x1801c9d90</c>) answers an even index below −1 from this table's
    /// record, and the record's data arrives through the dynamic loader, a frame or more after an entity references it
    /// (finding 118, "the worn items").
    /// </remarks>
    public static HashSet<string> Dynamic(IReadOnlyList<PrecacheArrival>? precached) =>
        new(
            precached?
                .Where(arrival => arrival.Table == ModelPrecache.DynamicTableName && arrival.Name.Length > 0)
                .Select(arrival => arrival.Name)
                .Where(name => SceneMath.Classify(name) == SceneModelKind.Studio) ?? [],
            StringComparer.OrdinalIgnoreCase);

    /// <summary>Every entity sprite's material, which is in no other load list (B378).</summary>
    /// <param name="precached">The demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null when none is open.</param>
    /// <param name="items">D287's look-ahead, for the ropes' materials.</param>
    /// <returns>Distinct model paths of kind <see cref="SceneModelKind.Sprite"/>.</returns>
    /// <remarks>
    /// **A sprite is not in <see cref="Needed"/> and should not be.** That list holds only studio
    /// models, because everything it feeds reads a `.mdl`; a sprite's "model" is a `.vmt` or a `.spr`
    /// and handing one to a model loader draws nothing and reports nothing. Both lists come from the
    /// same precache tables (D283 group D); they are separate because they load different things.
    /// The client's own loads are added at their engine moment, both at signon: a rope's `_back` material when the rope is
    /// created (`C_RopeKeyframe::OnDataChanged`, `c_rope.cpp:1283-1325`), the head labels when the local player is.
    /// </remarks>
    public static HashSet<string> Sprites(IReadOnlyList<PrecacheArrival>? precached, CarriedItems items)
    {
        ArgumentNullException.ThrowIfNull(items);

        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        if (precached is null)
        {
            return paths;
        }

        // **The tables' sprites, as the engine's** (D283 group D): every sprite, beam halo (`m_nHaloIndex`), rope material
        // and sun material (`CSun::Activate` precaches both as models, `sun.cpp:173-174`) is a `modelprecache` entry, so the
        // tables name them whether or not a track does.
        // Every arrival, mid-match too: a sprite has no late loader here, so it is held from the level load.
        paths.UnionWith(TableModels(precached, SceneModelKind.Sprite, signonOnly: false));

        // **A rope's translucent anti-aliasing material is the CLIENT's**, `<material>_back` (`c_rope.cpp:1323`), so it comes
        // from the ropes the look-ahead saw: of the material each held while it was a rope, not of every material its slot
        // ever named (B548).
        foreach (string material in items.RopeMaterials)
        {
            paths.Add(EntityRopes.BackMaterialPath(material));

            // And, for the holiday lights, Pyrovision's solid material and the two light sprites (B478).
            paths.Add(EntityRopes.PureWhiteMaterial);
            paths.Add(RopeHolidayLights.BulbMaterial);
            paths.Add(RopeHolidayLights.FluffMaterial);
        }

        // **The two speaking head labels** (`SetupHeadLabelMaterials`, c_tf_player.cpp:9549, B549), at the engine's moment:
        // `C_TFPlayer::OnDataChanged` calls it when the local player is created (:4641-4645), the first entity packet at
        // signon, whether or not the demo carries voice (D283 group D).
        paths.Add(HeadLabels.RedMaterial);
        paths.Add(HeadLabels.BlueMaterial);

        // `CLIENTEFFECT_MATERIAL( "sprites/light_glow02_add_noz" )`: the client's own precache, for every map (`glow_overlay.cpp:26`, B988).
        paths.Add(LightGlows.Material);

        // `CLIENTEFFECT_MATERIAL( "sun/overlay" )`, likewise (`warp_overlay.cpp:17`, B1074).
        paths.Add(BlastFlashes.Material);

        return paths;
    }

    /// <summary>The models the demo ever hangs off another entity's skeleton.</summary>
    /// <param name="items">D287's look-ahead (<see cref="DecodedDemo.Items"/>); empty when no demo is open.</param>
    /// <param name="game">What the install provides.</param>
    /// <returns>The worn set, which is empty when no demo is open.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="game"/> is null.</exception>
    /// <remarks>
    /// The rule itself is <see cref="WornModels.From"/>, which is where its reasoning and its tests
    /// live. This supplies the two sources: the look-ahead's attached models (D283 group G 3c), and
    /// the first-person weapons, which are built by the viewer and appear in no demo.
    /// </remarks>
    public static HashSet<string> Worn(CarriedItems items, GameContent game)
    {
        ArgumentNullException.ThrowIfNull(game);

        return Worn(items, game.Weapons);
    }

    /// <summary>The worn set, from the install's item resolver alone.</summary>
    /// <param name="items">D287's look-ahead; empty when no demo is open.</param>
    /// <param name="weapons">What resolves an item to its model.</param>
    /// <returns>The worn set, which is empty when no demo is open.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="weapons"/> is null.</exception>
    internal static HashSet<string> Worn(CarriedItems items, WeaponModels weapons)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(weapons);

        HashSet<string> worn = WornModels.From(items, weapons.AllIn(items));

        // **And every model an ITEM names for itself** (B406). A weapon's client class sets its item's model
        // (`TfWeaponModels`, `tf_weaponbase.cpp:3597-3607`), and a headset wearer's wearable takes its item's alternate
        // (`tf_item_wearable.cpp:457-471`); those are bone-merged onto the wearer, and one missing here was loaded baked
        // and drawn at the wearer's origin: every item-named cosmetic at the feet, every life.
        // `Needed` already packs these; this is the same walk telling the loader they are worn.
        foreach (string item in weapons.AllWornIn(items))
        {
            worn.Add(item);
        }

        // And what takes a held weapon's place in the hand: a style's, a taunt's prop, and what a class names by itself (B957).
        worn.UnionWith(weapons.AllHeldBesides(items));
        worn.UnionWith(CarriedItems.NamedByClass);

        // The wire's models too: a wearable draws its wire's (D283 group D).
        worn.UnionWith(WireModels(items));

        // **An attachment is skinned for the same reason a worn item is: it has no transform of its
        // own.** `DrawEconEntityAttachedModels` poses it with the ITEM's bone-to-world array
        // (`econ_entity.cpp:103`), so baking its bones away leaves nothing to hang it from — the
        // rule this set exists to enforce, applied to the one case that reaches the draw by a
        // different route.
        foreach (string attachment in weapons.AllAttachmentsIn(items))
        {
            worn.Add(attachment);
        }

        return worn;
    }

    /// <summary>The gib models a class model's <c>.phy</c> declares.</summary>
    /// <param name="model">The class model, as the roster names it.</param>
    /// <param name="game">The install the <c>.phy</c> is read from.</param>
    /// <returns>Every piece's model path, or nothing when the model ships no break list.</returns>
    /// <remarks>
    /// **The engine precaches these with the model itself and by the same call.**
    /// <c>CTFPlayer::PrecachePlayerModels</c> (<c>tf_player.cpp:2848</c>) runs
    /// <c>PrecacheModel( pszModel )</c> and then <c>PrecacheGibsForModel( iModel )</c> for every
    /// class — which is <c>PrecachePropsForModel( iModel, "break" )</c>
    /// (<c>props_shared.cpp:1239</c>), walking the collide data's key values and precaching every
    /// <c>breakModel.modelName</c> it finds under <c>break</c>.
    ///
    /// **Nothing else in this file can bring a gib in**, which is why the omission drew nothing
    /// rather than drawing late: a gib is in no packet, no string table and no item
    /// schema, because it is not an entity until a player gibs. By then the loader is a dictionary
    /// rather than an on-demand read, so a gib missing from these sets packs to nothing for ever —
    /// B195 one layer over, and the reason it belongs in <see cref="Needed"/>.
    ///
    /// **A missing or malformed <c>.phy</c> yields nothing rather than throwing.** Most models ship
    /// none, and a file that will not parse is reported where it is read for its geometry —
    /// <c>PropModels.ReadBreakPieces</c> logs it against the model — so failing the whole demo load
    /// here would lose every other model to one bad file while saying no more than that read does.
    /// </remarks>
    private static IReadOnlyList<string> GibsOf(string model, GameContent game) =>
        [.. BreakPiecesOf(model, game).Select(piece => PhysicsModel.GibPath(piece.Model))];

    /// <summary>The break pieces the CLIENT lists for a player's drawn model that is not a class model (B763, B766).</summary>
    /// <param name="items">The look-ahead, for the custom models and whether the demo has a ghost.</param>
    /// <param name="game">The install, for the break lists.</param>
    /// <param name="paths">The set added to.</param>
    /// <remarks>
    /// The models are the tables' (`SetCustomModel` precaches one, `tf_playerclass_shared.cpp:95-101`; the server precaches
    /// the ghosts, `tf_player.cpp:2893-2897`), but the break list is the client's: `InitPlayerGibs` builds it from the
    /// custom model (`c_tf_player.cpp:7362`), and a gibbed ghost breaks his drawn model (`CreatePlayerGibs`, `:7453-7454`).
    /// The server's own `PrecacheGibsForModel` puts a class model's pieces in the table; nothing puts these there.
    /// </remarks>
    private static void AddClientGibs(CarriedItems items, GameContent game, HashSet<string> paths)
    {
        IEnumerable<string> drawn = items.HasGhosts ? [.. items.CustomModels, PlayerProps.GhostBlu, PlayerProps.GhostRed] : items.CustomModels;

        foreach (string model in drawn)
        {
            paths.UnionWith(GibsOf(model, game));
        }
    }

    /// <summary>The break list a model's <c>.phy</c> declares, read from the install.</summary>
    /// <param name="model">The model, as the roster or a track names it.</param>
    /// <param name="game">The install the <c>.phy</c> is read from.</param>
    /// <returns>The pieces, or nothing when the model ships no break list.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Public because a corpse needs the same list at draw time and must not read it a second
    /// way.** <see cref="RagdollProps.Fill"/> takes a supplier of exactly this, and the viewer's
    /// answers it out of the frame cache — which only ever holds a model something has already
    /// DRAWN. A gibbed corpse draws no body, so its class model can be absent from that cache and
    /// the supplier then answers "no pieces" for a model that declares nine
    /// (<c>docs/memory/precache-what-the-engine-precaches.md#a-lookup-is-not-a-loader</c>). Reading
    /// the <c>.phy</c> is what the engine does — <c>PrecachePropsForModel</c> parses the collide
    /// data's key values directly — and it is cheap enough to do per model, since a <c>.phy</c>'s
    /// text is a few hundred bytes beside
    /// the megabytes of geometry the same load already paid for.
    /// </remarks>
    public static IReadOnlyList<PhysicsBreakPiece> BreakPiecesOf(string model, GameContent game) => PhysicsOf(model, game)?.BreakPieces ?? [];

    /// <summary>The pieces a model's <c>.phy</c> has it throw off while whole (<see cref="PhysicsModel.SpawnPieces"/>).</summary>
    /// <param name="model">The model.</param>
    /// <param name="game">The install the <c>.phy</c> is read from.</param>
    /// <returns>The pieces, or nothing when the model declares none.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<PhysicsBreakPiece> SpawnPiecesOf(string model, GameContent game) => PhysicsOf(model, game)?.SpawnPieces ?? [];

    private static PhysicsModel? PhysicsOf(string model, GameContent game)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(game);

        if (game.Archives.Read(Path.ChangeExtension(model, ".phy")) is not { Length: > 0 } file)
        {
            return null;
        }

        try
        {
            return PhysicsModel.Read(file);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
