using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.BZip2;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Scene;

/// <summary>A map an old demo needs: its name, the version it recorded, and where its server served maps.</summary>
/// <param name="Name">The map, without extension, as the demo header names it.</param>
/// <param name="Checksum">
/// What <c>svc_ServerInfo</c> recorded — the four-byte CRC through 2011, the sixteen-byte hash from 2013 —
/// or null when the demo says nothing comparable; see <see cref="BspMapChecksum.Matches"/>.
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
    /// <returns>The map; with no version and no address when the signon does not say or cannot be read.</returns>
    /// <exception cref="InvalidDataException">The header is not a demo's.</exception>
    /// <remarks>
    /// **One command at a time, to the first packet and no further** (B894): `svc_ServerInfo` and the server's ConVars are
    /// the signon's, so a whole match costs the signon alone and the map is ready while the decode runs (B507). A recording
    /// whose first packet carries them is read through that packet.
    ///
    /// **A signon that cannot be read is a map wanted by name**, as every demo's was before: the decode opens the same file
    /// next and says what is wrong with it.
    /// </remarks>
    public static MapWanted FromDemo(string demoPath)
    {
        using FileStream file = File.OpenRead(demoPath);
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
        catch (Exception failure) when (failure is InvalidDataException or EndOfStreamException)
        {
            // The decode reads the same bytes next and reports them; what was read before the fault still names the map.
        }

        return string.IsNullOrWhiteSpace(header.MapName)
            ? new MapWanted(header.MapName)
            : From(header.MapName, hash, conVars);
    }
}

/// <summary>
/// Fetches a map the user does not have, from a public fast-download mirror.
/// </summary>
/// <remarks>
/// **This is the mechanism a game server already uses.** Joining a server whose map you lack pulls
/// the file from its <c>sv_downloadurl</c> and drops it into your own maps folder. A demo recorded on
/// such a server carries that URL, so it is asked first; a public mirror serving the same layout —
/// <c>ROOT/maps/NAME.bsp</c> — is the fallback (D162).
///
/// **In the engine's order, read from `engine.dll`'s download queue.** It uses the server's URL only
/// when the value begins <c>"http://"</c> or <c>"https://"</c>, and queues <c>"%s.bz2"</c> — the
/// compressed file — before the plain one, unless the compressed one is already on disk. This took the
/// uncompressed form alone until D162, on the reasoning that a decompressor was not worth adding. A
/// server that carries only <c>.bsp.bz2</c>, which is common, then had nothing to give.
///
/// **And the version the demo recorded.** A Valve map keeps its name across updates, so the name
/// cannot choose the version; the demo's checksum can, through <see cref="BspMapChecksum"/>. A file
/// whose checksum differs is refused and the next source tried.
///
/// **Everything here is D32 territory.** The map name comes out of a demo header written by a
/// stranger, the response comes from a host nobody here controls, and the result is fed straight
/// into a binary parser. So:
///
/// - The name is refused if it is a path, exactly as <see cref="MapLocator"/> refuses one. The
///   check has to exist on both sides: a program that only *searches* safely still hands a
///   traversal to whatever writes the file.
/// - The download is capped, because the length is the host's choice and not ours.
/// - The bytes are checked for a BSP header before anything is kept. A mirror answering 200 with
///   an HTML error page is a real case — the demo archive run met two of those — and a file kept
///   here would be re-read as a map on every later open.
/// - It writes ONLY into this application's own folder. The user's game install is read-only to
///   this program, which is why <see cref="MapLocator"/> searches it and this never touches it.
/// </remarks>
public sealed class MapDownloader : IDisposable
{
    /// <summary>The mirror used when none is configured.</summary>
    /// <remarks>
    /// HTTPS, and that is not decoration: over plain HTTP anyone on the path could substitute a
    /// file of their choosing, and the result is a forty-megabyte input to a binary parser.
    /// </remarks>
    /// <remarks>
    /// A ROOT, as a server's <c>sv_downloadurl</c> is: files are asked for as <c>ROOT/maps/NAME.bsp</c>.
    /// It named the <c>maps/</c> folder itself until the demo's own URL could be asked too (D162).
    /// </remarks>
    public const string DefaultMirror = "https://fastdl.serveme.tf/";

    /// <summary>Largest map this will accept, in bytes.</summary>
    /// <remarks>
    /// The biggest map in a stock TF2 install is about 92 MB, so 256 MB leaves room for a large
    /// community map while still bounding what a hostile or broken mirror can write to the disk.
    /// </remarks>
    public const int DefaultMaximumBytes = 256 * 1024 * 1024;

    private readonly HttpClient _client;
    private readonly string _folder;
    private readonly string _mirror;
    private readonly int _maximumBytes;
    private readonly TimeSpan _stall;
    private readonly IReadOnlyList<ShippedMap> _shipped;

    /// <summary>How long a host has to accept a connection (B894).</summary>
    /// <remarks>
    /// Ours: the load waits for the map, and an old demo's own server is usually long gone, where Windows' connect tries
    /// for about twenty seconds. A reachable host answers in well under one.
    /// </remarks>
    private static readonly TimeSpan ConnectWithin = TimeSpan.FromSeconds(5);

    /// <summary>How long a body may send nothing before it is given up on (B894).</summary>
    private static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(30);

    /// <summary>Builds a downloader that owns its own HTTP client.</summary>
    /// <param name="folder">This application's own maps folder.</param>
    /// <returns>A downloader; disposing it disposes the client it made.</returns>
    /// <remarks>
    /// **Exists so ownership of the <see cref="HttpClient"/> never has to cross a call site.** The
    /// constructor below takes one and disposes it, which is correct and which CA2000 cannot see —
    /// it watches the `new HttpClient()` at the caller and reports it as undisposed, because the
    /// transfer of ownership through a constructor is invisible to it. Callers that have no reason
    /// to care which client is used should call this instead of arguing with the analyzer.
    ///
    /// The constructor stays public for the tests, which supply a client with a stubbed handler.
    ///
    /// **No timeout against the test seam's mirror**, which holds a request for as long as its test needs: the client's
    /// own 100 s default ended a held stage of the loading overlay (B707).
    /// </remarks>
    public static MapDownloader Create(string folder) =>
        Environment.GetEnvironmentVariable(MirrorVariable) is { Length: > 0 } test
            ? new MapDownloader(
                new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, folder, test, shipped: ShippedMaps.At(test + "gone/", test + "shipped/"))
#pragma warning disable CA2000 // `HttpClient(HttpMessageHandler)` owns its handler and disposes it, and this object disposes the client.
            : new MapDownloader(
                new HttpClient(new SocketsHttpHandler { ConnectTimeout = ConnectWithin }),
                folder,
                DefaultMirror,
                stall: StallAfter,
                shipped: ShippedMaps.All);
#pragma warning restore CA2000

    /// <summary>Builds a downloader.</summary>
    /// <param name="client">Client to fetch with; disposed with this object.</param>
    /// <param name="folder">This application's own maps folder.</param>
    /// <param name="mirror">Base URL ending in a slash.</param>
    /// <param name="maximumBytes">Largest file to accept.</param>
    /// <param name="stall">How long a body may send nothing before it is given up on; null waits for ever.</param>
    /// <param name="shipped">The versions this project hosts, asked after every other source; null for none.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public MapDownloader(
        HttpClient client,
        string folder,
        string mirror = DefaultMirror,
        int maximumBytes = DefaultMaximumBytes,
        TimeSpan? stall = null,
        IReadOnlyList<ShippedMap>? shipped = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(mirror);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);

        _client = client;
        _folder = folder;
        _mirror = mirror.EndsWith('/') ? mirror : mirror + "/";
        _maximumBytes = maximumBytes;
        _stall = stall ?? Timeout.InfiniteTimeSpan;
        _shipped = shipped ?? [];
    }

    /// <summary>Downloads a map, unless it is already present.</summary>
    /// <param name="mapName">Map name from a demo header, without extension.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>The path to the map, or null if it could not be fetched.</returns>
    /// <exception cref="ArgumentException"><paramref name="mapName"/> is a path.</exception>
    /// <remarks>
    /// **Null is the ordinary answer, not a failure.** Most maps in a real demo archive are
    /// community maps no mirror carries, and a demo of one still plays — the viewer shows the
    /// players without a world behind them. Anything that would turn "no map" into "no viewer" is
    /// the wrong behaviour for a program whose entire purpose is salvage.
    /// </remarks>
    public async Task<string?> TryDownloadAsync(string mapName, CancellationToken cancellationToken) =>
        await TryDownloadAsync(new MapWanted(mapName), cancellationToken).ConfigureAwait(false);

    /// <summary>Downloads the version of a map a demo was recorded against, unless it is already here.</summary>
    /// <param name="wanted">The map, the checksum the demo recorded, and the demo's own download URL.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>The path to the map, or null if no source had that version.</returns>
    /// <exception cref="ArgumentException">The map name is a path.</exception>
    /// <remarks>
    /// **Each source, then each form, in the engine's order** (D162): the demo's own
    /// <c>sv_downloadurl</c> when it is an HTTP address, then the mirror; at each, <c>.bsp.bz2</c> and
    /// then <c>.bsp</c>. The first file that is a map and, where the demo recorded a checksum, IS that
    /// map, is kept.
    ///
    /// **Kept under its checksum when one is known**, so two versions of a Valve map — one name, many
    /// files over the years — sit side by side and each is found again without a download. With no
    /// checksum the file keeps the plain name it always had.
    /// </remarks>
    public async Task<string?> TryDownloadAsync(MapWanted wanted, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wanted.Name);
        MapLocator.EnsureIsAName(wanted.Name);

        string destination = Path.GetFullPath(Path.Combine(_folder, CacheName(wanted)));

        if (File.Exists(destination) && !IsAnotherVersion(destination, wanted.Checksum))
        {
            // Bandwidth belongs to the user. Re-fetching a 40 MB map for every demo recorded on it
            // is also how a client gets itself blocked by a mirror.
            return destination;
        }

        string refused = Path.ChangeExtension(destination, ".refused");

        // A public source's refusal says nothing of what this project hosts, which is asked every time.
        bool refusedLately = !wanted.OrAnotherVersion && File.GetLastWriteTimeUtc(refused) > DateTime.UtcNow - AskAgainAfter;
        byte[]? another = null;

        foreach (string root in refusedLately ? [] : Roots(wanted))
        {
            foreach ((string suffix, bool compressed) in Forms)
            {
                (byte[]? bytes, bool gone) = await TryFetchAsync(
                        new Uri(root + "maps/" + Uri.EscapeDataString(wanted.Name) + suffix), compressed, cancellationToken)
                    .ConfigureAwait(false);

                if (gone)
                {
                    // The host, not the file: its other form would only wait again.
                    break;
                }

                if (bytes is null || !LooksLikeBsp(bytes))
                {
                    continue;
                }

                if (!IsAnotherVersion(bytes, wanted.Checksum))
                {
                    return await KeepAsync(destination, bytes, cancellationToken).ConfigureAwait(false);
                }

                // The other form is the same file packed the other way, so it is not worth its forty megabytes.
                another ??= bytes;
                break;
            }
        }

        foreach (Uri url in Shipped(wanted))
        {
            (byte[]? bytes, _) = await TryFetchAsync(url, compressed: true, cancellationToken).ConfigureAwait(false);

            if (bytes is not null && LooksLikeBsp(bytes) && !IsAnotherVersion(bytes, wanted.Checksum))
            {
                return await KeepAsync(destination, bytes, cancellationToken).ConfigureAwait(false);
            }
        }

        if (another is null)
        {
            return null;
        }

        if (wanted.OrAnotherVersion)
        {
            string plain = Path.GetFullPath(Path.Combine(_folder, CacheName(wanted with { Checksum = null })));
            return await KeepAsync(plain, another, cancellationToken).ConfigureAwait(false);
        }

        await KeepAsync(refused, [], cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>Where this project hosts the version wanted, if it does (D299).</summary>
    private IEnumerable<Uri> Shipped(MapWanted wanted)
    {
        string hash = Convert.ToHexString([.. wanted.Checksum ?? []]);

        return _shipped
            .Where(map => string.Equals(map.Name, wanted.Name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(map.Hash, hash, StringComparison.OrdinalIgnoreCase))
            .SelectMany(map => map.From);
    }

    /// <summary>How long a version every source answered with another one of is not asked for again (B894).</summary>
    /// <remarks>
    /// Ours. Only the bytes say which version a host has, so each ask is a whole map: without this, every open of an old demo
    /// on a changed Valve map would download today's copy and throw it away. A miss that cost nothing is not remembered.
    /// </remarks>
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromDays(7);

    /// <summary>The two forms a map is asked for in, compressed first, as the engine queues them.</summary>
    private static readonly (string Suffix, bool Compressed)[] Forms = [(".bsp.bz2", true), (".bsp", false)];

    /// <summary>The file name a map is kept under: with its checksum when the demo recorded one.</summary>
    /// <param name="wanted">The map; its name is the caller's to have checked.</param>
    /// <returns>The file name.</returns>
    internal static string CacheName(MapWanted wanted) =>
        wanted.Checksum is { Count: > 0 } checksum
            ? wanted.Name + "." + Convert.ToHexString([.. checksum]) + ".bsp"
            : wanted.Name + ".bsp";

    /// <summary>The download roots to try, the demo's own first.</summary>
    /// <remarks>
    /// **Only an HTTP address**: the engine compares the value with <c>"http://"</c> and
    /// <c>"https://"</c> before using it, which here is the address's scheme. A scheme is
    /// case-insensitive, so an upper-case <c>HTTP://</c> is admitted; whether the engine's own comparison
    /// ignores case is not settled by the decompile. **A trailing slash is added** where the value lacks
    /// one, so the path joins; whether the engine does the same is likewise not read, and a server whose
    /// value lacks the slash would otherwise produce a URL nobody serves.
    /// </remarks>
    private IEnumerable<string> Roots(MapWanted wanted)
    {
        if (wanted.DemoDownloadUrl is { IsAbsoluteUri: true } own &&
            (own.Scheme == Uri.UriSchemeHttp || own.Scheme == Uri.UriSchemeHttps))
        {
            string address = own.AbsoluteUri;
            string root = address.EndsWith('/') ? address : address + "/";

            if (!string.Equals(root, _mirror, StringComparison.OrdinalIgnoreCase))
            {
                yield return root;
            }
        }

        yield return _mirror;
    }

    /// <summary>Whether a map is a different version from the one the demo recorded.</summary>
    /// <remarks>
    /// **Only a definite no refuses it.** No recorded checksum means nothing to compare, and the file
    /// is taken. A file whose header will not parse cannot be the recorded map, so it is refused too.
    /// </remarks>
    private static bool IsAnotherVersion(byte[] bytes, IReadOnlyList<byte>? checksum)
    {
        try
        {
            return BspMapChecksum.Matches(bytes, checksum) == false;
        }
        catch (InvalidDataException)
        {
            // A map whose lump directory will not parse is not the recorded map; the next source may
            // have one that does, so this is a refusal rather than a failure.
            return true;
        }
    }

    /// <summary>Whether a map on disk is a different version from the one the demo recorded, or cannot be read to say.</summary>
    /// <param name="path">The map's file.</param>
    /// <param name="checksum">What the demo recorded, or null when it says nothing.</param>
    /// <returns>True for a definite no; false when it is that map or there is nothing to compare.</returns>
    public static bool IsAnotherVersion(string path, IReadOnlyList<byte>? checksum)
    {
        if (checksum is not { Count: > 0 })
        {
            return false;
        }

        try
        {
            return IsAnotherVersion(File.ReadAllBytes(path), checksum);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Cannot be confirmed as the recorded map, so it is treated as a definite mismatch: worth fetching the right
            // version for, worth falling back to if that fails.
            return true;
        }
    }

    /// <summary>
    /// One request, decompressed when it is the <c>.bz2</c> form: null bytes when it gave no file, and <c>Gone</c> when the
    /// host itself could not be reached or did not answer in time.
    /// </summary>
    /// <remarks>
    /// **The headers first, then the body under the cap** (B894): `GetAsync` alone buffers the whole body before
    /// anything here can count it.
    /// </remarks>
    private async Task<(byte[]? Bytes, bool Gone)> TryFetchAsync(Uri url, bool compressed, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await _client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return (null, false);
            }

            // Checked before reading where the header offers it, and again by counting as the body
            // arrives. A Content-Length is a claim by the same host that sends the body.
            if (response.Content.Headers.ContentLength > _maximumBytes)
            {
                return (null, false);
            }

            byte[] bytes = await ReadCappedAsync(response, cancellationToken).ConfigureAwait(false);

            if (bytes.Length == 0)
            {
                return (null, false);
            }

            return (compressed ? Decompress(bytes) : bytes, false);
        }
        catch (Exception failure) when (
            failure is HttpRequestException or IOException or OperationCanceledException &&
            !cancellationToken.IsCancellationRequested)
        {
            // No network, a source that is down, a timeout. The next form or source is tried, and
            // the caller reports it in the status line if none gives a map.
            return (null, failure is OperationCanceledException or HttpRequestException
            {
                HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError
            });
        }
    }

    /// <summary>A bzip2 body, expanded, or null when it is not bzip2 or expands past the cap.</summary>
    /// <remarks>
    /// **Capped while expanding**, because the server chooses what it sends and a few kilobytes of
    /// bzip2 can expand to gigabytes. The cap is the same one the download is held to.
    /// </remarks>
    private byte[]? Decompress(byte[] compressed)
    {
        try
        {
            using MemoryStream input = new(compressed);
            using BZip2InputStream expanding = new(input);
            using MemoryStream output = new();
            byte[] chunk = new byte[81920];

            while (expanding.Read(chunk, 0, chunk.Length) is > 0 and int read)
            {
                if (output.Length + read > _maximumBytes)
                {
                    return null;
                }

                output.Write(chunk, 0, read);
            }

            return output.ToArray();
        }
        catch (Exception failure) when (failure is SharpZipBaseException or IOException)
        {
            // Not bzip2 — a server that answers the `.bz2` name with the plain file, or with an error
            // page. The plain form is asked next, so this is a miss rather than a failure.
            return null;
        }
    }

    /// <summary>Writes a map into this program's folder and answers where.</summary>
    private async Task<string?> KeepAsync(string destination, byte[] bytes, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(_folder);

            // Written to a temporary name and moved into place, so an interrupted download cannot
            // leave a half-file that later runs will find and treat as the cached map.
            string partial = destination + ".part";
            await File.WriteAllBytesAsync(partial, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(partial, destination, overwrite: true);

            return destination;
        }
        catch (Exception failure) when (
            failure is IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            // A full disk or a locked folder. Not a reason for the viewer to stop working; the
            // caller reports the missing map in the status line.
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    /// <summary>Reads the body, stopping if it exceeds the cap.</summary>
    /// <remarks>
    /// Counted while reading rather than trusted from a header: a host that lies about
    /// Content-Length, or omits it under chunked encoding, is exactly the host this guards against.
    /// </remarks>
    private async Task<byte[]> ReadCappedAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using Stream body = await response.Content
            .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];

        using CancellationTokenSource stalled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        while (true)
        {
            // Restarted by every read, so a slow line is waited for and a silent one is not.
            stalled.CancelAfter(_stall);
            int read = await body.ReadAsync(chunk, stalled.Token).ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > _maximumBytes)
            {
                return [];
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return buffer.ToArray();
    }

    /// <summary>Whether the bytes begin like a Source map.</summary>
    /// <remarks>
    /// The magic and a plausible version, not a full parse. This is a cheap gate against a mirror
    /// answering 200 with an HTML error page or a login redirect; the real validation is
    /// <see cref="BspHeader"/>, which runs when the map is read.
    /// </remarks>
    private static bool LooksLikeBsp(byte[] bytes)
    {
        if (bytes.Length < 8 || !bytes.AsSpan(0, 4).SequenceEqual("VBSP"u8))
        {
            return false;
        }

        int version = BitConverter.ToInt32(bytes, 4);

        // Source BSP versions run from 17 to 21 in practice; TF2 ships 20 and 21.
        return version is >= 17 and <= 21;
    }

    /// <summary>Where downloaded maps are kept.</summary>
    /// <remarks>
    /// Under LocalApplicationData, and never the game's own maps folder. Writing a downloaded file
    /// into a Steam install would put a stranger's bytes where the game loads them from, which is
    /// a different and much worse program than this one.
    /// </remarks>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable(CacheVariable) is { Length: > 0 } test
            ? test
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tf2DemoSalvage",
                "maps");

    /// <summary>TEST SEAM (D210's kind): replaces <see cref="DefaultFolder"/>, so a UI test starts with no map cached.</summary>
    public const string CacheVariable = "TF2VIEW_MAP_CACHE";

    /// <summary>
    /// TEST SEAM (D210's kind): replaces <see cref="DefaultMirror"/> in <see cref="Create"/>, for a local fake; ends in a slash.
    /// This project's own hosts become its <c>gone/</c> and <c>shipped/</c> folders, so a run against it asks nobody else.
    /// </summary>
    public const string MirrorVariable = "TF2VIEW_MAP_MIRROR";

    /// <summary>Describes a failed attempt for the status line.</summary>
    /// <param name="mapName">The map that was wanted.</param>
    /// <returns>A sentence for the user.</returns>
    public string DescribeFailure(string mapName) => string.Create(
        CultureInfo.InvariantCulture,
        $"Map {mapName} was not found here or on {new Uri(_mirror).Host}.");
}
