using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>B516: the spectator GUI's player cards through <see cref="VguiHud.Frame"/> — a seek's skipped frames, then a paused shot.</summary>
public sealed class VguiHudSpectatorGuiTests
{
    /// <summary>
    /// A `--shot` lands after skipped frames (no layout) on a PAUSED frame, whose curtime never passes the cards' 0.1 s
    /// throttle. The cards made while skipping must still be filled on the first painted frame, not painted with the
    /// `.res`'s placeholder portrait (the first golden pair's grey cards).
    /// </summary>
    [Test]
    public void Frame_APausedShotAfterSkippedFrames_FillsTheCardsOnTheFirstPaint()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["resource/ClientScheme.res"] = [],
            ["Resource/UI/SpectatorTournament.res"] = Encoding.UTF8.GetBytes("""
                "Resource/UI/SpectatorTournament.res"
                {
                    "specgui"
                    {
                        "team1_player_base_x" "10"
                        "team1_player_base_y" "100"
                        "team1_player_delta_y" "30"
                        "team2_player_base_x" "500"
                        "team2_player_base_y" "100"
                        "team2_player_delta_y" "30"
                        "playerpanels_kv"
                        {
                            "visible" "0"
                            "wide" "100"
                            "tall" "28"
                            "classimage" { "ControlName" "CTFClassImage" "fieldName" "classimage" "wide" "20" "tall" "20" "image" "../hud/class_scoutred" }
                        }
                    }
                }
                """),
        };
        VguiSurfaceHost host = new(files.GetValueOrDefault, _ => null, new FpsPanelTests.SolidGdi(), _ => (0, 0));
        VguiHud hud = new(host, new EntityModelSet());
        Dictionary<string, string> server = new() { ["mp_tournament"] = "1" };
        Dictionary<string, string> client = new() { ["cl_use_tournament_specgui"] = "1" };
        HudState state = new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 0, Alive: false)
        {
            IsHltv = true,
            Team = 1,
            LocalIndex = 1,
            ConVars = new HudConVars(server.GetValueOrDefault, client.GetValueOrDefault),
            ScoreboardPlayers =
            [
                new SceneScoreboardPlayer(2) { Connected = true, Team = SceneTeams.Blu, PlayerClass = 5, Alive = true, Health = 150, MaxHealth = 150 },
                new SceneScoreboardPlayer(3) { Connected = true, Team = SceneTeams.Red, PlayerClass = 3, Alive = true, Health = 200, MaxHealth = 200 },
            ],
        };

        // The seek: frames run, none painted.
        for (int frame = 0; frame < 5; frame++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state with { CurTime = frame * 0.015f }, reset: frame == 0, paint: false);
        }

        // The shot: one painted frame on a paused clock.
        host.BeginFrame(640, 480);
        hud.Frame(state with { CurTime = 0.06f });

        List<TfPlayerPanel> cards = [.. hud.SpectatorGui.PlayerPanels.Where(panel => panel.PlayerIndex > 0)];

        cards.Count.ShouldBe(2);
        cards.Select(card => card.ClassImage?.ImageName).ShouldBe(["class_portraits/soldier_alpha", "class_portraits/medic_blue_alpha"]);
        host.List.Quads.ShouldContain(quad => quad.Texture == "vgui/class_portraits/medic_blue_alpha");
    }

    /// <summary>
    /// **A seek draws the "is carrying" panel the playthrough draws** (D270, above Valve; B876 fix 10; B756): a dead
    /// recorder watches the Spy (knife 200, a hidden 201, revolver 202, hat 300) to 18 s, the Pyro (400) to 27 s, then the Spy
    /// again; `UpdateItemPanel` (tf_spectatorgui.cpp:928) steps a walk every eight seconds, restarts it for each new target,
    /// and hides the panel when it comes round. A seek to each of eight ticks, its window (133 ticks) heard a played frame a
    /// tick after a reset frame handed the walk stepped along every tick before (<see cref="TfItemWalk.Step"/>, as the host's
    /// HUD carry steps it; D283 group G), lands on the playthrough's panel: shown or not, and which item.
    /// </summary>
    /// <param name="target">The tick sought.</param>
    /// <param name="item">
    /// The item the playthrough shows there, or null for none: the first frame's show finds nobody watched yet, and the Spy's
    /// target after it starts the walk at the knife (B1358); the revolver at 534 (8.01 s, past `curtime + 8`), the hat at 1068;
    /// the Pyro's starts at 1200 and comes round at 1734; the Spy's again at 1800, stepping at 2334 and 2868.
    /// </param>
    [TestCase(300, 200)]
    [TestCase(700, 202)]
    [TestCase(1100, 300)]
    [TestCase(1250, 400)]
    [TestCase(1700, 400)]
    [TestCase(2000, 200)]
    [TestCase(2600, 202)]
    [TestCase(3000, 300)]
    public void Frame_ASeeksResetFrame_LandsOnThePlaythroughsItemPanel(int target, int? item)
    {
        (bool, int?) playthrough = Played(Watching, target);

        playthrough.ShouldBe((item is not null, item), "the control: the playthrough's walk");
        Sought(Watching, target).ShouldBe(playthrough);
    }

    /// <summary>
    /// **A show for a target already watched steps on from what that target started**: the Spy is watched from the first tick
    /// and the panel opened at the second, so the event takes the knife and the show the revolver, which the first show's
    /// scheme reload hides (SpectatorGUI.cpp:609-613); the hat comes eight seconds on, and round after eight more.
    /// </summary>
    /// <param name="target">The tick sought.</param>
    /// <param name="item">The item shown there, or null for none.</param>
    [TestCase(300, null)]
    [TestCase(700, 300)]
    [TestCase(1100, null)]
    public void Frame_APanelOpenedAfterItsTarget_HidesTheFirstShowsItem(int target, int? item)
    {
        static HudState Late(int tick) => Watching(tick) with { SpectatorGuiShown = tick > 0 };

        (bool, int?) playthrough = Played(Late, target);

        playthrough.ShouldBe((item is not null, item));
        Sought(Late, target).ShouldBe(playthrough);
    }

    /// <summary>
    /// **A walk finished before a respawn stays finished** (B876 review 10, Fable M2): a point-of-view recorder dead from the
    /// start watches the Spy through his whole walk (done by 1602), respawns at 3000 — an alive recorder's update leaves the
    /// walk untouched (tf_spectatorgui.cpp:944), the GUI down — and dies again at 6000 watching the Spy: the playthrough keeps
    /// the panel hidden (`m_hPrevItemPlayer` the Spy and `m_bShownItems`, :946/:962), and so does a seek to 6100.
    /// </summary>
    [Test]
    public void Frame_ASeekAfterARespawnIntoAFinishedWalk_KeepsThePanelHidden()
    {
        (bool, int?) playthrough = Played(Respawning, 6100);

        playthrough.ShouldBe((false, null), "the control: the playthrough's walk stays finished");
        Sought(Respawning, 6100).ShouldBe(playthrough);
    }

    /// <summary>The panel after playing one frame a tick from the demo's first to <paramref name="target"/>.</summary>
    private static (bool, int?) Played(System.Func<int, HudState> at, int target)
    {
        VguiHud played = ItemHud();
        (bool, int?) playthrough = default;

        for (int tick = 0; tick <= target; tick++)
        {
            playthrough = ItemFrame(played, at(tick), reset: false);
        }

        return playthrough;
    }

    /// <summary>
    /// The panel after a seek to <paramref name="target"/>: another moment drawn first, then a reset frame at the window's first
    /// tick (133 before) handed the walk stepped to it, then the window's ticks a frame each.
    /// </summary>
    private static (bool, int?) Sought(System.Func<int, HudState> at, int target)
    {
        const int window = 133;
        VguiHud sought = ItemHud();
        int first = target - window;

        // Whatever the viewer drew before: another moment entirely.
        ItemFrame(sought, at(8000), reset: false);

        TfItemWalk walk = default;
        Dictionary<int, int> targets = [];

        for (int tick = 0; tick <= first; tick++)
        {
            HudState state = at(tick);

            walk.Step(state, state.ObserverTarget, TfItemWalk.TargetsChanged(targets, state.Players), Schema);
        }

        ItemFrame(sought, at(first), reset: true);
        sought.SpectatorGui.RestoreItems(walk, at(first));

        (bool, int?) seek = default;

        for (int tick = first + 1; tick <= target; tick++)
        {
            seek = ItemFrame(sought, at(tick), reset: false);
        }

        return seek;
    }

    /// <summary>The recorder dead watching the Spy to 3000, alive (the GUI down, watching nobody) to 6000, then dead watching the Spy again.</summary>
    private static HudState Respawning(int tick)
    {
        HudState dead = Watching(2);

        if (tick is < 3000 or >= 6000)
        {
            return dead with
            {
                CurTime = (float)(tick * Interval),
                RealTime = (float)(tick * Interval),
                ObserverTarget = 2,
                Players = [new ScenePlayer(1, 0f, 0f, 0f, 2, 0, 3) { LifeState = 2, ObserverMode = 4, ObserverTarget = 2 }, .. dead.Players!.Skip(1)],
            };
        }

        return dead with
        {
            CurTime = (float)(tick * Interval),
            RealTime = (float)(tick * Interval),
            Alive = true,
            Health = 175,
            ObserverMode = 0,
            ObserverTarget = 0,
            SpectatorGuiShown = false,
            Players = [new ScenePlayer(1, 0f, 0f, 0f, 2, 175, 3), .. dead.Players!.Skip(1)],
        };
    }

    /// <summary>The ticks' length: TF2's.</summary>
    private const double Interval = 0.015d;

    /// <summary>One HUD frame, unpainted; the item panel after it: whether shown, and the item.</summary>
    private static (bool Shown, int? Item) ItemFrame(VguiHud hud, HudState state, bool reset)
    {
        hud.Frame(state, reset: reset, paint: false);

        TfItemModelPanel panel = hud.SpectatorGui.ItemPanel;

        return (panel.Visible, panel.Visible ? panel.ModelPanel?.Item?.DefinitionIndex : null);
    }

    /// <summary>The recorder, 1, dead, watching the Spy (2) to 1200, the Pyro (3) to 1800, then the Spy, the GUI shown.</summary>
    private static HudState Watching(int tick)
    {
        int target = tick is >= 1200 and < 1800 ? 3 : 2;
        Dictionary<string, string> client = new() { ["cl_spec_carrieditems"] = "1" };

        return new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 0, Alive: false)
        {
            CurTime = (float)(tick * Interval),
            RealTime = (float)(tick * Interval),
            LocalIndex = 1,
            ObserverMode = 4,
            ObserverTarget = target,
            SpectatorGuiShown = true,
            ConVars = new HudConVars(null, client.GetValueOrDefault),
            Players =
            [
                new ScenePlayer(1, 0f, 0f, 0f, 2, 0, 3) { LifeState = 2, ObserverMode = 4, ObserverTarget = target },
                new ScenePlayer(2, 0f, 0f, 0f, 3, 125, 8)
                {
                    Items = [Item(30, 200, weapon: true), Item(31, 201, weapon: true), Item(32, 202, weapon: true), Item(40, 300, weapon: false)],
                },
                new ScenePlayer(3, 0f, 0f, 0f, 3, 175, 7) { Items = [Item(50, 400, weapon: true)] },
            ],
            Names = new Dictionary<int, string> { [1] = "Me", [2] = "Spy", [3] = "Pyro" },
        };
    }

    private static SceneItem Item(int entity, int definition, bool weapon) =>
        new(entity, weapon ? "CTFKnife" : "CTFWearable", definition, new EconAttributeWire([], [], HasValidItemId: false), IsWeapon: weapon)
        {
            Quality = 6,
            Level = 1,
            AccountId = 200u,
        };

    /// <summary>A HUD over an empty scheme with the spectator GUI's item panel and five items' schema.</summary>
    private static VguiHud ItemHud()
    {
        VguiSurfaceHost host = new(ItemPanelFiles.GetValueOrDefault, _ => null, new FpsPanelTests.SolidGdi(), _ => (0, 0));
        VguiHud hud = new(host, new EntityModelSet());

        hud.Viewport.Items = Schema;
        host.BeginFrame(640, 480);

        return hud;
    }

    /// <summary>The item panel's files written into a HUD folder a window can choose.</summary>
    /// <param name="hud">The folder.</param>
    /// <returns><paramref name="hud"/>.</returns>
    internal static string WriteItemPanelFiles(string hud)
    {
        foreach ((string file, byte[] content) in ItemPanelFiles)
        {
            System.IO.FileInfo path = new(System.IO.Path.Combine(hud, file));

            path.Directory?.Create();
            System.IO.File.WriteAllBytes(path.FullName, content);
        }

        return hud;
    }

    /// <summary>An empty scheme, and the spectator GUI's item panel.</summary>
    private static readonly Dictionary<string, byte[]> ItemPanelFiles = new()
    {
        ["resource/ClientScheme.res"] = [],
        [TfSpectatorGui.SpectatorRes] = Encoding.UTF8.GetBytes("""
            "Resource/UI/Spectator.res"
            {
                "specgui" { }
                "itempanel"
                {
                    "ControlName" "CItemModelPanel" "fieldName" "itempanel" "wide" "190" "tall" "100" "visible" "0"
                    "model_wide" "90" "model_tall" "60" "text_xpos" "10" "text_ypos" "10" "text_wide" "170"
                    "itemmodelpanel" { "fieldName" "itemmodelpanel" "use_item_rendertarget" "0" "useparentbg" "1" }
                    "ItemLabel" { "ControlName" "Label" "fieldName" "ItemLabel" "wide" "270" "tall" "9" "labelText" "#FreezePanel_Item" }
                }
            }
            """),
        ["Resource/UI/econ/ItemModelPanel.res"] = Encoding.UTF8.GetBytes("""
            "Resource/UI/ItemModelPanel.res"
            {
                "MainContentsContainer"
                {
                    "ControlName" "EditablePanel" "fieldName" "MainContentsContainer" "wide" "f0" "tall" "f0" "visible" "1"
                    "itemmodelpanel" { "ControlName" "CEmbeddedItemModelPanel" "fieldName" "itemmodelpanel" "wide" "140" "tall" "100" }
                    "namelabel" { "ControlName" "CExLabel" "fieldName" "namelabel" "wide" "140" "tall" "30" "labelText" "%itemname%" }
                    "attriblabel" { "ControlName" "CExLabel" "fieldName" "attriblabel" "ypos" "30" "wide" "140" "tall" "60" "labelText" "%attriblist%" }
                }
            }
            """),
    };

    /// <summary>Five items: a Spy's knife, a hidden one, his revolver, a hat, and a flamethrower.</summary>
    internal static Content.Assets.ItemSchema Schema { get; } = Content.Assets.ItemSchema.Read(Encoding.UTF8.GetBytes("""
        "items_game"
        {
            "items"
            {
                "200" { "name" "Knife" "item_name" "#Knife" "item_slot" "melee" "model_player" "models/knife.mdl" }
                "201" { "name" "Hidden" "item_name" "#Hidden" "item_slot" "pda" "hidden" "1" }
                "202" { "name" "Revolver" "item_name" "#Revolver" "item_slot" "secondary" "model_player" "models/revolver.mdl" }
                "300" { "name" "Hat" "item_name" "#Hat" "item_slot" "head" "model_player" "models/hat.mdl" }
                "400" { "name" "Flamethrower" "item_name" "#Flamethrower" "item_slot" "primary" "model_player" "models/flamethrower.mdl" }
            }
        }
        """));
}
