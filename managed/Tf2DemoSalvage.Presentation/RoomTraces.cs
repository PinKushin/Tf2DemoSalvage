using System;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What TF2's room effect asks of a level and of the client in it (B1020).</summary>
internal static class RoomTraces
{
    /// <summary>`CONTENTS_SOLID`, all that stops a ray the first time it is cast.</summary>
    private const int Solid = 1;

    /// <summary>`MASK_WATER`: `CONTENTS_WATER | CONTENTS_MOVEABLE | CONTENTS_SLIME` (`bspflags.h`).</summary>
    private const int Water = 0x4030;

    /// <summary>`WL_Eyes`.</summary>
    private const int ToTheEyes = 3;

    /// <summary>A surface that says nothing gives half of a sound back (<c>I:0x180023b90</c>).</summary>
    private const float Unsaid = 0.5f;

    /// <summary>A level's lines for the walk: `CTraceFilterWorldOnly`, and `CTraceFilterDAS`, which takes static props and no entity.</summary>
    /// <param name="level">The level.</param>
    /// <param name="surfaces">What a trace's surface is, or null where the map was read without a demo.</param>
    /// <param name="properties">The game's surface properties.</param>
    /// <returns>The trace.</returns>
    public static RoomTrace Of(MapLevel level, ImpactDecals? surfaces, VphysicsSurfaceProps properties)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(properties);

        return (from, to, props) =>
        {
            (float, float, float) start = (from.X, from.Y, from.Z);
            (float, float, float) end = (to.X, to.Y, to.Z);
            BspTrace met = props
                ? level.Trace(start, end, default, SoundObscurance.Mask, [])
                : level.TraceBrushOnly(start, end, 0f, Solid);

            bool sky = met.Texinfo >= 0 && met.Texinfo < level.Texinfo.Count &&
                (level.Texinfo[met.Texinfo].Flags & SurfaceProperties.Sky) != 0;
            float reflectivity = surfaces is null
                ? Unsaid
                : properties.GetSurfaceData(surfaces.SurfacePropOfTrace(met))?.Audio.Reflectivity ?? Unsaid;

            return new RoomHit(met.Fraction, met.StartSolid || met.AllSolid, sky, reflectivity);
        };
    }

    /// <summary>
    /// `C_BasePlayer::AudioStateIsUnderwater` (`c_baseplayer.cpp:515-525`): the living player's own water level while the ears are his,
    /// and otherwise what the view stands in.
    /// </summary>
    /// <param name="listener">Where the ears are.</param>
    /// <param name="living">Whose eyes they are in, the recording's own player and alive; null for a free camera or anyone else's.</param>
    /// <param name="level">The level, or null.</param>
    /// <param name="entities">The client's entities, whose brushes can hold water too; null before there are any.</param>
    /// <returns>Whether the ears are under water.</returns>
    public static bool Underwater(Vector3 listener, ClientEntity? living, MapLevel? level, ClientEntityList? entities) =>
        living is not null
            ? living.WaterLevel >= ToTheEyes
            : entities is not null && ((BrushWater.Now(level, entities)?.Invoke(listener.X, listener.Y, listener.Z) ?? 0) & Water) != 0;
}
