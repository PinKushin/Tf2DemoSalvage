using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What one update's animation latch gate decided (B876 review 3, B243): the values it used, not recomputed.</summary>
/// <param name="Latched">Whether `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` ran.</param>
/// <param name="Carried">The gate's carried term: the update carried `m_flAnimTime` and the entity has stated one.</param>
/// <param name="ClientSideWrite">The update wrote a pose parameter, controller or layer field into an entity animating
/// client-side before and after it (B876 review 4, item 4).</param>
/// <param name="FirstClientSideWrite">That write was the entity's first.</param>
/// <param name="TicksAfterWrite">Ticks from the update before to this one, once such a write has happened.</param>
/// <param name="ClientSideCarried">The update carried <c>m_flAnimTime</c> into an entity animating client-side before and
/// after it (B876 review 4, item 5(b)).</param>
public readonly record struct AnimationLatch(
    bool Latched,
    bool Carried,
    bool ClientSideWrite = false,
    bool FirstClientSideWrite = false,
    int TicksAfterWrite = 0,
    bool ClientSideCarried = false);

/// <summary>Which animation-latched fields one update's unpack wrote (B876 reviews 1-2, B885).</summary>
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

    /// <summary>Bit <c>i</c>: element <c>i</c> of <c>m_flPoseParameter</c> was carried (review 2).</summary>
    public int PoseParameters { get; init; }

    /// <summary>Whether <c>m_flCycle</c> was carried (review 2).</summary>
    public bool Cycle { get; init; }

    /// <summary>Whether <c>m_flAnimTime</c> was carried (review 2): only then does its receive proxy run.</summary>
    public bool AnimationTime { get; init; }

    /// <summary>
    /// Whether <c>m_fEffects</c> was carried: only then does <c>RecvProxy_EffectFlags</c> run (<c>c_baseentity.cpp:417-420</c>),
    /// so a flag the client set itself survives an update without it.
    /// </summary>
    public bool Effects { get; init; }

    /// <summary>
    /// Whether <c>m_nNewSequenceParity</c> was carried: only then is it written, so a parity the client's own
    /// <c>ResetSequenceInfo</c> bumped (<c>c_baseanimating.cpp:5574</c>) survives an update without it (D283 step 6).
    /// </summary>
    public bool NewSequenceParity { get; init; }

    /// <summary>Whether <c>m_nResetEventsParity</c> was carried, bumped by the same <c>ResetSequenceInfo</c> (<c>:5575</c>).</summary>
    public bool ResetEventsParity { get; init; }

    /// <summary>
    /// Whether <c>m_iNextMeleeCrit</c> was carried: networked and not predicted (<c>tf_player_shared.cpp:380</c>), so the
    /// <c>MELEE_NOCRIT</c> a predicted smack writes (<c>tf_weaponbase_melee.cpp:384</c>) survives an update without it (B862).
    /// </summary>
    public bool NextMeleeCrit { get; init; }

    /// <summary>
    /// Whether <c>m_nSequence</c> was carried: only then is it written, so the <c>SetSequence( 0 )</c> a TF weapon's
    /// <c>UpdateModelIndex</c> made (<c>tf_weaponbase.cpp:3480</c>) survives an update without it (B873 review 3, item 10).
    /// </summary>
    public bool Sequence { get; init; }

    /// <summary>Every field sent: a creation, a re-entry, or a pose that states them all.</summary>
    public static AnimationSent Everything { get; } =
        new(~0, UInt128.MaxValue)
        {
            PoseParameters = ~0, Cycle = true, AnimationTime = true, Effects = true, NewSequenceParity = true, NextMeleeCrit = true,
            Sequence = true, ResetEventsParity = true,
        };

    /// <summary>Whether controller <paramref name="element"/> was carried.</summary>
    public bool Controller(int element) => (Controllers & (1 << element)) != 0;

    /// <summary>Whether field <paramref name="field"/> of layer element <paramref name="element"/> was carried.</summary>
    public bool Layer(int element, int field) => (Layers & (UInt128.One << ((element * LayerFields) + field))) != UInt128.Zero;

    /// <summary>Whether pose parameter <paramref name="element"/> was carried.</summary>
    public bool PoseParameter(int element) => element < 32 && (PoseParameters & (1 << element)) != 0;
}
