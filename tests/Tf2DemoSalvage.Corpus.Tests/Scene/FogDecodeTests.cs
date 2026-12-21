
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The atmosphere each corpus demo's map networks, read end to end.
/// </summary>
/// <remarks>
/// **This class was written asserting the opposite and that is why B132 was found.** Its first
/// version measured a fog controller reaching the entity table with zero properties on every demo
/// in the corpus, said so as an assertion, and told a future reader in its own failure message to
/// replace it rather than relax it once the number changed. The cause was upstream and had nothing
/// to do with fog: <c>EntityStateTable.Apply</c> read <c>DecodedEntity.Properties</c>, which is what
/// the wire carried, where it wanted the entity's state — and an entering entity is a delta against
/// its class's instance baseline, so an entity whose whole state equals its baseline arrives
/// carrying nothing at all. Nineteen of one demo's 195 entities were empty that way.
///
/// **The values are pinned exactly, and they were confirmed from outside this project.** Each map's
/// own <c>env_fog_controller</c> keyvalues — the numbers a mapper typed into Hammer, read straight
/// out of the BSP entity lump by <c>MapFogProbe</c> in Content.Tests — match what the demo networks:
/// granary 225/225/225 to 14000, viaduct 213/174/221 to 6500, foundry 131/121/134 from 1707 to
/// 4634. Nothing this project wrote connects those two paths, so the agreement is evidence about
/// the decode rather than evidence that a fixture agrees with the code that produced it.
///
/// **Viaduct is the specimen that fixes the colour byte order.** A <c>color32</c> arrives as one
/// 32-bit int, and reading it reversed is the plausible failure; a grey map cannot tell the two
/// readings apart and viaduct's 213/174/221 can.
/// </remarks>
public sealed class FogDecodeTests
{
    [Test]
    public void Fog_OnTheViaductRecordings_MatchesTheMapsOwnKeyvalues()
    {
        // **The map is the independent source and viaduct is the discriminating one.** Hammer's
        // fogcolor for koth_viaduct is "213 174 221" — three distinct bytes, so red-in-the-low-byte
        // is proved by this rather than assumed. 14528213 is 0xDDAED5.
        //
        // Kept on the viaduct recording when the other era specimens moved to the scripted cp_granary
        // set (2026-10-29): granary's controller is "225 225 225" in the 2008, 2013 and live .bsp
        // (read from each map's entity lump), so equal channels cannot say which byte is red. The
        // recording then left gcor (the owner's call), so this reads it from lcor and skips without
        // it; FogSampleDecodeTests carries its wire values through a written demo on CI.
        SceneFog fog = OnlyFog("tf2-2011-build4604-stv-koth_viaduct.dem");

        fog.Start.ShouldBe(0f);
        fog.End.ShouldBe(6500f);
        fog.MaxDensity.ShouldBe(1f);

        fog.Red.ShouldBe(213f / 255f);
        fog.Green.ShouldBe(174f / 255f);
        fog.Blue.ShouldBe(221f / 255f);
    }

    [Test]
    public void Fog_OnAPovAndStvOfOneSession_HasTheSameRange()
    {
        // **Two recordings of one match, made by different clients**, which is the control this
        // corpus was built to provide. A POV demo is written by a player's client and a SourceTV
        // demo by the relay; they share a server and nothing else. Fog that decoded from an
        // artefact of one writer could not survive being read out of both.
        SceneFog pov = OnlyFog("tf2-2008-build3420-spec-pov-cp_granary.dem");
        SceneFog stv = OnlyFog("tf2-2008-build3420-spec-stv-cp_granary.dem");

        // The colour is left out: this controller blends two by the way the eye faces (viewrender.cpp:1553-1566), and the two
        // recordings face different ways.
        (pov.Start, pov.End, pov.MaxDensity, pov.Radial).ShouldBe((stv.Start, stv.End, stv.MaxDensity, stv.Radial));

        // And what cp_granary's own env_fog_controller says: 0 to 14000, density 0.8.
        stv.End.ShouldBe(14000f);
        stv.MaxDensity.ShouldBe(0.8f);
    }

    [Test]
    public void Fog_OnFoundry_KeepsTheMapsNonRoundStartAndEnd()
    {
        // **A range that starts well away from the camera, which the other specimens do not test.**
        // granary and viaduct both start at 0, so a reader that ignored m_fog.start entirely would
        // pass on either. cp_foundry starts at 1707 and ends at 4634 — numbers no default produces.
        // Kept on the foundry recording for that reason when the rest moved to cp_granary (2026-10-29);
        // it then left gcor, so this reads it from lcor, and FogSampleDecodeTests holds the values on CI.
        SceneFog fog = OnlyFog("tf2-2013-build1729296-stv-cp_foundry.dem");

        fog.Start.ShouldBe(1707f);
        fog.End.ShouldBe(4634f);
        fog.MaxDensity.ShouldBe(0.7f);

        fog.Red.ShouldBe(131f / 255f);
        fog.Green.ShouldBe(121f / 255f);
        fog.Blue.ShouldBe(134f / 255f);
    }

    /// <summary>The fog the host draws at the end of a demo, or a skip when the demo is absent.</summary>
    private static SceneFog OnlyFog(string name)
    {
        DemoTimeline timeline = CorpusPlay.Of(Corpus.Demo(name));

        return timeline.At(timeline.LastTick - 1).WorldFog.ShouldNotBeNull();
    }
}
