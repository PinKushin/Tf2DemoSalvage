using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Which of an item's attachments each VIEW shows — the display-flag mask (B252).
/// </summary>
/// <remarks>
/// **`DrawEconEntityAttachedModels` is called twice with different masks, and the filter is the
/// point:** `kAttachedModelDisplayFlag_WorldModel` from `CEconEntity::DrawModel`
/// (`econ_entity.cpp:1960`) and `kAttachedModelDisplayFlag_ViewModel` from the viewmodel path
/// (`econ_entity.cpp:886`, `tf_viewmodel.cpp:304`), each keeping only entries whose
/// `m_iModelDisplayFlags` intersect its mask:
///
/// <code>
///   if ( attachedModel.m_pModel &amp;&amp; (attachedModel.m_iModelDisplayFlags &amp; iMatchDisplayFlags) )
/// </code>
///
/// **The filter matters in both directions the moment both paths exist.** Until the first-person
/// props carried an item, every attachment was world-drawn and an unfiltered list was
/// indistinguishable from a filtered one — B251 shipped without the mask and nothing could tell.
/// A `model_display_flags 2` entry on a world weapon, or a `1` in first person, is the wrong-view
/// leak this pins.
/// </remarks>
public sealed class ViewmodelAttachmentTests
{
    private const int Item = 700;

    [Test]
    public void AttachmentsFor_UnderTheWorldMask_KeepsWorldAndBothViewEntries()
    {
        // The default-flag entry (MaskAll) shows in both views — nearly every shipped entry omits
        // the key, so a mask that dropped it would empty the world of pilot lights.
        WeaponModels weapons = Weapons();

        weapons.AttachmentsFor(Item, team: null, festivized: false, AttachedModel.WorldModel)
            .ShouldBe([
                "models/weapons/c_models/c_both_views.mdl",
                "models/weapons/c_models/c_world_only.mdl",
            ]);
    }

    [Test]
    public void AttachmentsFor_UnderTheViewmodelMask_KeepsViewmodelAndBothViewEntries()
    {
        WeaponModels weapons = Weapons();

        weapons.AttachmentsFor(Item, team: null, festivized: false, AttachedModel.ViewModel)
            .ShouldBe([
                "models/weapons/c_models/c_both_views.mdl",
                "models/weapons/c_models/c_viewmodel_only.mdl",
            ]);
    }

    /// <summary>A dropped weapon has what hangs on it for an item with an id alone (tf_dropped_weapon.cpp:153, B1375); a held one has it anyhow.</summary>
    [TestCase("CTFDroppedWeapon", false, 0)]
    [TestCase("CTFDroppedWeapon", true, 2)]
    [TestCase("CTFRocketLauncher", false, 2)]
    public void AttachmentsOf_ADroppedWeapon_AreThoseOfAnItemWithAnId(string className, bool id, int count)
    {
        SceneProp prop = new(50, "models/weapons/c_models/c_both_views.mdl", SceneModelKind.Studio, new ScenePose(), ItemDefinitionIndex: Item, ClassName: className)
        {
            Econ = new EconAttributeWire([], [], HasValidItemId: id),
        };

        Weapons().AttachmentsOf(prop, team: null, seen: null).Count.ShouldBe(count);
    }

    /// <summary>
    /// A festive Rainblower's lights are the flamethrower's to who has no Pyroland glasses, where the demo's tables hold them (`econ_entity.cpp:1119-1122`,
    /// `tf_gamerules.cpp:17527`, 2026-12 SDK, B1372); what is no festive entry is not translated; and the packing set has each.
    /// </summary>
    [Test]
    public void AttachmentsFor_FestiveLightsThroughTheVisionFilter_AreTheGlassess()
    {
        const string Rainblower = "models/weapons/c_models/c_rainblower/c_rainblower_festivizer.mdl";
        const string Flamethrower = "models/weapons/c_models/c_flamethrower/c_flamethrower_festivizer.mdl";
        WeaponModels weapons = new(
            _ => System.Text.Encoding.UTF8.GetBytes("\"items_game\" { \"items\" { \"741\" { \"visuals\" { \"attached_models\" { \"0\" { \"model\" \"" + Rainblower +
                "\" } } \"attached_models_festive\" { \"0\" { \"model\" \"" + Rainblower + "\" } } } } } }"),
            new RecordingLogger());

        string Seen(System.Func<string, string?>? sight) =>
            string.Join(' ', weapons.AttachmentsFor(741, team: null, festivized: true, AttachedModel.WorldModel, sight));

        Seen(null).ShouldBe($"{Rainblower} {Rainblower}");
        Seen(static model => VisionModels.ForWeapon(model, 0)).ShouldBe($"{Rainblower} {Flamethrower}");
        Seen(static model => VisionModels.ForWeapon(model, VisionModels.PyroFlag)).ShouldBe($"{Rainblower} {Rainblower}");
        Seen(static _ => null).ShouldBe(Rainblower, "a name no table holds");
        weapons.AllAttachmentsIn([("CTFFlameThrower", 741)]).Distinct().ShouldBe([Rainblower, Flamethrower]);
    }

    private static WeaponModels Weapons() => new(_ => Schema(), new RecordingLogger());

    /// <summary>One item, three attachments — one per flag case.</summary>
    private static byte[] Schema() =>
        Encoding.UTF8.GetBytes(
            $$"""
            "items_game"
            {
                "items"
                {
                    "{{Item}}"
                    {
                        "name" "Flagged"
                        "visuals"
                        {
                            "attached_models"
                            {
                                "0"
                                {
                                    "model" "models/weapons/c_models/c_both_views.mdl"
                                }
                                "1"
                                {
                                    "model" "models/weapons/c_models/c_world_only.mdl"
                                    "model_display_flags" "1"
                                }
                                "2"
                                {
                                    "model" "models/weapons/c_models/c_viewmodel_only.mdl"
                                    "model_display_flags" "2"
                                }
                            }
                        }
                    }
                }
            }
            """);
}
