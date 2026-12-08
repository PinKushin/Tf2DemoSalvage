using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One client entity's interpolation state, as `C_BaseEntity` holds it (`c_baseentity.cpp`, `c_baseentity.h`): the live
/// origin and angles, what the wire last wrote, the "old" copies `PreDataUpdate` keeps, and the var map of
/// <see cref="InterpolatedVar"/>s (D283 subscriber 2).
/// </summary>
/// <remarks>
/// The base class registers two variables, both `LATCH_SIMULATION_VAR`: `m_vecOrigin` and `m_angRotation`
/// (`c_baseentity.cpp:905-906`; velocity is commented out at `:907-912`). A derived class adds its own to
/// <see cref="Vars"/>. Prediction and client-created entities are not ported: a demo plays with neither.
/// </remarks>
public sealed class ClientEntity
{
    /// <summary>`LATCH_ANIMATION_VAR` (`interpolatedvar.h:30`).</summary>
    public const int LatchAnimationVar = 1 << 0;

    /// <summary>`LATCH_SIMULATION_VAR` (`interpolatedvar.h:31`).</summary>
    public const int LatchSimulationVar = 1 << 1;

    /// <summary>No move parent: an invalid `CHandle`.</summary>
    public const int NoParent = -1;

    internal ClientEntity(int index)
    {
        Index = index;

        // AddVar puts each interpolated entry at the head (`c_baseentity.cpp:6411`), so the later one is first.
        Vars.Add(new VarMapEntry(new InterpolatedVar(3) { Angles = true }, Angles, LatchSimulationVar));
        Vars.Add(new VarMapEntry(new InterpolatedVar(3), Origin, LatchSimulationVar));
    }

    /// <summary>The entity index.</summary>
    public int Index { get; }

    /// <summary>`m_vecOrigin`: what is drawn, written by interpolation.</summary>
    internal float[] Origin { get; } = new float[3];

    /// <summary>`m_angRotation`.</summary>
    internal float[] Angles { get; } = new float[3];

    /// <summary>`m_vecNetworkOrigin`: what the wire wrote (`RecvPropVector( RECVINFO_NAME( m_vecNetworkOrigin, m_vecOrigin ) )`).</summary>
    internal float[] NetworkOrigin { get; } = new float[3];

    /// <summary>`m_angNetworkAngles`.</summary>
    internal float[] NetworkAngles { get; } = new float[3];

    /// <summary>`m_flSimulationTime`, in seconds (`RecvProxy_SimulationTime`, `c_baseentity.cpp:344-370`).</summary>
    public float SimulationTime { get; set; }

    /// <summary>`m_flAnimTime`, in seconds (`RecvProxy_AnimTime`, `:316-342`).</summary>
    public float AnimTime { get; set; }

    /// <summary>`m_hNetworkMoveParent`, as an entity index, or <see cref="NoParent"/>.</summary>
    public int NetworkMoveParent { get; set; } = NoParent;

    /// <summary>`m_iParentAttachment`.</summary>
    public int ParentAttachment { get; set; }

    /// <summary>`m_ubInterpolationFrame`, bumped by the server for a frame that must not interpolate (`EF_NOINTERP`).</summary>
    public byte InterpolationFrame { get; set; }

    /// <summary>`m_nRenderFX == kRenderFxRagdoll`: a ragdoll keeps its own position (`MoveToLastReceivedPosition`, `:3020-3027`).</summary>
    public bool IsRagdollRenderFx { get; set; }

    /// <summary>`IsFollowingEntity()` (`:3176-3179`): bone-merged, `MOVETYPE_NONE`, with a move parent.</summary>
    public bool IsFollowingEntity { get; set; }

    /// <summary>Whether the entity is on `g_InterpolationList` (`m_InterpolationListEntry != 0xFFFF`).</summary>
    public bool IsOnInterpolationList { get; internal set; }

    /// <summary>Whether the entity is on `g_TeleportList`.</summary>
    public bool IsOnTeleportList { get; internal set; }

    /// <summary>`m_VarMap.m_Entries`.</summary>
    internal List<VarMapEntry> Vars { get; } = [];

    /// <summary>`m_VarMap.m_lastInterpolationTime`.</summary>
    internal float LastInterpolationTime { get; set; }

    internal float[] OldOrigin { get; } = new float[3];

    internal float[] OldAngles { get; } = new float[3];

    internal float OldSimulationTime { get; set; }

    internal float OldAnimTime { get; set; }

    internal int OldMoveParent { get; set; } = NoParent;

    internal int OldParentAttachment { get; set; }

    internal byte OldInterpolationFrame { get; set; }

    /// <summary>`Teleported()` (`:2962-2970`): the move parent or its attachment changed.</summary>
    public bool Teleported => OldMoveParent != NetworkMoveParent || OldParentAttachment != ParentAttachment;

    /// <summary>`IsNoInterpolationFrame()` (`c_baseentity.h:2164-2167`).</summary>
    public bool IsNoInterpolationFrame => OldInterpolationFrame != InterpolationFrame;

    /// <summary>The interpolation history of a registered variable, for a test or a snapshot.</summary>
    /// <param name="data">The variable's live array, <see cref="Origin"/> or <see cref="Angles"/>.</param>
    /// <returns>The watcher, or null when the array is not registered.</returns>
    internal InterpolatedVar? WatcherOf(float[] data)
    {
        foreach (VarMapEntry entry in Vars)
        {
            if (ReferenceEquals(entry.Data, data))
            {
                return entry.Watcher;
            }
        }

        return null;
    }

    /// <summary>`MoveToLastReceivedPosition` (`:3020-3027`).</summary>
    internal void MoveToLastReceivedPosition(bool force)
    {
        if (force || !IsRagdollRenderFx)
        {
            NetworkOrigin.CopyTo(Origin, 0);
            NetworkAngles.CopyTo(Angles, 0);
        }
    }
}

/// <summary>`VarMapEntry_t` (`c_baseentity.h`): a watcher, the live data it writes, its latch type and its arming flag.</summary>
/// <param name="watcher">The history.</param>
/// <param name="data">`m_pValue`.</param>
/// <param name="type">`LATCH_*` flags.</param>
internal sealed class VarMapEntry(InterpolatedVar watcher, float[] data, int type)
{
    public InterpolatedVar Watcher { get; } = watcher;

    public float[] Data { get; } = data;

    public int Type { get; } = type;

    /// <summary>`m_bNeedsToInterpolate`, true when added (`c_baseentity.cpp:6404`).</summary>
    public bool NeedsToInterpolate { get; set; } = true;
}
