using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.SdkReference;

// Namespaced away from `Tf2DemoSalvage.Corpus.Tests.*`, as `CorpusWeaponPoseWidthTests` beside it is.
namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// On a real recording, real items register their provision with their owners (B873 review 6, item 1): the test that
/// would have caught review 5 reading the parity under `DT_AttributeManager`, a key only a PLAYER's container carries.
/// </summary>
/// <remarks>
/// **The output read is the build's own count** of `AddProvider` (<see cref="DemoTimeline.ProvisionsRegistered"/>), not a
/// second reading of the wire. Two instruments that read what the build handed the install were tried first and could
/// not see it, so neither is used: the local player's `vision_opt_in_flags` hook (z1800's recorder holds no items — every
/// one of 14,386 hooks had one source) and a builder's owner sources (its question is asked once, at creation, before any
/// `OnDataChanged` has registered a provider). **The control** is that z1800 holds econ items with an owner: every one of
/// them the server makes provide to it (`CEconEntity::GiveTo` → `ProvideTo`), so a working build registers provisions.
/// </remarks>
public sealed class CorpusProvisionTests
{
    [Test]
    public void Build_Z1800sItems_RegisterAProvisionWithTheirOwner()
    {
        string path = Corpus.Demo("z1800");
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path), models: game.ModelFacts);

        int ownedItems = timeline.Props.Count(track => track.ItemDefinitionIndex is not null && track.OwnedBy is not null);

        ownedItems.ShouldBeGreaterThan(0, "the control: z1800's players carry weapons and wear cosmetics");
        // The parity's own reapplications: the count an active-weapon switch's `provide_on_active` reapply (review 6, item 9)
        // cannot reach — the first form of this test asserted `ProvisionsRegistered`, and stayed green with the key reverted.
        // Not equal to the item count: a disguise's items never provide, and an owner change reapplies again.
        timeline.ShouldSatisfyAllConditions(
            () => timeline.ParityReapplications.ShouldBeGreaterThan(0, $"{ownedItems} owned item tracks"),
            () => timeline.ProvisionsRegistered.ShouldBeGreaterThan(0));
    }
}
