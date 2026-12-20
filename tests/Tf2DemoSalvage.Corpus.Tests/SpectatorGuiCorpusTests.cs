using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Probe.Probes;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// B516's output-level assertion: the production <see cref="VguiHud"/> over Valve's stock files, on a real SourceTV
/// tournament recording, draws a tournament player card for every RED and BLU player — and none without the ConVar.
/// </summary>
/// <remarks>
/// The unit behaviour is <c>TfSpectatorGuiConformanceTests</c>. What only this can show is the wiring: that the frame the
/// viewer paints carries the cards, read off the demo's own player resource, at the positions the shipped `.res` gives.
/// Text is not drawn (no fonts), so the cards are found by their fills and textures. cp_process_f12 is a demos.tf STV
/// recording of a 6v6 match with <c>mp_tournament 1</c>.
/// </remarks>
public sealed class SpectatorGuiCorpusTests
{
    private const int Tick = 60000;

    [Test]
    public void Frame_AnStvTournamentDemoWithTheSpecGuiConVar_PaintsACardPerPlayer()
    {
        string demo = Corpus.Demo("cp_process_f12");
        GameArchives archives = GameArchives.Open(GameInstall.Require()).WithoutCustom();
        HudState state = HostStates.At(demo, Tick);

        state.IsHltv.ShouldBeTrue("the specimen is a SourceTV recording");
        state.ConVars.GetBool("mp_tournament").ShouldBeTrue("the specimen is a tournament match");

        int expected = state.ScoreboardPlayers!.Count(player =>
            player.Connected && player.Team is SceneTeams.Red or SceneTeams.Blu && player.PlayerClass is >= 1 and <= 9);

        (VguiHud on, VguiSurfaceHost onHost) = Painted(archives, state, specGui: true);
        (VguiHud off, VguiSurfaceHost offHost) = Painted(archives, state, specGui: false);

        on.SpectatorGui.Visible.ShouldBeTrue();
        on.SpectatorGui.LoadedRes.ShouldBe(TfSpectatorGui.TournamentRes);
        expected.ShouldBeGreaterThanOrEqualTo(12, "a 6v6 match");

        List<TfPlayerPanel> cards = [.. on.SpectatorGui.PlayerPanels.Where(panel => panel.Visible && panel.PlayerIndex > 0)];

        cards.Count.ShouldBe(expected);

        foreach (TfPlayerPanel card in cards)
        {
            Inside(onHost, card).ShouldBeGreaterThan(0, $"card for player {card.PlayerIndex} at {card.AbsX},{card.AbsY} paints nothing");

            // The portrait is the player's class from the resource, `class_portraits/<class>[_blue]_alpha`, and it is
            // what the frame drew — not the `.res`'s placeholder image.
            string portrait = "vgui/" + card.ClassImage!.ImageName;

            portrait.ShouldStartWith("vgui/class_portraits/");
            portrait.ShouldEndWith("_alpha");
            onHost.List.Quads.ShouldContain(quad => quad.Texture == portrait, $"player {card.PlayerIndex}'s portrait {portrait} is not in the frame");

            // `UpdateBorder` (tf_playerpanel.cpp:373): a living player's card wears his team's border, a dead one's the plain.
            SceneScoreboardPlayer slot = state.ScoreboardPlayers!.Single(player => player.EntityIndex == card.PlayerIndex);
            string living = slot.Team == SceneTeams.Red ? "TFFatLineBorderRedBG" : "TFFatLineBorderBlueBG";

            card.Border.ShouldNotBeNull();
            card.Border.Name.ShouldBe(slot.Alive ? living : "TFFatLineBorder", $"player {card.PlayerIndex}");
        }

        // The control: the stock client (the ConVar's default, 0) loads Spectator.res and makes no card.
        off.SpectatorGui.LoadedRes.ShouldBe(TfSpectatorGui.SpectatorRes);
        off.SpectatorGui.PlayerPanels.ShouldBeEmpty();
        offHost.List.Quads.Count.ShouldNotBe(onHost.List.Quads.Count);
    }

    /// <summary>
    /// B733's output-level assertion: the stock (non-tournament) spectator GUI over the shipped `Spectator.res` and
    /// `valve_english.txt` reads the demo's OWN map in its top bar — not the `.res` placeholder "map: cp_bridge" — and the
    /// SourceTV tip and Auto Director hint in place of `%tip%` and `#TF_Spectator_ChangeTeam`.
    /// </summary>
    [Test]
    public void Frame_AnStvDemoOnTheStockLayout_LabelsTheDemosOwnMap()
    {
        string demo = Corpus.Demo("cp_process_f12");
        DemoTimeline timeline = TimelineCache.For(demo);
        GameArchives archives = GameArchives.Open(GameInstall.Require()).WithoutCustom();
        HudState state = HostStates.At(demo, Tick);

        timeline.LevelName.ShouldBe("cp_process_f12", "the ServerInfo's map, carried");

        (VguiHud off, _) = Painted(archives, state, specGui: false);
        TfSpectatorGui gui = off.SpectatorGui;

        gui.LoadedRes.ShouldBe(TfSpectatorGui.SpectatorRes);
        gui.MapLabel.Text.ShouldBe("Map: PROCESS F12");
        ((VguiLabel)gui.FindChildByName("TipLabel")!).Text.ShouldBe("You are watching SourceTV.");
        gui.ClassOrTeamLabel.Text.ShouldStartWith("Press [ ");
        gui.ClassOrTeamLabel.Text.ShouldEndWith(" ] for Auto Director");
    }

    /// <summary>
    /// B546's output-level assertion, on the stock client (`Spectator.res`, whose bottom bar is 70 tall and brown): the
    /// control-point icons paint OVER the bar, because `ShowPanel` takes the objective status into the spectator GUI
    /// (tf_spectatorgui.cpp:809-813); and the spectator target ID, in-eye on a living player, paints its health panel with
    /// the player's health, because `CSpectatorTargetID::DrawHealthIcon` answers true (tf_hud_target_id.h:118).
    /// </summary>
    [Test]
    public void Frame_AnStvDemoInEyeOnAPlayer_PaintsTheControlPointsOverTheBarAndTheTargetsHealth()
    {
        string demo = Corpus.Demo("cp_process_f12");
        GameArchives archives = GameArchives.Open(GameInstall.Require()).WithoutCustom();
        HudState state = HostStates.At(demo, Tick);
        // A living, undisguised player: a spy's target ID may show his disguise's health instead.
        ScenePlayer target = state.Players!.First(player =>
            player.IsAlive && player.Team is SceneTeams.Red or SceneTeams.Blu && player.PlayerClass != 8 && player.EntityHealth > 0);

        // The HLTV camera in-eye on that player, as `HudStates.At` reports a first-person SourceTV view.
        HudState inEye = state with { ObserverMode = ObserverModes.InEye, ObserverTarget = target.EntityIndex };
        (VguiHud hud, VguiSurfaceHost host) = Painted(archives, inEye, specGui: false);
        List<VguiQuad> quads = [.. host.List.Quads];

        hud.SpectatorGui.Visible.ShouldBeTrue();

        // The bar: the stock `bottombarblank`, a fill in `GetBlackBarColor` over the bar's own bounds.
        VguiPanel bar = hud.SpectatorGui.BottomBarBlank;
        (byte red, byte green, byte blue, _) = TfSpectatorGui.BlackBarColor;

        bar.Tall.ShouldBeGreaterThan(0, "the stock bar has height");
        int barQuad = quads.FindIndex(quad => quad.Texture is null && (quad.Red, quad.Green, quad.Blue) == (red, green, blue)
            && ((int)quad.X0, (int)quad.Y0, (int)quad.X1, (int)quad.Y1) == (bar.AbsX, bar.AbsY, bar.AbsX + bar.Wide, bar.AbsY + bar.Tall));

        barQuad.ShouldBeGreaterThanOrEqualTo(0, "the stock bottom bar is painted");

        // A control-point icon quad on the bar, painted after it.
        VguiPanel icons = hud.ControlPointIcons;

        icons.Visible.ShouldBeTrue("cp_process_f12 is a control-point map");
        int lastIconOnBar = quads.FindLastIndex(quad => quad.Texture is not null && quad.X0 >= icons.AbsX && quad.X1 <= icons.AbsX + icons.Wide
            && quad.Y1 > bar.AbsY && quad.Y0 >= icons.AbsY && quad.Y1 <= icons.AbsY + icons.Tall);

        lastIconOnBar.ShouldBeGreaterThan(barQuad, "a control-point icon painted over the bottom bar");
        hud.ObjectiveStatus.Parent.ShouldBe(hud.SpectatorGui);

        // The spectator target ID's health panel: shown, holding the player's health, and painting.
        TfSpectatorTargetId id = hud.SpectatorTargetId;

        id.Visible.ShouldBeTrue();
        id.TargetIndex.ShouldBe(target.EntityIndex);
        id.TargetHealth.Visible.ShouldBeTrue();
        id.TargetHealth.DialogVariable("Health").ShouldBe(target.EntityHealth!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Inside(host, id.TargetHealth).ShouldBeGreaterThan(0, "the health panel paints its cross");
    }

    /// <summary>
    /// B733's POV half, output-level: a point-of-view recorder's stock spectator bar, over the shipped `Spectator.res` and
    /// `tf_english.txt`, reads a class tip under `#Tip_Fmt` — not the `.res` placeholder `%tip%` — the first of a fresh
    /// tip index.
    /// </summary>
    [Test]
    public void Frame_APovSpectatorRecorderOnTheStockLayout_ShowsAShippedTip()
    {
        string demo = Corpus.Demo(PovSpecimen);
        DemoTimeline timeline = TimelineCache.For(demo);
        GameArchives archives = GameArchives.Open(GameInstall.Require()).WithoutCustom();
        // The last `VGUIMenu` opening of `specgui`, which no close follows (tick 17200 of this specimen).
        (int opened, _) = timeline.SpectatorGuiChanges.Last(change => change.Show);
        HudState state = HostStates.At(demo, opened);

        state.IsHltv.ShouldBeFalse();
        TfSpectatorGui.IsShown(state).ShouldBeTrue();
        state.DesiredPlayerClass.ShouldBe(3, "the recorder's networked m_iDesiredPlayerClass, a soldier");

        (VguiHud off, _) = Painted(archives, state, specGui: false);
        string tip = ((VguiLabel)off.SpectatorGui.FindChildByName("TipLabel")!).Text;

        // `GetNextClassTip( 3 )` on a FRESH `m_iCurrentClassTip` is `#Tip_3_1` (tf_tips.cpp:167), under `#Tip_Fmt` "Tip: %s1"
        // (tf_spectatorgui.cpp:486) — both as tf_english.txt ships them. Not what TF2 showed: its index lives for the
        // whole client process, so which tip it was depends on everything the watcher saw before (TfTips, interpolated).
        tip.ShouldBe(
            "Tip: As a Soldier, you can rocket jump to great heights or distances by simultaneously jumping and firing a rocket "
            + "on nearby surfaces; crouching as you jump will increase the momentum you gain from the rocket.");
    }

    private const string PovSpecimen = "tf2-live-build11138802-spec-pov-cp_granary";

    /// <summary>`engine->IsHLTV()` is the ServerInfo's `is_hltv`, carried — a POV and an STV recording of ONE session differ in it.</summary>
    [Test]
    public void IsSourceTv_PovAndStvOfOneSession_IsTheServerInfosFlag()
    {
        TimelineCache.For(Corpus.Demo("tf2-2011-build4604-spec-stv-cp_granary")).IsSourceTv.ShouldBeTrue();
        TimelineCache.For(Corpus.Demo("tf2-2011-build4604-spec-pov-cp_granary")).IsSourceTv.ShouldBeFalse();
    }

    /// <summary>
    /// A POV match recording: the recorder dies, and after the freeze cam the server opens `specgui` for him
    /// (tf_player.cpp:13992) — a `VGUIMenu` the demo carries. The panel shows from then until the server closes it on spawn.
    /// </summary>
    [Test]
    public void SpectatorGuiShownAt_APovMatchRecorderWhoDies_FollowsTheServersVguiMenus()
    {
        string demo = Corpus.Demo("rgl-pug-2026-08-10-pov");
        DemoTimeline timeline = TimelineCache.For(demo);

        timeline.IsSourceTv.ShouldBeFalse();
        timeline.SpectatorGuiChanges.ShouldContain(change => change.Show, "a recorder in a real match dies at least once");
        timeline.SpectatorGuiChanges.ShouldContain(change => !change.Show, "and spawns again");

        (int opened, _) = timeline.SpectatorGuiChanges.First(change => change.Show);
        HudState state = HostStates.At(demo, opened);

        state.SpectatorGuiShown.ShouldBeTrue();
        TfSpectatorGui.IsShown(state).ShouldBeTrue();

        // The control: the tick before it opened, from a closed panel or none at all.
        TfSpectatorGui.IsShown(HostStates.At(demo, opened - 1)).ShouldBe(timeline.SpectatorGuiShownAt(opened - 1));
        timeline.SpectatorGuiShownAt(timeline.FirstTick - 1).ShouldBeFalse();
    }

    private static int Inside(VguiSurfaceHost host, VguiPanel panel) => host.List.Quads.Count(quad =>
        quad.X0 >= panel.AbsX && quad.X1 <= panel.AbsX + panel.Wide && quad.Y0 >= panel.AbsY && quad.Y1 <= panel.AbsY + panel.Tall);

    /// <summary>The production HUD over Valve's stock files, three frames on, as the viewer paints it; shared with the voice list.</summary>
    internal static (VguiHud Hud, VguiSurfaceHost Host) Painted(GameArchives archives, HudState state, bool specGui)
    {
        Dictionary<string, string> client = new() { ["cl_use_tournament_specgui"] = specGui ? "1" : "0" };
        HudState frame = state with { ConVars = state.ConVars with { Client = client.GetValueOrDefault } };
        VguiSurfaceHost host = new(archives.Read, archives.FullPathOnDisk, new NoFonts(), _ => (64, 64));
        VguiHud hud = new(host, new EntityModelSet());

        // Three frames, as the viewer runs them: the cards are made on the first update, take their scheme on that
        // frame's layout, and are filled in and placed by the next update.
        for (int index = 0; index < 3; index++)
        {
            host.BeginFrame(1920, 1080);
            hud.Frame(frame with { CurTime = frame.CurTime + (index * 0.2f) }, reset: index == 0);
        }

        return (hud, host);
    }
}
