using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`BuildingHudAlert_t` (tf_shareddefs.h:1415-1429), the worse the higher.</summary>
public enum BuildingAlert
{
    /// <summary>`BUILDING_HUD_ALERT_NONE`.</summary>
    None = 0,

    /// <summary>`BUILDING_HUD_ALERT_LOW_AMMO`.</summary>
    LowAmmo,

    /// <summary>`BUILDING_HUD_ALERT_LOW_HEALTH`.</summary>
    LowHealth,

    /// <summary>`BUILDING_HUD_ALERT_VERY_LOW_AMMO`.</summary>
    VeryLowAmmo,

    /// <summary>`BUILDING_HUD_ALERT_VERY_LOW_HEALTH`.</summary>
    VeryLowHealth,

    /// <summary>`BUILDING_HUD_ALERT_SAPPER`.</summary>
    Sapper,
}

/// <summary>`CHudBuildingStatusContainer` (tf_hud_building_status.cpp:1276-1597): the recorder's own buildings down the left side, and the warning they give, B1309.</summary>
/// <remarks>
/// The engine lays an item out anew at each `building_info_changed`, which every change of the building fires (c_baseobject.cpp:255); here each frame does, to
/// the same.
/// </remarks>
public abstract class TfHudBuildingStatusContainer : VguiPanel, IHudElement, IVguiTickSignal
{
    private BuildingAlert _alert;
    private float _nextBeep;
    private int _beeps;
    private bool _sought;

    /// <summary>`CHudBuildingStatusContainer( pElementName )`.</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="name">The element's name.</param>
    protected TfHudBuildingStatusContainer(HudViewport viewport, string name)
        : base(viewport, name) => viewport?.AddTickSignal(this);

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus | HudVisibility.HideBuildingStatus;

    /// <summary>`m_BuildingPanels`, in the order they stand.</summary>
    public IReadOnlyList<TfBuildingStatusItem> Items { get; protected init; } = [];

    /// <summary>`ShouldDraw` (:1162, :1201): his class', on a team, not in the freeze camera.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public virtual bool ShouldDraw(HudState state) =>
        state.HasLocalPlayer && state.PlayerClass == PlayerClass && state.ObserverMode != ObserverModes.FreezeCam && state.Team > SceneTeams.Spectator
        && HudVisibility.ShouldDraw(state, this);

    /// <summary>Whose it is.</summary>
    protected abstract int PlayerClass { get; }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;
    }

    /// <inheritdoc/>
    /// <remarks>`RepositionObjectPanels` (:1465): one under the other, 9 from the corner.</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();

        float x = (float)HudViewport.XRes(this, 9), y = (float)HudViewport.YRes(this, 9);

        foreach (TfBuildingStatusItem item in Items)
        {
            (item.X, item.Y) = ((int)x, (int)y);
            y += item.Tall;
        }
    }

    /// <summary>A seek: what warns there has warned already, but a sapper, whose warning never ends.</summary>
    public void SeekReset() => _sought = true;

    /// <summary>`OnTick` (:1570) and what `building_info_changed` does (:1423, :1536).</summary>
    public virtual void OnTick()
    {
        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        HudState state = viewport.State;
        BuildingAlert worst = BuildingAlert.None;

        foreach (TfBuildingStatusItem item in Items)
        {
            SceneBuilding? building = item.Of(state);
            item.Show(building, state, _sought);

            if (building is { } mine)
            {
                BuildingAlert alert = AlertOf(mine);

                // A mini's ammunition warns nobody (:1551).
                if (alert > worst && !(mine.MiniBuilding && alert is BuildingAlert.LowAmmo or BuildingAlert.VeryLowAmmo))
                {
                    worst = alert;
                }
            }
        }

        if (_sought || worst != _alert)
        {
            if (worst >= BuildingAlert.VeryLowAmmo)
            {
                _nextBeep = state.CurTime;
                _beeps = _sought && worst != BuildingAlert.Sapper ? 0 : state.ConVars.GetInt("tf_hud_num_building_alert_beeps");
            }

            _alert = worst;
            _sought = false;
        }

        if (_alert >= BuildingAlert.VeryLowAmmo && state.CurTime >= _nextBeep && _beeps > 0 && state.HasLocalPlayer)
        {
            viewport.SoundEmitter?.Invoke("Hud.Warning");

            // A sapper's goes on for as long as it is there.
            _nextBeep = state.CurTime + (_alert == BuildingAlert.Sapper ? 1f : 2f);
            _beeps -= _alert == BuildingAlert.Sapper ? 0 : 1;
        }
    }

    /// <summary>
    /// `GetBuildingAlertLevel` (c_baseobject.cpp:1054, c_obj_sentrygun.cpp:560). **The health is a whole number by a whole number** there, so any damage at all is
    /// "very low": 0 of what should be a share.
    /// </summary>
    /// <param name="building">The building.</param>
    /// <returns>How bad it is.</returns>
    public static BuildingAlert AlertOf(SceneBuilding building)
    {
        BuildingAlert health = BuildingAlert.None;

        if (building.Sapped)
        {
            health = BuildingAlert.Sapper;
        }
        else if (!building.Building && building.MaxHealth > 0 && building.Health / building.MaxHealth < 1)
        {
            health = BuildingAlert.VeryLowHealth;
        }

        BuildingAlert ammo = BuildingAlert.None;

        if (building is { ObjectType: SceneBuilding.Sentrygun, Carried: false, Building: false })
        {
            float shells = (building.SentryAmmoShells ?? 0) / (float)MaxShells(building);

            if (shells < 0.5f)
            {
                ammo = shells < 0.25f ? BuildingAlert.VeryLowAmmo : BuildingAlert.LowAmmo;
            }
        }

        return ammo > health ? ammo : health;
    }

    /// <summary>`m_iMaxAmmoShells`: 150 at the first level, 200 above (tf_shareddefs.h:1354-1356).</summary>
    internal static int MaxShells(SceneBuilding sentry) => sentry.UpgradeLevel is 2 or 3 ? 200 : 150;
}

/// <summary>`CHudBuildingStatusContainer_Engineer` (tf_hud_building_status.cpp:1181-1262).</summary>
public sealed class TfHudEngineerBuildings : TfHudBuildingStatusContainer
{
    private const int Engineer = 9;

    private readonly TfBuildingStatusItem _disposable;

    /// <summary>`CHudBuildingStatusContainer_Engineer( pElementName )`: the priorities put them in the order they are added in (scripts/objects.txt).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudEngineerBuildings(HudViewport viewport)
        : base(viewport, "BuildingStatus_Engineer")
    {
        _disposable = new TfSentryStatusItem(this, disposable: true);
        Items =
        [
            new TfSentryStatusItem(this, disposable: false), new TfDispenserStatusItem(this), new TfTeleporterStatusItem(this, exit: false),
            new TfTeleporterStatusItem(this, exit: true), _disposable,
        ];
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudBuildingStatusContainer_Engineer";

    /// <inheritdoc/>
    protected override int PlayerClass => Engineer;

    /// <inheritdoc/>
    public override bool ShouldDraw(HudState state) => !state.Rules.ActiveMinigame && !state.Rules.ShowMatchSummary && base.ShouldDraw(state);

    /// <inheritdoc/>
    /// <remarks>Its own (:1223): the second sentry's only where upgrades can give one and his do.</remarks>
    public override void OnTick()
    {
        base.OnTick();

        if (HudViewport.Of(this) is { } viewport)
        {
            HudState state = viewport.State;
            _disposable.Visible = state.Rules.UsesUpgrades && state.Player(state.LocalIndex) is { } player
                && viewport.PlayerAttribute?.Invoke(player, "engy_disposable_sentries", 0f) is > 0f;
        }
    }
}

/// <summary>`CHudBuildingStatusContainer_Spy` (tf_hud_building_status.cpp:1148-1177): what he saps.</summary>
public sealed class TfHudSpyBuildings : TfHudBuildingStatusContainer
{
    /// <summary>`CHudBuildingStatusContainer_Spy( pElementName )`.</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudSpyBuildings(HudViewport viewport)
        : base(viewport, "BuildingStatus_Spy") => Items = [new TfSapperStatusItem(this)];

    /// <inheritdoc/>
    public override string ClassName => "CHudBuildingStatusContainer_Spy";

    /// <inheritdoc/>
    protected override int PlayerClass => Disguise.SpyClass;
}

/// <summary>`CBuildingStatusItem` (tf_hud_building_status.cpp:108-473): one building, or the place it would have.</summary>
public abstract class TfBuildingStatusItem : VguiEditablePanel
{
    private readonly string _resFile;
    private readonly int _type, _mode;
    private readonly string _background;

    /// <summary>`CBuildingStatusItem( parent, szLayout, iObjectType, iObjectMode )`.</summary>
    /// <param name="parent">The container.</param>
    /// <param name="resFile">Its layout.</param>
    /// <param name="type">`m_iObjectType`.</param>
    /// <param name="mode">`m_iObjectMode`.</param>
    /// <param name="tall">Whether its background is the tall one.</param>
    protected TfBuildingStatusItem(VguiPanel parent, string resFile, int type, int mode, bool tall)
        : base(parent, "BuildingStatusItem")
    {
        (_resFile, _type, _mode) = (resFile, type, mode);
        _background = tall ? "obj_status_background_tall_" : "obj_status_background_";
    }

    /// <summary>`m_pBuiltPanel`.</summary>
    protected VguiPanel? Built => FindChildByName("BuiltPanel");

    /// <summary>`m_pRunningPanel`.</summary>
    protected VguiEditablePanel? Running => Built?.FindChildByName("RunningPanel") as VguiEditablePanel;

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:159) keeps its place over the `.res`'.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        (int x, int y) = (X, Y);
        LoadControlSettings(_resFile, context);
        (X, Y) = (x, y);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`GetObjectOfType` (c_tf_player.cpp): his own of this kind.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>It, or null.</returns>
    public SceneBuilding? Of(HudState state)
    {
        foreach (SceneBuilding building in state.Buildings ?? [])
        {
            if (building.BuilderEntityIndex == state.LocalIndex && building.ObjectType == _type && building.ObjectMode == _mode && !building.Placing)
            {
                return building;
            }
        }

        return null;
    }

    /// <summary>`PerformLayout` (:175) and `OnTick` (:319).</summary>
    /// <param name="building">The building, or null.</param>
    /// <param name="state">The game state.</param>
    /// <param name="atOnce">Whether its tray stands where it would end, as after a seek.</param>
    public virtual void Show(SceneBuilding? building, HudState state, bool atOnce)
    {
        SetVisible(this, "NotBuiltPanel", building is null);
        SetVisible(this, "BuiltPanel", building is not null);

        TfBuildingAlertTray? tray = Built?.FindChildByName("AlertTray") as TfBuildingAlertTray;

        if (building is not { } mine)
        {
            (FindChildByName("Background") as VguiIconPanel)?.SetIcon(_background + "disabled");
            tray?.Forget();
            ShowAlert(tray, BuildingAlert.None, atOnce);
            return;
        }

        (FindChildByName("Background") as VguiIconPanel)?.SetIcon(_background + (state.Team == SceneTeams.Red ? "red" : "blue"));
        SetVisible(Built, "BuildingPanel", mine.Building);
        SetVisible(Built, "RunningPanel", !mine.Building);

        for (int level = 1; level <= 3; level++)
        {
            SetVisible(Built, $"Icon_Upgrade_{level}", !mine.Building && !mine.MiniBuilding && mine.UpgradeLevel == level);
        }

        SetProgress(Built, "Health", mine.Health / (float)Math.Max(mine.MaxHealth, 1));

        if (mine.Building)
        {
            SetProgress(Built?.FindChildByName("BuildingPanel"), "BuildingProgress", mine.PercentageConstructed);
        }

        ShowAlert(tray, mine.DisposableBuilding ? BuildingAlert.None : TfHudBuildingStatusContainer.AlertOf(mine), atOnce);
    }

    /// <summary>The tray and its picture (:362-425), which waits until the tray is out; a disposable one has no tray, and so neither.</summary>
    private void ShowAlert(TfBuildingAlertTray? tray, BuildingAlert alert, bool atOnce)
    {
        bool ready = atOnce || tray?.Deployed >= 1f;
        SetVisible(Built, "WrenchIcon", ready && alert is not (BuildingAlert.None or BuildingAlert.Sapper));
        SetVisible(Built, "SapperIcon", ready && alert == BuildingAlert.Sapper);
        tray?.Show(alert, atOnce);
    }

    /// <summary>The metal toward the next level, up to the second (:729-737, :951-961).</summary>
    /// <param name="building">The building.</param>
    protected void ShowUpgrade(SceneBuilding building)
    {
        SetProgress(Running, "Upgrade", building.UpgradeMetal / (float)Math.Max(building.UpgradeMetalRequired, 1));
        SetVisible(Running, "Upgrade", building.UpgradeLevel < 3);
        SetVisible(Running, "UpgradeIcon", building.UpgradeLevel < 3);
    }

    /// <summary>Shows or hides a child.</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The child.</param>
    /// <param name="visible">Whether it shows.</param>
    protected static void SetVisible(VguiPanel? parent, string name, bool visible)
    {
        if (parent?.FindChildByName(name) is { } child)
        {
            child.Visible = visible;
        }
    }

    /// <summary>Sets a bar.</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The bar.</param>
    /// <param name="progress">How full.</param>
    /// <returns>The bar.</returns>
    protected static VguiProgressBar? SetProgress(VguiPanel? parent, string name, float progress)
    {
        VguiProgressBar? bar = parent?.FindChildByName(name) as VguiProgressBar;
        bar?.SetProgress(progress);
        return bar;
    }
}
