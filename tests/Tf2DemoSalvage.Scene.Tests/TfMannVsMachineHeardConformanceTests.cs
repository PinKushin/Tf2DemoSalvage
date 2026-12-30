using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What `CTFHudMannVsMachineStatus` keeps of what it heard (tf_hud_mann_vs_machine_status.cpp:52-116, :1212-1575, :1684-1768), B1235.</summary>
public sealed class TfMannVsMachineHeardConformanceTests
{
    private const int BetweenRounds = 10, Running = 4;

    /// <summary>600 credits fell in the wave just over and 200 were found.</summary>
    private static readonly SceneWaveStats Stats = new(2, default, new SceneWaveCredits(600, 200, 0), default, 0);

    /// <summary>Counted up for two seconds and for one, "Rating" half a second on, its letter another, and gone after twelve more.</summary>
    [TestCase(1.05f, 100, null, false, null, true)]
    [TestCase(2.55f, 200, 178, false, null, true)]
    [TestCase(3.35f, 200, 400, true, null, true)]
    [TestCase(3.95f, 200, 400, true, "F", true)]
    [TestCase(15.9f, 200, 400, true, "F", true)]
    [TestCase(16.6f, 200, 400, true, "F", false)]
    public void Tick_AfterAWave_CountsItsCreditsUp(float after, int collected, int? missed, bool rated, string? rating, bool visible)
    {
        TfWaveSummary summary = Ticked(Stats, after).Summary;

        // Within a tick of the panel's.
        (summary.Collected ?? 0).ShouldBeInRange(collected - 11, collected);
        (summary.Missed is null).ShouldBe(missed is null);
        (summary.Missed ?? 0).ShouldBeInRange((missed ?? 0) - 41, (missed ?? 0) + 41);
        (summary.Rated, summary.Rating, summary.Visible).ShouldBe((rated, rating, visible));
    }

    /// <summary>`RatingScoreUpdate` (:1427-1456), a `float` held against `double`s: 0.9 and 0.7 are less as floats.</summary>
    [TestCase(100, 100, "A+")]
    [TestCase(91, 100, "A")]
    [TestCase(90, 100, "B")]
    [TestCase(80, 100, "B")]
    [TestCase(71, 100, "C")]
    [TestCase(70, 100, "D")]
    [TestCase(60, 100, "D")]
    [TestCase(59, 100, "F")]
    [TestCase(0, 0, "F")]
    public void Tick_TheRating_IsTheShareFound(int found, int fell, string expected) =>
        Ticked(Stats with { Previous = new SceneWaveCredits(fell, found, 0) }, 5f).Summary.Rating.ShouldBe(expected);

    /// <summary>
    /// The bonus shows its label by what it is and its number only once it changes (:1507-1531): one known as the summary came has no number, and that is
    /// the engine's.
    /// </summary>
    [TestCase(100, null)]
    [TestCase(0, 100)]
    public void Tick_ABonus_HasANumberOnlyIfItCameLater(int known, int? shown)
    {
        TfMannVsMachineHeard heard = Told(Stats with { Previous = new SceneWaveCredits(600, 600, known) });
        Tick(ref heard, Stats with { Previous = new SceneWaveCredits(600, 600, 100) }, 5f);

        (heard.Summary.BonusShown, heard.Summary.Bonus).ShouldBe((true, shown));
    }

    /// <summary>Hidden by the next wave's start and not ended, it is taken for one that shows: the next wave's only starts it over (:1256), unseen.</summary>
    [Test]
    public void Hear_AWaveOverAfterOneCutShort_ShowsNothing()
    {
        TfMannVsMachineHeard heard = Told(Stats);
        Tick(ref heard, Stats, 5f);
        heard.Summary.Visible.ShouldBeTrue("the control");

        heard.Tick(State(Stats, 105.1f) with { RoundState = Running });
        heard.Summary.Visible.ShouldBeFalse();

        Announce(ref heard, 2, Stats, 200f);
        heard.Tick(State(Stats, 200.1f));
        heard.Summary.Visible.ShouldBeFalse();
    }

    /// <summary>A respec is told of once (:1526-1562), and never where they are off.</summary>
    [TestCase("1", true)]
    [TestCase("0", false)]
    public void Tick_ARespec_IsToldOfOnce(string enabled, bool told)
    {
        TfMannVsMachineHeard heard = Told(Stats);
        HudState state = State(Stats with { Respecs = 1 }, 100.1f) with { ConVars = new HudConVars(name => name == "tf_mvm_respec_enabled" ? enabled : null) };

        heard.Tick(state).ShouldBe(told);
        heard.Tick(state with { CurTime = 100.2f }).ShouldBeFalse();
        heard.Summary.Respecs.ShouldBe(told ? 1 : null);
    }

    /// <summary>The first spies are warned of, the last one's death told, and a new wave forgets them (:1696-1766).</summary>
    [Test]
    public void Hear_SpiesComeAndGo_SaysSoOnce()
    {
        TfMannVsMachineHeard heard = default;

        heard.Hear(Spies(3)).ShouldBe(TfMannVsMachineHeard.SpyAlert);
        heard.Hear(Spies(2)).ShouldBeNull();
        heard.Hear(Spies(0)).ShouldBe("Announcer.mvm_spybot_death_all");
        heard.Hear(Spies(0)).ShouldBeNull();
        heard.Hear(Spies(1, spy: false)).ShouldBeNull();

        heard.Hear(Spies(1)).ShouldBe(TfMannVsMachineHeard.SpyAlert);
        heard.Hear(Event("mvm_begin_wave", [])).ShouldBeNull();
        heard.Hear(Spies(1)).ShouldBe(TfMannVsMachineHeard.SpyAlert);
    }

    /// <summary>The mission is won (:91-116): a second of splash, then what the server does and when, which it may change.</summary>
    [Test]
    public void Hear_AVictory_SplashesForASecondAndTellsWhenItEnds()
    {
        TfMannVsMachineHeard heard = default;
        heard.Hear(Message(SceneUserMessage.MvmVictory, 1, 30), null, 100f);
        (heard.SplashUntil, heard.Kicking, heard.ServerEnds).ShouldBe((101f, true, 130f));

        heard.Tick(State(Stats, 101f));
        heard.SplashUntil.ShouldNotBeNull();
        heard.Tick(State(Stats, 101.1f));
        heard.SplashUntil.ShouldBeNull();

        heard.Hear(Message(SceneUserMessage.MvmServerKickTimeUpdate, 60), null, 110f);
        heard.ServerEnds.ShouldBe(170f);
    }

    /// <summary>Another announcement is no summary.</summary>
    [Test]
    public void Hear_AnotherAnnouncement_IsNoSummary()
    {
        TfMannVsMachineHeard heard = default;
        heard.Hear(Message(SceneUserMessage.MvmAnnouncement, 1, 1), null, 100f);

        heard.Summary.Visible.ShouldBeFalse();
    }

    /// <summary>A lost wave's panel (`WaveFailed`, :1938) is not for the first, and is up until the next starts (tf_hud_mann_vs_machine_loss.cpp:88).</summary>
    [TestCase(1, false)]
    [TestCase(2, true)]
    public void Hear_ALostWave_IsUpUntilTheNextStarts(int wave, bool shown)
    {
        TfMannVsMachineHeard heard = default;
        HudState state = State(Stats, 100f);
        state = state with { Wave = state.Wave! with { Count = wave } };
        heard.Hear(Message(SceneUserMessage.MvmWaveFailed), state.Wave, 100f);
        heard.Tick(state);
        heard.Loss.ShouldBe(shown ? new TfWaveLoss(wave, 1) : null);

        heard.Tick(state with { Wave = state.Wave with { BetweenWaves = false } });
        heard.Loss.ShouldBeNull();
    }

    /// <summary>Both panels go with their level (tf_hud_mann_vs_machine_victory.cpp:1844), another of Mann vs. Machine's as well as one with no wave.</summary>
    [TestCase(1, true)]
    [TestCase(2, false)]
    [TestCase(null, false)]
    public void On_ALevel_KeepsWhatIsOfItAlone(int? level, bool kept)
    {
        TfMannVsMachineHeard heard = default;
        HudState state = State(Stats, 100f);
        SceneWave wave = state.Wave! with { Level = 1 };
        heard.Hear(Message(SceneUserMessage.MvmVictory, 0, 20), wave, 100f);
        heard.Tick(state with { CurTime = 102f, Wave = wave });
        heard.Hear(Message(SceneUserMessage.MvmWaveFailed), wave, 102f);

        heard.On(level is { } now ? wave with { Level = now, Count = 1 } : null);

        (heard.Victory is not null, heard.Loss is not null).ShouldBe((kept, kept));
    }

    /// <summary>The panel steps at each of its ticks, however little of the recording went by: played at half speed too.</summary>
    [Test]
    public void Count_AtHalfSpeed_StepsAtEachTick()
    {
        TfMannVsMachineHeard heard = default;
        HudState state = State(new SceneWaveStats(7, new SceneWaveCredits(1000, 1000, 0), default, default, 0), 100f);
        heard.Hear(Message(SceneUserMessage.MvmVictory, 0, 20), state.Wave, 100f);
        heard.Tick(state with { CurTime = 102f });

        heard.Count(102.05f);

        heard.Victory?.Shown(0).ShouldNotBeNull().ShouldBeInRange(24, 25);
    }

    /// <summary>
    /// A mission won (tf_hud_mann_vs_machine_victory.cpp:166-215): after the splash's second, what was collected in two seconds, missed in one, the bonus
    /// and the three of what was spent in half a one each, then "Rating" and its letter; of the stats as they were as it opened.
    /// </summary>
    [TestCase(0.5f, "- - - - - -", false, null)]
    [TestCase(2.1f, "~ - - - - -", false, null)]
    [TestCase(3.6f, "900 ~ - - - -", false, null)]
    [TestCase(4.4f, "900 100 ~ - - -", false, null)]
    [TestCase(4.9f, "900 100 50 ~ - -", false, null)]
    [TestCase(6.5f, "900 100 50 700 20 5", true, null)]
    [TestCase(8.0f, "900 100 50 700 20 5", true, "B")]
    [TestCase(60f, "900 100 50 700 20 5", true, "B")]
    public void Tick_AfterAMissionWon_CountsItsCreditsUp(float after, string numbers, bool rated, string? rating)
    {
        TfMannVsMachineHeard heard = default;
        SceneWaveStats stats = new(7, new SceneWaveCredits(400, 300, 50), new SceneWaveCredits(600, 600, 0), default, 0);
        HudState state = State(stats, 100f);
        state = state with { RoundState = 8, Wave = state.Wave! with { BetweenWaves = false, Spending = new SceneWaveSpending(7, default, default, new SceneSpending(20, 5, 700)) } };
        heard.Hear(Message(SceneUserMessage.MvmVictory, 0, 20), state.Wave, 100f);

        for (int tick = 1; tick * 0.1f <= after; tick++)
        {
            // What the server resets while it is up changes nothing.
            Step(ref heard, state with { CurTime = 100f + (tick * 0.1f), Wave = tick > 12 ? state.Wave with { Stats = default, Spending = default } : state.Wave });
        }

        // The host steps it with every tick of the demo, for a seek, and comes to the same (D270).
        TfMannVsMachineHeard host = default;
        host.Hear(Message(SceneUserMessage.MvmVictory, 0, 20), state.Wave, 100f);

        for (int tick = 1; tick * 0.01f <= after; tick++)
        {
            Step(ref host, state with { CurTime = 100f + (tick * 0.01f), Wave = tick > 120 ? state.Wave with { Stats = default, Spending = default } : state.Wave }, pace: 0.095f);
        }

        ((host.Victory?.Shown(0) ?? 0) - (heard.Victory?.Shown(0) ?? 0)).ShouldBeInRange(-60, 60, "within a step");
        (host.Victory?.Shown(5), host.Victory?.Rating).ShouldBe((heard.Victory?.Shown(5), rating));

        static void Step(ref TfMannVsMachineHeard stepped, HudState now, float pace = 0f)
        {
            stepped.Count(now.CurTime, pace);
            stepped.Tick(now);
        }

        TfVictoryCount count = heard.Victory ?? default;
        int[] whole = [900, 100, 50, 700, 20, 5];
        string shows = string.Join(' ', whole.Select((all, at) => count.Shown(at) switch
        {
            null => "-",
            { } shown when shown == all => $"{shown}",
            _ => "~",
        }));
        shows.ShouldBe(numbers);
        (heard.Victory is not null, count.Rated, count.Rating, count.Counting).ShouldBe((after > 1f, rated, rating, shows.Contains('~', System.StringComparison.Ordinal)));
    }

    private static TfMannVsMachineHeard Ticked(SceneWaveStats stats, float after)
    {
        TfMannVsMachineHeard heard = Told(stats);
        Tick(ref heard, stats, after);
        return heard;
    }

    private static TfMannVsMachineHeard Told(SceneWaveStats stats)
    {
        TfMannVsMachineHeard heard = default;
        Announce(ref heard, 1, stats, 100f);
        return heard;
    }

    private static void Announce(ref TfMannVsMachineHeard heard, byte wave, SceneWaveStats stats, float now) =>
        heard.Hear(Message(SceneUserMessage.MvmAnnouncement, 0, wave), State(stats, now).Wave, now);

    /// <summary>As the panel ticks, ten times a second.</summary>
    private static void Tick(ref TfMannVsMachineHeard heard, SceneWaveStats stats, float after)
    {
        for (int tick = 1; tick * 0.1f <= after; tick++)
        {
            heard.Tick(State(stats, 100f + (tick * 0.1f)));
        }
    }

    private static HudState State(SceneWaveStats stats, float now) => new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 1, Alive: true)
    {
        CurTime = now,
        RoundState = BetweenRounds,
        Rules = new SceneGameRules(true, 0, false),
        Wave = new SceneWave([], 3, 8, 0, BetweenWaves: true, 0) { Stats = stats },
    };

    private static SceneUserMessage Message(string name, params byte[] body) => new(1, 60, body) { Name = name };

    private static SceneGameEvent Spies(int count, bool spy = true) =>
        Event("mvm_mission_update", new Dictionary<string, object?> { ["class"] = spy ? 8 : 2, ["count"] = count });

    private static SceneGameEvent Event(string name, Dictionary<string, object?> values) => new(1, name, values, new Dictionary<int, PlayerInfo>()) { Read = 1 };
}
