using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene;

/// <summary>A war painted item drawn in its paint (B754): the material it is forced to, and the composite its proxy binds.</summary>
public sealed partial class WeaponModels
{
    /// <summary>`TEAM_UNASSIGNED`, which the proxy composites as red (c_tf_player.cpp:3654).</summary>
    private const int Unassigned = 0;

    private const int Red = 2;

    private readonly Dictionary<(uint Kit, int Item, int Wear), PaintKitNode?> _recipes = [];

    /// <summary>
    /// The material this item's model is drawn with in place of its own, or null: `CEconEntity::OnDataChanged`'s
    /// `m_MaterialOverrides[ team ]` (econ_entity.cpp:1046-1056), read back by `GetEconWeaponMaterialOverride(
    /// GetTeamNumber() )` for the world model (c_baseanimating.cpp:3430) and by `DrawOverriddenViewmodel` for the view
    /// model (econ_entity.cpp:1903-1912).
    /// </summary>
    /// <param name="prop">The item's prop.</param>
    /// <param name="team">The entity's team, which picks the definition's visuals block.</param>
    /// <returns>A VMT path with its extension, as the override table keys it, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **The paint kit's material stomps every team's** ("if we have paintkit material override, stomp all material
    /// override", :1045); without one, the definition's `material_override` for the team.
    ///
    /// *Not reproduced, and why:* a taunting owner whose taunt has a prop ignores the override (c_baseanimating.cpp:3398-
    /// 3416), but it reads the owner's `Inventory()->GetItemInLoadout`, which a demo watcher's client holds for nobody
    /// but the watcher — so it finds no taunt item and never ignores. Interpolated from the inventory code, not measured.
    /// </remarks>
    public string? MaterialOverrideFor(SceneProp prop, int? team)
    {
        ArgumentNullException.ThrowIfNull(prop);

        if (prop.ItemDefinitionIndex is not { } item || Schema() is not { } schema)
        {
            return null;
        }

        // Fixed per item: asked per prop per frame, resolved once (B599's rule for the place path).
        PaintKey key = new(prop.Econ, item, team ?? Unassigned, false);

        if (!_materials.TryGetValue(key, out string? cached))
        {
            string? material = Painting(schema, AttributesFor(prop)) is { } painting && PaintKits is { } kits
                ? PaintKitRecipe.MaterialOverride(kits, painting.Kit, item)
                : null;

            material ??= schema.MaterialOverride(item, team ?? Unassigned);
            cached = material is null ? null : material + ".vmt";
            cached = _materials.GetOrAdd(key, cached);
        }

        return cached;
    }

    /// <summary>An item's answers, by its wire's identity: a track's wire is one object for as long as it is unchanged.</summary>
    private readonly record struct PaintKey(EconAttributeWire? Econ, int Item, int Team, bool FullSize);

    /// <summary>Compares <see cref="PaintKey.Econ"/> by reference, so a lookup never walks the attribute lists.</summary>
    private sealed class PaintKeyComparer : IEqualityComparer<PaintKey>
    {
        public static PaintKeyComparer Instance { get; } = new();

        public bool Equals(PaintKey x, PaintKey y) =>
            ReferenceEquals(x.Econ, y.Econ) && x.Item == y.Item && x.Team == y.Team && x.FullSize == y.FullSize;

        public int GetHashCode(PaintKey obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Econ), obj.Item, obj.Team, obj.FullSize);
    }

    // ponytail: never evicted; one entry per item wire seen, cleared with the resolver. Evict per demo if it ever shows in memory.
    // Concurrent since B919, when a second thread posed through one resolver. A lost race
    // resolves a key twice, and GetOrAdd hands every thread the one stored answer.
    private readonly ConcurrentDictionary<PaintKey, string?> _materials = new(PaintKeyComparer.Instance);
    private readonly ConcurrentDictionary<PaintKey, WeaponSkin?> _skins = new(PaintKeyComparer.Instance);
    private readonly ConcurrentDictionary<PaintKey, int> _families = new(PaintKeyComparer.Instance);
    private readonly ConcurrentDictionary<PaintKey, int?> _styles = new(PaintKeyComparer.Instance);

    /// <summary>Each class's `GetSkin()` over this schema, or null with no schema: the wire's own skin then stands (B1002).</summary>
    public ItemSkin? Skins => Schema() is null ? null : _itemSkins ??= new ItemSkin(this);

    private ItemSkin? _itemSkins;

    /// <summary>`CEconItemView::GetSkin( iTeam, bViewmodel )` (econ_item_view.cpp:975).</summary>
    /// <param name="item">The item definition, or null.</param>
    /// <param name="econ">Its attributes, which name its style.</param>
    /// <param name="team">The team.</param>
    /// <param name="viewModel">`bViewmodel`.</param>
    /// <returns>The skin family; null for an invalid item, and where the engine answers -1.</returns>
    public int? ItemSkin(int? item, EconAttributeWire? econ, int team, bool viewModel)
    {
        if (item is not { } index || Schema() is not { } schema || !schema.HasDefinition(index))
        {
            return null;
        }

        PaintKey key = new(econ, index, team, viewModel);

        if (!_families.TryGetValue(key, out int family))
        {
            family = _families.GetOrAdd(key, schema.Skin(index, team, ItemStyle(index, econ), viewModel));
        }

        return family == -1 ? null : family;
    }

    /// <summary>`GetItemStyle()` (econ_item_view.cpp:731).</summary>
    /// <param name="item">The item definition, or null.</param>
    /// <param name="econ">Its attributes.</param>
    /// <returns>The style, or null for `INVALID_STYLE_INDEX`.</returns>
    public int? ItemStyle(int? item, EconAttributeWire? econ)
    {
        if (item is not { } index || Schema() is not { } schema)
        {
            return null;
        }

        PaintKey key = new(econ, index, Unassigned, false);

        if (!_styles.TryGetValue(key, out int? style))
        {
            style = _styles.GetOrAdd(
                key, TfItemView.From(new SceneItem(0, null, index, econ ?? NoAttributes, IsWeapon: false), schema)?.Style(schema));
        }

        return style;
    }

    /// <summary>
    /// The composite a `WeaponSkin` proxy on this item's material binds, or null for an item with no paint kit or no
    /// recipe for it (`CWeaponSkinProxy::OnBind`, c_tf_player.cpp:3612-3631).
    /// </summary>
    /// <param name="prop">The item's prop.</param>
    /// <param name="fullSize">Whether the item is the local player's: the composite is then not dropped two mips.</param>
    /// <returns>The request, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **The seed is 0 without a custom one, and that is every watcher's answer**: `GetOriginalID()` is the item's SOC data's
    /// (econ_item_view.h:208), found only in an inventory the client holds (econ_item_view.cpp:839-858), and a demo watcher's
    /// client holds only the watcher's own. Read from source, not measured; the watcher's own items are the exception it
    /// leaves.
    /// </remarks>
    public WeaponSkin? WeaponSkinFor(SceneProp prop, bool fullSize)
    {
        ArgumentNullException.ThrowIfNull(prop);

        if (prop.ItemDefinitionIndex is not { } item)
        {
            return null;
        }

        PaintKey key = new(prop.Econ, item, prop.ItemTeam ?? Red, fullSize);

        if (!_skins.TryGetValue(key, out WeaponSkin? skin))
        {
            skin = Schema() is { } schema && PaintKits is { } kits && Painting(schema, AttributesFor(prop)) is { } painting
                ? Skin(schema, kits, item, painting, key.Team, fullSize)
                : null;
            skin = _skins.GetOrAdd(key, skin);
        }

        return skin;
    }

    /// <summary>
    /// Every material a painted item in the demo can be forced to, and every texture its composites read, for loading
    /// before playback as every other asset is (D86).
    /// </summary>
    /// <param name="wires">Every item entity's definition and wire (<see cref="CarriedItems.ItemWires"/>).</param>
    /// <returns>VMT paths with their extension, and texture names under `materials/`.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="wires"/> is null.</exception>
    /// <remarks>
    /// **Every team, because the definition's override is per team** and a texture's red or blue variant is per team; a
    /// recipe's texture names do not depend on the seed, since <c>TextureCompositor.TextureNames</c> lists every sticker.
    /// </remarks>
    public (IReadOnlyList<string> Materials, IReadOnlyList<string> Textures) PaintedIn(
        IEnumerable<(int Item, EconAttributeWire Wire)> wires)
    {
        ArgumentNullException.ThrowIfNull(wires);

        HashSet<string> materials = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> textures = new(StringComparer.OrdinalIgnoreCase);

        if (Schema() is not { } schema)
        {
            return ([], []);
        }

        HashSet<(int, EconAttributeWire?)> asked = [];

        foreach ((int item, EconAttributeWire wire) in wires)
        {
            if (!asked.Add((item, wire)))
            {
                continue;
            }

            foreach (int team in (int[])[Unassigned, Red, 3])
            {
                if (schema.MaterialOverride(item, team) is { } own)
                {
                    materials.Add(own + ".vmt");
                }
            }

            if (Painting(schema, ResolveAttributes(item, wire)) is not { } painting || PaintKits is not { } kits)
            {
                continue;
            }

            if (PaintKitRecipe.MaterialOverride(kits, painting.Kit, item) is { } painted)
            {
                materials.Add(painted + ".vmt");
            }

            if (Recipe(schema, kits, painting.Kit, item, painting.Wear) is { } recipe
                && TextureCompositor.Create(recipe, 1, 1, Red, painting.Seed) is { } compositor)
            {
                textures.UnionWith(compositor.TextureNames());
            }
        }

        return ([.. materials], [.. textures]);
    }

    /// <summary>`GetItemPaintKitDefinitionKV`, built once per kit, remapped item and wear.</summary>
    private PaintKitNode? Recipe(ItemSchema schema, PaintKitDefinitions kits, uint kit, int item, int wear)
    {
        int remapped = schema.RemappedDefinitionIndex(item);

        // Locked: the map load's `PaintedIn` runs on a worker while the scene and the HUD ask on the main thread.
        lock (_recipes)
        {
            if (!_recipes.TryGetValue((kit, remapped, wear), out PaintKitNode? recipe))
            {
                recipe = PaintKitRecipe.Build(kits, kit, remapped, wear);
                _recipes[(kit, remapped, wear)] = recipe;
            }

            return recipe;
        }
    }

    /// <summary>An item's paint kit, wear category and seed, or null for an item with no `paintkit_proto_def_index`.</summary>
    /// <remarks>
    /// `GetPaintKitDefIndex` (econ_item_interface.h:501-516); `GetPaintKitWear` (econ_item_interface.cpp:457-481): the
    /// item's `set_item_texture_wear`, else `texture_wear_default`, else 0 for an item with a kit; `EconWear_ToIntCategory`
    /// (econ_item_constants.cpp:210-235); the seed from `custom_paintkit_seed_lo`/`_hi` when both are present (c_tf_player.cpp
    /// :3636-3651). Each is the FIRST of its definition, as `FindAttribute` stops at the first (econ_item_interface.h:320-337).
    /// </remarks>
    private static (uint Kit, int Wear, ulong Seed)? Painting(ItemSchema schema, ResolvedAttributes attributes) =>
        First(schema, attributes, KitAttribute) is { } kit
            ? Painting(
                kit,
                First(schema, attributes, WearAttribute) ?? First(schema, attributes, DefaultWearAttribute),
                First(schema, attributes, SeedLowAttribute),
                First(schema, attributes, SeedHighAttribute))
            : null;

    /// <summary><see cref="Painting(ItemSchema, ResolvedAttributes)"/> over a HUD item view's own `FindAttribute`.</summary>
    private static (uint Kit, int Wear, ulong Seed)? Painting(ItemSchema schema, TfItemView item) =>
        item.Attribute(schema, KitAttribute) is { } kit
            ? Painting(
                kit,
                item.Attribute(schema, WearAttribute) ?? item.Attribute(schema, DefaultWearAttribute),
                item.Attribute(schema, SeedLowAttribute),
                item.Attribute(schema, SeedHighAttribute))
            : null;

    /// <summary>The values found, as the proxy reads them: the kit's bits, the wear's float, the seed halves' bits.</summary>
    private static (uint Kit, int Wear, ulong Seed) Painting(
        EconAttributeValue kit, EconAttributeValue? wear, EconAttributeValue? low, EconAttributeValue? high)
    {
        ulong seed = low is { } lowHalf && high is { } highHalf
            ? ((ulong)unchecked((uint)highHalf.RawBits) << 32) | unchecked((uint)lowHalf.RawBits)
            : 0ul;

        return (unchecked((uint)kit.RawBits), WearCategory(wear?.Value ?? 0f), seed);
    }

    private const string KitAttribute = ItemSchema.PaintKitAttribute;
    private const string WearAttribute = "set_item_texture_wear";
    private const string DefaultWearAttribute = "texture_wear_default";
    private const string SeedLowAttribute = "custom_paintkit_seed_lo";
    private const string SeedHighAttribute = "custom_paintkit_seed_hi";

    /// <summary>
    /// <see cref="MaterialOverrideFor(SceneProp, int?)"/> for a HUD item view: `CEconItemView::GetMaterialOverride( team )`
    /// (econ_item_interface.h:540-567), the paint kit's before the definition's, as the item model panel forces it
    /// (item_model_panel.cpp:1307-1350).
    /// </summary>
    /// <param name="item">The panel's item.</param>
    /// <param name="team">The local player's team, red when unassigned (:1338-1344).</param>
    /// <returns>A VMT path with its extension, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public string? PanelMaterialOverride(TfItemView item, int team)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (Schema() is not { } schema)
        {
            return null;
        }

        string? material = Painting(schema, item) is { } painting && PaintKits is { } kits
            ? PaintKitRecipe.MaterialOverride(kits, painting.Kit, item.DefinitionIndex)
            : null;

        material ??= schema.MaterialOverride(item.DefinitionIndex, team);
        return material is null ? null : material + ".vmt";
    }

    /// <summary>
    /// <see cref="WeaponSkinFor(SceneProp, bool)"/> for a HUD item view, the proxy's entity being the view itself
    /// (`GetEconItemViewFromProxyEntity`'s else branch, c_tf_player.cpp:2556-2564); its owner is nobody, so never full size
    /// unless high res is asked for, which only the inspect panel does.
    /// </summary>
    /// <param name="item">The panel's item.</param>
    /// <returns>The request, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public WeaponSkin? PanelWeaponSkin(TfItemView item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return Schema() is { } schema && PaintKits is { } kits && Painting(schema, item) is { } painting
            ? Skin(schema, kits, item.DefinitionIndex, painting, item.TeamNumber, fullSize: false)
            : null;
    }

    /// <summary>The request for an item's painting, or null where its kit has no recipe for it.</summary>
    private WeaponSkin? Skin(ItemSchema schema, PaintKitDefinitions kits, int item, (uint Kit, int Wear, ulong Seed) painting, int team, bool fullSize)
    {
        if (Recipe(schema, kits, painting.Kit, item, painting.Wear) is not { } recipe)
        {
            return null;
        }

        string name = string.Create(CultureInfo.InvariantCulture, $"{item}_{painting.Kit}_wear_{painting.Wear:00}");
        return new WeaponSkin(name, recipe, team == Unassigned ? Red : team, painting.Seed, fullSize);
    }

    /// <summary>`EconWear_ToIntCategory` (econ_item_constants.cpp:210-235): 1 to 5 by fifths, 3 above 1.</summary>
    /// <param name="wear">The wear, 0 to 1.</param>
    /// <returns>The category.</returns>
    public static int WearCategory(float wear) => wear switch
    {
        <= 0.2f => 1,
        <= 0.4f => 2,
        <= 0.6f => 3,
        <= 0.8f => 4,
        <= 1.0f => 5,
        _ => 3,
    };

    private static EconAttributeValue? First(ItemSchema schema, ResolvedAttributes attributes, string name)
    {
        if (schema.AttributeDefinitionIndex(name) is not { } definition)
        {
            return null;
        }

        foreach (EconAttributeValue attribute in attributes)
        {
            if (attribute.DefinitionIndex == definition)
            {
                return attribute;
            }
        }

        return null;
    }
}
