using System;
using System.IO;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A demo file as the viewer and the command line read it: as it is, or mended where it is damaged and can be (B1294, D309).</summary>
/// <remarks>
/// **One place opens a demo's commands to play or to print them**, so the viewer, the command line and a mended copy written to disk all have the same bytes. Not through
/// here: the assembly text, which compiles back to the file's own bytes, and the probes. Looking for damage steps over every command by its length, once for a
/// file: opening a demo asks several times.
/// </remarks>
public static class DemoFile
{
    /// <summary>Read-ahead; the command reader asks for a few bytes at a time.</summary>
    private const int BufferBytes = 1 << 16;

    /// <summary>The file looked at last, and what was found.</summary>
    private static Looked? s_last;

    /// <summary>The repair a demo needs.</summary>
    /// <param name="path">The file.</param>
    /// <returns>It; null for a demo that needs none or has none.</returns>
    public static DemoMend? MendOf(string path)
    {
        using FileStream file = Raw(path);
        string full = Path.GetFullPath(path);

        // The log's as well, which a user may put there after a first look; a file that is not there has a time of its own.
        Looked look = new(full, file.Length, File.GetLastWriteTimeUtc(full), File.GetLastWriteTimeUtc(DemoRosters.LogOf(full)), null);

        if (s_last is { } last && last with { Mend = null } == look)
        {
            return last.Mend;
        }

        DemoMend? mend = DemoMend.Find(file);

        if (mend is not null)
        {
            using Stream mended = OpenRead(path, mend);
            mend = mend.Named(mended, DemoRosters.LogBeside(full));
        }

        s_last = look with { Mend = mend };
        return mend;
    }

    /// <summary>Opens a demo to read, and says what was mended.</summary>
    /// <param name="path">The file.</param>
    /// <param name="mend">The repair it is read through; null for none.</param>
    /// <returns>A stream at its start, which can be sought.</returns>
    public static Stream OpenRead(string path, out DemoMend? mend)
    {
        mend = MendOf(path);
        return OpenRead(path, mend);
    }

    /// <summary>Opens a demo to read through a repair found before.</summary>
    /// <param name="path">The file.</param>
    /// <param name="mend">What <see cref="MendOf"/> answered for it.</param>
    /// <returns>A stream at its start, which can be sought.</returns>
    public static Stream OpenRead(string path, DemoMend? mend)
    {
        FileStream file = Raw(path);
        return mend?.Over(file) ?? file;
    }

    /// <summary>A demo's bytes.</summary>
    /// <param name="path">The file.</param>
    /// <param name="mend">The repair they are read through; null for none.</param>
    /// <returns>All of them.</returns>
    public static byte[] ReadAllBytes(string path, out DemoMend? mend)
    {
        using Stream stream = OpenRead(path, out mend);
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Writes a demo as it is read here to a new file: a damaged one mended.</summary>
    /// <param name="path">The file.</param>
    /// <param name="target">The new file, which must not be there yet.</param>
    /// <returns>The repair it was written with; null for a demo that needs none or has none, and then nothing is written.</returns>
    /// <exception cref="IOException"><paramref name="target"/> exists, or cannot be written; no part of it is left.</exception>
    public static DemoMend? WriteMended(string path, string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        DemoMend? mend = MendOf(path);
        DemoBaselines? baselines;

        using (Stream read = OpenRead(path, mend))
        {
            baselines = DemoBaselines.Of(read);
        }

        if (baselines is not null)
        {
            mend = DemoMend.WithBaselines(mend, baselines.Count);
        }

        if (mend is null)
        {
            return null;
        }

        // Beside the target and moved there once it is whole: half a copy would look like a demo that was cut.
        string part = $"{Path.GetFullPath(target)}.{Guid.NewGuid():N}.tmp";

        try
        {
            using (Stream stream = OpenRead(path, MendOf(path)))
            using (FileStream copy = new(part, FileMode.CreateNew, FileAccess.Write))
            {
                if (baselines is null)
                {
                    stream.CopyTo(copy);
                }
                else
                {
                    baselines.Write(stream, copy);
                }
            }

            File.Move(part, target, overwrite: false);
        }
        finally
        {
            // Nothing after the move.
            File.Delete(part);
        }

        return mend;
    }

    /// <summary>What a file was when it was looked at, and what was found.</summary>
    private sealed record Looked(string Path, long Length, DateTime Written, DateTime Log, DemoMend? Mend);

    private static FileStream Raw(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes, FileOptions.SequentialScan);
}
