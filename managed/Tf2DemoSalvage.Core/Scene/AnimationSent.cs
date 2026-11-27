using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Which bone controllers and overlay-layer fields one update's unpack wrote (B876 review 1, B885).</summary>
/// <param name="Controllers">Bit <c>i</c>: element <c>i</c> of <c>m_flEncodedController</c> was carried.</param>
/// <param name="Layers">Bit <c>element × 5 + field</c>: that field of that <c>m_AnimOverlay</c> element was carried, the
/// fields in <see cref="ScenePropTrack"/>'s entry order — sequence, cycle, prev cycle, weight, order.</param>
/// <remarks>
/// **The wire's own answer, carried from the decoder** (B243): `PreDataUpdate` restores the last networked value and the
/// unpack then writes exactly the properties the update carries (`c_baseentity.cpp:2164-2167`), a re-sent equal value
/// included. An `Enter` decodes from a baseline and writes every field (`EntityStateTable.Apply`), so it is
/// <see cref="Everything"/>; so is a pose built by hand, which states every field it has.
/// </remarks>
public readonly record struct AnimationSent(int Controllers, UInt128 Layers)
{
    /// <summary>How many fields a layer element has on the wire's side of the track.</summary>
    public const int LayerFields = 5;

    /// <summary>Every field sent: a creation, a re-entry, or a pose that states them all.</summary>
    public static AnimationSent Everything { get; } = new(~0, UInt128.MaxValue);

    /// <summary>Whether controller <paramref name="element"/> was carried.</summary>
    public bool Controller(int element) => (Controllers & (1 << element)) != 0;

    /// <summary>Whether field <paramref name="field"/> of layer element <paramref name="element"/> was carried.</summary>
    public bool Layer(int element, int field) => (Layers & (UInt128.One << ((element * LayerFields) + field))) != UInt128.Zero;
}
