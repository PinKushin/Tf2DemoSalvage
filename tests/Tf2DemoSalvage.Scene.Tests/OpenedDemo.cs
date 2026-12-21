using System;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A synthetic demo opened as the viewer opens one: the demo player and what the presenters read from it.</summary>
internal static class OpenedDemo
{
    /// <summary>Two ticks of interpolation: far enough behind that a drawn place is not the one received.</summary>
    public static readonly ClientInterp TwoTicks = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    /// <summary>Opens a demo.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="entities">Makes the client's entity list; null for a bare one.</param>
    /// <param name="jumps">The transport's jump count; null plays every frame.</param>
    /// <param name="view">Whether the host gets the view half of `CDemoPlayer`, which hands the recorder his recorded eyes.</param>
    /// <returns>The demo, whose <see cref="DemoMoments.Playback"/> the caller disposes.</returns>
    public static DemoMoments Moments(byte[] demo, Func<ClientEntityList>? entities = null, Func<int>? jumps = null, bool view = false)
    {
        DemoPreRead read = DemoPreRead.Read(demo);
        return new(
            new DemoPlayback(
                SyntheticDemo.Synced(demo),
                SyntheticDemo.DefaultProtocol,
                TwoTicks,
                _ => entities?.Invoke() ?? new ClientEntityList(_ => false),
                snapshotSeconds: 0.25,
                view ? () => new DemoPlayer(read, read.Interpolation(TwoTicks)) : null),
            read)
        {
            Jumps = jumps,
        };
    }
}
