using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What the client told the engine of the map's occluders (B1229).</summary>
/// <param name="Areas">The local player's area bits, a SourceTV demo's too; null before he has any, when no occluder counts.</param>
/// <param name="Switched">Each occluder an entity switched, by its number: whether it is on. The rest are as the map has them.</param>
/// <param name="MaxOccludeeArea">`m_flMaxOccludeeArea`: how much of the screen, in percent, a thing may take and still be asked about; 0 for the engine's own.</param>
/// <param name="MinOccluderArea">`m_flMinOccluderArea`: how much an occluder must take to count; 0 for the engine's own.</param>
public readonly record struct OccluderState(
    AreaState? Areas, IReadOnlyDictionary<int, bool> Switched, float MaxOccludeeArea = 0f, float MinOccluderArea = 0f);

/// <summary>
/// What `CFuncOccluder` and the world say of the occluders, as the client passes it on (B1229): `ActivateOccluder( m_nOccluderIndex, m_bActive )` at each
/// update of one (`c_func_occluder.cpp:36-40`), `SetOcclusionParameters` as the world is created and never again (`c_world.cpp:116-119`).
/// </summary>
public sealed class OccluderFeed
{
    /// <summary>The occluder's server class.</summary>
    public const string ClassName = "CFuncOccluder";

    private const string Table = "DT_FuncOccluder";
    private const string WorldTable = "DT_WORLD";

    /// <summary>`MAX_MAP_OCCLUDERS`-many by the ten bits its number is sent in (`func_occluder.cpp:46`).</summary>
    private const int Most = 1024;

    /// <summary>
    /// Each occluder an entity switched. Another object once one changes, so that who kept the old one still has it and sees that this is not it: a view
    /// that stands still is culled again (`ActivateOccluder` marks the picture as old, engine.dll <c>0x1801091a0</c>).
    /// </summary>
    public IReadOnlyDictionary<int, bool> Switched { get; private set; } = new Dictionary<int, bool>();

    /// <summary>`m_flMaxOccludeeArea` as the world was created.</summary>
    public float MaxOccludeeArea { get; private set; }

    /// <summary>`m_flMinOccluderArea` as the world was created.</summary>
    public float MinOccluderArea { get; private set; }

    /// <summary>Notes a packet's update to one entity.</summary>
    /// <param name="index">The entity.</param>
    /// <param name="entity">What the client holds of it.</param>
    /// <param name="created">Whether the packet made it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    public void Observe(int index, EntityState entity, bool created)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (index == 0)
        {
            if (created)
            {
                MaxOccludeeArea = entity.Number($"{WorldTable}.m_flMaxOccludeeArea") ?? 0f;
                MinOccluderArea = entity.Number($"{WorldTable}.m_flMinOccluderArea") ?? 0f;
            }

            return;
        }

        if (entity.ClassName == ClassName && (entity.Integer($"{Table}.m_nOccluderIndex") ?? 0) is >= 0 and < Most and int number)
        {
            bool on = entity.Integer($"{Table}.m_bActive") is int and not 0;
            if (!Switched.TryGetValue(number, out bool was) || was != on)
            {
                Switched = new Dictionary<int, bool>(Switched) { [number] = on };
            }
        }
    }
}
