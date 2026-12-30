using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFHudSpectatorExtras` (tf_hud_spectator_extras.cpp), through the viewport's tick list and its paint (B1228).</summary>
/// <remarks>
/// The local player is entity 1. 2 is a RED soldier at the origin with 100 of 200 health, 3 a BLU one 100 units along x with 250 of 200. The
/// world-to-screen matrix maps world X to clip X and world Z to clip Y, both over 100, with w = 1, on a 640 × 480 screen; a letter is 10 wide.
/// </remarks>
public sealed class TfHudSpectatorExtrasConformanceTests
{
    private const int Red = 2, Blue = 3, Soldier = 3, Spy = 8;

    /// <summary>The element <see cref="Painted"/> made last.</summary>
    private static TfHudSpectatorExtras? _painted;

    private static readonly float[] WorldToScreen =
    [
        0.01f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f,
        0f, 0.01f, 0f, 0f,
        0f, 0f, 0f, 1f,
    ];

    /// <summary>
    /// `Paint` (:373-420): at the hull's top, 82 up, so clip y 0.82 and HUD y 43; the name 35 above it and centered, the bar's gray 70 by 6 ten above,
    /// and over it the share of health in the team's color, never more than whole.
    /// </summary>
    [Test]
    public void Paint_ASourceTvDemo_NamesBothTeamsWithTheirHealth()
    {
        List<string> calls = Painted(Watching());

        calls.ShouldBe(
        [
            "text Mate 188 58 58 255 at 300,8", "color 127 127 127 255", "fill 285 33 355 39", "color 188 58 58 255", "fill 285 33 320 39",
            "text Foe 124 168 196 255 at 625,8", "color 127 127 127 255", "fill 605 33 675 39", "color 124 168 196 255", "fill 605 33 675 39",
        ]);
    }

    /// <summary>`:187-213`: the one watched has no name, "but we still want them to glow", and in a chase nothing.</summary>
    [TestCase(ObserverModes.InEye, new[] { 2, 3 })]
    [TestCase(ObserverModes.Chase, new[] { 3 })]
    public void Paint_ThePlayerWatched_IsNotNamed(int mode, int[] glowing)
    {
        HudState state = Watching() with { ObserverMode = mode, ObserverTarget = 2 };

        Names(state).ShouldBe(["Foe"]);
        _painted!.Glowing.Select(static glow => glow.Entity).ShouldBe(glowing);
    }

    /// <summary>`:111-139`: who sees them, of a recorder's own demo.</summary>
    [TestCase(Red, true, 0, 1, "", TestName = "Paint_ALivingRecorder_SeesNobody")]
    [TestCase(Red, false, ObserverModes.Chase, 1, "Mate", TestName = "Paint_ADeadRecorder_SeesHisOwnTeam")]
    [TestCase(Red, false, ObserverModes.Chase, 2, "Mate,Foe", TestName = "Paint_ADeadRecorderWithXray2_SeesBothTeams")]
    [TestCase(Red, false, ObserverModes.FreezeCam, 2, "", TestName = "Paint_ADeadRecorderInTheFreezeCam_SeesNobody")]
    [TestCase(1, false, ObserverModes.Roaming, 1, "Mate,Foe", TestName = "Paint_ASpectator_SeesBothTeams")]
    [TestCase(1, false, ObserverModes.Roaming, 0, "", TestName = "Paint_ASpectatorWithoutXray_SeesNobody")]
    [TestCase(0, false, ObserverModes.Roaming, 1, "", TestName = "Paint_ARecorderWithNoTeam_SeesNobody")]
    public void Paint_ARecordersDemo_AsksWhoWatches(int team, bool alive, int mode, int xray, string seen) =>
        string.Join(",", Names(Watching() with
        {
            IsHltv = false, Team = team, Alive = alive, ObserverMode = mode, ConVars = TestConVars.Of(("tf_spec_xray", xray.ToString(System.Globalization.CultureInfo.InvariantCulture))),
        })).ShouldBe(seen);

    /// <summary>`:135`: just respawned he sees his team, if he wants to.</summary>
    [TestCase("1", "Mate")]
    [TestCase("0", "")]
    public void Paint_ARecorderJustRespawned_SeesHisOwnTeam(string wanted, string seen) =>
        string.Join(",", Names(Watching() with
        {
            IsHltv = false, Team = Red, Alive = true, ObserverMode = 0, Conditions = With(PlayerConditions.TeamGlows),
            ConVars = TestConVars.Of(("tf_enable_glows_after_respawn", wanted)),
        })).ShouldBe(seen);

    /// <summary>`:113`, `:376`: the watcher's switch, and the match summary.</summary>
    [Test]
    public void Paint_SwitchedOffOrAtTheSummary_IsNothing()
    {
        Painted(Watching() with { ConVars = TestConVars.Of(("tf_spec_xray_disable", "1")) }).ShouldBeEmpty();
        Painted(Watching() with { Rules = new SceneGameRules { ShowMatchSummary = true } }).ShouldBeEmpty();
    }

    /// <summary>`:158-166`, `:217-222`, `:235-238`: the dead and the cloaked foe are left out, and a foe who looks like his team has the name and health of whom he wears.</summary>
    [Test]
    public void Paint_ADeadRecorder_IsFooledByADisguiseAndNotShownTheCloaked()
    {
        ScenePlayer spy = new(3, 0f, 0f, 0f, Blue, 125, Spy)
        {
            EntityHealth = 125, MaxHealth = 125, DisguiseTeam = Red, DisguiseTarget = 2, DisguiseHealth = 25, Conditions = With(PlayerConditions.Disguised),
        };
        ScenePlayer cloaked = new(4, 0f, 0f, 0f, Blue, 125, Spy) { EntityHealth = 125, MaxHealth = 125, Conditions = With(PlayerConditions.Stealthed) };
        ScenePlayer dead = new(5, 0f, 0f, 0f, Red, 0, Soldier) { LifeState = 2 };
        HudState state = Watching() with { Players = [spy, cloaked, dead], IsHltv = false, Team = Red, Alive = false, ObserverMode = ObserverModes.Chase };

        Painted(state with { ConVars = TestConVars.Of(("tf_spec_xray", "1")) }).ShouldBe(
            ["text Mate 188 58 58 255 at 300,8", "color 127 127 127 255", "fill 285 33 355 39", "color 188 58 58 255", "fill 285 33 299 39"]);
        Names(state with { ConVars = TestConVars.Of(("tf_spec_xray", "2")) }).ShouldBe(["Mate"], "the cloaked stay hidden where every foe is shown");
        Names(Watching() with { Players = [spy, cloaked, dead] }).ShouldBe(["Foe", "Cloaked"], "SourceTV sees who they are");
        Names(state with { Players = [spy with { DisguiseTeam = 1 }], ConVars = TestConVars.Of(("tf_spec_xray", "1")) }).ShouldBeEmpty("disguised, but not as one of his");
        Names(state with { Players = [spy with { DisguiseTarget = 9 }], ConVars = TestConVars.Of(("tf_spec_xray", "1")) }).ShouldBe(["Foe"], "whom he wore has left (:222)");
    }

    /// <summary>`:131`: himself never; `:231`: the height is a whole number, 82 × 1.75 = 143, so clip y −0.43 at 1 down.</summary>
    [Test]
    public void Paint_AGiantAndTheLocalPlayer_IsAtHisHeightAndNotNamed()
    {
        ScenePlayer himself = new(1, 0f, 0f, 0f, Red, 100, Soldier) { EntityHealth = 100, MaxHealth = 100 };
        ScenePlayer giant = new(3, 0f, 0f, -100f, Blue, 100, Soldier) { EntityHealth = 100, MaxHealth = 100, ModelScale = 1.75f };

        // Clip y 0.43 is HUD y 136 (240 × 0.57), 136 − 35 for the name; with the half unit left on it would be 135.
        Painted(Watching() with { Players = [himself, giant] })[0].ShouldBe("text Foe 124 168 196 255 at 305,101");
    }

    /// <summary>`:269`, `:296`: a dead recorder is shown his own team's, and one watched has no name.</summary>
    [Test]
    public void Paint_BuildingsOfADeadRecorder_AreHisTeamsAndNotTheOneWatched()
    {
        SceneBuilding Of(int index, int team, int builder) => new(index)
        {
            ObjectType = SceneBuilding.Sentrygun, UpgradeLevel = 1, Drawn = true, Team = team, Health = 1, MaxHealth = 1, Position = (0f, 0f, 0f), BuilderEntityIndex = builder,
        };
        HudState state = Watching() with
        {
            IsHltv = false, Team = Red, ObserverMode = ObserverModes.Chase, Players = [], Buildings = [Of(20, Red, 2), Of(21, Blue, 3)],
            ConVars = TestConVars.Of(("tf_spec_xray", "1")),
        };

        Names(state).ShouldBe(["Mate's"]);
        Names(state with { ObserverTarget = 20 }).ShouldBeEmpty();
    }

    /// <summary>`:265-357`: a building by its kind's height, and none over one that is not drawn, as when it is carried, or that is the map's own.</summary>
    /// <remarks>Clip y is the height over 100, so HUD y is (1 − height / 100) × 240 for 30, 70, 50, 65 and 80, and the bar ten above it.</remarks>
    [TestCase(SceneBuilding.Teleporter, 3, true, false, 158)]
    [TestCase(SceneBuilding.Dispenser, 1, true, false, 62)]
    [TestCase(SceneBuilding.Sentrygun, 1, true, false, 110)]
    [TestCase(SceneBuilding.Sentrygun, 2, true, false, 74)]
    [TestCase(SceneBuilding.Sentrygun, 3, true, false, 38)]
    [TestCase(SceneBuilding.Sentrygun, 3, false, false, null)]
    [TestCase(SceneBuilding.Sentrygun, 3, true, true, null)]
    public void Paint_ABuilding_IsNamedAtItsHeight(int type, int level, bool drawn, bool mapPlaced, int? top)
    {
        SceneBuilding building = new(20)
        {
            ObjectType = type, UpgradeLevel = level, Drawn = drawn, MapPlaced = mapPlaced, Team = Blue, Health = 75, MaxHealth = 150, Position = (0f, 0f, 0f), BuilderEntityIndex = 3,
        };
        List<string> calls = Painted(Watching() with { Players = [], Buildings = [building] });

        calls.Where(static call => call.StartsWith("fill", System.StringComparison.Ordinal))
            .ShouldBe(top is null ? [] : [$"fill 285 {top} 355 {top + 6}", $"fill 285 {top} 320 {top + 6}"]);
        calls.Where(static call => call.StartsWith("text", System.StringComparison.Ordinal)).ShouldBe(top is null ? [] : [$"text Foe's 124 168 196 255 at 295,{top - 25}"]);
    }

    private static PlayerConditions With(int condition) => default(PlayerConditions).With(condition, true);

    private static HudState Watching() =>
        new(true, true, 0, 0, false, CurTime: 1f, RealTime: 1f, Team: 1, ObserverMode: ObserverModes.Roaming, LocalIndex: 1, IsHltv: true,
            WorldToScreen: WorldToScreen,
            Players:
            [
                new(1, 0f, 0f, 0f, 1, null, 0),
                new(2, 0f, 0f, 0f, Red, 100, Soldier) { EntityHealth = 100, MaxHealth = 200 },
                new(3, 100f, 0f, 0f, Blue, 250, Soldier) { EntityHealth = 250, MaxHealth = 200 },
            ],
            Names: new Dictionary<int, string> { [2] = "Mate", [3] = "Foe", [4] = "Cloaked", [5] = "Dead" });

    private static List<string> Names(HudState state) =>
        [.. Painted(state).Where(static call => call.StartsWith("text ", System.StringComparison.Ordinal)).Select(static call => call.Split(' ')[1])];

    /// <summary>What it draws once its tick has run, a text with its color and place.</summary>
    private static List<string> Painted(HudState state)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes("""Scheme { Colors { } Borders { } Fonts { "SpectatorVerySmall" { "1" { "name" "Verdana" "tall" "8" "weight" "400" } } } }"""),
            "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiSchemeFonts fonts = VguiSchemeFonts.Load(scheme, new VguiFontManager(new FakeGdi()), _ => null, "english", 480);
        TextRecorder surface = new();
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english", fonts)
        {
            Surface = surface,
            Read = _ => null,
            Localize = static token => token == "TF_playerid_object" ? "%s2's" : null,
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };
        TfHudSpectatorExtras extras = new(viewport, new TfSpectatorTargetId(viewport));
        _painted = extras;
        extras.PerformApplySchemeSettings(context);

        // The tick is a tenth of a second on.
        viewport.Think(state);
        VguiLayout.SolveTraverse(viewport, context);
        viewport.Think(state with { RealTime = state.RealTime + 0.2f, CurTime = state.CurTime + 0.2f });
        VguiLayout.SolveTraverse(viewport, context);
        surface.Calls.Clear();
        extras.Paint(surface, context);

        // One line a name, where its first letter went, in the place of its color's.
        Queue<(string Text, string Color)> runs = new(surface.Runs);
        int glyph = 0;
        List<string> calls = [];

        foreach (string call in surface.Calls.Where(static call => call != "font"))
        {
            if (!call.StartsWith("text color", System.StringComparison.Ordinal))
            {
                calls.Add(call);
                continue;
            }

            (string text, string color) = runs.Dequeue();
            calls.Add($"text {text} {color} at {surface.Glyphs[glyph].Split('@')[1]}");
            glyph += text.Length;
        }

        return calls;
    }
}
