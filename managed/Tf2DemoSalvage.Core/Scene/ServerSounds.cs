using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>An `svc_Sounds` as scene sounds, read once for the host, the look-ahead and the timeline (D283 group C).</summary>
internal static class ServerSounds
{
    /// <summary>`SND_IGNORE_PHONEMES`, soundflags.h:128.</summary>
    private const int IgnorePhonemesFlag = 1 << 8;

    /// <summary>The sounds an `svc_Sounds` carries, each as a <see cref="SceneSound"/>.</summary>
    /// <param name="played">The message.</param>
    /// <param name="soundNames">The `soundprecache` table as read so far.</param>
    /// <param name="protocol">The network protocol.</param>
    /// <param name="tick">The tick of the command that carried it.</param>
    /// <param name="fromSignon">Whether that command is a signon.</param>
    /// <returns>The sounds, in the order the server wrote them.</returns>
    internal static IEnumerable<SceneSound> Of(SoundsMessage played, SoundNames soundNames, ushort protocol, int tick, bool fromSignon) =>
        SoundDecoder.Decode(played.Body.Span, played.Count, played.BodyBits, protocol).Select(sound => new SceneSound(
                tick,

                // Empty rather than dropped when the number names nothing: an
                // unresolvable sound still happened, and discarding it would make a
                // gap in the table look like silence in the recording.
                soundNames.Resolve(sound.SoundNumber) ?? string.Empty,
                sound.SoundNumber,
                sound.EntityIndex,
                sound.Channel,
                sound.Volume,
                sound.SoundLevel,
                sound.Pitch,
                sound.DelaySeconds,
                sound.OriginX,
                sound.OriginY,
                sound.OriginZ,
                sound.IsAmbient,
                (sound.Flags & SoundDecoder.StopFlag) != 0,
                fromSignon)
            {
                ChangesVolume = (sound.Flags & SoundDecoder.ChangeVolumeFlag) != 0,
                ChangesPitch = (sound.Flags & SoundDecoder.ChangePitchFlag) != 0,
                ServerTimed = (sound.Flags & SoundDecoder.DelayFlag) != 0,

                // `params.fromserver`, which `CL_DispatchSound` sets for every network sound (B732).
                FromServer = true,

                // `SND_IGNORE_PHONEMES` (soundflags.h:128): the mouth skips this one (B513).
                IgnoresPhonemes = (sound.Flags & IgnorePhonemesFlag) != 0,

                // `nSpeakerEntity` (soundinfo.h:366): the mouth the mixer moves when not -1 (B513).
                SpeakerEntity = sound.SpeakerEntity,

                // `SND_SPEAKER` (soundflags.h:125): a microphone's speaker plays it (B724).
                ThroughSpeaker = (sound.Flags & SoundDecoder.SpeakerFlag) != 0,
            });
}
