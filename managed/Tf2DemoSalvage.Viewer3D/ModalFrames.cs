using System;
using System.Windows.Forms;

namespace Tf2DemoSalvage.Viewer3D;

/// <summary>Draws frames while Windows runs a message loop of its own over the window, in which <see cref="Application.Idle"/> is not raised (B1020).</summary>
/// <remarks>
/// A window held by its title bar or its edge is moved in such a loop, its own menu (Alt+Space, or a right click on the title bar) and a file dialog run
/// one. Without this the demo stands still in each. A timer draws there and nowhere else: beside the idle loop it would only be in its way.
/// One frame a tick, about sixty a second, and the time between is the loop's own.
/// </remarks>
internal sealed class ModalFrames : IDisposable
{
    private readonly Timer _timer = new() { Interval = 1 };

    private readonly MenuLoop _menu;

    /// <summary>Loops running now: a dialog can be moved while it is over the window.</summary>
    private int _loops;

    private readonly Action<bool>? _changed;

    /// <summary>Watches a window for being moved, and for its menu.</summary>
    /// <param name="window">The window.</param>
    /// <param name="draw">Draws one frame.</param>
    /// <param name="changed">Told when such a loop has begun, and when the last has ended; null for nobody.</param>
    public ModalFrames(Form window, Action draw, Action<bool>? changed = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        _changed = changed;

        _timer.Tick += (_, _) =>
        {
            // Off while it draws, and left off by one that throws: the error dialog runs a loop too, and a tick there would raise another over it.
            _timer.Stop();
            draw();

            if (_loops > 0)
            {
                _timer.Start();
            }
        };

        window.ResizeBegin += (_, _) => Begin();
        window.ResizeEnd += (_, _) => End();
        _menu = new MenuLoop(window, Begin, End);
    }

    /// <summary>Shows a dialog with frames going on behind it.</summary>
    /// <param name="show">Shows it, and returns when it closes.</param>
    /// <returns>What it answered.</returns>
    public DialogResult Over(Func<DialogResult> show)
    {
        ArgumentNullException.ThrowIfNull(show);
        Begin();

        try
        {
            return show();
        }
        finally
        {
            End();
        }
    }

    private void Begin()
    {
        _loops++;
        _timer.Start();

        if (_loops == 1)
        {
            _changed?.Invoke(true);
        }
    }

    private void End()
    {
        if (_loops == 0)
        {
            return;
        }

        _loops--;

        if (_loops == 0)
        {
            _timer.Stop();
            _changed?.Invoke(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _menu.ReleaseHandle();
        _timer.Dispose();
    }

    /// <summary>Hears the window's own menu open and close, which WinForms raises no event for.</summary>
    private sealed class MenuLoop : NativeWindow
    {
        private const int WmEnterMenuLoop = 0x0211;

        private const int WmExitMenuLoop = 0x0212;

        private readonly Action _begin;
        private readonly Action _end;

        public MenuLoop(Form window, Action begin, Action end)
        {
            _begin = begin;
            _end = end;

            if (window.IsHandleCreated)
            {
                AssignHandle(window.Handle);
            }

            // Again for each handle: a window is made anew for a change of style.
            window.HandleCreated += (_, _) => AssignHandle(window.Handle);
            window.HandleDestroyed += (_, _) => ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmEnterMenuLoop)
            {
                _begin();
            }
            else if (m.Msg == WmExitMenuLoop)
            {
                _end();
            }

            base.WndProc(ref m);
        }
    }
}
