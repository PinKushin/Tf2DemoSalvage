using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Presentation;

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
    /// **A real recording's drawn frame carries the playback's render, through the presenter** (B873 review 12d): the
    /// recorded inputs name the local player and his team, the moment source's playback renders them once per drawn frame,
    /// and the spectator's `GetVisionFilterFlags` takes the watcher's `tf_spectate_pyrovision` (`c_tf_player.cpp:8080-8087`).
    /// The first two frames after the first packet, as the presenter shows them: the signon names the spectator, and a
    /// signon is read before any frame (B873 review 12, item 12 — this recording's signon commands are stamped 13923, past
    /// most of its packets, and noted at that tick every frame before 13923 drew with no local player). The control: the
    /// cvar off draws 0, and the inputs hold the local spectator.
    /// </summary>
    /// <param name="cvar">The watcher's `tf_spectate_pyrovision`.</param>
    /// <param name="expected">`g_nLocalPlayerVisionFlags` of the second frame.</param>
    [TestCase("1", VisionModels.PyroFlag)]
    [TestCase("0", 0)]
    public void Show_ARealSpectatorRecordingUnderSpectatePyrovision_DrawsTheRendersFlags(string cvar, int expected)
    {
        // SourceTV: its local player is its own spectator `CTFPlayer`, sent in the signon. (The point-of-view recording of the
        // session is on team 2, where the cvar never joins.) 12d's record that this recording sends him only at 13923 was
        // the signon's stamp, read as a packet's.
        DemoTimeline timeline = Built("tf2-live-build11138802-spec-stv-cp_granary");
        MomentPresenter presenter = new(
            new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? cvar : null },
        };
        int tick = timeline.FirstTick + 1;
        MomentView view = new(CurrentTick: 0, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);

        presenter.Show(tick - 1, view);
        presenter.Show(tick, view);

        timeline.LocalVision.Inputs.ShouldContain(
            input => input.Kind == VisionInputKind.Entity && input.Entity.Player && input.Entity.Team == 1,
            "the control: the recording names its local spectator");
        presenter.VisionDrawn.ShouldNotBeNull().Vision.ShouldBe(expected);
    }

    private static DemoTimeline Built(string demo)
    {
        string path = Corpus.Demo(demo);
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);

        return DemoTimeline.Build(File.ReadAllBytes(path), models: game.ModelFacts);
    }
}
