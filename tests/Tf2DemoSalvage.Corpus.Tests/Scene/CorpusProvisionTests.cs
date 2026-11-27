using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.SdkReference;

// Namespaced away from `Tf2DemoSalvage.Corpus.Tests.*`, as `CorpusWeaponPoseWidthTests` beside it is.
namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// On a real recording, real items register their provision with their owners (B873 review 6, item 1), and a drawn
/// pickup's model follows the frame's vision flags as `ValidateModelIndex` would (review 7, item 3).
/// </summary>
/// <remarks>
/// **The output read is the build's own count** of the parity's reapplications (<see cref="DemoTimeline.ParityReapplications"/>),
/// not a second reading of the wire. Two instruments that read what the build handed the install were tried first and
/// could not see it (review 6). **Floors near the measured counts** (review 7, item 7 and S7), not `> 0`: a key that
/// lost most of its items would pass `> 0`. One era specimen and one modern match (D38: a real match, for a roster
/// question).
/// </remarks>
public sealed class CorpusProvisionTests
{
    /// <summary>The parity's reapplications on a real recording, floored near the count measured on this branch.</summary>
    /// <param name="demo">The recording.</param>
    /// <param name="floor">The floor.</param>
    [TestCase("z1800", 1_080)] // measured 1,088 (771 owned item tracks), 2026-11-27, B873 review 7

    [TestCase("demostf-cp_gullywash_f9-2026-08-09-0326", 440)] // measured 449 (281 owned item tracks); lcor, skips on gcor
    public void Build_ARecordingsItems_RegisterAProvisionWithTheirOwner(string demo, int floor)
    {
        DemoTimeline timeline = Built(demo);

        int ownedItems = timeline.Props.Count(track => track.ItemDefinitionIndex is not null && track.OwnedBy is not null);

        ownedItems.ShouldBeGreaterThan(0, "the control: the players carry weapons and wear cosmetics");
        // The parity's own reapplications: the count an active-weapon switch's `provide_on_active` reapply (review 6, item 9)
        // cannot reach — the first form of this test asserted `ProvisionsRegistered`, and stayed green with the key reverted.
        timeline.ShouldSatisfyAllConditions(
            () => timeline.ParityReapplications.ShouldBeGreaterThanOrEqualTo(floor, $"{ownedItems} owned item tracks"),
            () => timeline.ProvisionsRegistered.ShouldBeGreaterThan(0));
    }

    /// <summary>
    /// **A real pickup draws its Pyro override under Pyro flags and its wire model without** (`c_baseentity.cpp:2494-2532`;
    /// B873 review 7, items 3 and 9b): every track whose choices hold a Pyro override is resolved, through the scene's
    /// rule, with the flags forced to Pyro and to none. The engine's answers: the override, and the wire's
    /// `m_nModelIndex` — never the stamp's validated pointer. The control: such tracks exist on the recording.
    /// </summary>
    /// <param name="demo">The recording.</param>
    [TestCase("z1800")]
    [TestCase("demostf-cp_gullywash_f9-2026-08-09-0326")]
    public void Draw_ARecordingsPickupsUnderForcedPyro_AreTheOverrideAndTheWireWithout(string demo)
    {
        DemoTimeline timeline = Built(demo);

        System.Collections.Generic.List<ScenePropFacts> stamps = timeline.Props
            .SelectMany(track => track.FactsHistory.Select(entry => entry.Facts))
            .Where(facts => facts.Vision is { Pyro.Length: > 0, World: null, ParachuteOwner: null })
            .ToList();

        stamps.ShouldNotBeEmpty("the control: the recording has pickups with a Pyro override");
        stamps.ShouldAllBe(facts =>
            facts.Vision!.Resolve(facts.ModelPath, VisionModels.PyroFlag, VisionModels.PyroFlag) == facts.Vision.Pyro
            && facts.Vision.Resolve(facts.ModelPath, 0, 0) == (facts.Vision.None ?? facts.Vision.Wire)
            && facts.Vision.Pyro != (facts.Vision.None ?? facts.Vision.Wire));
    }

    /// <summary>
    /// **Skipping the after computation when no provider list changed is the engine's per-frame compute** (B873 review 8,
    /// item 1b; `cdll_client_int.cpp:2151`): a real recording built with the skip and built computing every packet's after
    /// record again note the same history, record for record. The control: the recording's `OnDataChanged`s do change
    /// provider lists, so the skip is not taken everywhere.
    /// </summary>
    /// <param name="demo">The recording.</param>
    [TestCase("z1800")]
    [TestCase("demostf-cp_gullywash_f9-2026-08-09-0326")]
    public void Build_SkippingTheUnchangedAfterComputation_NotesTheEveryFrameHistory(string demo)
    {
        DemoTimeline skipped = Built(demo);
        DemoTimeline everyFrame;

        TfWeaponModels.RecomputeAfterEveryPacket = true;

        try
        {
            everyFrame = Built(demo);
        }
        finally
        {
            TfWeaponModels.RecomputeAfterEveryPacket = false;
        }

        System.Collections.Generic.IReadOnlyList<(int Tick, LocalVisionFlags Receiving, LocalVisionFlags After, bool Registers)> records =
            skipped.LocalVision.Records;

        TestContext.Out.WriteLine(
            $"{demo}: {records.Count} records, {records.Count(record => record.Registers)} registering, "
            + $"{records.Count(record => record.After != record.Receiving)} with the after flags differing");
        records.Count(record => record.Registers).ShouldBeGreaterThan(0, "the control: provider lists change on the recording");
        everyFrame.LocalVision.Records.ShouldBe(records);
    }

    private static DemoTimeline Built(string demo)
    {
        string path = Corpus.Demo(demo);
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);

        return DemoTimeline.Build(File.ReadAllBytes(path), models: game.ModelFacts);
    }
}
