using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which version each map file is, remembered by its path, length and write time (B894).</summary>
/// <param name="folder">This application's own maps folder, which the list is kept in.</param>
/// <remarks>
/// **Every open asks**, because a name does not say the version, and the answer is a hash over the whole file, which the load
/// would wait for each time. A changed file has another length or write time and is read again.
/// </remarks>
public sealed class MapHashes(string folder)
{
    private readonly string _list = Path.Combine(folder, "map-hashes.txt");
    private readonly ConcurrentDictionary<string, (uint Crc, byte[] Md5)> _known = new(StringComparer.Ordinal);
    private bool _read;

    /// <summary>The most bytes a map may have and be read.</summary>
    internal int Most { get; init; } = FileLimits.Map;

    /// <summary>Whether a map on disk is a different version from the one the demo recorded, or cannot be read to say.</summary>
    /// <param name="path">The map's file.</param>
    /// <param name="checksum">What the demo recorded, or null when it says nothing.</param>
    /// <returns>True for a definite no; false when it is that map or there is nothing to compare.</returns>
    public bool IsAnotherVersion(string path, IReadOnlyList<byte>? checksum) => IsAnotherVersion(() => Of(path), checksum);

    /// <summary>Whether a map's bytes are a different version from the one the demo recorded.</summary>
    /// <param name="map">The map, which is not remembered.</param>
    /// <param name="checksum">What the demo recorded, or null when it says nothing.</param>
    /// <returns>True for a definite no; false when it is that map or there is nothing to compare.</returns>
    public static bool IsAnotherVersion(byte[] map, IReadOnlyList<byte>? checksum) =>
        IsAnotherVersion(() => BspMapChecksum.OfMap(map), checksum);

    private static bool IsAnotherVersion(Func<(uint Crc, byte[] Md5)> hash, IReadOnlyList<byte>? checksum)
    {
        if (checksum is not { Count: > 0 })
        {
            return false;
        }

        try
        {
            return BspMapChecksum.Matches(hash(), checksum) == false;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Unreadable, or no map by its header. Cannot be confirmed as the recorded map, so it is treated as a definite
            // mismatch: worth fetching the right version for, worth falling back to if that fails.
            return true;
        }
    }

    private (uint Crc, byte[] Md5) Of(string path)
    {
        FileInfo file = new(path);
        string key = string.Create(CultureInfo.InvariantCulture, $"{file.Length} {file.LastWriteTimeUtc.Ticks} {file.FullName}");

        if (!_read)
        {
            ReadList();
            _read = true;
        }

        if (_known.TryGetValue(key, out (uint Crc, byte[] Md5) known))
        {
            return known;
        }

        (uint Crc, byte[] Md5) hashed = BspMapChecksum.OfMap(FileLimits.ReadAllBytes(path, Most));
        _known[key] = hashed;

        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(_list, string.Create(
                CultureInfo.InvariantCulture, $"{hashed.Crc:X8} {Convert.ToHexString(hashed.Md5)} {key}\n"));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another viewer is writing its own line, or the disk is full: this file is hashed again next time.
        }

        return hashed;
    }

    /// <summary>Reads what earlier runs hashed. A line that is not one of ours is passed over.</summary>
    private void ReadList()
    {
        try
        {
            if (!File.Exists(_list))
            {
                return;
            }

            foreach (string line in File.ReadLines(_list))
            {
                string[] parts = line.Split(' ', 3);
                byte[] md5 = new byte[16];

                if (parts.Length == 3 &&
                    uint.TryParse(parts[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint crc) &&
                    parts[1].Length == 32 &&
                    Convert.FromHexString(parts[1], md5, out _, out _) == System.Buffers.OperationStatus.Done)
                {
                    _known[parts[2]] = (crc, md5);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Without the list every map is hashed once more, which is slower and never wrong.
        }
    }
}
