using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a recording writes, with `startmovie`'s own flag values (finding 122).</summary>
[Flags]
public enum MovieFiles
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>A numbered TGA a frame.</summary>
    Tga = 1,

    /// <summary>One WAV.</summary>
    Wav = 4,

    /// <summary>A numbered JPEG a frame.</summary>
    Jpeg = 0x10,
}

/// <summary>`startmovie`'s arguments (`engine.dll` x64 build 1007, FUN_180091460; finding 122).</summary>
/// <param name="Name">The movie's name, which every file's starts with.</param>
/// <param name="Files">What is written.</param>
/// <param name="JpegQuality">1 to 100.</param>
public sealed record MovieRequest(string Name, MovieFiles Files, int JpegQuality)
{
    private const int DefaultJpegQuality = 50;

    private const string Usage =
        "startmovie <filename> [types]\n" +
        " (default = TGAs + .wav file)\n" +
        " raw = TGAs + .wav file, same as default\n" +
        " tga = TGAs\n" +
        " jpg/jpeg = JPegs\n" +
        " wav = Write .wav audio file\n" +
        " jpeg_quality nnn = set jpeg quality to nnn (range 1 to 100), default 50";

    /// <summary>Reads the words after the command, in order, each adding its files; `jpg` takes the TGAs off.</summary>
    /// <param name="words">The words.</param>
    /// <param name="refusal">What to say when nothing is recorded; null otherwise.</param>
    /// <returns>The request, or null when refused.</returns>
    /// <remarks>TF2's `h264` needs QuickTime installed, which nobody has now, so it is refused like its `avi`.</remarks>
    public static MovieRequest? Parse(IReadOnlyList<string> words, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(words);
        refusal = null;

        if (words.Count == 0)
        {
            refusal = Usage;
            return null;
        }

        MovieFiles files = words.Count == 1 ? MovieFiles.Tga | MovieFiles.Wav : MovieFiles.None;
        int quality = DefaultJpegQuality;

        bool number = false;

        foreach (string word in words.Skip(1))
        {
            // `jpeg_quality`'s number is the word after it; `atoi` of what is no number is 0, which the range takes to 1.
            if (number)
            {
                number = false;
                _ = int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int asked);
                quality = Math.Clamp(asked, 1, 100);
                continue;
            }

            switch (word.ToUpperInvariant())
            {
                case "AVI":
                    refusal = "AVI is no longer supported!";
                    return null;
                case "WEBM":
                    refusal = "WebM is not supported on this platform!";
                    return null;
                case "H264":
                    refusal = "h264 is not supported: it was QuickTime's.";
                    return null;
                case "RAW":
                    files |= MovieFiles.Tga | MovieFiles.Wav;
                    break;
                case "TGA":
                    files |= MovieFiles.Tga;
                    break;
                case "JPG" or "JPEG":
                    files = (files & ~MovieFiles.Tga) | MovieFiles.Jpeg;
                    break;
                case "WAV":
                    files |= MovieFiles.Wav;
                    break;
                case "JPEG_QUALITY":
                    number = true;
                    quality = 1;
                    break;
                default:
                    break;
            }
        }

        if (files == MovieFiles.None)
        {
            refusal = "Missing or unknown recording types, must specify 'raw', 'tga', 'jpg' or 'wav'";
            return null;
        }

        return new MovieRequest(words[0], files, quality);
    }

    /// <summary>A frame's picture, `%s%04d` and its extension (FUN_180212010); the first is 0.</summary>
    /// <param name="number">The frame's number.</param>
    /// <param name="extension">`tga` or `jpg`.</param>
    /// <returns>The file's name.</returns>
    public string Picture(int number, string extension) => string.Create(CultureInfo.InvariantCulture, $"{Name}{number:0000}.{extension}");

    /// <summary>The sound, `%s.WAV` (FUN_18008f400).</summary>
    public string Sound => Name + ".WAV";

    /// <summary>Frames a second of video: `host_framerate`'s, and 30 when that is 0.</summary>
    /// <param name="hostFramerate">The cvar's value.</param>
    /// <returns>The rate.</returns>
    public static float FrameRate(float hostFramerate) => hostFramerate > 0f ? hostFramerate : 30f;
}
