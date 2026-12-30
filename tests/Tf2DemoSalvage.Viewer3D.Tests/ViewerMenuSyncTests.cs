using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Viewer3D.Tests;

/// <summary>
/// The View menu's checks follow the settings a bound key, `toggle` or `incrementvar` changed (D215): they are read
/// again each time the menu opens, and reading them sets nothing.
/// </summary>
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public sealed class ViewerMenuSyncTests
{
    private static MenuState State(bool showPosition, string volume, bool mute, bool phong = true, string quality = "Full", string? hud = null) => new(
        FullScreenExclusive: false,
        TextureQualities: new[] { "Full", "Low" }.Select(key => new MenuChoice(key, key, key == quality)).ToList(),
        ShowFrameRate: false,
        ShowPosition: showPosition,
        Phong: phong,
        Huds: new[] { (string?)null, "C:/custom/somehud" }.Select(path => new MenuChoice(path, path ?? "TF2 default", path == hud)).ToList(),
        Volumes: new[] { "0", "50", "100" }.Select(key => new MenuChoice(key, key + "%", key == volume)).ToList(),
        MuteLoseFocus: mute,
        DarkWindow: true,
        OldGameFolder: false);

    /// <remarks>The folder's picker can be cancelled or refuse a folder, so a click alone moves no check; the settings do.</remarks>
    [Test]
    public void OldGameFolderItem_ClickedThenSynced_AsksOnceAndShowsTheSetting()
    {
        List<string> called = [];
        using ViewerMenu menu = new(Actions(called), State(showPosition: false, volume: "50", mute: true), new KeyBindings());

        menu.OldGameFolder.PerformClick();

        called.ShouldBe(["old folder"]);
        menu.OldGameFolder.Checked.ShouldBeFalse();

        menu.Sync(State(showPosition: false, volume: "50", mute: true) with { OldGameFolder = true });

        menu.OldGameFolder.Checked.ShouldBeTrue();
    }

    [Test]
    public void Sync_AfterABindChangedTheSettings_ShowsTheSettingsAndCallsNothing()
    {
        List<string> called = [];
        using ViewerMenu menu = new(Actions(called), State(showPosition: false, volume: "100", mute: true), new KeyBindings());

        menu.Sync(State(showPosition: true, volume: "50", mute: false));
        ToolStripMenuItem view = menu.View;

        ToolStripMenuItem volume = view.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == MainForm.VolumeMenuId);
        menu.PositionReadout.Checked.ShouldBeTrue();
        volume.DropDownItems.OfType<ToolStripMenuItem>().Where(item => item.Checked).Select(item => item.Name)
            .ShouldBe(["Volume50"]);
        volume.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Name == "MuteLoseFocus").Checked.ShouldBeFalse();
        called.ShouldBeEmpty("a check that follows the settings writes none back, and saves none");
    }

    [Test]
    public void Sync_AfterABindChangedPhongTextureQualityAndHud_ShowsThemAndCallsNothing()
    {
        List<string> called = [];
        using ViewerMenu menu = new(Actions(called), State(false, "100", true), new KeyBindings());

        menu.Sync(State(false, "100", true, phong: false, quality: "Low", hud: "C:/custom/somehud"));

        menu.Phong.Checked.ShouldBeFalse();
        menu.TextureQualityItems.Where(pair => pair.Value.Checked).Select(pair => pair.Key).ShouldBe(["Low"]);
        menu.HudItems.Where(pair => pair.Value.Checked).Select(pair => pair.Key).ShouldBe(["C:/custom/somehud"]);
        called.ShouldBeEmpty();
    }

    private static ViewerMenuActions Actions(List<string> called) => new(
        OpenDemo: () => called.Add("open"),
        ExportDemo: () => called.Add("export"),
        SaveMended: () => called.Add("mend"),
        CompileDemo: () => called.Add("compile"),
        Exit: () => called.Add("exit"),
        SetFullScreen: _ => called.Add("fullscreen"),
        SetFullScreenExclusive: _ => called.Add("exclusive"),
        SetTextureQuality: _ => called.Add("quality"),
        SetSurfaceColours: _ => called.Add("colours"),
        SetFrameRateMeter: _ => called.Add("fps"),
        SetPositionReadout: _ => called.Add("showpos"),
        SetWireframe: _ => called.Add("wireframe"),
        SetFullbright: _ => called.Add("fullbright"),
        SetDrawWorld: _ => called.Add("world"),
        SetDrawEntities: _ => called.Add("entities"),
        SetDebugMode: (_, _) => called.Add("debug"),
        SetSpecular: _ => called.Add("specular"),
        SetPhong: _ => called.Add("phong"),
        Screenshot: () => called.Add("screenshot"),
        ToggleMovie: () => called.Add("movie"),
        SetChosenHud: _ => called.Add("hud"),
        ChooseGameFolder: () => called.Add("folder"),
        SwitchOldGameFolder: () => called.Add("old folder"),
        SetVolume: _ => called.Add("volume"),
        SetMuteLoseFocus: _ => called.Add("mute"),
        SetDarkWindow: dark => called.Add("dark " + dark),
        Skies: static () => [new MenuChoice(null, "The map's own", true)],
        SetSkybox: sky => called.Add("sky " + (sky ?? "own")));

    /// <remarks>The install opens after the menu is made, so the list is asked for at each opening (D307).</remarks>
    [Test]
    public void SkyMenu_FilledAgainOnceTheInstallIsOpen_OffersItsSkiesAndAsksForTheOnePicked()
    {
        List<string> called = [];
        List<MenuChoice> skies = [new MenuChoice(null, "The map's own", true)];
        ViewerMenuActions actions = Actions(called) with { Skies = () => skies };
        using ViewerMenu menu = new(actions, State(showPosition: false, volume: "50", mute: true), new KeyBindings());
        menu.View.DropDownItems.Contains(menu.Sky).ShouldBeTrue();
        menu.Sky.DropDownItems.Count.ShouldBe(1, "the control: no install open yet");

        // Opened, as a click opens it: the list is made then. Nothing is put on the screen.
        menu.Sky.DropDown.Opening += static (_, opening) => opening.Cancel = true;
        skies = [new MenuChoice(null, "The map's own", false), new MenuChoice("sky_a&b", "sky_a&b", true)];
        menu.Sky.ShowDropDown();

        menu.Sky.DropDownItems.OfType<ToolStripMenuItem>().Select(item => (item.Text, item.Checked))
            .ShouldBe([("The map's own", false), ("sky_a&&b", true)]);
        called.ShouldBeEmpty("listing sets nothing");

        menu.Sky.DropDownItems[1].PerformClick();
        menu.Sky.DropDownItems[0].PerformClick();

        called.ShouldBe(["sky sky_a&b", "sky own"]);
    }

    [Test]
    public void DarkWindowItem_Clicked_AsksForALightOne()
    {
        List<string> called = [];
        using ViewerMenu menu = new(Actions(called), State(showPosition: false, volume: "50", mute: true), new KeyBindings());
        ToolStripMenuItem dark = menu.View.DropDownItems.OfType<ToolStripMenuItem>().Single(static item => item.Name == MainForm.DarkWindowItemId);
        dark.Checked.ShouldBeTrue("the control: it opens as the settings are");

        dark.PerformClick();

        called.ShouldBe(["dark False"]);
    }
}
