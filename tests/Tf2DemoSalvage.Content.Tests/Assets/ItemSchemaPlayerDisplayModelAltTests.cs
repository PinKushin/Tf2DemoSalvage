using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>An item's <c>model_player_per_class_alt</c>, the TF2VRH's "on" models (D283 group D).</summary>
/// <remarks>
/// `CTFItemDefinition::BInitFromKV` reads it with `InitPerClassStringArray( pKVInitValues->FindKey(
/// "model_player_per_class_alt" ), m_pszPlayerDisplayModelAlt )` (`tf_item_schema.cpp:1029`), and
/// `CTFWearable::GetWorldModelIndex` draws `GetPlayerDisplayModelAlt( iClass )` while the wearer uses a VR headset
/// (`tf_item_wearable.cpp:457-471`). The array is `InitPerClassStringArray`'s (`:489-548`): a class's own entry, else
/// `basename` expanded.
/// </remarks>
public sealed class ItemSchemaPlayerDisplayModelAltTests
{
    private const string Schema = """
        "items_game"
        {
            "items"
            {
                "1033"
                {
                    "name" "The TF2VRH"
                    "model_player_per_class"
                    {
                        "basename" "models/player/items/all_class/all_class_oculus_%s.mdl"
                    }
                    "model_player_per_class_alt"
                    {
                        "soldier" "models/player/items/all_class/all_class_oculus_soldier_on.mdl"
                        "basename" "models/alt/%s_on.mdl"
                    }
                }
                "13"
                {
                    "model_player" "models/weapons/c_models/c_scattergun.mdl"
                }
            }
        }
        """;

    [TestCase(3, "models/player/items/all_class/all_class_oculus_soldier_on.mdl")]
    [TestCase(4, "models/alt/demo_on.mdl")]
    public void PlayerDisplayModelAlt_TheHeadsetAtAClass_IsItsAlternateEntry(int playerClass, string expected)
    {
        Read().PlayerDisplayModelAlt(1033, playerClass).ShouldBe(expected);
    }

    [Test]
    public void PlayerDisplayModelAlt_AnItemWithoutTheBlock_IsNull()
    {
        Read().PlayerDisplayModelAlt(13, 3).ShouldBeNull();
    }

    [Test]
    public void PlayerDisplayModelAlt_ThePlainBlock_IsNotReadAsTheAlternate()
    {
        // The control: `model_player_per_class` of the same item answers the plain model, not the "on" one.
        Read().ModelFor(1033, 3).ShouldBe("models/player/items/all_class/all_class_oculus_soldier.mdl");
    }

    private static ItemSchema Read() => ItemSchema.Read(Encoding.UTF8.GetBytes(Schema));
}
