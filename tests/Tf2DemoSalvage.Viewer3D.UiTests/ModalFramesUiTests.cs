using System;
using System.Runtime.InteropServices;

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>Frames go on in the real window while Windows runs a loop of its own over it (B1020): its move, its own menu, a file dialog.</summary>
/// <remarks>
/// `ModalFramesTests` has the timer; this has `MainForm`'s use of it, which needs a device. The loops are the system's own, begun by a posted
/// `WM_SYSCOMMAND` and ended by a posted `WM_CANCELMODE`, so nothing takes the mouse or the foreground.
/// </remarks>
public sealed partial class ModalFramesUiTests
{
    private const uint WmSysCommand = 0x0112;

    /// <summary>Ends a move, a resize or a menu, whichever runs.</summary>
    private const uint WmCancelMode = 0x001F;

    private const int ScSize = 0xF000;

    private const int ScMove = 0xF010;

    private const int ScKeyMenu = 0xF100;

    private const uint GuiInMoveSize = 0x2;

    private const uint GuiInMenuMode = 0x4 | 0x8 | 0x10;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [TestCase(ScMove, 0, GuiInMoveSize)]
    [TestCase(ScSize, 0, GuiInMoveSize)]
    [TestCase(ScKeyMenu, ' ', GuiInMenuMode)]
    public void Frames_WhileWindowsRunsItsOwnLoop_GoOn(int command, int key, uint within)
    {
        ViewerApplication viewer = ViewerSession.App;
        IntPtr window = viewer.Window.Properties.NativeWindowHandle.Value;
        uint thread = GetWindowThreadProcessId(window, out _);

        // Tried against GitHub's red runs and no cure (B1085): the guess was that a command posted while the loop before this one is still being
        // left is dropped. Kept, since two reports later that loop is surely left.
        PausedSoundUiTests.AfterTwoReports(viewer);
        int began = viewer.Count(MainForm.OwnLoopBegan);
        int ended = viewer.Count(MainForm.OwnLoopEnded);

        // Sent and not posted, as Windows itself sends it from a drag of the bar: a posted one can be taken off the queue by a wait of COM's, which the
        // viewer's thread is in while it answers this very automation (B1085).
        SendNotifyMessage(window, WmSysCommand, command, key).ShouldBeTrue();

        try
        {
            // B1085: what the viewer was told and what Windows says are both in the message, since only GitHub's machine fails here.
            bool begun = Retry.WhileFalse(() => (LoopOf(thread) & within) != 0, Timeout, ViewerSession.PollInterval).Success;

            if (!begun)
            {
                Assert.Fail(
                    $"the loop never began, so frames going on would prove nothing. Viewer: {viewer.Count(MainForm.OwnLoopBegan) - began} began, " +
                    $"{viewer.Count(MainForm.OwnLoopEnded) - ended} ended. Windows: flags {LoopOf(thread):X}. " +
                    $"Told: window {window:X} \"{viewer.Window.Name}\" of {viewer.Window.ClassName}, now {viewer.Window.Properties.NativeWindowHandle.Value:X}. The viewer's last words:" +
                    $"{Environment.NewLine}{string.Join(Environment.NewLine, viewer.Tail(20))}");
            }

            PausedSoundUiTests.AfterTwoReports(viewer);

            (LoopOf(thread) & within).ShouldNotBe(0u, "the loop ended by itself, so those frames were the idle loop's");
        }
        finally
        {
            // Not Escape: one key goes to a popup or to the bar it hangs on, and closes that alone.
            SendNotifyMessage(window, WmCancelMode, 0, 0);
            Retry.WhileTrue(() => (LoopOf(thread) & within) != 0, Timeout, ViewerSession.PollInterval, throwOnTimeout: true);
        }
    }

    [Test]
    public void Frames_WhileAFileDialogIsOpen_GoOn()
    {
        ViewerApplication viewer = ViewerSession.App;
        viewer.Activate(MainForm.OpenButtonId);
        AutomationElement dialog = Retry.WhileNull(() => Dialog(viewer), Timeout, ViewerSession.PollInterval, ignoreException: true)
            .Result.ShouldNotBeNull("the dialog never opened");

        try
        {
            PausedSoundUiTests.AfterTwoReports(viewer);
            Dialog(viewer).ShouldNotBeNull("it closed by itself");
        }
        finally
        {
            dialog.Patterns.Window.Pattern.Close();
            Retry.WhileNotNull(() => Dialog(viewer), Timeout, ViewerSession.PollInterval, throwOnTimeout: true, ignoreException: true);

            // The dialog is gone a moment before its owner takes messages again, and a command posted in between is dropped.
            Retry.WhileFalse(() => viewer.Window.IsEnabled, Timeout, ViewerSession.PollInterval, throwOnTimeout: true);
        }
    }

    private static AutomationElement? Dialog(ViewerApplication viewer) =>
        viewer.Window.FindFirstChild(search => search.ByClassName("#32770").And(search.ByControlType(ControlType.Window)));

    /// <summary>What loop a thread is in, as Windows says.</summary>
    private static uint LoopOf(uint thread)
    {
        GuiThread info = new() { Size = Marshal.SizeOf<GuiThread>() };

        return GetGUIThreadInfo(thread, ref info) ? info.Flags : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread
    {
        public int Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll", EntryPoint = "SendNotifyMessageW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SendNotifyMessage(IntPtr window, uint message, nint first, nint second);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint thread, ref GuiThread info);
}
