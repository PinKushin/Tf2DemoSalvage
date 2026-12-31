using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The viewer's HUD viewport built from the install: its panels, and every quad one frame of it draws.</summary>
/// <remarks>
/// Runs <see cref="VguiHud"/> itself — the production path — on a 1920 × 1080 surface, with a GDI that makes no fonts,
/// so text is absent and every fill and texture is present. Stock files by default; `custom` searches all of `tf/custom`,
/// so each file comes from whichever HUD sorts first. **Neither is what the viewer reads**: it reads
/// `Archives.WithHud(ChosenHud)` (`GameContent`), the saved HUD's folder and no other under `custom/` (B893).
/// </remarks>
public sealed class HudProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "hud";

    /// <inheritdoc/>
    public string Summary => "the HUD viewport from the install — its panels and one frame's quads (no text), stock unless asked: hud [playing] [custom]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        bool custom = arguments.Contains("custom");
        GameArchives all = ProbeInstall.Game(output).Archives;
        GameArchives archives = custom ? all : all.WithoutCustom();
        HudState state = arguments.Contains("playing") ? new HudState(true, true, 0, 60, true, 125, 185, 1f) : default;
        IReadOnlyList<HudGameEvent> events = [];
        IReadOnlyList<Tf2DemoSalvage.Core.Scene.SceneUserMessage> messages = [];
        ItemSchema? items = archives.Read("scripts/items/items_game.txt") is { } schema ? ItemSchema.Read(schema) : null;

        // `hud <demo> <tick>`: the state HudStates reads there — the production route — instead of a made-up one — and the
        // game events a seek to that tick replays, as the viewer's feed delivers them.
        if (arguments.Count >= 2 && arguments[0].EndsWith(".dem", StringComparison.OrdinalIgnoreCase))
        {
            AttributeHooks? hooks = items is null ? null : new AttributeHooks(items);
            // With the install's facts, as the viewer builds it: without them no vision flag is computed (B873 review 12, item 12).
            Tf2DemoSalvage.Core.Tests.PlayedDemo played = ProbeInstall.Play(File.ReadAllBytes(arguments[0]), output);
            int tick = int.Parse(arguments[1], CultureInfo.InvariantCulture);

            // The host played to the tick, as the viewer's HUD reads it (D283), and the events a seek to that tick's first
            // overlay hears from it, as the viewer's feed delivers them.
            bool reset;
            IReadOnlyList<Tf2DemoSalvage.Core.Scene.SceneGameEvent> crossed;
            using (IEnumerator<(Tf2DemoSalvage.Core.Scene.DemoHost Host, Tf2DemoSalvage.Core.Scene.HostFrame Frame)> walk =
                HostTicks.Frames(arguments[0], ProbeInstall.Game(output)).GetEnumerator())
            {
                Tf2DemoSalvage.Core.Scene.DemoHost? landed = HostTicks.WalkTo(walk, tick);
                state = HudStates.For(landed, new TfWeaponData(archives.Read), hooks);

                // `spectate <entity>`: SourceTV's in-eye camera on that player, as the viewer's first-person camera sets it.
                int spectate = arguments.ToList().IndexOf("spectate");

                if (spectate >= 0 && spectate + 1 < arguments.Count)
                {
                    state = state with
                    {
                        ObserverMode = Tf2DemoSalvage.Core.Scene.ObserverModes.InEye,
                        ObserverTarget = int.Parse(arguments[spectate + 1], CultureInfo.InvariantCulture),
                    };
                }

                state = HudStates.WithViewedCharge(state, landed);
                (reset, crossed, messages) = new HudEventFeed().Advance(played.IntervalPerTick, landed, tick);
            }

            // The flags production resolves with, by production's route (B873 review 10, item 9): each event's host stamp.
            events = HudEventFeed.ResolveFrame(crossed, Path.GetFileNameWithoutExtension(arguments[0]));
            output.WriteLine($"events replayed: {events.Count} (reset {reset}); chat messages replayed: {messages.Count}");
            output.WriteLine($"their vision flags, as ResolveFrame handed them: {string.Join(", ", events.GroupBy(fired => fired.LocalVisionFlags).OrderBy(group => group.Key).Select(group => $"{group.Key}: {group.Count()}"))}");
        }

        output.WriteLine($"state: {state}");
        VguiSurfaceHost host = new(archives.Read, archives.FullPathOnDisk, new NoFonts(), _ => (64, 64));
        VguiHud hud = new(host, new EntityModelSet());

        hud.Viewport.Scripts = new TfWeaponData(archives.Read);

        // The production path names items from the viewport's schema (`HudViewport.ItemName`, `DefinitionName`).
        hud.Viewport.Items = items;
        hud.Viewport.PaintKits = archives.Read(PaintKitDefinitions.FilePath) is { } kits ? PaintKitDefinitions.Read(kits) : null;

        // Two frames: a panel's scheme pass runs children first, so what a parent's `.res` sets reaches them on the next.
        host.BeginFrame(1920, 1080);
        hud.Frame(state, events, reset: true, messages);
        // More after those: a panel that loads its layout on its own tick is laid out at the frame after.
        for (int frame = 1; frame <= 5; frame++)
        {
            host.BeginFrame(1920, 1080);
            hud.Frame(state with { CurTime = state.CurTime + (0.1f * frame), RealTime = state.RealTime + (0.1f * frame) });
        }

        output.WriteLine($"animation sequences: {hud.Viewport.Animations.SequenceCount}, running: {hud.Viewport.Animations.ActiveAnimationCount}");
        output.WriteLine($"icons: {hud.Viewport.Icons?.Count ?? 0}; death notices: {hud.DeathNotice.Notices.Count}");
        output.WriteLine(
            $"round timer: {hud.MatchStatus.TimePanel.TimerIndex} '{hud.MatchStatus.TimePanel.TimeValue.Text}' shown {hud.MatchStatus.TimePanel.Visible} (match status shown {hud.MatchStatus.Visible})");
        output.WriteLine(
            $"teams: RED {state.TeamStanding(2)?.Score.ToString(CultureInfo.InvariantCulture) ?? "(none)"} " +
            $"BLU {state.TeamStanding(3)?.Score.ToString(CultureInfo.InvariantCulture) ?? "(none)"} " +
            $"(tournament {state.ConVars.GetBool("mp_tournament")}, stopwatch {state.ConVars.GetBool("mp_tournament_stopwatch")}, " +
            $"winlimit {state.ConVars.GetInt("mp_winlimit")})");
        output.WriteLine(
            $"round counter: shown {hud.MatchStatus.RoundCounter.Visible}, round dots blue/red visible " +
            $"{hud.MatchStatus.RoundCounter.BlueRoundIndicators.Count(indicator => indicator.Visible)}/{hud.MatchStatus.RoundCounter.RedRoundIndicators.Count(indicator => indicator.Visible)}, " +
            $"win lights blue/red visible {hud.MatchStatus.RoundCounter.BlueWinIndicators.Count(indicator => indicator.Visible)}/{hud.MatchStatus.RoundCounter.RedWinIndicators.Count(indicator => indicator.Visible)}");
        output.WriteLine($"chat history: '{hud.Chat.History.Text.Replace("\n", " | ", StringComparison.Ordinal)}' shown {hud.Chat.Visible}");
        output.WriteLine(
            $"koth timers: blue {hud.KothTimeStatus.BluePanel.TimerIndex} '{hud.KothTimeStatus.BluePanel.TimeValue.Text}', red {hud.KothTimeStatus.RedPanel.TimerIndex} '{hud.KothTimeStatus.RedPanel.TimeValue.Text}' shown {hud.KothTimeStatus.Visible}");
        output.WriteLine($"target id: {hud.SpectatorTargetId.TargetIndex} '{hud.SpectatorTargetId.TargetName}' / '{hud.SpectatorTargetId.TargetData}' shown {hud.SpectatorTargetId.Visible}");

        foreach (DeathNoticeItem notice in hud.DeathNotice.Notices)
        {
            output.WriteLine(
                $"  {notice.KillerName} [{notice.IconDeath?.ShortName ?? notice.Icon}{(notice.Crit ? " crit" : string.Empty)}] {notice.InfoText} {notice.VictimName}");
        }
        output.WriteLine("panels (name, class, x y wide tall, visible, bg):");
        Describe(output, hud.Viewport, 1);
        output.WriteLine($"quads: {host.List.Quads.Count}");

        foreach (VguiQuad quad in host.List.Quads)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {quad.X0} {quad.Y0} {quad.X1} {quad.Y1} rgb {quad.Red} {quad.Green} {quad.Blue} a {quad.AlphaTopLeft} {quad.Texture ?? "(fill)"}"));
        }
    }

    private static void Describe(TextWriter output, VguiPanel panel, int depth)
    {
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{new string(' ', depth * 2)}{panel.Name} {panel.ClassName} {panel.X} {panel.Y} {panel.Wide} {panel.Tall} {(panel.Visible ? "shown" : "hidden")} {panel.BgColor}"));

        foreach (VguiPanel child in panel.Children)
        {
            Describe(output, child, depth + 1);
        }
    }
}

/// <summary>A GDI with no fonts: every handle stays empty, so no text is drawn — the `hud` probe's, and B516's corpus test's.</summary>
public sealed class NoFonts : IVguiGdi
{
    /// <inheritdoc/>
    public bool AddFontResource(string path) => false;

    /// <inheritdoc/>
    public void RemoveFontResource(string path)
    {
        // It adds none.
    }

    /// <inheritdoc/>
    public bool FamilyExists(string family) => false;

    /// <inheritdoc/>
    public VguiGdiFont? CreateFont(string face, int tall, int weight, bool italic, bool underline, bool strikeout, int charset, int quality) => null;

    /// <inheritdoc/>
    public void CreateBitmap(VguiGdiFont font, int wide, int tall)
    {
        // No font is ever made, so there is nothing to draw into.
    }

    /// <inheritdoc/>
    public void DeleteFont(VguiGdiFont font)
    {
        // Nothing was made, so nothing is given back.
    }

    /// <inheritdoc/>
    public (int A, int B, int C)? GetCharAbcWidths(VguiGdiFont font, char character) => null;

    /// <inheritdoc/>
    public int? GetTextExtent(VguiGdiFont font, char character) => null;

    /// <inheritdoc/>
    public VguiGrayGlyph? GetGlyphOutlineGray8(VguiGdiFont font, int character) => null;

    /// <inheritdoc/>
    public byte[] DrawGlyph(VguiGdiFont font, char character, int penX, int clearWide, int clearTall) => [];
}
