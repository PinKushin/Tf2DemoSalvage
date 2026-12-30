using System;
using System.Globalization;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CTFTips` (game/client/tf/tf_tips.cpp), `g_TFTips`: the class tips a point-of-view recorder's spectator bar shows (B733).
/// </summary>
/// <param name="random">
/// vstdlib's global `RandomInt` stream. *Interpolated:* the engine draws from the client's one global stream, which every
/// other caller moves too, so which random tip TF2 showed cannot be recovered — only the rule that picks it.
/// </param>
/// <param name="hoursPlayed">
/// `CTFStatPanel::GetTotalHoursPlayed()` (tf_hud_statpanel.cpp:1014): the WATCHER's Steam stats, which a viewer has no way
/// to read. 0 is what the function sums with no stats loaded. *Interpolated:* a watcher with twenty hours or more sees
/// the abuse tip a tenth as often.
/// </param>
/// <remarks>
/// **One index for every class.** `m_iCurrentClassTip` is a single member, so a class change carries the walk over: after
/// a soldier's first tip, a scout gets his second. The arena walk uses it too.
/// *Interpolated, the third:* `g_TFTips` is a `CAutoGameSystem` that lives for the whole client process, so TF2's index
/// carries over from every earlier map, demo and class menu the watcher saw, and moves only while the spectator bar is
/// up. This one starts at 0 with the HUD that owns it, and also advances on the refresh this port adds after a seek back
/// — so a tip is the right walk from a fresh start, not the tip TF2 showed. *Not ported:* the Captain Canteen parts, which
/// nothing in TF2 shows (`bShowCaptainCanteen` is false, tf_hud_mann_vs_machine_loss.cpp:203).
/// </remarks>
public sealed class TfTips(UniformRandomStream random, float hoursPlayed = 0f)
{
    // `TF_FIRST_NORMAL_CLASS`, `TF_LAST_NORMAL_CLASS` (tf_shareddefs.h:198-199): **the last is the civilian**, ten, who has tips in Mann vs. Machine alone.
    private const int FirstClass = 1;
    private const int LastClass = 10;

    /// <summary>"The chance is very high for the first 20 hours of play since newbies get picked on a lot." (:103-110)</summary>
    private const float NewPlayerHours = 20f;

    private readonly int[] _tipCount = new int[LastClass + 1];
    private int _tipCountAll;
    private int _arenaTipCount;
    private int _currentClassTip;
    private bool _inited;

    /// <summary>`GetNextClassTip( iClass )` (:143).</summary>
    /// <param name="playerClass">`m_Shared.GetDesiredPlayerClassIndex()`; outside 1–10 a random tip of any class.</param>
    /// <param name="arena">`TFGameRules()->IsInArenaMode()`.</param>
    /// <param name="localize">`g_pVGuiLocalize->Find`, the `#` stripped.</param>
    /// <param name="lookupBinding">`engine->Key_LookupBinding`, or null for none bound.</param>
    /// <returns>The tip, its keys bound; empty where the strings have none.</returns>
    public string NextClassTip(int playerClass, bool arena, Func<string, string?>? localize, Func<string, string?>? lookupBinding)
    {
        // "OK to call this function with TF_CLASS_UNDEFINED or TF_CLASS_RANDOM, just return a random tip for any class".
        if (playerClass is < FirstClass or > LastClass)
        {
            return RandomTip(localize, lookupBinding);
        }

        Init(localize);

        if (arena)
        {
            return ArenaTip(localize, lookupBinding);
        }

        int count = _tipCount[playerClass];

        if (count == 0)
        {
            return string.Empty;
        }

        // "wrap the tip index to the valid range for this class".
        if (_currentClassTip >= count)
        {
            _currentClassTip %= count;
        }

        string tip = Tip(playerClass, _currentClassTip + 1, localize, lookupBinding);

        _currentClassTip++;
        return tip;
    }

    /// <summary>`GetRandomMvMTip` (:244): a class drawn, the next one if it was the last tip's, and one of its tips.</summary>
    /// <param name="random">The stream it draws from.</param>
    /// <param name="previous">`iPrevMvMClass`: the last tip's class, or -1.</param>
    /// <param name="localize">`g_pVGuiLocalize->Find`, the `#` stripped.</param>
    /// <param name="lookupBinding">`engine->Key_LookupBinding`, or null for none bound.</param>
    /// <returns>The class, and the tip with its keys bound.</returns>
    /// <remarks>**TF2's own, kept**: the class after the ninth is none (`% TF_LAST_NORMAL_CLASS`), which has no tip and no picture. The tenth's are for everyone.</remarks>
    internal static (int Class, string Tip) MvmTip(
        UniformRandomStream random, int previous, Func<string, string?>? localize, Func<string, string?>? lookupBinding)
    {
        int playerClass = random.RandomInt(FirstClass, LastClass);
        playerClass = playerClass == previous ? (playerClass + 1) % LastClass : playerClass;
        int count = localize?.Invoke(string.Create(CultureInfo.InvariantCulture, $"Tip_MvM_{playerClass}_Count")) is { } said ? CStdlib.Atoi(said) : 1;
        int tip = random.RandomInt(1, count);

        return (playerClass, Bound(localize?.Invoke(string.Create(CultureInfo.InvariantCulture, $"Tip_MvM_{playerClass}_{tip}")), localize, lookupBinding));
    }

    /// <summary>`Init` (:31), once: each class's `Tip_%d_Count` and `Tip_arena_Count`, read as `_wtoi`.</summary>
    private void Init(Func<string, string?>? localize)
    {
        if (_inited)
        {
            return;
        }

        _tipCountAll = 0;
        bool resolved = false;

        for (int playerClass = FirstClass; playerClass <= LastClass; playerClass++)
        {
            string? count = localize?.Invoke(CountTokens[playerClass]);

            resolved |= count is not null;
            _tipCount[playerClass] = count is null ? 0 : CStdlib.Atoi(count);
            _tipCountAll += _tipCount[playerClass];
        }

        _arenaTipCount = localize?.Invoke("Tip_arena_Count") is { } arena ? CStdlib.Atoi(arena) : 0;

        // The engine's `Init` runs once the localisation is loaded. The viewer's lookup exists before its strings do, so
        // the counts are latched only once a `Tip_%d_Count` resolves; until then each call counts again.
        _inited = resolved;
    }

    /// <summary>`Tip_%d_Count` by class, 1 to 10.</summary>
    private static readonly string[] CountTokens =
    [
        string.Empty, "Tip_1_Count", "Tip_2_Count", "Tip_3_Count", "Tip_4_Count", "Tip_5_Count", "Tip_6_Count", "Tip_7_Count",
        "Tip_8_Count", "Tip_9_Count", "Tip_10_Count",
    ];

    /// <summary>`GetRandomTip` (:99): the abuse tip by chance (:112), else one tip drawn over every class's (:119).</summary>
    private string RandomTip(Func<string, string?>? localize, Func<string, string?>? lookupBinding)
    {
        Init(localize);

        int abuseHintChance = hoursPlayed < NewPlayerHours ? 33 : 3;

        if (random.RandomInt(1, 100) <= abuseHintChance)
        {
            // `iClassUsed = RandomInt( ... )` (:114): drawn and thrown away by this caller, but it moves the stream.
            _ = random.RandomInt(FirstClass, LastClass);
            return Bound(localize?.Invoke("Tip_Abuse_Report"), localize, lookupBinding);
        }

        // With no tips at all this is `RandomInt( 0, -1 )`, which answers 0 without a draw (its span is 0), and the walk
        // below then finds no class: an empty tip.
        int tip = random.RandomInt(0, _tipCountAll - 1);

        // "walk through each class until we find the class this tip lands in".
        for (int playerClass = FirstClass; playerClass <= LastClass; playerClass++)
        {
            if (tip < _tipCount[playerClass])
            {
                return Tip(playerClass, tip + 1, localize, lookupBinding);
            }

            tip -= _tipCount[playerClass];
        }

        return string.Empty;
    }

    /// <summary>`GetArenaTip` (:176): the arena walk, on the same index (:185-197).</summary>
    private string ArenaTip(Func<string, string?>? localize, Func<string, string?>? lookupBinding)
    {
        if (_arenaTipCount == 0)
        {
            return string.Empty;
        }

        if (_currentClassTip >= _arenaTipCount)
        {
            _currentClassTip %= _arenaTipCount;
        }

        string tip = Bound(
            localize?.Invoke(string.Create(CultureInfo.InvariantCulture, $"Tip_arena_{_currentClassTip + 1}")), localize, lookupBinding);

        _currentClassTip++;
        return tip;
    }

    /// <summary>`GetTip( iClass, iTip )` (:206).</summary>
    private static string Tip(int playerClass, int tip, Func<string, string?>? localize, Func<string, string?>? lookupBinding) =>
        Bound(localize?.Invoke(string.Create(CultureInfo.InvariantCulture, $"Tip_{playerClass}_{tip}")), localize, lookupBinding);

    /// <summary>
    /// `UTIL_ReplaceKeyBindings` (cdll_util.cpp:868), which writes `outbuf[0] = 0` first (:872) and returns there for a null
    /// or empty input (:874-875) — so an unfound token is an empty string.
    /// </summary>
    private static string Bound(string? format, Func<string, string?>? localize, Func<string, string?>? lookupBinding) =>
        string.IsNullOrEmpty(format) ? string.Empty : TfKeyBindings.Replace(format, lookupBinding, localize);
}
