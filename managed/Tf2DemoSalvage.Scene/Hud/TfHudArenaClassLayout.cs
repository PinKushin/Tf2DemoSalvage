using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudArenaClassLayout` (tf_hud_arena_class_layout.cpp): before a round of arena, what classes the recorder's team has, himself first, B1309.</summary>
/// <remarks>*Not here*: its key, F4, by which a player asks for another class.</remarks>
public sealed class TfHudArenaClassLayout : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`GR_STATE_PREROUND`.</summary>
    private const int Preround = 3;

    /// <summary>`MAX_CLASS_IMAGES` (tf_hud_arena_class_layout.h:20).</summary>
    private const int MostImages = 12;

    /// <summary>`g_sImagesBlue` and `g_sImagesRed` (:29-55), by class, without the team's end.</summary>
    private static readonly string[] Portraits = ["", "scout", "sniper", "soldier", "demo", "medic", "heavy", "pyro", "spy", "engineer", ""];

    private readonly TfImagePanel _background, _ownGround;
    private readonly TfImagePanel[] _images;

    /// <summary>`CHudArenaClassLayout( pElementName )` (:76).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudArenaClassLayout(HudViewport viewport)
        : base(viewport, "HudArenaClassLayout")
    {
        _background = new TfImagePanel(this, "background");
        _ownGround = new TfImagePanel(this, "localPlayerBG");
        _images = [.. Enumerable.Range(0, MostImages).Select(at => new TfImagePanel(this, string.Create(CultureInfo.InvariantCulture, $"classImage{at}")))];
        Visible = false;
        viewport?.AddTickSignal(this, 100);
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudArenaClassLayout";

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "mid"];

    /// <inheritdoc/>
    public int RenderGroupPriority => 40;

    /// <summary>`ShouldDraw` (:270): to a living player of a team of more than one, or of any where the server deals out the classes.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) =>
        HudVisibility.ShouldDraw(state, this) && state.RoundState == Preround && state.Rules.GameType == SceneGameRules.GameTypeArena &&
        state.HasLocalPlayer && state.Team > SceneTeams.Spectator && state.Alive && state.PlayerClass != 0 &&
        (state.ConVars.GetBool("tf_arena_force_class") || state.TeamStanding(state.Team)?.Players.Count > 1);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudArenaClassLayout.res", context);
        base.ApplySchemeSettings(context);
    }

    /// <inheritdoc/>
    /// <remarks>`SetVisible` (:306), whose `show_class_layout` moves the names over players out of its way (tf_hud_target_id.cpp:189).</remarks>
    public override bool Visible
    {
        get => base.Visible;
        set
        {
            if (value == base.Visible)
            {
                return;
            }

            base.Visible = value;

            foreach (TfTargetId names in (HudViewport.Of(this)?.Children ?? []).OfType<TfTargetId>())
            {
                names.ShowClassLayout(value);
            }
        }
    }

    /// <summary>`OnTick` (:321).</summary>
    public void OnTick()
    {
        Visible = HudViewport.Of(this) is { } viewport && ShouldDraw(viewport.State);

        if (Visible)
        {
            InvalidateLayout();
        }
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:130).</remarks>
    protected override void PerformLayout()
    {
        HudState state = HudViewport.Of(this)?.State ?? default;

        if (state.ScoreboardPlayers is not { } resource || state.Team <= SceneTeams.Spectator || ClassOf(resource, state.LocalIndex) == 0)
        {
            return;
        }

        List<int> team = [.. resource.Where(slot => slot.Team == state.Team && slot.PlayerClass is > 0).Take(MostImages).Select(static slot => slot.EntityIndex)];
        int used = 0;

        if (team.Count > 0)
        {
            // `XRES` is a double (cdll_util.h:53): the whole sum is cut, not its parts.
            double margin = HudViewport.XRes(this, 10);
            int wide = _images[0].Wide, total = (int)((team.Count * wide) + (2 * margin)), x = (int)((Wide - total) * 0.5);

            _background.X = x;
            _background.Wide = total;
            x = (int)(x + margin);

            _ownGround.Visible = team.Count > 1;
            _ownGround.X = x;

            // He first, then the rest as they stand in the server's list.
            foreach (int player in team.Where(player => player != state.LocalIndex).Prepend(state.LocalIndex).Take(MostImages))
            {
                TfImagePanel image = _images[used++];
                (image.Visible, image.X, image.Y) = (true, x, _images[0].Y);
                image.SetImage($"class_sel_sm_{Portraits[Math.Clamp(ClassOf(resource, player), 0, Portraits.Length - 1)]}_{(state.Team == SceneTeams.Blu ? "blu" : "red")}");
                x += wide;
            }
        }

        foreach (TfImagePanel unused in _images.Skip(used))
        {
            unused.Visible = false;
        }

        bool changes = state.ConVars.GetBool("tf_arena_force_class") && state.ArenaClassChanges < state.ConVars.GetInt("tf_arena_change_limit");

        foreach (string label in (ReadOnlySpan<string>)["changeLabel", "changeLabelShadow"])
        {
            if (FindChildByName(label) is { } child)
            {
                child.Visible = changes;
            }
        }

        base.PerformLayout();
    }

    /// <summary>`g_TF_PR->GetPlayerClass( iIndex )`.</summary>
    private static int ClassOf(IReadOnlyList<SceneScoreboardPlayer> resource, int player) =>
        resource.FirstOrDefault(slot => slot.EntityIndex == player).PlayerClass ?? 0;
}
