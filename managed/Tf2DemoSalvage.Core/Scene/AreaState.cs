using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What the server says of the map's areas to the player who records: the areas his own is joined to by open portals, and which portals are open
/// (`m_chAreaBits`, `m_chAreaPortalBits`; `playerlocaldata.cpp:25-26`, `:199-227`), as `render->SetAreaState` takes them (`c_baseplayer.cpp:1029`; B1214).
/// </summary>
/// <param name="AreasLow">The first 16 bytes of `m_chAreaBits`.</param>
/// <param name="AreasHigh">The other 16.</param>
/// <param name="PortalsLow">The first 16 bytes of `m_chAreaPortalBits`.</param>
/// <param name="PortalsHigh">The other 8.</param>
public readonly record struct AreaState(UInt128 AreasLow, UInt128 AreasHigh, UInt128 PortalsLow, ulong PortalsHigh)
{
    /// <summary>`MAX_AREA_STATE_BYTES` (`const.h:431`).</summary>
    public const int AreaBytes = 32;

    /// <summary>`MAX_AREA_PORTAL_STATE_BYTES` (`const.h:432`).</summary>
    public const int PortalBytes = 24;

    /// <summary>The state from its two arrays.</summary>
    /// <param name="areas">`m_chAreaBits` by index.</param>
    /// <param name="portals">`m_chAreaPortalBits` by index.</param>
    /// <returns>The state.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static AreaState Of(Func<int, int> areas, Func<int, int> portals)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(portals);

        return new(Bits(areas, 0, 16), Bits(areas, 16, 16), Bits(portals, 0, 16), (ulong)Bits(portals, 16, 8));
    }

    /// <summary>Whether an area is joined to the player's.</summary>
    /// <param name="area">The area.</param>
    /// <returns>Its bit; false past the array.</returns>
    public bool HasArea(int area) => area < 128 ? Has(AreasLow, area) : Has(AreasHigh, area - 128);

    /// <summary>Whether a portal is open.</summary>
    /// <param name="key">The portal's `m_PortalKey`.</param>
    /// <returns>Its bit; false past the array.</returns>
    public bool HasPortal(int key) => key < 128 ? Has(PortalsLow, key) : Has(PortalsHigh, key - 128);

    private static bool Has(UInt128 bits, int at) => at is >= 0 and < 128 && ((bits >> at) & 1) != 0;

    private static UInt128 Bits(Func<int, int> bytes, int from, int count)
    {
        UInt128 bits = 0;

        for (int at = 0; at < count; at++)
        {
            bits |= (UInt128)(byte)bytes(from + at) << (8 * at);
        }

        return bits;
    }
}
