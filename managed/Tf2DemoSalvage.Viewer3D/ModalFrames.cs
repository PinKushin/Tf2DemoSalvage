using System;
using System.Windows.Forms;

namespace Tf2DemoSalvage.Viewer3D;

/// <summary>Draws frames while Windows runs a message loop of its own over the window, in which <see cref="Application.Idle"/> is not raised (B1020).</summary>
/// <remarks>
/// A window held by its title bar or its edge is moved in such a loop, and a file dialog runs one. Without this the demo stands still in both, and its
/// sound with it, since the frame paints it (D304). A timer draws there and nowhere else: beside the idle loop it would only be in its way.
/// </remarks>
internal sealed class ModalFrames : IDisposable
{
    private readonly Timer _timer = new() { Interval = 1 };

    /// <summary>Loops running now: a dialog can be moved while it is over the window.</summary>
    private int _loops;

    /// <summary>Watches a window for being moved.</summary>
    /// <param name="window">The window.</param>
    /// <param name="draw">Draws until a message waits, as the idle loop does.</param>
    public ModalFrames(Form window, Action draw)
    {
        ArgumentNullException.ThrowIfNull(window);

        _timer.Tick += (_, _) => draw();
        window.ResizeBegin += (_, _) => Begin();
        window.ResizeEnd += (_, _) => End();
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
    }

    private void End()
    {
        _loops = Math.Max(0, _loops - 1);

        if (_loops == 0)
        {
            _timer.Stop();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _timer.Dispose();
}
