using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which hosts have already been asked for a map version, and what they said (B894).</summary>
/// <param name="folder">Where the notes are kept: one small file for each answer, whose write time is when.</param>
/// <remarks>
/// Ours. **The load waits for the map**, and only the bytes say which version a host has, so without this every open of an old
/// demo on a changed Valve map would download today's copy and throw it away, or wait on a server that is gone. A host not
/// yet asked has no note, so another demo's own server is still asked.
/// </remarks>
internal sealed class FetchMemory(string folder)
{
    /// <summary>How long a host that answered without the version is not asked for that name and version.</summary>
    private static readonly TimeSpan WithoutIt = TimeSpan.FromDays(7);

    /// <summary>How long a host that did not answer is not asked for anything.</summary>
    private static readonly TimeSpan Unanswered = TimeSpan.FromDays(1);

    /// <summary>What a note says when the host had the map in another version, which is worth asking for when there is no copy at all.</summary>
    private const string HadAnother = "another version";

    /// <summary>Whether a host is not worth asking now.</summary>
    /// <param name="root">The address its maps are under.</param>
    /// <param name="wanted">The map.</param>
    /// <returns>True while an earlier answer still stands.</returns>
    public bool Skips(Uri root, MapWanted wanted) =>
        IsFresh(DownNote(root), Unanswered) ||
        (IsFresh(MissNote(root, wanted), WithoutIt) && !(wanted.OrAnotherVersion && SaysAnother(MissNote(root, wanted))));

    /// <summary>Notes that a host answered and does not have this version.</summary>
    /// <param name="root">The address its maps are under.</param>
    /// <param name="wanted">The map.</param>
    /// <param name="another">Whether it had another version.</param>
    public void Missed(Uri root, MapWanted wanted, bool another) =>
        Write(MissNote(root, wanted), (another ? HadAnother : "no such file") + " at " + root.AbsoluteUri);

    /// <summary>Notes that a host did not answer.</summary>
    /// <param name="root">Any address on it.</param>
    public void Down(Uri root) => Write(DownNote(root), "no answer from " + root.Authority);

    private string MissNote(Uri root, MapWanted wanted) =>
        Path.Combine(folder, Path.ChangeExtension(MapDownloader.CacheName(wanted), Key(root.AbsoluteUri) + ".miss"));

    private string DownNote(Uri root) => Path.Combine(folder, Key(root.Authority) + ".down");

    /// <summary>An address as a file name: a stranger wrote it, so it is hashed rather than cleaned.</summary>
    private static string Key(string address) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)).AsSpan(0, 8));

    /// <summary>Whether a note is there and still stands; one that does not is deleted.</summary>
    /// <remarks>**A note from the future does not stand**: a clock that was wrong when it was written would keep it for ever.</remarks>
    private static bool IsFresh(string note, TimeSpan stands)
    {
        if (!File.Exists(note))
        {
            return false;
        }

        TimeSpan age = DateTime.UtcNow - File.GetLastWriteTimeUtc(note);

        if (age >= TimeSpan.Zero && age < stands)
        {
            return true;
        }

        try
        {
            File.Delete(note);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // It is stale whether or not it goes, and is met again next time.
        }

        return false;
    }

    private static bool SaysAnother(string note)
    {
        try
        {
            return File.ReadAllText(note).StartsWith(HadAnother, StringComparison.Ordinal);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Unreadable is unknown, and asking once more is the harmless answer.
            return true;
        }
    }

    private void Write(string note, string text)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(note, text);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // A full disk or a locked folder costs the memory of this answer: the host is asked again next time.
        }
    }
}
