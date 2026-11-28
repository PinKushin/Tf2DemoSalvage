using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A server pause on a real recording holds what is drawn (B880 review 12b, item 3): `CL_ReadPackets` (engine.dll x64
/// PE stamp <c>0x6AC41507</c>, <c>0x18008e4f0</c>) advances the client tick only while `!cl.IsPaused()`.
/// </summary>
/// <remarks>
/// **The specimen**: `demostf-cp_gullywash_f9-2026-08-09-0326` (lcor), a SourceTV match with one pause, measured with the
/// `tick-offset` probe: `svc_SetPause` true in the packet at demo 5,325 (server 31,858), false at 6,742 (server 31,859);
/// SourceTV wrote no packet between. The engine holds the client tick on frames 5,326 to 6,742, so every frame of the
/// pause draws the same target. Skips where the file is absent, so under `TF2DEMOSALVAGE_GCOR_ONLY=1`; the same
/// measurement through the `pause-hold` probe: 13 players held, 0 moved; with the pause unmodelled, 2 held, 11 moved.
/// </remarks>
public sealed class ServerPauseCorpusTests
{
    private const string Specimen = "demostf-cp_gullywash_f9-2026-08-09-0326";

    /// <summary>
    /// **Every track draws at the pause's last frame what it drew at its first.** Without the pause the target runs on
    /// through the 1,417 ticks with no packet, so a player moving when the pause began is drawn mid-move at 5,326 and at
    /// its last state by 6,741. The clock the tracks used is the control: lag 0 before, 1,416 at 6,741.
    /// </summary>
    [Test]
    public void At_EveryFrameOfAServerPause_DrawsWhatItsFirstFrameDrew()
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo(Specimen));
        ScenePropTrack[] alive = [.. timeline.PlayerTracks.Where(track => track.At(5326d) is not null && track.At(6741d) is not null)];

        alive.Length.ShouldBeGreaterThan(0, "the control: players are alive across the pause");
        (alive[0].Clock.LagAt(5325d), alive[0].Clock.LagAt(6741d)).ShouldBe((0, 1416));

        foreach (ScenePropTrack track in alive)
        {
            ScenePose first = track.At(5326d)!.Value;
            ScenePose last = track.At(6741d)!.Value;

            (last.X, last.Y, last.Z).ShouldBe((first.X, first.Y, first.Z), $"entity {track.EntityIndex}");
        }
    }
}
