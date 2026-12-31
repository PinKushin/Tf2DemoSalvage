using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What a recorder sees of his own weapon and himself: `CHudDemomanChargeMeter`, `CHudBowChargeMeter`, `CHudAccountPanel` and `CDisguiseStatus`, B1309.
/// </summary>
public sealed class TfRecorderMetersConformanceTests
{
    private const int Sniper = 2, Demoman = 4, Spy = 8, Engineer = 9;

    /// <summary>How full the bar is (tf_hud_demomancharge.cpp:117): four seconds for a stickybomb, less by its attribute; empty while it does not charge.</summary>
    [TestCase(0f, 4f, 0f)]
    [TestCase(9f, 4f, 0.25f)]
    [TestCase(9f, 1f, 1f)]
    [TestCase(4f, 4f, 1f)]
    [TestCase(11f, 4f, 0f)]
    public void OnTick_AStickyLauncher_IsAsFullAsItHasCharged(float since, float most, float full)
    {
        (TfHudDemomanChargeMeter meter, HudState state) = Sticky("CTFPipebombLauncher", ("stickybomb_charge_rate", most));

        meter.ShouldDraw(state).ShouldBeTrue();
        Bar(meter, state with { ChargeBeginTime = since }).ShouldBe(full, 0.001f);
    }

    /// <summary>A Loose Cannon's runs down with its fuse, and is full while that is not lit; a plain grenade launcher charges nothing (tf_weapon_grenadelauncher.cpp:518-564).</summary>
    [TestCase(0f, 1f)]
    [TestCase(10.75f, 0.75f)]
    [TestCase(9f, 0f)]
    public void OnTick_ALooseCannon_RunsDown(float bursts, float full)
    {
        (TfHudDemomanChargeMeter meter, HudState state) = Sticky("CTFCannon", ("grenade_launcher_mortar_mode", 1f));

        meter.ShouldDraw(state).ShouldBeTrue();
        Bar(meter, state with { DetonateTime = bursts }).ShouldBe(full, 0.001f);

        (TfHudDemomanChargeMeter none, HudState plain) = Sticky("CTFGrenadeLauncher", ("grenade_launcher_mortar_mode", 1f));
        none.ShouldDraw(plain).ShouldBeFalse();
        (TfHudDemomanChargeMeter unlit, HudState without) = Sticky("CTFCannon");
        unlit.ShouldDraw(without).ShouldBeFalse();
    }

    /// <summary>
    /// A bow is drawn in a second, sooner by what makes it fire sooner, though never more than a second counts (tf_hud_bowcharge.cpp:240,
    /// tf_weapon_compound_bow.cpp:269, :508).
    /// </summary>
    [TestCase(9.5f, 1f, 0, 0.5f)]
    [TestCase(9.5f, 0.5f, 0, 1f)]
    [TestCase(9.9f, 1f, 91, 0.5f)]
    [TestCase(5f, 2f, 0, 0.5f)]
    [TestCase(9.7f, 1f, 109, 0.4f)]
    public void OnTick_ABow_IsAsFullAsItIsDrawn(float since, float slower, int condition, float full)
    {
        HudViewport viewport = Viewport(("mult_postfiredelay", slower));
        TfHudBowChargeMeter meter = new(viewport);
        Laid(viewport);
        ScenePlayer sniper = Holding(Sniper, "CTFCompoundBow") with { Conditions = Condition(condition) };
        HudState state = State(sniper) with { ChargeBeginTime = since };

        meter.ShouldDraw(state).ShouldBeTrue();
        Bar(meter, state).ShouldBe(full, 0.001f);
        meter.ShouldDraw(State(Holding(Sniper, "CTFSniperRifle"))).ShouldBeFalse();
        meter.ShouldDraw(state with { PlayerClass = Demoman }).ShouldBeFalse();
        meter.ShouldDraw(state with { Alive = false }).ShouldBeFalse();
    }

    /// <summary>What his kills of the same class and Mannpower's sniper mastery make of it: a tenth sooner for each kill, 0.6 or 0.3 of it (tf_weaponbase.cpp:1890, tf_weapon_compound_bow.cpp:512).</summary>
    [TestCase(0, 0f, 0.4f)]
    [TestCase(2, 0f, 0.5f)]
    [TestCase(0, 1f, 0.6667f)]
    [TestCase(0, 2f, 1f)]
    public void OnTick_ABowOfOneWhoFiresSooner_IsDrawnSooner(int kills, float mastery, float full)
    {
        HudViewport viewport = Viewport(("kill_combo_fire_rate_boost", 0.1f));
        viewport.PlayerAttribute = (_, name, value) => name == "ability_master_sniper" ? mastery : value;
        TfHudBowChargeMeter meter = new(viewport);
        Laid(viewport);
        ScenePlayer sniper = Holding(Sniper, "CTFCompoundBow");

        Bar(meter, State(sniper with { Items = [sniper.Items![0] with { KillComboCount = kills }] }) with { ChargeBeginTime = 9.6f }).ShouldBe(full, 0.001f);
    }

    /// <summary>The charge is not there for the dead, a ghost, a minigame or the match's summary (tf_hud_demomancharge.cpp:85-110).</summary>
    [Test]
    public void ShouldDraw_WhereTheHudIsAnothers_IsFalse()
    {
        (TfHudDemomanChargeMeter meter, HudState state) = Sticky("CTFPipebombLauncher");

        meter.ShouldDraw(state).ShouldBeTrue("the control");
        meter.ShouldDraw(state with { Alive = false }).ShouldBeFalse();
        meter.ShouldDraw(state with { HasLocalPlayer = false }).ShouldBeFalse();
        meter.ShouldDraw(state with { Conditions = Condition(PlayerConditions.HalloweenGhostMode) }).ShouldBeFalse();
        meter.ShouldDraw(state with { Rules = state.Rules with { ActiveMinigame = true } }).ShouldBeFalse();
        meter.ShouldDraw(state with { Rules = state.Rules with { ShowMatchSummary = true } }).ShouldBeFalse();
    }

    /// <summary>
    /// An Engineer's metal, and a number for each change of it, in the color of a healing for more and of his damage for less (tf_hud_account.cpp:259-297,
    /// :1041); one who is no Engineer has neither, and dying takes the numbers.
    /// </summary>
    [Test]
    public void Change_OfAnEngineersMetal_IsToldBesideIt()
    {
        HudViewport viewport = Viewport();
        TfHudAccountPanel panel = new(viewport);
        Laid(viewport);
        HudState state = State(new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, Engineer, LifeState: 0));
        viewport.SetState(state);

        panel.ShouldDraw(state).ShouldBeTrue("with no number too");
        panel.Change(0, 200, Now(state), state);
        panel.Change(200, 70, Now(state), state);

        panel.DialogVariable("metal").ShouldBe("70");
        panel.Items.ConvertAll(static item => (item.Amount, item.Color)).ShouldBe([(200, (0, 255, 0, 255)), (-130, (255, 0, 0, 255))]);

        panel.SeekReset(25);
        (panel.DialogVariable("metal"), panel.Items.Count).ShouldBe(("25", 0));

        panel.Change(25, 50, Now(state), state);
        panel.ShouldDraw(state with { PlayerClass = Spy }).ShouldBeFalse();
        panel.Items.ShouldBeEmpty();
        panel.ShouldDraw(state with { Rules = state.Rules with { ActiveMinigame = true } }).ShouldBeFalse();
    }

    /// <summary>
    /// A disguised Spy sees as whom, on that team's color, and how healthy he looks by the class he goes as; himself where he goes as nobody who is there
    /// (tf_hud_disguise_status.cpp:143-330).
    /// </summary>
    [TestCase(2, "Bob")]
    [TestCase(3, "Ann", TestName = "OnThink_DressedAsOneTheClientNeverSaw_HasHisOwnName")]
    [TestCase(7, "Ann")]
    [TestCase(null, "Ann")]
    public void OnThink_ADisguisedSpy_SeesAsWhom(int? target, string name)
    {
        HudViewport viewport = Viewport();
        TfDisguiseStatus panel = new(viewport);
        Laid(viewport);
        ScenePlayer spy = new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, Spy, LifeState: 0) with
        {
            Conditions = Condition(PlayerConditions.Disguised), DisguiseTeam = SceneTeams.Blu, DisguiseTarget = target, DisguiseHealth = 90, MaxHealth = 125,
        };
        HudState state = State(spy) with
        {
            Names = new Dictionary<int, string> { [1] = "Ann", [2] = "Bob", [3] = "Cat" }, Players = [spy, new ScenePlayer(2, 0f, 0f, 0f, SceneTeams.Blu, 200, 3)],
        };
        viewport.SetState(state);

        panel.ShouldDraw(state).ShouldBeTrue();
        panel.ShouldDraw(state with { Conditions = default }).ShouldBeFalse();
        panel.ShouldDraw(state with { HasLocalPlayer = false }).ShouldBeFalse();
        panel.Think();

        panel.DialogVariable("disguisename").ShouldBe(name);
        ((TfImagePanel)panel.FindChildByName("DisguiseStatusBG")!).LocalTeam.ShouldBe(SceneTeams.Blu);
        ((TfSpectatorGuiHealth)panel.FindChildByName("SpectatorGUIHealth")!).DialogVariable("Health").ShouldBe("90");
        panel.FindChildByName("itemmodelpanel")!.Visible.ShouldBeFalse();
        panel.FindChildByName("WeaponNameLabel")!.Visible.ShouldBeTrue("whatever the file says");
    }

    /// <summary>The weapon he seems to hold by its item's name, which stays where he holds none (:282-305), and the health of the class he goes as (:310).</summary>
    [Test]
    public void OnThink_ASpyDressedAsAHeavy_NamesHisWeaponAndHasHisHealth()
    {
        HudViewport viewport = Viewport();
        viewport.Items = ItemSchema.Read(Encoding.UTF8.GetBytes("\"items_game\" { \"items\" { \"15\" { \"name\" \"Gun\" \"item_name\" \"#Gun\" } } }"));
        viewport.Scripts = new TfWeaponData(static path =>
            path.Contains("heavyweapons", System.StringComparison.Ordinal) ? Encoding.UTF8.GetBytes("\"PlayerClass\" { \"health_max\" \"300\" }") : null);
        TfDisguiseStatus panel = new(viewport);
        Laid(viewport);
        ScenePlayer spy = new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, Spy, LifeState: 0) with
        {
            Conditions = Condition(PlayerConditions.Disguised), DisguiseTeam = SceneTeams.Blu, DisguiseClass = 6, DisguiseHealth = 150, MaxHealth = 125,
            DisguiseWeaponItem = new SceneItem(31, "CTFMinigun", 15, new EconAttributeWire([], [], false), IsWeapon: true),
        };

        Seen(spy).ShouldBe(("Minigun", 0.5f));
        Seen(spy with { DisguiseWeaponItem = null, DisguiseClass = 0 }).ShouldBe(("Minigun", 150f / 125f), "by his own where no class says");

        (string? Weapon, float Health) Seen(ScenePlayer now)
        {
            viewport.SetState(State(now));
            panel.Think();
            TfSpectatorGuiHealth health = (TfSpectatorGuiHealth)panel.FindChildByName("SpectatorGUIHealth")!;
            return (panel.DialogVariable("weaponname"), health.HealthImage.Health);
        }
    }

    /// <summary>`TF_COND_RUNE_HASTE` (91) fires twice as fast and a bow 0.4 of that again; a king's is three quarters; a Scorch Shot's owner a quarter (tf_weaponbase.cpp:1906).</summary>
    [TestCase(91, 2, "CTFCompoundBow", 0.5f)]
    [TestCase(109, 2, "CTFCompoundBow", 0.75f)]
    [TestCase(113, 2, "CTFCompoundBow", 0.75f)]
    [TestCase(91, 7, "CTFFlareGun", 0.25f)]
    [TestCase(91, 7, "CTFFlameThrower", 0.5f)]
    [TestCase(0, 7, "CTFFlareGun", 1f)]
    public void PowerupFireDelay_ByWhatHeCarries_IsShorter(int condition, int playerClass, string weapon, float times) =>
        TfAmmo.PowerupFireDelay(1f, Condition(condition), playerClass, weapon).ShouldBe(times);

    private static float Bar(TfHudChargeMeter meter, HudState state)
    {
        HudViewport.Of(meter)!.SetState(state);
        meter.OnTick();
        return ((VguiContinuousProgressBar)meter.FindChildByName("ChargeMeter")!).Progress;
    }

    private static (TfHudDemomanChargeMeter Meter, HudState State) Sticky(string weapon, params (string Name, float Value)[] attributes)
    {
        HudViewport viewport = Viewport(attributes);
        TfHudDemomanChargeMeter meter = new(viewport);
        Laid(viewport);
        return (meter, State(Holding(Demoman, weapon)));
    }

    private static ScenePlayer Holding(int playerClass, string weapon) => new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, playerClass, LifeState: 0) with
    {
        ActiveWeapon = 50, WeaponClass = weapon, Items = [new SceneItem(50, weapon, 1, new EconAttributeWire([], [], false), IsWeapon: true)],
    };

    private static PlayerConditions Condition(int condition) => condition == 0
        ? default
        : new PlayerConditions(Bits(condition, 0), Bits(condition, 1), Bits(condition, 2), Bits(condition, 3), Bits(condition, 4));

    private static int Bits(int condition, int word) => condition / 32 == word ? 1 << (condition % 32) : 0;

    private static HudState State(ScenePlayer player) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            Team = SceneTeams.Red, PlayerClass = player.PlayerClass ?? 0, WeaponClass = player.WeaponClass, Conditions = player.Conditions, Players = [player],
            ConVars = TestConVars.Of(), Rules = SceneGameRules.Unsent,
        };

    private static HudGameEvent Now(HudState state) => new(
        new SceneGameEvent(0, "player_account_changed", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>()) { Read = 0 },
        state.CurTime, state.Players ?? [], state.LocalIndex, state.Rules, string.Empty, 0);

    private static void Laid(HudViewport viewport) => VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);

    private static HudViewport Viewport(params (string Name, float Value)[] attributes)
    {
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/HudAccountPanel.res"] = Encoding.UTF8.GetBytes("R { \"CHudAccountPanel\" { \"fieldName\" \"CHudAccountPanel\" \"PositiveColor\" \"0 255 0 255\" \"delta_lifetime\" \"1.5\" } }"),
            ["resource/UI/DisguiseStatusPanel.res"] = Encoding.UTF8.GetBytes(
                "R { \"DisguiseStatusBG\" { \"ControlName\" \"CTFImagePanel\" \"fieldName\" \"DisguiseStatusBG\" \"visible\" \"1\" } " +
                "\"WeaponNameLabel\" { \"ControlName\" \"Label\" \"fieldName\" \"WeaponNameLabel\" \"visible\" \"0\" } " +
                "\"itemmodelpanel\" { \"ControlName\" \"EditablePanel\" \"fieldName\" \"itemmodelpanel\" \"visible\" \"1\" } }"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = files.GetValueOrDefault,
                Localize = static token => token.TrimStart('#') switch { "Gun" => "Minigun", "ItemNameFormat" => "%s2", _ => null },
            },
            WeaponAttribute = (_, _, name, value) =>
            {
                foreach ((string Name, float Value) attribute in attributes)
                {
                    if (attribute.Name == name)
                    {
                        return attribute.Value;
                    }
                }

                return value;
            },
        };
    }
}
