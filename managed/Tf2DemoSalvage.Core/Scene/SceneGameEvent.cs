using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One game event as a client's listeners receive it, with who was in each slot when it arrived.</summary>
/// <param name="Tick">The tick of the packet that carried it.</param>
/// <param name="Name">The event's name, such as `player_death`.</param>
/// <param name="Values">Its fields.</param>
/// <param name="Roster">The `userinfo` table by slot at that moment — what `engine->GetPlayerForUserID` and
/// `GetPlayerInfo` answer while the event is being handled, since a slot can be reused later.</param>
public sealed record SceneGameEvent(int Tick, string Name, IReadOnlyDictionary<string, object?> Values, IReadOnlyDictionary<int, PlayerInfo> Roster)
{
    /// <summary>
    /// The ordinal of the `Packet` or `Signon` command that carried it, counted from the file's first (<see cref="LocalVisionHistory.Reads"/>);
    /// which skip read loop heard it (B873 review 11, items 5-6). Required (review 12, item 13): the build stamps every event
    /// it reads; an event the client makes itself, which no skip resolves, says 0.
    /// </summary>
    public required int Read { get; init; }

    /// <summary>
    /// `GetLocalPlayerVisionFilterFlags()` as its listeners find it: the flags of the render before the frame that read it,
    /// whose packets fire their events before that frame's `UpdateLocalPlayerVisionFlags` (`cdll_client_int.cpp:2151`).
    /// Stamped by the host that read it (D283 group G); null from the timeline's build.
    /// </summary>
    public int? Vision { get; init; }

    /// <summary>
    /// The world its listeners read while it is handled, stamped by the host that read it (D283 group G); null from the
    /// timeline's build. `ProcessGameEvent` (engine.dll x64 `0x1801f9510`) fires it inside the packet's read.
    /// </summary>
    public EventWorld? World { get; init; }

    /// <summary>`IGameEvent::GetInt`: a whole-number field, or <paramref name="fallback"/> when absent.</summary>
    /// <param name="key">The field.</param>
    /// <param name="fallback">The default.</param>
    /// <returns>The value.</returns>
    public int GetInt(string key, int fallback = 0) => IntOf(Values, key, fallback);

    /// <summary><see cref="GetInt"/> over an event's fields before it is kept.</summary>
    /// <param name="values">The fields.</param>
    /// <param name="key">The field.</param>
    /// <param name="fallback">The default.</param>
    /// <returns>The value.</returns>
    public static int IntOf(IReadOnlyDictionary<string, object?> values, string key, int fallback = 0) => values.GetValueOrDefault(key) switch
    {
        int whole => whole,
        short whole => whole,
        byte whole => whole,
        long whole => (int)whole,
        bool flag => flag ? 1 : 0,
        float real => (int)real,
        _ => fallback,
    };

    /// <summary>`IGameEvent::GetFloat`: a number, or <paramref name="fallback"/> when absent.</summary>
    /// <param name="key">The field.</param>
    /// <param name="fallback">The default.</param>
    /// <returns>The value.</returns>
    public float GetFloat(string key, float fallback = 0f) => Values.GetValueOrDefault(key) switch
    {
        float real => real,
        int whole => whole,
        short whole => whole,
        byte whole => whole,
        long whole => whole,
        bool flag => flag ? 1f : 0f,
        _ => fallback,
    };

    /// <summary>`IGameEvent::GetString`: a text field, or <paramref name="fallback"/> when absent.</summary>
    /// <param name="key">The field.</param>
    /// <param name="fallback">The default.</param>
    /// <returns>The value.</returns>
    public string GetString(string key, string fallback = "") => Values.GetValueOrDefault(key) as string ?? fallback;

    /// <summary>`engine->GetPlayerForUserID`: the slot holding that user id, or 0.</summary>
    /// <param name="userId">The user id.</param>
    /// <returns>The entity index.</returns>
    public int PlayerForUserId(int userId)
    {
        foreach ((int slot, PlayerInfo player) in Roster)
        {
            if (player.UserId == userId)
            {
                return slot;
            }
        }

        return 0;
    }
}

/// <summary>What a game event's listeners read of the world while the packet that carried it is read.</summary>
/// <param name="CurTime">`gpGlobals->curtime`: the packet's `net_Tick` (`CClientState::ProcessTick`, `0x1801fb8c0`).</param>
/// <param name="Players">`UTIL_PlayerByIndex` over the client's entities as they stand.</param>
/// <param name="Rules">The game rules as they stand.</param>
/// <param name="LocalPlayer">`GetLocalPlayerIndex()`: the recording slot plus one, or 0 before `svc_ServerInfo`.</param>
public sealed record EventWorld(float CurTime, IReadOnlyList<ScenePlayer> Players, SceneGameRules Rules, int LocalPlayer);
