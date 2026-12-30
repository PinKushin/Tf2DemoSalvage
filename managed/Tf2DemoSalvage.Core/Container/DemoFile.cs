using System;
using System.IO;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A demo file as it is read everywhere: as it is, or mended where it is damaged and can be (B1294, D309).</summary>
/// <remarks>
/// **One place opens a demo to read it**, so the viewer, the command line and a mended copy written to disk all have the same bytes.
/// Looking for damage in a whole demo costs a few reads: each command of the load data is stepped over by its length.
/// </remarks>
public static class DemoFile
{
    /// <summary>Read-ahead; the command reader asks for a few bytes at a time.</summary>
    private const int BufferBytes = 1 << 16;

    /// <summary>Opens a demo to read.</summary>
    /// <param name="path">The file.</param>
    /// <returns>A stream at its start, which can be sought.</returns>
    public static Stream OpenRead(string path) => OpenRead(path, out _);

    /// <summary>Opens a demo to read, and says what was mended.</summary>
    /// <param name="path">The file.</param>
    /// <param name="mend">The repair it is read through; null for none.</param>
    /// <returns>A stream at its start, which can be sought.</returns>
    public static Stream OpenRead(string path, out DemoMend? mend)
    {
        FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes, FileOptions.SequentialScan);

        try
        {
            mend = DemoMend.Find(file);
            file.Seek(0, SeekOrigin.Begin);
            return mend?.Over(file) ?? file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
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
    /// <exception cref="IOException"><paramref name="target"/> exists.</exception>
    public static DemoMend? WriteMended(string path, string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        using Stream stream = OpenRead(path, out DemoMend? mend);

        if (mend is not null)
        {
            using FileStream copy = new(target, FileMode.CreateNew, FileAccess.Write);
            stream.CopyTo(copy);
        }

        return mend;
    }
}
