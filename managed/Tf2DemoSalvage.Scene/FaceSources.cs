using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One scene an actor is in, where the client's own scene clock stands (B513, <see cref="ClientScene"/>).</summary>
/// <param name="Plan">The scene's resolved plan.</param>
/// <param name="Now"><c>CChoreoScene::GetTime()</c> this frame.</param>
/// <param name="Previous">The time this frame's think tested the events at, which decides the ones that run.</param>
public readonly record struct FaceScene(SceneTaunt Plan, float Now, float Previous);

/// <summary>What an open demo gives the faces: its client's scenes and sounds as they stand (B513, D283).</summary>
/// <param name="Scenes">The scenes an actor is playing now, in the order they started.</param>
/// <param name="Heard">Every sound read so far, in order, and the clock their ticks are on; null before a frame has run.</param>
/// <param name="IntervalPerTick">Seconds per tick.</param>
public sealed record FaceFeed(
    Func<int, IReadOnlyList<FaceScene>> Scenes,
    Func<(IReadOnlyList<SceneSound> Sounds, ClientClock Clock)?> Heard,
    double IntervalPerTick)
{
    /// <summary>
    /// <c>GetInterpolationAmount( LATCH_ANIMATION_VAR )</c> by tick — the delay <c>m_iv_flexWeight</c> is read at, the
    /// same one every interpolated variable of a demo is (<c>c_baseentity.cpp:5937</c>), under the server's bounds as they
    /// stand at each tick (B849). Null: Valve's defaults.
    /// </summary>
    public InterpolationSchedule? Interpolation { get; init; }

    /// <summary>Every sound the demo plays, whose lengths are read before play (<see cref="CarriedItems.PlayedSounds"/>).</summary>
    public IReadOnlyList<string> PlayedSounds { get; init; } = [];

    /// <summary>The feed of a demo player: the drawn host's `C_SceneEntity`s and the sounds it read.</summary>
    /// <param name="playback">The demo player, whose host a seek replaces.</param>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <returns>The feed.</returns>
    public static FaceFeed Of(DemoPlayback playback, double intervalPerTick)
    {
        ArgumentNullException.ThrowIfNull(playback);

        // One pass over the entities a frame, whatever number of faces ask.
        Dictionary<int, List<(FaceScene Scene, float StartedAt)>> byActor = [];
        (DemoHost? Host, double Drawn) read = default;

        IReadOnlyList<FaceScene> Scenes(int actor)
        {
            DemoHost host = playback.Host;

            if (read.Host != host || BitConverter.DoubleToInt64Bits(read.Drawn) != BitConverter.DoubleToInt64Bits(host.DrawnTick))
            {
                read = (host, host.DrawnTick);
                byActor.Clear();

                foreach (ClientEntity entity in host.Entities?.All ?? Enumerable.Empty<ClientEntity>())
                {
                    if (entity.Scene is not { IsPlayingBack: true, Plan: { } plan } scene)
                    {
                        continue;
                    }

                    foreach (int index in scene.Actors)
                    {
                        if (!byActor.TryGetValue(index, out List<(FaceScene, float)>? list))
                        {
                            byActor[index] = list = [];
                        }

                        list.Add((new FaceScene(plan, scene.Time, scene.ThoughtFrom), scene.StartedAt));
                    }
                }
            }

            // ponytail: by scene, where `m_SceneEvents` is by event; two scenes on one actor whose events interleave would mix
            // their expressions in another order.
            return byActor.TryGetValue(actor, out List<(FaceScene Scene, float StartedAt)>? playing)
                ? [.. playing.OrderBy(one => one.StartedAt).Select(one => one.Scene)]
                : [];
        }

        return new FaceFeed(
            Scenes,
            () => playback.Host is { Table: { } table } host ? (host.Sounds, table.Clock) : null,
            intervalPerTick);
    }
}

/// <summary>A frame as a face reads it, on three clocks that a recording keeps seconds to hours apart (B1267).</summary>
/// <param name="CurTime">`gpGlobals->curtime` in seconds, which its history is stamped with.</param>
/// <param name="Ran">The client's run time in seconds (<see cref="MomentInfo.RunSeconds"/>), which a voice is aged by.</param>
/// <param name="Tick">The demo's tick, which <see cref="InterpolationSchedule"/> is asked by.</param>
public readonly record struct FaceClock(double CurTime, double Ran, double Tick);

/// <summary>One sound an entity's mouth follows: its sentence and when it began (B513).</summary>
/// <param name="Sentence">The cached lip-sync data.</param>
/// <param name="StartedSeconds">When the sound began, on the client's run time.</param>
/// <param name="IgnorePhonemes"><c>SND_IGNORE_PHONEMES</c>.</param>
public readonly record struct FaceVoice(Sentence Sentence, double StartedSeconds, bool IgnorePhonemes)
{
    /// <summary>How fast the source plays — the pitch over 100 — which scales its elapsed time as the mixer's does.</summary>
    public double Rate { get; init; } = 1d;
}

/// <summary>What drives faces in a recording: every scene each actor plays, and every sentence-bearing sound (B513).</summary>
/// <remarks>
/// **Every scene, not the gesture slot's.** <c>C_SceneEntity::StartEvent</c> dispatches each event to the actor it names
/// (<c>c_sceneentity.cpp:459</c>), and <c>C_BaseFlex</c> keeps one <c>m_SceneEvents</c> list for all of them, so two scenes
/// on one player — a taunt and a pain expression — both reach the face. The gesture slot keeps only the latest scene
/// and drops one with no gesture (<c>PlayerProps.Choreographed</c>), which is right for the gesture and wrong here.
///
/// **The mouth (<c>CMouthInfo</c>, <c>mouthinfo.h</c>) holds up to four sources, keyed by the sound** — which channels
/// feed it is <see cref="Voices"/>.
/// </remarks>
public sealed class FaceSources
{
    /// <summary><c>CHAN_AUTO</c>, soundflags.h:22.</summary>
    private const int AutoChannel = 0;

    /// <summary><c>CHAN_STATIC</c>, soundflags.h:28.</summary>
    private const int StaticChannel = 6;

    /// <summary><c>CHAN_VOICE</c>, soundflags.h:24.</summary>
    private const int VoiceChannel = 2;

    /// <summary><c>CHAN_VOICE2</c>, soundflags.h:29.</summary>
    private const int VoiceChannel2 = 7;

    /// <summary><c>MAX_VOICE_DATA</c>, mouthinfo.h.</summary>
    private const int MouthSources = 4;

    private readonly FaceFeed _feed;
    private readonly Dictionary<int, List<(SceneSound Sound, double Start)>> _voices = [];
    private readonly Dictionary<int, HashSet<int>> _mouthsOf = [];
    private readonly IReadOnlyDictionary<string, Sentence> _sentences;
    private readonly IReadOnlyDictionary<string, float> _lengths;
    private readonly Func<string, float?>? _readLength;
    private readonly Dictionary<string, float?> _readLengths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, FlexSettings?> _expressions;

    /// <summary>The list the voices were taken from, how many of it, and the last one taken.</summary>
    private (IReadOnlyList<SceneSound>? List, int Count, SceneSound Last) _taken;

    /// <summary>Wires the faces to an open demo.</summary>
    /// <param name="feed">The demo's scenes and sounds.</param>
    /// <param name="sentences">Lip-sync data by sound path (<see cref="SoundCacheFile.Normalise"/>).</param>
    /// <param name="expressions">Reads an expression file by name, for the phoneme classes.</param>
    /// <param name="lengths">Each cached sound's length in seconds, by path; null knows none.</param>
    /// <param name="readLength">
    /// A sound's length read from its own file, for one the cache does not list (<see cref="SoundLength"/>); null reads none.
    /// </param>
    public FaceSources(
        FaceFeed feed,
        IReadOnlyDictionary<string, Sentence> sentences,
        Func<string, FlexSettings?> expressions,
        IReadOnlyDictionary<string, float>? lengths = null,
        Func<string, float?>? readLength = null)
    {
        _feed = feed ?? throw new ArgumentNullException(nameof(feed));
        _readLength = readLength;
        _lengths = lengths ?? new Dictionary<string, float>();
        _sentences = sentences ?? throw new ArgumentNullException(nameof(sentences));
        _expressions = expressions ?? throw new ArgumentNullException(nameof(expressions));
    }

    /// <summary>
    /// Takes the sounds read since the last call. A list that is not the one last read, or no longer holds what was taken from
    /// it (a seek's host, or a sound placed before later ones), is taken again from its start.
    /// </summary>
    private void TakeSounds()
    {
        if (_feed.Heard() is not { } heard)
        {
            return;
        }

        (IReadOnlyList<SceneSound> sounds, ClientClock clock) = heard;

        if (!ReferenceEquals(sounds, _taken.List) || sounds.Count < _taken.Count ||
            (_taken.Count > 0 && sounds[_taken.Count - 1] != _taken.Last))
        {
            _voices.Clear();
            _mouthsOf.Clear();
            _heard.Clear();
            _taken = (sounds, 0, default);
        }

        for (int at = _taken.Count; at < sounds.Count; at++)
        {
            Take(sounds[at], clock);
            _taken = (sounds, at + 1, sounds[at]);
        }
    }

    private void Take(SceneSound sound, ClientClock clock)
    {
        // The mouth is the speaker's when there is one, else the sound's own entity — the mouth update reads the
        // channel's speaker entity first (engine.dll 0x180046cf0: `+0xb4` when not -1, else the source `+0xac`).
        // A stop carries no speaker (ClearStopFields, soundinfo.h:153), so it reaches every mouth its entity's sounds
        // have fed, where Voices matches it by entity and channel.
        int mouth = sound.SpeakerEntity >= 0 ? sound.SpeakerEntity : sound.EntityIndex;

        // On the client's clock, which the faces are read at and a server pause holds (B880 review 14, item 1).
        double start = (clock.ClientTickAt(sound.Tick) * _feed.IntervalPerTick) + sound.DelaySeconds;

        if (!_mouthsOf.TryGetValue(sound.EntityIndex, out HashSet<int>? fed))
        {
            fed = [sound.EntityIndex];
            _mouthsOf[sound.EntityIndex] = fed;
        }

        fed.Add(mouth);

        foreach (int target in sound.IsStop ? fed : [mouth])
        {
            if (!_voices.TryGetValue(target, out List<(SceneSound Sound, double Start)>? list))
            {
                list = [];
                _voices[target] = list;
            }

            // A delayed sound starts after later ticks' sounds: the walk in Voices needs start order, one tick's in the
            // server's.
            int place = list.Count;
            while (place > 0 && list[place - 1].Start > start)
            {
                place--;
            }

            list.Insert(place, (sound, start));
            _heard.Remove(target);
        }
    }

    /// <summary>The scenes an actor is playing now, in the order they started.</summary>
    /// <param name="actor">The entity.</param>
    /// <returns>Each scene where its clock stands.</returns>
    public IReadOnlyList<FaceScene> Scenes(int actor) => _feed.Scenes(actor);

    /// <summary>The voice sources an entity's mouth holds now (<c>CMouthInfo</c>), at most four, in the order added.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="seconds">The client's run time now (<see cref="MomentInfo.RunSeconds"/>), which the starts are on; not `curtime` (B1267).</param>
    /// <returns>Each source with the start of the channel last mixing it.</returns>
    /// <remarks>
    /// **The mixer's rule, read in disassembly** (x64 <c>engine.dll</c>, <c>snd_mix.cpp</c>'s
    /// <c>MIX_MixChannelsToPaintbuffer</c> at <c>0x18003f7f0</c>): a channel feeds a mouth when it comes from the local
    /// player (<c>-2</c>), OR is on <c>CHAN_VOICE</c> or <c>CHAN_VOICE2</c>, OR its source carries a sentence — any channel
    /// at all. Each mix then calls the mouth update (<c>0x180046cf0</c>), which adds the source when it has a sentence
    /// (<c>AddSource</c>, refusing past four: "out of voice sources, won't lipsync"), or sets an existing one's elapsed
    /// time to the mixer's sample position over the source's rate — so pitch speeds it. Freeing the channel
    /// (<c>0x1800449d0</c>) removes the source, and **when the source is not in the mouth, empties it**: a voice line
    /// without a sentence ending clears every sentence still playing.
    ///
    /// A channel ends when its source runs out: the cache's sample count over the pitch, or for a sound the cache does not
    /// count, the file's own length (<see cref="SoundLength"/>). The mouth is the speaker entity's when the sound names one.
    /// </remarks>
    public IReadOnlyList<FaceVoice> Voices(int entity, double seconds)
    {
        TakeSounds();

        if (!_voices.TryGetValue(entity, out List<(SceneSound Sound, double Start)>? sounds))
        {
            return [];
        }

        // **The mixer holds its channels; it does not replay the recording each frame.** This walk does, from the first
        // sound, so its answer is kept for as long as it cannot change: from the last start or end it took up to the next
        // start or end it will — between two such events the walk takes exactly the same steps.
        if (_heard.TryGetValue(entity, out (double From, double Until, IReadOnlyList<FaceVoice> Voices) held) &&
            seconds >= held.From && seconds < held.Until)
        {
            return held.Voices;
        }

        Walks++;
        double lastEvent = double.NegativeInfinity;
        double nextStart = double.PositiveInfinity;
        List<(string Path, FaceVoice Voice)> mouth = [];
        List<(int Channel, string Path, double End, bool Feeds)> playing = [];

        // `when` is the time the channel is freed: its own end when it ran out, the new sound's start when a stop or a
        // sound on its channel took it early — never the end it was scheduled for, which may be later or never.
        void Free(int at, double when)
        {
            (_, string path, _, bool feeds) = playing[at];
            playing.RemoveAt(at);
            lastEvent = Math.Max(lastEvent, when);

            if (!feeds)
            {
                return;
            }

            int index = mouth.FindIndex(one => string.Equals(one.Path, path, StringComparison.OrdinalIgnoreCase));

            if (index >= 0)
            {
                mouth.RemoveAt(index);
            }
            else
            {
                mouth.Clear();
            }
        }

        void EndBefore(double time)
        {
            for (int at = EarliestEnd(playing, time); at >= 0; at = EarliestEnd(playing, time))
            {
                Free(at, playing[at].End);
            }
        }

        foreach ((SceneSound sound, double start) in sounds)
        {
            if (start > seconds)
            {
                nextStart = start;
                break;
            }

            EndBefore(start);
            lastEvent = Math.Max(lastEvent, start);
            string path = SoundPath(sound.Name);

            // SND_CHANGE_VOL / SND_CHANGE_PITCH retune a channel already playing; no channel starts.
            if (!sound.IsStop && (sound.ChangesVolume || sound.ChangesPitch))
            {
                continue;
            }

            // A stop, or a new sound on an entity's own channel, frees what was there (SND_PickChannel overrides the
            // same entity and channel; CHAN_AUTO and CHAN_STATIC take a free one).
            if (sound.IsStop || sound.Channel is not (AutoChannel or StaticChannel))
            {
                for (int at = playing.Count - 1; at >= 0; at--)
                {
                    if (playing[at].Channel == Slot(sound) &&
                        (!sound.IsStop || string.Equals(playing[at].Path, path, StringComparison.OrdinalIgnoreCase)))
                    {
                        Free(at, start);
                    }
                }
            }

            if (sound.IsStop)
            {
                continue;
            }

            _sentences.TryGetValue(path, out Sentence? sentence);
            bool feeds = sound.Channel is VoiceChannel or VoiceChannel2 || sentence is not null;
            double rate = sound.Pitch > 0 ? sound.Pitch / 100d : 1d;
            double end = LengthOf(path) is { } length ? start + (length / rate) : double.PositiveInfinity;

            playing.Add((Slot(sound), path, end, feeds));

            if (sentence is null)
            {
                continue;
            }

            FaceVoice voice = new(sentence, start, sound.IgnoresPhonemes) { Rate = rate };
            int existing = mouth.FindIndex(one => string.Equals(one.Path, path, StringComparison.OrdinalIgnoreCase));

            if (existing >= 0)
            {
                mouth[existing] = (path, voice);
            }
            else if (mouth.Count < MouthSources)
            {
                mouth.Add((path, voice));
            }
        }

        EndBefore(seconds);

        double until = nextStart;

        foreach ((_, _, double end, _) in playing)
        {
            until = Math.Min(until, end);
        }

        IReadOnlyList<FaceVoice> voices = [.. mouth.Select(one => one.Voice)];
        _heard[entity] = (lastEvent, until, voices);
        return voices;
    }

    /// <summary>Reads, now, the length of every sound the demo plays that the cache does not count (B595 part 6).</summary>
    /// <remarks>
    /// The engine knows a sound's length from its audio source, which `S_PrecacheSound` creates for each precached sound
    /// at level load (`S_LoadSound`, engine.dll FUN_18002cab0, finding 90). Read lazily, the first frame a face asked read
    /// the file on the main thread in play — 28 VO lines a minute on f12. Answers do not change: the same reads, earlier.
    /// </remarks>
    public void PrecacheLengths()
    {
        foreach (string name in _feed.PlayedSounds)
        {
            _ = LengthOf(SoundPath(name));
        }
    }

    /// <summary>How many times <see cref="Voices"/> walked the recording rather than answering from what it kept, ever.</summary>
    public int Walks { get; private set; }

    /// <summary>Each entity's last answer from <see cref="Voices"/>, with the span of time over which it cannot change.</summary>
    private readonly Dictionary<int, (double From, double Until, IReadOnlyList<FaceVoice> Voices)> _heard = [];

    /// <summary>
    /// How long a sound plays: the cache's count when it lists one, else the file's own (read once). The mixer frees a
    /// channel when its source runs out — a wave's data chunk, an MP3's last frame.
    /// </summary>
    private float? LengthOf(string path)
    {
        if (_lengths.TryGetValue(path, out float cached))
        {
            return cached;
        }

        if (_readLength is null)
        {
            return null;
        }

        if (!_readLengths.TryGetValue(path, out float? read))
        {
            read = _readLength(path);
            _readLengths[path] = read;
        }

        return read;
    }

    /// <summary>A channel's identity: the entity that made the sound and its channel, three bits (soundinfo.h:299).</summary>
    private static int Slot(SceneSound sound) => (sound.EntityIndex << 3) | (sound.Channel & 7);

    /// <summary>The playing channel that ends first at or before a time, or -1.</summary>
    private static int EarliestEnd(List<(int Channel, string Path, double End, bool Feeds)> playing, double time)
    {
        int found = -1;

        for (int at = 0; at < playing.Count; at++)
        {
            if (playing[at].End <= time && (found < 0 || playing[at].End < playing[found].End))
            {
                found = at;
            }
        }

        return found;
    }

    /// <summary><see cref="FaceFeed.Interpolation"/>.</summary>
    public InterpolationSchedule? Interpolation => _feed.Interpolation;

    /// <summary>An expression file by name, for the phoneme classes.</summary>
    /// <param name="name">As <c>FindSceneFile</c> takes it.</param>
    /// <returns>The file, or null.</returns>
    public FlexSettings? Expression(string name) => _expressions(name);

    /// <summary>Whether the game's sound cache holds a sentence for a sound: what the engine's source answers `GetSentence()` with (B1023).</summary>
    /// <param name="name">The sound as played, sound characters included; a .wav name may be served by its .mp3.</param>
    /// <returns>True for one with lip sync.</returns>
    public bool HasSentence(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string path = SoundPath(name);

        return _sentences.ContainsKey(path) || _sentences.ContainsKey(System.IO.Path.ChangeExtension(path, ".mp3"));
    }

    /// <summary>A sound name as the cache keys it: the mixer's prefix characters dropped, under <c>sound\</c>.</summary>
    private static string SoundPath(string name)
    {
        string path = name.TrimStart('*', '#', '@', '>', '<', '^', ')', '}', '$', '!', '?', '&', '~', '`', '+', '%', '(');

        return SoundCacheFile.Normalise("sound/" + path);
    }
}
