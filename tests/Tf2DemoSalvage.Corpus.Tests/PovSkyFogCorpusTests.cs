using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A point-of-view recording's player carries its 3D sky fog once <c>dem_stringtables</c> is read (B452).
/// </summary>
/// <remarks>
/// **The output-level half of B452.** The block's reader and its routing are unit-tested
/// synthetically; only a real recording proves the player baseline it carries is what was missing.
/// The 2013 badlands POV sends <c>m_skybox3d.fog.enable 1</c> only through that baseline — before
/// the fix the timeline had no sky fog at all.
/// </remarks>
public sealed class PovSkyFogCorpusTests
{
    [Test]
    public void SkyFog_APointOfViewRecordingStartedMidMatch_IsTheSkyboxsFog()
    {
        DemoTimeline timeline = CorpusPlay.Of(
            Corpus.Demo("tf2-2013-build1729296-spec-pov-cp_granary"));

        // The last state the recording reached: the baseline arrives once, before the first packet.
        timeline.At(timeline.LastTick - 1).SkyFog.ShouldNotBeNull(
            "the player's m_skybox3d rides the CTFPlayer instance baseline only dem_stringtables carries");
    }

    [Test]
    public void Precached_APointOfViewRecordingWhoseModelOnlyTheBlockPrecaches_IncludesIt()
    {
        // Measured with the `stringtables-block` probe: of every table this demo's block carries,
        // modelprecache entry 552 is the one no earlier create or update stated. Kept on the viaduct
        // POV (2026-10-29): the same probe finds no block-only modelprecache entry on any of the ten
        // scripted cp_granary specimens from 2009 on, and protocols 11 and 14 carry no block at all.
        // The recording left gcor that day (the owner's call): read from lcor here, and
        // ModelPathsStringTablesBlockTests writes its shape into a demo for CI.
        DemoTimeline timeline = CorpusPlay.Of(
            Corpus.Demo("tf2-2011-build4604-pov-koth_viaduct"));

        timeline.Precached.ShouldContain(arrival => arrival.Name == "models/props_forest/bird.mdl");
    }
}
