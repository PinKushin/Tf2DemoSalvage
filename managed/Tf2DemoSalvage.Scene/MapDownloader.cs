using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using ICSharpCode.SharpZipLib.BZip2;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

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
/// - The host a demo names is connected to only at a public address (<see cref="PublicHosts"/>).
/// - The download is capped in size and in time (<see cref="FetchLimits"/>), because both are the host's choice and not ours.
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
    /// The biggest map in a stock TF2 install is 144 MB (<c>pl_embargo</c>, 2026-12-24), so 256 MB leaves room for a large
    /// community map while still bounding what a hostile or broken mirror can write to the disk.
    /// </remarks>
    public const int DefaultMaximumBytes = 256 * 1024 * 1024;

    private readonly HttpClient _client;
    private readonly HttpClient _demoHosts;
    private readonly string _folder;
    private readonly string _mirror;
    private readonly int _maximumBytes;
    private readonly FetchLimits _limits;
    private readonly TimeProvider _clock;
    private readonly IReadOnlyList<ShippedMap> _shipped;
    private readonly FetchMemory _memory;
    private readonly MapHashes _hashes;
    private readonly ILogger? _log;

    /// <summary>Builds a downloader that owns its own HTTP clients.</summary>
    /// <param name="folder">This application's own maps folder.</param>
    /// <param name="hashes">The versions of the files here, shared with whoever searches them; null for a list of its own.</param>
    /// <param name="log">Told why a download gave no map.</param>
    /// <returns>A downloader; disposing it disposes the clients it made.</returns>
    /// <remarks>
    /// **Exists so ownership of an <see cref="HttpClient"/> never has to cross a call site.** The
    /// constructor below takes them and disposes them, which is correct and which CA2000 cannot see.
    /// Callers that have no reason to care which client is used should call this instead of arguing with the analyzer.
    ///
    /// The constructor stays public for the tests, which supply a client with a stubbed handler.
    ///
    /// **Two clients**: a demo's own host is reached through <see cref="PublicHosts"/>, ours as usual, and a connection one
    /// opened is never lent to the other.
    ///
    /// **No limits against the test seam's mirror**, which holds a request for as long as its test needs (B707).
    /// </remarks>
    public static MapDownloader Create(string folder, MapHashes? hashes = null, ILogger? log = null)
    {
        string? test = Environment.GetEnvironmentVariable(MirrorVariable);
        bool testing = !string.IsNullOrEmpty(test);
        string mirror = string.IsNullOrEmpty(test) ? DefaultMirror : test;

#pragma warning disable CA2000 // Each client owns its handler, and the downloader both clients.
        return new MapDownloader(
            new HttpClient(new SocketsHttpHandler
            {
                ConnectTimeout = FetchLimits.Connect,
                MaxAutomaticRedirections = FetchLimits.Redirects,
            }) { Timeout = Timeout.InfiniteTimeSpan },
            folder,
            mirror,
            limits: testing ? FetchLimits.None : FetchLimits.Default,
            shipped: testing ? ShippedMaps.At(mirror + "gone/", mirror + "shipped/") : ShippedMaps.All,
            demoHosts: new HttpClient(PublicHosts.Handler()) { Timeout = Timeout.InfiniteTimeSpan },
            hashes: hashes,
            log: log);
#pragma warning restore CA2000
    }

    /// <summary>Builds a downloader.</summary>
    /// <param name="client">Client to fetch with; disposed with this object.</param>
    /// <param name="folder">This application's own maps folder.</param>
    /// <param name="mirror">Base URL ending in a slash.</param>
    /// <param name="maximumBytes">Largest file to accept.</param>
    /// <param name="limits">How long a download may take; null for <see cref="FetchLimits.Default"/>. A demo's own host always has those.</param>
    /// <param name="shipped">The versions this project hosts, asked after every other source; null for none.</param>
    /// <param name="demoHosts">Client for the host a demo names, disposed with this object; null for <paramref name="client"/>.</param>
    /// <param name="clock">What a body's rate is measured by; null for the machine's.</param>
    /// <param name="hashes">The versions of the files here, shared with whoever searches them; null for a list of its own.</param>
    /// <param name="log">Told why a download gave no map.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public MapDownloader(
        HttpClient client,
        string folder,
        string mirror = DefaultMirror,
        int maximumBytes = DefaultMaximumBytes,
        FetchLimits? limits = null,
        IReadOnlyList<ShippedMap>? shipped = null,
        HttpClient? demoHosts = null,
        TimeProvider? clock = null,
        MapHashes? hashes = null,
        ILogger? log = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(mirror);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);

        _client = client;
        _demoHosts = demoHosts ?? client;
        _folder = folder;
        _mirror = mirror.EndsWith('/') ? mirror : mirror + "/";
        _maximumBytes = maximumBytes;
        _limits = limits ?? FetchLimits.Default;
        _clock = clock ?? TimeProvider.System;
        _shipped = shipped ?? [];
        _memory = new FetchMemory(Path.Combine(folder, "asked"));
        _hashes = hashes ?? new MapHashes(folder);
        _log = log;
        DeleteOldPartials();
    }

    /// <summary>How old a partial file is when no download can still be writing it.</summary>
    private static readonly TimeSpan Abandoned = TimeSpan.FromDays(1);

    /// <summary>Deletes what a viewer that was killed in the middle of a write left behind.</summary>
    private void DeleteOldPartials()
    {
        try
        {
            if (!Directory.Exists(_folder))
            {
                return;
            }

            foreach (string partial in Directory.GetFiles(_folder, "*" + Partial)
                .Where(static file => File.GetLastWriteTimeUtc(file) < DateTime.UtcNow - Abandoned))
            {
                DeletePartial(partial);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // They take room and nothing else, and are tried again next time.
            _log?.LogInformation(failure, "{Message}", $"old partial downloads in {_folder} stay");
        }
    }

    /// <summary>The ending of a file still being written, which no search for a map looks for.</summary>
    private const string Partial = ".part";

    /// <summary>Downloads the version of a map a demo was recorded against, unless it is already here.</summary>
    /// <param name="wanted">The map, the checksum the demo recorded, and the demo's own download URL.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <param name="asking">Told once, when a host is about to be asked; never when none is.</param>
    /// <returns>The path to the map, or null if no source had that version.</returns>
    /// <exception cref="ArgumentException">The map name is empty or a path.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <remarks>
    /// **Each source, then each form, in the engine's order** (D162): the demo's own
    /// <c>sv_downloadurl</c> when it is an HTTP address, then the mirror, at each <c>.bsp.bz2</c> and
    /// then <c>.bsp</c>; then this project's own hosts for a version it ships (D299). The first file that is a map and,
    /// where the demo recorded a checksum, IS that map, is kept.
    ///
    /// **Kept under its checksum when one is known**, so two versions of a Valve map — one name, many
    /// files over the years — sit side by side and each is found again without a download. With no
    /// checksum the file keeps the plain name it always had.
    ///
    /// **Null is the ordinary answer, not a failure.** Most maps in a real demo archive are community maps no mirror carries,
    /// and a demo of one still plays. What each host said is remembered (<see cref="FetchMemory"/>), so a miss is waited for
    /// once.
    ///
    /// **A version already being downloaded is waited for, not asked for again** (D299): a demo left for another keeps its
    /// download, so opening it once more meets it still running. The download is its first caller's, whose token alone ends it;
    /// a later caller's token ends that caller's wait. When it comes back without the version, the later caller asks the hosts
    /// the first did not, its own demo's server.
    /// </remarks>
    public async Task<string?> TryDownloadAsync(MapWanted wanted, CancellationToken cancellationToken, Action? asking = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wanted.Name);
        MapLocator.EnsureIsAName(wanted.Name);

        string destination = Path.GetFullPath(Path.Combine(_folder, CacheName(wanted)));

        string? another = null;

        while (true)
        {
            TaskCompletionSource<string?> mine = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<string?> running = _running.GetOrAdd(destination, mine.Task);

            if (ReferenceEquals(running, mine.Task))
            {
                return await RunAsync(mine, destination, wanted, asking, cancellationToken).ConfigureAwait(false) ?? another;
            }

            asking?.Invoke();
            asking = null;

            string? landed = await running.WaitAsync(cancellationToken).ConfigureAwait(false);

            if (landed == destination)
            {
                return landed;
            }

            if (landed is not null)
            {
                // Another version is a copy to fall back to, so a second one is not worth asking for.
                another = landed;
                wanted = wanted with { OrAnotherVersion = false };
            }
        }
    }

    /// <summary>The downloads under way, by the file each will be kept in; the null of one that failed is for whoever joined it.</summary>
    private readonly ConcurrentDictionary<string, Task<string?>> _running = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Downloads as the one that others join.</summary>
    private async Task<string?> RunAsync(
        TaskCompletionSource<string?> joined, string destination, MapWanted wanted, Action? asking, CancellationToken cancellationToken)
    {
        string? landed = null;

        try
        {
            landed = await DownloadAsync(destination, wanted, asking, cancellationToken).ConfigureAwait(false);
            return landed;
        }
        finally
        {
            // Taken off the list first, so a caller told of a failure starts its own and does not join this one again.
            _running.TryRemove(destination, out _);
            joined.SetResult(landed);
        }
    }

    private async Task<string?> DownloadAsync(string destination, MapWanted wanted, Action? asking, CancellationToken cancellationToken)
    {
        if (File.Exists(destination) && !_hashes.IsAnotherVersion(destination, wanted.Checksum))
        {
            // Bandwidth belongs to the user. Re-fetching a 40 MB map for every demo recorded on it
            // is also how a client gets itself blocked by a mirror.
            return destination;
        }

        byte[]? recorded = null;
        byte[]? another = null;
        List<(Uri Root, Answer Answer)> asked = [];

        foreach (Source source in Sources(wanted).Where(source => !_memory.Skips(source.Root, wanted)))
        {
            if (asked.Count == 0)
            {
                asking?.Invoke();
            }

            (byte[]? map, Answer answer) = await AskAsync(source, wanted, cancellationToken).ConfigureAwait(false);
            asked.Add((source.Root, answer));

            if (answer == Answer.Recorded)
            {
                recorded = map;
                break;
            }

            if (wanted.OrAnotherVersion)
            {
                another ??= map;
            }
        }

        Remember(wanted, asked);

        if (recorded is not null)
        {
            return await KeepAsync(destination, recorded, cancellationToken).ConfigureAwait(false);
        }

        return another is null
            ? null
            : await KeepAsync(
                Path.GetFullPath(Path.Combine(_folder, CacheName(wanted with { Checksum = null }))),
                another,
                cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What a host had to say.</summary>
    private enum Answer
    {
        /// <summary>The version asked for.</summary>
        Recorded,

        /// <summary>The map in another version.</summary>
        Another,

        /// <summary>An answer, and no map.</summary>
        Nothing,

        /// <summary>The body broke off, stopped or crawled: a line's fault as likely as the host's, so nothing is remembered.</summary>
        Broken,

        /// <summary>No connection, no headers in time, or a server error.</summary>
        Silent,

        /// <summary>The name did not resolve or no network was there: the host's fault only when another host was reached.</summary>
        Unreachable,
    }

    /// <summary>One place a map is asked for: the address its files are under, and the forms to ask for in order.</summary>
    private sealed record Source(Uri Root, HttpClient Client, FetchLimits Limits, IReadOnlyList<(Uri Url, bool Compressed)> Forms);

    /// <summary>Notes what each host said.</summary>
    private void Remember(MapWanted wanted, List<(Uri Root, Answer Answer)> asked)
    {
        // With every host unreachable it is this machine that is offline, and tomorrow it may not be.
        bool offline = asked.TrueForAll(static host => host.Answer == Answer.Unreachable);

        foreach ((Uri root, Answer answer) in asked)
        {
            if (answer is Answer.Another or Answer.Nothing)
            {
                _memory.Missed(root, wanted, answer == Answer.Another);
            }
            else if (answer == Answer.Silent || (answer == Answer.Unreachable && !offline))
            {
                _memory.Down(root);
            }
        }
    }

    /// <summary>Everywhere a map is asked for, in order: the demo's own server, the mirror, this project's hosts.</summary>
    /// <remarks>
    /// **Only an HTTP address**: the engine compares the value with <c>"http://"</c> and
    /// <c>"https://"</c> before using it, which here is the address's scheme. A scheme is
    /// case-insensitive, so an upper-case <c>HTTP://</c> is admitted; whether the engine's own comparison
    /// ignores case is not settled by the decompile. **A trailing slash is added** where the value lacks
    /// one, so the path joins; whether the engine does the same is likewise not read, and a server whose
    /// value lacks the slash would otherwise produce a URL nobody serves.
    /// </remarks>
    private IEnumerable<Source> Sources(MapWanted wanted)
    {
        if (wanted.DemoDownloadUrl is { IsAbsoluteUri: true } own &&
            (own.Scheme == Uri.UriSchemeHttp || own.Scheme == Uri.UriSchemeHttps))
        {
            string address = own.AbsoluteUri;
            string root = address.EndsWith('/') ? address : address + "/";

            if (!string.Equals(root, _mirror, StringComparison.OrdinalIgnoreCase))
            {
                yield return Server(root, _demoHosts, FetchLimits.Default);
            }
        }

        yield return Server(_mirror, _client, _limits);

        string hash = Convert.ToHexString([.. wanted.Checksum ?? []]);

        foreach (Uri file in _shipped
            .Where(map => string.Equals(map.Name, wanted.Name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(map.Hash, hash, StringComparison.OrdinalIgnoreCase))
            .SelectMany(static map => map.From))
        {
            yield return new Source(new Uri(file, "."), _client, _limits, [(file, true)]);
        }

        // The compressed form first, as the engine queues them.
        Source Server(string root, HttpClient client, FetchLimits limits)
        {
            string file = root + "maps/" + Uri.EscapeDataString(wanted.Name) + ".bsp";
            return new Source(new Uri(root), client, limits, [(new Uri(file + ".bz2"), true), (new Uri(file), false)]);
        }
    }

    /// <summary>Asks one source for each form until one settles it.</summary>
    private async Task<(byte[]? Map, Answer Answer)> AskAsync(Source source, MapWanted wanted, CancellationToken cancellationToken)
    {
        foreach ((Uri url, bool compressed) in source.Forms)
        {
            (byte[]? bytes, Answer answer) = await TryFetchAsync(source, url, compressed, cancellationToken).ConfigureAwait(false);

            if (answer != Answer.Nothing)
            {
                // The host or the line, not the file: the other form would only wait again, and is larger.
                return (null, answer);
            }

            if (bytes is not null && LooksLikeBsp(bytes))
            {
                // Another version ends it too: the other form is the same file packed the other way, and forty megabytes.
                return (bytes, MapHashes.IsAnotherVersion(bytes, wanted.Checksum) ? Answer.Another : Answer.Recorded);
            }
        }

        return (null, Answer.Nothing);
    }

    /// <summary>The file name a map is kept under: with its checksum when the demo recorded one.</summary>
    /// <param name="wanted">The map; its name is the caller's to have checked.</param>
    /// <returns>The file name.</returns>
    internal static string CacheName(MapWanted wanted) =>
        wanted.Checksum is { Count: > 0 } checksum
            ? wanted.Name + "." + Convert.ToHexString([.. checksum]) + ".bsp"
            : wanted.Name + ".bsp";

    /// <summary>One request, decompressed when it is the <c>.bz2</c> form: the file, or why there is none.</summary>
    /// <remarks>
    /// **The headers first, then the body under the cap** (B894): `GetAsync` alone buffers the whole body before
    /// anything here can count it.
    /// </remarks>
    private async Task<(byte[]? Bytes, Answer Answer)> TryFetchAsync(
        Source source, Uri url, bool compressed, CancellationToken cancellationToken)
    {
        try
        {
            using CancellationTokenSource answering = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            answering.CancelAfter(source.Limits.Headers);

            using HttpResponseMessage response = await source.Client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, answering.Token)
                .ConfigureAwait(false);

            if (response.StatusCode is >= HttpStatusCode.InternalServerError or HttpStatusCode.TooManyRequests)
            {
                return (null, Answer.Silent);
            }

            // Checked before reading where the header offers it, and again by counting as the body
            // arrives. A Content-Length is a claim by the same host that sends the body.
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > _maximumBytes)
            {
                return (null, Answer.Nothing);
            }

            // The headers are in, and their limit is not the body's.
            answering.CancelAfter(Timeout.InfiniteTimeSpan);

            if (await ReadBodyAsync(response, source.Limits, cancellationToken).ConfigureAwait(false) is not { } bytes)
            {
                return (null, Answer.Broken);
            }

            return (compressed ? Decompress(bytes, url) : bytes, Answer.Nothing);
        }
        catch (Exception failure) when (
            failure is HttpRequestException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // No network, a source that is down, a timeout. The next source is tried, and
            // the caller reports it in the status line if none gives a map.
            return (null, failure switch
            {
                HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => Answer.Unreachable,
                HttpRequestException
                {
                    InnerException: SocketException
                    {
                        SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NetworkUnreachable or SocketError.NetworkDown,
                    },
                } => Answer.Unreachable,
                _ => Answer.Silent,
            });
        }
    }

    /// <summary>The body, or null when it broke off, stopped arriving or came too slowly.</summary>
    /// <remarks>
    /// **Told apart from a host that did not answer**, since it did: what became of the body is this machine's line as likely as
    /// its own, and a day without the mirror for a slow evening would cost every map wanted that day.
    /// </remarks>
    private async Task<byte[]?> ReadBodyAsync(HttpResponseMessage response, FetchLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadCappedAsync(response, limits, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (
            failure is HttpRequestException or IOException or TimeoutException or OperationCanceledException &&
            !cancellationToken.IsCancellationRequested)
        {
            _log?.LogInformation(failure, "{Message}", $"{response.RequestMessage?.RequestUri}: the download was given up on");
            return null;
        }
    }

    /// <summary>A bzip2 body, expanded, or null when it is not bzip2 or expands past the cap.</summary>
    /// <remarks>
    /// **Capped while expanding**, because the server chooses what it sends and a few kilobytes of
    /// bzip2 can expand to gigabytes. The cap is the same one the download is held to.
    /// </remarks>
    private byte[]? Decompress(byte[] compressed, Uri url)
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
        catch (Exception failure) when (failure is not (OutOfMemoryException or OperationCanceledException))
        {
            // Not bzip2 — a server that answers the `.bz2` name with the plain file, or with an error
            // page. The plain form is asked next, so this is a miss rather than a failure. **Whatever the library throws**: on
            // a stranger's bytes it has thrown an index out of range as well as its own exception, and a load must not end on it.
            _log?.LogInformation(failure, "{Message}", $"{url}: not a whole bzip2 file");
            return null;
        }
    }

    /// <summary>Writes a map into this program's folder and answers where.</summary>
    private async Task<string?> KeepAsync(string destination, byte[] bytes, CancellationToken cancellationToken)
    {
        // Written to a temporary name and moved into place, so an interrupted download cannot
        // leave a half-file that later runs will find and treat as the cached map. **A name of its own**, since two viewers,
        // or two loads in one, can fetch the same map at once (B894).
        string partial = destination + "." + Guid.NewGuid().ToString("N") + Partial;

        try
        {
            Directory.CreateDirectory(_folder);
            await File.WriteAllBytesAsync(partial, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(partial, destination, overwrite: true);

            return destination;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // A full disk or a locked folder. Not a reason for the viewer to stop working; the
            // caller reports the missing map in the status line. **Unless the other load has just put the same map there**,
            // and holds it open: it is the map all the same.
            return File.Exists(destination) ? destination : null;
        }
        finally
        {
            DeletePartial(partial);
        }
    }

    private static void DeletePartial(string partial)
    {
        try
        {
            // Nothing happens for a file that was moved into place.
            File.Delete(partial);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Held by a virus scanner, say. It is never read as a map: no search looks for this name.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _client.Dispose();
        _demoHosts.Dispose();
    }

    /// <summary>Reads the body, stopping if it exceeds the cap or a limit of time.</summary>
    /// <returns>The bytes, or none when there are more than the cap.</returns>
    /// <exception cref="TimeoutException">The body was too slow.</exception>
    /// <remarks>
    /// Counted while reading rather than trusted from a header: a host that lies about
    /// Content-Length, or omits it under chunked encoding, is exactly the host this guards against.
    /// </remarks>
    private async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, FetchLimits limits, CancellationToken cancellationToken)
    {
        using Stream body = await response.Content
            .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];

        using CancellationTokenSource silent = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        long started = _clock.GetTimestamp();

        while (true)
        {
            silent.CancelAfter(limits.Silence);
            int read = await body.ReadAsync(chunk, silent.Token).ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > _maximumBytes)
            {
                return [];
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);

            TimeSpan taken = _clock.GetElapsedTime(started);

            if (taken > limits.SlowAfter && buffer.Length < taken.TotalSeconds * limits.SlowestBytesPerSecond)
            {
                throw new TimeoutException(string.Create(
                    CultureInfo.InvariantCulture, $"{buffer.Length:N0} bytes in {taken.TotalSeconds:F0} s"));
            }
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
    /// This project's own hosts become its <c>gone/</c> and <c>shipped/</c> folders. A demo that names its own server still
    /// asks that server.
    /// </summary>
    public const string MirrorVariable = "TF2VIEW_MAP_MIRROR";

    /// <summary>Describes a failed attempt for the status line.</summary>
    /// <param name="wanted">The map that was wanted.</param>
    /// <returns>A sentence for the user, naming every host the map is asked for on, now or by an earlier open.</returns>
    public string DescribeFailure(MapWanted wanted) =>
        $"Map {wanted.Name} was not found here or on {string.Join(" or ", Sources(wanted).Select(static source => source.Root.Host).Distinct(StringComparer.OrdinalIgnoreCase))}.";
}
