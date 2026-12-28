using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Ticks where a point-of-view demo's recorder looks at an explosion or at a player burning, invulnerable or crit-boosted (B1023).</summary>
/// <remarks>
/// For choosing a tick to film in TF2 and here, whose cameras are then the same; not a measurement. In view is by direction and distance from
/// a standing eye alone, so a wall can stand between. The recorder's own crit boost is listed whatever he looks at: it is on his weapon. The
/// control is each kind's count before the view is asked: an entity's boost within ten seconds is one.
/// <code>
///   seen-effects Demo1_117000_HeavyKritz 700
/// </code>
/// </remarks>
public sealed class SeenEffectsProbe : IProbe
{
    /// <summary>The cosine of the widest angle off the middle counted as in view.</summary>
    private const float Middle = 0.9f;

    private const float StandingEye = 68f;

    private readonly SortedDictionary<string, HashSet<(int, int)>> _all = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, int), int> _last = [];

    /// <inheritdoc/>
    public string Name => "seen-effects";

    /// <inheritdoc/>
    public string Summary => "ticks a POV demo's recorder looks at an explosion, a kill streak's glowing eyes or a burning, invulnerable or crit-boosted player: seen-effects <demo> [distance=700] [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        float reach = arguments.Count > 1 ? float.Parse(arguments[1], CultureInfo.InvariantCulture) : 700f;
        int to = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : int.MaxValue;
        List<ScenePlayer> players = [];
        int explosions = 0, made = 0;
        List<int> glows = [];

        // With the install, which a kill streak's effect is named by.
        if (OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            return;
        }

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            int tick = host.PlaybackTick;

            if (tick > to)
            {
                break;
            }

            players.Clear();
            host.PlayersInto(players);
            ScenePlayer recorder = players.Find(player => player.EntityIndex == host.Entities?.LocalPlayer);

            for (IReadOnlyList<SceneExplosion> all = host.Effects.Explosions.All; explosions < all.Count; explosions++)
            {
                SceneExplosion one = all[explosions];
                Saw(output, tick, $"explosion of weapon {one.WeaponId}", explosions, Seen(recorder, new Vector3(one.X, one.Y, one.Z), reach));
            }

            // A kill streak's eyes (B1056), from the front alone.
            if (host.Entities?.Particles is { } particles)
            {
                for (; made < particles.Created.Count; made++)
                {
                    if (particles.Created[made].EyeGlow)
                    {
                        glows.Add(made);
                    }
                }

                glows.RemoveAll(glow => particles.CreatedStops[glow] is not null);

                foreach (SceneEffectDispatch glow in glows.Select(glow => particles.Created[glow]))
                {
                    ScenePlayer his = players.Find(player => player.EntityIndex == glow.Entity);
                    Vector3 eyes = new(his.X, his.Y, his.Z + StandingEye);
                    bool faces = Seen(his, new Vector3(recorder.X, recorder.Y, recorder.Z + StandingEye), reach) is not null;
                    Saw(output, tick, $"eyes {glow.System}", glow.Entity, faces ? Seen(recorder, eyes, reach) : null);
                }
            }

            foreach (ScenePlayer player in players.Where(static player => player.IsAlive))
            {
                bool own = player.EntityIndex == recorder.EntityIndex;
                float? seen = own ? 0f : Seen(recorder, new Vector3(player.X, player.Y, player.Z + 45f), reach);

                foreach ((int condition, string what) in (ReadOnlySpan<(int, string)>)
                    [(PlayerConditions.Burning, "burning"), (PlayerConditions.Invulnerable, "invulnerable"), (PlayerConditions.CritBoosted, "crit-boosted")])
                {
                    if (player.Conditions.Has(condition))
                    {
                        Saw(output, tick, own ? $"recorder {what}" : what, player.EntityIndex, seen);
                    }
                }
            }
        }

        foreach ((string what, HashSet<(int, int)> some) in _all)
        {
            output.WriteLine($"{some.Count,6}  {what}, in view or not");
        }
    }

    private void Saw(TextWriter output, int tick, string what, int whose, float? away)
    {
        if (!_all.TryGetValue(what, out HashSet<(int, int)>? some))
        {
            _all[what] = some = [];
        }

        some.Add((whose, tick / 660));

        if (away is not { } distance)
        {
            return;
        }

        if (!_last.TryGetValue((what, whose), out int before) || tick - before >= 66)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{what} tick {tick} of {whose} at {distance:0}"));
        }

        _last[(what, whose)] = tick;
    }

    /// <summary>How far a point is from the recorder's eye, or null out of his view.</summary>
    private static float? Seen(ScenePlayer recorder,Vector3 at, float reach)
    {
        if (recorder is not { IsAlive: true, EyePitch: { } pitch, EyeYaw: { } yaw })
        {
            return null;
        }

        (float sp, float cp) = MathF.SinCos(pitch * (MathF.PI / 180f));
        (float sy, float cy) = MathF.SinCos(yaw * (MathF.PI / 180f));
        Vector3 away = at - new Vector3(recorder.X, recorder.Y, recorder.Z + StandingEye);

        return away.Length() <= reach && Vector3.Dot(Vector3.Normalize(away), new Vector3(cp * cy, cp * sy, -sp)) >= Middle ? away.Length() : null;
    }
}
