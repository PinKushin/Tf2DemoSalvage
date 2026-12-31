using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFHudDeathNotice` over `CHudBaseDeathNotice` (game/client/tf/tf_hud_deathnotice.cpp, hud_basedeathnotice.cpp).</summary>
/// <remarks>
/// A 640 × 480 viewport. Players: 1 "Recorder" (user 11, RED), 2 "Scout" (user 12, BLU), 3 "Medic" (user 13, BLU),
/// 4 "Pyro" (user 14, RED). `d_scattergun`, `dneg_scattergun`, `d_skull_tf`, `d_crit` and `leaderboard_dominated` exist.
/// </remarks>
public sealed partial class TfHudDeathNoticeConformanceTests
{
    private const string SharedDefs = "src/game/shared/tf/tf_shareddefs.h";

    [Test]
    public void HandleGameEvent_AKill_NamesBothSidesWithTheirTeamsAndTheWeaponIcon()
    {
        TfHudDeathNotice feed = Feed();

        feed.HandleGameEvent(Death(attacker: 12, victim: 14, weapon: "scattergun"));

        DeathNoticeItem notice = feed.Notices.ShouldHaveSingleItem();
        (notice.KillerName, notice.KillerTeam, notice.VictimName, notice.VictimTeam).ShouldBe(("Scout", 3, "Pyro", 2));
        notice.IconDeath!.ShortName.ShouldBe("d_scattergun");
        notice.LocalPlayerInvolved.ShouldBeFalse();
        notice.CreationTime.ShouldBe(10f);
    }

    /// <summary>
    /// A name has its team's color though the recorder never was near him, and the client so has no entity of him: `g_PR->GetTeam` is the player resource's
    /// (c_playerresource.cpp:172), which has everyone (B1321).
    /// </summary>
    [Test]
    public void HandleGameEvent_OnesTheRecorderNeverSaw_HaveTheirTeams()
    {
        HudGameEvent death = Death(attacker: 12, victim: 14, weapon: "scattergun");
        DeathNoticeItem notice = Fed(death with
        {
            Players = [],
            Resource = [new SceneScoreboardPlayer(2) { Team = 3, PlayerClass = 1 }, new SceneScoreboardPlayer(4) { Team = 2, PlayerClass = 7 }],
        }).Notices[0];

        (notice.KillerTeam, notice.VictimTeam).ShouldBe((3, 2));
        Fed(death with { Players = [] }).Notices[0].KillerTeam.ShouldBe(0, "the control");
    }

    [Test]
    public void HandleGameEvent_TheRecorderInvolved_TakesTheInvertedIcon() =>
        Fed(Death(attacker: 12, victim: 11, weapon: "scattergun")).Notices[0].IconDeath!.ShortName.ShouldBe("dneg_scattergun");

    [Test]
    public void HandleGameEvent_AnUnknownWeapon_FallsBackToTheSkull() =>
        Fed(Death(attacker: 12, victim: 14, weapon: "nosuchgun")).Notices[0].IconDeath!.ShortName.ShouldBe("d_skull_tf");

    [Test]
    public void HandleGameEvent_ACritical_CarriesTheCritGlow()
    {
        DeathNoticeItem notice = Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", damageBits: 1 << 20)).Notices[0];

        notice.Crit.ShouldBeTrue();
        notice.IconCritDeath!.ShortName.ShouldBe("d_crit");
    }

    [Test]
    public void HandleGameEvent_AnAssist_JoinsTheNamesWithAPlus() =>
        Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", assister: 13)).Notices[0].KillerName.ShouldBe("Scout + Medic");

    [Test]
    public void HandleGameEvent_ADomination_AddsALineAfterTheKill()
    {
        TfHudDeathNotice feed = Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", deathFlags: 0x0001));

        feed.Notices.Count.ShouldBe(2);
        feed.Notices[1].InfoText.ShouldBe("is DOMINATING");
        feed.Notices[1].IconDeath!.ShortName.ShouldBe("leaderboard_dominated");
        (feed.Notices[1].KillerName, feed.Notices[1].VictimName).ShouldBe(("Scout", "Pyro"));
    }

    [Test]
    public void HandleGameEvent_ADominationByTheRecorder_PlaysGameDomination()
    {
        Fed(Death(attacker: 11, victim: 14, weapon: "scattergun", deathFlags: 0x0001), out List<string> sounds);

        sounds.ShouldBe(["Game.Domination"]);
    }

    [Test]
    public void HandleGameEvent_ADominationOfTheRecorder_PlaysGameNemesis()
    {
        Fed(Death(attacker: 12, victim: 11, weapon: "scattergun", deathFlags: 0x0001), out List<string> sounds);

        sounds.ShouldBe(["Game.Nemesis"]);
    }

    [Test]
    public void HandleGameEvent_ARevengeKillNotInvolvingTheRecorder_PlaysNoSound()
    {
        Fed(Death(attacker: 12, victim: 13, weapon: "scattergun", deathFlags: 0x0001), out List<string> sounds);

        sounds.ShouldBeEmpty("neither side is the local player, so `PlayRivalrySounds` returns before naming a sound");
    }

    [Test]
    public void HandleGameEvent_ARevengeKillByTheRecorder_PlaysGameRevenge()
    {
        Fed(Death(attacker: 11, victim: 14, weapon: "scattergun", deathFlags: 0x0004), out List<string> sounds);

        sounds.ShouldBe(["Game.Revenge"]);
    }

    [Test]
    public void HandleGameEvent_APenetrationKill_PlaysGamePenetrationKill()
    {
        Fed(Death(attacker: 12, victim: 14, weapon: "sniperrifle", penetrateCount: 1), out List<string> sounds);

        sounds.ShouldBe(["Game.PenetrationKill"]);
    }

    [Test]
    public void HandleGameEvent_APenetratingRevengeByTheRecorder_PlaysThePenetrationSoundFirst()
    {
        Fed(Death(attacker: 11, victim: 14, weapon: "sniperrifle", deathFlags: 0x0004, penetrateCount: 1), out List<string> sounds);

        sounds.ShouldBe(["Game.PenetrationKill", "Game.Revenge"], "tf_hud_deathnotice.cpp:894 emits before the rivalry block at :903");
    }

    [Test]
    public void HandleGameEvent_APenetrationKillInMannVsMachine_PlaysNoSound()
    {
        Fed(Death(attacker: 12, victim: 14, weapon: "sniperrifle", penetrateCount: 1, rules: new SceneGameRules(true, 0, false)), out List<string> sounds);

        sounds.ShouldBeEmpty("`bPenetrateSound` is forced false in MvM (tf_hud_deathnotice.cpp:887)");
    }

    [Test]
    public void HandleGameEvent_AFifthKillByTheRecorder_PlaysGameKillStreak()
    {
        Fed(Death(attacker: 11, victim: 14, weapon: "scattergun", killStreakTotal: 5), out List<string> sounds);

        sounds.ShouldBe(["Game.KillStreak"]);
    }

    [Test]
    public void HandleGameEvent_AFifthKillByAnotherPlayer_PlaysNoSound()
    {
        Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", killStreakTotal: 5), out List<string> sounds);

        sounds.ShouldBeEmpty("`iLocalPlayerIndex == iKillerID` gates the streak sound (tf_hud_deathnotice.cpp:534)");
    }

    [Test]
    public void HandleGameEvent_AFall_IsSelfInflictedWithTheFallText()
    {
        DeathNoticeItem notice = Fed(Death(attacker: 0, victim: 14, weapon: "world", damageBits: 1 << 5)).Notices[0];

        notice.SelfInflicted.ShouldBeTrue();
        notice.KillerName.ShouldBe(string.Empty);
        notice.InfoText.ShouldBe("fell to a clumsy, painful death");
    }

    [Test]
    public void HandleGameEvent_AFeignedDeathOfATeammate_IsNotShown() =>
        Fed(Death(attacker: 12, victim: 4 + 10, weapon: "scattergun", deathFlags: 0x0020)).Notices.ShouldBeEmpty("the Pyro is on the recorder's team");

    [Test]
    public void HandleGameEvent_AFeignedDeathOfAnEnemy_IsShown() =>
        Fed(Death(attacker: 14, victim: 12, weapon: "flamethrower", deathFlags: 0x0020)).Notices.Count.ShouldBe(1);

    [Test]
    public void HandleGameEvent_AFlagPickupInMannVsMachine_IsDropped()
    {
        TfHudDeathNotice feed = Feed();

        feed.HandleGameEvent(Fire("teamplay_flag_event", new() { ["eventtype"] = 1, ["player"] = 2 }, rules: new SceneGameRules(true, 0, false)));

        feed.Notices.ShouldBeEmpty();
    }

    [Test]
    public void HandleGameEvent_ACapture_NamesTheCappersAndTakesTheTeamIcon()
    {
        TfHudDeathNotice feed = Feed();

        feed.HandleGameEvent(Fire("teamplay_point_captured", new() { ["cpname"] = "Point A", ["cappers"] = "\u0002\u0003" }));

        DeathNoticeItem notice = feed.Notices.ShouldHaveSingleItem();
        (notice.KillerName, notice.KillerTeam, notice.VictimName).ShouldBe(("Scout, Medic", 3, "Point A"));
        notice.Icon.ShouldBe("d_bluecapture");
        notice.InfoText.ShouldBe("captured");
    }

    [Test]
    public void RetireExpiredDeathNotices_PastSixSeconds_RemovesTheOthersButKeepsTheRecordersForTwelve()
    {
        TfHudDeathNotice feed = Feed();

        feed.HandleGameEvent(Death(attacker: 12, victim: 14, weapon: "scattergun"));
        feed.HandleGameEvent(Death(attacker: 12, victim: 11, weapon: "scattergun"));
        // Created at 10: the other line lasts to 16, the recorder's to 22 — 20 is past both 16 and 10 + 1.5 × 6.
        feed.RetireExpiredDeathNotices(20f);

        feed.Notices.ShouldHaveSingleItem().VictimName.ShouldBe("Recorder");
    }

    [Test]
    public void RetireExpiredDeathNotices_OverTheMaximum_DropsTheOldestNotInvolvingTheRecorderFirst()
    {
        TfHudDeathNotice feed = Feed();

        feed.HandleGameEvent(Death(attacker: 12, victim: 11, weapon: "scattergun"));

        for (int i = 0; i < 4; i++)
        {
            feed.HandleGameEvent(Death(attacker: 12, victim: 14, weapon: "scattergun"));
        }

        feed.RetireExpiredDeathNotices(10f);

        feed.Notices.Count.ShouldBe(4);
        feed.Notices[0].VictimName.ShouldBe("Recorder", "the recorder's line outranks an older-than-it non-local one");
    }

    [Test]
    public void Paint_OneKill_DrawsItsRoundedBackgroundAgainstTheRightEdge()
    {
        TfHudDeathNotice feed = Feed();
        TextRecorder surface = new();

        feed.HandleGameEvent(Death(attacker: 12, victim: 14, weapon: "scattergun"));
        feed.Paint(surface, Context(surface, Files()));

        // No font: text is zero wide, so the line is the margins (2 × XRES(10) = 20) and the icon (96 wide, 32 tall, scaled
        // to 16 − YRES(2) = 14 → 42 wide). Right-justified in 200: x 138 to 200, y YRES(2) + 1 = 3 to 2 + 16 − 1 = 17.
        string polygon = surface.Calls.Single(call => call.StartsWith("polygon ", System.StringComparison.Ordinal));
        string[] corners = polygon["polygon ".Length..].Split(' ');

        // The corner radius is 3: the top-left arc runs from (x0, y0 + 3) to (x0 + 3, y0), the top-right from (x1 − 3, y0).
        corners.Length.ShouldBe(40);
        corners[0].ShouldBe("138,6");
        corners[9].ShouldBe("141,3");
        corners[10].ShouldBe("197,3");
        corners[19].ShouldBe("200,6");
        // The icon after the margin, 42 × 14, centred in the 16-tall line: (16 − 14) / 2 below its top.
        surface.SubRects.ShouldContain(rect => rect.StartsWith("148 3 190 17", System.StringComparison.Ordinal));
    }

    /// <summary>`TFViewport::GetDeathMessageStartHeight` (tf_viewport.cpp:397-412, B1353): under the spectator's bar while its panel is shown.</summary>
    [TestCase(true, "141,36")]
    [TestCase(false, "141,3")]
    public void Paint_BesideTheSpectatorsPanel_HangsUnderItsBar(bool shown, string corner)
    {
        TfHudDeathNotice feed = Feed();
        TextRecorder surface = new();
        TfSpectatorGui gui = new(new HudViewport()) { Visible = shown };
        gui.TopBar.Tall = 33;
        feed.SpectatorGui = gui;

        feed.HandleGameEvent(Death(attacker: 12, victim: 14, weapon: "scattergun"));
        feed.Paint(surface, Context(surface, Files()));

        surface.Calls.Single(static call => call.StartsWith("polygon ", System.StringComparison.Ordinal)).Split(' ')[10].ShouldBe(corner);
    }

    [Test]
    public void StreakUpdated_AFifthKill_ShowsTheFirstTierInTeamAndTierColours()
    {
        TfHudDeathNotice feed = Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", killStreakTotal: 5));
        TfStreakNotice banner = feed.Streak!;

        (banner.CurrentStreakCount, banner.CurrentStreakType).ShouldBe((5, TfStreakType.Kills));
        banner.Text.ShouldBe("\u0002Scout\u0001 is on a \u0003spree\u0001 (5)");
        banner.ColorChanges.ShouldBe(
        [
            (0, ((byte)153, (byte)204, (byte)255, (byte)120)),
            (6, ((byte)235, (byte)226, (byte)202, (byte)120)),
            (16, ((byte)112, (byte)176, (byte)74, (byte)120)),
            (22, ((byte)235, (byte)226, (byte)202, (byte)120)),
        ]);
    }

    [TestCase(4, 0)]
    [TestCase(6, 0)]
    [TestCase(25, 25)]
    public void StreakUpdated_OffAMilestone_ShowsNothing(int streak, int shown) =>
        Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", killStreakTotal: streak)).Streak!.CurrentStreakCount.ShouldBe(shown);

    [Test]
    public void StreakEnded_TenOrMore_NamesBothSides() =>
        Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", killStreakVictim: 12)).Streak!.Text.ShouldBe("Scout ended Pyro's 12");

    [Test]
    public void Paint_PastTheDisplayTime_HidesTheBannerAndForgetsTheStreak()
    {
        TfHudDeathNotice feed = Fed(Death(attacker: 12, victim: 14, weapon: "scattergun", killStreakTotal: 5));
        TfStreakNotice banner = feed.Streak!;
        HudViewport viewport = (HudViewport)feed.Parent!;

        // Shown at realtime 0 plus half a second for tier 1: still there at 3.4, gone after 3.5.
        viewport.Think(new HudState(true, true, 0, 1, true, RealTime: 3.4f));
        banner.Paint(new TextRecorder(), viewport.Context!);
        banner.CurrentStreakCount.ShouldBe(5);

        viewport.Think(new HudState(true, true, 0, 1, true, RealTime: 3.6f));
        banner.Paint(new TextRecorder(), viewport.Context!);

        (banner.Visible, banner.CurrentStreakCount).ShouldBe((false, 0));
    }

    [Test]
    public void TfCustomKills_EveryValue_IsValves()
    {
        RequireTheSdk();
        IReadOnlyDictionary<string, int> custom = SourceSdk.Enumerators(SharedDefs, "ETFDmgCustom");

        new Dictionary<string, int>
        {
            ["TF_DMG_CUSTOM_HEADSHOT"] = TfCustomKills.Headshot,
            ["TF_DMG_CUSTOM_BACKSTAB"] = TfCustomKills.Backstab,
            ["TF_DMG_CUSTOM_BURNING"] = TfCustomKills.Burning,
            ["TF_DMG_CUSTOM_SUICIDE"] = TfCustomKills.Suicide,
            ["TF_DMG_CUSTOM_BURNING_ARROW"] = TfCustomKills.BurningArrow,
            ["TF_DMG_CUSTOM_FLYINGBURN"] = TfCustomKills.FlyingBurn,
            ["TF_DMG_CUSTOM_PUMPKIN_BOMB"] = TfCustomKills.PumpkinBomb,
            ["TF_DMG_CUSTOM_FISH_KILL"] = TfCustomKills.FishKill,
            ["TF_DMG_CUSTOM_EYEBALL_ROCKET"] = TfCustomKills.EyeballRocket,
            ["TF_DMG_CUSTOM_HEADSHOT_DECAPITATION"] = TfCustomKills.HeadshotDecapitation,
            ["TF_DMG_CUSTOM_MERASMUS_GRENADE"] = TfCustomKills.MerasmusGrenade,
            ["TF_DMG_CUSTOM_MERASMUS_ZAP"] = TfCustomKills.MerasmusZap,
            ["TF_DMG_CUSTOM_MERASMUS_DECAPITATION"] = TfCustomKills.MerasmusDecapitation,
            ["TF_DMG_CUSTOM_SPELL_SKELETON"] = TfCustomKills.SpellSkeleton,
            ["TF_DMG_CUSTOM_KART"] = TfCustomKills.Kart,
            ["TF_DMG_CUSTOM_GIANT_HAMMER"] = TfCustomKills.GiantHammer,
            ["TF_DMG_CUSTOM_SLAP_KILL"] = TfCustomKills.SlapKill,
            ["TF_DMG_CUSTOM_CROC"] = TfCustomKills.Croc,
            ["TF_DMG_CUSTOM_KRAMPUS_MELEE"] = TfCustomKills.KrampusMelee,
            ["TF_DMG_CUSTOM_KRAMPUS_RANGED"] = TfCustomKills.KrampusRanged,
        }.ShouldAllBe(pair => custom[pair.Key] == pair.Value);
    }

    [Test]
    public void TfWeaponIds_TheStackingWeapons_AreValves()
    {
        RequireTheSdk();
        IReadOnlyDictionary<string, int> weapons = SourceSdk.Enumerators(SharedDefs, "ETFWeaponType");

        (weapons["TF_WEAPON_BAT_FISH"], weapons["TF_WEAPON_THROWABLE"], weapons["TF_WEAPON_GRENADE_THROWABLE"], weapons["TF_WEAPON_SLAP"])
            .ShouldBe((TfWeaponIds.BatFish, TfWeaponIds.Throwable, TfWeaponIds.GrenadeThrowable, TfWeaponIds.Slap));
    }

    [Test]
    public void TfConditions_TheRunes_AreValvesInRuneOrder()
    {
        RequireTheSdk();
        IReadOnlyDictionary<string, int> conditions = SourceSdk.Enumerators(SharedDefs, "ETFCond");
        string[] runes = ["STRENGTH", "HASTE", "REGEN", "RESIST", "VAMPIRE", "REFLECT", "PRECISION", "AGILITY", "KNOCKOUT", "KING", "PLAGUE", "SUPERNOVA"];

        runes.Select(rune => conditions["TF_COND_RUNE_" + rune]).ShouldBe(TfConditions.Runes);
    }

    private static void RequireTheSdk()
    {
        if (!SourceSdk.Available)
        {
            Assert.Ignore(SourceSdk.Missing);
        }
    }

    private static TfHudDeathNotice Fed(HudGameEvent fired)
    {
        TfHudDeathNotice feed = Feed();

        feed.HandleGameEvent(fired);

        return feed;
    }

    private static void Fed(HudGameEvent fired, out List<string> sounds)
    {
        TfHudDeathNotice feed = Feed();
        List<string> heard = [];

        feed.SoundEmitter = heard.Add;
        feed.HandleGameEvent(fired);
        sounds = heard;
    }

    private static HudGameEvent Death(
        int attacker, int victim, string weapon, int assister = -1, int deathFlags = 0, int damageBits = 0, int killStreakTotal = 0,
        int killStreakVictim = 0, int penetrateCount = 0, SceneGameRules rules = default) =>
        Fire("player_death", new()
        {
            ["userid"] = victim,
            ["attacker"] = attacker,
            ["assister"] = assister,
            ["weapon"] = weapon,
            ["death_flags"] = deathFlags,
            ["damagebits"] = damageBits,
            ["kill_streak_total"] = killStreakTotal,
            ["kill_streak_victim"] = killStreakVictim,
            ["playerpenetratecount"] = penetrateCount,
        }, rules);

    private static HudGameEvent Fire(
        string name, Dictionary<string, object?> values, SceneGameRules rules = default, ScenePlayer[]? players = null,
        string map = "maps/cp_test.bsp", int vision = 0)
    {
        Dictionary<int, PlayerInfo> roster = new()
        {
            [1] = new PlayerInfo("Recorder", 11, string.Empty, 1, false, false),
            [2] = new PlayerInfo("Scout", 12, string.Empty, 2, false, false),
            [3] = new PlayerInfo("Medic", 13, string.Empty, 3, false, false),
            [4] = new PlayerInfo("Pyro", 14, string.Empty, 4, false, false),
        };
        players ??= Players();

        return new HudGameEvent(new SceneGameEvent(1000, name, values, roster) { Read = 0 }, 10f, players, 1, rules, map, vision);
    }

    /// <summary>The four players of the fixture: Recorder and Pyro RED, Scout and Medic BLU.</summary>
    private static ScenePlayer[] Players() =>
    [
        new(1, 0f, 0f, 0f, 2, 125, 1),
        new(2, 0f, 0f, 0f, 3, 125, 1),
        new(3, 0f, 0f, 0f, 3, 150, 5),
        new(4, 0f, 0f, 0f, 2, 175, 7),
    ];

    private static TfHudDeathNotice Feed(string fonts = "", bool streakIcons = false)
    {
        HudViewport viewport = new() { Wide = 640, Tall = 480 };
        TfHudDeathNotice feed = new(viewport) { Wide = 200, Tall = 100 };
        TextRecorder surface = new();
        VguiContext context = Context(surface, Files(streakIcons), fonts);

        viewport.Context = context;
        viewport.Icons = HudTextures.Load(context);
        feed.PerformApplySchemeSettings(context);

        return feed;
    }

    /// <summary>The icons: also every rune in both files, `d_australium`, and on request the streak icons in both forms.</summary>
    /// <remarks>The streak icons are opt-in: with `leaderboard_streak` loaded the banner sizes its label, which this fixture never schemes.</remarks>
    private static Dictionary<string, byte[]> Files(bool streakIcons = false)
    {
        string runes = string.Concat(RuneIconNames.Select(rune =>
            $"\"{rune}\" {{ \"dfile\" \"HUD/d_images\" \"dnegfile\" \"HUD/dneg_images\" \"x\" \"0\" \"y\" \"0\" \"width\" \"32\" \"height\" \"32\" }}\n"));
        string streak = streakIcons ? StreakIcons : string.Empty;

        return new()
        {
            ["scripts/mod_textures.txt"] = Encoding.UTF8.GetBytes($$"""
                "sprites/640_hud"
                {
                    TextureFileRefs { "dfile" { "prefix" "d_" } "dnegfile" { "prefix" "dneg_" } }
                    TextureData
                    {
                        "scattergun" { "dfile" "HUD/d_images" "dnegfile" "HUD/dneg_images" "x" "96" "y" "192" "width" "96" "height" "32" }
                        "skull_tf" { "dfile" "HUD/d_images" "x" "0" "y" "0" "width" "32" "height" "32" }
                        "crit" { "dfile" "HUD/d_images" "x" "0" "y" "32" "width" "96" "height" "32" }
                        "australium" { "dfile" "HUD/d_images" "x" "0" "y" "64" "width" "96" "height" "32" }
                        "leaderboard_dominated" { "file" "HUD/leaderboard_dominated" "x" "0" "y" "0" "width" "32" "height" "32" }
                        {{streak}}
                        {{runes}}
                    }
                }
                """),
        };
    }

    private const string StreakIcons = """
        "leaderboard_streak" { "file" "HUD/leaderboard_streak" "x" "0" "y" "0" "width" "32" "height" "32" }
        "leaderboard_streak_dneg" { "file" "HUD/leaderboard_streak_dneg" "x" "0" "y" "0" "width" "32" "height" "32" }
        "eotl_duck" { "file" "HUD/eotl_duck" "x" "0" "y" "0" "width" "32" "height" "32" }
        "eotl_duck_dneg" { "file" "HUD/eotl_duck_dneg" "x" "0" "y" "0" "width" "32" "height" "32" }
        """;

    /// <summary>`GetMannPowerIcon`'s names without their prefix, in `RuneTypes_t` order (tf_hud_deathnotice.cpp:1675–1686).</summary>
    private static readonly string[] RuneIconNames =
    [
        "mannpower_strength", "mannpower_haste", "mannpower_regen", "mannpower_resist", "mannpower_vamp", "mannpower_reflect",
        "mannpower_precision", "mannpower_agility", "mannpower_fist", "mannpower_king", "mannpower_plague", "mannpower_supernova",
    ];

    private static VguiContext Context(TextRecorder surface, Dictionary<string, byte[]> files, string fonts = "")
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes($"Scheme {{ Colors {{ }} Borders {{ }} Fonts {{ {fonts} }} }}"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);
        Dictionary<string, string> strings = new(System.StringComparer.OrdinalIgnoreCase)
        {
            ["Msg_Dominating"] = "is DOMINATING",
            ["DeathMsg_Fall"] = "fell to a clumsy, painful death",
            ["Msg_Captured"] = "captured",
            ["Msg_Captured_Multiple"] = "captured",
            ["Msg_KillStreak1"] = "\u0002%s1\u0001 is on a \u0003spree\u0001 (%s2)",
            ["Msg_KillStreak5"] = "%s1 still going (%s2)",
            ["Msg_KillStreakEnd"] = "%s1 ended %s2's %s3",
        };

        foreach ((string key, string text) in MoreStrings)
        {
            strings[key] = text;
        }

        VguiSchemeFonts schemeFonts = VguiSchemeFonts.Load(scheme, new VguiFontManager(new FakeGdi()), _ => null, "english", 480);

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, 480), scheme.Find("Fonts")!, 640, 480, "english", schemeFonts)
        {
            Surface = surface,
            Read = files.GetValueOrDefault,
            Localize = strings.GetValueOrDefault,
        };
    }
}
