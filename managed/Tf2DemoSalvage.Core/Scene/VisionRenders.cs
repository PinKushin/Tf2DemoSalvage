using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The playback side of the vision flags (B873 review 12d): one <see cref="VisionStep"/> over a recording's inputs,
/// rendered once per drawn frame, as `OnRenderStart` does (`cdll_client_int.cpp:2151`, `:2194`).
/// </summary>
/// <remarks>
/// **A render is open until the next one starts**: its `UpdateLocalPlayerVisionFlags` is computed when the frame is shown,
/// and its `OnDataChanged`s run when the next frame begins — before that frame's packets, as the engine's render precedes
/// the next `ReadPacket`. That lets a later show inside the SAME host frame (same read tick) replace the open render, which
/// the engine computes once after all of the host frame's loops; a replaced render leaves no cache fill behind.
/// </remarks>
internal sealed class VisionRenders
{
    private LocalVisionHistory? _history;

    private VisionStep? _step;

    /// <summary>How many commands the step has applied.</summary>
    private int _read;

    /// <summary>The read tick of the open render; null when none is open.</summary>
    private double? _open;

    /// <summary>Every render since the last reload: the commands it had read, the tick read before it, the tick it drew, its flags.</summary>
    private readonly List<(int Reads, double Read, double Tick, LocalVisionFlags Flags)> _log = [];

    /// <summary>
    /// What the last reload's loading plaque computed: its two `SCR_UpdateScreen` renders run before the reload, over the
    /// state the viewer left (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`; B873 review 11, item 9); null before any.
    /// </summary>
    public LocalVisionFlags? Plaque { get; private set; }

    /// <summary>One drawn frame's render.</summary>
    /// <param name="history">The recording.</param>
    /// <param name="frameRead">The tick read before the frame's packets; negative infinity for a jump from the file's start.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <returns>The render's flags.</returns>
    public LocalVisionFlags Frame(LocalVisionHistory history, double frameRead, double tick)
    {
        int target = history.ReadsThrough(tick);
        bool jump = double.IsNegativeInfinity(frameRead);

        // The read tick is carried unchanged through a host frame's shows, so it is compared bit for bit.
        if (!jump && _open is { } open && BitConverter.DoubleToInt64Bits(open) == BitConverter.DoubleToInt64Bits(frameRead)
            && target >= _read && ReferenceEquals(history, _history))
        {
            // The same host frame: its one render comes after every loop it reads.
            Advance(target);

            return Render(frameRead, tick, replace: true, frameRead);
        }

        int from = jump ? LocalVisionHistory.LoopStart(target, 0) : history.ReadsThrough(frameRead);

        if (_step is null || !ReferenceEquals(history, _history) || jump || from < _read)
        {
            Reload(history, from);
        }
        else
        {
            Close();

            // Commands a frame this playback never saw read: that frame's render.
            if (from > _read)
            {
                Loop(from);
            }
        }

        double read = jump ? history.TickOfRead(from) : frameRead;
        Advance(target);

        return Render(read, tick, replace: false, frameRead);
    }

    /// <summary>The flags of the render that read an update at a tick.</summary>
    /// <param name="updateTick">The update's tick.</param>
    /// <returns>The flags; null when no render read it.</returns>
    public LocalVisionFlags? PlayedBy(int updateTick)
    {
        int low = 0;
        int high = _log.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (_log[middle].Tick < updateTick)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low < _log.Count && _log[low].Read < updateTick ? _log[low].Flags : null;
    }

    /// <summary>The flags of the render after the loop that ended having read <paramref name="reads"/> commands; null when none did.</summary>
    /// <param name="reads">The commands read through the loop.</param>
    /// <returns>The flags, or null.</returns>
    public LocalVisionFlags? RenderedAt(int reads)
    {
        for (int at = _log.Count - 1; at >= 0; at--)
        {
            if (_log[at].Reads == reads)
            {
                return _log[at].Flags;
            }
        }

        return null;
    }

    /// <summary>
    /// A reload (`demo_gototick` backwards, `SkipToTick` `0x180074e10`, or a jump): the plaque renders over the old state,
    /// then the skip replays from the file's first command in read loops of 99, each one render.
    /// </summary>
    private void Reload(LocalVisionHistory history, int through)
    {
        if (_step is not null && ReferenceEquals(history, _history))
        {
            Close();
            Plaque = _step.Render();
        }
        else
        {
            Plaque = null;
        }

        _history = history;
        _step = history.NewStep();
        _read = 0;
        _open = null;
        _log.Clear();

        for (int end = LocalVisionHistory.SkipBatchCommands; end <= through; end += LocalVisionHistory.SkipBatchCommands)
        {
            Loop(end);
        }

        if (through % LocalVisionHistory.SkipBatchCommands != 0)
        {
            Loop(through);
        }
    }

    private void Loop(int end)
    {
        double read = _history!.TickOfRead(_read);
        Advance(end);
        Render(read, _history.TickOfRead(end), replace: false, read);
        Close();
    }

    private void Advance(int through)
    {
        for (; _read < through; _read++)
        {
            _history!.Apply(_step!, _read);
        }
    }

    /// <summary>Opens a render: `UpdateLocalPlayerVisionFlags` over what the step has read.</summary>
    /// <param name="read">The tick read before the render's packets, for <see cref="PlayedBy"/>.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="replace">Whether it replaces the open render of the same host frame.</param>
    /// <param name="frameRead">The frame's read tick, which a later show of the same host frame repeats.</param>
    private LocalVisionFlags Render(double read, double tick, bool replace, double frameRead)
    {
        LocalVisionFlags flags = _step!.Render();

        if (replace && _log.Count > 0)
        {
            _log[^1] = (_read, _log[^1].Read, tick, flags);
        }
        else
        {
            _log.Add((_read, read, tick, flags));
        }

        _open = frameRead;

        return flags;
    }

    /// <summary>The open render's `OnDataChanged`s (`:2194`), with the cache fills its computation made.</summary>
    private void Close()
    {
        if (_open is null)
        {
            return;
        }

        _step!.CommitRender();
        _step.DataChangedAll();
        _open = null;
    }
}
