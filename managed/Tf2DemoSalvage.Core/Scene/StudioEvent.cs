namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One animation event a sequence fires, as the client holds it once the model is loaded.</summary>
/// <param name="Cycle">Where in the sequence it fires, nought to one.</param>
/// <param name="Id">The event id — the shared event's index for the new system, literal for the old.</param>
/// <param name="Type">The <c>AE_TYPE_*</c> flags, the shared event's added for the new system.</param>
/// <param name="Options">The event's argument, as the model wrote it.</param>
/// <remarks>
/// **<c>mstudioevent_t</c>, <c>public/studio.h:495</c>**, read off the SEQUENCE rather than the
/// animation — `mstudioseqdesc_t` carries `numevents`, `eventindex` and `pEvent(i)`
/// (`studio.h:817`), and `mstudioanimdesc_t` has no event members at all.
///
/// **A new-system event's id in the file is a placeholder**: `SetEventIndexForSequence`
/// (`shared/animation.cpp:60-100`) resolves `pszEventName()` through the shared registry and writes the answer back
/// (<see cref="AnimationEventList"/>). In Core because the client fires them (D283 group G); the reader of the file is
/// Content's `StudioEvents`.
/// </remarks>
public readonly record struct StudioEvent(float Cycle, int Id, int Type, string Options)
{
    /// <summary><c>AE_TYPE_CLIENT</c>, <c>shared/eventlist.h:19</c>.</summary>
    public const int ClientType = 1 << 4;

    /// <summary><c>AE_TYPE_NEWEVENTSYSTEM</c>, <c>shared/eventlist.h:21</c>.</summary>
    /// <remarks>Valve's own comment on it is <c>//Temporary flag.</c>, and it is still here.</remarks>
    public const int NewSystemType = 1 << 10;

    /// <summary>The id at and above which an OLD-system event belongs to the client.</summary>
    /// <remarks>
    /// The engine's test is <c>pevent[i].event &lt; 5000</c>, so 5000 itself is the client's. The
    /// client-only ids are listed in <c>client/cl_animevent.h</c> and start at 5001.
    /// </remarks>
    public const int OldSystemClientId = 5000;

    /// <summary>`CL_EVENT_SOUND` (`cl_animevent.h`): the old system's event that names a sound script.</summary>
    public const int ObsoleteSoundId = 5004;

    /// <summary>TF2's footstep event, answered by `C_TFPlayer::FireEvent` (`c_tf_player.cpp:9066`).</summary>
    public const int FootstepId = 7001;

    /// <summary>
    /// Whether `C_BaseAnimating::FireEvent` emits its options as a sound: `AE_CL_PLAYSOUND` (`c_baseanimating.cpp:3988`),
    /// or `CL_EVENT_SOUND` through `FireObsoleteEvent`.
    /// </summary>
    public bool PlaysSound => Id is ObsoleteSoundId or AnimationEventList.PlaySound;

    /// <summary>Whether the CLIENT fires this event.</summary>
    /// <returns>Whether <c>DoAnimationEvents</c> would act on it rather than skipping it.</returns>
    public bool FiresOnTheClient() => FiresOnTheClient(Type, Id);

    /// <summary>Whether the client fires an event with these flags and id.</summary>
    /// <param name="type">The event's <c>AE_TYPE_*</c> flags.</param>
    /// <param name="id">The event's id.</param>
    /// <returns>Whether the client acts on it.</returns>
    /// <remarks>
    /// **<c>C_BaseAnimating::DoAnimationEvents</c>, <c>client/c_baseanimating.cpp:3550</c>**, which
    /// applies this filter twice — once to the looped tail and once to the ordinary span:
    ///
    /// <code>
    ///   if ( pevent[i].type &amp; AE_TYPE_NEWEVENTSYSTEM )
    ///   {
    ///       if ( !( pevent[i].type &amp; AE_TYPE_CLIENT ) )
    ///            continue;
    ///   }
    ///   else if ( pevent[i].event &lt; 5000 ) //Adrian - Support the old event system
    ///       continue;
    /// </code>
    ///
    /// **Two systems, and the second is not a fallback for the first.** A new-system event is
    /// judged only by its flag and its NUMBER is irrelevant; an old-system one has no flags at all,
    /// so its number is the whole test. Reading it as "client flag, or else id ≥ 5000" would fire
    /// server-side new-system events that happen to be numbered high.
    /// </remarks>
    public static bool FiresOnTheClient(int type, int id) =>
        (type & NewSystemType) != 0
            ? (type & ClientType) != 0
            : id >= OldSystemClientId;
}
