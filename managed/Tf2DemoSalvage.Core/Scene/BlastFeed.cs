using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`TE_EXPLFLAG_*` (`tempentity.h:13-21`), those the client's effect asks.</summary>
[Flags]
public enum BlastLimits
{
    /// <summary>All of it.</summary>
    None = 0,

    /// <summary>`TE_EXPLFLAG_NOSOUND`.</summary>
    NoSound = 0x4,

    /// <summary>`TE_EXPLFLAG_NOPARTICLES`: no sparks and no flecks; in water no bubbles.</summary>
    NoParticles = 0x8,

    /// <summary>`TE_EXPLFLAG_NOFIREBALL`: no fire, no smoke and no flash; in water no column.</summary>
    NoFireball = 0x40,

    /// <summary>`TE_EXPLFLAG_NOFIREBALLSMOKE`: fire without smoke.</summary>
    NoFireballSmoke = 0x80,
}

/// <summary>One `CTEExplosion`: a map's `env_explosion`, or a prop or a breakable that explodes; no weapon's (B1074).</summary>
/// <param name="Tick">The tick it fires on.</param>
/// <param name="Position">`m_vecOrigin`.</param>
/// <param name="Radius">`m_nRadius`.</param>
/// <param name="Magnitude">`m_nMagnitude`.</param>
/// <param name="Scale">`m_fScale`, which is only asked whether it is zero.</param>
/// <param name="Flags">`m_nFlags`.</param>
public readonly record struct SceneBlast(
    int Tick, (float X, float Y, float Z) Position, int Radius, int Magnitude, float Scale, BlastLimits Flags)
{
    /// <summary>`CTEExplosion`.</summary>
    public const string EventClassName = "CTEExplosion";

    /// <summary>`MAX_WATER_SURFACE_DISTANCE` (`fx_explosion.cpp:917`).</summary>
    public const float DeepestWater = 512f;

    /// <summary>
    /// `C_WaterExplosionEffect::Create`'s surface straight over it and how far (`fx_explosion.cpp:922-963`), for one in water as it fired
    /// (`c_te_explosion.cpp:257`); null in the dry. With no surface within 512 units it is the blast's own place, that deep.
    /// </summary>
    public ((float X, float Y, float Z) Surface, float Depth)? Water { get; init; }

    /// <summary>Its place among all the demo's temp entities (B505).</summary>
    public int TempEntity { get; init; }

    /// <summary>
    /// The drawn tick of the frame before the one it fired in, and of that one: what is drawn of it adds its own frame's time first
    /// (`c_te_explosion.cpp:180-182`). The tick it fired on and the next where no frame said.
    /// </summary>
    public (double From, double Drawn) Frame { get; init; } = (Tick, Tick + 1d);

    /// <summary>`GetForceDirection`, away from what stood round it as it fired (`fx_explosion.cpp:785-815`); null where no map was there to ask.</summary>
    public (float X, float Y, float Z)? Away { get; init; }

    /// <summary>Reads a decoded one; an unsent field is zero, as the client's constructor leaves it (`c_te_explosion.cpp:139-155`).</summary>
    /// <param name="effect">The decoded effect.</param>
    /// <param name="tick">The tick it fires on.</param>
    /// <returns>The blast, dry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="effect"/> is null.</exception>
    public static SceneBlast Of(DecodedTempEntity effect, int tick)
    {
        ArgumentNullException.ThrowIfNull(effect);

        (float X, float Y, float Z) at = default;
        (int radius, int magnitude, int flags) = (0, 0, 0);
        float scale = 0f;

        foreach (DecodedProperty property in effect.State)
        {
            PropertyValue value = property.Value;

            switch (property.Definition.Property.Name)
            {
                case "m_vecOrigin[0]": at.X = value.AsFloat; break;
                case "m_vecOrigin[1]": at.Y = value.AsFloat; break;
                case "m_vecOrigin[2]": at.Z = value.AsFloat; break;
                case "m_nRadius": radius = (int)value.AsInt; break;
                case "m_nMagnitude": magnitude = (int)value.AsInt; break;
                case "m_fScale": scale = value.AsFloat; break;
                case "m_nFlags": flags = (int)value.AsInt; break;
                default: break;
            }
        }

        return new SceneBlast(tick, at, radius, magnitude, scale, (BlastLimits)flags);
    }

    /// <summary>Where water ends over a place in it.</summary>
    /// <param name="at">A place in water.</param>
    /// <param name="inWater">Whether a place is.</param>
    /// <returns>The surface and how far up it is.</returns>
    /// <remarks>
    /// The engine traces up and takes `fractionleftsolid`. *Interpolated*: found by asking places, a unit apart and then halved, which passes
    /// over a gap in the water thinner than a unit; and of water alone, where the trace's `MASK_WATER` stays in slime too.
    /// </remarks>
    public static ((float X, float Y, float Z) Surface, float Depth) SurfaceOver((float X, float Y, float Z) at, Func<float, float, float, bool> inWater)
    {
        ArgumentNullException.ThrowIfNull(inWater);

        float dry = 1f;

        while (dry <= DeepestWater && inWater(at.X, at.Y, at.Z + dry))
        {
            dry++;
        }

        if (dry > DeepestWater)
        {
            return (at, DeepestWater);
        }

        float wet = dry - 1f;

        while (dry - wet > 0.01f)
        {
            float middle = (wet + dry) * 0.5f;

            if (inWater(at.X, at.Y, at.Z + middle))
            {
                wet = middle;
            }
            else
            {
                dry = middle;
            }
        }

        return ((at.X, at.Y, at.Z + dry), dry);
    }
}

/// <summary>Every `CTEExplosion`, in fire order (B1074).</summary>
public sealed class BlastFeed
{
    private readonly ChunkedList<SceneBlast> _blasts = [];

    /// <summary>Every blast, in fire order.</summary>
    public IReadOnlyList<SceneBlast> All => _blasts;

    /// <summary>Takes one decoded temp entity if it is a blast.</summary>
    /// <param name="className">The class the effect's id resolved to.</param>
    /// <param name="effect">The decoded effect.</param>
    /// <param name="tick">The tick it fires on.</param>
    /// <param name="tempEntity">Its place among all the demo's temp entities.</param>
    /// <param name="inWater">Whether a place is in water right now, or null off a map.</param>
    /// <param name="frame">When the firing frame began and is drawn (<see cref="SceneBlast.Frame"/>), or null off the host.</param>
    /// <returns><c>true</c> when it was one and was recorded.</returns>
    public bool Record(
        string className, DecodedTempEntity effect, int tick, int tempEntity = 0, Func<float, float, float, bool>? inWater = null,
        (double From, double Drawn)? frame = null)
    {
        if (!string.Equals(className, SceneBlast.EventClassName, StringComparison.Ordinal))
        {
            return false;
        }

        SceneBlast blast = SceneBlast.Of(effect, tick) with { TempEntity = tempEntity };
        blast = blast with { Frame = frame ?? blast.Frame };
        (float x, float y, float z) = blast.Position;

        _blasts.Add(inWater?.Invoke(x, y, z) == true ? blast with { Water = SceneBlast.SurfaceOver(blast.Position, inWater) } : blast);

        return true;
    }

    /// <summary>Says which way the blast just recorded goes, found by who knows what stands round it, as it fires (<see cref="SceneBlast.Away"/>).</summary>
    /// <param name="away">The direction.</param>
    public void Turn((float X, float Y, float Z) away) => _blasts[^1] = _blasts[^1] with { Away = away };
}
