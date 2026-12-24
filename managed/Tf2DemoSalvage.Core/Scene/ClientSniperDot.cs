namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CSniperDot` on the client (`tf_weapon_sniperrifle.cpp:1379-1719`): whose it is and since when he has charged; `SniperDots` draws it (B989).</summary>
public sealed class ClientSniperDot
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CSniperDot";

    internal const string Table = "DT_SniperDot";

    /// <summary>`m_hOwnerEntity`, the sniper's handle, for <see cref="EntityStateTable.Resolve"/> as it is read.</summary>
    public int? Owner { get; private set; }

    /// <summary>`m_flChargeStartTime`, on the server's clock.</summary>
    public float ChargeStartTime { get; private set; }

    /// <summary>The team it was made on, which picks its sprite: `OnDataChanged( DATA_UPDATE_CREATED )` alone reads it (`:1701-1715`).</summary>
    public int Team { get; private set; } = -1;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        Owner = state.Integer("DT_BaseEntity.m_hOwnerEntity");
        ChargeStartTime = state.Number($"{Table}.m_flChargeStartTime") ?? 0f;
        Team = Team < 0 ? state.Team() ?? 0 : Team;
    }
}
