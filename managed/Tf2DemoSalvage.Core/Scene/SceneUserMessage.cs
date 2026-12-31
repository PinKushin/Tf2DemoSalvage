using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A user message the HUD chat hooks, with its body as sent — `CBaseHudChat` reads it with its own `bf_read`.</summary>
/// <param name="Tick">The tick of the packet that carried it.</param>
/// <param name="Type">The user message id: <see cref="SayText"/>, <see cref="SayText2"/> or <see cref="TextMsg"/>.</param>
/// <param name="Body">The body's bytes.</param>
/// <remarks>The ids are the head of TF2's registration table, stable in every era (see `UserMessageNames`).</remarks>
public sealed record SceneUserMessage(int Tick, int Type, ReadOnlyMemory<byte> Body)
{
    /// <summary>`SayText`.</summary>
    public const int SayText = 3;

    /// <summary>`SayText2`.</summary>
    public const int SayText2 = 4;

    /// <summary>`TextMsg`.</summary>
    public const int TextMsg = 5;

    /// <summary>
    /// `PlayerPickupWeapon`, which the client turns into `localplayer_pickup_weapon` (clientmode_tf.cpp:2469). Its id moves
    /// between eras, so it is kept by the name the reader registered for the id.
    /// </summary>
    public const string PlayerPickupWeapon = "PlayerPickupWeapon";

    /// <summary>`RDTeamPointsChanged`, which the client turns into `rd_team_points_changed`: how many points, a team and a way, a short and two bytes (clientmode_tf.cpp:2373), B1332.</summary>
    public const string RobotPointsChanged = "RDTeamPointsChanged";

    /// <summary>`PlayerBonusPoints`, which the client turns into `player_bonuspoints`: the points, who earned them and over what, a byte each (clientmode_tf.cpp:2335), B1335.</summary>
    public const string PlayerBonusPoints = "PlayerBonusPoints";

    /// <summary>`VoiceSubtitle`: a player, a voice menu and its line, a byte each (`multiplay_gamerules.cpp:1780-1784`), B1307.</summary>
    public const string VoiceSubtitle = "VoiceSubtitle";

    /// <summary>`MVMAnnouncement`: a byte of what, and one of which wave (tf_hud_mann_vs_machine_status.cpp:67), B1235.</summary>
    public const string MvmAnnouncement = "MVMAnnouncement";

    /// <summary>`MVMVictory`: whether the server kicks everyone, and in how many seconds (:91).</summary>
    public const string MvmVictory = "MVMVictory";

    /// <summary>`MVMWaveFailed`, of no body (:57).</summary>
    public const string MvmWaveFailed = "MVMWaveFailed";

    /// <summary>`MVMServerKickTimeUpdate`: in how many seconds, anew (:105).</summary>
    public const string MvmServerKickTimeUpdate = "MVMServerKickTimeUpdate";

    /// <summary>`Damage`: how much the recorder lost and from where (tf_hud_damageindicator.cpp:281), B1309.</summary>
    public const string DamageName = "Damage";

    /// <summary>`HudArenaNotify`: a player and a `TF_ARENA_NOTIFICATION_*`, a byte each (tf_hud_arena_notification.cpp:272), B1309.</summary>
    public const string HudArenaNotify = "HudArenaNotify";

    /// <summary>`HudNotify`: a `HudNotification_t` and whether it shows in the small HUD too, a byte each (tf_gamerules.cpp:18661), B1309.</summary>
    public const string HudNotify = "HudNotify";

    /// <summary>`HudNotifyCustom`: a map's text, an icon's name and a team's number (tf_gamerules.cpp:18675), B1309.</summary>
    public const string HudNotifyCustom = "HudNotifyCustom";

    /// <summary>`ResetHUD`: each time the recorder is put into the world (player.cpp:5121, :6947), at which every element of his HUD is reset (hud_msg.cpp:24-45), B1309.</summary>
    public const string ResetHud = "ResetHUD";

    /// <summary>`HudMsg`: words a server or a map writes on the screen, with where, in what colors and for how long (util.cpp's `UTIL_HudMessage`), B1309.</summary>
    public const string HudMsg = "HudMsg";

    /// <summary>`HintText`: a line in a dark box below the middle (hud_hintdisplay.cpp:262), B1309.</summary>
    public const string HintText = "HintText";

    /// <summary>`KeyHintText`: how many texts, and each, keys and what they do (hud_hintdisplay.cpp:763), B1309.</summary>
    public const string KeyHintText = "KeyHintText";

    /// <summary>`ShowMenu`: which keys choose, for how many seconds, whether more is to come, and the text (menu.cpp:460), B1309.</summary>
    public const string ShowMenu = "ShowMenu";

    /// <summary>What a `Damage` says; null for any other.</summary>
    public SceneDamage? Damage { get; init; }

    /// <summary>A byte of the body, as `msg.ReadByte()` answers past the end of one too short.</summary>
    /// <param name="at">Which, from 0.</param>
    /// <returns>It, or 0.</returns>
    public int ByteAt(int at) => at < Body.Length ? Body.Span[at] : 0;

    /// <summary>The registered name, where the message is kept by name rather than by a stable id.</summary>
    public string? Name { get; init; }
}
