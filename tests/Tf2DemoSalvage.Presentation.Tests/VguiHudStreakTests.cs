using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The streak banner's duck level-up stream across a seek's reset frame (D270, above Valve; B876 review 10).</summary>
public sealed class VguiHudStreakTests
{
    /// <summary>
    /// **A seek draws the duck level-up banner the playthrough draws** (D270, above Valve; B876 review 10): `#Msg_DuckLevelup1-3`
    /// is the banner's own stream's draw (tf_hud_deathnotice.cpp:513), one per banner. The recorder levels his duck every 40
    /// ticks from 20; a seek to 950 hears a reset frame at its window's first tick (817), the host landed there carrying the
    /// banners to it (<see cref="HudCarry"/>), replaying the events of the 200 ticks before, then the window a tick a frame.
    /// With another demo's eleven level-ups heard first (the session's stream moved on), the banners the seek shows from 817 to
    /// 950 are the playthrough's — red with the stream not restored: it went on from the other demo's draws.
    /// </summary>
    [Test]
    public void Frame_ASeeksResetFrame_DrawsThePlaythroughsDuckLevelUps()
    {
        const int first = 817;
        List<string> played = Banners(Hud(), 0, 950, after: first + 1);

        played.Count.ShouldBe(4, "the control: 820, 860, 900 and 940 level up in the window");

        VguiHud sought = Hud();

        // Whatever the viewer played before: another demo's level-ups, which move the session's stream.
        Banners(sought, 5000, 5440, after: 5000);

        HudGameEvent[] window = [.. Ducks.Where(static tick => tick is > first - 200 and <= first).Select(static tick => Duck(tick))];

        sought.CarryBefore = static () => CarryAt(first);
        sought.Frame(At(first), window, reset: true, paint: false);
        sought.CarryBefore = null;

        Banners(sought, first + 1, 950, after: first + 1).ShouldBe(played);
    }

    /// <summary>
    /// **With `cl_hud_killstreak_display_time` 0 no banner is made, so none is drawn** (`AddStreakMsg`,
    /// tf_hud_deathnotice.cpp:1187-1195): a seek under it leaves the stream where a HUD that heard nothing has it.
    /// </summary>
    [Test]
    public void Frame_AResetFrameWithTheBannersOff_LeavesTheStreamAtItsStart()
    {
        const int first = 817;
        VguiHud sought = Hud();

        sought.CarryBefore = static () => CarryAt(first);
        sought.Frame(At(first) with { ConVars = new HudConVars(null, static _ => "0") }, null, reset: true, paint: false);
        sought.CarryBefore = null;

        Banners(sought, first + 1, 950, after: first + 1).ShouldBe(Banners(Hud(), first + 1, 950, after: first + 1));
    }

    /// <summary>
    /// **The carry counts each banner once, and none for a level-up `AddStreakMsg` refuses** (tf_hud_deathnotice.cpp:1187-1195):
    /// of 21 level-ups to 2 by tick 850 and one to 0 at 830 (under `MinStreakForType`'s 1), 21.
    /// </summary>
    [Test]
    public void HearFrame_ARefusedLevelUp_CountsOnlyTheBannersMade() => CarryAt(850).DuckBanners.ShouldBe(21);

    /// <summary>The carry of a host that played the ducks' demo to a tick.</summary>
    private static HudCarry CarryAt(int tick)
    {
        DemoHost host = Hosted.At(DucksDemo(), tick);

        host.PlaybackTick.ShouldBe(tick, "the control: the host stands there");
        return host.Hud.ShouldBeOfType<HudCarry>();
    }

    /// <summary>A point-of-view demo of the ducks' level-ups to 2 before tick 1000, and one to 0 at 830.</summary>
    internal static byte[] DucksDemo()
    {
        static DemoCommand LevelUp(int at, short level) => SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            at,
            new GameEventListMessage([new GameEventDefinition(1, "duck_xp_level_up", [new GameEventField("level", GameEventValueType.Short)])]),
            new GameEventMessage(1, "duck_xp_level_up", new Dictionary<string, object?> { ["level"] = level }));

        return HudCarryTests.PovDemo([.. Ducks.Where(static at => at < 1000).Select(static at => LevelUp(at, 2)), LevelUp(830, 0)]);
    }

    /// <summary>`resource/tf_english.txt` with the three level-up messages.</summary>
    internal static byte[] Strings { get; } =
    [
        .. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("""
            "lang"
            {
                "Language" "English"
                "Tokens"
                {
                    "Msg_DuckLevelup1" "one %s1 %s2"
                    "Msg_DuckLevelup2" "two %s1 %s2"
                    "Msg_DuckLevelup3" "three %s1 %s2"
                }
            }
            """),
    ];

    /// <summary>The ticks the recorder's duck levels up at, in both demos.</summary>
    private static IEnumerable<int> Ducks => Enumerable.Range(0, 200).Select(static at => 20 + (at * 40));

    /// <summary>
    /// Plays one frame a tick from <paramref name="from"/> to <paramref name="to"/>, each hearing its tick's level-up; the banners
    /// shown from <paramref name="after"/>, one per level-up.
    /// </summary>
    private static List<string> Banners(VguiHud hud, int from, int to, int after)
    {
        HashSet<int> ducks = [.. Ducks];
        List<string> shown = [];

        for (int tick = from; tick <= to; tick++)
        {
            bool levels = ducks.Contains(tick);

            hud.Frame(At(tick), levels ? [Duck(tick)] : null, paint: false);

            if (levels && tick >= after)
            {
                shown.Add(hud.DeathNotice.Streak.ShouldNotBeNull().Text);
            }
        }

        return shown;
    }

    /// <summary>The ticks' length: TF2's.</summary>
    private const float Interval = 0.015f;

    /// <summary>The recorder in game at a tick, the banner shown for three seconds.</summary>
    private static HudState At(int tick)
    {
        Dictionary<string, string> client = new() { ["cl_hud_killstreak_display_time"] = "3" };

        return new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 125, Alive: true)
        {
            CurTime = tick * Interval,
            RealTime = tick * Interval,
            LocalIndex = 1,
            ConVars = new HudConVars(null, client.GetValueOrDefault),
        };
    }

    /// <summary>The recorder's duck reaching level 2 at a tick.</summary>
    private static HudGameEvent Duck(int tick) =>
        new(
            new SceneGameEvent(tick, "duck_xp_level_up", new Dictionary<string, object?> { ["level"] = 2 }, new Dictionary<int, PlayerInfo>
            {
                [1] = new PlayerInfo("Recorder", 11, string.Empty, 1, false, false),
            }) { Read = 0 },
            tick * Interval,
            [new ScenePlayer(1, 0f, 0f, 0f, 2, 125, 1)],
            1,
            default,
            "maps/cp_test.bsp",
            0) { RealTime = tick * Interval };

    /// <summary>A HUD over an empty scheme whose strings hold the three level-up messages.</summary>
    private static VguiHud Hud()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["resource/ClientScheme.res"] = [],
            ["resource/tf_english.txt"] = Strings,
        };
        VguiSurfaceHost host = new(files.GetValueOrDefault, _ => null, new FpsPanelTests.SolidGdi(), _ => (0, 0));
        VguiHud hud = new(host, new EntityModelSet());

        host.BeginFrame(640, 480);

        return hud;
    }
}
