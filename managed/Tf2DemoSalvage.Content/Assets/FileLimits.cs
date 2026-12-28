using System.Globalization;
using System.IO;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// The most a file of each kind may hold and still be read (B1046): one larger than the memory, put in the game's folder, ended the viewer.
/// Past its limit a file is an <see cref="InvalidDataException"/>, as any other unreadable one.
/// </summary>
/// <remarks>Above Valve. Each is several times the largest TF2 ships, measured on the install of 2026-12-28.</remarks>
public static class FileLimits
{
    /// <summary>A map; TF2's largest, `pl_embargo`, is 144 MB.</summary>
    public const int Map = 1024 * 1024 * 1024;

    /// <summary>One game file, loose or packed.</summary>
    public const int GameFile = 256 * 1024 * 1024;

    /// <summary>An archive's directory tree, its data beside it not counted; TF2's largest, `tf2_misc_dir.vpk`, is 4 MB.</summary>
    public const int ArchiveTree = 64 * 1024 * 1024;

    /// <summary>A text file: the settings, `gameinfo.txt`, an FGD.</summary>
    public const int Text = 16 * 1024 * 1024;

    /// <summary>Reads a file whole, up to a limit.</summary>
    /// <param name="path">The file.</param>
    /// <param name="most">The limit, one of this class's.</param>
    /// <returns>Its bytes.</returns>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="InvalidDataException">It is past the limit; nothing of it was read.</exception>
    /// <remarks>The length is the open file's: a link's own is not its target's, and a file can grow between two looks.</remarks>
    public static byte[] ReadAllBytes(string path, int most)
    {
        using FileStream file = File.OpenRead(path);
        Check(path, file.Length, most);

        byte[] bytes = new byte[file.Length];
        file.ReadExactly(bytes);

        return bytes;
    }

    /// <summary>Reads a text file whole, up to <see cref="Text"/>: UTF-8 unless its first bytes say otherwise.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its text.</returns>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="InvalidDataException">It is past the limit; nothing of it was read.</exception>
    public static string ReadAllText(string path)
    {
        using StreamReader reader = new(new MemoryStream(ReadAllBytes(path, Text)));

        return reader.ReadToEnd();
    }

    /// <summary>Refuses a length past a limit.</summary>
    /// <param name="name">The file, for the message.</param>
    /// <param name="length">How many bytes are to be read.</param>
    /// <param name="most">The limit.</param>
    /// <exception cref="InvalidDataException">The length is past the limit.</exception>
    public static void Check(string name, long length, int most)
    {
        if (length > most)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture, $"'{name}' is {length:N0} bytes, and no more than {most:N0} are read of its kind."));
        }
    }
}
