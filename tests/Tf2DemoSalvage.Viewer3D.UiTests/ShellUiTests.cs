using System;
using System.IO;

using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;
using FlaUI.Core.Tools;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>
/// Drives the real viewer through UI Automation.
/// </summary>
/// <remarks>
/// **These launch the application and take over a desktop**, so they are excluded from the normal
/// test run and must go through <c>run-exclusive.ps1</c>. Two agents driving one desktop is not a
/// slow test, it is a click delivered into somebody else's window.
///
/// **One application for the whole fixture**, which NUnit's default lifetime gives for free.
/// Launching the viewer is the expensive part - a device, a swap chain and a window - and paying
/// it per test would dominate the runtime for no isolation gain, since nothing here mutates state
/// another test reads.
///
/// What these prove that the unit tests cannot: that the shell actually starts, that a Direct3D
/// device is created against a real adapter, and that the automation ids survive into the live UIA
/// tree. A form constructed in memory demonstrates none of those.
/// </remarks>
[TestFixture]
public sealed class ShellUiTests
{
    /// <summary>The one viewer this assembly runs, with its demo already open.</summary>
    private static ViewerApplication _viewer => ViewerSession.App;

    /// <summary>The line `MainForm` logs on each entry into full screen (`MainForm.cs`, "full screen: " + the foreground).</summary>
    private const string FullScreenToggled = "[render] full screen: foreground";

    // **A test that the Direct3D device comes up used to live here** and asserted the status bar
    // read exactly "Direct3D ready.". It was removed rather than repaired. The claim is now made by
    // every test in this assembly and made better: they all share one viewer with a map open, and
    // ViewportPictureUiTests reads the actual swap chain back and counts lit pixels. A device that
    // failed to create takes the whole assembly down long before any string is compared.
    //
    // Its assertion had also stopped meaning what it said. The status bar is a live readout, so
    // once a demo is loaded it has moved on to reporting that — the test was failing against a
    // viewer that was working, which is the one outcome worse than no test at all.

    [TearDown]
    public void ReturnToWindowed()
    {
        // **A shared fixture needs its state put back, and full screen is the state that leaks.**
        // One application instance serves every test here, so a test that ends full screen hands
        // the next one a window already the size of the screen. That test then reads 1920 as its
        // "windowed" width, presses F11, waits for the viewport to GROW, and times out after ten
        // seconds - a failure attributed to the wrong test and looking exactly like flake.
        //
        // Observed for real: the suite failed once and passed on the next run with no change.
        // Retrying would have buried it.
        _viewer.RestoreWindow(_found);
    }

    private System.Drawing.Rectangle _found;

    [SetUp]
    public void RememberTheWindow() => _found = _viewer.Window.BoundingRectangle;

    [Test]
    public void Shell_EveryControl_IsReachableByAutomation()
    {
        // The ids are the contract between the application and every test that will ever drive
        // it. Checked in the LIVE tree rather than on a constructed form: a control can carry a
        // Name in code and still not surface as an AutomationId if it never gets a window handle.
        _viewer.Exists("Viewport").ShouldBeTrue("the Direct3D viewport is missing");
        _viewer.Exists("Playlist").ShouldBeTrue("the playlist is missing");
        _viewer.Exists("OpenButton").ShouldBeTrue("the Open button is missing");
        _viewer.Exists("OpenFolderButton").ShouldBeTrue("the Open folder button is missing");
        _viewer.Exists("PlayPauseButton").ShouldBeTrue("the play button is missing");
        _viewer.Exists("ScrubBar").ShouldBeTrue("the scrub bar is missing");
    }

    [Test]
    public void Shell_ActionRow_SitsBelowThePlaybackControls()
    {
        // Asked for explicitly: the action buttons are operations on the demo as a whole, the
        // transport is about the moment being watched, so the actions belong underneath.
        //
        // Only checkable on a real window. WinForms docking order is decided at layout time, and
        // a form that was never shown has no layout - so this cannot be a unit test, and the
        // first attempt at the ordering shipped upside down for exactly that reason.
        // Checked AFTER a full-screen round trip, deliberately. Leaving full screen re-adds the
        // transport bar to the form, and a plain Add appends it - which flipped the docking order
        // against the action row and left the buttons above the play bar for the rest of the
        // session. Asserting only on a freshly launched window would have missed it entirely.
        // Relative to the window's own starting width, not to pixel constants: these run at CI's
        // 754x512 as well as on a developer's screen, and a hard-coded 1000 would be wrong on one
        // of them.
        // **Found once, polled by property** — `Find` walks the whole UIA tree, and one walk under a
        // slow frame outlasts UIA's 2 s timeout (see TransportUiTests' speed readout, 395ae0f6).
        AutomationElement viewport = _viewer.Find("Viewport");
        int beforeFullScreen = viewport.BoundingRectangle.Width;

        _viewer.PressRealKey(VirtualKeyShort.F11); // real key: the binding reaching the window is the subject
        Retry.WhileFalse(
            () => viewport.BoundingRectangle.Width > beforeFullScreen,
            TimeSpan.FromSeconds(10));

        _viewer.PressRealKey(VirtualKeyShort.ESCAPE); // real key: full screen hides the menu, so no pattern can leave it
        Retry.WhileFalse(
            () => viewport.BoundingRectangle.Width == beforeFullScreen,
            TimeSpan.FromSeconds(10));

        int playTop = _viewer.Find("PlayPauseButton").BoundingRectangle.Top;
        int openTop = _viewer.Find("OpenButton").BoundingRectangle.Top;

        ViewerApplication.Log($"play button top={playTop}, open button top={openTop}");

        openTop.ShouldBeGreaterThan(
            playTop, "the action row should sit below the playback controls");
    }

    [Test]
    public void Shell_FullScreenThenEscape_HidesThenRestoresTheChrome()
    {
        // The full-screen transition is the one piece of this shell that unit tests can only
        // approximate: they assert where controls live, not whether the window actually resizes
        // or whether the key even reaches the form past a focused viewport panel.
        // **No focus, and no synthesized input.** This used to focus the window and press F11,
        // because synthesized keys go to the FOREGROUND window and the launched viewer is not
        // necessarily it. That is true, and it is the reason not to use them at all: a test that
        // needs the foreground is a test that fights the person at the machine for it, and twice
        // here the keystrokes went into a browser. Invoking the menu item through UIA needs no
        // focus, no window ordering and no real input.
        //
        // Escape's binding is not covered here any more, and does not need to be: FullScreenTests
        // exercises ProcessCmdKey directly, without a display, which is a better place to ask
        // whether a key is handled than a launched application is.

        AutomationElement viewport = _viewer.Find("Viewport");
        int windowedWidth = viewport.BoundingRectangle.Width;

        TestContext.Out.WriteLine($"windowed viewport width: {windowedWidth}");

        // Type, not Press: FlaUI's Press holds the key DOWN and never releases it, so a shortcut
        // that fires on the complete keystroke never sees one.
        _viewer.PressRealKey(VirtualKeyShort.F11); // real key: the binding reaching the window is the subject
        Retry.WhileFalse(
            () => viewport.BoundingRectangle.Width > windowedWidth,
            TimeSpan.FromSeconds(10));

        TestContext.Out.WriteLine(
            $"after F11: {viewport.BoundingRectangle.Width}");

        viewport.BoundingRectangle.Width
            .ShouldBeGreaterThan(windowedWidth, "the viewport did not grow on entering full screen");


        // Escape, not F11, so the second binding is covered too - it is the one a user reaches
        // for by habit and the one most likely to be missed by a form-level key handler.
        _viewer.PressRealKey(VirtualKeyShort.ESCAPE); // real key: full screen hides the menu, so no pattern can leave it

        Retry.WhileFalse(
            () => Math.Abs(viewport.BoundingRectangle.Width - windowedWidth) < 2,
            TimeSpan.FromSeconds(10));

        TestContext.Out.WriteLine(
            $"after Escape: {viewport.BoundingRectangle.Width}");

        // Exactly the width it started at. An earlier version allowed two pixels of slack and
        // would have passed against a real defect: leaving full screen restored the border style
        // but not the bounds, so the client area came back 16 pixels narrower - and lost another
        // 16 on every toggle. A tolerance chosen to "avoid flake" hides exactly that.
        viewport.BoundingRectangle.Width
            .ShouldBe(windowedWidth, "Escape did not restore the original window size");
    }

    [Test]
    public void FullScreen_PressingF11_CoversTheWholeScreenAndDropsTheSidebar()
    {
        // Two defects found by looking at it, neither visible without a real window.
        //
        // **The taskbar stayed on top.** Full screen was a borderless MAXIMISED window, and a
        // maximised window is sized to the work area - the screen minus the taskbar - so it was a
        // big window rather than a full screen one.
        //
        // **The playlist's panel stayed docked.** The code hid the playlist and the search box
        // after those two moved inside a container, so 280 pixels of empty panel kept its place
        // and the viewport came out that much narrower.

        System.Drawing.Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        AutomationElement viewportElement = _viewer.Find("Viewport");
        int windowedWidth = viewportElement.BoundingRectangle.Width;

        // B773: the viewer logs each toggle into full screen with the foreground it found. Counted before the press and
        // again on a miss, so a failure says whether the key arrived (a toggle logged, the window misread) or not.
        int togglesBefore = _viewer.Count(FullScreenToggled);

        _viewer.PressRealKey(VirtualKeyShort.F11); // real key: the binding reaching the window is the subject
        bool widened = Retry.WhileFalse(
            () => viewportElement.BoundingRectangle.Width > windowedWidth,
            TimeSpan.FromSeconds(10)).Result;

        System.Drawing.Rectangle window = _viewer.Window.BoundingRectangle;
        System.Drawing.Rectangle viewport = viewportElement.BoundingRectangle;

        ViewerApplication.Log(
            $"screen={screen.Width}x{screen.Height} window={window.Width}x{window.Height} " +
            $"viewport={viewport.Width}x{viewport.Height}");

        // Logged on a pass too, which is the control: a pass must read one toggle, or the counter cannot see one.
        ViewerApplication.Log(
            $"B773: F11 {(widened ? "widened" : "did NOT widen")} the viewport within 10 s; the viewer logged " +
            $"{_viewer.Count(FullScreenToggled) - togglesBefore} toggle(s) into full screen since the press; in front now: " +
            ForegroundWindow.Read().Describe());

        window.Width.ShouldBe(screen.Width, "the window does not span the screen");
        window.Height.ShouldBe(screen.Height, "the window does not cover the taskbar");

        // The viewport takes the full width, which is the observable form of "no empty panel is
        // still docked". Asserting the panel's Visible would prove nothing - see the unit tests.
        viewport.Width.ShouldBe(screen.Width, "something is still docked beside the viewport");
        viewport.Height.ShouldBe(screen.Height, "something is still docked above or below the viewport");

        _viewer.PressRealKey(VirtualKeyShort.ESCAPE); // real key: full screen hides the menu, so no pattern can leave it
        Retry.WhileFalse(
            () => Math.Abs(viewportElement.BoundingRectangle.Width - windowedWidth) < 2,
            TimeSpan.FromSeconds(10));
    }

    // **A type-ahead test lived here briefly and moved to `FirstPersonUiTests`** (B216). It asserted
    // that `SPACE` with the playlist focused does NOT switch camera mode, and it could never pass in
    // this fixture: this assembly's shell session opens no demo, so there is no recorded camera to
    // switch to and the CONTROL arm — the same key at the viewport, which must work — failed on
    // every run. The subject was fine; the fixture could not express it.
    //
    // **Also tried and abandoned here: driving `Ctrl+R` at the form.** Neither
    // `Keyboard.TypeSimultaneously` nor an explicit `Press`/`Type`/`Release` produced a keystroke
    // `ProcessCmdKey` ever saw as a combination, and a control at the viewport failed identically —
    // which is the only reason it was distinguishable from a real defect. Unsolved; the
    // command-modifier flag keeps unit coverage in `WidgetKeysTests`. See `ViewerApplication`.
}

