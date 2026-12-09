using System;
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

    /// <summary>`MAXSTUDIOPOSEPARAM` (`studio.h`): `m_flPoseParameter`'s length.</summary>
    public const int MaxPoseParameters = 24;

    /// <summary>`MAXSTUDIOBONECTRLS` (`studio.h`): `m_flEncodedController`'s length.</summary>
    public const int MaxBoneControllers = 4;

    internal ClientEntity(int index, bool animating = false)
    {
        Index = index;
        IsAnimating = animating;

        // AddVar puts each interpolated entry at the head (`c_baseentity.cpp:6411`), so the later one is first.
        Vars.Add(new VarMapEntry(new InterpolatedVar(3) { Angles = true }, Angles, LatchSimulationVar));
        Vars.Add(new VarMapEntry(new InterpolatedVar(3), Origin, LatchSimulationVar));

        if (animating)
        {
            // `AddBaseAnimatingInterpolatedVars` from the constructor (`c_baseanimating.cpp:694`, `:887-897`): the encoded
            // controllers, the pose parameters, then the cycle, each to the head. The cycle is excluded from automatic
            // interpolation only for client-side animation, which the constructor has not set yet (`:714`), and a later
            // `AddVar` of a registered variable changes nothing (`c_baseentity.cpp:6385-6389`).
            Vars.Insert(0, new VarMapEntry(new InterpolatedVar(MaxBoneControllers), EncodedControllers, LatchAnimationVar));
            Vars.Insert(0, new VarMapEntry(new InterpolatedVar(MaxPoseParameters), PoseParameters, LatchAnimationVar));
            Vars.Insert(0, new VarMapEntry(new InterpolatedVar(1), Cycle, LatchAnimationVar));
        }
    }

    /// <summary>The entity index.</summary>
    public int Index { get; }

    /// <summary>Whether the client class is a `C_BaseAnimating`: its send table descends from `DT_BaseAnimating`.</summary>
    public bool IsAnimating { get; }

    /// <summary>`m_flCycle`.</summary>
    internal float[] Cycle { get; } = new float[1];

    /// <summary>`m_flPoseParameter`, normalised.</summary>
    internal float[] PoseParameters { get; } = new float[MaxPoseParameters];

    /// <summary>`m_flEncodedController`.</summary>
    internal float[] EncodedControllers { get; } = new float[MaxBoneControllers];

    /// <summary>`m_nSequence`.</summary>
    public int Sequence { get; set; }

    /// <summary>`m_bReceivedSequence` (`SetReceivedSequence`, `c_baseanimating.cpp:6540-6543`).</summary>
    public bool ReceivedSequence { get; set; }

    /// <summary>`m_nNewSequenceParity`.</summary>
    public int NewSequenceParity { get; set; }

    /// <summary>`m_nPrevNewSequenceParity`, -1 from the constructor (`c_baseanimating.cpp:716`).</summary>
    public int PrevNewSequenceParity { get; private set; } = -1;

    /// <summary>`m_bClientSideAnimation`.</summary>
    public bool ClientSideAnimation { get; set; }

    /// <summary>`m_flOldCycle`, kept by `PreDataUpdate` before the restore (`c_baseanimating.cpp:4648`).</summary>
    internal float OldCycle { get; set; }

    /// <summary>The model `m_nModelIndex` names, as the precache table resolves it.</summary>
    public string? ModelPath { get; set; }

    /// <summary>The model `SetModelPointer` last took, which `OnNewModel` ran for.</summary>
    internal string? LoadedModelPath { get; set; }

    /// <summary>The loaded model's studio header facts, or null with no header (`GetModelPtr()` null).</summary>
    public ModelFacts? Model { get; internal set; }

    /// <summary>
    /// `MaintainSequenceTransitions`' parity copy (`c_baseanimating.cpp:1835`), which runs in bone setup: the renderer calls
    /// it for an entity it sets up. Until it does, every update with a new parity resets the cycle's history.
    /// </summary>
    public void MaintainSequenceTransitions() => PrevNewSequenceParity = NewSequenceParity;

    /// <summary>`m_vecOrigin`: what is drawn, written by interpolation.</summary>
    internal float[] Origin { get; } = new float[3];

    /// <summary>`m_angRotation`.</summary>
    internal float[] Angles { get; } = new float[3];

    /// <summary>A pose moved to where this entity is drawn: its interpolated origin and angles.</summary>
    /// <param name="pose">The pose, whose other fields are kept.</param>
    /// <returns>The pose at <see cref="Origin"/> and <see cref="Angles"/>.</returns>
    public ScenePose Placed(ScenePose pose) =>
        pose with { X = Origin[0], Y = Origin[1], Z = Origin[2], Pitch = Angles[0], Yaw = Angles[1], Roll = Angles[2] };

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

    /// <summary>Whether the client class is a `C_BasePlayer`: its send table descends from `DT_BasePlayer`.</summary>
    public bool IsPlayer { get; internal set; }

    /// <summary>
    /// Whether the client class is `C_SpotlightEnd`, whose `ShouldInterpolate` is always true because it has no model
    /// (`c_spotlight_end.cpp:81-90`).
    /// </summary>
    public bool IsSpotlightEnd { get; internal set; }

    /// <summary>`EF_NODRAW` (`const.h`).</summary>
    public const int NoDrawEffect = 0x020;

    /// <summary>`m_nRenderMode`; `SetRenderMode` only stores it (`c_baseentity.cpp:5651-5654`).</summary>
    public int RenderMode { get; set; }

    /// <summary>`m_fEffects`, written through <see cref="ClientEntityList.SetEffects"/>.</summary>
    public int Effects { get; internal set; }

    /// <summary>`m_bDormant`: true from the constructor (`c_baseentity.cpp:996`) until `SHOULDTRANSMIT_START`.</summary>
    public bool IsDormant { get; internal set; } = true;

    /// <summary>`IsVisible()`: `m_hRender != INVALID_CLIENT_RENDER_HANDLE`, which `UpdateVisibility` sets (`:1422-1431`).</summary>
    public bool HasRenderHandle { get; internal set; }

    /// <summary>`m_bOldShouldDraw`, kept by `PreDataUpdate` (`:2199`).</summary>
    internal bool OldShouldDraw { get; set; }

    /// <summary>
    /// `ShouldDraw()` (`:1437-1451`): not `kRenderNone`, a model, no `EF_NODRAW`, not the world. The model is the one
    /// `SetModelPointer` took, not the wire's index.
    /// </summary>
    public bool ShouldDraw =>
        RenderMode != RenderModes.None && !string.IsNullOrEmpty(LoadedModelPath) && (Effects & NoDrawEffect) == 0 && Index != 0;

    /// <summary>
    /// `m_hNetworkMoveParent.Get()`: the slot <see cref="NetworkMoveParent"/>'s handle resolves to, serial checked, or null
    /// for none, as the receive resolves it against the entity table.
    /// </summary>
    public int? ResolvedMoveParent { get; set; }

    /// <summary>`m_pMoveParent`: the entity `HierarchySetParent` linked this one under (`:2385-2408`).</summary>
    public ClientEntity? MoveParent { get; internal set; }

    /// <summary>The move children, `FirstMoveChild` then each `NextMovePeer`.</summary>
    internal List<ClientEntity> MoveChildren { get; } = [];

    /// <summary>Whether the entity is on `g_InterpolationList` (`m_InterpolationListEntry != 0xFFFF`).</summary>
    public bool IsOnInterpolationList { get; internal set; }

    /// <summary>Whether the entity is on `g_TeleportList`.</summary>
    public bool IsOnTeleportList { get; internal set; }

    /// <summary>`m_VarMap.m_Entries`.</summary>
    internal List<VarMapEntry> Vars { get; } = [];

    /// <summary>A layer's floats: `m_nSequence`, `m_flCycle`, `m_flPrevCycle`, `m_flWeight`, `m_nOrder`.</summary>
    internal const int LayerSequence = 0;

    internal const int LayerCycle = 1;

    internal const int LayerPrevCycle = 2;

    internal const int LayerWeight = 3;

    internal const int LayerOrder = 4;

    internal const int LayerFields = 5;

    /// <summary>
    /// `C_AnimationLayer`'s `Lerp`, `LoopingLerp` and their hermites (`client/animationlayer.h:111-170`): the sequence, the
    /// prev cycle and the order from the newer entry, the cycle on the curve, the weight linear.
    /// </summary>
    internal static readonly LatchedComponent[] LayerKinds =
        [LatchedComponent.Newer, LatchedComponent.Curve, LatchedComponent.Newer, LatchedComponent.Linear, LatchedComponent.Newer];

    /// <summary>
    /// `m_AnimOverlay` with `m_iv_AnimOverlay`, element by element: each entry's data is the live `C_AnimationLayer` and its
    /// watcher that element's `CInterpolatedVar&lt; C_AnimationLayer &gt;` (`c_baseanimatingoverlay.cpp:67-111`). Empty for
    /// an entity whose class sends no `overlay_vars`, a player among them (`tf_player.cpp:774`).
    /// </summary>
    internal List<VarMapEntry> Layers { get; } = [];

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

    /// <summary>How each float blends: empty for a float or vector, a struct's own `Lerp` for a layer.</summary>
    public ReadOnlyMemory<LatchedComponent> Kinds { get; init; }

    /// <summary>`m_bNeedsToInterpolate`, true when added (`c_baseentity.cpp:6404`).</summary>
    public bool NeedsToInterpolate { get; set; } = true;
}
