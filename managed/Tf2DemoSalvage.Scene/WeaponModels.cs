using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which model is in a player's hands, from the game's own item schema.</summary>
/// <remarks>
/// **This was <c>MainForm.WeaponModelFor</c>, <c>WeaponModel</c> and <c>ItemDefinitions</c>, with
/// the two fields that cached the schema** (B188, D90). None of it is window work — it is two
/// lookups into <c>items_game.txt</c> — and none of it had a test, because reaching it meant
/// constructing a form.
///
/// **The client builds what the demo omits, which is why this exists at all.** Nothing on the wire
/// carries a weapon's model path; the demo carries an item index, and the schema turns that into a
/// model exactly as the game does.
///
/// **Two routes, and the second is needed more often than it looks.** Measured on z1800, 22 of 56
/// held weapons never send <c>m_iItemDefinitionIndex</c> at all, so the weapon's own class is used
/// to find the stock item instead. Together they answered for 56 of 56.
/// </remarks>
public sealed partial class WeaponModels : IWeaponModelFacts
{
    private readonly Func<string, byte[]?> _read;
    private readonly ILogger _render;

    private ItemSchema? _schema;
    private bool _missing;

    /// <summary>Creates a resolver over an install.</summary>
    /// <param name="read">Opens a content path, answering null when it is absent.</param>
    /// <param name="render">Where a missing schema is reported.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public WeaponModels(Func<string, byte[]?> read, ILogger render)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(render);

        _read = read;
        _render = render;
    }

    /// <summary>A resolver for a viewer with no game installed, which answers nothing.</summary>
    /// <param name="render">Where the absence is reported.</param>
    /// <returns>A resolver that always answers null.</returns>
    /// <remarks>
    /// **A real object rather than a null field** (D83), so the scene asks the same question whether
    /// or not TF2 is present.
    /// </remarks>
    public static WeaponModels None(ILogger render) => new(_ => null, render);

    /// <summary>Whether the install has a file; by its first bytes, where <see cref="GameContent"/> can ask for so little.</summary>
    public Func<string, bool> Has { get => field ?? (path => _read(path) is not null); init; }

    /// <summary>The model read in the place of one that is gone (<see cref="GameArchives.StandInFor"/>); null for every other.</summary>
    public Func<string, string?> StandIn { get; init; } = static _ => null;

    /// <summary>What <see cref="StandIn"/> has answered, for any thread: the first-person weapon asks every frame.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _standIns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The class's hands under the name the demo's view model has for them (B1041): a view model of 2007 to 2010 that held its weapon in hands of its
    /// own, and is gone, is read as the class's hands, so the weapon is a second model as it is for any of today's.
    /// </summary>
    /// <param name="viewmodel">The view model the demo names, or null.</param>
    /// <param name="hands">The class's hands, or null.</param>
    /// <returns>The view model's own name where it is read as the hands; <paramref name="hands"/> otherwise.</returns>
    public string? HandsFor(string? viewmodel, string? hands) =>
        viewmodel is { Length: > 0 } && _standIns.GetOrAdd(viewmodel, StandIn) is { } today && ViewmodelScene.AttachesToHands(today, hands)
            ? viewmodel
            : hands;

    /// <summary>What <see cref="Shipped"/> has answered, for any thread.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string, int, int), string> _shipped = [];

    /// <summary>
    /// The model a worn item draws where the demo's own name for it is of a file the install no longer has: what today's item list names for
    /// the item and class, when that is there (B1041, D303).
    /// </summary>
    /// <param name="wire">The model the demo names.</param>
    /// <param name="item">The item, or null.</param>
    /// <param name="playerClass">Its wearer's class, or null.</param>
    /// <returns>The model to draw; the demo's own when it is shipped, or when nothing better is.</returns>
    /// <remarks>
    /// Above the engine, whose client asks for the name it is given and draws `models/error.mdl`. Valve moves and renames files: the
    /// Crone's Dome of a 2013 demo is `player/items/all_class/witchhat_scout.mdl`, and today's `workshop/…/witchhat/witchhat_scout.mdl`.
    /// </remarks>
    public string Shipped(string wire, int? item, int? playerClass)
    {
        ArgumentNullException.ThrowIfNull(wire);

        return wire.Length == 0 || item is not { } definition
            ? wire
            : _shipped.GetOrAdd(
                (wire, definition, playerClass ?? 0),
                static (asked, self) =>
                    !self.Has(asked.Item1) && self.Schema()?.ModelFor(asked.Item2, asked.Item3) is { Length: > 0 } today && self.Has(today)
                        ? today
                        : asked.Item1,
                this);
    }

    /// <summary>`GetItemStyle()` of a networked item; null for an item without styles.</summary>
    private static int? StyleOf(ItemSchema schema, int item, string? weaponClass, EconAttributeWire? attributes) =>
        schema.StyleCount(item) == 0
            ? null
            : TfItemView.From(new SceneItem(0, weaponClass, item, attributes ?? NoAttributes, IsWeapon: true), schema)?.Style(schema);

    /// <summary>The model of the weapon a player is holding, or null.</summary>
    /// <param name="holder">The player, at whichever tick they were read.</param>
    /// <returns>The model path, or null when neither route answers.</returns>
    /// <remarks>
    /// Shared by the draw path and by the load set, deliberately: the set decides which models are
    /// packed and the draw path decides which is shown, so a disagreement between them is a weapon
    /// that resolves and cannot be drawn — which is exactly the failure this feature already had
    /// once, from the other direction.
    ///
    /// **No null guard, because <see cref="ScenePlayer"/> is a record STRUCT.** One was written here
    /// and the analyzer rejected it as a no-op (CA2264) — the same shape
    /// <c>docs/memory/nullable-pattern-on-a-struct-is-dead-code.md</c> records, where a guard
    /// compiles and can never fire.
    /// </remarks>
    public string? For(ScenePlayer holder) =>
        For(holder.WeaponItem, holder.WeaponClass, holder.PlayerClass, holder.Team ?? 0, holder.ActiveWeaponItem()?.Wire);

    /// <summary>
    /// The model hung on a player's hands: `GetPlayerDisplayModel( iClass, pOwner->GetTeamNumber() )` (econ_entity.cpp:1167),
    /// whose team and item style can name another than the item's own (econ_item_view.cpp:932-953, B957).
    /// </summary>
    /// <param name="weaponItem">The item definition index, when the weapon carries one.</param>
    /// <param name="weaponClass">Its entity class, for the stock route.</param>
    /// <param name="forClass">Which player class is holding it.</param>
    /// <param name="team">The holder's team.</param>
    /// <param name="attributes">The item's networked attributes, for its style; null for none.</param>
    /// <returns>As <see cref="For(int?, string?, int?)"/>.</returns>
    public string? For(int? weaponItem, string? weaponClass, int? forClass, int team, EconAttributeWire? attributes) =>
        weaponItem is { } item && Schema() is { } schema
            && schema.PlayerDisplayModel(item, forClass ?? 0, team, StyleOf(schema, item, weaponClass, attributes)) is { } named
                ? named
                : For(weaponItem, weaponClass, forClass);

    /// <summary>The display model for a weapon named by its item, its class, or both.</summary>
    /// <param name="weaponItem">The item definition index, when the weapon carries one.</param>
    /// <param name="weaponClass">Its entity class, for the stock route.</param>
    /// <param name="forClass">Which player class is holding it; models differ per class.</param>
    /// <returns>
    /// The display model; empty when the item's own answer is <c>""</c>; or <c>null</c> when neither route names one.
    /// </returns>
    /// <remarks>
    /// **Split out so the VIEWMODEL can ask about its own weapon** (B222). `DT_BaseViewModel`
    /// networks `m_hWeapon`, which is the engine's answer to what is in this hand; the player's
    /// `m_hActiveWeapon` is a reconstruction of the same thing and can disagree with it. Both routes
    /// end here, because the model itself comes from the item schema either way —
    /// `pItem->GetPlayerDisplayModel( iClass, team )`, `econ_entity.cpp:1167`.
    /// </remarks>
    public string? For(int? weaponItem, string? weaponClass, int? forClass)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'schema'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Schema() is not { } schema)
        {
            return null;
        }

        int playerClass = forClass ?? 0;

        // **The item first, because it is what the player actually equipped.** The class route only
        // knows the stock version, so preferring it would draw a stock rocket launcher for every
        // unusual and reskin in the game.
        //
        // **An item whose `model_player` is "" has answered too** (B105): `CTFWeaponBase::GetWorldModel` hands back
        // `GetPlayerDisplayModel` as it is for any valid item and reaches the script only for an invalid one
        // (`tf_weaponbase.cpp:681-701`), so the class route — the stand-in for that script — is not asked.
        if (weaponItem is { } item &&
            schema.ModelFor(item, playerClass) is { } named)
        {
            return named;
        }

        if (weaponClass is null)
        {
            return null;
        }

        foreach (string candidate in WeaponScriptName.Candidates(weaponClass, forClass))
        {
            if (schema.ModelForClass(candidate, playerClass) is { Length: > 0 } stock)
            {
                return stock;
            }
        }

        return null;
    }

    /// <summary>The model an item names for its weapon in the WORLD — `model_world` — or null when it names none.</summary>
    /// <param name="item">The item definition index.</param>
    /// <returns>The path; empty for an item's own <c>""</c>; null when the item declares none or no game is installed.</returns>
    /// <remarks>
    /// **`CEconItemView::GetWorldDisplayModel` (econ_item_view.cpp:1034-1041), which `CTFWeaponBase::GetWorldModel` asks
    /// before `GetPlayerDisplayModel`** (tf_weaponbase.cpp:686-687; <see cref="WeaponWorldModel"/>). One string per item, no
    /// class or team. Asked here for the load set; the viewmodel keeps <see cref="For(ScenePlayer)"/> (econ_entity.cpp:1167).
    /// </remarks>
    public string? WorldDisplayModel(int item) => Schema()?.WorldDisplayModel(item);

    /// <summary>
    /// The TF2VRH's `GetPlayerDisplayModelAlt( iClass )`: `CTFWearable::GetWorldModelIndex` asks it only of the item named
    /// "The TF2VRH" (`tf_item_wearable.cpp:457-471`); null for any other item or no schema.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="playerClass">The wearer's class.</param>
    /// <returns>The alternate model, or null.</returns>
    public string? VrHeadsetModel(int item, int playerClass) =>
        Schema() is { } schema && schema.ItemDefinitionIndex(VrHeadsetName) == item
            ? schema.PlayerDisplayModelAlt(item, playerClass)
            : null;

    /// <summary>`CSchemaItemDefHandle pItemDef_OculusRiftHeadset( "The TF2VRH" )` (tf_item_wearable.cpp:458).</summary>
    private const string VrHeadsetName = "The TF2VRH";

    /// <summary>`GetWorldModel()` of a TF weapon's client class: the model it sets over its wire model (B873).</summary>
    /// <param name="question">The weapon and its owner.</param>
    /// <returns>The answer; null when this install cannot give one.</returns>
    /// <remarks>
    /// **`CPasstimeGun`** (tf_weapon_passtime_gun.cpp:842-849): the Halloween ball while `IsHolidayActive( kHoliday_Halloween )`,
    /// else `tf_passtime_ball_model`, a replicated cvar (`passtime_convars.cpp:10-19`) — the demo's value, or its default.
    /// **`C_TFWeaponBuilder`** (c_tf_weapon_builder.cpp:406-419): the object's `Playermodel` for a player-owned builder of a
    /// valid type; `C_TFWeaponSapper` skips it (`:456-460`). **Otherwise `CTFWeaponBase::GetWorldModel`** (tf_weaponbase.cpp:
    /// 681-701): a valid item's `GetWorldDisplayModel()`, else `GetPlayerDisplayModel( iClass, iTeam )` — the team and the
    /// item's style decide a styled item's model (econ_item_view.cpp:924-970) — NULL included, which the script never
    /// replaces; an invalid item reaches the script's `playermodel`.
    ///
    /// **Valid is `m_bInitialized`** (`CEconItemView::IsValid()`, econ_item_view.h:217, networked :189/:202 — B873 review 3,
    /// item 4), not "this install defines it": a valid item the schema lacks has no static data, so `GetWorldDisplayModel()`
    /// and `GetPlayerDisplayModel()` both return NULL (econ_item_view.cpp:1034-1041, :925-927) and the model is NULL, -1.
    /// </remarks>
    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);

        if (string.Equals(question.WeaponClass, PasstimeGunClass, StringComparison.Ordinal))
        {
            return new WeaponModelAnswer(
                TfHolidays.IsHalloweenActive(question.ServerConVar, question.MapHolidayType, Clock())
                    ? HalloweenBallModel
                    : question.ServerConVar(PasstimeBallModelConVar) ?? PasstimeBallModel,
                FromScript: false);
        }

        if (string.Equals(question.WeaponClass, BuilderClass, StringComparison.Ordinal) && BuiltObject(question) is { } built)
        {
            return ObjectModels(built) is { } objects ? new WeaponModelAnswer(objects.PlayerModel, FromScript: false) : null;
        }

        if (question.ItemValid)
        {
            if (Schema() is not { } schema)
            {
                return null;
            }

            if (question.Item is not { } item || !schema.HasDefinition(item))
            {
                return new WeaponModelAnswer(null, FromScript: false, Undefined: true);
            }

            int? style = StyleOf(schema, item, question.WeaponClass, question.Attributes);

            return new WeaponModelAnswer(
                schema.WorldDisplayModel(item)
                    ?? schema.PlayerDisplayModel(item, question.OwnerClass ?? 0, question.OwnerTeam, style),
                FromScript: false);
        }

        string? script;

        lock (_scriptsLock)
        {
            script = question.WeaponClass is { } weaponClass ? Scripts.ScriptWorldModel(weaponClass, question.OwnerClass) : null;
        }

        return script is null ? null : new WeaponModelAnswer(script, FromScript: true);
    }

    /// <summary>
    /// `GetViewModel( 0 )` of a builder or a sapper at its creation, which `C_TFWeaponBuilder::PostDataUpdate` indexes into
    /// `m_iViewModelIndex` (c_tf_weapon_builder.cpp:175-190, B873 reviews 2-3).
    /// </summary>
    /// <param name="question">The weapon and its owner at creation.</param>
    /// <returns>The name; null when the install cannot say, or for any other class.</returns>
    /// <remarks>
    /// `C_TFWeaponBuilder::GetViewModel` (`:385-401`): no player owner → `CTFWeaponBase::GetViewModel`; a valid object type
    /// → its `UseItemInfo` ? `CTFWeaponBase::GetViewModel` : its `Viewmodel`; an invalid type → `CTFWeaponBase::GetViewModel`.
    /// `C_TFWeaponSapper::GetViewModel` (`:447-451`) is always `CTFWeaponBase::GetViewModel`.
    /// </remarks>
    public string? CreatedViewModel(WeaponModelQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);

        if (string.Equals(question.WeaponClass, SapperClass, StringComparison.Ordinal))
        {
            return BaseViewModel(question);
        }

        if (!string.Equals(question.WeaponClass, BuilderClass, StringComparison.Ordinal))
        {
            return null;
        }

        if (BuiltObject(question) is not { } built)
        {
            return BaseViewModel(question);
        }

        return ObjectModels(built) switch
        {
            null => null,
            { UseItemInfo: true } => BaseViewModel(question),
            { } objects => objects.ViewModel,
        };
    }

    /// <summary>
    /// `CTFWeaponBase::GetViewModel( 0 )` (tf_weaponbase.cpp:649-676): with a player owner and a valid item that attaches to
    /// hands, the class's hand model — the Gunslinger's arms when `wrench_builds_minisentry` hooks nonzero on him; else the
    /// script's `viewmodel`, which is also `CBaseCombatWeapon::GetViewModel()` for no player owner.
    /// </summary>
    private string? BaseViewModel(WeaponModelQuestion question)
    {
        if (question.OwnerClass is { } playerClass && question.ItemValid && question.Item is { } item
            && Schema() is { } schema && schema.HasDefinition(item) && schema.AttachesToHands(item))
        {
            // `CALL_ATTRIB_HOOK_FLOAT_ON_OTHER` into an int: the float, truncated.
            int handIndex = (int)AttributeHook(MiniSentryAttribute, 0f, question.OwnerSources ?? []);

            return handIndex == 0 ? Hands?.Invoke(playerClass) : GunslingerArms;
        }

        lock (_scriptsLock)
        {
            return question.WeaponClass is { } weaponClass ? Scripts.ScriptViewModel(weaponClass, question.OwnerClass) : null;
        }
    }

    /// <inheritdoc/>
    public string? TauntProp(int tauntItem, int playerClass) => Schema()?.TauntProp(tauntItem, playerClass);

    /// <inheritdoc/>
    /// <remarks>Each item's list is `IterateAttributes` (<see cref="EconAttributes.Iterate"/>), as <see cref="AttributeHooks"/> walks it.</remarks>
    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        if (Schema() is not { } schema)
        {
            return value;
        }

        foreach (AttributeSource source in sources)
        {
            if (source.Own is { } own)
            {
                value = schema.Apply(own, attributeClass, value);
                continue;
            }

            IReadOnlyList<EconAttributeValue> definitionAttributes =
                source.Item is { } definition ? schema.DefinitionAttributesFor(definition) : [];

            value = schema.Apply(
                EconAttributes.Iterate(
                    source.Wire?.Local ?? [],
                    source.Wire?.NetworkedForDemos ?? [],
                    source.Wire?.HasValidItemId ?? false,
                    definitionAttributes),
                attributeClass,
                value);
        }

        return value;
    }

    /// <inheritdoc/>
    /// <remarks>On <see cref="Clock"/>, the watcher's clock, as `TFGameRules()->IsHolidayActive` reads it (B873 review 5, item 2).</remarks>
    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) =>
        TfHolidays.IsHalloweenOrFullMoonActive(serverConVar, mapHolidayType, Clock());

    /// <inheritdoc/>
    public int LoadoutSlot(int item, int playerClass) => Schema()?.LoadoutSlot(item, playerClass) ?? ItemSchema.LoadoutSlotPrimary;

    /// <inheritdoc/>
    public string? EyeGlow(int effect, int count, int team) => Schema()?.EyeGlow(effect, count, team);

    /// <summary>A class's first-person hands (`GetHandModelName( 0 )`), from its class script; null without one.</summary>
    public Func<int, string?>? Hands { get; init; }

    /// <summary>
    /// The watcher's clock for the calendar half of a holiday (`TfHolidays.WatcherClock`), injected so no answer — and no
    /// test — depends on the day it runs (B873 review 4, item 10).
    /// </summary>
    public Func<DateTime> Clock { get; init; } = () => TfHolidays.WatcherClock;

    /// <summary>
    /// `g_HACK_GunslingerEngineerArmsOverride` (tf_playerclass_shared.cpp:159), spelt as the engine spells it — BACKSLASHES
    /// (B873 review 4, item 4).
    /// </summary>
    /// <remarks>
    /// The caller indexes it with `modelinfo->GetModelIndex`, and that lookup normalises no slash: `CModelInfoClient::GetModelIndex`
    /// (`engine.dll` x64, PE stamp `0x6ac41507`, `0x1801ca310`) asks the model precache's `FindStringIndex`
    /// (`CNetworkStringTable` vtable slot 12, `0x1801e6fb0`) → `CNetworkStringDict::Find` (`0x1801e6e00`): an FNV-1a hash
    /// over ASCII-lowercased bytes and a `V_stricmp` (`0x180282b10`) — case-insensitive, slash-sensitive (`'/' | 0x20` is
    /// `0x2f`, `'\\' | 0x20` is `0x7c`). Read from the decompile and disassembly, 2026-11-27. And the server precaches this
    /// very string (`CTFRobotArm`), so the precache holds it with backslashes — measured: the 2013 SourceTV specimen's table
    /// carries `models\weapons\c_models\c_engineer_gunslinger.mdl` and no forward-slashed spelling (`precache-head`).
    /// </remarks>
    private const string GunslingerArms = @"models\weapons\c_models\c_engineer_gunslinger.mdl";

    private const string MiniSentryAttribute = "wrench_builds_minisentry";

    private const string SapperClass = "CTFWeaponSapper";

    /// <summary>A builder's object, when `GetPlayerOwner()` is a player and `m_iObjectType != BUILDER_INVALID_OBJECT`.</summary>
    private static int? BuiltObject(WeaponModelQuestion question) =>
        question.OwnerClass is not null && question.ObjectType is { } type && type != BuilderInvalidObject ? type : null;

    private (string ViewModel, string PlayerModel, bool UseItemInfo)? ObjectModels(int objectType)
    {
        lock (_scriptsLock)
        {
            return Scripts.ObjectModels(objectType);
        }
    }

    /// <summary>`GetTFWpnData().m_iWeaponType` of a weapon (<see cref="TfWeaponData.WeaponType"/>); null with no script.</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it.</param>
    /// <returns>A `TF_WPN_TYPE_*`, or null.</returns>
    public int? WeaponType(string serverClass, int? playerClass)
    {
        lock (_scriptsLock)
        {
            return Scripts.WeaponType(serverClass, playerClass);
        }
    }

    /// <summary>`GetTFWpnData().m_bHasTeamSkins_Viewmodel` of a weapon (<see cref="TfWeaponData.HasTeamSkinsViewmodel"/>).</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it.</param>
    /// <returns>Whether its view model has a skin for each team.</returns>
    public bool HasTeamSkinsViewmodel(string serverClass, int? playerClass)
    {
        lock (_scriptsLock)
        {
            return Scripts.HasTeamSkinsViewmodel(serverClass, playerClass);
        }
    }

    /// <summary>The weapon and object scripts, read through the same files as the schema.</summary>
    private TfWeaponData Scripts => _scripts ??= new TfWeaponData(_read);

    private TfWeaponData? _scripts;

    /// <summary>Guards <see cref="Scripts"/>, whose caches are plain dictionaries, against two decodes at once.</summary>
    private readonly System.Threading.Lock _scriptsLock = new();

    private static readonly EconAttributeWire NoAttributes = new([], [], HasValidItemId: false);

    /// <summary>`C_TFWeaponBuilder`'s server class.</summary>
    private const string BuilderClass = "CTFWeaponBuilder";

    /// <summary>`BUILDER_INVALID_OBJECT` (tf_shareddefs.h:1558-1562).</summary>
    private const int BuilderInvalidObject = 255;

    /// <summary>`CPasstimeGun`'s server class.</summary>
    private const string PasstimeGunClass = "CPasstimeGun";

    /// <summary>`tf_passtime_ball_model`'s name.</summary>
    private const string PasstimeBallModelConVar = "tf_passtime_ball_model";

    /// <summary>`tf_passtime_ball_model`'s default (passtime_convars.cpp:19).</summary>
    private const string PasstimeBallModel = "models/passtime/ball/passtime_ball.mdl";

    /// <summary>`kHalloweenBallModel` (tf_weapon_passtime_gun.cpp:59).</summary>
    private const string HalloweenBallModel = "models/passtime/ball/passtime_ball_halloween.mdl";

    /// <summary>Every weapon model any player holds at any point in a demo.</summary>
    /// <remarks>
    /// **Resolved up front for the same reason the class models are.** A player switches weapon
    /// constantly, and a set built from what is held right now is missing whatever they draw next —
    /// which does not fail loudly, it just leaves an empty hand.
    ///
    /// **Distinct PAIRS rather than distinct players**, so a whole match resolves to a few dozen
    /// models rather than one lookup per player per frame.
    ///
    /// Shares <see cref="For(ScenePlayer)"/> with the draw path deliberately: the set decides which models are
    /// packed and the draw path decides which is shown, so a disagreement between them is a weapon
    /// that resolves and cannot be drawn.
    /// </remarks>
    /// <summary>An entity's attributes, resolved exactly as <c>IterateAttributes</c> resolves.</summary>
    /// <param name="prop">The prop, whose <see cref="SceneProp.Econ"/> is the wire's half.</param>
    /// <returns>First-writer-wins per definition: local, then demos-or-definition.</returns>
    /// <remarks>
    /// The wire's two lists and the item-id gate come from the recording; branch 4 — the item
    /// definition's own attributes — comes from `items_game.txt` here, which is why the resolution
    /// completes in this layer rather than in Core (B234). Asked per placed prop per frame, so it is a walk that allocates
    /// nothing rather than a list (B599).
    /// </remarks>
    public ResolvedAttributes AttributesFor(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        return ResolveAttributes(prop.ItemDefinitionIndex, prop.Econ);
    }

    /// <summary><see cref="AttributesFor(SceneProp)"/> over an item index and wire, for a walk over tracks.</summary>
    private ResolvedAttributes ResolveAttributes(int? item, EconAttributeWire? econ)
    {
        IReadOnlyList<EconAttributeValue> definition =
            item is { } index && Schema() is { } schema
                ? schema.DefinitionAttributesFor(index)
                : [];

        return EconAttributes.Iterate(
            econ?.Local ?? [],
            econ?.NetworkedForDemos ?? [],
            econ?.HasValidItemId ?? false,
            definition);
    }

    /// <summary>Whether this item is festivized — <c>CALL_ATTRIB_HOOK_INT( …, is_festivized )</c>.</summary>
    /// <remarks>
    /// **The index comes from the schema's own name bridge, not a constant** — 2053 today, but a
    /// hook is spelled by name in the engine and a hardcoded number would survive a renumbering
    /// silently. Measured on `tf2-2026-pub-pov-clean`: attribute 2053 appears 220 times, on the
    /// same mediguns B244 fixed, so this gate opening is what puts `c_medigun_festivizer.mdl` on
    /// them.
    /// </remarks>
    public bool IsFestivized(SceneProp prop)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'festivized'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Schema()?.AttributeDefinitionIndex("is_festivized") is not { } festivized)
        {
            return false;
        }

        foreach (EconAttributeValue attribute in AttributesFor(prop))
        {
            if (attribute.DefinitionIndex == festivized)
            {
                return attribute.RawBits != 0;
            }
        }

        return false;
    }

    /// <summary>The colour this item is painted, or null when it carries no paint (B330).</summary>
    /// <param name="prop">The prop, whose econ attributes carry the paint.</param>
    /// <param name="team">Its team, which chooses between a two-tone paint's two colours.</param>
    /// <param name="spellTime">The time a Halloween paint spell shows at, as <see cref="ItemPaint.Packed"/>'s; null while it is no Halloween.</param>
    /// <returns>Three channels in 0..1, or null for an unpainted item.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **The value half of TF2's `ItemTintColor` proxy**, resolved through the same
    /// <see cref="AttributesFor"/> every other attribute question uses so the four branches of
    /// `IterateAttributes` cannot be applied differently here. The arithmetic — the old-team
    /// sentinel, the alt fallback, the branch order, the float-to-integer conversion — is
    /// <see cref="ItemPaint"/>, with its citations.
    ///
    /// **`bAltColor` is BLU**, per `pEntity->GetTeam()->GetTeamNumber() == TF_TEAM_BLUE`
    /// (`econ_wearable.cpp:521-524`). A prop with no team takes the primary, which is what the
    /// engine's `kEconItemFlagClient_ForceBlueTeam` fallback resolves to for anything this project
    /// draws.
    /// </remarks>
    public (float Red, float Green, float Blue)? PaintFor(SceneProp prop, int? team, float? spellTime = null)
    {
        ArgumentNullException.ThrowIfNull(prop);

        // Stryker disable once : a mutant that empties the guard body leaves 'schema'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Schema() is not { } schema)
        {
            return null;
        }

        // **An item with no primary paint, and no spell while one shows, is unpainted** — `ItemPaint.Packed` answers null before it reads anything else
        // — so the dictionary is built only for the few items that carry one (B599: it was built per prop per frame).
        // A corpse's copy of a hat asks the item it was given, for its own `m_iTeamNum` (`c_tf_player.cpp:10229`, `:10238`).
        (ResolvedAttributes attributes, team) = prop.GibItem is { } gib
            ? (ResolveAttributes(gib.DefinitionIndex, gib.Econ), prop.TeamNumber)
            : (AttributesFor(prop), team);

        bool painted = schema.AttributeDefinitionIndex(ItemPaint.PaintAttribute) is { } paint && Carries(attributes, paint);
        bool spelled = spellTime is not null && schema.AttributeDefinitionIndex(ItemPaint.SpellAttribute) is { } spell && Carries(attributes, spell);

        if (!painted && !spelled)
        {
            return null;
        }

        Dictionary<int, EconAttributeValue> byDefinition = [];

        // **The first of a definition, not the last** (B612 review): `FindAttribute`'s typed iterator stops at the first
        // match, "we're only going to find at most one attribute per definition and stop looking after we've found the
        // first" (`econ_item_interface.h:320-337`), and the walk now lets a definition through twice, as the engine's does.
        foreach (EconAttributeValue attribute in attributes)
        {
            byDefinition.TryAdd(attribute.DefinitionIndex, attribute);
        }

        return ItemPaint.Tint(byDefinition, schema, alternate: team == SceneTeams.Blu, spellTime);
    }

    private static bool Carries(ResolvedAttributes attributes, int definition)
    {
        foreach (EconAttributeValue attribute in attributes)
        {
            if (attribute.DefinitionIndex == definition)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What hangs on an entity's item as it is drawn: `CEconEntity::DrawModel`, a view model's, or `CTFDroppedWeapon`'s own.</summary>
    /// <param name="prop">The entity.</param>
    /// <param name="team">Its owner's team, or null when it is not known.</param>
    /// <param name="seen">The vision filter over its festive lights (<see cref="AttachmentsFor"/>), which a view model and a dropped weapon have not.</param>
    /// <returns>Model paths.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **A dropped weapon has any for an item with an id alone** (tf_dropped_weapon.cpp:153-256, B1375): stock weapons have none to show, so it tells for
    /// what a server's script made. Its team is the item's own (:215).
    /// </remarks>
    public IReadOnlyList<string> AttachmentsOf(SceneProp prop, int? team, Func<string, string?>? seen)
    {
        ArgumentNullException.ThrowIfNull(prop);

        if (prop.ClassName == "CTFDroppedWeapon")
        {
            return prop.Econ is { HasValidItemId: true }
                ? AttachmentsFor(prop.ItemDefinitionIndex, prop.ItemTeam, IsFestivized(prop), AttachedModel.WorldModel)
                : [];
        }

        // `kAttachedModelDisplayFlag_ViewModel` (`tf_viewmodel.cpp:304`) or `WorldModel` (B252).
        return prop.FirstPerson
            ? AttachmentsFor(prop.ItemDefinitionIndex, team, IsFestivized(prop), AttachedModel.ViewModel)
            : AttachmentsFor(prop.ItemDefinitionIndex, team, IsFestivized(prop), AttachedModel.WorldModel, seen);
    }

    /// <summary>The extra models an item hangs on itself, for the team holding it.</summary>
    /// <param name="item">Its <c>m_iItemDefinitionIndex</c>, or null when the demo names none.</param>
    /// <param name="team">The owner's team, or null when it is not known.</param>
    /// <param name="festivized">Whether the item carries <c>is_festivized</c> — see <see cref="IsFestivized"/>.</param>
    /// <param name="displayFlagMask">
    /// Which view is drawing — <see cref="AttachedModel.WorldModel"/> or
    /// <see cref="AttachedModel.ViewModel"/> — matched against each entry's
    /// <c>model_display_flags</c> exactly as <c>DrawEconEntityAttachedModels</c> masks them (B252).
    /// </param>
    /// <returns>Model paths, in schema order. Empty for an item that declares none.</returns>
    /// <remarks>
    /// **`CEconEntity::UpdateAttachmentModels` (`econ_entity.cpp:1078`)**, which walks
    /// `GetNumAttachedModels( GetTeamNumber() )` and appends each entry's model. Measured on the
    /// shipped schema: 325 item definitions carry at least one, from 29 blocks — prefabs are the
    /// multiplier, so counting blocks understates the reach by an order of magnitude.
    ///
    /// **The festive gate is `CALL_ATTRIB_HOOK_INT( iFestivized, is_festivized )`**
    /// (`econ_entity.cpp:1109`), which <see cref="IsFestivized"/> now answers from the decoded
    /// attributes (B234). It spent a day hardcoded shut, with the reason recorded here: 314
    /// festive entries against 42 plain means an open gate without the attribute decorates the
    /// whole game for Christmas.
    /// </remarks>
    /// <param name="translate">
    /// The vision filter over a festive entry, null for a name no table of the demo's holds (`GetModelIndex` -1): of an item drawn in the world
    /// (econ_entity.cpp:1119-1122, 2026-12 SDK, B1372). Null for none, as on the view model.
    /// </param>
    public IReadOnlyList<string> AttachmentsFor(
        int? item, int? team, bool festivized, int displayFlagMask, Func<string, string?>? translate = null)
    {
        // Stryker disable all : a mutant that empties the guard body leaves 'definition' and
        // 'schema' unassigned below (CS0165), and Safe Mode then drops every mutation in this
        // method — B410.
        if (item is not { } definition || Schema() is not { } schema)
        {
            return [];
        }

        // Stryker restore all

        List<string> models = [];

        foreach (AttachedModel attached in
            schema.AttachedModelsFor(definition, team, festivized))
        {
            // `(m_iModelDisplayFlags & iMatchDisplayFlags)` — the draw's own test, verbatim. An
            // entry that names neither bit of the mask belongs to the other view.
            if ((attached.DisplayFlags & displayFlagMask) != 0 &&
                (attached.Festive && translate is not null ? translate(attached.Model) : attached.Model) is { } model)
            {
                models.Add(model);
            }
        }

        return models;
    }

    /// <summary>Every attachment model the given items could ever show, for packing, over D287's look-ahead.</summary>
    /// <param name="items">Each entity class and the item it carried (<c>ItemLookAhead.Collect</c>).</param>
    /// <returns>Model paths, both teams.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <remarks>
    /// **Both teams, because a prop's owner can change sides** and geometry is loaded once before
    /// the first frame — the engine treats a mid-play load as a programming error (D86), so the
    /// packing set is deliberately wider than any single moment needs. The whole-demo overload this replaced was deleted
    /// once production read the pairs (D180).
    /// </remarks>
    public IEnumerable<string> AllAttachmentsIn(IEnumerable<(string ClassName, int Item)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return ResolveAttachments(items);
    }

    /// <summary>Every model an ITEM names for itself, for packing (B379), over D287's look-ahead.</summary>
    /// <param name="items">Each entity class and the item it carried (<c>ItemLookAhead.Collect</c>).</param>
    /// <returns>Distinct model paths, every class.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <remarks>
    /// **The walk that was missing, and it is the one that draws the hats.**
    /// <see cref="AllIn"/> resolves what a player HOLDS, from the active weapon on each frame's
    /// roster; <see cref="AllAttachmentsIn"/> resolves an item's <c>attached_models</c>. Neither
    /// resolves an item's own <c>model_player</c>, which a weapon's client class sets over whatever the wire named
    /// (<see cref="WeaponWorldModel"/>, `tf_weaponbase.cpp:3597-3607`).
    ///
    /// So the drawn prop names a model no TRACK ever named, `DemoModels.Needed` walks tracks, and
    /// the loader was never asked for it. `MapAssets.Geometry` is a dictionary lookup rather than a
    /// loader (`docs/memory/precache-what-the-engine-precaches.md#a-lookup-is-not-a-loader`), so the
    /// miss is silent and the asset load still reports `MISSING 0` — measured on
    /// `20130518_0313_cp_granary_blu_blu`, a clean load report of 166 models beside THIRTEEN cosmetics
    /// a frame packing no batches at all.
    ///
    /// **Every class and both teams, because this is the packing set.** A worn item's model differs
    /// per class (`model_player_per_class`) and the wearer's class is a per-tick fact, so a set
    /// built from who wears what right now is missing whatever they switch to — the same argument
    /// <see cref="AllAttachmentsIn"/> already makes for teams, one axis wider. Nine classes and two
    /// teams over the demo's distinct items is a bounded product, resolved once before playback.
    /// </remarks>
    public IEnumerable<string> AllWornIn(IEnumerable<(string ClassName, int Item)> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return ResolveWorn(items);
    }

    /// <summary>The worn walk, once the argument is known good.</summary>
    private IEnumerable<string> ResolveWorn(IEnumerable<(string ClassName, int Item)> items)
    {
        if (Schema() is null)
        {
            yield break;
        }

        // Keyed on the pair, not the item: `For` falls back to the class's stock route when the item names nothing, so one
        // item carried by two classes (65535 on `CTFWearable` and `CTFWearableVM`) can name two models.
        HashSet<(string, int)> asked = [];
        HashSet<string> named = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string className, int item) in items)
        {
            if (!asked.Add((className, item)))
            {
                continue;
            }

            // **The track's own class name travels with the item**, because `For` takes both and
            // falls back to the stock route when the item names nothing, as the view model's does.
            for (int playerClass = 0; playerClass <= Classes; playerClass++)
            {
                if (For(item, className, playerClass) is { Length: > 0 } model &&
                    named.Add(model))
                {
                    yield return model;
                }

                // The TF2VRH's "on" model, which the server registers beside the worn one (econ_entity.cpp:422-426)
                // and the client draws while its wearer uses a headset (tf_item_wearable.cpp:457-471).
                if (VrHeadsetModel(item, playerClass) is { Length: > 0 } headset && named.Add(headset))
                {
                    yield return headset;
                }
            }

            // **And its `model_world`, which a held weapon draws instead** (`CTFWeaponBase::GetWorldModel`,
            // tf_weaponbase.cpp:686-687) and no track need name: an attach-to-hands weapon sending no world index carries
            // only its carrier's arms (B105).
            if (WorldDisplayModel(item) is { Length: > 0 } world && named.Add(world))
            {
                yield return world;
            }
        }
    }

    /// <summary>
    /// The models a held weapon takes that neither its item's plain answer nor the wire names (B957): a styled weapon's, a taunt
    /// item's prop (tf_weaponbase.cpp:3567-3595), the Caber's own two (tf_weapon_bottle.cpp:322-339), and a builder's objects'
    /// (c_tf_weapon_builder.cpp:406-419).
    /// </summary>
    /// <param name="items">D287's look-ahead.</param>
    /// <returns>Distinct model paths.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    public HashSet<string> AllHeldBesides(CarriedItems items)
    {
        ArgumentNullException.ThrowIfNull(items);

        HashSet<string> named = new(items.CaberModels, StringComparer.OrdinalIgnoreCase);

        void Name(string? model)
        {
            if (model is { Length: > 0 })
            {
                named.Add(model);
            }
        }

        if (Schema() is not { } schema)
        {
            return named;
        }

        // A wearable's style is on the wire already, chosen by the server (`CarriedItems.WireModels`).
        foreach ((int item, EconAttributeWire wire) in items.ItemWires)
        {
            if (schema.IsAWearable(item) || StyleOf(schema, item, null, wire) is not { } style)
            {
                continue;
            }

            for (int playerClass = 0; playerClass <= Classes; playerClass++)
            {
                foreach (int team in Teams)
                {
                    Name(schema.PlayerDisplayModel(item, playerClass, team, style));
                }
            }
        }

        foreach ((int taunt, int playerClass) in items.TauntItems)
        {
            Name(schema.TauntProp(taunt, playerClass));
        }

        if (items.Holds(BuilderClass))
        {
            for (int built = 0; built < ObjectTypes; built++)
            {
                Name(ObjectModels(built)?.PlayerModel);
            }
        }

        return named;
    }

    /// <summary>`OBJ_LAST` (tf_shareddefs.h): the dispenser, the teleporter, the sentry gun and the sapper.</summary>
    private const int ObjectTypes = 4;

    /// <summary>The highest player class index, so a per-class model is asked for on each.</summary>
    /// <remarks>
    /// Nine playing classes, numbered from one, with zero meaning "no class known" — which
    /// <see cref="For(int?, string?, int?)"/> already accepts and which a prop whose owner is not on
    /// this moment's roster resolves as.
    /// </remarks>
    private const int Classes = 9;

    /// <summary>The attachment walk, once the argument is known good.</summary>
    private IEnumerable<string> ResolveAttachments(IEnumerable<(string ClassName, int Item)> items)
    {
        if (Schema() is null)
        {
            yield break;
        }

        HashSet<int> asked = [];

        foreach ((string _, int item) in items)
        {
            if (!asked.Add(item))
            {
                continue;
            }

            foreach (int team in Teams)
            {
                // Festive included unconditionally HERE: this is the packing set, geometry loads
                // once before the first frame, and whether an instance is festivized is a per-tick
                // draw decision the pack must be a superset of.
                foreach (string model in AttachmentsFor(
                    item, team, festivized: true, AttachedModel.MaskAll))
                {
                    yield return model;

                    // And what the vision filter may make of it, which the glasses decide on the way.
                    foreach (int vision in (int[])[0, VisionModels.PyroFlag])
                    {
                        if (VisionModels.ForWeapon(model, vision) is { } seen && !string.Equals(seen, model, StringComparison.Ordinal))
                        {
                            yield return seen;
                        }
                    }
                }
            }
        }
    }

    /// <summary>The two playing teams, so a per-team block is packed for either side.</summary>
    private static readonly int[] Teams = [2, 3];

    /// <summary>Every weapon model any player holds at any point in a demo.</summary>
    /// <param name="items">D287's look-ahead, whose entity pass read every weapon in hand (<see cref="CarriedItems.HeldWeapons"/>).</param>
    /// <returns>Distinct model paths.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    public IEnumerable<string> AllIn(CarriedItems items)
    {
        // **Checked here rather than in the iterator below, which is not a style rule.** An
        // iterator's body does not run until something enumerates it, so a guard inside one throws
        // at the `foreach` rather than at the call — pointing at the consumer instead of the caller
        // that passed null.
        ArgumentNullException.ThrowIfNull(items);

        return Resolve(items);
    }

    /// <summary>The resolve itself, once the argument is known good.</summary>
    private IEnumerable<string> Resolve(CarriedItems items)
    {
        foreach ((int? item, string? weaponClass, int playerClass) in items.HeldWeapons)
        {
            if (For(item, weaponClass, playerClass) is { Length: > 0 } model)
            {
                yield return model;
            }
        }
    }

    /// <summary>TF2's item schema, read from the installed game once.</summary>
    /// <remarks>
    /// Null when the game is not installed or the file is not where it should be, which is the same
    /// condition every other asset lookup here already tolerates — the viewer draws what it can find
    /// and says what it could not.
    /// </remarks>
    /// <summary>The econ item schema, read on first use, or null when the install has none.</summary>
    /// <remarks>
    /// **Published because a corpse's cosmetics need the same two facts a weapon does** (B324): an
    /// item's `drop_type` decides whether it stays on the body or becomes a falling gib, and its
    /// loadout slot decides whether a decapitation takes it. Both live in `items_game.txt`, which is
    /// eight megabytes — reading it a second time for the ragdoll path would be the same file parsed
    /// twice per demo.
    ///
    /// **Reading this is a WRITE the first time**, since the parse is lazy
    /// (`docs/memory/a-lazy-cache-makes-reading-a-write.md`). That is the existing shape of this
    /// class rather than something introduced here, and the flag beside it means the eight-megabyte
    /// read is attempted once whether it succeeds or not.
    /// </remarks>
    public ItemSchema? Items => Schema();

    private PaintKitDefinitions? _paintKits;
    private bool _paintKitsRead;
    private readonly System.Threading.Lock _paintKitsLock = new();

    /// <summary>
    /// The paint kit definitions of `proto_defs.vpd` (B754), read once on first use as the schema is; null when the game
    /// has none, which names a painted weapon without its kit.
    /// </summary>
    public PaintKitDefinitions? PaintKits
    {
        get
        {
            // Locked, with the flag set after the value: the map load reads this on a worker while the HUD asks on the
            // main thread, and a reader seeing the flag first would take a null for the whole demo.
            lock (_paintKitsLock)
            {
                if (!_paintKitsRead)
                {
                    _paintKits = _read(PaintKitDefinitions.FilePath) is { } bytes ? PaintKitDefinitions.Read(bytes) : null;
                    _paintKitsRead = true;
                }

                return _paintKits;
            }
        }
    }

    /// <remarks>
    /// **Locked** (B873 review 1): the decode worker asks it through the model facts while the map load and the main thread
    /// ask it too, and an unsynchronized first read could parse the schema twice or hand one caller a null before the
    /// other set `_missing`. `ItemSchema` is immutable once read; its one lazy index is `LazyInitializer`'s.
    /// </remarks>
    private ItemSchema? Schema()
    {
        lock (_schemaLock)
        {
            if (_schema is not null || _missing)
            {
                return _schema;
            }

            if (_read(SchemaPath) is not { } bytes)
            {
                // Recorded so the eight-megabyte read is not attempted every frame, and reported once so
                // a viewer with no weapons in hand says why.
                _missing = true;
                _render.LogWarning(
                    "{Message}", "no items_game.txt, so no weapon models in first person");

                return null;
            }

            _schema = ItemSchema.Read(bytes);
            _render.LogInformation("{Message}", "item schema read");

            return _schema;
        }
    }

    private readonly System.Threading.Lock _schemaLock = new();

    /// <summary>Where the game keeps its item definitions.</summary>
    private const string SchemaPath = "scripts/items/items_game.txt";
}
