using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>The flash over the screen of each `env_explosion`: `CExplosionOverlay` (`c_te_explosion.cpp:180-203`, `:262-278`), drawn by `CWarpOverlay::Draw` (`warp_overlay.cpp:23-96`; B1074).</summary>
/// <remarks>
/// <code>
/// Update, before each draw:  life += frametime;  gone from 0.1 s on;  color = (1, 0.9, 0.7) * ( 1 - life / 0.1 );  size += 16 * frametime
/// Draw:  nothing 40 degrees or more off the view;  from there to straight ahead its size goes from 150 to 70 times its own and its color from none to all
/// </code>
/// A function of the ticks since the blast, so a seek into it finds it as it was (D270). *Not built*: a monitor's view, which would age it once
/// more a frame, as <see cref="LightGlows"/> says of its own.
/// </remarks>
public sealed class BlastFlashes
{
    /// <summary>`sun/overlay` (`warp_overlay.cpp:17`), the client's own precache for every map.</summary>
    public const string Material = "sun/overlay.vmt";

    /// <summary>`flTotalLifetime`.</summary>
    private const float Lifetime = 0.1f;

    /// <summary>`g_flOverlayRange`, `cos( DEG2RAD( 40 ) )`.</summary>
    private static readonly float Range = MathF.Cos(float.DegreesToRadians(40f));

    private readonly List<ParticleBatch> _batches = [];
    private readonly List<(int Index, SceneBlast Blast)> _now = [];

    /// <summary>The flashes a view shows.</summary>
    /// <param name="blasts">Every blast fired, in fire order; null for none.</param>
    /// <param name="tick">The tick shown.</param>
    /// <param name="interval">How long a tick is.</param>
    /// <param name="eye">The view origin.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="sprite">`sun/overlay`, or null where the game is not installed.</param>
    /// <param name="visible">`PixelVisibility_FractionVisible`.</param>
    /// <returns>A batch for each drawn; the list is reused.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="visible"/> is null.</exception>
    public IReadOnlyList<ParticleBatch> Build(
        IReadOnlyList<SceneBlast>? blasts, int tick, float interval, Vector3 eye, Vector3 forward, EngineSprite? sprite, Func<GlowQuery, float> visible)
    {
        ArgumentNullException.ThrowIfNull(visible);

        _batches.Clear();

        if (blasts is not { Count: > 0 } || sprite is not { } material || interval <= 0f)
        {
            return _batches;
        }

        TickWindow.Between(blasts, static blast => blast.Tick, tick - (int)(Lifetime / interval), tick, _now);

        foreach ((int index, SceneBlast blast) in _now)
        {
            float life = (tick - blast.Tick + 1) * interval;

            if (blast.Water is not null || (blast.Flags & BlastLimits.NoFireball) != 0 || life >= Lifetime)
            {
                continue;
            }

            Vector3 at = new(blast.Position.X, blast.Position.Y, blast.Position.Z);
            Vector3 toGlow = SunGlow.Normalize(at - eye);
            float ahead = (Vector3.Dot(toGlow, forward) - Range) / (1f - Range);

            if (ahead <= 0f)
            {
                continue;
            }

            (float across, float along) = (0.05f + (16f * life), 0.025f + (16f * life));

            // `CalcGlowAspect` as it is first asked: `CPixelVisSet::Init` keeps that shape for as long as the flash lasts (`c_pixel_visibility.cpp:738-759`).
            float obstruction = visible(new GlowQuery(FirstKey - index, at, ProxyRadius, (0.05f + (16f * interval)) / (0.025f + (16f * interval))));

            if (obstruction <= 0f)
            {
                continue;
            }

            float grown = 150f + ((70f - 150f) * MathF.Min(ahead, 1f));
            Vector3 color = new Vector3(1f, 0.9f, 0.7f) * ((1f - (life / Lifetime)) * MathF.Min(ahead, 1f) * obstruction);

            // Its picture stands on its head beside a glow's: the engine gives the upper corners the lower edge.
            SunGlow.Add(_batches, eye, toGlow, (grown * across, -grown * along), color, material, 1f);
        }

        return _batches;
    }

    /// <summary>`CGlowOverlay`'s `m_flProxyRadius`.</summary>
    private const float ProxyRadius = 2f;

    /// <summary>The queries' keys, below every sun's (<see cref="SunGlow.GlowKey"/>).</summary>
    private const int FirstKey = -1_000_000;
}
