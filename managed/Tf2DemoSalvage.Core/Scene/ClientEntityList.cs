using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The clocks one client frame reads.</summary>
/// <param name="CurTime">`gpGlobals->curtime`: the frame's interpolation time and the prune's clock.</param>
/// <param name="Interpolation">`GetInterpolationAmount` (`c_baseentity.cpp:5916`), the same for every variable here.</param>
/// <param name="LastTimeStamp">
/// `engine->GetLastTimeStamp()`, the last server tick received, in seconds. `g_flLastPacketTimestamp` is the same value
/// kept so the engine is not asked again (`interpolatedvar.h:46`).
/// </param>
public readonly record struct ClientFrameClock(float CurTime, float Interpolation, float LastTimeStamp);

/// <summary>
/// The client's entity list and the two lists `C_BaseEntity` keeps for interpolation, `g_InterpolationList` and
/// `g_TeleportList` (`c_baseentity.cpp:6282-6313`): what a packet's entity update does to an entity's history, and what
/// a drawn frame does to every entity on the list (D283 subscriber 2).
/// </summary>
/// <remarks>
/// A packet calls <see cref="PreDataUpdate"/> for an entity, writes the wire's fields into it, then calls
/// <see cref="PostDataUpdate"/>, in that order (`CL_PreprocessEntities`, `CL_PostReadMessages`). A frame calls
/// <see cref="InterpolateServerEntities"/> once.
/// </remarks>
/// <param name="shouldInterpolate">
/// `ShouldInterpolate()` (`c_baseentity.cpp:3029-3053`): the view entity, or a visible entity with a model, or one with a
/// child that should. It reads the renderer's visibility, so the caller answers it.
/// </param>
/// <param name="modelFacts">
/// A model's studio header, which `OnNewModel` reads (`c_baseanimating.cpp:1021-1189`); null for a path with none, and for
/// every path when no install is given, which is the engine's `GetModelPtr()` null.
/// </param>
public sealed class ClientEntityList(Func<ClientEntity, bool> shouldInterpolate, Func<string, ModelFacts?>? modelFacts = null)
{
    private readonly Dictionary<int, ClientEntity> _entities = [];

    // ponytail: List.Remove is linear in the list's length; the engine's CUtlLinkedList removes in constant time. A
    // match holds a few hundred interpolating entities, so a linked list waits until a measurement shows the cost.
    private readonly List<ClientEntity> _interpolationList = [];
    private readonly List<ClientEntity> _teleportList = [];

    /// <summary>`g_InterpolationList`, in its order.</summary>
    public IReadOnlyList<ClientEntity> InterpolationList => _interpolationList;

    /// <summary>`g_TeleportList`, in its order.</summary>
    public IReadOnlyList<ClientEntity> TeleportList => _teleportList;

    /// <summary>The entity at an index, or null.</summary>
    /// <param name="index">The entity index.</param>
    /// <returns>The entity.</returns>
    public ClientEntity? Get(int index) => _entities.GetValueOrDefault(index);

    /// <summary>A new entity at an index, replacing any there (`DATA_UPDATE_CREATED`).</summary>
    /// <param name="index">The entity index.</param>
    /// <param name="animating">Whether the class is a `C_BaseAnimating`.</param>
    /// <returns>The entity, to be passed to <see cref="PreDataUpdate"/> with created set.</returns>
    public ClientEntity Create(int index, bool animating = false)
    {
        Remove(index);
        ClientEntity entity = new(index, animating);
        _entities[index] = entity;
        return entity;
    }

    /// <summary>Deletes an entity, taking it off both lists (`~C_BaseEntity`, `UpdateOnRemove`).</summary>
    /// <param name="index">The entity index.</param>
    public void Remove(int index)
    {
        if (_entities.Remove(index, out ClientEntity? entity))
        {
            RemoveFromInterpolationList(entity);
            RemoveFromTeleportList(entity);
        }
    }

    /// <summary>`PreDataUpdate` (`c_baseentity.cpp:2149-2200`), with `OnPreDataChanged` (`:3303-3307`).</summary>
    /// <param name="entity">The entity about to be written.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    public static void PreDataUpdate(ClientEntity entity, bool created)
    {
        ArgumentNullException.ThrowIfNull(entity);

        // `C_BaseAnimating::PreDataUpdate` keeps the cycle before the base restores it (`c_baseanimating.cpp:4644-4664`).
        entity.OldCycle = entity.Cycle[0];
        entity.OldMoveParent = entity.NetworkMoveParent;
        entity.OldParentAttachment = entity.ParentAttachment;

        if (!created)
        {
            foreach (VarMapEntry entry in entity.Vars)
            {
                entry.Watcher.RestoreToLastNetworked(entry.Data);
            }
        }

        entity.NetworkOrigin.CopyTo(entity.OldOrigin, 0);
        entity.NetworkAngles.CopyTo(entity.OldAngles, 0);
        entity.OldAnimTime = entity.AnimTime;
        entity.OldSimulationTime = entity.SimulationTime;
        entity.OldInterpolationFrame = entity.InterpolationFrame;
    }

    /// <summary>`PostDataUpdate` (`c_baseentity.cpp:2538-2657`), the interpolation half.</summary>
    /// <param name="entity">The entity the wire just wrote.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    /// <param name="clock">The frame's clocks.</param>
    public void PostDataUpdate(ClientEntity entity, bool created, ClientFrameClock clock)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.MoveToLastReceivedPosition(created && entity.IsRagdollRenderFx);

#pragma warning disable S1244 // Valve's own exact compares (`:2570-2573`): any change at all is a change.
        bool animTimeChanged = entity.AnimTime != entity.OldAnimTime;
        bool simTimeChanged = entity.SimulationTime != entity.OldSimulationTime;
#pragma warning restore S1244
        bool originChanged = !entity.OldOrigin.AsSpan().SequenceEqual(entity.Origin);
        bool anglesChanged = !entity.OldAngles.AsSpan().SequenceEqual(entity.Angles);

        if (animTimeChanged)
        {
            OnLatchInterpolatedVariables(entity, ClientEntity.LatchAnimationVar, clock);
        }

        if (originChanged || anglesChanged || simTimeChanged)
        {
            OnLatchInterpolatedVariables(entity, ClientEntity.LatchSimulationVar, clock);
        }

        // `ValidateModelIndex` (`:2609`): `SetModelPointer` runs `OnNewModel` when the model changes.
        if (!string.Equals(entity.ModelPath, entity.LoadedModelPath, StringComparison.Ordinal))
        {
            OnNewModel(entity, clock.CurTime);
        }

        if (created)
        {
            ResetLatched(entity, clock.CurTime);
        }

        if (entity.Teleported || entity.IsNoInterpolationFrame)
        {
            AddToTeleportList(entity);
        }

        if (entity.IsAnimating)
        {
            AnimatingPostDataUpdate(entity, clock.CurTime);
        }
    }

    /// <summary>
    /// `C_BaseAnimating::OnNewModel`'s interpolation half (`c_baseanimating.cpp:1021-1189`). With no studio header it
    /// returns before any of it (`:1042-1043`, `:1070-1072`); `UpdateRelevantInterpolatedVars` (`:1186`, `:872-884`) then
    /// re-adds the variables the constructor added, which changes nothing for a server entity with sequences.
    /// </summary>
    /// <remarks>
    /// Not ported: `SetSequence`'s check against the model's sequence count (`:1172-1175`), which the facts do not carry.
    /// </remarks>
    private void OnNewModel(ClientEntity entity, float curtime)
    {
        entity.LoadedModelPath = entity.ModelPath;
        entity.Model = entity.ModelPath is { } path ? modelFacts?.Invoke(path) : null;

        if (!entity.IsAnimating || entity.Model is not { } model)
        {
            return;
        }

        // `m_iv_flPoseParameter.SetMaxCount( numposeparams )` and each one's loop (`:1124-1138`); a server entity's
        // parameters are not zeroed (`IsServerEntity`, `:1134`).
        InterpolatedVar poses = entity.WatcherOf(entity.PoseParameters)!;
        poses.SetMaxCount(model.PoseParameterLoops.Count, curtime, entity.PoseParameters);
        for (int i = 0; i < Math.Min(model.PoseParameterLoops.Count, poses.MaxCount); i++)
        {
            poses.SetLooping(model.PoseParameterLoops[i], i);
        }

        // The controllers: `SetMaxCount`, each one's loop by its rotation, then `SetBoneController( i, 0.0 )` writes the
        // live value only (`:1140-1149`).
        int controllers = Math.Min(model.BoneControllers.Count, ClientEntity.MaxBoneControllers);
        InterpolatedVar encoded = entity.WatcherOf(entity.EncodedControllers)!;
        encoded.SetMaxCount(controllers, curtime, entity.EncodedControllers);
        for (int i = 0; i < controllers; i++)
        {
            encoded.SetLooping(model.BoneControllers[i].Rotates, i);
            entity.EncodedControllers[i] = ModelBoneController.EncodedZero(model.BoneControllers, i);
        }

        // "If we didn't have a model before, then we might need to go in the interpolation list now." (`:1156-1158`)
        if (shouldInterpolate(entity))
        {
            AddToInterpolationList(entity);
        }

        // `ShouldResetSequenceOnNewModel` (`:6548-6551`), then `SetSequence` (`:1170-1178`).
        if (!entity.ReceivedSequence)
        {
            entity.Sequence = 0;
        }
    }

    /// <summary>`C_BaseAnimating::PostDataUpdate` after the base (`c_baseanimating.cpp:4685-4750`), its interpolation half.</summary>
    private static void AnimatingPostDataUpdate(ClientEntity entity, float curtime)
    {
        if (entity.ClientSideAnimation)
        {
            entity.Cycle[0] = entity.OldCycle;
        }

        // "reset prev cycle if new sequence", unless the model is a static prop or there is no header (`:4737-4749`).
        if (entity.NewSequenceParity != entity.PrevNewSequenceParity && entity.Model is { StaticProp: false })
        {
            entity.WatcherOf(entity.Cycle)!.Reset(curtime, entity.Cycle);
        }
    }

    /// <summary>
    /// `InterpolateServerEntities` (`c_baseentity.cpp:3219-3265`): the teleport list, then every entity on the
    /// interpolation list.
    /// </summary>
    /// <param name="clock">The frame's clocks.</param>
    /// <param name="interpolate">`s_bInterpolate`: `cl_interpolate`, not a timedemo, not paused.</param>
    /// <param name="extrapolate">`cl_extrapolate` and not paused.</param>
    public void InterpolateServerEntities(ClientFrameClock clock, bool interpolate, bool extrapolate)
    {
        float? lastTimeStamp = extrapolate ? clock.LastTimeStamp : null;
        ProcessTeleportList(clock.CurTime);

        // ProcessInterpolatedList (`:3123-3136`): an entity can leave the list while it is walked, so walk a copy.
        foreach (ClientEntity entity in _interpolationList.ToArray())
        {
            Interpolate(entity, clock, interpolate, lastTimeStamp);
        }
    }

    /// <summary>`OnLatchInterpolatedVariables` (`c_baseentity.cpp:2806-2836`) with `GetLastChangeTime` (`:5964-5992`).</summary>
    private void OnLatchInterpolatedVariables(ClientEntity entity, int flags, ClientFrameClock clock)
    {
        float changeTime = entity.SimulationTime;
#pragma warning disable S1244 // Valve's own exact compare: `if ( st == 0.0f )` (`:5982`).
        if (changeTime == 0f)
#pragma warning restore S1244
        {
            changeTime = clock.CurTime;
        }

        if ((flags & ClientEntity.LatchAnimationVar) != 0)
        {
            changeTime = entity.AnimTime;
        }

        foreach (VarMapEntry entry in entity.Vars)
        {
            if ((entry.Type & flags) != 0
                && entry.Watcher.NoteChanged(clock.CurTime, changeTime, clock.Interpolation, entry.Data, clock.LastTimeStamp))
            {
                entry.NeedsToInterpolate = true;
            }
        }

        if (shouldInterpolate(entity))
        {
            AddToInterpolationList(entity);
        }
    }

    /// <summary>`ResetLatched` (`:5879-5885`) through `Interp_Reset` (`:5866-5877`).</summary>
    private static void ResetLatched(ClientEntity entity, float curtime)
    {
        foreach (VarMapEntry entry in entity.Vars)
        {
            entry.Watcher.Reset(curtime, entry.Data);
        }
    }

    /// <summary>
    /// `ProcessTeleportList` (`:3056-3082`). An entity flagged no-interpolation stays on the list and is reset every frame
    /// until the next packet's `PreDataUpdate` copies the frame counter.
    /// </summary>
    private void ProcessTeleportList(float curtime)
    {
        foreach (ClientEntity entity in _teleportList.ToArray())
        {
            if (entity.Teleported || entity.IsNoInterpolationFrame)
            {
                entity.OldMoveParent = entity.NetworkMoveParent;
                entity.OldParentAttachment = entity.ParentAttachment;
                entity.MoveToLastReceivedPosition(true);
                ResetLatched(entity, curtime);
            }
            else
            {
                RemoveFromTeleportList(entity);
            }
        }
    }

    /// <summary>`C_BaseEntity::Interpolate` (`:2914-2938`) through `BaseInterpolatePart1` (`:2838-2872`).</summary>
    private void Interpolate(ClientEntity entity, ClientFrameClock clock, bool interpolate, float? lastTimeStamp)
    {
        if (entity.IsFollowingEntity || !interpolate)
        {
            entity.MoveToLastReceivedPosition(false);
            RemoveFromInterpolationList(entity);
            return;
        }

        // `C_BaseAnimating::Interpolate` (`c_baseanimating.cpp:4457-4493`): the cycle loops as its sequence does. Its
        // `m_pRagdoll` return is for a client-side ragdoll, which this list does not hold.
        if (entity.IsAnimating && !entity.ClientSideAnimation)
        {
            entity.WatcherOf(entity.Cycle)!.SetLooping(entity.Model?.SequenceLoops?.Invoke(entity.Sequence) ?? false, 0);
        }

        if (InterpInterpolate(entity, clock, lastTimeStamp))
        {
            RemoveFromInterpolationList(entity);
        }
    }

    /// <summary>`Interp_Interpolate` (`c_baseentity.cpp:861-893`).</summary>
    private static bool InterpInterpolate(ClientEntity entity, ClientFrameClock clock, float? lastTimeStamp)
    {
        bool noMoreChanges = true;
        if (clock.CurTime < entity.LastInterpolationTime)
        {
            foreach (VarMapEntry entry in entity.Vars)
            {
                entry.NeedsToInterpolate = true;
            }
        }

        entity.LastInterpolationTime = clock.CurTime;

        foreach (VarMapEntry entry in entity.Vars)
        {
            if (!entry.NeedsToInterpolate)
            {
                continue;
            }

            if (entry.Watcher.Interpolate(clock.CurTime, clock.Interpolation, entry.Data, entry.Watcher.Looping, [], lastTimeStamp))
            {
                entry.NeedsToInterpolate = false;
            }
            else
            {
                noMoreChanges = false;
            }
        }

        return noMoreChanges;
    }

    private void AddToInterpolationList(ClientEntity entity)
    {
        if (!entity.IsOnInterpolationList)
        {
            _interpolationList.Add(entity);
            entity.IsOnInterpolationList = true;
        }
    }

    private void RemoveFromInterpolationList(ClientEntity entity)
    {
        if (entity.IsOnInterpolationList)
        {
            _interpolationList.Remove(entity);
            entity.IsOnInterpolationList = false;
        }
    }

    private void AddToTeleportList(ClientEntity entity)
    {
        if (!entity.IsOnTeleportList)
        {
            _teleportList.Add(entity);
            entity.IsOnTeleportList = true;
        }
    }

    private void RemoveFromTeleportList(ClientEntity entity)
    {
        if (entity.IsOnTeleportList)
        {
            _teleportList.Remove(entity);
            entity.IsOnTeleportList = false;
        }
    }
}
