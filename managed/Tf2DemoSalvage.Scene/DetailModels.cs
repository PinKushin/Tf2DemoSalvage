using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>One detail prop that is a studio MODEL, placed for one view (B363).</summary>
/// <param name="Model">Index into the map's detail model dictionary.</param>
/// <param name="Origin">Where it stands, in world units.</param>
/// <param name="Angles">Its orientation, after <c>ComputeAngles</c> has had its say.</param>
/// <param name="Alpha">
/// <c>m_Alpha</c> — the distance fade, 0 to 255. A model at 0 is not drawn at all.
/// </param>
/// <param name="Lighting">
/// The lump's own <c>m_Lighting</c> for this object — <c>CDetailModel::m_Color</c>. A detail model
/// is required to be UNLIT (`UnserializeModelDict` substitutes `models/error.mdl` for a vertex-lit
/// one), so this colour is all the light it has.
/// </param>
/// <param name="Leaf">
/// The BSP leaf the lump files it in, the one leaf every view collates it at (`CollateRenderablesInLeaf`,
/// `clientleafsystem.cpp:1718-1751`, B711).
/// </param>
/// <param name="Prop">Its index in the props it was built from, so another view can fade and turn it from its own eye.</param>
public readonly record struct DetailModelInstance(
    int Model,
    (float X, float Y, float Z) Origin,
    (float Pitch, float Yaw, float Roll) Angles,
    byte Alpha,
    (float Red, float Green, float Blue) Lighting,
    int Leaf = 0,
    int Prop = -1);

/// <summary>
/// The detail props a map scatters that are MODELS rather than sprites (B363).
/// </summary>
/// <remarks>
/// **A `DETAIL_PROP_TYPE_MODEL` is an ordinary studio model the map scatters like grass**, and it
/// is drawn through a completely different path from the sprites — which is why it needs a type of
/// its own here rather than a branch inside <see cref="DetailSprites"/>.
///
/// <code>
///   int CDetailModel::DrawModel( int flags )
///   {
///       if ((m_Alpha == 0) || (!m_pModel))
///           return 0;
///
///       return modelrender->DrawModel( flags, this,
///           MODEL_INSTANCE_INVALID, -1, m_pModel, m_Origin, m_Angles, 0, 0, 0 );
///   }
/// </code>
///
/// `detailobjectsystem.cpp:694`. **Skin 0, body 0, hitboxset 0 and entity index −1**, so none of the
/// econ, bodygroup or skin resolution any other model needs applies to one of these.
///
/// **Its alpha is the same fade the sprites get, computed by the same code.**
/// `CDetailObjectSystem::EnumerateLeaf` (`detailobjectsystem.cpp:2742`) walks every
/// `CDetailModel` in a leaf without asking its type:
///
/// <code>
///   model.SetAlpha( 255 );
///   if ( sqDist &lt; m_flCurMaxSqDist )
///   {
///       if ( sqDist &gt; m_flCurFadeSqDist )
///           model.SetAlpha( m_flCurFalloffFactor * ( m_flCurMaxSqDist - sqDist ) );
///       else
///           model.SetAlpha( 255 );
///
///       model.ComputeAngles();
///   }
///   else
///   {
///       model.SetAlpha( 0 );
///   }
/// </code>
///
/// so <see cref="DetailFade"/> serves both, and **`ComputeAngles` is called for models too** — a
/// screen-aligned detail model turns to face the eye.
///
/// **An alpha of zero is not drawn, and that is enforced twice.** `DrawModel` returns 0 for it, and
/// before that `CClientLeafSystem::CollateRenderablesInLeaf` only adds a transparent renderable
/// `if( pRenderable->GetFxBlend() > 0 )` (`clientleafsystem.cpp:1734`). So this builder emits
/// nothing for a faded-out model rather than emitting a transparent one.
///
/// **`cl_detail_multiplier` does NOT apply to models.** The sprite branches of `UnserializeModels`
/// loop `SPRITE_MULTIPLIER` times and jitter each copy by `RandomVector( -50, 50 )`; the
/// `DETAIL_PROP_TYPE_MODEL` branch (`detailobjectsystem.cpp:1829`) creates exactly one object and
/// never reads the macro. A viewer that multiplied both would put four times as many models on a
/// map as the engine does, at a setting that is `FCVAR_CHEAT` and defaults to 1 — invisible until
/// somebody set it.
///
/// **Opaque or translucent is decided per instance, not per material.**
/// `CDetailModel::IsTransparent` is `(m_Alpha &lt; 255) || modelinfo->IsTranslucent(m_pModel)`
/// (`detailobjectsystem.cpp:583`), and `CollateRenderablesInLeaf` sorts on that — so a detail model
/// joins the translucent pass only while it is mid-fade, and is an opaque renderable the rest of
/// the time.
/// </remarks>
public static class DetailModels
{
    /// <summary>What one view's build produced.</summary>
    /// <param name="Built">Models placed for this view.</param>
    /// <param name="Faded">Models the distance fade dropped entirely.</param>
    /// <param name="Aligned">Of those built, how many were turned to face the eye.</param>
    /// <param name="Translucent">Of those built, how many are mid-fade and so not opaque.</param>
    public readonly record struct Frame(int Built, int Faded, int Aligned, int Translucent);

    /// <summary>Places every detail model this view can see.</summary>
    /// <param name="objects">The detail props, from <see cref="BspDetailProps"/>.</param>
    /// <param name="eye">Where the view is, in world units.</param>
    /// <param name="fade">The distance fade for this view.</param>
    /// <param name="into">Where the placed models are appended.</param>
    /// <param name="reach">The map's runs, to visit only those near the eye (B580); null walks every prop.</param>
    /// <returns>What was built, for the report.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The distance is measured to the ORIGIN and is "calculated badly" in Valve's own words**
    /// (`detailobjectsystem.cpp:2756`) — the same squared distance the sprites use, with no regard
    /// for the model's size, so a large detail model pops rather than fading from its far edge.
    /// Transcribed as written.
    ///
    /// **Sprites are skipped by TYPE rather than by the dictionary they index.** A sprite's
    /// <see cref="BspDetailProp.DetailModel"/> indexes the sprite dictionary and a model's indexes
    /// the model dictionary, so reading one as the other silently places grass at a rectangle's
    /// index — which on `cp_granary` would be 19,189 models where the map has 324.
    /// </remarks>
    public static Frame Build(
        IReadOnlyList<BspDetailProp> objects,
        (float X, float Y, float Z) eye,
        DetailFade fade,
        IList<DetailModelInstance> into,
        DetailReach? reach = null)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(into);

        int built = 0;
        int faded = 0;
        int aligned = 0;
        int translucent = 0;

        int runs = reach?.Runs ?? 1;

        for (int run = 0; run < runs; run++)
        {
            if (reach is not null && !reach.Near(run, eye, fade.Radius))
            {
                continue;
            }

            (int first, int end) = reach?.Range(run) ?? (0, objects.Count);

            for (int index = first; index < end; index++)
            {
                BspDetailProp prop = objects[index];

                if (prop.Type != DetailPropType.Model)
                {
                    continue;
                }

                (byte alpha, (float Pitch, float Yaw, float Roll) angles) = ForView(prop, eye, fade);

                if (alpha == 0)
                {
                    faded++;
                    continue;
                }

                if (prop.Orientation is 1 or 2)
                {
                    aligned++;
                }

                if (alpha < 255)
                {
                    translucent++;
                }

                into.Add(new DetailModelInstance(
                    prop.DetailModel, prop.Origin, angles, alpha, prop.Lighting, prop.Leaf, index));
                built++;
            }
        }

        return new Frame(built, faded, aligned, translucent);
    }

    /// <summary>`CDetailModel::GetColorModulation` (`detailobjectsystem.cpp:889-929`): the lump's light, from linear to gamma, which the draw is modulated by (B1317).</summary>
    /// <param name="lighting">The lump's light, 255 for a whole one.</param>
    /// <returns>The color, as <c>m_clrRender</c> is held.</returns>
    /// <remarks>*Left out*: `ComputeDynamicLighting`'s, a rocket's glow on it, and the light styles past the first; and one brighter than whole is cut to it, as a sprite's is.</remarks>
    public static (byte Red, byte Green, byte Blue) Modulation((float Red, float Green, float Blue) lighting)
    {
        return (Gamma(lighting.Red), Gamma(lighting.Green), Gamma(lighting.Blue));

        static byte Gamma(float linear) => (byte)MathF.Round(MathF.Pow(Math.Clamp(linear / 255f, 0f, 1f), 1f / 2.2f) * 255f);
    }

    /// <summary>
    /// One model as a view sees it: <c>EnumerateLeaf</c>'s fade and <c>ComputeAngles</c> from that view's origin
    /// (`detailobjectsystem.cpp:2742-2775`), which every view's <c>BuildDetailObjectRenderLists( origin )</c> runs (B711).
    /// </summary>
    /// <param name="prop">The detail prop.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="fade">The distance fade.</param>
    /// <returns>Its alpha, 0 for not drawn, and its angles.</returns>
    public static (byte Alpha, (float Pitch, float Yaw, float Roll) Angles) ForView(
        in BspDetailProp prop, (float X, float Y, float Z) eye, DetailFade fade)
    {
        float dx = prop.Origin.X - eye.X;
        float dy = prop.Origin.Y - eye.Y;
        float dz = prop.Origin.Z - eye.Z;

        return (fade.Alpha((dx * dx) + (dy * dy) + (dz * dz)), DetailSprites.Facing(prop, eye));
    }
}
