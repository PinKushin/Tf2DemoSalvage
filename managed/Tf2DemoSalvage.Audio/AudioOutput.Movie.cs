using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging;

using Silk.NET.OpenAL;

namespace Tf2DemoSalvage.Audio;

/// <content>The mix a movie records: this output's voices, moved to a device that renders into memory and back.</content>
/// <remarks>
/// **TF2 has one mixer and records it** (finding 122): what plays when `startmovie` runs goes on into the file. OpenAL
/// renders into memory only from a device opened for it, so the voices move there with their handles, their channels and
/// their places, and whoever started them goes on as if nothing had changed.
/// </remarks>
public sealed unsafe partial class AudioOutput
{
    /// <summary>A voice between two devices: a stream's with what it has yet to play, any other's with its place in its sound.</summary>
    private readonly record struct MovingVoice(Voice Voice, int Offset, float Pitch, long? StartsIn, long? FreedIn, StreamQueue? Stream);

    /// <summary>Opens the output a movie records, holding what <paramref name="playing"/> was playing.</summary>
    /// <param name="playing">The speakers, which fall silent; null when there are none, and the movie still has sound.</param>
    /// <param name="rate">Frames a second.</param>
    /// <param name="log">Where a device call that fails is reported.</param>
    /// <returns>The output, or null when this OpenAL cannot render into memory; <paramref name="playing"/> then plays on.</returns>
    /// <remarks>On the thread that plays sound, whose context it takes until <see cref="EndMovie"/>.</remarks>
    public static AudioOutput? OpenMovie(AudioOutput? playing, int rate, ILogger log)
    {
        // Read and stopped before the other device takes this thread's context.
        List<MovingVoice> moving = playing?.Moving() ?? [];
        int next = playing?._nextVoice ?? 1;
        playing?.StopAll();

        AudioOutput? movie = TryCreateLoopback(rate, log);

        if (movie is not null && playing is not null)
        {
            // One mixer, so a duck under way goes on, and comes back as the movie leaves it.
            movie._ducker = playing._ducker;
            movie._overdrive = playing._overdrive;
            movie.Mixer = playing.Mixer;
        }

        (movie ?? playing)?.Take(moving, next);

        return movie;
    }

    /// <summary>Ends a movie's output: what it was playing goes back to the speakers, and this output closes.</summary>
    /// <param name="speakers">The output it was opened from, or null for none.</param>
    public void EndMovie(AudioOutput? speakers)
    {
        List<MovingVoice> moving = Moving();
        int next = _nextVoice;
        Dispose();

        if (speakers is not null)
        {
            speakers.StopAll();
            speakers.Mixer = Mixer;
            speakers.Take(moving, next);
        }
    }

    /// <summary>What plays now, and how far each has got.</summary>
    private List<MovingVoice> Moving()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        List<MovingVoice> moving = [];
        long painted = Painted;

        foreach (Voice voice in _playing)
        {
            if (!IsPlaying(voice))
            {
                continue;
            }

            // A stream's offset counts from the head of its queue, so what it has played comes off first.
            if (_streams.TryGetValue(voice.Id, out StreamQueue? stream))
            {
                DropPlayed(voice, stream);
            }

            _al.GetSourceProperty(voice.Left, GetSourceInteger.SampleOffset, out int offset);
            _al.GetSourceProperty(voice.Left, SourceFloat.Pitch, out float pitch);
            moving.Add(new MovingVoice(
                voice,
                offset,
                pitch,
                _startAt.TryGetValue(voice.Id, out long start) ? start - painted : null,
                _freeAt.TryGetValue(voice.Id, out long free) && free != 0 ? free - painted : null,
                stream));
        }

        return moving;
    }

    /// <summary>Plays another output's voices on from where they were, each under its own handle and on its own channel.</summary>
    private void Take(List<MovingVoice> moving, int next)
    {
        long painted = Painted;
        _nextVoice = next;
        _listed = painted;

        foreach (MovingVoice moved in moving)
        {
            Voice voice = moved.Voice;

            // A stream starts again with the oldest it holds, and queues the rest behind it.
            Queue<short[]>? held = moved.Stream?.Samples;
            short[]? oldest = null;
            held?.TryDequeue(out oldest);
            SoundSample first = held is null
                ? voice.Sound
                : new SoundSample(voice.Sound.SampleRate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = oldest ?? [] };

            if (_stereo.Length < first.FrameCount * 2)
            {
                _stereo = new short[first.FrameCount * 2];
            }

            _ = ToStereo16(first, 1f, 0f, _stereo);
            uint left = Source(first, moved.Pitch, Heard(voice.Sound, voice.Level.Left, voice.Level), voice.Stream, out uint leftBuffer);
            _ = ToStereo16(first, 0f, 1f, _stereo);
            uint right = Source(first, moved.Pitch, Heard(voice.Sound, voice.Level.Right, voice.Level), voice.Stream, out uint rightBuffer);
            Voice here = voice with { Left = left, Right = right, LeftBuffer = leftBuffer, RightBuffer = rightBuffer };

            if (left == 0 || right == 0)
            {
                Release(here);
                ReportNoSource();
                continue;
            }

            if (moved.StartsIn is { } wait)
            {
                _startAt[voice.Id] = painted + wait;
            }

            if (moved.FreedIn is { } freed)
            {
                _freeAt[voice.Id] = painted + freed;
            }

            if (moved.Stream is { } was)
            {
                // A stream's buffers are its queue's.
                here = here with { LeftBuffer = 0, RightBuffer = 0 };
                StreamQueue queue = new() { Fed = was.Fed - was.Samples.Sum(static chunk => chunk.Length), Dequeued = was.Dequeued };
                queue.Left.Enqueue((leftBuffer, first.FrameCount));
                queue.Right.Enqueue((rightBuffer, first.FrameCount));
                queue.Samples.Enqueue(first.Pcm16.ToArray());
                _streams[voice.Id] = queue;
            }

            _playing.Add(here);
            _byId[voice.Id] = here;

            if (voice.Slot >= 0)
            {
                _slots[voice.Slot] = voice.Id;
            }

            foreach (short[] chunk in held ?? [])
            {
                Append(here, _streams[voice.Id], chunk);
            }

            _al.SetSourceProperty(left, SourceInteger.SampleOffset, moved.Offset);
            _al.SetSourceProperty(right, SourceInteger.SampleOffset, moved.Offset);

            if (moved.StartsIn is not null)
            {
                continue;
            }

            // One that stood silent stands here too, until `ListChannels` finds it heard. Started and paused in one update, because
            // OpenAL gives a source never started no place to read, which the next move would lose.
            _alc.SuspendContext(_context);
            StartBoth(left, right);

            if (voice.Level.Stands)
            {
                PauseBoth(left, right);
            }

            _alc.ProcessContext(_context);
        }
    }
}
