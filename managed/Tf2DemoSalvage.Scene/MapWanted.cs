using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Scene;

/// <summary>A map an old demo needs: its name, the version it recorded, and where its server served maps.</summary>
/// <param name="Name">The map, without extension, as the demo header names it.</param>
/// <param name="Checksum">
/// What <c>svc_ServerInfo</c> recorded — the four-byte CRC through 2011, the sixteen-byte hash from 2013 —
/// or null when the demo says nothing comparable; see <see cref="BspMapChecksum"/>.
/// </param>
/// <param name="DemoDownloadUrl">
/// The recording server's <c>sv_downloadurl</c>, or null when it sent none or sent something that is not
/// an absolute address. Only an http or https one is ever asked.
/// </param>
/// <param name="OrAnotherVersion">
/// Whether another version of the map will do when no source has this one: true when there is no copy to fall back to, since
/// another version is still more than no world (D162). It is kept under the plain name, never as the recorded one.
/// </param>
public readonly record struct MapWanted(
    string Name,
    IReadOnlyList<byte>? Checksum = null,
    Uri? DemoDownloadUrl = null,
    bool OrAnotherVersion = false)
{
    /// <summary>Builds what a demo wants for its map, from the two facts a demo carries about it.</summary>
    /// <param name="mapName">The map, as the demo header names it.</param>
    /// <param name="mapHash">
    /// The <c>ServerInfo</c> map hash — the field this project's own research settled as the map's
    /// checksum on every era, four bytes through 2011 and sixteen (MD5) from 2013
    /// (<c>docs/findings/43-what-identifies-a-map.md</c>). Its map CRC is a
    /// different, unidentified 32-bit field of the same message and never matches a real
    /// map; passing it here would compare against the wrong number on every pre-2013 demo.
    /// </param>
    /// <param name="serverConVars">The demo's own server ConVars, or null when none were ever sent.</param>
    /// <returns>The map to fetch, with an absolute download URL parsed if the server sent a usable one.</returns>
    /// <exception cref="ArgumentException"><paramref name="mapName"/> is empty or whitespace.</exception>
    public static MapWanted From(
        string mapName, IReadOnlyList<byte>? mapHash, ServerConVars? serverConVars)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapName);

        Uri? url = serverConVars?.Value("sv_downloadurl") is { Length: > 0 } raw &&
            Uri.TryCreate(raw, UriKind.Absolute, out Uri? parsed)
                ? parsed
                : null;

        return new MapWanted(mapName, mapHash, url);
    }

    /// <summary>What a demo wants, read off the front of its file: the header, then the signon.</summary>
    /// <param name="demoPath">The demo.</param>
    /// <param name="log">Told when the signon cannot be read.</param>
    /// <returns>The map; with no version and no address when the signon does not say or cannot be read.</returns>
    /// <exception cref="InvalidDataException">The header is not a demo's.</exception>
    /// <remarks>
    /// **One command at a time, to the first packet and no further** (B894): `svc_ServerInfo` and the server's ConVars are
    /// the signon's, so a whole match costs the signon alone and the map is ready while the decode runs (B507). A recording
    /// whose first packet carries them is read through that packet.
    ///
    /// **A signon that cannot be read is a map wanted by name**, whatever its decode threw: only the header was needed before,
    /// so a fault past it must not cost a demo its map. The decode is written to throw <see cref="InvalidDataException"/> and
    /// <see cref="EndOfStreamException"/>, and 3,635 randomly damaged signons of fifteen era demos threw nothing else
    /// (*measured* 2026-12-24); the catch is wider because the file is a stranger's.
    /// </remarks>
    public static MapWanted FromDemo(string demoPath, ILogger? log = null)
    {
        using Stream file = DemoFile.OpenRead(demoPath, out _);
        byte[] head = new byte[DemoHeader.SizeBytes];
        DemoHeader header = DemoHeader.Parse(head.AsSpan(0, file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)));

        NetDecodeState state = new() { NetworkProtocol = (ushort)header.NetworkProtocol };
        ServerConVars conVars = new();
        IReadOnlyList<byte>? hash = null;

        try
        {
            foreach (DemoCommand command in DemoCommandReader.Read(file))
            {
                if (command.Type is DemoCommandType.Signon or DemoCommandType.Packet)
                {
                    foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
                    {
                        if (message is ServerInfoMessage server)
                        {
                            hash = server.MapHash;
                        }
                        else if (message is SetConVarMessage set)
                        {
                            conVars.Apply(set);
                        }
                    }
                }

                if (command.Type == DemoCommandType.Packet)
                {
                    break;
                }
            }
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            // Whatever a stranger's signon does to the decoder, the demo still opens, and the decode reports the fault next. What
            // was read before it still stands. Out of memory is the machine's trouble and not the file's to hide.
            log?.LogWarning(failure, "{Message}", $"{Path.GetFileName(demoPath)}: its map's version could not be read; the map is found by name");
        }

        return string.IsNullOrWhiteSpace(header.MapName)
            ? new MapWanted(header.MapName)
            : From(header.MapName, hash, conVars);
    }
}
