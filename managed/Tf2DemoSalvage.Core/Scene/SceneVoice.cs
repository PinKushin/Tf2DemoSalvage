namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One <c>svc_VoiceData</c> with a body: a packet of a player's microphone audio, as the codec sent it.</summary>
/// <param name="Tick">The tick of the packet that carried it.</param>
/// <param name="Client">The speaking client's slot.</param>
/// <param name="Proximity">Whether the server sent it as proximity voice, spatialised from the speaker.</param>
/// <param name="Body">The codec payload.</param>
/// <param name="Init">
/// Which of <see cref="DemoTimeline.VoiceInits"/> was in force when it arrived, in STREAM order, or -1 for none. Not by
/// tick: a signon's tick is not ordered against the game packets' (`demo-ticks-do-not-start-at-zero`), and the engine
/// applies each message as it reads it.
/// </param>
/// <param name="Speaker">
/// The name in the speaker's `userinfo` slot when the packet arrived — what `GetPlayerInfo( client + 1 )` hands
/// `ProcessVoiceData` for `cl_voice_filter` — or null when the slot holds nobody.
/// </param>
public sealed record SceneVoice(int Tick, int Client, bool Proximity, System.ReadOnlyMemory<byte> Body, int Init = -1, string? Speaker = null)
{
    /// <summary>The speaker's entity: <c>m_nFromClient + 1</c>, as <c>CClientState::ProcessVoiceData</c> (engine.dll <c>FUN_1801fa0d0</c>) reads it.</summary>
    public int Entity => Client + 1;
}

/// <summary>One <c>svc_VoiceInit</c>: the codec the session's voice is in, from its tick on.</summary>
/// <param name="Tick">The tick of the packet that carried it.</param>
/// <param name="Codec">The codec name, e.g. <c>vaudio_celt</c> or <c>steam</c>.</param>
/// <param name="Quality">The quality byte, or the sample rate behind quality 255.</param>
/// <param name="SampleRate">The rate transmitted behind quality 255, or null.</param>
/// <param name="Protocol">
/// The demo's network protocol, which dates the client that recorded it and so which <c>Voice_Init</c> rule the init
/// meets (finding 118, round 10). Defaults to 24, today's protocol.
/// </param>
public sealed record SceneVoiceInit(int Tick, string Codec, int Quality, int? SampleRate, int Protocol = 24);
