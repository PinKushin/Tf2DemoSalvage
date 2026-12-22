using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One <c>GESTURE</c>, <c>SEQUENCE</c> or <c>LOOP</c> event as <c>CChoreoScene::m_Events</c> holds it: the events that reach a
/// player's body, which the client's scene plays on its own clock (D283).
/// </summary>
/// <param name="Type"><c>CChoreoEvent::EVENTTYPE</c>: <see cref="Gesture"/>, <see cref="Sequence"/> or <see cref="Loop"/>.</param>
/// <param name="Name"><c>GetName()</c>; one named <c>NULL</c> is ignored (<c>c_sceneentity.cpp:463</c>, <c>:903</c>).</param>
/// <param name="Start"><c>GetStartTime()</c>.</param>
/// <param name="End"><c>GetEndTime()</c>, −1 for none.</param>
/// <param name="Parameters">A gesture's sequence name, or a loop's time to fold back to.</param>
/// <param name="Actor">The actor's index in the scene (<c>FindActorIndex</c>), −1 for none.</param>
/// <param name="Channel">The channel's index among every actor's channels, −1 for none.</param>
/// <param name="LoopCount">A loop's <c>GetLoopCount()</c>, −1 for ever.</param>
public readonly record struct SceneChoreoEvent(
    byte Type, string Name, float Start, float End, string Parameters, int Actor, int Channel, int LoopCount)
{
    /// <summary><c>CChoreoEvent::GESTURE</c>.</summary>
    public const byte Gesture = 6;

    /// <summary><c>CChoreoEvent::SEQUENCE</c>.</summary>
    public const byte Sequence = 7;

    /// <summary><c>CChoreoEvent::LOOP</c>.</summary>
    public const byte Loop = 12;

    /// <summary><c>HasEndTime()</c>: <c>m_flEndTime != -1.0f</c>, an exact sentinel compare.</summary>
#pragma warning disable S1244 // the engine's own sentinel test, exact by design
    public bool HasEndTime => End != -1f;
#pragma warning restore S1244

    /// <summary>Whether <c>C_SceneEntity</c> ignores it by name.</summary>
    public bool IsNull => string.Equals(Name, "NULL", System.StringComparison.OrdinalIgnoreCase);
}

/// <summary>One ramp sample: <c>GetFloat</c> time, <c>GetUnsignedChar</c> / 255 value (<c>choreoevent.cpp:4385</c>).</summary>
/// <param name="Time">Seconds into the event.</param>
/// <param name="Value">0 to 1.</param>
public readonly record struct SceneCurveSample(float Time, float Value);

/// <summary>One weight of a flex setting, its key already a controller name (<c>flexweight_t</c>).</summary>
/// <param name="Controller">The controller it pulls.</param>
/// <param name="Weight">Toward this value, in the controller's own range.</param>
/// <param name="Influence">How hard, before the event's intensity.</param>
public readonly record struct SceneExpressionWeight(string Controller, float Weight, float Influence);

/// <summary>One <c>EXPRESSION</c> event, its setting already read out of its <c>.vfe</c> (B513).</summary>
/// <param name="Start">Scene seconds it begins.</param>
/// <param name="End">Scene seconds it ends; an event without an end is not carried (<c>c_baseflex.cpp:1743</c>).</param>
/// <param name="Ramp">Its intensity ramp, in seconds from <paramref name="Start"/>.</param>
/// <param name="Weights">The setting's weights, in file order.</param>
public sealed record SceneExpression(
    float Start,
    float End,
    IReadOnlyList<SceneCurveSample> Ramp,
    IReadOnlyList<SceneExpressionWeight> Weights);

/// <summary>One flex sample, <c>choreoevent.cpp:4477-4481</c>: time, value / 255, curve type.</summary>
/// <param name="Time">Seconds into the event.</param>
/// <param name="Value">0 to 1, in the track's own range.</param>
/// <param name="CurveType">
/// <c>MAKE_CURVE_TYPE( left, right )</c> (interpolatortypes.h:40): the LOW byte is the right (outbound) interpolator, the
/// next the left. As read; <c>CExpressionSample</c> keeps only 15 bits (expressionsample.h:62).
/// </param>
public readonly record struct SceneFlexSample(float Time, float Value, int CurveType);

/// <summary>One flex animation track, as the binary restore leaves it (no edge info is stored).</summary>
/// <param name="Controller">The controller's name; a combo track prefixes <c>right_</c>/<c>left_</c>.</param>
/// <param name="Active">Flag bit 0.</param>
/// <param name="Combo">Flag bit 1: a stereo track with a balance curve.</param>
/// <param name="Min">The track's range bottom.</param>
/// <param name="Max">Its top.</param>
/// <param name="Samples">The magnitude curve, type 0.</param>
/// <param name="Balance">The balance curve, type 1, for a combo track.</param>
public sealed record SceneFlexTrack(
    string Controller,
    bool Active,
    bool Combo,
    float Min,
    float Max,
    IReadOnlyList<SceneFlexSample> Samples,
    IReadOnlyList<SceneFlexSample> Balance);

/// <summary>One <c>FLEXANIMATION</c> event (B513).</summary>
/// <param name="Start">Scene seconds it begins.</param>
/// <param name="End">Scene seconds it ends; one without an end is not carried (<c>c_baseflex.cpp:1733</c>).</param>
/// <param name="Ramp">Its intensity ramp, in seconds from <paramref name="Start"/>.</param>
/// <param name="Tracks">Its tracks.</param>
public sealed record SceneFlexAnimation(
    float Start,
    float End,
    IReadOnlyList<SceneCurveSample> Ramp,
    IReadOnlyList<SceneFlexTrack> Tracks);

/// <summary>
/// What a compiled scene does to the player it animates, resolved once (B351).
/// </summary>
/// <remarks>
/// **Resolved once per scene rather than per player per tick.** Turning a filename into this costs a
/// CRC search, an LZMA decompression and an event walk, and a taunt lasting five seconds is three
/// hundred sampled ticks — so the same arrangement the weapon roles use applies: read what the
/// recording actually mentions, up front, and hand out an immutable answer
/// (`docs/memory/a-lazy-cache-makes-reading-a-write.md`).
/// </remarks>
public sealed record SceneTaunt
{
    /// <summary>
    /// The scene's <c>EXPRESSION</c> events, in the order the engine adds them to the actor (start time, then the
    /// longer first — <c>CChoreoScene::EventLess</c>, <c>choreoscene.cpp:2565</c>) — B513.
    /// </summary>
    public IReadOnlyList<SceneExpression> Expressions { get; init; } = [];

    /// <summary>The scene's <c>FLEXANIMATION</c> events, in the same order as <see cref="Expressions"/> (B513).</summary>
    public IReadOnlyList<SceneFlexAnimation> FlexAnimations { get; init; } = [];

    /// <summary>The scene's own ramp, <c>m_SceneRamp</c>; empty is a constant 1.</summary>
    public IReadOnlyList<SceneCurveSample> SceneRamp { get; init; } = [];

    /// <summary>The scene's gesture, sequence and loop events in <c>m_Events</c> order, the file's, for the client scene (D283).</summary>
    public IReadOnlyList<SceneChoreoEvent> Events { get; init; } = [];

    /// <summary>
    /// `FindAdjustedStartTime` (`choreoscene.cpp:2216-2243`) over every event, the speak latency 0 since the client never
    /// sets it: where `ResetSimulation` puts the scene's clock, 0 unless an event starts before it.
    /// </summary>
    public float EarliestTime { get; init; }

    /// <summary>The scene's duration — the latest event end — which the scene ramp closes at.</summary>
    public float Duration { get; init; }
}
