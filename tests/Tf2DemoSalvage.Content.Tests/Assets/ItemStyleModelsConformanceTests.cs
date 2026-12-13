using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// The models an item's styles name, as the engine lists them for the item's precache or dynamic load (D283 group D).
/// </summary>
/// <remarks>
/// `CEconItemDefinition::GeneratePrecacheModelStrings` (`econ_item_schema.cpp:2711-2728`) adds, after the base model, every
/// style's `GeneratePrecacheModelStringsForStyle`; TF's (`tf_item_schema.cpp:1230-1247`) adds each non-empty slot of
/// `m_pszPlayerDisplayModel[team][class]`, then the base style's `model_player`. `CTFStyleInfo::BInitFromKV`
/// (`tf_item_schema.cpp:1150-1175`) fills those slots: `model_player` sets every class of team slot 0; otherwise
/// `model_player_per_class` then `_red` replace slot 0 (`InitPerClassStringArray` replaces the array, `:489-541`, and a
/// `basename` names each class with `demo` for the demoman, `:519`), and `_blue` fills slot 1. The control: an item with
/// no styles names none.
/// </remarks>
public sealed class ItemStyleModelsConformanceTests
{
    [Test]
    public void StyleModels_AnItemWithThreeStyleShapes_NamesEveryStylesModels()
    {
        ItemSchema schema = ItemSchema.Read(Encoding.UTF8.GetBytes("""
            "items_game"
            {
                "items"
                {
                    "40"
                    {
                        "model_player" "models/hat/base.mdl"
                        "visuals"
                        {
                            "styles"
                            {
                                "0" { "model_player" "models/hat/style0.mdl" }
                                "1" { "model_player_per_class" { "basename" "models/hat/style1_%s.mdl" } }
                                "2" { "model_player_per_class_blue" { "pyro" "models/hat/style2_pyro_blue.mdl" } }
                            }
                        }
                    }
                    "41" { "model_player" "models/hat/plain.mdl" }
                }
            }
            """));

        schema.StyleModels(40).ShouldBe(
            [
                "models/hat/style0.mdl",
                "models/hat/style1_scout.mdl", "models/hat/style1_sniper.mdl", "models/hat/style1_soldier.mdl",
                "models/hat/style1_demo.mdl", "models/hat/style1_medic.mdl", "models/hat/style1_heavy.mdl",
                "models/hat/style1_pyro.mdl", "models/hat/style1_spy.mdl", "models/hat/style1_engineer.mdl",
                "models/hat/style2_pyro_blue.mdl",
            ],
            ignoreOrder: true);
        schema.StyleModels(41).ShouldBeEmpty("the control: no styles");
    }
}
