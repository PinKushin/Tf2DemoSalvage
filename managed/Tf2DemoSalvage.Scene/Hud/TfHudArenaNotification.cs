using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CHudArenaNotification` (tf_hud_arena_notification.cpp): that arena waits for another player, that the recorder may have to sit the next round out, or that
/// he does, B1309.
/// </summary>
/// <remarks>*Not here*: it goes while `CHudTeamSwitch` shows (:178), which is not built.</remarks>
public sealed class TfHudArenaNotification : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`TF_ARENA_NOTIFICATION_CAREFUL`, `_SITOUT` and `_NOPLAYERS` (tf_shareddefs.h).</summary>
    private const int Careful = 0, SitOut = 1, NoPlayers = 2;

    /// <summary>`m_flHideAt` while it waits for players.</summary>
    private const float WhileWaiting = 9999f;

    /// <summary>"arena_target_id": the names over players, which it hides.</summary>
    private const string TargetIds = "arena_target_id";

    private bool _up;
    private float _hideAt;

    /// <summary>`CHudArenaNotification( pElementName )` (:66).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudArenaNotification(HudViewport viewport)
        : base(viewport, "HudArenaNotification")
    {
        Visible = false;
        viewport?.AddTickSignal(this, 100);
    }

    /// <summary>The event that sounds the siren.</summary>
    public const string RoundStarts = "arena_round_start";

    /// <inheritdoc/>
    public override string ClassName => "CHudArenaNotification";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:234): whether it is up, and nothing else.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _up;

    /// <inheritdoc/>
    /// <remarks>:242-255: what it said is gone with the new labels, and so is it.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudArenaNotification.res", context);
        base.ApplySchemeSettings(context);
        Show(false);
    }

    /// <summary>`LevelInit` (:225), and a seek.</summary>
    public void Reset()
    {
        _hideAt = 0f;
        Show(false);
    }

    /// <summary>`USER_MESSAGE( HudArenaNotify )` (:272) and the event it fires (:100): whom it is of, and what.</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (state.HasLocalPlayer && message.ByteAt(0) == state.LocalIndex)
        {
            Say(message.ByteAt(1));
            _hideAt = state.CurTime + state.ConVars.GetFloat("tf_arena_preround_time");
            Show(true);
        }
    }

    /// <summary>`arena_round_start` (:142): the siren, from the player himself.</summary>
    /// <param name="state">The game state.</param>
    public void StartRound(HudState state)
    {
        if (state.HasLocalPlayer || state.IsHltv)
        {
            HudViewport.Of(this)?.SoundEmitter?.Invoke("Ambient.Siren");
        }
    }

    /// <summary>`OnTick` (:158).</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        HudState state = viewport.State;
        bool arena = state.Rules.GameType == SceneGameRules.GameTypeArena, waits = state.RoundState == HudState.RoundStatePregame;

        if (!_up)
        {
            if (arena && waits)
            {
                Say(NoPlayers);
                _hideAt = WhileWaiting;
                Show(true);
            }

            return;
        }

        // That number and no other: on a server up for longer than so many seconds what it told a player stands past it.
        if (_hideAt is WhileWaiting && state.HasLocalPlayer && state.Team > SceneTeams.Spectator && (state.ConVars.GetBool("tf_arena_use_queue") || !waits))
        {
            _hideAt = 0.1f;
        }

        if ((_hideAt > 0f && _hideAt < state.CurTime) || state.RoundState == HudState.RoundStateStalemate || !arena)
        {
            Reset();
        }
    }

    /// <summary>`SetVisible` (:205).</summary>
    private void Show(bool up)
    {
        _up = up;
        Visible = up;
        HudViewport.Of(this)?.HideRenderGroup(TargetIds, up);
    }

    /// <summary>`SetupSwitchPanel` (:260).</summary>
    private void Say(int notification)
    {
        if (FindChildByName("BalanceLabel") is not VguiLabel label || HudViewport.Of(this)?.Context?.Localize is not { } find)
        {
            return;
        }

        SetDialogVariable("notificationtip", find("TF_Arena_ProTip") ?? string.Empty);

        string? token = notification switch
        {
            Careful => "TF_Arena_Careful",
            SitOut => "TF_Arena_SitOut",
            NoPlayers => "TF_Arena_Welcome",
            _ => null,
        };

        if (token is not null)
        {
            label.SetText(find(token) ?? string.Empty, null);
        }

        // After the text, as there: a variable set builds again what a label's `.res` had as a token.
        if (notification == NoPlayers)
        {
            SetDialogVariable("notificationtip", find("TF_Arena_NoPlayers") ?? string.Empty);
        }
    }
}
