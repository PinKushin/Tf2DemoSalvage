using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// A model's `Particles` block as `DelayedInitModelEffects` walks it (`c_baseanimating.cpp:1296-1306`, B1026): each subkey in order, its three
/// strings by `GetString( key, "" )`.
/// </summary>
public sealed class StudioModelEffectsConformanceTests
{
    /// <summary>The shape a compiled model keeps: `mdlkeyvalue { ... }`, the block among others and each effect under a name nothing reads.</summary>
    [Test]
    public void Read_ABlockOfTwoEffects_IsBothInOrder() => StudioModelEffects.Read(Encoding.UTF8.GetBytes(
        """
        mdlkeyvalue
        {
            "prop_data" { "base" "Metal.Small" }
            "Particles"
            {
                "effect"
                {
                    "name" "sapper_sentry1_fx"
                    "attachment_type" "follow_attachment"
                    "attachment_point" "sapper_attach"
                }
                "effect" { "name" "fuse_sparks" "attachment_point" "2" }
            }
        }
        """)).ShouldBe([new ModelEffect("sapper_sentry1_fx", "follow_attachment", "sapper_attach"), new ModelEffect("fuse_sparks", string.Empty, "2")]);

    [TestCase("")]
    [TestCase("mdlkeyvalue { \"prop_data\" { \"base\" \"Metal.Small\" } }")]
    public void Read_NoBlock_IsNone(string text) => StudioModelEffects.Read(Encoding.UTF8.GetBytes(text)).ShouldBeEmpty();
}
