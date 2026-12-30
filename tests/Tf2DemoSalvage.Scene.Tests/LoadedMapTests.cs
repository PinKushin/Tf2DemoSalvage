using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What a map load resolves for the demo it is read with.</summary>
public sealed class LoadedMapTests
{
    /// <summary>
    /// **Both teams' crit-boost glows are loaded for any demo** (B903 part 5): <c>CTFPlayer::Precache</c> precaches
    /// <c>critgun_weaponmodel_red</c> and <c>_blu</c> for every player (tf_player.cpp:3034-3035), and nothing else in a demo
    /// names them — the glow is made on the client (tf_player_shared.cpp:7578-7584). Left out, their materials resolved
    /// only when another effect shared them, and a demo with none drew the glow as nothing. The control: the map viewer, with
    /// no demo, wants no system at all.
    /// </summary>
    [Test]
    public void ParticleSystemsUsed_AnyDemo_HasBothTeamsCritGlows()
    {
        GameContent game = GameContent.Open(folder: null, NullLoggerFactory.Instance);
        DemoPreRead read = DemoPreRead.Read(SyntheticPlayer.DemoWithResource(66, (1, 2, 3)));

        List<string> used = LoadedMap.ParticleSystemsUsed(game, read.Precached, [], []);

        (used.Contains("critgun_weaponmodel_red"), used.Contains("critgun_weaponmodel_blu")).ShouldBe((true, true));

        // Every projectile's trail likewise, made on the client with no message naming it (B1025).
        Core.Scene.ProjectileTrails.Systems.ShouldBeSubsetOf(used);
        LoadedMap.ParticleSystemsUsed(game, null, [], []).ShouldBeEmpty();
    }

    /// <summary>
    /// **Every beam variant <c>CWeaponMedigun::Precache</c> names is loaded for both teams** (tf_weapon_medigun.cpp:349-363),
    /// the targeted pair too, though no table and no recorded beam names them: a 2008 server precached no targeted beam,
    /// which this client draws (D283 group G 3c, `particle-walks-vs-table`). The control is the empty table's own count:
    /// nothing in it names a beam.
    /// </summary>
    [Test]
    public void ParticleSystemsUsed_ADemoWithNoBeams_HasEveryBeamVariantForBothTeams()
    {
        GameContent game = GameContent.Open(folder: null, NullLoggerFactory.Instance);
        DemoPreRead read = DemoPreRead.Read(SyntheticPlayer.DemoWithResource(66, (1, 2, 3)));

        List<string> used = LoadedMap.ParticleSystemsUsed(game, read.Precached, [], []);

        read.Precached.ShouldNotContain(arrival => arrival.Name.StartsWith("medicgun_beam", System.StringComparison.Ordinal));
        used.ShouldContain("medicgun_beam_red_targeted");
        used.ShouldContain("medicgun_beam_blue_targeted");
        used.ShouldContain("medicgun_beam_red_invun");
        used.ShouldContain("medicgun_beam_blue");
    }

    /// <summary>What the client makes by itself is loaded whether or not any table names it (B1307, B1308).</summary>
    [Test]
    public void ParticleSystemsUsed_WithNoTable_HasTheClientsOwn()
    {
        DemoPreRead read = DemoPreRead.Read(
            SyntheticDemo.From(SyntheticDemo.DefaultProtocol, SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], []))));

        List<string> used = LoadedMap.ParticleSystemsUsed(GameContent.Open(folder: null, NullLoggerFactory.Instance), read.Precached, [], []);

        used.ShouldContain("speech_mediccall");
        used.ShouldContain("dispenser_heal_blue");
        used.ShouldContain("crit_text");
    }

    /// <summary>
    /// **Every name in the demo's <c>ParticleEffectNames</c> table is loaded, whether or not a message names it** (B905):
    /// the client precaches each entry as it arrives (<c>OnParticleSystemStringTableChanged</c>,
    /// cdll_client_int.cpp:1854-1858, installed on that table at :1921-1926), and the server's <c>CTFPlayer::Precache</c>
    /// puts every player's systems there (tf_player.cpp:3003-3065), so <c>spell_overheal_red</c> is ready before any effect asks
    /// for it. Both tables arrive as the demo's own <c>svc_CreateStringTable</c>s, so the routing into the pre-read is under
    /// test too. The control is a name held only by the <c>EffectDispatch</c> table, a list of effect names and not of
    /// particle systems, which must not be loaded.
    /// </summary>
    [Test]
    public void ParticleSystemsUsed_ANameOnlyTheParticleTableHolds_IsLoaded()
    {
        GameContent game = GameContent.Open(folder: null, NullLoggerFactory.Instance);
        DemoPreRead read = DemoPreRead.Read(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                SyntheticDemo.StringTable("ParticleEffectNames", [("spell_overheal_red", [])]),
                SyntheticDemo.StringTable("EffectDispatch", [("ParticleEffect", []), ("spell_overheal_blu", [])]))));

        List<string> used = LoadedMap.ParticleSystemsUsed(game, read.Precached, [], []);

        (used.Contains("spell_overheal_red"), used.Contains("spell_overheal_blu")).ShouldBe((true, false));
    }

    /// <summary>
    /// **The same, when the table arrives in the <c>dem_stringtables</c> block** (B905 retro review): a recording
    /// started mid-match finds its precache there (B452), and the probe reads <c>b903_local</c>'s 6,054 names from
    /// that block (that no create also carries them is interpolated, RISKS B905). The pre-read routes the block's
    /// tables as creates. The control is again <c>EffectDispatch</c>.
    /// </summary>
    [Test]
    public void ParticleSystemsUsed_ANameOnlyTheBlocksParticleTableHolds_IsLoaded()
    {
        GameContent game = GameContent.Open(folder: null, NullLoggerFactory.Instance);
        DemoPreRead read = DemoPreRead.Read(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            SyntheticDemo.StringTables(
                0,
                ("ParticleEffectNames", [("spell_overheal_red", null)]),
                ("EffectDispatch", [("ParticleEffect", null), ("spell_overheal_blu", null)]))));

        List<string> used = LoadedMap.ParticleSystemsUsed(game, read.Precached, [], []);

        (used.Contains("spell_overheal_red"), used.Contains("spell_overheal_blu")).ShouldBe((true, false));
    }
}
