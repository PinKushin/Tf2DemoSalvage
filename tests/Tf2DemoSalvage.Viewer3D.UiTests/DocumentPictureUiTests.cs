using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Tools;

using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>The README's and the user guide's pictures of the program's window, taken again by every run.</summary>
/// <remarks>
/// **Asked for by the owner**: *"make the SS's part of a test too, so we keep them updated"*. They are left in the run's
/// <c>TestResults/pictures</c>, and in <c>docs/images</c> too when <see cref="UpdateVariable"/> is 1, which a release does,
/// so an everyday run changes no file of the repository. Nor does it take the rocket fight itself, which is five minutes of replay into the
/// demo: it opens the same window and menu at an early tick, and a release's run goes to the fight.
///
/// The pictures are the screen's, so an open menu is in them; the window is kept over the others for them, and a picture with anything else
/// over it is not taken. The moments are chosen: no player's name in them is one a README should not carry. The list shows the demo's folder,
/// so the demo is opened from <c>\Demos</c>, not from a folder of this machine.
/// </remarks>
public sealed class DocumentPictureUiTests
{
    /// <summary>Set to 1 to replace the pictures the documents show.</summary>
    private const string UpdateVariable = "TF2DEMOSALVAGE_UPDATE_PICTURES";

    /// <summary>A player's own recording, so his whole HUD is there and no spectator's bars.</summary>
    private const string DemoName = "66000_vocey_sollyAirshot_process.dem";

    /// <summary>A flat fill or an empty view has a handful; a drawn map has hundreds.</summary>
    private const int DrawnColors = 150;

    private static bool Updating => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    private static string Repository => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));

    /// <summary>The folder the pictures show the demo in, made for the test and taken away after it when the test made it.</summary>
    private static string Shown => Path.Combine(Path.GetPathRoot(Repository)!, "Demos");

    private string? _copied;

    [TearDown]
    public void RemoveTheCopy()
    {
        if (_copied is not null)
        {
            File.Delete(_copied);
            _copied = null;

            if (Directory.GetFileSystemEntries(Shown).Length == 0)
            {
                Directory.Delete(Shown);
            }
        }
    }

    [Test]
    public void Picture_OfAPlayersView_ShowsTheWindowAndThenItsMenu()
    {
        using ViewerApplication viewer = Open(Updating ? "65920" : "3000", []);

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

    private ViewerApplication Open(string tick, string[] commands, params (string Name, string Value)[] environment)
    {
        ViewerSession.RequireTheGame();
        string specimen = Path.Combine(Repository, "tools", "corpus", "local", DemoName);

        if (!File.Exists(specimen))
        {
            Assert.Ignore($"The lcor specimen is not present at {specimen}.");
        }

        string demo = Path.Combine(Directory.CreateDirectory(Shown).FullName, DemoName);

        if (!File.Exists(demo))
        {
            _copied = demo;
            File.Copy(specimen, demo);
        }

        Dictionary<string, string?> variables = new()
        {
            // The window, 285 wider than its view, ends at 1517 of 1920: Windows' own messages begin at 1532, lie over every window, and some stay until closed.
            [MainForm.ViewportSizeVariable] = "1232x693",
            [MainForm.WindowPositionVariable] = "0,0",
        };

        foreach ((string name, string value) in environment)
        {
            variables[name] = value;
        }

        ViewerApplication viewer = ViewerApplication.Launch(variables, askForGameFolder: false, [demo, "--tick", tick, .. commands]);
        // A release replays 65,920 ticks for the first frame: 2 to 5 minutes, and once more than 5 with other work on the machine.
        bool drawn = Retry.WhileFalse(() => viewer.Count(WindowThreadWatch.ReportLine) > 0, TimeSpan.FromMinutes(10)).Result;

        if (!drawn)
        {
            string log = viewer.LogPath ?? "NONE FOUND";
            viewer.Dispose();
            Assert.Fail($"The viewer never reported its first frame on screen. Log: {log}.");
        }

        // One player's streaks: not every name in a real match is one for the front page.
        HighlightsUiTests.Choose(viewer.Find(MainForm.HighlightKindId).AsComboBox(), "Streaks");
        viewer.Find(MainForm.HighlightSearchId).AsTextBox().Text = "Lava";

        // Over every other window, and without the keyboard, which whoever is at the desk may be using.
        const uint NoMove = 0x2, NoSize = 0x1, NoActivate = 0x10;
        SetWindowPos(viewer.Window.Properties.NativeWindowHandle.Value, Topmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate).ShouldBeTrue();

        return viewer;
    }

    private static void Take(ViewerApplication viewer, string name, bool menu)
    {
        string picture = Path.Combine(
            Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, "TestResults", "pictures")).FullName, name + ".png");
        int colors = 0;
        string? over = null;

        // A jump holds the last picture until the demo is read that far (D292), and before the first there is none.
        bool taken = Retry.WhileFalse(
            () =>
            {
                if (menu)
                {
                    viewer.OpenMenu(MainForm.ViewMenuName, MainForm.MovieItemName);
                }

                Rectangle place = Visible(viewer);
                over = Over(viewer, place);
                using CaptureImage window = Capture.Rectangle(place);
                over ??= Over(viewer, place);
                colors = FrameStructure.Colours(window.Bitmap);

                if (colors < DrawnColors || over is not null)
                {
                    return false;
                }

                window.ToFile(picture);
                return true;
            },
            TimeSpan.FromSeconds(120)).Result;

        taken.ShouldBeTrue($"the view was never drawn, or never alone: {colors} colors, over it {over ?? "nothing"}");
        TestContext.AddTestAttachment(picture);

        if (Updating)
        {
            // JPEG, a seventh of the size: each release's stay in the repository's history.
            using Bitmap kept = new(picture);
            kept.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "docs", "images")).FullName, name + ".jpg"), ImageFormat.Jpeg);
        }
    }

    /// <summary>Another program's window that shows in a part of the screen, or null: a message of Windows' own, another kept over the rest.</summary>
    private static string? Over(ViewerApplication viewer, Rectangle place)
    {
        const int Step = 24;
        int ours = viewer.Window.Properties.ProcessId.Value;

        for (int y = place.Top; y < place.Bottom; y += Step)
        {
            for (int x = place.Left; x < place.Right; x += Step)
            {
                _ = GetWindowThreadProcessId(WindowFromPoint(new Point(x, y)), out int owner);

                if (owner != ours)
                {
                    return $"process {owner} at {x},{y}";
                }
            }
        }

        return null;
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

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr WindowFromPoint(Point at);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Edges value, int size);
}
