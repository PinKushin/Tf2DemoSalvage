using System;
using System.Diagnostics;
using System.Threading;

using Microsoft.Extensions.Logging;

namespace Tf2DemoSalvage.Audio;

/// <content>The paint: `MIX_PaintChannels`, for the speaker and for a movie alike (D304).</content>
/// <remarks>
/// <code>
/// 0x1800306c0 (G)  S_Update_Guts: blocks of 512 samples until so much is queued (SoundPaint.Buffers)
/// 0x1800432d0 (I)  three passes, 11,025, 22,050 and 44,100; after each of the first two every buffer is doubled in rate
/// 0x18004770e (I)  the room's buffer through its effect; paint = room + facing, then the '#' sounds, clipped at 32,767 either way
/// </code>
/// </remarks>
public sealed partial class AudioOutput
{
    /// <summary>The loudest a sample is, either way (<c>0x7fff</c>).</summary>
    private const int Loudest = short.MaxValue;

    private readonly PaintBuffer _room = new();
    private readonly PaintBuffer _facing = new();
    private readonly PaintBuffer _dry = new();

    /// <summary>The block last painted, left and right in turn.</summary>
    private readonly short[] _block = new short[SoundPaint.BufferSamples * 2];

    /// <summary>The frames of <see cref="_block"/> a render has yet to take: a paint is whole fours of them, a movie's frame need not be.</summary>
    private int _over;

    private int _blockFrames;

    /// <summary>The mean frame time a paint runs ahead by, besides `snd_mixahead`.</summary>
    private float _estimate;

    /// <summary>Whether a movie takes the paint in the speaker's place (<see cref="OpenMovie"/>).</summary>
    private bool Recording { get; set; }

    /// <summary>The output a movie records: the one that is playing, whose paint goes to <see cref="Render"/> from here on.</summary>
    /// <param name="playing">The speakers, which fall silent; null when there are none, and the movie still has sound.</param>
    /// <param name="log">Where a start that is refused is reported, for a new one.</param>
    /// <returns>The output.</returns>
    /// <remarks>
    /// **TF2 has one mixer and records it** (finding 122): what plays when `startmovie` runs goes on into the file. What the
    /// speaker was painted and had yet to play is dropped, so the file has a tenth of a second the watcher did not hear.
    /// </remarks>
    public static AudioOutput OpenMovie(AudioOutput? playing, ILogger log)
    {
        AudioOutput movie = playing ?? InMemory(log);

        lock (Mutex)
        {
            movie.Recording = true;
            movie._speaker?.Clear();
            movie.MoveVoices();

            // What a movie before this one had left of its last block, painted over since by the speaker's.
            movie._over = 0;
        }

        return movie;
    }

    /// <summary>Ends a movie: what it was playing goes on out of the speakers, and an output made for it alone is closed.</summary>
    public void EndMovie()
    {
        lock (Mutex)
        {
            Recording = false;
            MoveVoices();
        }

        if (_speaker is null)
        {
            Dispose();
        }
    }

    /// <summary>How far behind the paint a player's voice is kept, in output samples.</summary>
    /// <remarks>
    /// ponytail: a block, because its reader steps by the wall clock and this paint by the device's, and a reader a block short would leave a
    /// gap. One clock for both would need the voice presenter to ask this sink what it is about to paint. With the paint's own thread, four
    /// more: it can have the queue full, thirteen blocks, where the reader keeps nine ahead. None in a movie, which paints what it asks for.
    /// </remarks>
    private int WaitNow()
    {
        if (_speaker is null || Recording)
        {
            return 0;
        }

        return SoundPaint.BufferSamples * (Painting.Apart ? 5 : 1);
    }

    /// <summary><see cref="WaitNow"/> as every voice that speaks now has it.</summary>
    private int _voiceWait;

    /// <summary>
    /// Brings the voices that are speaking to <see cref="WaitNow"/> where it has changed (B1058): less, and each is moved on by the
    /// difference, which nobody hears; more, and each waits that long once, as what it has read is all it has.
    /// </summary>
    private void MoveVoices()
    {
        int more = WaitNow() - _voiceWait;
        _voiceWait += more;

        if (more == 0)
        {
            return;
        }

        foreach (Voice voice in _playing)
        {
            if (!voice.Stream)
            {
                continue;
            }

            long starts = (_startAt.TryGetValue(voice.Id, out long at) ? at : Painted) + more;
            voice.Source.Running = starts <= Painted;

            if (voice.Source.Running)
            {
                _startAt.Remove(voice.Id);
                voice.Source.MoveOn((int)((Painted - starts) * voice.Sound.SampleRate / SoundPaint.OutputRate));
            }
            else
            {
                _startAt[voice.Id] = starts;
            }
        }
    }

    /// <summary>Paints the next frames of the mix and hands them over, interleaved stereo.</summary>
    /// <param name="frames">How many frames, two samples each.</param>
    /// <returns>The samples, 32,767 being just under 1.</returns>
    /// <exception cref="InvalidOperationException">This output plays through a speaker, and no movie is recording it.</exception>
    public float[] Render(int frames)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_speaker is not null && !Recording)
        {
            throw new InvalidOperationException("the speaker has this output's paint");
        }

        float[] mix = new float[frames * 2];

        for (int done = 0; done < frames;)
        {
            if (_over == 0)
            {
                _blockFrames = _over = Math.Min(SoundPaint.BufferSamples, (frames - done + 3) & ~3);
                Paint(_blockFrames);
            }

            int taken = Math.Min(_over, frames - done);
            ReadOnlySpan<short> from = _block.AsSpan((_blockFrames - _over) * 2, taken * 2);

            for (int at = 0; at < from.Length; at++)
            {
                mix[(done * 2) + at] = from[at] / 32768f;
            }

            _over -= taken;
            done += taken;
        }

        return mix;
    }

    /// <summary>For a test: moves the painted time on without painting, as hours of play would.</summary>
    internal void SkipRendered(long frames) => Painted += frames;

    /// <summary>Paints until so much is queued to the speaker, as each `S_Update` ends.</summary>
    /// <param name="frameTime">The frame's length.</param>
    private void PaintAhead(float frameTime)
    {
        _estimate = (_estimate * 0.9f) + (frameTime * 0.1f);
        _paintedAt = Clock.GetTimestamp();

        if (_speaker is not { } speaker || Recording)
        {
            return;
        }

        if (Painting.Apart)
        {
            _painter ??= new SoundPainter(PaintApart, _log);

            // What a clear left silent begins with this frame's sounds, not at the thread's next turn.
            if (speaker.Silent)
            {
                Fill(speaker, _estimate + Painting.MixAhead);
            }
        }
        else
        {
            StopPainter();
            Fill(speaker, _estimate + Painting.MixAhead);
        }

        PartDone("the sound");
        TimeSpan stopped = GC.GetTotalPauseDuration();

        if (speaker.Gaps != _gaps)
        {
            _gaps = speaker.Gaps;
            _log.LogInformation(
                "{Message}",
                $"sound: played dry before this frame, {_gaps} times so far; the last frame took {frameTime * 1000f:0} ms, its longest part {_longest.Part}, " +
                $"{_longest.Milliseconds:0} ms; the paint {(_painter is { } apart ? $"has a thread, whose longest turn was {apart.LongestTurn():0} ms" : "is the frame's")}; " +
                $"the collector stopped every thread for {(stopped - _stopped).TotalMilliseconds:0} ms of it");
        }

        _stopped = stopped;
        _longest = default;
    }

    /// <summary>How long the collector had stopped every thread for by the last frame's sounds, the paint's own among them.</summary>
    private TimeSpan _stopped;

    /// <summary>The engine's sound mutex (<c>I:0x1804a4850</c>), one for every output: whoever reads or writes what the paint does holds it.</summary>
    /// <remarks>
    /// Taken a call at a time, as the engine takes it, and never across the decoding of a sound. Whoever sets the room, which the paint reads,
    /// takes it too. Not taken for <see cref="MasterGain"/>, <see cref="RoomEffect.Landing"/> and the room's settings, each a word the paint sees now or a
    /// block later, nor by <see cref="Render"/> and <see cref="ExtraUpdate"/>, beside which the thread does not paint.
    /// </remarks>
    public static Lock Mutex { get; } = new();

    /// <summary>The watcher's settings of the paint.</summary>
    public SoundPainting Painting
    {
        get;
        set
        {
            field = value;
            MoveVoices();
        }
    } = SoundPainting.Default;

    /// <inheritdoc/>
    void IAudioSink.PaintBy(SoundPainting painting)
    {
        using Lock.Scope held = Mutex.EnterScope();
        Painting = painting;
    }

    /// <summary>`snd_mix_async`'s thread, or null while the frame paints.</summary>
    private SoundPainter? _painter;

    /// <summary>One turn of the thread's.</summary>
    /// <param name="ahead">The seconds it is to be ahead by, besides `snd_mixahead`: as long as its last turn took.</param>
    private void PaintApart(float ahead)
    {
        lock (Mutex)
        {
            // Nothing before the first `S_Update`, nor between a clear and the next, whose sounds are then painted from their start.
            if (_disposed || _painter is null || _paintedAt == 0 || Recording || _speaker is not { } speaker)
            {
                return;
            }

            Fill(speaker, ahead + Painting.MixAhead);
        }
    }

    /// <summary>Ends the thread: what it had still to paint it does not.</summary>
    private void StopPainter()
    {
        _painter?.End();
        _painter = null;
    }

    /// <summary>
    /// `S_ExtraUpdate` (<c>I:0x18002ba60</c>), which TF2 calls between the parts of a frame ("Make sure sound doesn't stutter",
    /// `viewrender.cpp:5135`): paints on, over what plays as the last `S_Update` left it, once most of what that painted has been heard. A movie's
    /// paint is its own, and so is the thread's.
    /// </summary>
    /// <param name="part">The part of the frame that has just ended, for the log of a gap.</param>
    /// <remarks>
    /// By `snd_mixahead` alone, without the mean frame `S_Update` adds (<c>0x18002bbbd</c>). So without the thread a long frame leaves a gap only
    /// where one part of it is itself longer than what is painted ahead.
    /// </remarks>
    public void ExtraUpdate(string part = "")
    {
        PartDone(part);

        // No `S_Update` yet: the engine's listener is still at 0, and it returns.
        if (_disposed || _paintedAt == 0 || _painter is not null || _speaker is not { } speaker || Recording ||
            !SoundPaint.ExtraDue((float)Clock.GetElapsedTime(_paintedAt).TotalSeconds, Painting.MixAhead))
        {
            return;
        }

        _paintedAt = Clock.GetTimestamp();
        Fill(speaker, Painting.MixAhead);
    }

    /// <summary>Notes how long a part of the frame took, since the last one ended.</summary>
    private void PartDone(string part)
    {
        long now = Clock.GetTimestamp();
        double took = _partAt == 0 ? 0d : Clock.GetElapsedTime(_partAt, now).TotalMilliseconds;
        _longest = took > _longest.Milliseconds ? (part, took) : _longest;
        _partAt = now;
    }

    private long _partAt;

    /// <summary>The longest part since the last frame's sounds.</summary>
    private (string? Part, double Milliseconds) _longest;

    /// <summary>For a test: <see cref="_longest"/>'s name.</summary>
    internal string? LongestPart => _longest.Part;

    /// <summary>For a test: how many blocks wait at the speaker.</summary>
    internal int Queued => _speaker?.Queued() ?? 0;

    /// <summary>The clock <see cref="ExtraUpdate"/> and the log's parts go by, a test's own where it has one.</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>
    /// When the last `S_Update` or <see cref="ExtraUpdate"/> painted (<c>I:0x1804a65e0</c>), or 0 before one and from a clear to the next.
    /// </summary>
    private long _paintedAt;

    /// <summary>`S_Update_Guts`: paints until so many seconds are queued.</summary>
    private void Fill(SpeakerStream speaker, float ahead)
    {
        for (int left = SoundPaint.Buffers(ahead, speaker.Queued()); left > 0; left--)
        {
            Paint(SoundPaint.BufferSamples);
            speaker.Queue(_block, _sounds);
        }
    }

    /// <summary><see cref="SpeakerStream.Gaps"/> as last reported.</summary>
    private int _gaps;

    /// <summary>`S_ClearBuffer`: nothing painted is left to hear, and the next paint starts from silence.</summary>
    private void ClearPaint()
    {
        _paintedAt = 0;
        _speaker?.Clear();
        _room.Reset();
        _facing.Reset();
        _dry.Reset();
        _roomEffect?.Clear();
        _over = 0;
    }

    /// <summary>What a voice's volumes are multiplied by for speech, on the engine's scale (<see cref="DuckGain"/>).</summary>
    private float DuckFor(Voice voice) => voice.Sound.IsVoiceSource ? 1f : DuckGain;

    /// <summary>One chunk of `MIX_PaintChannels`, into <see cref="_block"/>.</summary>
    /// <param name="frames">Its output samples, whole fours.</param>
    private void Paint(int frames)
    {
        FreeDue(Painted + frames);
        _roomEffect?.Poll();
        _room.Clear();
        _facing.Clear();
        _dry.Clear();

        MixPass(11025, frames / 4, frames);
        DoubleAll(frames / 4, 0);
        MixPass(22050, frames / 2, frames);
        DoubleAll(frames / 2, 1);
        MixPass(SoundPaint.OutputRate, frames, frames);

        Transfer(frames);
        Painted += frames;
        Mix();
    }

    /// <summary>
    /// Doubles every buffer, the <c>'#'</c> sounds' too: the engine mixes those before the rest, in passes of their own, each doubled likewise
    /// (<c>I:0x1800426e0</c>).
    /// </summary>
    private void DoubleAll(int frames, int pass)
    {
        _room.Double(frames, pass);
        _facing.Double(frames, pass);
        _dry.Double(frames, pass);
    }

    private void MixPass(int rate, int count, int frames)
    {
        foreach (Voice voice in _playing)
        {
            if (voice.Source.Pass == rate && StartIn(voice, SoundPaint.OutputRate / rate, frames) is { } skip)
            {
                MixVoice(voice, count, skip);
            }
        }
    }

    /// <summary>Which of the pass's samples a voice sounds from, or null when it does not in this chunk.</summary>
    private int? StartIn(Voice voice, int ratio, int frames)
    {
        if (voice.Source.Running)
        {
            return 0;
        }

        if (voice.Level.Stands || !_startAt.TryGetValue(voice.Id, out long at) || at >= Painted + frames ||
            (voice.Level.Standable && voice.Level.Silent))
        {
            return null;
        }

        // Rounded up: it never sounds before its time.
        return (int)((Math.Max(0L, at - Painted) + ratio - 1) / ratio);
    }

    /// <summary>
    /// A channel into its buffers: its volumes copied for each and scaled by its share there (<c>I:0x180042920</c>,
    /// <c>G:0x180041fb0</c>).
    /// </summary>
    private void MixVoice(Voice voice, int count, int skip)
    {
        float duck = DuckFor(voice);
        float left = voice.Level.Left.Current * duck;
        float right = voice.Level.Right.Current * duck;

        if (SoundGain.HasDryCharacter(voice.Sound.Key ?? string.Empty))
        {
            voice.Source.Mix(count, skip, voice.Level.Fade, _room, default, _dry, Volumes(left, right, 256));
            return;
        }

        float share = RoomShare(voice) * 256f;
        float volume = _roomEffect?.Volume ?? 1f;
        PaintVolume toRoom = Volumes(left, right, Math.Min(256, DspMath.Trunc(share * volume)));

        // `dsp_volume` below 1 gives back to the dry what it takes from the room; above 1 it takes nothing.
        PaintVolume toFacing = Volumes(left, right, DspMath.Trunc(256f - (volume < 1f ? share * volume : share)));
        voice.Source.Mix(count, skip, voice.Level.Fade, _room, toRoom, _facing, toFacing);
    }

    /// <summary>
    /// A channel's wet share (<c>I:0x18002a2de</c>): by how far it is, its own 12 units for the view entity's, and none for one that
    /// plays away from him (<c>'&gt;'</c>) or while no room does.
    /// </summary>
    private float RoomShare(Voice voice)
    {
        if (_roomEffect is not { Dry: false } || SoundGain.HasCharacter(voice.Sound.Key ?? string.Empty, '>'))
        {
            return 0f;
        }

        bool local = SpeakerPan.IsListener(voice.Entity, _viewEntity) || voice.Level.Origin is null;

        return voice.Level.Room.At(SpeakerPan.Distance(voice.Level.Origin ?? default, _listener, local));
    }

    private RoomEffect? _roomEffect;

    private (float X, float Y, float Z) _listener;

    private int? _viewEntity;

    /// <inheritdoc cref="IAudioSink.HearIn"/>
    public void HearIn(RoomEffect? room, (float X, float Y, float Z) listener, int? viewEntity)
    {
        using Lock.Scope held = Mutex.EnterScope();
        _roomEffect = room;
        _listener = listener;
        _viewEntity = viewEntity;
        room?.Land(listener);
    }

    /// <summary>A channel's volumes in one buffer: its share of 256ths, clamped to 0..255 and made whole.</summary>
    private static PaintVolume Volumes(float left, float right, int share) =>
        new((int)Math.Clamp(left * share / 256f, 0f, 255f), (int)Math.Clamp(right * share / 256f, 0f, 255f));

    /// <summary>Sums the buffers and clips them into the block.</summary>
    private void Transfer(int frames)
    {
        Span<int> room = _room.Frames(frames);
        Span<int> facing = _facing.Frames(frames);
        Span<int> dry = _dry.Frames(frames);
        float gain = MasterGain;
        int sounds = 0;

        _roomEffect?.Process(room);

        for (int at = 0; at < room.Length; at++)
        {
            room[at] += facing[at];
        }

        // The '#' sounds are added after the water, and so miss it as they miss the room.
        _roomEffect?.ProcessAll(room);

        for (int at = 0; at < room.Length; at++)
        {
            int sum = room[at] + dry[at];
            sounds |= sum;
            _block[at] = (short)Math.Clamp(gain is 1f ? sum : (int)(sum * gain), -Loudest, Loudest);
        }

        _sounds = sounds != 0;
    }

    /// <summary>Whether <see cref="_block"/> held any sound before <see cref="MasterGain"/>, which is 0 while the window is behind another.</summary>
    private bool _sounds;
}
