using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// B876 changed how a prop's animation variables are latched, listed and drawn; a player's drawn origin must not move.
/// </summary>
/// <remarks>
/// **The output-level check for B876 review 3, item 11.** Every era's point-of-view and SourceTV specimen, each player's
/// drawn origin at every tick through `PlayersAt` — the call the presenter makes — folded by bits into one FNV-1a hash,
/// and each hash pinned to what the build before B876 drew (`02afc0757`, measured 2026-11-27 by this same test in a
/// scratch worktree of that commit, Debug). A hash, not a tolerance: "unchanged" means the same bits.
///
/// **Two controls, by sabotage, recorded in the commit.** The origin's interpolation fraction halved in
/// `ScenePropTrack.At` reddens all fourteen: the hash sees the drawn origin. B876's own animation latch gate made to
/// latch on every update leaves all fourteen green: the origin path does not read it, so "unchanged" is not luck of
/// the specimens. The drawn-player count beside each hash is a third: a hash over no players is a constant.
///
/// **A diagnostic since the merge of main (B880), not a gate** (B876 session 5l, item 1): B880 moved every stamp onto the
/// server's clock, so the drawn origins legitimately differ from `02afc0757`'s and all fourteen hashes moved. It reports
/// each hash and count beside the old pin and asserts nothing (D38: a measurement is not a test); the origin term is held
/// by the synthetic Core test instead.
/// </remarks>
[Explicit("A diagnostic: reports each era's drawn-origin hash against the pre-B876 pin (B876 session 5l, item 1)")]
public sealed class PlayerOriginCorpusDiagnostic
{
    [TestCase("tf2-2007-build3258-spec-pov-cp_granary", 0x25F7AAE47F1D7DA9UL, 28490)]
    [TestCase("tf2-2007-build3258-spec-stv-cp_granary", 0x4D909FC56FCD593EUL, 51515)]
    [TestCase("tf2-2008-build3420-spec-pov-cp_granary", 0xE503A1286F262DD3UL, 15850)]
    [TestCase("tf2-2008-build3420-spec-stv-cp_granary", 0x9C821F83B1806A14UL, 31282)]
    [TestCase("tf2-2009-build3862-spec-pov-cp_granary", 0xC7461ECD5692228AUL, 22638)]
    [TestCase("tf2-2009-build3862-spec-stv-cp_granary", 0x64DF2801020A8D23UL, 45441)]
    [TestCase("tf2-2010-build4231-spec-pov-cp_granary", 0x7C038359271B49BAUL, 18707)]
    [TestCase("tf2-2010-build4231-spec-stv-cp_granary", 0xE91EEF7DCA6ED6D3UL, 36017)]
    [TestCase("tf2-2011-build4604-spec-pov-cp_granary", 0xD538ACE3A1139608UL, 17658)]
    [TestCase("tf2-2011-build4604-spec-stv-cp_granary", 0x7C23861668738DACUL, 33412)]
    [TestCase("tf2-2013-build1729296-spec-pov-cp_granary", 0x55EF2ACDCDCD3271UL, 15957)]
    [TestCase("tf2-2013-build1729296-spec-stv-cp_granary", 0xCCD2CA1B16409DCEUL, 31726)]
    [TestCase("tf2-live-build11138802-spec-pov-cp_granary", 0x94651EEC5D532A65UL, 17788)]
    [TestCase("tf2-live-build11138802-spec-stv-cp_granary", 0xEA8C25E0C8700DC4UL, 35312)]
    public void PlayersAt_EveryTickOfAnEraSpecimen_DrawsTheOriginsTheBuildBeforeB876Drew(string demo, ulong expected, int drawn)
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo(demo));
        List<ScenePlayer> players = [];
        ulong hash = 14695981039346656037UL;
        int count = 0;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            players.Clear();
            timeline.PlayersAt(tick, players);

            foreach (ScenePlayer player in players)
            {
                hash = Fold(hash, tick);
                hash = Fold(hash, player.EntityIndex);
                hash = Fold(hash, BitConverter.SingleToInt32Bits(player.X));
                hash = Fold(hash, BitConverter.SingleToInt32Bits(player.Y));
                hash = Fold(hash, BitConverter.SingleToInt32Bits(player.Z));
                count++;
            }
        }

        TestContext.Out.WriteLine(
            $"{demo}: 0x{hash:X16}, {count} players drawn; pre-B876 0x{expected:X16}, {drawn}; " +
            (hash == expected && count == drawn ? "same" : "differs"));
    }

    private static ulong Fold(ulong hash, int value)
    {
        for (int shift = 0; shift < 32; shift += 8)
        {
            hash = (hash ^ (byte)(value >> shift)) * 1099511628211UL;
        }

        return hash;
    }
}
