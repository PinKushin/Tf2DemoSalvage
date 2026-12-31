using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudBaseBuildMenu` (tf_hud_base_build_menu.h): the menu of the tool in the recorder's hand, in the middle of the screen, B1309.</summary>
/// <remarks>
/// *Not here*: the controller's menus (`tf_build_menu_controller_mode`, `tf_disguise_menu_controller_mode`); and what his keys choose in it, which the server
/// answers by taking the tool out of his hand.
/// </remarks>
public abstract class TfHudBuilderMenu : VguiEditablePanel, IHudElement
{
    private readonly BuilderMenus _menu;
    private bool _open;

    /// <summary>`CHudBaseBuildMenu( pElementName, panelName )` (:24).</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="name">The element's name.</param>
    /// <param name="menu">Which it is.</param>
    private protected TfHudBuilderMenu(HudViewport viewport, string name, BuilderMenus menu)
        : base(viewport, name) => _menu = menu;

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "mid"];

    /// <inheritdoc/>
    public int RenderGroupPriority => 50;

    /// <summary>`ShouldDraw` (:35) and what each menu's `SetVisible` does as that turns.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public virtual bool ShouldDraw(HudState state)
    {
        bool draws = state.HasLocalPlayer && (state.BuilderMenus & _menu) != 0 && HudVisibility.ShouldDraw(state, this);

        if (draws != _open && HudViewport.Of(this) is { } viewport)
        {
            _open = draws;

            if (draws)
            {
                Say("lastinv", "lastinv", state);
                Open(state, viewport);
                viewport.LockRenderGroup("mid", this);
            }
            else
            {
                viewport.UnlockRenderGroup("mid", this);
            }
        }

        if (draws)
        {
            Update(state);
        }

        return draws;
    }

    /// <summary>A seek: it opens again, with the costs and the look of where the HUD's reach begins, and not of an earlier moment he took the tool out.</summary>
    public void SeekReset()
    {
        _open = false;
        HudViewport.Of(this)?.UnlockRenderGroup("mid", this);
    }

    /// <summary>The rest of `SetVisible( true )`.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="viewport">The viewport.</param>
    private protected abstract void Open(HudState state, HudViewport viewport);

    /// <summary>`OnTick`.</summary>
    /// <param name="state">The game state.</param>
    private protected virtual void Update(HudState state)
    {
    }

    /// <summary>A dialog variable set to the key a command is on, `Key_LookupBinding`.</summary>
    /// <param name="variable">The variable.</param>
    /// <param name="command">The command, without its `+`.</param>
    /// <param name="state">The game state.</param>
    /// <param name="unbound">What it says for a command on no key.</param>
    private protected void Say(string variable, string command, HudState state, string unbound = "< not bound >") =>
        SetDialogVariable(variable, state.KeyLookupBinding?.Invoke(command) ?? unbound);
}

/// <summary>What `CHudMenuEngyBuild` and `CHudMenuEngyDestroy` have in common: four places in a row, each with a panel for each way it can be.</summary>
public abstract class TfHudEngineerMenu : TfHudBuilderMenu
{
    /// <summary>`g_kEngyBuildings` (tf_hud_menu_engy_build.cpp:35): the four in their order, and what their files begin with.</summary>
    private protected static readonly (int Type, int Mode, string File)[] Buildings =
    [
        (SceneBuilding.Sentrygun, 0, "sentry"), (SceneBuilding.Dispenser, 0, "dispenser"),
        (SceneBuilding.Teleporter, SceneBuilding.TeleporterEntrance, "tele_entrance"), (SceneBuilding.Teleporter, SceneBuilding.TeleporterExit, "tele_exit"),
    ];

    private readonly string _folder, _layout;
    private readonly string[] _ways, _files;
    private readonly VguiEditablePanel[][] _panels = new VguiEditablePanel[Buildings.Length][];

    /// <summary>`m_eCurrentBuildMenuLayout`: `BUILDMENU_PIPBOY` where an item of his asks for it.</summary>
    private bool _pipboy;

    /// <summary>The constructor (tf_hud_menu_engy_build.cpp:103, tf_hud_menu_engy_destroy.cpp:42).</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="name">The element's name.</param>
    /// <param name="menu">Which it is.</param>
    /// <param name="folder">Its files' folder.</param>
    /// <param name="ways">Each way a place can be, by what its panel's name begins with, and what its file's ends with.</param>
    private protected TfHudEngineerMenu(HudViewport viewport, string name, BuilderMenus menu, string folder, params (string Panel, string File)[] ways)
        : base(viewport, name, menu)
    {
        (_folder, _layout) = (folder, name);
        _ways = Array.ConvertAll(ways, static way => way.Panel);
        _files = Array.ConvertAll(ways, static way => way.File);

        for (int at = 0; at < Buildings.Length; at++)
        {
            string place = (at + 1).ToString(CultureInfo.InvariantCulture);
            _panels[at] = Array.ConvertAll(_ways, way => new VguiEditablePanel(this, $"{way}_item_{place}"));
        }
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        string folder = $"resource/UI/{_folder}{(_pipboy ? "/pipboy" : string.Empty)}";
        LoadControlSettings($"{folder}/{_layout}.res", context);

        for (int at = 0; at < Buildings.Length; at++)
        {
            for (int way = 0; way < _ways.Length; way++)
            {
                VguiEditablePanel panel = _panels[at][way];
                panel.LoadControlSettings($"{folder}/{Buildings[at].File}_{_files[way]}.res", context);
                (panel.FindChildByName("NumberLabel") as VguiLabel)?.SetText((at + 1).ToString(CultureInfo.InvariantCulture), null);
                Laid(panel, _ways[way]);
            }
        }

        base.ApplySchemeSettings(context);
    }

    /// <summary>What else a panel has done to it as its file is read.</summary>
    /// <param name="panel">The panel.</param>
    /// <param name="way">Which way it shows.</param>
    private protected virtual void Laid(VguiEditablePanel panel, string way)
    {
    }

    /// <inheritdoc/>
    private protected override void Open(HudState state, HudViewport viewport)
    {
        // `CalcCustomBuildMenuLayout` (tf_hud_menu_engy_build.cpp:736).
        bool pipboy = state.Player(state.LocalIndex) is { } player && viewport.PlayerAttribute?.Invoke(player, "set_custom_buildmenu", 0f) is > 0.5f and < 1.5f;

        if (pipboy != _pipboy && viewport.Context is { } context)
        {
            _pipboy = pipboy;
            InvalidateLayout(layoutNow: true, reloadScheme: true, context);
        }
    }

    /// <inheritdoc/>
    private protected override void Update(HudState state)
    {
        for (int at = 0; at < Buildings.Length; at++)
        {
            int shown = WayOf(at, state);

            for (int way = 0; way < _ways.Length; way++)
            {
                _panels[at][way].Visible = way == shown;
            }
        }
    }

    /// <summary>Which of the ways a place is.</summary>
    /// <param name="at">The place, from 0.</param>
    /// <param name="state">The game state.</param>
    /// <returns>The way.</returns>
    private protected abstract int WayOf(int at, HudState state);

    /// <summary>A dialog variable of each panel of a place.</summary>
    /// <param name="at">The place, from 0.</param>
    /// <param name="variable">The variable.</param>
    /// <param name="number">Its value.</param>
    private protected void SayAt(int at, string variable, int number)
    {
        foreach (VguiEditablePanel panel in _panels[at])
        {
            panel.SetDialogVariable(variable, number);
        }
    }
}

/// <summary>`CHudMenuEngyBuild` (tf_hud_menu_engy_build.cpp): what an Engineer can build, what each costs, and which he has or cannot pay.</summary>
/// <param name="parent">The viewport.</param>
public sealed class TfHudMenuEngyBuild(HudViewport parent) : TfHudEngineerMenu(
    parent, "HudMenuEngyBuild", BuilderMenus.Build, "build_menu",
    ("active", "active"), ("already_built", "already_built"), ("cant_afford", "cant_afford"), ("unavailable", "unavailable"))
{
    private const int Active = 0, AlreadyBuilt = 1, CantAfford = 2, Unavailable = 3;

    /// <inheritdoc/>
    public override string ClassName => "CHudMenuEngyBuild";

    /// <inheritdoc/>
    /// <remarks>`SetVisible` (:585): the costs as it opens.</remarks>
    private protected override void Open(HudState state, HudViewport viewport)
    {
        base.Open(state, viewport);

        for (int at = 0; at < Buildings.Length; at++)
        {
            SayAt(at, "metal", CostOf(Buildings[at].Type, state, viewport));
        }
    }

    /// <inheritdoc/>
    /// <remarks>`OnTick` (:523).</remarks>
    private protected override int WayOf(int at, HudState state)
    {
        if (HudViewport.Of(this) is not { } viewport)
        {
            return Unavailable;
        }

        (int type, int mode, string name) = Buildings[at];

        if (TfBuildingStatusItem.OfKind(state, type, mode) is { Placing: false } his && !CanBuildAnother(his, state, viewport))
        {
            return AlreadyBuilt;
        }

        // `CanBuild( iSlot )` (:821).
        if (state.Rules.InTraining && state.ConVars.GetInt("training_can_build_" + name) == 0)
        {
            return Unavailable;
        }

        int metal = state.Player(state.LocalIndex)?.Ammo is { } ammo && ammo.Count > TfWeaponData.AmmoMetal ? ammo[TfWeaponData.AmmoMetal] : 0;

        return metal < CostOf(type, state, viewport) ? CantAfford : Active;
    }

    /// <summary>`CTFPlayer::CanBuild` (tf_player_shared.cpp:11303) of one he has: he carries it, or upgrades let him have more sentries.</summary>
    private static bool CanBuildAnother(SceneBuilding his, HudState state, HudViewport viewport)
    {
        if (his.Carried)
        {
            return true;
        }

        if (!state.Rules.UsesUpgrades || his.ObjectType != SceneBuilding.Sentrygun || state.Player(state.LocalIndex) is not { } player)
        {
            return false;
        }

        float most = viewport.PlayerAttribute?.Invoke(player, "engy_disposable_sentries", 0f) ?? 0f;
        int disposable = 0;

        foreach (SceneBuilding building in state.Buildings ?? [])
        {
            disposable += building.BuilderEntityIndex == state.LocalIndex && building.DisposableBuilding ? 1 : 0;
        }

        return disposable < (int)MathF.Round(most);
    }

    /// <summary>`CTFPlayerShared::CalculateObjectCost` (tf_player_shared.cpp:11519).</summary>
    private static int CostOf(int type, HudState state, HudViewport viewport)
    {
        if (state.Rules.MannVsMachine && (state.Rules.Setup || state.Wave is { BetweenWaves: true }))
        {
            return 0;
        }

        // `InternalCalculateObjectCost` (tf_shareddefs.cpp:1561).
        int cost = state.ConVars.GetInt("tf_cheapobjects") != 0 ? 0 : viewport.Scripts?.ObjectCost(type) ?? 0;

        if (state.Player(state.LocalIndex) is not { } player || viewport.PlayerAttribute is not { } attribute)
        {
            return cost;
        }

        // `CTFWrench::IsPDQ`: a mini-sentry is 30 cheaper.
        if (type == SceneBuilding.Sentrygun && (int)MathF.Round(attribute(player, "wrench_builds_minisentry", 0f)) == 1)
        {
            cost -= 30;
        }

        if (type == SceneBuilding.Teleporter)
        {
            cost = (int)(cost * attribute(player, "mod_teleporter_cost", 1f));
        }

        return (int)MathF.Round(attribute(player, "building_cost_reduction", cost));
    }
}

/// <summary>`CHudMenuEngyDestroy` (tf_hud_menu_engy_destroy.cpp): which of his buildings an Engineer can blow up.</summary>
/// <param name="parent">The viewport.</param>
public sealed class TfHudMenuEngyDestroy(HudViewport parent) : TfHudEngineerMenu(
    parent,"HudMenuEngyDestroy", BuilderMenus.Destroy, "destroy_menu", ("active", "active"), ("inactive", "inactive"), ("unavailable", "inactive"))
{
    private const int Active = 0, Inactive = 1, Unavailable = 2;

    /// <inheritdoc/>
    public override string ClassName => "CHudMenuEngyDestroy";

    /// <inheritdoc/>
    /// <remarks>One that may not be is the same file with another label (:138-151).</remarks>
    private protected override void Laid(VguiEditablePanel panel, string way)
    {
        if (way == "unavailable")
        {
            Show("NotBuiltLabel", false);
            Show("UnavailableLabel", true);
        }

        void Show(string label, bool shows)
        {
            if (panel.FindChildByName(label) is { } found)
            {
                found.Visible = shows;
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>`OnTick` (:288).</remarks>
    private protected override int WayOf(int at, HudState state)
    {
        if (state.Rules.InTraining && !state.ConVars.GetBool("training_can_destroy_buildings"))
        {
            return Unavailable;
        }

        return TfBuildingStatusItem.OfKind(state, Buildings[at].Type, Buildings[at].Mode) is { Placing: false } ? Active : Inactive;
    }
}

/// <summary>`CHudMenuSpyDisguise` (tf_hud_menu_spy_disguise.cpp): the nine classes a Spy can go as.</summary>
/// <remarks>
/// The other team's nine once he has taken the kit out by a key, which `spy_pda_reset` tells (<see cref="ClientEntityList.DisguiseMenuTeam"/>); before that, as where
/// the server put it in his hand, RED's. *Seen* both in TF2. *Not here*: the key that turns them over, which a demo has not.
/// </remarks>
public sealed class TfHudMenuSpyDisguise : TfHudBuilderMenu
{
    private static readonly string[] Classes = ["scout", "soldier", "pyro", "demoman", "heavy", "engineer", "medic", "sniper", "spy"];

    private static readonly string[] Teams = ["red", "blue"];

    private readonly List<(VguiEditablePanel Panel, string File)> _items = [];
    private readonly List<VguiPanel> _keys = [], _groupKeys = [], _pickKeys = [];

    /// <summary>`CHudMenuSpyDisguise( pElementName )` (:40).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudMenuSpyDisguise(HudViewport viewport)
        : base(viewport, "HudMenuSpyDisguise", BuilderMenus.Disguise)
    {
        for (int at = 0; at < Classes.Length; at++)
        {
            foreach (string team in Teams)
            {
                VguiEditablePanel item = new(this, string.Create(CultureInfo.InvariantCulture, $"class_item_{team}_{at + 1}"));
                _items.Add((item, $"resource/UI/disguise_menu/{Classes[at]}_{team}.res"));
                _keys.Add(new VguiIconPanel(item, "NumberBg"));
                _keys.Add(new TfExLabel(item, "NumberLabel"));

                // `m_pKeyLabelsNew_…`, for a group he has picked, which his keys alone do.
                _pickKeys.Add(new TfExLabel(item, "NewNumberLabel"));
            }
        }

        for (int group = 1; group <= 3; group++)
        {
            _groupKeys.Add(new VguiIconPanel(this, string.Create(CultureInfo.InvariantCulture, $"NumberBg{group}")));
            _groupKeys.Add(new TfExLabel(this, string.Create(CultureInfo.InvariantCulture, $"NumberLabel{group}")));
        }
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudMenuSpyDisguise";

    /// <inheritdoc/>
    /// <remarks>`ShouldDraw` (:169): not while he taunts.</remarks>
    public override bool ShouldDraw(HudState state)
    {
        bool taunts = state.Player(state.LocalIndex) is { } player && player.Conditions.Has(PlayerConditions.Taunting);

        return base.ShouldDraw(taunts ? state with { BuilderMenus = BuilderMenus.None } : state);
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/disguise_menu/HudMenuSpyDisguise.res", context);

        foreach ((VguiEditablePanel panel, string file) in _items)
        {
            panel.LoadControlSettings(file, context);
        }

        ShowKeys();
        base.ApplySchemeSettings(context);
    }

    /// <inheritdoc/>
    /// <remarks>`FindToggleBinding` (:453) and `ToggleSelectionIcons( false )` (:481).</remarks>
    private protected override void Open(HudState state, HudViewport viewport)
    {
        Say("disguiseteam", "disguiseteam", state);
        Say("reload", "reload", state, "< Reload >");
        ShowKeys();
    }

    /// <summary>A key beside each class, or with `tf_simple_disguise_menu` one for each three.</summary>
    private void ShowKeys()
    {
        bool simple = HudViewport.ConVarsOf(this).GetBool("tf_simple_disguise_menu");
        _keys.ForEach(key => key.Visible = !simple);
        _groupKeys.ForEach(key => key.Visible = simple);
        _pickKeys.ForEach(static key => key.Visible = false);
    }

    /// <inheritdoc/>
    /// <remarks>`FireGameEvent( "spy_pda_reset" )` (:607), and until then RED's, which `m_iShowingTeam` begins with (:73).</remarks>
    private protected override void Update(HudState state)
    {
        for (int at = 0; at < _items.Count; at++)
        {
            _items[at].Panel.Visible = at % Teams.Length == (state.DisguiseMenuTeam == SceneTeams.Blu ? 1 : 0);
        }
    }
}
