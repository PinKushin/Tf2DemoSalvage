using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CDamageAccountPanel` and `CHealthAccountPanel` (tf_hud_account.cpp), B1309.</summary>
/// <remarks>The recorder is player 1 of RED at 0 0 0; player 2 of BLU stands at 100 0 0. At 640 by 480, so that one of the `.res` is one pixel.</remarks>
public sealed class TfAccountPanelsConformanceTests
{
    private const int Scout = 1, Medic = 5, Spy = 8;

    /// <summary>His damage is a number over whom he hurts, that rises 32 units; higher the farther, by 1 to 16 (:627-640).</summary>
    [TestCase(0f, 83)]
    [TestCase(100f, 87)]
    [TestCase(200f, 98)]
    [TestCase(900f, 98)]
    public void Hurt_AnEnemy_HasANumberOverHim(float away, int over)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.HandleGameEvent(Hurt(victim: Enemy() with { X = away, Z = 50f }), state);
        AccountDelta number = panel.Items.ShouldHaveSingleItem();

        (number.Amount, number.InWorld, number.X, number.EndX, number.Y, number.Start, number.End, number.Large, number.Source, number.BatchWindow)
            .ShouldBe((-40, true, (int)away, (int)away, 0, 50 + over, 82 + over, false, 2, 0f));
        (number.Color, number.DieTime).ShouldBe((((byte)255, (byte)0, (byte)0, (byte)255), 11.5f));
    }

    /// <summary>Nothing for no damage, for what he does to himself, for anyone else's, and none to him when dead (:527-547).</summary>
    [Test]
    public void Hurt_WhatIsNotHis_HasNone()
    {
        Count(Hurt(damage: 0)).ShouldBe(0);
        Count(Hurt(victimIndex: 1)).ShouldBe(0);
        Count(Hurt(attacker: 2, victimIndex: 1)).ShouldBe(0);
        Count(Hurt(local: Recorder() with { LifeState = 2 })).ShouldBe(0);
        Count(Hurt(), ("hud_combattext", "0")).ShouldBe(0);
        Count(Hurt()).ShouldBe(1, "the control");
    }

    /// <summary>A medic sees that of whom he heals (:539).</summary>
    [TestCase(Medic, 3, 1)]
    [TestCase(Medic, 2, 0)]
    [TestCase(Scout, 3, 0)]
    public void Hurt_ByAnother_IsHisMedicsToo(int playerClass, int heals, int numbers) =>
        Count(Hurt(attacker: 3, local: Recorder() with { PlayerClass = playerClass, ActiveMedigun = (heals, 0f) })).ShouldBe(numbers);

    /// <summary>A spy disguised as a friend or cloaked gives nothing away, but one about to feign his death does (:549-566).</summary>
    [Test]
    public void Hurt_ASpy_GivesNothingAway()
    {
        ScenePlayer friend = Enemy() with { PlayerClass = Spy, DisguiseTeam = SceneTeams.Red };

        Count(Hurt(victim: friend)).ShouldBe(0);
        Count(Hurt(victim: friend with { DisguiseTeam = SceneTeams.Blu })).ShouldBe(1);
        Count(Hurt(victim: friend with { DisguiseTeam = 0, Conditions = new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0) })).ShouldBe(0);

        (TfDamageAccountPanel panel, HudState state) = Damage(("tf_dingalingaling_lasthit", "1"));
        List<TfHitSound> sounds = [];
        panel.HitSound = sounds.Add;
        panel.HandleGameEvent(Hurt(victim: friend), state with { PlaceOf = static _ => Place() with { FeignDeathReady = true } });
        (panel.Items.Count, sounds.Single().Script).ShouldBe((1, "Player.KillSoundDefaultDing"), "he is to seem dead");
    }

    /// <summary>One the server sends no more is still a player as the client last had him (:542-566), and a spy gives nothing away.</summary>
    [TestCase(Spy, 3, true, 0)]
    [TestCase(Spy, 2, false, 0)]
    [TestCase(Spy, 3, false, 1)]
    [TestCase(Scout, 2, true, 1)]
    public void Hurt_ADormantPlayer_IsWhoHeWas(int playerClass, int disguiseTeam, bool stealthed, int numbers)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        HudEntityPlace held = Place() with { Player = new HudHeldPlayer(playerClass, SceneTeams.Blu, disguiseTeam, stealthed) };
        panel.HandleGameEvent(Hurt() with { Players = [Recorder()] }, state with { PlaceOf = _ => held });
        panel.Items.Count.ShouldBe(numbers);
    }

    /// <summary>Healing below 0 is in the other color, over a patient and over a building (:1047-1050).</summary>
    [Test]
    public void HandleGameEvent_HealingBelowZero_IsNegative()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.HandleGameEvent(Told("player_healed", ("patient", 102), ("healer", 101), ("amount", -5)), state);
        panel.HandleGameEvent(Told("building_healed", ("building", 90), ("healer", 1), ("amount", -6)), state);
        panel.Items.Select(static item => $"{item.Amount} {item.Color}").ShouldBe(["-5 (255, 0, 0, 255)", "-6 (255, 0, 0, 255)"]);
    }

    /// <summary>
    /// No number over whom a brush hides from his eye (:622-625), which is where the event found him and not the frame's camera, so a seek has the same (D270);
    /// the sound is heard all the same.
    /// </summary>
    [Test]
    public void Hurt_BehindAWall_IsOnlyHeard()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(("tf_dingalingaling", "1"));
        List<TfHitSound> sounds = [];
        List<(Vector3 Place, Vector3 Eye)> traced = [];
        panel.HitSound = sounds.Add;
        panel.HandleGameEvent(
            Hurt(local: Recorder() with { X = 7f, ViewOffsetZ = 45f }),
            state with
            {
                NoBrushBetween = (place, eye) =>
                {
                    traced.Add((place, eye));
                    return false;
                },
            });

        (panel.Items.Count, sounds.Count).ShouldBe((0, 1));
        traced.ShouldBe([(new Vector3(100f, 0f, 40f), new Vector3(7f, 0f, 45f))]);
    }

    /// <summary>His own hit runs "DamagedPlayer" (:571), on which a custom HUD hangs its hit marker, numbers or none; his patient's does not.</summary>
    [TestCase(1, 1)]
    [TestCase(3, 0)]
    public void Hurt_ByHim_RunsTheHitMarkersAnimation(int attacker, int running)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(("hud_combattext", "0"));
        VguiAnimationController animations = HudViewport.Of(panel)!.Animations;
        animations.SetScriptFile(HudViewport.Of(panel)!, "scripts/hits.txt", wipeAll: true, HudViewport.Of(panel)!.Context!).ShouldBeTrue();
        panel.HandleGameEvent(Hurt(attacker: attacker, local: Recorder() with { PlayerClass = Medic, ActiveMedigun = (3, 0f) }), state);
        animations.ActiveAnimationCount.ShouldBe(running);
    }

    /// <summary>"Reduce lifetime when count grows too high" (:1077): with eleven the oldest go early, until there are ten.</summary>
    [TestCase(10.7f, 11)]
    [TestCase(10.9f, 10)]
    public void Paint_MoreThanTen_GoSooner(float at, int left)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();

        for (int hit = 0; hit < 11; hit++)
        {
            panel.HandleGameEvent(Hurt(), state);
        }

        Painted(panel, state with { CurTime = at });
        panel.Items.Count.ShouldBe(left);
    }

    /// <summary>A number goes across too where the file gives it an end (:990), and one below 0 the other way where it says so (:1110).</summary>
    [TestCase(15, "+@63,25")]
    [TestCase(-15, "-@-37,75")]
    public void Paint_WhereTheFileSaysSo_GoesAcrossAndFlips(int amount, string first)
    {
        HudViewport viewport = Viewport("\"delta_item_end_x\" \"113\" \"negative_flip_dir\" \"1\"");
        TfHealthAccountPanel panel = new(viewport);
        Laid(viewport);
        panel.HandleGameEvent(Told("player_healonhit", ("entindex", 1), ("amount", amount)));
        Painted(panel, State() with { CurTime = 10.75f }).Glyphs[0].ShouldBe(first);
    }

    /// <summary>The match's summary hides the healing's (:406) and not the damage's, whose `ShouldDraw` does not ask (:825-839).</summary>
    [Test]
    public void ShouldDraw_InTheMatchsSummary_IsTheDamagesAlone()
    {
        (TfDamageAccountPanel damage, HudState state) = Damage();
        TfHealthAccountPanel health = new(HudViewport.Of(damage)!);
        Laid(HudViewport.Of(damage)!);
        damage.HandleGameEvent(Hurt(), state);
        health.HandleGameEvent(Told("player_healonhit", ("entindex", 1), ("amount", 15)));
        (damage.ShouldDraw(state), health.ShouldDraw(state)).ShouldBe((true, true), "the control");

        HudState summary = state with { Rules = default(SceneGameRules) with { ShowMatchSummary = true } };
        (damage.ShouldDraw(summary), health.ShouldDraw(summary)).ShouldBe((true, false));
    }

    /// <summary>Its pitch where one is asked for, and a kill's between its own two; none of its own takes the hit's (:128-140).</summary>
    [TestCase(100, "tf_dingaling_pitch_override", "Player.HitSoundDefaultDing 180")]
    [TestCase(0, "tf_dingaling_pitch_override", "Player.KillSoundDefaultDing 180")]
    [TestCase(0, "tf_dingaling_lasthit_pitch_override", "Player.KillSoundDefaultDing 180")]
    [TestCase(100, "tf_dingaling_lasthit_pitch_override", "Player.HitSoundDefaultDing 100")]
    [TestCase(0, "", "Player.KillSoundDefaultDing 30")]
    public void Hurt_AtThePitchAskedFor_IsHeard(int health, string asked, string heard)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(
            ("tf_dingalingaling", "1"), ("tf_dingalingaling_lasthit", "1"), ("tf_dingaling_lasthit_pitchmindmg", "20"), ("tf_dingaling_lasthit_pitchmaxdmg", "40"), (asked, "180"));
        List<TfHitSound> sounds = [];
        panel.HitSound = sounds.Add;
        panel.HandleGameEvent(Hurt(damage: 80, more: ("health", health)), state);
        $"{sounds.Single().Script} {sounds.Single().Pitch}".ShouldBe(heard);
    }

    /// <summary>A seek back forgets when the last sound was, or the first hit there would be silent (D270).</summary>
    [Test]
    public void SeekReset_BeforeTheLastSound_ForgetsIt()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(("tf_dingalingaling", "1"), ("tf_dingalingaling_repeat_delay", "0.5"));
        List<TfHitSound> sounds = [];
        panel.HitSound = sounds.Add;
        panel.HandleGameEvent(Hurt(), state);
        panel.SeekReset();
        panel.HandleGameEvent(Hurt() with { CurTime = 3f }, state);
        (sounds.Count, panel.Items.Count).ShouldBe((2, 1));
    }

    /// <summary>Large letters for a crit, or by the kind of its bonus and then not by the crit (:688-694).</summary>
    [TestCase("crit", 1, true)]
    [TestCase("minicrit", 1, true)]
    [TestCase("bonuseffect", 2, true)]
    [TestCase("bonuseffect", 3, false)]
    [TestCase("health", 5, false)]
    public void Hurt_ByItsKind_IsLarge(string field, int value, bool large)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.HandleGameEvent(Hurt(more: (field, value)), state);

        panel.Items.Single().Large.ShouldBe(large);
    }

    /// <summary>With batching two of one source within the window are one, the newer one's; others stand (:1092-1104).</summary>
    [TestCase("1", 10.1f, 2, "-80")]
    [TestCase("1", 10.3f, 2, "-40 -40")]
    [TestCase("0", 10.1f, 2, "-40 -40")]
    [TestCase("1", 10.1f, 3, "-40 -40")]
    public void Paint_NumbersOfOneSource_AreAddedUp(string batching, float second, int other, string texts)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(("hud_combattext_batching", batching), ("hud_combattext_batching_window", "0.2"));
        panel.HandleGameEvent(Hurt(), state);
        panel.HandleGameEvent(Hurt(victimIndex: other) with { CurTime = second }, state);
        Painted(panel, state);

        string.Join(' ', panel.Items.Select(static item => item.Amount)).ShouldBe(texts);
    }

    /// <summary>A number is whole for half its life and then fades; when its time is up it goes (:1085-1088, :1181).</summary>
    [TestCase(10f, "-40 255 0 0 255")]
    [TestCase(10.7f, "-40 255 0 0 255")]
    [TestCase(11.125f, "-40 255 0 0 129")]
    [TestCase(11.5f, "")]
    public void Paint_ANumber_FadesInItsSecondHalf(float now, string drawn)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.HandleGameEvent(Hurt(), state);

        string.Join(' ', Painted(panel, state with { CurTime = now }).Runs.Select(static run => run.Text + " " + run.Colour)).ShouldBe(drawn);
        panel.Items.Count.ShouldBe(string.IsNullOrEmpty(drawn) ? 0 : 1);
    }

    /// <summary>What he heals is green over the patient, a building 64 over its foot, points pink over a player or at anything's foot, in tens (:710-819).</summary>
    [Test]
    public void HandleGameEvent_HealingAndPoints_HaveTheirOwnPlaces()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.HandleGameEvent(Told("player_healed", ("patient", 102), ("healer", 101), ("amount", 24)), state);
        panel.HandleGameEvent(Told("building_healed", ("building", 90), ("healer", 1), ("amount", 30)), state);
        panel.HandleGameEvent(Told("player_bonuspoints", ("player_entindex", 1), ("source_entindex", 2), ("points", 20)), state);
        panel.HandleGameEvent(Told("player_bonuspoints", ("player_entindex", 1), ("source_entindex", 90), ("points", 10)), state);
        panel.HandleGameEvent(Told("player_bonuspoints", ("player_entindex", 1), ("source_entindex", 90), ("points", 9)), state);
        panel.HandleGameEvent(Told("player_healed", ("patient", 101), ("healer", 102), ("amount", 24)), state);

        panel.Items.Select(static item => (item.Amount, item.Start, item.End - item.Start, item.Color.Red, item.Color.Green, item.Color.Blue)).ShouldBe(
        [
            (24, 86, 32, (byte)0, (byte)255, (byte)0), (30, 71, 32, (byte)0, (byte)255, (byte)0),
            (2, 86, 16, (byte)255, (byte)0, (byte)255), (1, 3, 16, (byte)255, (byte)0, (byte)255),
        ]);
    }

    /// <summary>`hud_combattext_healing` has no healing (:712, :787); the points stay.</summary>
    [Test]
    public void HandleGameEvent_WithoutHealingNumbers_KeepsThePoints()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(("hud_combattext_healing", "0"));
        panel.HandleGameEvent(Told("player_healed", ("patient", 102), ("healer", 101), ("amount", 24)), state);
        panel.HandleGameEvent(Told("building_healed", ("building", 90), ("healer", 1), ("amount", 30)), state);
        panel.HandleGameEvent(Told("player_bonuspoints", ("player_entindex", 1), ("source_entindex", 2), ("points", 20)), state);

        panel.Items.Single().Amount.ShouldBe(2);
    }

    /// <summary>A tank's or a building's is by its entity, and its attacker's own field (:698-709).</summary>
    [Test]
    public void Hurt_AThing_HasItsNumber()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.HandleGameEvent(Told("npc_hurt", ("attacker_player", 101), ("entindex", 90), ("damageamount", 65), ("health", 400), ("crit", 1)), state);

        (panel.Items.Single().Amount, panel.Items.Single().Source, panel.Items.Single().Large).ShouldBe((-65, 90, true));
    }

    /// <summary>The pitch from 10 damage to 150, a volume of its own, and which of the nine sounds; a kill's own where that is on (:582-616, :116-171).</summary>
    [TestCase(80, 100, "Player.HitSoundNotes 0.5 75")]
    [TestCase(5, 100, "Player.HitSoundNotes 0.5 50")]
    [TestCase(400, 100, "Player.HitSoundNotes 0.5 100")]
    [TestCase(80, 0, "Player.KillSoundSpace 0.25 120")]
    public void Hurt_WithItsSounds_IsHeard(int damage, int health, string heard)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(
            ("tf_dingalingaling", "1"), ("tf_dingalingaling_effect", "2"), ("tf_dingaling_volume", "0.5"), ("tf_dingaling_pitchmindmg", "50"), ("tf_dingaling_pitchmaxdmg", "100"),
            ("tf_dingalingaling_lasthit", "1"), ("tf_dingalingaling_last_effect", "5"), ("tf_dingaling_lasthit_volume", "0.25"), ("tf_dingaling_lasthit_pitch_override", "120"));
        List<TfHitSound> sounds = [];
        panel.HitSound = sounds.Add;
        panel.HandleGameEvent(Hurt(damage: damage, more: ("health", health)), state);

        TfHitSound sound = sounds.Single();
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{sound.Script} {sound.Volume} {sound.Pitch}").ShouldBe(heard);
    }

    /// <summary>A wait between two sounds, which a kill's does not keep (:576-584); neither is on by itself.</summary>
    [Test]
    public void Hurt_AgainTooSoon_IsSilent()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(("tf_dingalingaling", "1"), ("tf_dingalingaling_lasthit", "1"), ("tf_dingalingaling_repeat_delay", "0.5"));
        List<TfHitSound> sounds = [];
        panel.HitSound = sounds.Add;

        foreach ((float at, int health) in ((float, int)[])[(10f, 100), (10.4f, 100), (10.5f, 0), (10.9f, 100), (11.1f, 100)])
        {
            panel.HandleGameEvent(Hurt(more: ("health", health)) with { CurTime = at }, state);
        }

        sounds.Select(static sound => sound.Script).ShouldBe(["Player.HitSoundDefaultDing", "Player.KillSoundDefaultDing", "Player.HitSoundDefaultDing"]);

        (TfDamageAccountPanel silent, HudState off) = Damage(("tf_dingalingaling", "0"), ("tf_dingalingaling_lasthit", "0"));
        silent.HitSound = static _ => throw new System.InvalidOperationException("no sound was asked for");
        silent.HandleGameEvent(Hurt(), off);

        // Since 2026-12-15 both are on unless a config says otherwise (tf_hud_account.cpp:88, :94, B1372).
        sounds.Clear();
        (TfDamageAccountPanel panelAsShipped, HudState shipped) = Damage();
        panelAsShipped.HitSound = sounds.Add;
        panelAsShipped.HandleGameEvent(Hurt(more: ("health", 100)), shipped);
        panelAsShipped.HandleGameEvent(Hurt(more: ("health", 0)), shipped);
        sounds.Select(static sound => sound.Script).ShouldBe(["Player.HitSoundDefaultDing", "Player.KillSoundDefaultDing"]);
    }

    /// <summary>What he heals himself by a hit rises at the panel over his health, `+` before it (:315-384); another's is no number.</summary>
    [Test]
    public void HealOnHit_HisOwn_RisesInThePanel()
    {
        HudViewport viewport = Viewport();
        TfHealthAccountPanel panel = new(viewport);
        Laid(viewport);
        panel.HandleGameEvent(Told("player_healonhit", ("entindex", 2), ("amount", 9)));
        panel.HandleGameEvent(Told("player_healonhit", ("entindex", 1), ("amount", 15)));

        HudState state = State();
        TextRecorder surface = Painted(panel, state with { CurTime = 10.75f });
        surface.Runs.Single().ShouldBe(("+15", "0 255 0 255"));
        surface.Glyphs[0].ShouldBe("+@13,25");
    }

    /// <summary>All go as he dies (:389-395, :825-831).</summary>
    [Test]
    public void ShouldDraw_AsHeDies_ForgetsThemAll()
    {
        (TfDamageAccountPanel panel, HudState state) = Damage();
        panel.ShouldDraw(state).ShouldBeFalse();
        panel.HandleGameEvent(Hurt(), state);
        panel.ShouldDraw(state).ShouldBeTrue();
        panel.ShouldDraw(state with { Alive = false }).ShouldBeFalse();
        panel.ShouldDraw(state).ShouldBeFalse();
    }

    private static int Count(HudGameEvent fired, params (string Name, string Value)[] conVars)
    {
        (TfDamageAccountPanel panel, HudState state) = Damage(conVars);
        panel.HandleGameEvent(fired, state);
        return panel.Items.Count;
    }

    private static HudGameEvent Hurt(
        int damage = 40, int attacker = 1, int victimIndex = 2, ScenePlayer? victim = null, ScenePlayer? local = null, (string, int)? more = null)
    {
        List<(string, int)> fields = [("userid", 100 + victimIndex), ("attacker", 100 + attacker), ("damageamount", damage), ("health", 100)];

        if (more is { } added)
        {
            fields.RemoveAll(field => field.Item1 == added.Item1);
            fields.Add(added);
        }

        ScenePlayer enemy = victim ?? Enemy();
        return Told("player_hurt", [.. fields]) with { Players = [local ?? Recorder(), enemy, enemy with { EntityIndex = 3, PlayerClass = Scout }] };
    }

    private static HudGameEvent Told(string name, params (string Name, int Value)[] fields)
    {
        Dictionary<int, PlayerInfo> roster = Enumerable.Range(1, 3).ToDictionary(static slot => slot, static slot => new PlayerInfo("p", 100 + slot, "ID", slot, false, false));
        return new HudGameEvent(
            new SceneGameEvent(0, name, fields.ToDictionary(static field => field.Name, static object? (field) => field.Value), roster) { Read = 0 },
            10f, [Recorder(), Enemy()], 1, default, string.Empty, 0);
    }

    private static ScenePlayer Recorder() => new(1, 0f, 0f, 0f, SceneTeams.Red, 125, Scout, LifeState: 0);

    private static ScenePlayer Enemy() => new(2, 100f, 0f, 0f, SceneTeams.Blu, 125, Scout, LifeState: 0);

    private static HudEntityPlace Place() => new(new Vector3(100f, 0f, 3f), new Vector3(100f, 0f, 43f), 1f, false);

    private static HudState State(params (string Name, string Value)[] conVars) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(conVars),
            PlaceOf = static _ => Place(),
            NoBrushBetween = static (_, _) => true,
            WorldToScreen = [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f],
        };

    private static (TfDamageAccountPanel Panel, HudState State) Damage(params (string Name, string Value)[] conVars)
    {
        HudViewport viewport = Viewport();
        TfDamageAccountPanel panel = new(viewport);
        Laid(viewport);
        HudState state = State(conVars);
        viewport.SetState(state);
        return (panel, state);
    }

    private static TextRecorder Painted(TfAccountPanel panel, HudState state)
    {
        HudViewport viewport = HudViewport.Of(panel)!;
        TextRecorder surface = new();
        viewport.SetState(state);
        panel.Paint(surface, viewport.Context!);
        return surface;
    }

    private static void Laid(HudViewport viewport) => VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);

    private static HudViewport Viewport(string health = "")
    {
        const string Common = "\"PositiveColor\" \"0 255 0 255\" \"NegativeColor\" \"255 0 0 255\" \"delta_lifetime\" \"1.5\"";
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/HudDamageAccount.res"] = Encoding.UTF8.GetBytes("R { \"CDamageAccountPanel\" { \"fieldName\" \"CDamageAccountPanel\" \"delta_item_end_y\" \"0\" " + Common + " } }"),
            ["resource/UI/HudHealthAccount.res"] = Encoding.UTF8.GetBytes(
                "R { \"CHealthAccountPanel\" { \"fieldName\" \"CHealthAccountPanel\" \"delta_item_x\" \"13\" \"delta_item_start_y\" \"50\" \"delta_item_end_y\" \"0\" " + health + Common + " } }"),
            ["scripts/hits.txt"] = Encoding.UTF8.GetBytes("event DamagedPlayer { Animate CDamageAccountPanel Alpha \"0\" Linear 0.0 0.5 }"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = files.GetValueOrDefault,
            },
        };
    }
}
