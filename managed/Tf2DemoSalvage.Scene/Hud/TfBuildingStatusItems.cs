using System;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CBuildingStatusItem_SentryGun` and its `_Disposable` (tf_hud_building_status.cpp:643-910).</summary>
/// <param name="parent">The container.</param>
/// <param name="disposable">Whether it is the second one that Mann vs. Machine's upgrades give.</param>
public sealed class TfSentryStatusItem(VguiPanel parent, bool disposable) : TfBuildingStatusItem(
    parent, disposable ? "resource/UI/hud_obj_sentrygun_disp.res" : "resource/UI/hud_obj_sentrygun.res",
    SceneBuilding.Sentrygun, disposable ? 1 : 0, tall: !disposable)
{
    /// <summary>`SENTRYGUN_MAX_ROCKETS` (tf_shareddefs.h:1357).</summary>
    private const float MaxRockets = 20f;

    private static readonly string[] LevelIcons = ["Icon_Sentry_1", "Icon_Sentry_2", "Icon_Sentry_3"];

    private (byte, byte, byte, byte) _low = (255, 0, 0, 255), _normal = (255, 255, 255, 255);

    /// <inheritdoc/>
    public override string ClassName => disposable ? "CBuildingStatusItem_SentryGun_Disposable" : "CBuildingStatusItem_SentryGun";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        _low = context.Scheme.GetColor("LowHealthRed", (255, 0, 0, 255));
        _normal = context.Scheme.GetColor("ProgressOffWhite", (255, 255, 255, 255));
    }

    /// <inheritdoc/>
    public override void Show(SceneBuilding? building, HudState state, bool atOnce)
    {
        base.Show(building, state, atOnce);

        if (building is not { } sentry || sentry.DisposableBuilding != disposable)
        {
            return;
        }

        Say(RunningPanel, "numkills", sentry.Kills);
        Say(RunningPanel, "numassists", sentry.Assists);
        ShowAmmo("Shells", (sentry.SentryAmmoShells ?? 0) / (float)TfHudBuildingStatusContainer.MaxShells(sentry));

        for (int level = 1; level <= 3; level++)
        {
            SetVisible(LevelIcons[level - 1], sentry.UpgradeLevel == level);
        }

        if (disposable)
        {
            return;
        }

        ShowAmmo("Rockets", (sentry.SentryAmmoRockets ?? 0) / MaxRockets);
        ShowUpgrade(sentry);
        SetVisible("RocketIcon", sentry.UpgradeLevel == 3);
        SetVisible("Rockets", sentry.UpgradeLevel == 3);
    }

    private void ShowAmmo(string bar, float share)
    {
        if (SetProgress(bar, share) is { } shown)
        {
            shown.FgColor = share < 0.25f ? _low : _normal;
        }
    }
}

/// <summary>`CBuildingStatusItem_Dispenser` (tf_hud_building_status.cpp:917-962).</summary>
/// <param name="parent">The container.</param>
public sealed class TfDispenserStatusItem(VguiPanel parent)
    : TfBuildingStatusItem(parent, "resource/UI/hud_obj_dispenser.res", SceneBuilding.Dispenser, 0, tall: false)
{
    /// <inheritdoc/>
    public override string ClassName => "CBuildingStatusItem_Dispenser";

    /// <inheritdoc/>
    public override void Show(SceneBuilding? building, HudState state, bool atOnce)
    {
        base.Show(building, state, atOnce);

        if (building is { } dispenser)
        {
            // `MINI_DISPENSER_MAX_METAL` and `DISPENSER_MAX_METAL_AMMO` (tf_shareddefs.h:1360-1361).
            SetProgress("Ammo", (dispenser.DispenserAmmoMetal ?? 0) / (dispenser.MiniBuilding ? 200f : 400f));
            ShowUpgrade(dispenser);
        }
    }
}

/// <summary>`CBuildingStatusItem_TeleporterEntrance` and `_TeleporterExit` (tf_hud_building_status.cpp:971-1087).</summary>
/// <param name="parent">The container.</param>
/// <param name="exit">Whether it is the exit.</param>
public sealed class TfTeleporterStatusItem(VguiPanel parent, bool exit) : TfBuildingStatusItem(
    parent, exit ? "resource/UI/hud_obj_tele_exit.res" : "resource/UI/hud_obj_tele_entrance.res",
    SceneBuilding.Teleporter, exit ? SceneBuilding.TeleporterExit : SceneBuilding.TeleporterEntrance, tall: false)
{
    /// <summary>`TELEPORTER_STATE_RECHARGING` (tf_shareddefs.h).</summary>
    private const int Recharging = 6;

    /// <inheritdoc/>
    public override string ClassName => exit ? "CBuildingStatusItem_TeleporterExit" : "CBuildingStatusItem_TeleporterEntrance";

    /// <inheritdoc/>
    public override void Show(SceneBuilding? building, HudState state, bool atOnce)
    {
        base.Show(building, state, atOnce);

        if (building is not { } teleporter)
        {
            return;
        }

        ShowUpgrade(teleporter);

        if (exit)
        {
            return;
        }

        bool charges = teleporter.TeleporterState == Recharging;
        SetVisible("ChargingPanel", charges);
        SetVisible("FullyChargedPanel", !charges);
        Say("FullyChargedPanel", "timesused", teleporter.TimesUsed);

        if (charges && teleporter.TeleporterRechargeDuration is { } duration and > 0f)
        {
            // `GetChargeTime` (c_obj_teleporter.cpp): what is left, never below 0.
            float left = Math.Max((teleporter.TeleporterRechargeTime ?? 0f) - state.CurTime, 0f);
            SetProgress("Recharge", 1f - (left / duration));
        }
    }
}

/// <summary>`CBuildingStatusItem_Sapper` (tf_hud_building_status.cpp:1093-1142): there while he has one on a building, with that building's health.</summary>
/// <param name="parent">The container.</param>
public sealed class TfSapperStatusItem(VguiPanel parent)
    : TfBuildingStatusItem(parent, "resource/UI/hud_obj_sapper.res", SceneBuilding.Sapper, 0, tall: false)
{
    // `m_iTargetType`.
    private int _targetType = -1;

    /// <inheritdoc/>
    public override string ClassName => "CBuildingStatusItem_Sapper";

    /// <inheritdoc/>
    public override void Show(SceneBuilding? building, HudState state, bool atOnce)
    {
        base.Show(building, state, atOnce);
        Visible = building is not null;

        if (building is not { } sapper)
        {
            return;
        }

        if (sapper.Parent is not { } on || state.Building(on) is not { } target)
        {
            SetProgress("TargetHealth", 0f);
            return;
        }

        SetProgress("TargetHealth", target.Health / (float)Math.Max(target.MaxHealth, 1));

        // **Only another kind of building changes the picture** (:1131), so a sentry sapped after a lesser one keeps that one's.
        if (atOnce || _targetType != target.ObjectType)
        {
            _targetType = target.ObjectType;
            (Part("TargetIcon") as VguiIconPanel)?.SetIcon(IconOf(target));
        }
    }

    /// <summary>`GetHudStatusIcon` (c_baseobject.cpp:1044, c_obj_sentrygun.cpp:536; scripts/objects.txt).</summary>
    private static string IconOf(SceneBuilding target) => (target.ObjectType, target.UpgradeLevel) switch
    {
        (SceneBuilding.Dispenser, _) => "obj_status_dispenser",
        (SceneBuilding.Teleporter, _) => "obj_status_tele_entrance",
        (_, 2) => "obj_status_sentrygun_2",
        (_, 3) => "obj_status_sentrygun_3",
        _ => "obj_status_sentrygun_1",
    };
}

/// <summary>`CBuildingHealthBar` (tf_hud_building_status.cpp:49-101): a bar of segments from the foot up, with an empty one behind it.</summary>
public sealed class TfBuildingHealthBar : VguiProgressBar
{
    private (byte, byte, byte, byte) _health, _low;

    /// <summary>`CBuildingHealthBar( parent, name )`, set up as `CBuildingStatusItem` does (:136-139).</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The name.</param>
    public TfBuildingHealthBar(VguiPanel? parent, string? name)
        : base(parent, name)
    {
        Direction = VguiProgressDirection.North;
        BarInset = 0;
    }

    /// <inheritdoc/>
    public override string ClassName => "CBuildingHealthBar";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        BgColor = context.Scheme.GetColor("BuildingHealthBar.BgColor", (0, 0, 0, 0));
        _health = context.Scheme.GetColor("BuildingHealthBar.Health", (255, 255, 255, 255));
        _low = context.Scheme.GetColor("BuildingHealthBar.LowHealth", (255, 0, 0, 255));
        Border = null;
        (SegmentGap, SegmentWide) = ((int)HudViewport.YRes(this, 1), (int)HudViewport.YRes(this, 3));
    }

    /// <inheritdoc/>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        FgColor = Progress < 0.5f ? _low : _health;
        base.Paint(surface, context);
    }

    /// <inheritdoc/>
    /// <remarks>`PaintBackground` (:73): itself, full, in its background's color.</remarks>
    public override void PaintBackground(IVguiSurface surface, VguiContext context)
    {
        (float progress, (byte, byte, byte, byte) color) = (Progress, FgColor);
        SetProgress(1f);
        FgColor = BgColor;
        base.Paint(surface, context);
        SetProgress(progress);
        FgColor = color;
    }
}

/// <summary>`CBuildingStatusAlertTray` (tf_hud_building_status.cpp:483-636): slides out from behind an item, and flashes red.</summary>
public sealed class TfBuildingAlertTray : VguiPanel
{
    /// <summary>`RunAnimationCommand( this, "deployed", …, 0.3 )`.</summary>
    private const float Slide = 0.3f;

    private HudTexture? _icon;
    private bool _out;
    private BuildingAlert _alert;

    /// <summary>`CBuildingStatusAlertTray( parent, panelName )`.</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The name.</param>
    public TfBuildingAlertTray(VguiPanel? parent, string? name)
        : base(parent, name) => DeclareAnimationVar("deployed", VguiPanelVarType.Real, "0.0");

    /// <inheritdoc/>
    public override string ClassName => "CBuildingStatusAlertTray";

    /// <summary>`GetPercentDeployed()`.</summary>
    public float Deployed => GetFloat("deployed");

    /// <inheritdoc/>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        _icon = HudViewport.Of(this)?.Icons?.GetIcon(block.Find("icon")?.Value ?? string.Empty);
        base.ApplySettings(block, context);
    }

    /// <summary>`SetAlertType( BUILDING_HUD_ALERT_NONE )`, as the building goes (:260): what is left of the slide does not flash.</summary>
    public void Forget() => _alert = BuildingAlert.None;

    /// <summary>`ShowTray`, `HideTray` and `SetAlertType` (:602-636). Going in, it flashes as it did (:365-373).</summary>
    /// <param name="alert">What it warns of; nothing hides it.</param>
    /// <param name="atOnce">Whether it stands where it would end, as after a seek.</param>
    public void Show(BuildingAlert alert, bool atOnce)
    {
        bool shows = alert != BuildingAlert.None;
        _alert = shows ? alert : _alert;

        if (atOnce || shows != _out)
        {
            SetAnimationValue("deployed", shows == atOnce ? 1f : 0f);
            HudViewport.Of(this)?.Animations.RunAnimationCommand(
                this, "deployed", (shows ? 1f : 0f, 0f, 0f, 0f), 0f, atOnce ? 0f : Slide, VguiAnimationController.Interpolator.Linear);
            _out = shows;
        }
    }

    /// <inheritdoc/>
    public override void PaintBackground(IVguiSurface surface, VguiContext context)
    {
        // Empty in the engine too (:598).
    }

    /// <inheritdoc/>
    /// <remarks>`Paint` (:511): the picture slides within a mask that stays (`$detail`, `$separatedetailuvs`).</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (_icon is not { } icon)
        {
            return;
        }

        (float s0, float t0, float s1, float t1) = icon.TexCoords(surface);
        float slid = (s1 - s0) * (1f - Deployed);
        float turns = _alert switch
        {
            BuildingAlert.VeryLowAmmo or BuildingAlert.VeryLowHealth => 0.5f,
            BuildingAlert.Sapper => 1.5f,
            _ => 0f,
        };
        byte rest = turns > 0f ? (byte)(int)(127f + (127f * MathF.Cos((HudViewport.Of(this)?.State.CurTime ?? 0f) * 2f * MathF.PI * turns))) : (byte)255;

        surface.DrawSetColor((255, rest, rest, 255));
        surface.DrawSetTexture(icon.TextureFile);
        surface.DrawTexturedQuadSeparateDetail(0f, 0f, Wide, Tall, s0 + slid, t0, s1 + slid, t1, (s0, t0, s1, t1));
    }
}
