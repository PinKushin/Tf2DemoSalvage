using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFMedicCallerPanel` (tf_hud_mediccallers.cpp): the sign a recording Medic has for a teammate who calls for him and is not in his sight (B1342).</summary>
/// <remarks>
/// <code>
/// C_TFPlayer::CreateSaveMeEffect   the local player a living Medic → AddMedicCaller( this, 5.0, head + 18 up )     c_tf_player.cpp:8184-8193
/// OnTick           he is dead, five seconds are over, the Medic heals him or is dead, or an enemy Spy's disguise is off → deleted      :260-292
///                  (the client's list does it, ClientEntityList.MedicCallers, so that a seek lands on the signs playing would show)
///                  he burns, bleeds, how hurt he is                                                        :294-325
/// PaintBackground  off the screen → on a circle of YRES( 100 ) about its middle, with an arrow to his side            :352-378
///                  on it and behind something → over him, at alpha 92; in sight → nothing, his bubble does it             :379-395
/// </code>
/// *Interpolated*: after a jump the head's place and the distance are those of the landing, not of the call. *Not here*: Mann vs. Machine's
/// fallen (`CTFReviveMarker`, tf_revive.cpp:167).
/// </remarks>
public sealed class TfMedicCallerPanel : VguiEditablePanel, IVguiTickSignal
{
    /// <summary>"Particle effect is 18 units above the attachment".</summary>
    private const float OverHead = 18f;

    private const float EyeHeight = 68f;

    /// <summary>`m_vecOffset`, but for what is over the head.</summary>
    private Vector3? _offset;

    private int _arrow;

    /// <summary>`AddMedicCaller` (:488).</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="sign">Who calls, and until when.</param>
    public TfMedicCallerPanel(HudViewport viewport, MedicCaller sign)
        : base(viewport, "MedicCallerPanel")
    {
        ArgumentNullException.ThrowIfNull(viewport);

        Sign = sign;

        // `MEDICCALLER_WIDE` and `_TALL` (:23-24).
        (Wide, Tall) = ((int)(56f * viewport.Wide / 640f), (int)(48f * viewport.Tall / 480f));
        viewport.AddTickSignal(this);
    }

    /// <summary>What the client holds of it.</summary>
    public MedicCaller Sign { get; }

    private int Caller => Sign.Caller;

    /// <summary>Whether the sign is shown, he being out of sight: `!m_bOnscreen`.</summary>
    public bool Shown { get; private set; }

    /// <summary>`m_iDrawArrow`: -1 left, 1 right, 0 none.</summary>
    public int Arrow => _arrow;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/MedicCallerPanel.res", context);
    }

    /// <inheritdoc/>
    /// <remarks>:75-184: each picture smaller the farther he is, to a half at 2000 units, about the sign's middle.</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();

        HudState state = HudViewport.Of(this)?.State ?? default;
        float scale = 1f;

        if (state.PlaceOf?.Invoke(Caller) is { } his && state.PlaceOf(state.LocalIndex) is { } own)
        {
            scale = 1f - (0.5f * Math.Clamp((his.Origin - own.Origin).LengthSquared() / (2000f * 2000f), 0f, 1f));
        }

        PlayerConditions conditions = state.Player(Caller)?.Conditions ?? default;

        // One who is hurt and did not call has a picture of its own, and nothing of how he is (:79-105).
        bool called = !Sign.Auto;

        Lay("CallerAuto", Sign.Auto, scale);
        Lay("CallerBG", called, scale);
        Lay("CallerBurning", called && conditions.Has(PlayerConditions.Burning), scale);
        Lay("CallerBleeding", called && conditions.Has(PlayerConditions.Bleeding), scale);
        Lay("CallerHealth", called, scale);

        // The other callers' (:175-222), whatever a HUD's file says.
        foreach (string other in (string[])["CallerReviveEasy", "CallerReviveMedium", "CallerReviveHard"])
        {
            Lay(other, false, scale);
        }
    }

    private void Lay(string name, bool visible, float scale)
    {
        if (FindChildByName(name) is not { } picture)
        {
            return;
        }

        picture.Visible = visible;

        if (visible)
        {
            picture.SetSize((int)(picture.Wide * scale), (int)(picture.Tall * scale));
            (picture.X, picture.Y) = ((int)((Wide - picture.Wide) * 0.5f), (int)((Tall - picture.Tall) * 0.5f));
        }
    }

    /// <inheritdoc/>
    public void OnTick()
    {
        HudState state = HudViewport.Of(this)?.State ?? default;

        // "!m_hEntity || m_hEntity->IsDormant()" (:339): one not in the frame's players is nowhere to point at.
        if (state.Player(Caller) is not { } caller)
        {
            Shown = false;
            SetAlpha(0f);
            return;
        }

        if (!Sign.Auto)
        {
            FindChildByName("CallerBurning")?.Visible = caller.Conditions.Has(PlayerConditions.Burning);
            FindChildByName("CallerBleeding")?.Visible = caller.Conditions.Has(PlayerConditions.Bleeding);

            // "Tints caller panel based on health remaining" (:320).
            float health = (float)(caller.EntityHealth ?? 0) / Math.Max(caller.MaxHealth ?? 1, 1);
            FindChildByName("CallerHealth")?.SetAlpha(Math.Clamp((int)((255 * (1 - health)) + 75), 0, 255));
        }

        Place(state, caller);
    }

    /// <summary>`PaintBackground`'s placing (:335-404). Here before the paint, so that the frame that finds him elsewhere shows it.</summary>
    private void Place(HudState state, ScenePlayer caller)
    {
        Shown = false;

        if (state.PlaceOf?.Invoke(Caller) is not { } his || state.WorldToScreen is not { } matrix || state.View is not { } view
            || HudViewport.Of(this) is not { } viewport)
        {
            SetAlpha(0f);
            return;
        }

        // As he called: `GetAttachmentLocal`, whose axes are the world's, since a player's entity does not turn.
        _offset ??= state.HeadOf?.Invoke(Caller) is { } head ? head - his.Origin : null;
        Vector3 target = his.Origin + (_offset ?? new Vector3(0f, 0f, caller.ViewOffsetZ ?? EyeHeight)) + new Vector3(0f, 0f, OverHead);
        Vector3 eye = new(view.Origin.X, view.Origin.Y, view.Origin.Z);
        (bool onScreen, int x, int y) = HudSpace.GetVectorInHudSpace(matrix, (target.X, target.Y, target.Z), viewport.Wide, viewport.Tall);
        int half = Wide / 2;

        if (!onScreen || x < half || x > viewport.Wide - half)
        {
            (float sin, float cos) = MathF.SinCos(view.Angles.Yaw * (MathF.PI / 180f));
            Vector3 forward = new(cos, sin, 0f), right = new(sin, -cos, 0f);

            // `GetCallerPosition` (:228): round the circle by how far he is turned from ahead.
            float turned = MathF.Atan2(Vector3.Dot(target - eye, right), Vector3.Dot(target - eye, forward));
            float radius = 100f * viewport.Tall / 480f;

            x = (int)((viewport.Wide / 2) + (radius * MathF.Sin(turned)));
            y = (int)((viewport.Tall / 2) - (radius * MathF.Cos(turned)));
            _arrow = Vector3.Dot(right, his.Center - eye) > 0f ? 1 : -1;
            SetAlpha(255f);
        }
        else if (state.NothingOpaqueTo?.Invoke(target) != false)
        {
            SetAlpha(0f);
            return;
        }
        else
        {
            _arrow = 0;
            SetAlpha(92f);
        }

        (X, Y) = (x - half, y - (Tall / 2));
        Shown = true;
    }

    /// <inheritdoc/>
    /// <remarks>:404-466: the arrow, at the side he is on.</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (!Shown)
        {
            return;
        }

        base.Paint(surface, context);

        if (_arrow == 0 || HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        // `MEDICCALLER_ARROW_WIDE` and `_TALL` (:25-26).
        int wide = (int)(16f * viewport.Wide / 640f), tall = (int)(24f * viewport.Tall / 480f);
        int left = _arrow > 0 ? Wide - wide : 0, top = (int)((Tall - tall) * 0.5f);

        surface.DrawSetColor((255, 255, 255, 255));
        surface.DrawSetTexture("HUD/medic_arrow");
        surface.DrawTexturedSubRect(left, top, left + wide, top + tall, _arrow > 0 ? 0f : 1f, 0f, _arrow > 0 ? 1f : 0f, 1f);
    }
}

/// <summary>The signs that stand, one for each call the client has heard for its Medic.</summary>
/// <param name="viewport">The viewport they hang on.</param>
public sealed class TfMedicCallers(HudViewport viewport)
{
    private readonly List<TfMedicCallerPanel> _panels = [];

    /// <summary>The signs, in the order they came.</summary>
    public IReadOnlyList<TfMedicCallerPanel> Panels => _panels;

    /// <summary>Makes a sign for each the client holds, and takes off those it holds no more: at a seek too, so that one lands on the signs that stand there.</summary>
    /// <param name="signs">`ClientEntityList.MedicCallers`.</param>
    public void Update(IReadOnlyList<MedicCaller> signs)
    {
        ArgumentNullException.ThrowIfNull(signs);

        for (int at = _panels.Count - 1; at >= 0; at--)
        {
            if (!signs.Contains(_panels[at].Sign))
            {
                HudViewport.DeletePanel(_panels[at]);
                _panels.RemoveAt(at);
            }
        }

        foreach (MedicCaller sign in signs)
        {
            if (!_panels.Exists(panel => panel.Sign == sign))
            {
                TfMedicCallerPanel panel = new(viewport, sign);
                _panels.Add(panel);
                panel.OnTick();
            }
        }
    }
}
