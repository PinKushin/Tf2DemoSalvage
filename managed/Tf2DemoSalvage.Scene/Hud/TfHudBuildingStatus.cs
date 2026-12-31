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

        // Of another class he has none of these, so there is nothing to lay out and nothing to warn of.
        if (!state.HasLocalPlayer || state.PlayerClass != PlayerClass)
        {
            (_alert, _sought) = (BuildingAlert.None, false);
            return;
        }

        BuildingAlert worst = BuildingAlert.None;

        for (int at = 0; at < Items.Count; at++)
        {
            TfBuildingStatusItem item = Items[at];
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

        if (_alert >= BuildingAlert.VeryLowAmmo && state.CurTime >= _nextBeep && _beeps > 0)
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

        if (HudViewport.Of(this) is { } viewport && ShouldDraw(viewport.State))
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
    private readonly (string None, string Red, string Blue) _grounds;
    private readonly Dictionary<string, VguiPanel?> _parts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _said = new(StringComparer.Ordinal);

    /// <summary>`m_pRunningPanel`'s name.</summary>
    protected const string RunningPanel = "RunningPanel";

    private static readonly string[] UpgradeIcons = ["Icon_Upgrade_1", "Icon_Upgrade_2", "Icon_Upgrade_3"];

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
        _grounds = tall
            ? ("obj_status_background_tall_disabled", "obj_status_background_tall_red", "obj_status_background_tall_blue")
            : ("obj_status_background_disabled", "obj_status_background_red", "obj_status_background_blue");
    }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:159) keeps its place over the `.res`'.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        (int x, int y) = (X, Y);
        LoadControlSettings(_resFile, context);
        (X, Y) = (x, y);
        _parts.Clear();
        _said.Clear();
        base.ApplySchemeSettings(context);
    }

    /// <summary>
    /// `GetObjectOfType` (c_tf_player.cpp:7674): the first of this kind in `m_aObjects`, one he carries among them. **Where a demo sends no such list** it is
    /// the first he built, less a blueprint that is not placed yet.
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <returns>It, or null.</returns>
    public SceneBuilding? Of(HudState state) => OfKind(state, _type, _mode);

    /// <inheritdoc cref="Of"/>
    /// <param name="state">The game state.</param>
    /// <param name="type">`GetType()`.</param>
    /// <param name="mode">`GetObjectMode()`.</param>
    internal static SceneBuilding? OfKind(HudState state, int type, int mode)
    {
        if (state.OwnObjects is { } own)
        {
            // By index, here and below: an interface's enumerator is made anew each frame.
            for (int at = 0; at < own.Count; at++)
            {
                if (state.Building(own[at]) is { } his && his.ObjectType == type && his.ObjectMode == mode)
                {
                    return his;
                }
            }

            return null;
        }

        IReadOnlyList<SceneBuilding> all = state.Buildings ?? [];

        for (int at = 0; at < all.Count; at++)
        {
            SceneBuilding building = all[at];

            if (building.BuilderEntityIndex == state.LocalIndex && building.ObjectType == type && building.ObjectMode == mode && (building.Carried || !building.Placing))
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
        SetVisible("NotBuiltPanel", building is null);
        SetVisible("BuiltPanel", building is not null);

        TfBuildingAlertTray? tray = Part("AlertTray") as TfBuildingAlertTray;

        if (building is not { } mine)
        {
            (Part("Background") as VguiIconPanel)?.SetIcon(_grounds.None);
            tray?.Forget();
            ShowAlert(tray, BuildingAlert.None, atOnce);
            return;
        }

        (Part("Background") as VguiIconPanel)?.SetIcon(state.Team == SceneTeams.Red ? _grounds.Red : _grounds.Blue);
        SetVisible("BuildingPanel", mine.Building);
        SetVisible(RunningPanel, !mine.Building);

        for (int level = 1; level <= 3; level++)
        {
            SetVisible(UpgradeIcons[level - 1], !mine.Building && !mine.MiniBuilding && mine.UpgradeLevel == level);
        }

        SetProgress("Health", mine.Health / (float)Math.Max(mine.MaxHealth, 1));

        if (mine.Building)
        {
            SetProgress("BuildingProgress", mine.PercentageConstructed);
        }

        ShowAlert(tray, mine.DisposableBuilding ? BuildingAlert.None : TfHudBuildingStatusContainer.AlertOf(mine), atOnce);
    }

    /// <summary>The tray and its picture (:362-425), which waits until the tray is out; a disposable one has no tray, and so neither.</summary>
    private void ShowAlert(TfBuildingAlertTray? tray, BuildingAlert alert, bool atOnce)
    {
        bool ready = atOnce || tray?.Deployed >= 1f;
        SetVisible("WrenchIcon", ready && alert is not (BuildingAlert.None or BuildingAlert.Sapper));
        SetVisible("SapperIcon", ready && alert == BuildingAlert.Sapper);
        tray?.Show(alert, atOnce);
    }

    /// <summary>The metal toward the next level, up to the second (:729-737, :951-961).</summary>
    /// <param name="building">The building.</param>
    protected void ShowUpgrade(SceneBuilding building)
    {
        SetProgress("Upgrade", building.UpgradeMetal / (float)Math.Max(building.UpgradeMetalRequired, 1));
        SetVisible("Upgrade", building.UpgradeLevel < 3);
        SetVisible("UpgradeIcon", building.UpgradeLevel < 3);
    }

    /// <summary>A panel of its file, wherever it stands in it: looked for once a layout, as the engine holds each from its constructor.</summary>
    /// <param name="name">The panel's name.</param>
    /// <returns>It, or null.</returns>
    protected VguiPanel? Part(string name)
    {
        if (!_parts.TryGetValue(name, out VguiPanel? part))
        {
            _parts[name] = part = FindChildByName(name, recurseDown: true);
        }

        return part;
    }

    /// <summary>`SetDialogVariable( name, int )`, where it is another number than before: it writes out the number and goes through every label.</summary>
    /// <param name="panel">The panel whose labels it is for.</param>
    /// <param name="variable">The variable.</param>
    /// <param name="value">Its value.</param>
    protected void Say(string panel, string variable, int value)
    {
        if ((!_said.TryGetValue(variable, out int before) || before != value) && Part(panel) is VguiEditablePanel labels)
        {
            _said[variable] = value;
            labels.SetDialogVariable(variable, value);
        }
    }

    /// <summary>Shows or hides a part.</summary>
    /// <param name="name">The part.</param>
    /// <param name="visible">Whether it shows.</param>
    protected void SetVisible(string name, bool visible)
    {
        if (Part(name) is { } part)
        {
            part.Visible = visible;
        }
    }

    /// <summary>Sets a bar.</summary>
    /// <param name="name">The bar.</param>
    /// <param name="progress">How full.</param>
    /// <returns>The bar.</returns>
    protected VguiProgressBar? SetProgress(string name, float progress)
    {
        VguiProgressBar? bar = Part(name) as VguiProgressBar;
        bar?.SetProgress(progress);
        return bar;
    }
}
