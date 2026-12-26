using System;
using System.Globalization;
using System.IO;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a movie takes on its disk, beside what the disk has (D300 step 1).</summary>
/// <remarks>Above Valve: `startmovie` says neither, and a full disk stops it where it happens to be.</remarks>
public static class MovieDisk
{
    /// <summary>What a movie leaves free, beside its next seconds: less than this and Windows itself begins to fail.</summary>
    internal const long Spare = 512L << 20;

    private const double Gigabyte = 1e9;

    /// <summary>What is free where a folder is, or null when it cannot be asked, as of a network share.</summary>
    /// <param name="folder">The folder, there or not.</param>
    /// <returns>Bytes, or null.</returns>
    public static long? Free(string folder)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null;
        }
        catch (Exception unknown) when (unknown is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Unknown is an answer: the movie is recorded and nothing is said of the disk.
            return null;
        }
    }

    /// <summary>What a second of a movie takes.</summary>
    /// <param name="files">What is written.</param>
    /// <param name="size">The pictures' size.</param>
    /// <param name="frameRate">Pictures a second.</param>
    /// <returns>Bytes.</returns>
    public static double BytesPerSecond(MovieFiles files, (int Width, int Height) size, double frameRate)
    {
        const double Sound = MovieRecorder.SoundRate * 2d * sizeof(short);
        double pictures = 0d, sound = 0d;

        if (files.HasFlag(MovieFiles.Avi))
        {
            pictures += AviWriter.PictureBytes(size.Width, size.Height);
            sound += Sound;
        }

        if (files.HasFlag(MovieFiles.Tga))
        {
            pictures += (size.Width * 3d * size.Height) + 18d;
        }

        if (files.HasFlag(MovieFiles.Wav))
        {
            sound += Sound;
        }

        return (pictures * frameRate) + sound;
    }

    /// <summary>Whether a disk is too near full to take another second.</summary>
    /// <param name="free">What is free, or null for unknown.</param>
    /// <param name="bytesPerSecond">What a second takes.</param>
    /// <returns>True to end the movie now.</returns>
    public static bool NearlyFull(long? free, double bytesPerSecond) => free < Spare + (2d * bytesPerSecond);

    /// <summary>What to tell before the first picture.</summary>
    /// <param name="bytesPerSecond">What a second takes.</param>
    /// <param name="seconds">How long the clip is, or null when nobody knows yet.</param>
    /// <param name="free">What is free, or null for unknown.</param>
    /// <param name="folder">Where it goes.</param>
    /// <returns>The sentence.</returns>
    public static string Say(double bytesPerSecond, double? seconds, long? free, string folder)
    {
        double takes = bytesPerSecond * (seconds ?? 60d);
        string said = $"It takes about {Size(takes)}{(seconds is null ? " a minute" : string.Empty)}";

        if (free is not { } bytes)
        {
            return said + ".";
        }

        double room = Math.Max(0d, bytes - Spare);
        said += $"; {Path.GetPathRoot(Path.GetFullPath(folder))} has {Size(bytes)} free";

        if (seconds is null)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{said}, room for {room / bytesPerSecond / 60d:0.#} minutes.");
        }

        return takes > room ? said + ", so it will end early." : said + ".";
    }

    private static string Size(double bytes) => bytes >= Gigabyte
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / Gigabyte:0.#} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(bytes / 1e6):0} MB");
}
