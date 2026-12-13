using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.SdkReference;

// Namespaced away from `Tf2DemoSalvage.Corpus.Tests.*`, where `Corpus` binds to the namespace rather than to the
// helper class — the same reason `CorpusHeldWeaponWorldModelTests` gives.
namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// On a real recording, every worn item is drawn with the model the server sent (D283 group D): the server resolves the
/// style (`UpdateModelToClass`, `econ_entity.cpp:382-420`, `TF_DLL` only) and `CTFWearable::GetWorldModelIndex` draws the
/// networked index (`tf_item_wearable.cpp:453-509`).
/// </summary>
/// <remarks>
/// **The production resolve**, `WeaponPropModels.Resolve` with the installed game's resolver, over the props the timeline
/// holds at ticks spread across z1800. **The controls are exact** (review r1): 223 distinct (entity, item, wire model)
/// `CTFWearable` triples sampled, and 30 distinct (item, wire model) pairs whose item resolve names ANOTHER model (styled
/// and per-class cosmetics, and paths that differ only in case): without those the assertion could not tell the wire from
/// the item. Measured 2026-12-13 every 1000 ticks; a change to the sample or the schema moves them, which is the point.
/// </remarks>
public sealed class CorpusWearableWireModelTests
{
    private const int Step = 1000;

    [Test]
    public void Resolve_EveryWearableInZ1800_DrawsItsWireModel()
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo("z1800"));
        WeaponModels weapons = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance).Weapons;
        WeaponPropModels resolver = new();
        List<SceneProp> props = [];
        List<ScenePlayer> players = [];
        HashSet<(int Entity, int Item, string Model)> wearables = [];
        HashSet<(int Item, string Model)> itemDiffers = [];
        List<string> redrawn = [];

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick += Step)
        {
            timeline.PropsAt(tick, props);
            timeline.PlayersAt(tick, players);
            List<SceneProp> before = [.. props];

            resolver.Resolve(props, players, weapons.For, weapons.WorldDisplayModel);

            for (int index = 0; index < before.Count; index++)
            {
                SceneProp wire = before[index];

                if (!wire.TfWearable || wire.ItemDefinitionIndex is not { } item || wire.ModelPath.Length == 0)
                {
                    continue;
                }

                wearables.Add((wire.EntityIndex, item, wire.ModelPath));
                int wearer = players.FindIndex(player => player.EntityIndex == (wire.AttachedTo ?? wire.OwnedBy));
                int? playerClass = wearer >= 0 ? players[wearer].PlayerClass : null;

                if (weapons.For(item, wire.ClassName, playerClass) is { Length: > 0 } named
                    && !string.Equals(named, wire.ModelPath, System.StringComparison.Ordinal))
                {
                    itemDiffers.Add((item, wire.ModelPath));
                }

                if (!string.Equals(props[index].ModelPath, wire.ModelPath, System.StringComparison.Ordinal))
                {
                    redrawn.Add($"entity {wire.EntityIndex} item {item} at {tick}: {wire.ModelPath} -> {props[index].ModelPath}");
                }
            }
        }

        wearables.ShouldSatisfyAllConditions(
            () => wearables.Count.ShouldBe(223, "the control: the (entity, item, wire model) triples sampled"),
            () => itemDiffers.Count.ShouldBe(30, "the control: (item, wire model) pairs whose item resolve names another model"),
            () => redrawn.ShouldBeEmpty());
    }
}
