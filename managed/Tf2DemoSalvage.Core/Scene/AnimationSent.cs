using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Which animation-latched fields one update's unpack wrote (B876 reviews 1-2, B885).</summary>
/// <param name="Controllers">Bit <c>i</c>: element <c>i</c> of <c>m_flEncodedController</c> was carried.</param>
/// <param name="Layers">Bit <c>element × 5 + field</c>: that field of that <c>m_AnimOverlay</c> element was carried, the
/// fields in <see cref="SceneMath"/>'s entry order — sequence, cycle, prev cycle, weight, order.</param>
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
    /// Whether <c>m_flPlaybackRate</c> was carried: a portal's client plays its book at 1 where the server's rate is 0 (<c>teleport_vortex.cpp:483-493</c>),
    /// which survives an update without it (B1399).
    /// </summary>
    public bool PlaybackRate { get; init; }

    /// <summary>
    /// Whether <c>m_iNextMeleeCrit</c> was carried: networked and not predicted (<c>tf_player_shared.cpp:380</c>), so the
    /// <c>MELEE_NOCRIT</c> a predicted smack writes (<c>tf_weaponbase_melee.cpp:384</c>) survives an update without it (B862).
    /// </summary>
    public bool NextMeleeCrit { get; init; }

    /// <summary>
    /// Whether <c>m_iConsecutiveShots</c> was carried: networked and not predicted (<c>tf_weaponbase.cpp:209</c>), so the
    /// count a predicted shot raises (<c>tf_weaponbase_gun.cpp:355</c>) survives an update without it (B945).
    /// </summary>
    public bool ConsecutiveShots { get; init; }

    /// <summary>
    /// Whether a minigun's or flamethrower's <c>m_iWeaponState</c> was carried: the client's <c>WeaponReset</c> writes it idle, which survives an
    /// update without it (B1023).
    /// </summary>
    public bool WeaponState { get; init; }

    /// <summary>The same of <c>m_bCritShot</c> or <c>m_bCritFire</c>, which <c>WeaponReset</c> clears.</summary>
    public bool WeaponCrit { get; init; }

    /// <summary>The same of a flamethrower's <c>m_bHitTarget</c>, which <c>StopHitSound</c> clears too.</summary>
    public bool HitTarget { get; init; }

    /// <summary>The same of a flamethrower's <c>m_bHasHalloweenSpell</c>, which <c>CalculateHalloweenSpell</c> writes too (B1033).</summary>
    public bool HalloweenSpell { get; init; }

    /// <summary>The same of a dispenser's <c>healing_array</c>, whose proxies ask for its beams anew whether or not it changed (B1308).</summary>
    public bool HealingTargets { get; init; }

    /// <summary>
    /// The same of a bow's <c>m_bArrowAlight</c> or a Cow Mangler's <c>m_iChargeEffect</c>, which the local player's own shots write too (B1310).
    /// </summary>
    public bool HeldEffect { get; init; }

    /// <summary>
    /// The same of a Cow Mangler's or a flare gun's <c>m_flChargeBeginTime</c>, which the holder's commands write and no prediction table holds
    /// (<c>tf_weapon_particle_cannon.cpp:42-43</c>, <c>tf_weapon_flaregun.cpp:34-35</c>).
    /// </summary>
    public bool ChargeBegan { get; init; }

    /// <summary>
    /// Whether <c>m_nSequence</c> was carried: only then is it written, so the <c>SetSequence( 0 )</c> a TF weapon's
    /// <c>UpdateModelIndex</c> made (<c>tf_weaponbase.cpp:3480</c>) survives an update without it (B873 review 3, item 10).
    /// </summary>
    public bool Sequence { get; init; }

    /// <summary>
    /// Whether <c>m_bAllowMoveDuringTaunt</c> was carried: <c>AE_TAUNT_ENABLE_MOVE</c> writes it on the client
    /// (<c>c_tf_player.cpp:9186-9193</c>), which survives an update without it (B963).
    /// </summary>
    public bool AllowMoveDuringTaunt { get; init; }

    /// <summary>Whether <c>m_nBody</c> was carried: only then is a body group an animation event set written over (B963).</summary>
    public bool Body { get; init; }

    /// <summary>Every field sent: a creation, a re-entry, or a pose that states them all.</summary>
    public static AnimationSent Everything { get; } =
        new(~0, UInt128.MaxValue)
        {
            PoseParameters = ~0, Cycle = true, AnimationTime = true, Effects = true, NewSequenceParity = true, NextMeleeCrit = true,
            Sequence = true, ResetEventsParity = true, AllowMoveDuringTaunt = true, Body = true,
            ConsecutiveShots = true, WeaponState = true, WeaponCrit = true, HitTarget = true, HalloweenSpell = true,
            HealingTargets = true, HeldEffect = true, ChargeBegan = true, PlaybackRate = true,
        };

    /// <summary>Whether controller <paramref name="element"/> was carried.</summary>
    public bool Controller(int element) => (Controllers & (1 << element)) != 0;

    /// <summary>Whether field <paramref name="field"/> of layer element <paramref name="element"/> was carried.</summary>
    public bool Layer(int element, int field) => (Layers & (UInt128.One << ((element * LayerFields) + field))) != UInt128.Zero;

    /// <summary>Whether pose parameter <paramref name="element"/> was carried.</summary>
    public bool PoseParameter(int element) => element < 32 && (PoseParameters & (1 << element)) != 0;
}
