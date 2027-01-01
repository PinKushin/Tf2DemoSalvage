using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// `C_AnimationLayer` (`client/animationlayer.h:18-76`) as a client gesture writes it: one element of a player's
/// `m_AnimOverlay`, which his send table excludes (`tf_player.cpp:774`), so only his anim state ever writes it.
/// </summary>
/// <remarks>
/// `m_flBlendIn`, `m_flBlendOut` and `m_bClientBlend` are left out: no client path assigns them (the one that would is
/// commented out, `tf_playeranimstate.cpp:1208-1211`), so `BlendWeight` returns at its first line for every gesture.
/// </remarks>
public sealed class AnimationLayer
{
    /// <summary>`m_nSequence`.</summary>
    public int Sequence { get; internal set; }

    /// <summary>`m_flPrevCycle`.</summary>
    public float PrevCycle { get; internal set; }

    /// <summary>`m_flWeight`.</summary>
    public float Weight { get; internal set; }

    /// <summary>`m_nOrder`; `MAX_OVERLAYS` marks the layer unused.</summary>
    public int Order { get; internal set; }

    /// <summary>`m_flPlaybackRate`.</summary>
    public float PlaybackRate { get; internal set; }

    /// <summary>`m_flCycle`.</summary>
    public float Cycle { get; internal set; }

    /// <summary>`m_flLayerAnimtime`.</summary>
    public float LayerAnimtime { get; internal set; }

    /// <summary>`m_flLayerFadeOuttime`.</summary>
    public float LayerFadeOuttime { get; internal set; }

    /// <summary>`Reset()` (`animationlayer.h:64-76`), which leaves `m_nOrder` alone.</summary>
    internal void Reset()
    {
        Sequence = 0;
        PrevCycle = 0f;
        Weight = 0f;
        PlaybackRate = 0f;
        Cycle = 0f;
        LayerAnimtime = 0f;
        LayerFadeOuttime = 0f;
    }
}

/// <summary>
/// `CMultiPlayerAnimState`'s gesture slots on the client (`multiplayer_animstate.cpp:395-771`, `:1257-1317`): seven
/// `GestureSlot_t` over the player's seven overlays, restarted by `DoAnimationEvent` and advanced once a frame by
/// `ComputeGestureSequence` (D283 step 6).
/// </summary>
public sealed class GestureSlots
{
    /// <summary>`GESTURE_SLOT_COUNT` (`multiplayer_animstate.h:78-92`).</summary>
    public const int Count = 7;

    private readonly (bool Active, string? Activity, bool AutoKill)[] _slots = new (bool, string?, bool)[Count];
    private readonly AnimationLayer[] _layers = new AnimationLayer[Count];

    /// <summary>
    /// `InitGestureSlots` (`:395-422`), from the anim state's constructor: `SetNumAnimOverlays( GESTURE_SLOT_COUNT )`, whose
    /// new layers are constructed (`Reset`), then each slot reset, which marks its layer unused.
    /// </summary>
    public GestureSlots()
    {
        for (int slot = 0; slot < Count; slot++)
        {
            _layers[slot] = new AnimationLayer();
            Reset(slot);
        }
    }

    /// <summary>The player's `m_AnimOverlay`, slot by slot.</summary>
    public IReadOnlyList<AnimationLayer> Layers => _layers;

    /// <summary>`GetBasePlayer()`: whose events a slot cut off or finished fires; null fires none.</summary>
    internal ClientEntity? Player { get; set; }

    /// <summary>`IsGestureSlotActive` (`:526-531`).</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>Whether a gesture holds it.</returns>
    public bool IsActive(GestureSlot slot) => _slots[(int)slot].Active;

    /// <summary>Whether any slot is active.</summary>
    internal bool AnyActive => Array.Exists(_slots, static slot => slot.Active);

    /// <summary>`IsGestureSlotPlaying` (`:566-576`): active, and on that activity.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="activity">The activity.</param>
    /// <returns>Whether the slot plays it.</returns>
    public bool IsPlaying(GestureSlot slot, string activity) =>
        _slots[(int)slot].Active && string.Equals(_slots[(int)slot].Activity, activity, StringComparison.OrdinalIgnoreCase);

    /// <summary>`ResetGestureSlots` (`:436-443`).</summary>
    public void ResetAll()
    {
        for (int slot = 0; slot < Count; slot++)
        {
            Reset(slot);
        }
    }

    /// <summary>`ResetGestureSlot( slot )`.</summary>
    /// <param name="slot">The slot.</param>
    public void Reset(GestureSlot slot) => Reset((int)slot);

    /// <summary>
    /// `AddVCDSequenceToGestureSlot`'s client half (`multiplayer_animstate.cpp:693-728`): a scene's sequence at a cycle, under
    /// the activity `ACT_MP_VCD`; no `VerifyAnimLayerInSlot` abandonment, since every slot here holds its layer.
    /// </summary>
    /// <param name="slot">The slot.</param>
    /// <param name="sequence">The sequence.</param>
    /// <param name="cycle">The cycle to start at.</param>
    /// <param name="autoKill">Whether it removes itself at its end.</param>
    public void AddVcd(GestureSlot slot, int sequence, float cycle, bool autoKill)
    {
        int index = (int)slot;
        _slots[index] = (true, VcdActivity, autoKill);
        AnimationLayer layer = _layers[index];
        layer.Sequence = sequence;
        layer.Order = index;
        layer.Weight = 1f;
        layer.PlaybackRate = 1f;
        layer.Cycle = cycle;
        layer.PrevCycle = 0f;
        layer.LayerAnimtime = 0f;
        layer.LayerFadeOuttime = 0f;

#pragma warning disable S1244 // Valve's own test: `flCycle == 0.f ? -1.0 : flCycle` (`:728`).
        SetEventCycle(index, cycle == 0f ? -1f : cycle);
#pragma warning restore S1244
    }

    /// <summary>`m_flOverlayPrevEventCycle[ slot ]`, which a new gesture sets behind its first event.</summary>
    private void SetEventCycle(int slot, float cycle)
    {
        if (Player is { } player)
        {
            player.OverlayEventCycles[slot] = cycle;
        }
    }

    /// <summary>`ACT_MP_VCD`, the activity a scene's gesture is filed under.</summary>
    public const string VcdActivity = "ACT_MP_VCD";

    /// <summary>
    /// `ResetGestureSlot`'s client half (`:448-478`), active or not: "briefly set to 1.0 so we catch the events, before we
    /// reset the slot", then the slot cleared, its layer unused and reset.
    /// </summary>
    private void Reset(int slot)
    {
        _layers[slot].Cycle = 1f;
        Player?.FireToCompletion(_layers[slot]);
        _slots[slot] = (false, null, false);
        _layers[slot].Order = SceneAnimationLayers.MaximumOverlays;
        _layers[slot].Reset();
    }

    /// <summary>
    /// `CTFPlayerAnimState::RestartGesture` (`tf_playeranimstate.cpp:958-963`) over the base (`multiplayer_animstate.cpp:581-611`):
    /// translated once, then, unless the slot already plays the translation, translated again and added; else rewound.
    /// </summary>
    /// <param name="slot">The slot.</param>
    /// <param name="activity">The activity `DoAnimationEvent` asks for.</param>
    /// <param name="autoKill">Whether it removes itself at its end.</param>
    /// <param name="translate">`TranslateActivity`.</param>
    /// <param name="select">The player's `SelectWeightedSequence( activity )`.</param>
    public void Restart(GestureSlot slot, string activity, bool autoKill, Func<string, string> translate, Func<string, int> select)
    {
        ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(select);
        string translated = translate(activity);
        AnimationLayer layer = _layers[(int)slot];

        if (!IsPlaying(slot, translated))
        {
            // "run until the end".
            if (IsActive(slot))
            {
                layer.Cycle = 1f;
                Player?.FireToCompletion(layer);
            }

            Add(slot, translate(translated), autoKill, select);
            return;
        }

        layer.Cycle = 0f;
        layer.PrevCycle = 0f;
    }

    /// <summary>`AddToGestureSlot`'s client half (`:616-655`): abandoned when the activity picks sequence zero or none.</summary>
    private void Add(GestureSlot slot, string activity, bool autoKill, Func<string, int> select)
    {
        int sequence = select(activity);
        if (sequence <= 0)
        {
            return;
        }

        int index = (int)slot;
        _slots[index] = (true, activity, autoKill);
        AnimationLayer layer = _layers[index];
        layer.Sequence = sequence;
        layer.Order = index;
        layer.Weight = 1f;
        layer.PlaybackRate = 1f;
        layer.Cycle = 0f;
        layer.PrevCycle = 0f;
        layer.LayerAnimtime = 0f;
        layer.LayerFadeOuttime = 0f;
        SetEventCycle(index, -1f);
    }

    /// <summary>
    /// `ComputeGestureSequence` (`:1257-1270`) with `UpdateGestureLayer`'s client half (`:1275-1305`): each active slot's
    /// cycle advanced by the frame; past one, its last events fire and an auto-kill slot is reset, which fires them a second
    /// time, and any other is held at one.
    /// </summary>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="gesturePlaybackRate">`GetGesturePlaybackRate()`.</param>
    /// <param name="cycleRate">`GetSequenceCycleRate( hdr, sequence )`.</param>
    public void Update(float frameTime, float gesturePlaybackRate, Func<int, float> cycleRate)
    {
        ArgumentNullException.ThrowIfNull(cycleRate);
        for (int slot = 0; slot < Count; slot++)
        {
            if (!_slots[slot].Active)
            {
                continue;
            }

            AnimationLayer layer = _layers[slot];
            float cycle = layer.Cycle + (cycleRate(layer.Sequence) * frameTime * gesturePlaybackRate * layer.PlaybackRate);
            layer.PrevCycle = layer.Cycle;
            layer.Cycle = cycle;

            if (cycle > 1f)
            {
                Player?.FireToCompletion(layer);
                if (_slots[slot].AutoKill)
                {
                    Reset(slot);
                }
                else
                {
                    layer.Cycle = 1f;
                }
            }
        }
    }
}
