using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CAccountPanel` as `CHudAccountPanel` (tf_hud_account.cpp:179-297): numbers that rise and fade, from the panel or from a place in the world, B1309.</summary>
/// <remarks>**Not here:** a background texture for each number (`bg_texture`), which none of TF2's own files asks for on these panels.</remarks>
public abstract class TfAccountPanel : VguiEditablePanel, IHudElement
{
    /// <summary>`NUM_ACCOUNT_DELTA_ITEMS`: with more than these the oldest go sooner.</summary>
    private const int Crowd = 10;

    private readonly string _resFile;
    private bool _flipsNegative;

    /// <summary>`CHudAccountPanel( pElementName )`.</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="name">The element's name, by which `hudlayout.res` places it.</param>
    /// <param name="resFile">`GetResFileName()`.</param>
    protected TfAccountPanel(VguiPanel viewport, string name, string resFile)
        : base(viewport, name)
    {
        _resFile = resFile;
        SetDialogVariable("metal", 0);

        DeclareAnimationVar("delta_item_start_y", VguiPanelVarType.ProportionalFloat, "100");
        DeclareAnimationVar("delta_item_end_y", VguiPanelVarType.ProportionalFloat, "0");
        DeclareAnimationVar("delta_item_x", VguiPanelVarType.ProportionalFloat, "0");
        DeclareAnimationVar("delta_item_end_x", VguiPanelVarType.ProportionalFloat, "0");
        DeclareAnimationVar("PositiveColor", VguiPanelVarType.Color, "0 255 0 255");
        DeclareAnimationVar("NegativeColor", VguiPanelVarType.Color, "255 0 0 255");
        DeclareAnimationVar("EventColor", VguiPanelVarType.Color, "255 0 255 255");
        DeclareAnimationVar("delta_lifetime", VguiPanelVarType.Real, "2.0");
        DeclareAnimationVar("delta_item_font", VguiPanelVarType.Font, "Default");
        DeclareAnimationVar("delta_item_font_big", VguiPanelVarType.Font, "Default");
    }

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus | HudVisibility.HideMetal;

    /// <summary>`m_AccountDeltaItems`, oldest first.</summary>
    internal List<AccountDelta> Items { get; } = [];

    /// <summary>Forgets the numbers of before a seek (D270).</summary>
    public virtual void SeekReset() => Items.Clear();

    /// <summary>
    /// `ShouldDraw` (:389, :825): while there is a number, to a living player who is no ghost, outside a minigame and the match's summary. **Dying takes them
    /// all at once.**
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public virtual bool ShouldDraw(HudState state)
    {
        if (!state.HasLocalPlayer || !state.Alive)
        {
            Items.Clear();
        }

        return Items.Count > 0 && !HiddenByMode(state) && HudVisibility.ShouldDraw(state, this);
    }

    /// <summary>A ghost, a minigame or the match's summary (:400-407).</summary>
    /// <remarks>**`CDamageAccountPanel::ShouldDraw` (:825) asks none of the three.**</remarks>
    protected virtual bool HiddenByMode(HudState state) =>
        state.Conditions.Has(PlayerConditions.HalloweenGhostMode) || state.Rules.ActiveMinigame || state.Rules.ShowMatchSummary;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings(_resFile, context);
        base.ApplySchemeSettings(context);
    }

    /// <inheritdoc/>
    /// <remarks>`ApplySettings` (:984): a file with no `delta_item_end_x` ends where it starts, and `negative_flip_dir` counts by being there.</remarks>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        base.ApplySettings(block, context);

        if (block.Find("delta_item_end_x") is null)
        {
            SetAnimationValue("delta_item_end_x", GetFloat("delta_item_x"));
        }

        _flipsNegative = block.Find("negative_flip_dir") is not null;
    }

    /// <summary>`OnAccountValueChanged` (:1008): a number for a change, to a living player.</summary>
    /// <param name="amount">The change.</param>
    /// <param name="color">`GetColor` of its kind.</param>
    /// <param name="fired">The event that told of it.</param>
    /// <returns>The number, which the caller may place; null for none.</returns>
    internal AccountDelta? Add(int amount, (byte Red, byte Green, byte Blue, byte Alpha) color, HudGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        SetDialogVariable("metal", amount);

        if (amount == 0 || Local(fired) is null)
        {
            return null;
        }

        AccountDelta added = new()
        {
            Amount = amount,
            Color = color,
            DieTime = fired.CurTime + GetFloat("delta_lifetime"),
            X = (int)GetFloat("delta_item_x"),
            EndX = (int)GetFloat("delta_item_end_x"),
            Start = (int)GetFloat("delta_item_start_y"),
            End = (int)GetFloat("delta_item_end_y"),
        };
        Items.Add(added);
        return added;
    }

    /// <summary>`GetColor` of `ACCOUNT_DELTA_HEALING` (:1047-1050).</summary>
    protected (byte Red, byte Green, byte Blue, byte Alpha) HealingColor(int amount) => GetColor(amount < 0 ? "NegativeColor" : "PositiveColor");

    /// <summary>`C_TFPlayer::GetLocalTFPlayer()` as the event's listeners have him, alive; null for none.</summary>
    internal static ScenePlayer? Local(HudGameEvent fired) =>
        fired.LocalPlayerIndex > 0 && fired.Player(fired.LocalPlayerIndex) is { IsAlive: true } local ? local : null;

    /// <inheritdoc/>
    /// <remarks>
    /// `Paint` (:1070-1184), newest first. **It is here that they go**: one whose time is up, and one folded into the next of its source. A number that takes
    /// another in is not drawn that frame but looked at once more, with what stood before it.
    /// </remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        base.Paint(surface, context);

        HudState state = HudViewport.Of(this)?.State ?? default;
        float lifetime = GetFloat("delta_lifetime");

        for (int at = Items.Count - 1; at >= 0; at--)
        {
            AccountDelta item = Items[at];

            // "Reduce lifetime when count grows too high".
            float sooner = Items.Count > Crowd ? TfHudRobotDestruction.RemapValClamped(Items.Count, 10f, 15f, 0.5f, 1.5f) : 0f;

            if (item.DieTime - sooner <= state.CurTime)
            {
                Items.RemoveAt(at);
                continue;
            }

            if (item is { BatchWindow: > 0f, Source: not -1 } && at > 0 && Items[at - 1] is { } before && before.Source == item.Source &&
                item.DieTime - before.DieTime <= item.BatchWindow)
            {
                item.Amount += before.Amount;
                Items.RemoveAt(at - 1);
                continue;
            }

            float lived = (lifetime - (item.DieTime - state.CurTime)) / lifetime;
            int sign = _flipsNegative && item.Amount < 0 ? -1 : 1;
            float x = item.X + (lived * ((item.EndX - item.X) * sign));
            float y = item.Start + (lived * ((item.End - item.Start) * sign));

            if (item.InWorld)
            {
                if (state.WorldToScreen is not { } matrix ||
                    HudSpace.GetVectorInHudSpace(matrix, (item.X, item.Y, y), context?.ScreenWide ?? 0, context?.ScreenTall ?? 0) is not (true, int screenX, int screenY))
                {
                    continue;
                }

                (x, y) = (screenX, screenY);
            }

            if (GetFont(item.Large ? "delta_item_font_big" : "delta_item_font") is { } font)
            {
                surface.DrawSetTextFont(font);
            }

            surface.DrawSetTextPos((int)x, (int)y);
            surface.DrawSetTextColor((item.Color.Red, item.Color.Green, item.Color.Blue, Fade(lived)));
            surface.DrawPrintText(string.Create(CultureInfo.InvariantCulture, $"{(item.Amount > 0 ? "+" : string.Empty)}{item.Amount}"), VguiFontDrawType.NonAdditive);
        }
    }

    /// <summary>
    /// Whole for half its life, then to nothing (:1087). **The engine's is a number below 0 put in a byte**, which comes to the same but one less, and to 0 at the
    /// very moment past the half.
    /// </summary>
    private static byte Fade(float lived) => lived > 0.5 ? unchecked((byte)(int)(255.0f * ((0.5f - lived) / 0.5f))) : (byte)255;
}

/// <summary>`account_delta_t` (:37). Its places are whole numbers, in the world too.</summary>
internal sealed class AccountDelta
{
    /// <summary>`m_iAmount`.</summary>
    public int Amount { get; set; }

    /// <summary>`m_color`.</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) Color { get; init; }

    /// <summary>`m_flDieTime`.</summary>
    public float DieTime { get; init; }

    /// <summary>`m_nX`.</summary>
    public int X { get; set; }

    /// <summary>`m_nXEnd`.</summary>
    public int EndX { get; set; }

    /// <summary>`m_nY`, in the world.</summary>
    public int Y { get; private set; }

    /// <summary>`m_nHStart`.</summary>
    public int Start { get; set; }

    /// <summary>`m_nHEnd`.</summary>
    public int End { get; set; }

    /// <summary>`m_bWorldSpace`.</summary>
    public bool InWorld { get; private set; }

    /// <summary>`m_bLargeFont`.</summary>
    public bool Large { get; set; }

    /// <summary>`m_nSourceID`.</summary>
    public int Source { get; set; } = -1;

    /// <summary>`m_flBatchWindow`.</summary>
    public float BatchWindow { get; set; }

    /// <summary>Has it rise in the world over what it is of (:630-640).</summary>
    /// <param name="over">`GetAbsOrigin()` of that.</param>
    /// <param name="height">How high over it.</param>
    /// <param name="near">Whether the height grows from 1 to 16 with the distance, over 200 units.</param>
    /// <param name="from">The local player's place.</param>
    /// <param name="rise">How far it rises.</param>
    public void PutInWorld(Vector3 over, float height, bool near, Vector3 from, int rise)
    {
        float up = near ? (int)TfHudRobotDestruction.RemapValClamped(Vector3.DistanceSquared(over, from), 0f, 200f * 200f, 1f, 16f) : 0f;
        (X, EndX, Y) = ((int)over.X, (int)over.X, (int)over.Y);
        Start = (int)(over.Z + (height + up));
        End = Start + rise;
        InWorld = true;
    }
}
