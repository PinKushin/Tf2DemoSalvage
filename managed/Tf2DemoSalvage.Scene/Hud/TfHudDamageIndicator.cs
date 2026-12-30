using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudDamageIndicator` (tf_hud_damageindicator.cpp): a red mark around the middle of the screen toward whoever hurts the recorder, B1309.</summary>
/// <remarks>**The server tells only the hurt player** (`Damage`, server/tf/tf_player.cpp:9524), so a SourceTV demo has none.</remarks>
public sealed class TfHudDamageIndicator : VguiPanel, IHudElement
{
    private const string Texture = "VGUI/damageindicator";

    // `m_vecDamages`, oldest first.
    private readonly List<(float Scale, float Start, float End, Vector3 Toward)> _damages = [];

    /// <summary>`CHudDamageIndicator( pElementName )`.</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudDamageIndicator(VguiPanel viewport)
        : base(viewport, "HudDamageIndicator")
    {
        DeclareAnimationVar("MinimumWidth", VguiPanelVarType.ProportionalFloat, "10");
        DeclareAnimationVar("MaximumWidth", VguiPanelVarType.ProportionalFloat, "100");
        DeclareAnimationVar("MinimumHeight", VguiPanelVarType.ProportionalFloat, "20");
        DeclareAnimationVar("MaximumHeight", VguiPanelVarType.ProportionalFloat, "100");
        DeclareAnimationVar("StartRadius", VguiPanelVarType.ProportionalFloat, "140");
        DeclareAnimationVar("EndRadius", VguiPanelVarType.ProportionalFloat, "120");
        DeclareAnimationVar("MaximumDamage", VguiPanelVarType.Real, "100");
        DeclareAnimationVar("MinimumTime", VguiPanelVarType.Real, "1");
        DeclareAnimationVar("MaximumTime", VguiPanelVarType.Real, "2");
        DeclareAnimationVar("TravelTime", VguiPanelVarType.Real, ".1");
        DeclareAnimationVar("FadeOutPercentage", VguiPanelVarType.Real, "0.7");
        DeclareAnimationVar("Noise", VguiPanelVarType.Real, "0.1");
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudDamageIndicator";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideHealth;

    /// <summary>`ShouldDraw` (:135).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _damages.Count > 0 && HudVisibility.ShouldDraw(state, this);

    /// <summary>`Reset` (:113).</summary>
    public void Reset() => _damages.Clear();

    /// <inheritdoc/>
    /// <remarks>
    /// `ApplySchemeSettings` (:319): no background, and the screen from its own height down. **It draws where the screen says, whatever its place** (a mesh
    /// of its own, :184), so here it is the whole screen, though a custom HUD puts it lower.
    /// </remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;
        (X, Y, Wide, Tall) = (0, 0, context.ScreenWide, context.ScreenTall);
    }

    /// <summary>`MsgFunc_Damage` (:281).</summary>
    /// <remarks>Its noise is the client's own stream, which no demo has: one of its own by the tick, so a seek shows the same.</remarks>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Damage is not { From: { } from } damage)
        {
            return;
        }

        float most = GetFloat("MaximumDamage"), noise = GetFloat("Noise");
        float scale = damage.Amount > most ? (int)most : damage.Amount;
        Vector3 eye = state.View is { } view ? new Vector3(view.Origin.X, view.Origin.Y, view.Origin.Z) : default;
        Vector3 toward = Normalized(from == default ? default : from - eye);
        UniformRandomStream random = new();

        random.SetSeed(message.Tick);
        toward = Normalized(toward + new Vector3(random.RandomFloat(-noise, noise), random.RandomFloat(-noise, noise), random.RandomFloat(-noise, noise)));
        _damages.Add((scale, damage.CurTime, damage.CurTime + Remap(scale, 0f, most, GetFloat("MinimumTime"), GetFloat("MaximumTime")), toward));
    }

    /// <inheritdoc/>
    /// <remarks>`Paint` (:236-276), newest first, where one whose time is up goes.</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        HudState state = HudViewport.Of(this)?.State ?? default;
        float most = GetFloat("MaximumDamage"), travel = GetFloat("TravelTime"), fades = GetFloat("FadeOutPercentage");

        surface.DrawSetTexture(Texture);

        for (int at = _damages.Count - 1; at >= 0; at--)
        {
            (float scale, float start, float end, Vector3 toward) = _damages[at];

            if (end - state.CurTime <= 0f)
            {
                _damages.RemoveAt(at);
                continue;
            }

            float damage = Math.Clamp(scale, 0f, most);
            int wide = (int)(Remap(damage, 0f, most, GetFloat("MinimumWidth"), GetFloat("MaximumWidth")) * 0.5);
            int tall = (int)(Remap(damage, 0f, most, GetFloat("MinimumHeight"), GetFloat("MaximumHeight")) * 0.5);
            float since = state.CurTime - start;
            float radius = Remap(Math.Min(since, travel), 0f, travel, GetFloat("StartRadius"), GetFloat("EndRadius"));
            float lived = since / (end - start);
            float alpha = lived <= fades ? 1f : 1f - Remap(lived, fades, 1f, 0f, 1f);

            surface.DrawSetColor((255, 255, 255, (byte)(int)(alpha * 255f)));
            surface.DrawTexturedPolygon(Mark(toward, state.View?.Angles.Yaw ?? 0f, radius, wide, tall, context.ScreenWide, context.ScreenTall));
        }
    }

    /// <summary>`GetDamagePosition` (:150) and `DrawDamageIndicator` (:182): the picture turned about its middle, on a circle around the screen's.</summary>
    /// <param name="toward">Where the damage came from, from the eye.</param>
    /// <param name="yaw">The view's yaw; its pitch does not count.</param>
    /// <param name="radius">The circle's radius.</param>
    /// <param name="halfWide">Half the mark's width.</param>
    /// <param name="halfTall">Half its height.</param>
    /// <param name="screenWide">The screen's width.</param>
    /// <param name="screenTall">The screen's height.</param>
    /// <returns>The four corners.</returns>
    internal static VguiVertex[] Mark(Vector3 toward, float yaw, float radius, int halfWide, int halfTall, int screenWide, int screenTall)
    {
        (float forwardX, float forwardY, _) = AngleVectors.Forward(0f, yaw);

        // `CrossProduct( up, forward, right )` is to the left; `side` with its sign comes out the same.
        float front = (toward.X * forwardX) + (toward.Y * forwardY), side = (toward.Y * forwardX) - (toward.X * forwardY);
        float turned = -(MathF.Atan2(radius * -side, radius * -front) + MathF.PI);
        (float sine, float cosine) = MathF.SinCos(turned);
        float x = (int)((screenWide / 2) + (radius * sine)), y = (int)((screenTall / 2) - (radius * cosine));

        return
        [
            Corner(-1f, -1f, 0f, 0f), Corner(1f, -1f, 1f, 0f), Corner(1f, 1f, 1f, 1f), Corner(-1f, 1f, 0f, 1f),
        ];

        VguiVertex Corner(float across, float down, float s, float t) =>
            new(x + (across * halfWide * cosine) - (down * halfTall * sine), y + (across * halfWide * sine) + (down * halfTall * cosine), s, t);
    }

    private static Vector3 Normalized(Vector3 of) => of.Length() is > 0f and float length ? of / length : default;

    /// <summary>`RemapVal`.</summary>
    private static float Remap(float value, float from, float to, float low, float high) => low + ((high - low) * (value - from) / (to - from));
}
