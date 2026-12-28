using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CClient_Precipitation` (`c_effects.cpp:92-1137`): a map's `func_precipitation`, a brush weather falls in (B990).</summary>
/// <remarks>
/// **It holds no flake.** A snowfall's are one manager's for every volume of the map, made round whoever looks (`CSnowFallManager`,
/// `:1595-2224`), so they are the view's (Scene's `Snowfall`) and no part of the demo or of a checkpoint.
///
/// **What it was made with is all it has**: `OnDataChanged( DATA_UPDATE_CREATED )` alone asks the type (`:269-277`), and
/// `AddSnowFallEntity` copies the bounds there and then (`:1746-1747`).
///
/// *Not built*: rain, the old snow and ash (types 0 to 2). None of the 246 maps counted places one.
/// </remarks>
public sealed class ClientPrecipitation
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CPrecipitation";

    internal const string Table = "DT_Precipitation";

    /// <summary>`PRECIPITATION_TYPE_SNOWFALL`.</summary>
    private const int SnowfallType = 3;

    /// <summary>One as its first packet left it.</summary>
    /// <param name="state">The entity.</param>
    internal ClientPrecipitation(EntityState state)
    {
        IsSnowfall = state.Integer($"{Table}.m_nPrecipType") == SnowfallType;

        (float x, float y, float z) = state.Vector("DT_CollisionProperty.m_vecMins") ?? default;
        Min = new Vector3(x, y, z);
        (x, y, z) = state.Vector("DT_CollisionProperty.m_vecMaxs") ?? default;
        Max = new Vector3(x, y, z);
    }

    /// <summary>Whether `m_nPrecipType` is `PRECIPITATION_TYPE_SNOWFALL`.</summary>
    public bool IsSnowfall { get; }

    /// <summary>`WorldAlignMins()`: the collision's bounds as they are sent, with no origin added.</summary>
    public Vector3 Min { get; }

    /// <summary>`WorldAlignMaxs()`, likewise.</summary>
    public Vector3 Max { get; }
}
