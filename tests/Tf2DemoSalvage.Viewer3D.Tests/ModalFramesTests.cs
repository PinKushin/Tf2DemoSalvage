using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

using Tf2DemoSalvage.Viewer3D;

namespace Tf2DemoSalvage.Viewer3D.Tests;

/// <summary>Frames go on while Windows moves the window in a loop of its own, and while a dialog is over it (B1020).</summary>
/// <remarks>
/// The two messages Windows sends a window as that loop begins and ends, and not the loop, which would take the mouse and the focus from whoever is at
/// the machine. The window is never shown.
/// </remarks>
[TestFixture]
[Apartment(ApartmentState.STA)]
public sealed partial class ModalFramesTests
{
    private const int WmEnterSizeMove = 0x0231;

    private const int WmExitSizeMove = 0x0232;

    private const int WmEnterMenuLoop = 0x0211;

    private const int WmExitMenuLoop = 0x0212;

    /// <summary>While the window is moved or resized, and while its own menu is open (`WM_ENTERMENULOOP`), which are loops alike.</summary>
    [TestCase(WmEnterSizeMove, WmExitSizeMove)]
    [TestCase(WmEnterMenuLoop, WmExitMenuLoop)]
    public void Draw_WhileWindowsRunsALoopOfItsOwn_GoesOn(int enter, int exit)
    {
        using Form window = new();
        int drawn = 0;
        using ModalFrames frames = new(window, () => drawn++);
        Pump();
        drawn.ShouldBe(0, "the idle loop's");

        SendMessage(window.Handle, enter, IntPtr.Zero, IntPtr.Zero);
        Pump();
        drawn.ShouldBeGreaterThan(1);

        SendMessage(window.Handle, exit, IntPtr.Zero, IntPtr.Zero);
        int after = drawn;
        Pump();
        drawn.ShouldBe(after, "the idle loop's again");
    }

    /// <summary>
    /// A frame that throws is the last until the next loop begins: the error dialog it raises runs a loop of its own, and a tick inside that
    /// would raise another over it.
    /// </summary>
    [Test]
    public void Draw_AFrameThatThrows_IsNotFollowedByAnother()
    {
        using Form window = new();
        int drawn = 0;
        int raised = 0;
        using ModalFrames frames = new(window, () =>
        {
            drawn++;
            throw new InvalidOperationException("a frame failed");
        });

        // Where the viewer shows its dialog, whose loop is as this one.
        void Show(object sender, ThreadExceptionEventArgs failure)
        {
            raised++;
            Pump();
        }

        Application.ThreadException += Show;

        try
        {
            SendMessage(window.Handle, WmEnterSizeMove, IntPtr.Zero, IntPtr.Zero);
            Pump();
            Pump();
        }
        finally
        {
            Application.ThreadException -= Show;
        }

        (drawn, raised).ShouldBe((1, 1));
    }

    /// <summary>A dialog moved while it is over the window ends no frames before it closes, and whoever is told hears of both loops.</summary>
    [Test]
    public void Over_ADialog_DrawsUntilItCloses()
    {
        using Form window = new();
        int drawn = 0;
        List<(bool Began, int Running)> told = [];
        using ModalFrames frames = new(window, () => drawn++, (began, running) => told.Add((began, running)));

        frames.Over(() =>
        {
            SendMessage(window.Handle, WmEnterSizeMove, IntPtr.Zero, IntPtr.Zero);
            SendMessage(window.Handle, WmExitSizeMove, IntPtr.Zero, IntPtr.Zero);
            drawn = 0;
            Pump();

            return DialogResult.OK;
        }).ShouldBe(DialogResult.OK);

        drawn.ShouldBePositive();
        int after = drawn;
        Pump();
        drawn.ShouldBe(after);

        SendMessage(window.Handle, WmExitSizeMove, IntPtr.Zero, IntPtr.Zero);
        told.ShouldBe([(true, 1), (true, 2), (false, 1), (false, 0)], "and nothing for an end without a beginning");
    }

    /// <summary>A tenth of a second of messages, some timers' worth.</summary>
    private static void Pump()
    {
        for (long began = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(began).TotalSeconds < 0.1;)
        {
            Application.DoEvents();
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr SendMessage(IntPtr window, int message, IntPtr first, IntPtr second);
}
