namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CSniperDot` on the client (`tf_weapon_sniperrifle.cpp:1379-1719`): whose it is and since when he has charged; `SniperDots` draws it (B989).</summary>
public sealed class ClientSniperDot
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CSniperDot";

    /// <summary>`CLaserDot`, a Wrangler's: a `CSniperDot` with a `DrawModel` of its own (`tf_weapon_laser_pointer.cpp:389-461`, B1310).</summary>
    public const string WranglerClassName = "CLaserDot";

    internal const string Table = "DT_SniperDot";

    /// <summary>Whether it is a Wrangler's.</summary>
    public bool IsWranglers { get; private init; }

    /// <summary>The dot of a server class, or null for any other.</summary>
    /// <param name="className">The class.</param>
    /// <returns>A new one.</returns>
    internal static ClientSniperDot? For(string? className) => className switch
    {
        ClassName => new ClientSniperDot(),
        WranglerClassName => new ClientSniperDot { IsWranglers = true },
        _ => null,
    };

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
