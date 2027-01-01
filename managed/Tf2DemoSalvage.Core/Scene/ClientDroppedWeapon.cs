using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A medigun on the ground losing its charge (`CTFDroppedWeapon::OnDataChanged`, `tf_dropped_weapon.cpp:264-280`, B1379): a puff and a sound each tenth.</summary>
public sealed class ClientDroppedWeapon
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CTFDroppedWeapon";

    /// <summary>The particle system, and the sound it comes with.</summary>
    public const string Drain = "drain_effect", DrainSound = "Medigun.DrainCharge";

    /// <summary>`PATTACH_POINT_FOLLOW`.</summary>
    private const int PointFollow = 4;

    private float _charge, _oldCharge;

    /// <summary>One for a dropped weapon, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <returns>It.</returns>
    internal static ClientDroppedWeapon? For(string? className) => className == ClassName ? new ClientDroppedWeapon() : null;

    /// <summary>The receive: `m_flOldChargeLevel` is what it was before the packet.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state) => _charge = state.Number("DT_TFDroppedWeapon.m_flChargeLevel") ?? 0f;

    /// <summary>`OnDataChanged`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity weapon)
    {
#pragma warning disable S1244 // Valve's own exact compare: `if ( m_flOldChargeLevel != m_flChargeLevel )` (`:265`).
        bool changed = _oldCharge != _charge;
#pragma warning restore S1244
        _oldCharge = _charge;

        // `float flRem = fmod( m_flChargeLevel, 0.1f )`.
        if (!changed || (float)((double)_charge % 0.1f) >= 0.01f)
        {
            return;
        }

        list.Particles.Create(weapon.Index, Drain, PointFollow, -1, list.FrameTick, whoeverWatches: true, named: "muzzle");

        // `ModifyEmitSoundParams`: `RemapVal( m_flChargeLevel, 0, 1, 90, 180 )`, and the script's own volume.
        list.AddOwnSound(new OwnSound(weapon.Index, string.Empty, DrainSound)
        {
            FromWeapon = true,
            Phase = ClientSoundPhase.DataChanged,
            Changed = (null, (int)(90f + (90f * _charge))),
        });
    }
}
