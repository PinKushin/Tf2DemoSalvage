using System;
using System.IO;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Render;

namespace Tf2DemoSalvage.Presentation;

/// <summary>A movie being recorded: numbered pictures and one WAV, as `startmovie` writes them (finding 122), or one AVI of both.</summary>
/// <remarks>
/// Knows files, numbers and how much sound a frame is; the frame loop says when. Every frame it is handed is one frame of video,
/// however long it took to draw, so the caller runs the demo by <see cref="FrameSeconds"/> while one records.
/// </remarks>
public sealed class MovieRecorder : IDisposable
{
    /// <summary>The sound's rate, `0xac44` (FUN_1800432a0).</summary>
    public const int SoundRate = 44100;

    private readonly MovieRequest _request;
    private readonly string _folder;
    private readonly double _frameRate;
    private readonly WaveWriter? _wave;
    private readonly AviWriter? _avi;
    private readonly Func<string, long?> _free;
    private long _soundFrames;
    private double _bytesPerSecond;

    private MovieRecorder(MovieRequest request, double frameRate, string folder, Func<string, long?> free, WaveWriter? wave, AviWriter? avi)
    {
        _request = request;
        _frameRate = frameRate;
        _folder = folder;
        _free = free;
        _wave = wave;
        _avi = avi;
    }

    /// <summary>What is recorded.</summary>
    public MovieFiles Files => _request.Files;

    /// <summary>The demo's time a frame of video is.</summary>
    public double FrameSeconds => 1d / _frameRate;

    /// <summary>Frames taken; the next picture's number.</summary>
    public int Frames { get; private set; }

    /// <summary>Begins a movie, its WAV opened.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="frameRate">Frames of video a second.</param>
    /// <param name="folder">Where movies go; made if missing.</param>
    /// <param name="refusal">What to say when it does not begin; null otherwise.</param>
    /// <param name="free">What a folder's disk has free; the real disk's unless given (<see cref="MovieDisk.Free"/>).</param>
    /// <returns>The recorder, or null.</returns>
    /// <remarks>
    /// Refused for a name `COM_IsValidPath` refuses (FUN_180176d10), which also keeps a movie inside its folder, and for a sound file
    /// already there. **Above Valve: a first picture already there is refused too.** The engine finds it a frame later, writes over it
    /// and ends the movie (FUN_180211db0), which costs the watcher a picture of the movie they meant to keep.
    ///
    /// Windows' device names (`CON`, `NUL`, `COM1`) are no refusal of `COM_IsValidPath`'s, and none is made of them here: a Windows that
    /// still keeps them turns the path into the device's, which is outside the folder and refused as any other; one that does not writes the file.
    /// </remarks>
    public static MovieRecorder? Start(
        MovieRequest request, double frameRate, string folder, out string? refusal, Func<string, long?>? free = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRate);

        string root = Path.GetFullPath(folder);
        string inside = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

        if (!IsValidPath(request.Name) || Path.IsPathRooted(request.Name) ||
            !Path.GetFullPath(Path.Combine(root, request.Name)).StartsWith(inside, StringComparison.OrdinalIgnoreCase))
        {
            refusal = $"StartMovie: invalid path: {request.Name}";
            return null;
        }

        string sound = Path.Combine(root, request.Sound), movie = Path.Combine(root, request.Avi);

        foreach (string file in (string[])[
            request.Files.HasFlag(MovieFiles.Avi) ? movie : string.Empty,
            request.Files.HasFlag(MovieFiles.Wav) ? sound : string.Empty,
            request.Files.HasFlag(MovieFiles.Tga) ? Path.Combine(root, request.Picture(0)) : string.Empty])
        {
            if (file.Length > 0 && File.Exists(file))
            {
                refusal = $"StartMovie: File {file} already exists";
                return null;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(sound)!);
        refusal = null;

        // The AVI first: closed with nothing in it, it takes itself away, so a WAV that cannot be made leaves nothing behind either.
        AviWriter? avi = request.Files.HasFlag(MovieFiles.Avi) ? new AviWriter(movie, frameRate, SoundRate) : null;

        try
        {
            WaveWriter? wave = request.Files.HasFlag(MovieFiles.Wav) ? new WaveWriter(File.Create(sound), SoundRate, channels: 2) : null;
            return new MovieRecorder(request, frameRate, root, free ?? MovieDisk.Free, wave, avi);
        }
        catch
        {
            avi?.Dispose();
            throw;
        }
    }

    /// <summary>What to tell of the disk before the first picture, and from here on what a second takes is known.</summary>
    /// <param name="size">The pictures' size.</param>
    /// <param name="seconds">How long the clip is, or null when nobody knows yet.</param>
    /// <returns>The sentence.</returns>
    public string Cost((int Width, int Height) size, double? seconds)
    {
        _bytesPerSecond = MovieDisk.BytesPerSecond(Files, size, _frameRate);
        return MovieDisk.Say(_bytesPerSecond, seconds, _free(_folder), _folder);
    }

    /// <summary>Why the movie has to end before its next frame, looked at once a second of it; null to go on.</summary>
    /// <returns>The reason, or null.</returns>
    public string? MustEnd()
    {
        if (_avi is { Full: true })
        {
            return "the movie is as long as one AVI can be here";
        }

        // After the first frame and each second's last: asking a disk is quick, and not free.
        bool looks = Frames == 1 || Math.Floor((Frames + 1) * FrameSeconds) > Math.Floor(Frames * FrameSeconds);
        return looks && MovieDisk.NearlyFull(_free(_folder), _bytesPerSecond) ? "the disk is nearly full" : null;
    }

    /// <summary>Who takes this frame's picture as it is drawn, or null when no file has pictures of this kind.</summary>
    /// <returns>For an AVI: the picture's width, height, bytes and stride, on the drawing thread.</returns>
    public PictureReader? Picture()
    {
        if (_avi is not { } avi)
        {
            return null;
        }

        // Its name is asked for now: the number goes on before the drawing thread writes it.
        string? file = Files.HasFlag(MovieFiles.Tga) ? PicturePath : null;

        return (width, height, bgra, stride) =>
        {
            avi.Picture(width, height, bgra, stride);

            if (file is not null)
            {
                using FileStream picture = new(file, FileMode.Create);
                TgaWriter.Write(picture, width, height, bgra, stride);
            }
        };
    }

    /// <summary>The file this frame's picture goes to.</summary>
    public string PicturePath => Path.Combine(_folder, _request.Picture(Frames));

    /// <summary>How many frames of sound belong to this frame of video, so the two never drift apart.</summary>
    /// <returns>The number, from the movie's start rather than from the last frame, so no fraction is lost.</returns>
    /// <remarks>Due whether or not a file takes it: the mixer has to move on with the movie's frames either way.</remarks>
    public int SoundDue() => (int)((long)Math.Round((Frames + 1L) * SoundRate / _frameRate) - _soundFrames);

    /// <summary>Writes this frame's sound.</summary>
    /// <param name="mix">Interleaved stereo, -1 to 1; what is past that is held at it, as the engine's paint clips.</param>
    public void Sound(ReadOnlySpan<float> mix)
    {
        _soundFrames += mix.Length / 2;

        if (_wave is null && _avi is null)
        {
            return;
        }

        short[] samples = new short[mix.Length];

        for (int at = 0; at < mix.Length; at++)
        {
            samples[at] = (short)Math.Clamp(mix[at] * 32768f, short.MinValue, short.MaxValue);
        }

        _wave?.Write(samples);
        _avi?.Sound(samples);
    }

    /// <summary>This frame is done: the next picture's number is one more.</summary>
    public void FrameTaken() => Frames++;

    /// <summary>Completes the files that need it.</summary>
    public void Dispose()
    {
        try
        {
            _wave?.Dispose();
        }
        finally
        {
            _avi?.Dispose();
        }
    }

    /// <summary>`COM_IsValidPath`: not empty, and without <c>\\</c>, <c>:</c>, <c>..</c> or a line end (FUN_180176d10).</summary>
    private static bool IsValidPath(string name) =>
        name.Length > 0 && !name.Contains(@"\\", StringComparison.Ordinal) && !name.Contains(':', StringComparison.Ordinal) &&
        !name.Contains("..", StringComparison.Ordinal) && !name.Contains('\n', StringComparison.Ordinal) && !name.Contains('\r', StringComparison.Ordinal);
}
