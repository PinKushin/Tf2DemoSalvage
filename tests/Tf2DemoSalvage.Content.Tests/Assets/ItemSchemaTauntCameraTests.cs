using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// A taunt item's `camera_dist` and `camera_dist_up` (`CTFTauntInfo::BInitFromKV`, `tf_item_schema.cpp:860-867`, B1042). TF2's own
/// `items_game.txt` names one, `camera_dist_up` "-10".
/// </summary>
public sealed class ItemSchemaTauntCameraTests
{
    private const string Schema = """
        "items_game"
        {
            "prefabs"
            {
                "far"
                {
                    "taunt" { "camera_dist" "200" "camera_dist_up" "30" }
                }
            }
            "items"
            {
                "1" { "taunt" { "camera_dist_up" "-10" "fov" "90" } }
                "2" { "prefab" "far" "taunt" { "camera_dist_up" "5" } }
                "3" { "camera_dist" "77" }
            }
        }
        """;

    /// <remarks>The second takes its prefab's distance and its own height; the third's key is outside the block, and the fourth is no item.</remarks>
    [TestCase(1, 0f, -10f)]
    [TestCase(2, 200f, 5f)]
    [TestCase(3, 0f, 0f)]
    [TestCase(4, 0f, 0f)]
    public void TauntCamera_ByItem_IsItsBlocksDistances(int item, float back, float up) =>
        ItemSchema.Read(Encoding.UTF8.GetBytes(Schema)).TauntCamera(item).ShouldBe((back, up));
}
