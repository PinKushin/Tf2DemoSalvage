using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// **The HUD's state that no reach bounds, carried on the host** (D270, above Valve; D283 group G): what playing from the
/// demo's first tick leaves in a HUD element and nothing within the HUD's reach rebuilds. The host steps it after every frame
/// that ran a tick and copies it with itself, so a host landed by a seek holds what one played there holds, and the HUD's
/// reset frame reads it back.
/// </summary>
/// <remarks>
/// It replaces the per-demo replays that read the timeline at the reset frame (D295). It keeps nothing that depends on the
/// watcher's settings: a setting is applied as the reset frame reads the carry, so one changed mid-demo is right.
/// </remarks>
public sealed class HudCarry : IHostHud
{
    /// <summary>The duck level-up's game event.</summary>
    private const string DuckLevelUp = "duck_xp_level_up";

    private const string TournamentGui = "cl_use_tournament_specgui";

    private readonly List<HudStep> _tips = [];
    private readonly List<HudStep> _tournamentTips = [];
    private TfTipClock _tipClock;
    private TfTipClock _tournamentTipClock;

    /// <summary>The last event heard, by the command that read it (<see cref="SceneGameEvent.Read"/>).</summary>
    private int _heard = int.MinValue;

    /// <summary>
    /// The duck level-ups <see cref="MakesABanner"/> passes so far: each draws the streak notice's own stream once
    /// (`#Msg_DuckLevelup1-3`), so their count is where that stream stands.
    /// </summary>
    public int DuckBanners { get; private set; }

    /// <summary>Each update that changed a point-of-view recorder's spectator tip so far, oldest first; none on SourceTV.</summary>
    /// <param name="tournamentGui">The watcher's `cl_use_tournament_specgui`, which decides whether the tip updates in a tournament.</param>
    /// <returns>The changes.</returns>
    public IReadOnlyList<HudStep> TipChanges(bool tournamentGui) => tournamentGui ? _tournamentTips : _tips;

    /// <summary>
    /// `AddStreakMsg`'s minimum for a duck level-up (tf_hud_deathnotice.cpp:1187-1195); `StreakUpdated` refuses none. The
    /// watcher's `cl_hud_killstreak_display_time` is the reader's to apply.
    /// </summary>
    /// <param name="fired">A game event.</param>
    /// <returns>Whether it is a duck level-up that makes a banner.</returns>
    internal static bool MakesABanner(SceneGameEvent fired) =>
        fired.Name == DuckLevelUp
        && fired.GetInt("level") >= TfStreakNotice.MinStreakForType(TfStreakType.DuckLevelUp, fired.World?.Rules.MannVsMachine ?? false);

    /// <inheritdoc/>
    public void HearFrame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        IReadOnlyList<SceneGameEvent> events = host.HudHeard.Events;

        // Newest first: what earlier frames heard is still held for the HUD's reach.
        for (int at = events.Count - 1; at >= 0 && events[at].Read > _heard; at--)
        {
            if (MakesABanner(events[at]))
            {
                DuckBanners++;
            }
        }

        if (events.Count > 0)
        {
            _heard = events[^1].Read;
        }

        // SourceTV's tip is the one string `#Tip_HLTV`.
        if (!host.IsHltv)
        {
            StepTip(HudStates.Step(host, static name => name == TournamentGui ? "0" : null), ref _tipClock, _tips);
            StepTip(HudStates.Step(host, static name => name == TournamentGui ? "1" : null), ref _tournamentTipClock, _tournamentTips);
        }
    }

    private static void StepTip(HudStep step, ref TfTipClock clock, List<HudStep> changes)
    {
        if (step.Updates && clock.Changes(step))
        {
            changes.Add(step);
        }
    }
}
