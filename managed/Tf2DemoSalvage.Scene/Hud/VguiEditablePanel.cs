using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`vgui::EditablePanel`: a panel whose `.res` block reaches its children through its own build group.</summary>
/// <remarks>
/// EditablePanel.cpp: the constructor makes a build group and registers the panel itself first (:63);
/// `OnChildAdded` registers each child (:108); `ApplySettings` is the panel's own, then the group's, then
/// `skip_autoresize` (:803).
/// </remarks>
public class VguiEditablePanel : VguiPanel
{
    /// <summary>`EditablePanel( parent, panelName )`.</summary>
    /// <param name="parent">The parent, or null.</param>
    /// <param name="name">The panel's name, or null.</param>
    public VguiEditablePanel(VguiPanel? parent, string? name)
        : base(parent, name)
    {
        OwnGroup = new VguiBuildGroup(this);
        OwnGroup.PanelAdded(this);
        BuildGroup = OwnGroup;
    }

    /// <inheritdoc/>
    public override string ClassName => "EditablePanel";

    // `m_pDialogVariables`, made on first use; `KeyValues` names compare without case.
    private Dictionary<string, string>? _dialogVariables;

    /// <summary>`skip_autoresize`.</summary>
    public bool SkipAutoResize { get; private set; }

    /// <summary>`EditablePanel::_buildGroup` — distinct from the group this panel is registered in as someone's child.</summary>
    internal VguiBuildGroup OwnGroup { get; }

    /// <inheritdoc/>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        base.ApplySettings(block, context);
        OwnGroup.ApplySettings(block, context);
        SkipAutoResize = Int(block, "skip_autoresize", 0) != 0;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// `EditablePanel::OnSizeChanged` (EditablePanel.cpp:179): every child placed again by its pin corner and offsets,
    /// stretched where it auto-resizes — whatever its `AutoResize`, unless `skip_autoresize`, a bug Valve kept because
    /// panels came to depend on it (:207-211).
    /// </remarks>
    protected override void OnSizeChanged(int newWide, int newTall)
    {
        base.OnSizeChanged(newWide, newTall);
        InvalidateLayout();

        if (SkipAutoResize)
        {
            return;
        }

        for (int i = 0; i < Children.Count; i++)
        {
            VguiPanel child = Children[i];
            (int px, int py, int ox, int oy) = child.AutoResizeOffsets;
            bool resizeHoriz = child.AutoResize is AutoResizeRight or AutoResizeDownAndRight;
            bool resizeVert = child.AutoResize is AutoResizeDown or AutoResizeDownAndRight;
            int x;
            int y;
            int ex;
            int ey;

            if (child.PinCorner is VguiPinCorner.TopRight or VguiPinCorner.BottomRight)
            {
                ex = newWide + px;
                x = resizeHoriz ? ox : ex - child.Wide;
            }
            else
            {
                x = px;
                ex = resizeHoriz ? newWide + ox : px + child.Wide;
            }

            if (child.PinCorner is VguiPinCorner.BottomLeft or VguiPinCorner.BottomRight)
            {
                ey = newTall + py;
                y = resizeVert ? oy : ey - child.Tall;
            }
            else
            {
                y = py;
                ey = resizeVert ? newTall + oy : py + child.Tall;
            }

            (child.X, child.Y) = (x, y);
            child.SetSize(Math.Max(ex, x) - x, Math.Max(ey, y) - y);
            child.InvalidateLayout();
        }
    }

    // `AutoResize_e` (Panel.h).
    private const int AutoResizeRight = 1;
    private const int AutoResizeDown = 2;
    private const int AutoResizeDownAndRight = 3;

    /// <summary>`LoadControlSettings`: a loaded `.res` (resolution keys already applied) through the build group.</summary>
    /// <param name="resource">The file's root.</param>
    /// <param name="context">The scheme and screen.</param>
    /// <param name="conditions">`pConditions`: the condition blocks to promote, such as `if_mvm`.</param>
    public void LoadControlSettings(KeyValuesTree resource, VguiContext context, IReadOnlyList<string>? conditions = null)
    {
        ArgumentNullException.ThrowIfNull(resource);

        if (conditions is { Count: > 0 })
        {
            VguiBuildGroup.ProcessConditionalKeys(resource, conditions);
        }

        OwnGroup.DeleteCreated();
        OwnGroup.ApplySettings(resource, context);
        ForceSubPanelsToUpdateWithNewDialogVariables();
        InvalidateLayout();
    }

    /// <summary>`LoadControlSettings( resourceName )`: the file read through the context, `#base` merged.</summary>
    /// <param name="path">The `.res` file.</param>
    /// <param name="context">The scheme, screen and filesystem.</param>
    /// <remarks>
    /// A missing file is an empty one: `BuildGroup::LoadControlSettings` only prints "not found". A file read from disk
    /// has its `_minmode` keys promoted under `cl_hud_minmode` (BuildGroup.cpp:953-960), for every panel alike.
    /// </remarks>
    /// <param name="conditions">`pConditions`: the condition blocks to promote, such as `if_match`.</param>
    public void LoadControlSettings(string path, VguiContext context, IReadOnlyList<string>? conditions = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        Func<string, byte[]?> read = context.Read ?? (_ => null);
        byte[]? bytes = read(path);
        KeyValuesTree resource = KeyValuesTree.Load(bytes ?? [], path, read);

        if (bytes is not null && HudViewport.ConVarsOf(this).GetBool("cl_hud_minmode"))
        {
            resource.ProcessResolutionKeys("_minmode");
        }

        LoadControlSettings(resource, context, conditions);
    }

    /// <summary>`SetDialogVariable( name, const char * )`.</summary>
    /// <param name="name">The variable.</param>
    /// <param name="value">Its value.</param>
    public void SetDialogVariable(string name, string value)
    {
        _dialogVariables ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _dialogVariables[name] = value;
        ForceSubPanelsToUpdateWithNewDialogVariables();
    }

    /// <summary>`SetDialogVariable( name, int )`: read back as its decimal digits.</summary>
    /// <param name="name">The variable.</param>
    /// <param name="value">Its value.</param>
    public void SetDialogVariable(string name, int value) =>
        SetDialogVariable(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>`SetDialogVariable( name, float )`: `KeyValues::GetWString` prints a float as `%f`.</summary>
    /// <param name="name">The variable.</param>
    /// <param name="value">Its value.</param>
    public void SetDialogVariable(string name, float value) =>
        SetDialogVariable(name, value.ToString("F6", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>`m_pDialogVariables->GetString( name )`: read back what <see cref="SetDialogVariable(string, string)"/> stored.</summary>
    /// <param name="name">The variable.</param>
    /// <returns>The value, or null when unset.</returns>
    public string? DialogVariable(string name) => _dialogVariables?.GetValueOrDefault(name);

    /// <summary>`ForceSubPanelsToUpdateWithNewDialogVariables` (EditablePanel.cpp:1036): this panel and its direct children.</summary>
    private void ForceSubPanelsToUpdateWithNewDialogVariables()
    {
        if (_dialogVariables is null)
        {
            return;
        }

        OnDialogVariablesChanged(_dialogVariables);

        // By index: `Children` is an interface, whose `foreach` enumerator is a heap object on every set.
        IReadOnlyList<VguiPanel> children = Children;

        for (int index = 0; index < children.Count; index++)
        {
            children[index].OnDialogVariablesChanged(_dialogVariables);
        }
    }

    /// <inheritdoc/>
    protected override void OnChildAdded(VguiPanel child)
    {
        ArgumentNullException.ThrowIfNull(child);

        // The base constructor parents before `OwnGroup` exists; the constructor registers in the same order after.
        if (OwnGroup is null)
        {
            return;
        }

        child.BuildGroup = OwnGroup;
        OwnGroup.PanelAdded(child);
    }
}

/// <summary>`vgui::BuildGroup`, the part that applies a `.res` (BuildGroup.cpp).</summary>
public sealed class VguiBuildGroup(VguiEditablePanel parent)
{
    private readonly List<VguiPanel> _panels = [], _created = [];

    /// <summary>
    /// `DeleteAllControlsCreatedByControlSettingsFile` (:1203), before each file is applied (:998): what an earlier one made goes, so another file's look has none of
    /// it left, and what this one makes has the scheme applied after its settings, as a font its scheme has not falls to "Default" only there.
    /// </summary>
    internal void DeleteCreated()
    {
        _created.ForEach(HudViewport.DeletePanel);
        _created.Clear();
    }

    /// <summary>`PanelAdded`: registered once, in order.</summary>
    /// <param name="panel">The panel.</param>
    internal void PanelAdded(VguiPanel panel)
    {
        if (!_panels.Contains(panel))
        {
            _panels.Add(panel);
        }
    }

    /// <summary>`PanelRemoved`: a deleted panel leaves the group, so a later `.res` never finds it by name.</summary>
    /// <param name="panel">The panel.</param>
    internal void PanelRemoved(VguiPanel panel) => _panels.Remove(panel);

    /// <summary>`ApplySettings` (:1234): each block to the first registered panel of its name, else a new control.</summary>
    /// <param name="resource">The blocks.</param>
    /// <param name="context">The scheme and screen.</param>
    internal void ApplySettings(KeyValuesTree resource, VguiContext context)
    {
        foreach (KeyValuesTree block in resource.Children)
        {
            // `GetDataType() != TYPE_NONE`: atomic keys are skipped.
            if (block.Value is not null)
            {
                continue;
            }

            VguiPanel? panel = _panels.Find(candidate => string.Equals(candidate.Name, block.Name, StringComparison.OrdinalIgnoreCase));

            if (panel is not null)
            {
                panel.ApplySettings(block, context);
            }
            else
            {
                NewControl(block, context);
            }
        }
    }

    /// <summary>`NewControl( controlKeys )` (:1331): made by `ControlName`, parented, named, then set.</summary>
    private void NewControl(KeyValuesTree block, VguiContext context)
    {
        if (VguiControlFactory.Create(block.Find("ControlName")?.Value ?? string.Empty) is not { } panel)
        {
            return;
        }

        panel.SetParent(parent);
        panel.Name = block.Name;
        panel.ApplySettings(block, context);
        _created.Add(panel);
    }

    /// <summary>`ProcessConditionalKeys` (:1021): in every block at every depth, a sub-block named by a condition has its keys promoted.</summary>
    /// <param name="data">The block.</param>
    /// <param name="conditions">The conditions' names.</param>
    public static void ProcessConditionalKeys(KeyValuesTree data, IReadOnlyList<string> conditions)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(conditions);

        foreach (KeyValuesTree subKey in data.Children)
        {
            ProcessConditionalKeys(subKey, conditions);

            foreach (string condition in conditions)
            {
                if (subKey.Find(condition) is not { } conditionBlock)
                {
                    continue;
                }

                foreach (KeyValuesTree overriding in conditionBlock.Children)
                {
                    if (subKey.Find(overriding.Name) is { } existing)
                    {
                        existing.SetValue(overriding.Value ?? string.Empty);
                    }
                    else
                    {
                        subKey.AddCopy(overriding);
                    }
                }
            }
        }
    }
}

/// <summary>`CBuildFactoryHelper`: `DECLARE_BUILD_FACTORY`'s registry of control classes by name.</summary>
public static class VguiControlFactory
{
    // `InstancePanel` compares with `Q_stricmp` (BuildFactoryHelper.cpp:82).
    private static readonly Dictionary<string, Func<VguiPanel>> Factories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Panel"] = () => new VguiPanel(null, null),
        ["EditablePanel"] = () => new VguiEditablePanel(null, null),
        ["Label"] = () => new VguiLabel(null, null),
        ["ImagePanel"] = () => new VguiImagePanel(null, null),
        ["ScalableImagePanel"] = () => new VguiScalableImagePanel(null, null),
        ["ProgressBar"] = () => new VguiProgressBar(null, null),
        ["ContinuousProgressBar"] = () => new VguiContinuousProgressBar(null, null),
        ["CircularProgressBar"] = () => new VguiCircularProgressBar(null, null),

        // client.dll's own, registered by its `DECLARE_BUILD_FACTORY` at load.
        ["CExLabel"] = () => new TfExLabel(null, null),
        ["CExRichText"] = () => new TfExRichText(null, null),
        ["CExImageButton"] = () => new TfExImageButton(null, null),
        ["CTFImagePanel"] = () => new TfImagePanel(null, null),
        ["CTFArrowPanel"] = () => new TfArrowPanel(null, null),
        ["CTFClassImage"] = () => new TfClassImage(null, null),
        ["CIconPanel"] = () => new VguiIconPanel(null, null),
        ["CTFProgressBar"] = () => new TfProgressBar(null, null),
        ["CAvatarImagePanel"] = () => new VguiAvatarImagePanel(null, null),
        ["SectionedListPanel"] = () => new VguiSectionedListPanel(null, null),
        ["CTFParticlePanel"] = () => new TfParticlePanel(null, null),
        ["CTFFreezePanelHealth"] = () => new TfFreezePanelHealth(null, null),
        ["CItemModelPanel"] = () => new TfItemModelPanel(null, null),
        ["CEmbeddedItemModelPanel"] = () => new TfEmbeddedItemModelPanel(null, null),
        ["CItemMaterialCustomizationIconPanel"] = () => new TfPaintIconPanel(null, null),
        ["CMvMBossStatusPanel"] = () => new TfMvmBossStatusPanel(null, null),
        ["CBuildingHealthBar"] = () => new TfBuildingHealthBar(null, null),
        ["CBuildingStatusAlertTray"] = () => new TfBuildingAlertTray(null, null),
        ["CInWorldCurrencyStatus"] = () => new TfInWorldCurrencyStatus(null, null),
        ["CWaveStatusPanel"] = () => new TfWaveStatusPanel(null),
        ["CCreditDisplayPanel"] = () => new TfResFilePanel(null, null, "CCreditDisplayPanel", "resource/UI/MvMCreditSubPanel.res"),
        ["CCreditSpendPanel"] = () => new TfResFilePanel(null, null, "CCreditSpendPanel", "resource/UI/MvMCreditSpendPanel.res"),
        ["CMvMBombCarrierProgress"] = () => new TfResFilePanel(null, null, "CMvMBombCarrierProgress", "resource/UI/MvMBombCarrierProgressPanel.res"),
    };

    /// <summary>`InstancePanel`: a new control of that class, or null when none is registered.</summary>
    /// <param name="className">The `ControlName`.</param>
    /// <returns>The control, unparented.</returns>
    public static VguiPanel? Create(string className) => Factories.TryGetValue(className, out Func<VguiPanel>? factory) ? factory() : null;

    /// <summary>`DECLARE_BUILD_FACTORY`.</summary>
    /// <param name="className">The class name.</param>
    /// <param name="factory">What makes one.</param>
    public static void Register(string className, Func<VguiPanel> factory) => Factories[className] = factory;
}
