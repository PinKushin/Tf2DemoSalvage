namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The fields prediction copies for an entity (`CPredictionCopy`, `predictioncopy.cpp:1026-1060`), as one value: the
/// original slot or one command's (B862). A view model's are from its prediction data (`baseviewmodel_shared.cpp:601-620`);
/// its `m_flCycle` is `FTYPEDESC_PRIVATE`, which the copy skips (`:1047`). A TF weapon's and the player's are in
/// <see cref="WeaponSent"/>, <see cref="WeaponHeld"/>, <see cref="PlayerSent"/> and <see cref="PlayerHeld"/>.
/// </summary>
/// <param name="Sequence">`m_nSequence`, in the send table.</param>
/// <param name="AnimationParity">`m_nAnimationParity`, in the send table.</param>
/// <param name="PlaybackRate">`m_flPlaybackRate`, in the send table.</param>
/// <param name="AnimTime">`m_flAnimTime`, not in the send table.</param>
/// <param name="Weapon">A TF weapon's networked fields.</param>
/// <param name="WeaponLocal">A TF weapon's fields not networked.</param>
/// <param name="Player">The player's networked fields.</param>
/// <param name="PlayerLocal">The player's fields not networked.</param>
/// <param name="NewSequenceParity">
/// `m_nNewSequenceParity`, in the send table: `C_BaseAnimating`'s prediction data, a view model's and a TF weapon's.
/// </param>
/// <param name="ResetEventsParity">
/// `m_nResetEventsParity`, copied with it (`c_baseanimating.cpp:226`); a TF player's is `FTYPEDESC_PRIVATE`, not copied
/// (`c_tf_player.cpp:3849`).
/// </param>
/// <param name="MuzzleFlashParity">`m_nMuzzleFlashParity`, copied with them (`c_baseanimating.cpp:229`).</param>
/// <param name="Cycle">
/// `m_flCycle`, in the send table, a TF weapon's alone (`c_baseanimating.cpp:216`; B1227): a TF player's is `FTYPEDESC_PRIVATE`
/// (`c_tf_player.cpp:3846`), as a view model's is.
/// </param>
public readonly record struct PredictedFields(
    int Sequence,
    int AnimationParity,
    float PlaybackRate,
    float AnimTime,
    WeaponSent Weapon = default,
    WeaponHeld WeaponLocal = default,
    PlayerSent Player = default,
    PlayerHeld PlayerLocal = default,
    int NewSequenceParity = 0,
    int ResetEventsParity = 0,
    int MuzzleFlashParity = 0,
    float Cycle = 0f);

/// <summary>One of an entity's predicted slots (`m_pIntermediateData`, `c_baseentity.h:109`).</summary>
/// <param name="Fields">The fields prediction copies.</param>
/// <param name="Origin">`m_vecOrigin`, copied but not networked (`DEFINE_FIELD`, `c_baseentity.cpp:523`).</param>
/// <param name="NetworkOrigin">`m_vecNetworkOrigin`, networked, which the acknowledgement's check compares (`:519`).</param>
/// <param name="Velocity">`m_vecVelocity`, networked, likewise (`:498`).</param>
/// <param name="Angles">`m_angRotation`, copied but not networked (`DEFINE_FIELD`, `:524`).</param>
/// <param name="NetworkAngles">`m_angNetworkAngles`, networked, never checked (`FTYPEDESC_NOERRORCHECK`, `:520`).</param>
/// <param name="TickBase">A player's `m_nTickBase`, networked and checked exactly (`DEFINE_PRED_FIELD`, `c_baseplayer.cpp:403`; B949).</param>
/// <param name="GroundEntity">A player's `m_hGroundEntity`, networked (`DEFINE_PRED_FIELD`, `c_baseplayer.cpp:405`).</param>
public readonly record struct PredictedSlot(
    PredictedFields Fields,
    (float X, float Y, float Z) Origin,
    (float X, float Y, float Z) NetworkOrigin,
    (float X, float Y, float Z) Velocity,
    (float X, float Y, float Z) Angles,
    (float X, float Y, float Z) NetworkAngles,
    int TickBase,
    int? GroundEntity = null);

/// <summary>Which fields a copy takes (`PC_EVERYTHING`, `PC_NETWORKED_ONLY`, `PC_NON_NETWORKED_ONLY`; `predictioncopy.cpp:1050-1056`).</summary>
public enum PredictionCopy
{
    /// <summary>`PC_EVERYTHING`.</summary>
    Everything,

    /// <summary>`PC_NETWORKED_ONLY`: only fields flagged `FTYPEDESC_INSENDTABLE`.</summary>
    NetworkedOnly,

    /// <summary>`PC_NON_NETWORKED_ONLY`: only fields without it.</summary>
    NonNetworkedOnly,
}
