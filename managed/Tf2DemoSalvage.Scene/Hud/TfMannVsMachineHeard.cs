using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// What `CTFHudMannVsMachineStatus` keeps of the events and messages it heard (tf_hud_mann_vs_machine_status.cpp:52-116, :1684-1768): the panel's own,
/// and the same stepped by the host for a seek to hand it (D270).
/// </summary>
public record struct TfMannVsMachineHeard
{
    /// <summary>`VICTORY_SPLASH_TIME`.</summary>
    private const float VictorySplashTime = 1f;

    /// <summary>`TF_MVM_ANNOUNCEMENT_WAVE_COMPLETE`.</summary>
    private const int WaveComplete = 0;

    private const string MissionUpdate = "mvm_mission_update";

    /// <summary>The event of a wave that starts.</summary>
    internal const string BeginWave = "mvm_begin_wave";

    // `m_pObjective`, by the level it is of; null for none.
    private int? _level;

    // `m_nSpyMissionCount`.
    private int _spies;

    /// <summary>The first spies' line, with which the warning sweeps over the wave.</summary>
    public const string SpyAlert = "Announcer.MVM_Spy_Alert";

    /// <summary>The events it listens for, but for `localplayer_changeteam`.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>([MissionUpdate, BeginWave], StringComparer.Ordinal);

    /// <summary>The wave's summary.</summary>
    public TfWaveSummary Summary { get; private set; }

    /// <summary>`m_flVictoryTimer` while `m_bInVictorySplash`; null when not.</summary>
    public float? SplashUntil { get; private set; }

    /// <summary>`m_bIsServerKicking`.</summary>
    public bool Kicking { get; private set; }

    /// <summary>`m_flServerEndTime`.</summary>
    public float ServerEnds { get; private set; }

    /// <summary>What the panel of a lost wave says, while it is up; else null.</summary>
    public TfWaveLoss? Loss { get; private set; }

    /// <summary>
    /// What the panel of a mission won has counted, once it is up. **Ours**: it goes as the next wave begins. In TF2 it stands until its player closes it, over
    /// the next mission too, and a recording does not say when he did.
    /// </summary>
    public TfVictoryCount? Victory { get; private set; }

    /// <summary>`FireGameEvent` (:1684).</summary>
    /// <param name="fired">The event.</param>
    /// <returns>What the announcer says of it, or null.</returns>
    public string? Hear(SceneGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (fired.Name == BeginWave)
        {
            _spies = 0;
            Close();
            return null;
        }

        if (fired.Name != MissionUpdate || fired.GetInt("class") != Disguise.SpyClass)
        {
            return null;
        }

        int before = _spies;
        _spies = Math.Max(fired.GetInt("count"), 0);

        return (before, _spies) switch
        {
            (0, > 0) => SpyAlert,
            (not 0, 0) => "Announcer.mvm_spybot_death_all",
            _ => null,
        };
    }

    /// <summary>`MVMWaveFailed`, `MVMAnnouncement`, `MVMVictory` and `MVMServerKickTimeUpdate`.</summary>
    /// <param name="message">The message.</param>
    /// <param name="wave">The wave, whose stats a summary counts.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    public void Hear(SceneUserMessage message, SceneWave? wave, float curTime)
    {
        ArgumentNullException.ThrowIfNull(message);
        On(wave);

        switch (message.Name)
        {
            case SceneUserMessage.MvmWaveFailed when wave?.Count > 1:
                // `WaveFailed` (:1938): the first wave's loss has no panel.
                Loss = new TfWaveLoss(wave.Count, message.Tick);
                break;
            case SceneUserMessage.MvmAnnouncement when message.ByteAt(0) == WaveComplete:
                TfWaveSummary shown = Summary;
                shown.Show(message.ByteAt(1), wave?.Stats ?? default, curTime);
                Summary = shown;
                break;
            case SceneUserMessage.MvmVictory:
                SplashUntil = curTime + VictorySplashTime;
                Kicking = message.ByteAt(0) != 0;
                ServerEnds = curTime + message.ByteAt(1);
                break;
            case SceneUserMessage.MvmServerKickTimeUpdate:
                ServerEnds = curTime + message.ByteAt(0);
                break;
            default:
                break;
        }
    }

    /// <summary>Both panels go with their level: `m_pObjective != TFObjectiveResource()` (tf_hud_mann_vs_machine_victory.cpp:1844).</summary>
    /// <param name="wave">The wave; null for none.</param>
    public void On(SceneWave? wave)
    {
        if (wave?.Level != _level)
        {
            _level = wave?.Level;
            Close();
        }
    }

    /// <summary>Both panels go: a wave begins.</summary>
    public void Close() => (Victory, Loss) = (null, null);

    /// <summary>The victory's own `OnTick`, which comes first and whether the status draws or not (:1790-1796).</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="pace">
    /// For who calls it more often than the panel's own signal, how far apart two ticks are: each stage ends with the first tick past its time, so another
    /// pace would end them sooner.
    /// </param>
    public void Count(float curTime, float pace = 0f)
    {
        if (Victory is { } count)
        {
            count.Tick(curTime, pace);
            Victory = count;
        }
    }

    /// <summary>What the rest of `OnTick` steps (:1786): the summary, the end of the lost wave's panel, and that of the splash, which the victory's panel follows.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether the summary has just told of a respec.</returns>
    public bool Tick(HudState state)
    {
        TfWaveSummary summary = Summary;
        bool respec = summary.Tick(state);
        Summary = summary;

        // "Close it if the mission starts" (tf_hud_mann_vs_machine_loss.cpp:88).
        Loss = state.Wave is { BetweenWaves: false } ? null : Loss;

        if (state.CurTime > SplashUntil)
        {
            SplashUntil = null;
            Victory = TfVictoryCount.Of(state.Wave, state.CurTime);
        }

        return respec;
    }
}

/// <summary>`CMvMWaveLossPanel::ShowPanel`'s (tf_hud_mann_vs_machine_loss.cpp:152): which wave was lost, and what its two hints are drawn from.</summary>
/// <param name="Wave">`GetMannVsMachineWaveCount()` then.</param>
/// <param name="Tick">When it came.</param>
public readonly record struct TfWaveLoss(int Wave, int Tick);

/// <summary>`CVictoryPanel`'s state (tf_hud_mann_vs_machine_victory.cpp:166-420): the game's credits counted up one after the other, and what they are rated.</summary>
public record struct TfVictoryCount
{
    /// <summary>`CREDITS_COLLECTED_TIME`, `CREDITS_MISSED_TIME`, `CREDITS_BONUS_TIME`, `SHORT_TIME` three times, `RATING_LABEL_TIME` and `RATING_SCORE_TIME` (:27-41).</summary>
    private static readonly float[] Times = [2f, 1f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f];

    /// <summary>`RATING_LABEL`, before which each stage counts a number.</summary>
    private const int RatingLabel = 6;

    // `CaptureStats` (:338): as they were as it opened, "incase they reset while this screen is active".
    private SceneWaveCredits _credits;
    private SceneSpending _spent;

    private int _stage;
    private float _running;
    private float _previous;

    /// <summary>`RATING_LABEL`: whether "Rating:" shows.</summary>
    public readonly bool Rated => _stage > RatingLabel || (_stage == RatingLabel && _running > 0f);

    /// <summary>The letter, once it shows; else null.</summary>
    public readonly string? Rating => _stage > RatingLabel + 1 || (_stage == RatingLabel + 1 && _running > 0f) ? TfWaveSummary.Score(_credits) : null;

    /// <summary>Whether a number is on its way, which a sound goes with at each tick (:373-380).</summary>
    public readonly bool Counting => _stage < RatingLabel && Shown(_stage) is { } shown && shown != Whole(_stage);

    /// <summary>`ResetVictoryPanel` (:218).</summary>
    /// <param name="wave">The wave, for its stats; null for none, which counts nothing.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <returns>A count at its start.</returns>
    internal static TfVictoryCount Of(SceneWave? wave, float curTime) =>
        new() { _credits = wave?.Stats.Of(-1) ?? default, _spent = wave?.Spending.Of(-1) ?? default, _previous = curTime };

    /// <summary>A number as it shows: collected, missed, bonus, upgrades, buybacks, bottles; null while it is empty.</summary>
    /// <param name="which">Which, from 0.</param>
    /// <returns>It.</returns>
    public readonly int? Shown(int which) => (which - _stage) switch
    {
        < 0 => Whole(which),
        0 when _running > 0f => (int)(Whole(which) * Math.Min(_running / Times[which], 1f)),
        _ => null,
    };

    /// <summary>`OnTick` (:166).</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="pace">See <see cref="TfMannVsMachineHeard.Count"/>.</param>
    internal void Tick(float curTime, float pace)
    {
        if (_stage >= Times.Length || curTime - _previous <= pace)
        {
            return;
        }

        // The stage before ended with the last tick, and showed whole for it.
        if (_running >= Times[_stage])
        {
            _running = 0f;
            _stage++;
        }

        _running += curTime - _previous;
        _previous = curTime;
    }

    private readonly int Whole(int which) => which switch
    {
        0 => _credits.Acquired,
        1 => _credits.Dropped - _credits.Acquired,
        2 => _credits.Bonus,
        3 => _spent.Upgrades,
        4 => _spent.BuyBacks,
        _ => _spent.Bottles,
    };
}

/// <summary>`CWaveCompleteSummaryPanel`'s state (:1212-1575): what a wave's credits came to, counted up for two seconds and gone after sixteen.</summary>
public record struct TfWaveSummary
{
    // `CREDITS_COLLECTED_TIME`, `CREDITS_MISSED_TIME`, `RATING_LABEL_TIME`, `RATING_SCORE_TIME`, `WAIT_TIME` (:27-32).
    private const float CollectTime = 2f, MissedTime = 1f, LabelTime = 0.5f, ScoreTime = 0.5f, WaitTime = 12f;

    /// <summary>`CREDITS_COLLECT` to `FINISHED`; the engine never enters its other two.</summary>
    private enum Stage
    {
        Finished,
        Collect,
        Missed,
        RatingLabel,
        RatingScore,
        Wait,
    }

    private Stage _stage;
    private float _running;
    private float _previous;
    private int _wave;

    // `m_nCreditsCollected`, `m_nCreditsMissed` and `m_nCreditBonus`.
    private (int Collected, int Missed, int Bonus) _credits;

    /// <summary>`IsVisible()`.</summary>
    public bool Visible { get; private set; }

    /// <summary>`creditscollected`, null while empty.</summary>
    public int? Collected { get; private set; }

    /// <summary>`creditsmissed`, null while empty.</summary>
    public int? Missed { get; private set; }

    /// <summary>`creditbonus`. **Empty where the bonus was known as the summary came**: only a change of it is written (:1507).</summary>
    public int? Bonus { get; private set; }

    /// <summary>Whether the bonus' labels show.</summary>
    public bool BonusShown { get; private set; }

    /// <summary>Whether "Rating:" shows.</summary>
    public bool Rated { get; private set; }

    /// <summary>`ratingscore`: A+ to D, else F; null while empty.</summary>
    public string? Rating { get; private set; }

    /// <summary>`respeccount`, null while none is told of.</summary>
    public int? Respecs { get; private set; }

    /// <summary>`ShowWaveSummary` (:1254). While one shows, it only shows on for as long again; **one hidden before its end counts as showing**, so the next wave's is lost.</summary>
    /// <param name="wave">The wave, from 0.</param>
    /// <param name="stats">`MannVsMachineStats_GetInstance()`.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    internal void Show(int wave, in SceneWaveStats stats, float curTime)
    {
        if (_stage != Stage.Finished)
        {
            _running = 0f;
            return;
        }

        this = new TfWaveSummary { _stage = Stage.Collect, _previous = curTime, _wave = wave, _credits = Count(stats.Of(wave)), Visible = true };
    }

    /// <summary>`OnTick` (:1337).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether a respec was told of just now.</returns>
    internal bool Tick(HudState state)
    {
        if (state.RoundState is not (HudState.RoundStateBetweenRounds or HudState.RoundStateGameOver or HudState.RoundStateTeamWin) || state.Wave is not { Count: not 0 } wave)
        {
            Visible = false;
            return false;
        }

        if (_stage == Stage.Finished)
        {
            return false;
        }

        _running += state.CurTime - _previous;
        _previous = state.CurTime;
        bool respec = CheckCredits(wave.Stats, state.ConVars.GetBool("tf_mvm_respec_enabled"));

        switch (_stage)
        {
            case Stage.Collect:
                Collected = Part(_credits.Collected, CollectTime);
                After(CollectTime, Stage.Missed);
                break;
            case Stage.Missed:
                Missed = Part(_credits.Missed, MissedTime);
                After(MissedTime, Stage.RatingLabel);
                break;
            case Stage.RatingLabel:
                Rated = true;
                After(LabelTime, Stage.RatingScore);
                break;
            case Stage.RatingScore:
                Rating = Score(wave.Stats.Of(_wave));
                After(ScoreTime, Stage.Wait);
                break;
            default:
                After(WaitTime, Stage.Finished);
                Visible &= _stage != Stage.Finished;
                break;
        }

        return respec;
    }

    /// <summary>`CheckCredits` (:1466): the credits may change once shown.</summary>
    private bool CheckCredits(in SceneWaveStats stats, bool respecs)
    {
        (int Collected, int Missed, int Bonus) now = Count(stats.Of(_wave));

        if (_stage > Stage.Collect && _credits.Collected != now.Collected)
        {
            Collected = _credits.Collected = now.Collected;
        }

        if (_stage > Stage.Missed)
        {
            if (_credits.Missed != now.Missed)
            {
                Missed = _credits.Missed = now.Missed;
            }

            if (_credits.Bonus != now.Bonus)
            {
                Bonus = _credits.Bonus = now.Bonus;
            }

            BonusShown |= _credits.Bonus > 0;
        }

        bool told = respecs && stats.Respecs > 0 && Respecs is null;
        Respecs = respecs && stats.Respecs > 0 ? stats.Respecs : Respecs;

        if (_stage > Stage.RatingScore)
        {
            Rating = Score(stats.Of(_wave));
        }

        return told;
    }

    private static (int Collected, int Missed, int Bonus) Count(SceneWaveCredits credits)
    {
        int picked = Math.Min(credits.Acquired, credits.Dropped);
        return (picked, credits.Dropped - picked, credits.Bonus);
    }

    /// <summary>
    /// `RatingScoreUpdate` (:1427); with nothing dropped and nothing found it is an F. **A `float` against a `double`**: nine tenths and seven tenths
    /// round down as floats, so exactly 90 percent is a B and 70 a D.
    /// </summary>
    internal static string Score(SceneWaveCredits credits) => (double)((float)credits.Acquired / credits.Dropped) switch
    {
        >= 1.0 => "A+",
        >= 0.9 => "A",
        >= 0.8 => "B",
        >= 0.7 => "C",
        >= 0.6 => "D",
        _ => "F",
    };

    private readonly int Part(int whole, float time) => (int)(whole * Math.Min(_running / time, 1f));

    /// <summary>`CheckState` (:1458).</summary>
    private void After(float time, Stage next)
    {
        if (_running >= time)
        {
            _running = 0f;
            _stage = next;
        }
    }
}
