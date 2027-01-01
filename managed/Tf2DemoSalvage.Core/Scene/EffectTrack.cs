using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Where the client moved one effect's own point (`SetControlPoint( 0, … )`), tick by tick: a seek replays it along the same way (B1396).</summary>
public sealed class EffectTrack
{
    private readonly List<(int Tick, Vector3 At)> _stood = [];

    /// <summary>It is there from this tick on.</summary>
    /// <param name="tick">The tick, none before the last.</param>
    /// <param name="at">Where.</param>
    internal void Put(int tick, Vector3 at)
    {
        if (_stood.Count == 0 || _stood[^1].At != at)
        {
            _stood.Add((tick, at));
        }
    }

    /// <summary>Where it was on a tick: its first place before it was made.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The place; the map's origin for one never put.</returns>
    public Vector3 At(int tick)
    {
        for (int index = _stood.Count - 1; index > 0; index--)
        {
            if (_stood[index].Tick <= tick)
            {
                return _stood[index].At;
            }
        }

        return _stood.Count > 0 ? _stood[0].At : Vector3.Zero;
    }
}
