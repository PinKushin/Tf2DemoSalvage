using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>The scene the client holds now: its players, its props and what the draw asks of them.</summary>
/// <remarks>
/// **Nothing here takes a tick, because the engine's client has only now** (D283): <see cref="Run"/> plays to a moment and
/// every other member reads what stands there. An interface so a test can hand the draw a scene without a demo; the
/// production source is <see cref="DemoMoments"/>.
///
/// **Buffers are passed in rather than returned**: a moment is rebuilt every frame.
/// </remarks>
public interface IMomentSource
{
    /// <summary>Seconds per tick, as the recording server ran: a server setting, not a constant.</summary>
    public float IntervalPerTick { get; }

    /// <summary>Plays to the moment a frame shows. A source with one fixed scene has nothing to do.</summary>
    /// <param name="tick">The moment, which may fall between ticks.</param>
    /// <param name="playing">False while the viewer pauses, which holds the frame drawn (B399, D279).</param>
    public void Run(double tick, bool playing)
    {
    }

    /// <summary>Fills a buffer with the players the client holds.</summary>
    /// <param name="into">The buffer to fill; cleared first.</param>
    public void PlayersInto(IList<ScenePlayer> into);

    /// <summary>Fills a buffer with the props the client draws.</summary>
    /// <param name="into">The buffer to fill; cleared first.</param>
    public void PropsInto(IList<SceneProp> into);

    /// <summary>The round the game rules are in, or null when the demo does not say.</summary>
    /// <remarks>
    /// A spawn's team wall is drawn to nobody once the round is won (<c>c_func_respawnroom.cpp:47</c>). Every pre-2009
    /// specimen carries no game rules entity at all.
    /// </remarks>
    public int? RoundState => null;

    /// <summary>
    /// The holiday half of the local player's `GetVisionFilterFlags` (c_tf_player.cpp:8090-8095):
    /// `TF_VISION_FILTER_HALLOWEEN` (2) during Halloween or a full moon, else 0.
    /// </summary>
    public int HolidayVisionFlags => 0;

    /// <summary>
    /// The render's <c>g_nLocalPlayerVisionFlags</c> and <c>g_nLocalPlayerVisionFlagsWeaponsCheck</c>; null before the
    /// install's facts are known.
    /// </summary>
    public (int Vision, int WeaponVision)? Vision => null;

    /// <summary>`m_halloweenScenario` (<see cref="SceneGameRules.HalloweenScenario"/>); 0 with no game rules, 4 is Hightower.</summary>
    public int HalloweenScenario => 0;

    /// <summary>The local player: whoever recorded the demo, SourceTV's own client included; null before a map is up (B354).</summary>
    public int? Recorder => null;

    /// <summary>`gpGlobals->curtime`.</summary>
    public float ServerTime => 0f;

    /// <summary>The client's clocks as its packets ran them (<see cref="MomentInfo.Clock"/>).</summary>
    public ClientClock Clock => ClientClock.None;

    /// <summary>The local player's charge-glow cool-down (<see cref="Core.Scene.LocalChargeGlow"/>), or null.</summary>
    public float? LocalChargeGlow => null;

    /// <summary>`vieweffects`' shake as the frame's view left it (<see cref="Core.Scene.DemoHost.Shake"/>); none for a source with no view.</summary>
    public (System.Numerics.Vector3 Offset, float Angle) Shake => default;

    /// <summary>A no-draw entity's prop, such as a holstered weapon, which the props leave out.</summary>
    /// <param name="entity">The entity's slot.</param>
    /// <returns>Its prop, hidden, or null when nothing occupies the slot.</returns>
    public SceneProp? HiddenProp(int entity) => null;

    /// <summary>The model an entity names, drawn or not (D283 group D).</summary>
    /// <param name="entity">The entity's slot.</param>
    /// <returns>The model path, or null when nothing occupies the slot.</returns>
    public string? ModelOf(int entity) => null;

    /// <summary>A player as his last packet left him, in the PVS or out of it (B69).</summary>
    /// <param name="entity">The player's slot.</param>
    /// <returns>The player, or null when the slot holds none.</returns>
    public ScenePlayer? LastReceived(int entity) => null;

    /// <summary>Every precache arrival the recording carries, in read order (D283 group D).</summary>
    public IReadOnlyList<PrecacheArrival> Precached => [];

    /// <summary>The players out of the PVS, which no one draws and `UpdateLookAt` still finds (B725).</summary>
    public IReadOnlyList<SceneDormantPlayer> DormantPlayers => [];

    /// <summary>Whether an entity is dormant: out of the snapshot, still on the client (<c>IsDormant()</c>).</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>Whether it is.</returns>
    public bool IsDormant(int entity) => false;
}
