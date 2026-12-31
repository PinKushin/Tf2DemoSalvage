using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CHudNotificationPanel` (tf_hud_notification_panel.cpp): what the server tells the recorder in the middle of his screen, as that the enemy has his team's
/// intelligence, that he may not teleport with theirs, or a map's own words, B1309.
/// </summary>
/// <remarks>
/// *Not here*: the client's own hint on inspecting a weapon (c_tf_player.cpp:11525), which is to the watcher about a key of his. *Differs*: how a ghost and a
/// kart are steered, TF2 shows three times to one watcher and no more (`m_mapShowCounts`), and here each time, so a demo plays alike each time.
/// </remarks>
public sealed class TfHudNotificationPanel : VguiEditablePanel, IHudElement
{
    private const string Folder = "resource/UI/notifications/", Base = Folder + "base_notification.res";

    /// <summary>`GetNotificationByType` (:335-560) in the order of `HudNotification_t` (tf_shareddefs.h:1731), which "ADD NEW ITEMS HERE" keeps for old demos: its file, whether by team, and for how long, 0 for as long as set.</summary>
    private static readonly (string File, bool ByTeam, float Seconds)[] Kinds =
    [
        ("your_flag_taken", true, 0f), ("your_flag_dropped", true, 0f), ("your_flag_returned", true, 0f), ("your_flag_captured", true, 0f),
        ("enemy_flag_taken", true, 0f), ("enemy_flag_dropped", true, 0f), ("enemy_flag_returned", true, 0f), ("enemy_flag_captured", true, 0f),
        ("touching_enemy_ctf_cap", true, 0f), ("no_invuln_with_flag", true, 0f), ("no_tele_with_flag", true, 0f), ("special", false, 0f),
        ("golden_wrench", false, 0f), ("rd_robot_attacked", true, 0f), ("how_to_control_ghost", false, 10f), ("how_to_control_kart", false, 10f),
        ("passtime_howto", false, 10f), ("passtime_no_tele", false, 0f), ("passtime_no_carry", false, 0f), ("passtime_no_invuln", false, 0f),
        ("passtime_no_disguise", false, 0f), ("passtime_no_cloak", false, 0f), ("passtime_no_oob", false, 0f), ("passtime_no_holster", false, 0f),
        ("passtime_no_taunt", false, 0f), ("competitive_gc_down", false, 20f), ("truce_start", false, 10f), ("truce_end", false, 10f),
        ("how_to_control_ghost_no_respawn", false, 10f),
    ];

    private readonly VguiLabel _text;
    private readonly VguiIconPanel _icon;
    private readonly VguiImagePanel _background;

    /// <summary>`m_flFadeTime`.</summary>
    private float _until;

    /// <summary>`CHudNotificationPanel( pElementName )` (:42).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudNotificationPanel(HudViewport viewport)
        : base(viewport, "NotificationPanel")
    {
        _text = new VguiLabel(this, "Notification_Label");
        _icon = new VguiIconPanel(this, "Notification_Icon");
        _background = new VguiImagePanel(this, "Notification_Background");
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudNotificationPanel";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "mid", "commentary"];

    /// <summary>`ShouldDraw` (:307).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _until >= state.CurTime && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings(Base, context);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`LevelInit` (tf_hud_notification_panel.h:52).</summary>
    public void Reset() => _until = 0f;

    /// <summary>A seek (D270): the last notice before where it lands, for what is left of its time.</summary>
    /// <param name="notice">It and when it was heard, or null for none.</param>
    /// <param name="state">The game state where the seek lands.</param>
    public void Restore((SceneUserMessage Message, float At)? notice, HudState state)
    {
        Reset();

        if (notice is { } told && told.At <= state.CurTime)
        {
            HandleUserMessage(told.Message, state with { CurTime = told.At });
        }
    }

    /// <summary>`MsgFunc_HudNotify` (:96) and `MsgFunc_HudNotifyCustom` (:140). With `cl_hud_minmode` neither shows, but for one the server insists on.</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);

        bool custom = message.Name == SceneUserMessage.HudNotifyCustom;

        if (HudViewport.Of(this)?.Context is not { } context || (state.ConVars.GetBool("cl_hud_minmode") && (custom || message.ByteAt(1) == 0)))
        {
            return;
        }

        float seconds = state.ConVars.GetFloat("tf_hud_notification_duration");

        if (custom)
        {
            LoadControlSettings(Base, context);

            int at = 0;
            string text = ReadString(message.Body.Span, ref at), icon = ReadString(message.Body.Span, ref at);
            _icon.SetIcon(icon);
            _text.SetText(text, context.Localize);
            _background.SetImage(message.ByteAt(at) switch
            {
                SceneTeams.Red => "../hud/score_panel_red_bg",
                SceneTeams.Blu => "../hud/score_panel_blue_bg",
                _ => "../hud/notification_black",
            });
        }
        else
        {
            InvalidateLayout(layoutNow: true, reloadScheme: true, context);

            if (message.ByteAt(0) < Kinds.Length)
            {
                (string file, bool byTeam, float own) = Kinds[message.ByteAt(0)];
                string team = state.Team == SceneTeams.Blu ? "_blue" : "_red";
                LoadControlSettings($"{Folder}notify_{file}{(byTeam ? team : string.Empty)}.res", context);
                seconds = own > 0f ? own : seconds;
            }
        }

        _until = state.CurTime + seconds;
        InvalidateLayout();
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:259): background, icon and text in the middle, as wide as the text wants.</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();

        _text.Wide = _text.GetContentSize().Wide;

        float text = _text.Wide, icon = _icon.Wide, spacer = (float)HudViewport.XRes(this, 5);

        // "total hackery".
        float end = (float)(HudViewport.XRes(this, 8) + (HudViewport.XRes(this, 3) * (text / 184)));
        float total = end + icon + spacer + text + end, left = (Wide - total) * 0.5f;

        (_background.X, _background.Y, _background.Wide) = ((int)left, 0, (int)total);
        _icon.X = (int)(left + end);
        _text.X = (int)(left + end + icon + spacer);

        HudViewport? viewport = HudViewport.Of(this);
        string shown = TfKeyBindings.Replace(_text.Text, viewport?.State.KeyLookupBinding, viewport?.Context?.Localize);

        if (shown != _text.Text)
        {
            _text.SetText(shown, null);
        }
    }

    private static string ReadString(ReadOnlySpan<byte> body, ref int at)
    {
        ReadOnlySpan<byte> rest = body[Math.Min(at, body.Length)..];
        int length = rest.IndexOf((byte)0) is >= 0 and int end ? end : rest.Length;
        at += length + 1;

        // `szText[256]` (:149).
        return Encoding.UTF8.GetString(rest[..Math.Min(length, 255)]);
    }
}
