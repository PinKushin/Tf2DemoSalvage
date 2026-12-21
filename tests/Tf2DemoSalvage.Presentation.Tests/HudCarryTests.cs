using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The HUD state no reach bounds, carried on the host (<see cref="HudCarry"/>; D270, above Valve; D283 group G).</summary>
public sealed class HudCarryTests
{
    /// <summary>
    /// **A host landed by a seek carries the spectator tip's changes that one played there carries**: a point-of-view recorder
    /// who asked for class 4 has the spectator GUI opened at tick 110, so the tip changes there and each ten seconds on
    /// (`UpdateKeyLabels`, tf_spectatorgui.cpp:466-490), three times by 1500. The server turns `mp_tournament` on at 900, and
    /// a watcher with `cl_use_tournament_specgui` 1 then has the tournament layout, whose tip never updates: two changes.
    /// </summary>
    [Test]
    public void TipChanges_AHostLandedByASeek_AreTheOnesPlayingThereMade()
    {
        using DemoPlayback played = Playback();
        using DemoPlayback sought = Playback();

        for (int tick = 1; tick <= 1500; tick++)
        {
            played.AdvanceTo(tick, jumped: false).ShouldBeTrue();
        }

        // Somewhere else first, so the landing replaces a host that heard more.
        sought.AdvanceTo(1690, jumped: true).ShouldBeTrue();
        sought.AdvanceTo(1500, jumped: true).ShouldBeTrue();

        (HudCarry playthrough, HudCarry landed) = (Carry(played), Carry(sought));
        IReadOnlyList<HudStep> changes = playthrough.TipChanges(tournamentGui: false);

        changes.Select(static step => step.DesiredClass).ShouldBe([4, 4, 4]);
        (changes[1].CurTime - changes[0].CurTime).ShouldBe(10f, 0.016f);
        (changes[2].CurTime - changes[1].CurTime).ShouldBe(10f, 0.016f);
        playthrough.TipChanges(tournamentGui: true).ShouldBe(changes.Take(2));

        landed.TipChanges(tournamentGui: false).ShouldBe(changes);
        landed.TipChanges(tournamentGui: true).ShouldBe(changes.Take(2));
    }

    /// <summary>
    /// **The carry's light step reads what the HUD's whole state reads** (D293): every input but the observer target, which the
    /// tip does not read, equal at a tick with the GUI up and at one before it opened.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="shown">Whether the GUI is up there.</param>
    [TestCase(105, false)]
    [TestCase(500, true)]
    public void Step_OfAHost_IsTheHudStatesOwn(int tick, bool shown)
    {
        using DemoPlayback playback = Playback();

        playback.AdvanceTo(tick, jumped: true).ShouldBeTrue();

        HudStep whole = HudStep.Of(HudStates.For(playback.Host));

        (whole.Shown, whole.DesiredClass).ShouldBe((shown, 4), "the control");
        HudStates.Step(playback.Host, null).ShouldBe(whole with { ObserverTarget = 0 });
    }

    private static HudCarry Carry(DemoPlayback playback) => playback.Host.Hud.ShouldBeOfType<HudCarry>();

    /// <summary>
    /// A point-of-view demo whose recorder, who asked for class 4, enters at tick 100 — a host reads a whole file at once until
    /// a snapshot connects it — with a packet every tick, these among them.
    /// </summary>
    /// <param name="packets">The packets.</param>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] PovDemo(params DemoCommand[] packets) =>
        SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                .. DemoCommandReader.Read(SyntheticPlayer.DemoWithItemEffectMeterFields(sourceTv: false).AsMemory(DemoHeader.SizeBytes))
                    .Where(static command => command.Type != DemoCommandType.Stop).Concat(packets).OrderBy(static command => command.Tick),
            ]));

    /// <summary>The demo on a playback made as the viewer makes it, its walk run to the end so no jump waits on it.</summary>
    private static DemoPlayback Playback()
    {
        byte[] menu = [.. "specgui\0"u8, 1, 0];
        DemoPlayback playback = new(
            SyntheticDemo.Synced(PovDemo(
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 110, new UserMessage(12, "VGUIMenu", menu.Length * 8, Body: menu)),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 900, new SetConVarMessage([new KeyValuePair<string, string>("mp_tournament", "1")])),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1700))),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            static _ => new ClientEntityList(static _ => false),
            0.5d,
            hud: static () => new HudCarry());

        while (playback.WalkFrame())
        {
            // One frame of the walk a call.
        }

        return playback;
    }
}
