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

    /// <summary>One AVI with its sound (<see cref="AviWriter"/>); the engine's one file, `h264`, is this bit and 8.</summary>
    Avi = 2,

    /// <summary>A numbered JPEG a frame.</summary>
    Jpeg = 0x10,
}

/// <summary>`startmovie`'s arguments (`engine.dll` x64 build 1007, FUN_180091460; finding 122).</summary>
/// <param name="Name">The movie's name, which every file's starts with.</param>
/// <param name="Files">What is written.</param>
public sealed record MovieRequest(string Name, MovieFiles Files)
{
    private const string Usage =
        "startmovie <filename> [types]\n" +
        " (default = TGAs + .wav file)\n" +
        " avi = one .avi file, pictures and sound, uncompressed\n" +
        " raw = TGAs + .wav file, same as default\n" +
        " tga = TGAs\n" +
        " jpg/jpeg = JPegs\n" +
        " wav = Write .wav audio file\n" +
        " jpeg_quality nnn = set jpeg quality to nnn (range 1 to 100), default 50";

    /// <summary>Reads the words after the command, in order, each adding its files; `jpg` takes the TGAs off.</summary>
    /// <param name="words">The words.</param>
    /// <param name="refusal">What to say when nothing is recorded; null otherwise.</param>
    /// <returns>The request, or null when refused.</returns>
    /// <remarks>
    /// **`avi` writes one, above Valve**: TF2's says "AVI is no longer supported!". Its `h264` needs QuickTime installed, which nobody has
    /// now, so that is refused.
    /// </remarks>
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
        bool number = false;

        foreach (string word in words.Skip(1))
        {
            // `jpeg_quality`'s number is the word after it, whatever it is; no JPEG is written here to use it.
            if (number)
            {
                number = false;
                continue;
            }

            switch (word.ToUpperInvariant())
            {
                case AviWord:
                    files |= MovieFiles.Avi;
                    break;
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
                    break;
                default:
                    break;
            }
        }

        if (files == MovieFiles.None)
        {
            refusal = "Missing or unknown recording types, must specify 'avi', 'raw', 'tga', 'jpg' or 'wav'";
            return null;
        }

        return new MovieRequest(words[0], files);
    }

    /// <summary>The word for one file, which the menu and `--movie` say unless told otherwise.</summary>
    public const string AviWord = "AVI";

    /// <summary>Whether a word is one of the types, for a line with more on it after them.</summary>
    /// <param name="word">The word.</param>
    /// <returns>True for a type `startmovie` knows, whether or not this viewer writes it.</returns>
    public static bool IsType(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return word.ToUpperInvariant() is AviWord or "RAW" or "TGA" or "WAV" or "JPG" or "JPEG" or "WEBM" or "H264";
    }

    /// <summary>The one file, `%s.avi`.</summary>
    public string Avi => Name + ".avi";

    /// <summary>A frame's picture, `%s%04d` and its extension (FUN_180212010); the first is 0.</summary>
    /// <param name="number">The frame's number.</param>
    /// <returns>The file's name.</returns>
    public string Picture(int number) => string.Create(CultureInfo.InvariantCulture, $"{Name}{number:0000}.tga");

    /// <summary>The sound, `%s.WAV` (FUN_18008f400).</summary>
    public string Sound => Name + ".WAV";

    /// <summary>Frames a second of video: `host_framerate`'s, and 30 when that is 0.</summary>
    /// <param name="hostFramerate">The cvar's value.</param>
    /// <returns>The rate.</returns>
    /// <remarks>By the frame's length, which is what `host_framerate` sets: 0.5 is a frame each half second, two a second.</remarks>
    public static double FrameRate(float hostFramerate) => hostFramerate switch
    {
        > 1f => hostFramerate,
        > 0f => 1d / hostFramerate,
        _ => 30d,
    };
}
