using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

using FlaUI.Core.Capturing;
using FlaUI.Core.Tools;

using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>The README's and the user guide's pictures of the program's window, taken again by every run.</summary>
/// <remarks>
/// **Asked for by the owner**: *"make the SS's part of a test too, so we keep them updated"*. They are left in the run's
/// <c>TestResults/pictures</c>, and in <c>docs/images</c> too when <see cref="UpdateVariable"/> is 1, which a release does,
/// so an everyday run changes no file of the repository.
///
/// The pictures are the screen's, so an open menu is in them; the window is kept over the others for them. The moments are chosen: no
/// player's name in them is one a README should not carry, and no path of this machine shows.
/// </remarks>
public sealed class DocumentPictureUiTests
{
    /// <summary>Set to 1 to replace the pictures the documents show.</summary>
    private const string UpdateVariable = "TF2DEMOSALVAGE_UPDATE_PICTURES";

    /// <summary>A player's own recording, so his whole HUD is there and no spectator's bars.</summary>
    private const string DemoName = "66000_vocey_sollyAirshot_process.dem";

    /// <summary>A flat fill or an empty view has a handful; a drawn map has hundreds.</summary>
    private const int DrawnColours = 150;

    private static string Repository => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));

    [Test]
    public void Picture_OfARocketFight_ShowsTheWindowAndThenItsMenu()
    {
        using ViewerApplication viewer = Open("65920", []);

        Take(viewer, "viewer", menu: false);
        Take(viewer, "viewer-menu", menu: true);
    }

    /// <remarks>Over the middle point, from a corner of it.</remarks>
    [Test]
    public void Picture_FromTheFreeCamera_ShowsTheMapFromAbove()
    {
        using ViewerApplication viewer = Open("3000", ["+sv_cheats", "1", "+cl_drawhud", "0"], (FreeCameraController.CameraVariable, "700 700 1150 22 -135"));

        Take(viewer, "viewer-free-camera", menu: false);
    }

    private static ViewerApplication Open(string tick, string[] commands, params (string Name, string Value)[] environment)
    {
        ViewerSession.RequireTheGame();
        string demo = Path.Combine(Repository, "tools", "corpus", "local", DemoName);

        if (!File.Exists(demo))
        {
            Assert.Ignore($"The lcor specimen is not present at {demo}.");
        }

        Dictionary<string, string?> variables = new()
        {
            [MainForm.ViewportSizeVariable] = "1280x720",
            [MainForm.WindowPositionVariable] = "60,40",
        };

        foreach ((string name, string value) in environment)
        {
            variables[name] = value;
        }

        ViewerApplication viewer = ViewerApplication.Launch(variables, askForGameFolder: false, [demo, "--tick", tick, .. commands]);
        Retry.WhileFalse(
            () => viewer.Count(WindowThreadWatch.ReportLine) > 0,
            TimeSpan.FromSeconds(300),
            throwOnTimeout: true,
            timeoutMessage: $"The viewer never reported its first frame on screen. Log: {viewer.LogPath ?? "NONE FOUND"}.");

        // Over every other window, and without the keyboard, which whoever is at the desk may be using.
        const uint NoMove = 0x2, NoSize = 0x1, NoActivate = 0x10;
        SetWindowPos(viewer.Window.Properties.NativeWindowHandle.Value, Topmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate).ShouldBeTrue();

        return viewer;
    }

    private static void Take(ViewerApplication viewer, string name, bool menu)
    {
        string picture = Path.Combine(
            Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, "TestResults", "pictures")).FullName, name + ".png");
        int colours = 0;

        // A jump holds the last picture until the demo is read that far (D292), and before the first there is none.
        bool taken = Retry.WhileFalse(
            () =>
            {
                if (menu)
                {
                    viewer.OpenMenu(MainForm.ViewMenuName, MainForm.MovieItemName);
                }

                using CaptureImage window = Capture.Rectangle(Visible(viewer));
                colours = FrameStructure.Colours(window.Bitmap);

                if (colours < DrawnColours)
                {
                    return false;
                }

                window.ToFile(picture);
                return true;
            },
            TimeSpan.FromSeconds(120)).Result;

        taken.ShouldBeTrue($"the view was never drawn: {colours} colours");
        TestContext.AddTestAttachment(picture);

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            // JPEG, a seventh of the size: each release's stay in the repository's history.
            using Bitmap kept = new(picture);
            kept.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "docs", "images")).FullName, name + ".jpg"), ImageFormat.Jpeg);
        }
    }

    /// <summary>The window as it is seen: its own rectangle has an unseen border too, through which the desktop shows.</summary>
    private static Rectangle Visible(ViewerApplication viewer)
    {
        const int ExtendedFrameBounds = 9;
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(
            viewer.Window.Properties.NativeWindowHandle.Value, ExtendedFrameBounds, out Edges edges, Marshal.SizeOf<Edges>()));

        // One pixel in: the frame's own line is drawn half through.
        return Rectangle.FromLTRB(edges.Left + 1, edges.Top + 1, edges.Right - 1, edges.Bottom - 1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Edges(int Left, int Top, int Right, int Bottom);

    /// <summary><c>HWND_TOPMOST</c>.</summary>
    private static readonly IntPtr Topmost = new(-1);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Edges value, int size);
}
