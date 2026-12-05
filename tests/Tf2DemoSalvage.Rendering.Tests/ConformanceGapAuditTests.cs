using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// Whether the suite's "not implemented" markers are still telling the truth.
/// </summary>
/// <remarks>
/// **A gap marker cannot notice its own gap closing, and five of them did not.** The conformance
/// suites carry a test per unimplemented feature whose body is
/// <c>Assert.Ignore("X is not implemented")</c>. They are the map of what is missing, they are
/// quoted into <c>docs/CONFORMANCE.md</c>, and a skipped test is invisible in a green run — so when
/// a feature landed, its marker went on skipping and went on claiming the feature was absent.
///
/// Measured 2026-08-21, when the owner asked how many were still skipping: <c>Cubemaps_AreNotRead</c>
/// against a complete <c>BspCubemaps</c>, <c>EnvironmentMaps_AreNotImplemented</c> against
/// reflections drawing on screen, <c>Attachments_AreNotRead</c> and
/// <c>AttachmentPoints_AreNotImplemented</c> against <c>AttachmentPlacement.Matrix</c> called from
/// <c>EntityModels</c>, and <c>ViewModels_AreNotDrawn</c> against a first-person view whose arms,
/// weapon and off-hand watch all draw. **Five false statements in the document this project uses to
/// decide what to build next** — and one of them, the cubemap lump, was rebuilt from scratch by
/// someone who believed it.
///
/// The owner's diagnosis is the design here: *"they were suppose to auto start working or you were
/// suppose to keep them updated so they follow what we have integrated"*. The second half is a
/// discipline and disciplines lapse; the first half is a mechanism, so this is the mechanism.
///
/// **It is policed in BOTH directions, which is what makes it survive.** A row names a marker and a
/// probe. If the marker is gone the row must go, or the audit is quietly checking nothing; if the
/// marker is present and the probe says the feature works, the marker must go. The first half is the
/// one that is easy to leave out and is why this file's own first version failed for ever after the
/// markers were deleted — it asked "does the feature work" instead of "does anything still claim it
/// does not".
///
/// **It FAILS rather than skips.** A marker that has outlived its gap is not a gap; it is a wrong
/// entry in the map, and a wrong map means the next person builds something twice.
/// </remarks>
public sealed class ConformanceGapAuditTests
{
    /// <summary>A gap marker, and how to tell whether its gap is still open.</summary>
    /// <param name="Suite">The conformance class holding it, unqualified.</param>
    /// <param name="Test">The marker's method name.</param>
    /// <param name="StillMissing">True while the feature really is absent.</param>
    /// <remarks>A struct since B725 emptied the table: a class no row constructs is CA1812's dead code.</remarks>
    private readonly record struct Marker(string Suite, string Test, Func<MapAssets, bool> StillMissing);

    /// <summary>
    /// Every gap marker this audit can check, with the evidence that would settle it.
    /// </summary>
    /// <remarks>
    /// **Named by hand rather than scraped.** A regex over the test files would tie this to how the
    /// markers happen to be written and would go quietly blind the first time one is phrased
    /// differently — the same class of failure it exists to catch.
    ///
    /// Two kinds of probe, and the second is much the stronger. A parameter gap is checked against
    /// <c>MaterialCensus.ImplementedParameters</c>, which is maintained for its own reasons: leaving
    /// a parameter out means the asset log goes on reporting it missing on every map load, and its
    /// own comment says *"Adding a feature means moving its parameter into this set"*. A behavioural
    /// gap is checked by loading a real map and asking whether the feature produced anything, which
    /// measures the output rather than a list somebody keeps.
    /// </remarks>
    private static readonly Marker[] Markers =
    [
    ];

    // **A fifth for `EyeRefract_IsNotImplemented` (B725)**, retired with the port in the same change.

    // **Two rows stood here for `Cubemaps_AreNotRead` and `EnvironmentMaps_AreNotImplemented` and
    // both markers had just been deleted.** `Markers_EachRow_NamesATestThatStillExists` caught it on
    // the first run, which is the whole reason that test is here: a row for a marker that no longer
    // exists checks nothing while looking exactly like coverage.
    //
    // **And a third stood here for `$normalmapalphaenvmapmask`, which is the mechanism working as
    // designed rather than another lapse.** The marker was written, the feature was implemented in
    // the same session, the parameter moved into `MaterialCensus.Implemented` — and this audit went
    // red naming the marker to delete. That is the loop the owner asked for: nobody had to remember.
    //
    // **A fourth for `$basetexturetransform` (B332), the same way.** The audit reddened on the gate
    // run that landed the parse; the marker, this row and the section in `docs/CONFORMANCE.md` all
    // went in the same change — which is the part that had been skipped four times before the
    // document itself was policed.

    [Test]
    public void GapMarkers_WhoseFeatureNowWorks_AreReported()
    {
        MapAssets assets = MapCache.Load();

        string[] stale =
        [
            .. Markers
                .Where(marker => Method(marker) is not null && !marker.StillMissing(assets))
                .Select(marker => $"{marker.Suite}.{marker.Test}"),
        ];

        stale.ShouldBeEmpty(
            "these markers claim a feature is unimplemented that demonstrably works; delete the " +
            "test, its row here, and its section in docs/CONFORMANCE.md");
    }

    [Test]
    public void Markers_EachRow_NamesATestThatStillExists()
    {
        // **The half that is easy to omit, and omitting it is what makes an audit rot.** A row for a
        // deleted marker checks nothing while looking like coverage — and the next person adding a
        // row copies its shape without noticing the subject is gone.
        string[] missing =
        [
            .. Markers.Where(marker => Method(marker) is null)
                .Select(marker => $"{marker.Suite}.{marker.Test}"),
        ];

        missing.ShouldBeEmpty("a row naming a marker that no longer exists checks nothing; remove it");
    }

    /// <remarks>
    /// **The audit policed the TESTS and nothing policed the DOCUMENT, so the document rotted.**
    /// `GapMarkers_WhoseFeatureNowWorks_AreReported` works exactly as designed — it went red for
    /// `$normalmapalphaenvmapmask` the session that feature landed, and its message says what to do:
    /// *"delete the test, its row here, and its section in docs/CONFORMANCE.md"*. The first two were
    /// done; the third was skipped, three times.
    ///
    /// Found 2026-09-04: `$normalmapalphaenvmapmask`, `$lightwarptexture` and `$rimlight` were all
    /// sitting under **"Not implemented, ordered by what it costs"** while all three are in the
    /// shader — the reflection mask as `envmapControl.y == 2`, the ramp as a clamped double sample,
    /// the rim as `rimControl`. A reader planning work off that list would have built one of them
    /// twice, which is the exact cost this file's own header describes having paid once already.
    ///
    /// **The check is the census, which is maintained for its own reasons.** A heading under that
    /// section naming a parameter that `MaterialCensus.ImplementedParameters` contains is a
    /// contradiction between two documents, and one of them is enforced.
    ///
    /// **Only the headings are read, not the prose.** A section may discuss an implemented parameter
    /// — the `$normalmapalphaenvmapmask` entry explains the mask it is mutually exclusive with — and
    /// that is not a claim. What a heading says IS the claim.
    /// </remarks>
    [Test]
    public void ConformanceDoc_TheCostOrderedGapList_NamesNoParameterThatIsImplemented()
    {
        string path = Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "..", "docs", "CONFORMANCE.md"));

        if (!File.Exists(path))
        {
            Assert.Ignore($"docs/CONFORMANCE.md is not beside the tests at {path}");
            return;
        }

        string[] lines = File.ReadAllLines(path);

        int from = Array.FindIndex(
            lines, line => line.StartsWith("## Not implemented", StringComparison.Ordinal));

        from.ShouldBeGreaterThanOrEqualTo(
            0, "the gap list's heading has been renamed and this audit is reading nothing");

        int to = Array.FindIndex(
            lines,
            from + 1,
            lines.Length - from - 1,
            line => line.StartsWith("## ", StringComparison.Ordinal));

        to.ShouldBeGreaterThan(from, "the gap list runs to the end of the file, which it should not");

        // Only the `###` headings inside that section, which is where a claim lives.
        string[] claims =
        [
            .. lines[from..to]
                .Where(line => line.StartsWith("### ", StringComparison.Ordinal)),
        ];

        claims.Length.ShouldBeGreaterThan(
            2, "the gap list is suspiciously short; the section markers have probably moved");

        List<string> stale = [];

        foreach (string parameter in MaterialCensus.ImplementedParameters)
        {
            foreach (string claim in claims)
            {
                // A heading may say IMPLEMENTED in as many words, which is how a section that
                // outlived its gap is kept for the history rather than deleted.
                if (claim.Contains($"`{parameter}`", StringComparison.OrdinalIgnoreCase) &&
                    !claim.Contains("IMPLEMENTED", StringComparison.Ordinal))
                {
                    stale.Add($"{parameter} in '{claim.Trim()}'");
                }
            }
        }

        stale.ShouldBeEmpty(
            "these are listed as gaps in docs/CONFORMANCE.md and are in "
            + "MaterialCensus.ImplementedParameters; the two documents contradict each other and "
            + "somebody will plan work off the wrong one");
    }

    [Test]
    public void Markers_EveryCheckableGap_HasExactlyOneRow()
    {
        // Pinned to an exact count so a new marker reddens here and has to be classified: either a
        // parameter gap, or a behavioural one, or something neither can see — which is worth
        // knowing explicitly rather than by absence.
        //
        // Raise this WITH the row, never on its own. A count lowered to make a run pass is the
        // failure this whole file is about.
        // 2 -> 1: `$basetexturetransform`'s marker went with B332, which is the audit working —
        // it reddened, the marker went, and this count came down WITH it rather than being lowered
        // to make a run pass. That distinction is the whole reason the number is pinned.
        // 1 -> 0: `EyeRefract_IsNotImplemented` went with B725, the same way. The machinery stays for the next marker; the
        // census probe (`!ImplementedParameters.Contains( parameter )`) goes back in with its first row.
        Markers.Length.ShouldBe(0, "every checkable gap marker needs a row here to be policed");

        Markers.Select(marker => $"{marker.Suite}.{marker.Test}").Distinct(StringComparer.Ordinal)
            .Count().ShouldBe(Markers.Length, "two rows must not name the same marker");
    }

    /// <summary>The marker's method, or null when it has been removed.</summary>
    /// <summary>The suite a marker names, found beside this one.</summary>
    /// <remarks>
    /// **The namespace is READ, not written** (B184). This hardcoded the string
    /// `"Tf2DemoSalvage.Viewer3D.Tests."`, so moving the file to `Rendering.Tests` made the lookup
    /// return null for every suite and the audit reported two markers as deleted that were sitting
    /// next to it.
    ///
    /// **Nothing else could have caught it.** A namespace inside a string is invisible to the
    /// compiler and to the bulk rename that moved 92 files — both saw a string constant. Only the
    /// runtime lookup fails, and only this test reports it, which is why an audit that checks its
    /// own rows still resolve is worth having.
    /// </remarks>
    private static MethodInfo? Method(Marker marker) =>
        typeof(ConformanceGapAuditTests).Assembly
            .GetType($"{typeof(ConformanceGapAuditTests).Namespace}.{marker.Suite}")
            ?.GetMethod(marker.Test, BindingFlags.Public | BindingFlags.Instance);
}
