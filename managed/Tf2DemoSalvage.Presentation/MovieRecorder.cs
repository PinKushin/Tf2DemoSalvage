using System;
using System.IO;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Presentation;

/// <summary>A movie being recorded: numbered pictures and one WAV, as `startmovie` writes them (finding 122).</summary>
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
    private long _soundFrames;

    private MovieRecorder(MovieRequest request, float frameRate, string folder, WaveWriter? wave)
    {
        _request = request;
        _frameRate = frameRate;
        _folder = folder;
        _wave = wave;
    }

    /// <summary>What is recorded.</summary>
    public MovieFiles Files => _request.Files;

    /// <summary>1 to 100.</summary>
    public int JpegQuality => _request.JpegQuality;

    /// <summary>The demo's time a frame of video is.</summary>
    public double FrameSeconds => 1d / _frameRate;

    /// <summary>Frames taken; the next picture's number.</summary>
    public int Frames { get; private set; }

    /// <summary>Begins a movie, its WAV opened.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="frameRate">Frames of video a second.</param>
    /// <param name="folder">Where movies go; made if missing.</param>
    /// <param name="refusal">What to say when it does not begin; null otherwise.</param>
    /// <returns>The recorder, or null.</returns>
    /// <remarks>
    /// Refused for a name `COM_IsValidPath` refuses (FUN_180176d10), which also keeps a movie inside its folder, and for a sound file
    /// already there. **Above Valve: a first picture already there is refused too.** The engine finds it a frame later, writes over it
    /// and ends the movie (FUN_180211db0), which costs the watcher a picture of the movie they meant to keep.
    /// </remarks>
    public static MovieRecorder? Start(MovieRequest request, float frameRate, string folder, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRate);

        string root = Path.GetFullPath(folder);

        if (!IsValidPath(request.Name) || Path.IsPathRooted(request.Name) ||
            !Path.GetFullPath(Path.Combine(root, request.Name)).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            refusal = $"StartMovie: invalid path: {request.Name}";
            return null;
        }

        string sound = Path.Combine(root, request.Sound);

        foreach (string file in (string[])[
            request.Files.HasFlag(MovieFiles.Wav) ? sound : string.Empty,
            request.Files.HasFlag(MovieFiles.Tga) ? Path.Combine(root, request.Picture(0, "tga")) : string.Empty,
            request.Files.HasFlag(MovieFiles.Jpeg) ? Path.Combine(root, request.Picture(0, "jpg")) : string.Empty])
        {
            if (file.Length > 0 && File.Exists(file))
            {
                refusal = $"StartMovie: File {file} already exists";
                return null;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(sound)!);
        refusal = null;

        return new MovieRecorder(
            request, frameRate, root, request.Files.HasFlag(MovieFiles.Wav) ? new WaveWriter(File.Create(sound), SoundRate, channels: 2) : null);
    }

    /// <summary>The file this frame's picture goes to.</summary>
    /// <param name="extension">`tga` or `jpg`.</param>
    /// <returns>Its full path.</returns>
    public string PicturePath(string extension) => Path.Combine(_folder, _request.Picture(Frames, extension));

    /// <summary>How many frames of sound belong to this frame of video, so the two never drift apart.</summary>
    /// <returns>The number, from the movie's start rather than from the last frame, so no fraction is lost.</returns>
    /// <remarks>Due whether or not a file takes it: the mixer has to move on with the movie's frames either way.</remarks>
    public int SoundDue() => (int)((long)Math.Round((Frames + 1) * SoundRate / _frameRate) - _soundFrames);

    /// <summary>Writes this frame's sound.</summary>
    /// <param name="mix">Interleaved stereo, -1 to 1; what is past that is held at it, as the engine's paint clips.</param>
    public void Sound(ReadOnlySpan<float> mix)
    {
        _soundFrames += mix.Length / 2;

        if (_wave is null)
        {
            return;
        }

        short[] samples = new short[mix.Length];

        for (int at = 0; at < mix.Length; at++)
        {
            samples[at] = (short)Math.Clamp(mix[at] * 32768f, short.MinValue, short.MaxValue);
        }

        _wave.Write(samples);
    }

    /// <summary>This frame is done: the next picture's number is one more.</summary>
    public void FrameTaken() => Frames++;

    /// <summary>Closes the sound file, its sizes filled in.</summary>
    public void Dispose() => _wave?.Dispose();

    /// <summary>`COM_IsValidPath`: not empty, and without <c>\\</c>, <c>:</c>, <c>..</c> or a line end (FUN_180176d10).</summary>
    private static bool IsValidPath(string name) =>
        name.Length > 0 && !name.Contains(@"\\", StringComparison.Ordinal) && !name.Contains(':', StringComparison.Ordinal) &&
        !name.Contains("..", StringComparison.Ordinal) && !name.Contains('\n', StringComparison.Ordinal) && !name.Contains('\r', StringComparison.Ordinal);
}
