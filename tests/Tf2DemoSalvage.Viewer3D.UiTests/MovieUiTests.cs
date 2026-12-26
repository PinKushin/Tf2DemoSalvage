using System;
using System.IO;
using System.Linq;

using FlaUI.Core.Tools;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>A movie recorded from the menu (D300): one AVI of the pictures the real device drew and their sound.</summary>
public sealed class MovieUiTests
{
    /// <summary>More than the front of the file, which has the counts, and is some 130 KB.</summary>
    private const int FrontBytes = 1 << 18;

    private static ViewerApplication Viewer => ViewerSession.App;

    [Test]
    public void MovieItem_ChosenTwice_WritesOneAviOfTheViewportWithSoundAsLong()
    {
        ViewerSession.RequireTheGame();
        string[] before = Movies();

        try
        {
            Record(before);
        }
        finally
        {
            foreach (string left in Movies().Except(before))
            {
                Directory.Delete(left, recursive: true);
            }
        }
    }

    private static void Record(string[] before)
    {
        Viewer.InvokeMenuItem(MainForm.ViewMenuName, MainForm.MovieItemName);
        string movie = string.Empty;

        try
        {
            // The counts in front are brought up to date after each second of it.
            Retry.WhileFalse(
                () =>
                {
                    movie = Path.Combine(Movies().Except(before).FirstOrDefault() ?? string.Empty, "clip.avi");
                    return File.Exists(movie) && Number(Front(movie, FileShare.ReadWrite), "dmlh", 8) >= 60;
                },
                TimeSpan.FromSeconds(30),
                throwOnTimeout: true,
                timeoutMessage: "the movie item recorded no second of a movie.");
        }
        finally
        {
            Viewer.InvokeMenuItem(MainForm.ViewMenuName, MainForm.MovieItemName);
        }

        // Shared with no writer: it opens when the viewer has closed it.
        Retry.WhileFalse(
            () => Front(movie, FileShare.Read).Length > 0,
            TimeSpan.FromSeconds(10),
            throwOnTimeout: true,
            timeoutMessage: "the movie was never completed.");
        byte[] front = Front(movie, FileShare.Read);

        Directory.GetFiles(Path.GetDirectoryName(movie)!).ShouldBe([movie], "one file");
        int pictures = Number(front, "dmlh", 8);
        pictures.ShouldBeGreaterThanOrEqualTo(60);
        Number(front, "auds", 32).ShouldBe(pictures * 44100 / 60, "a sixtieth of a second a picture");

        int width = Number(front, "avih", 8 + 32), height = Number(front, "avih", 8 + 36);
        int bytes = Number(front, "00db", 4, from: "movi");
        bytes.ShouldBe(((width * 3) + 3) / 4 * 4 * height);

        byte[] picture = new byte[bytes];
        using FileStream file = File.OpenRead(movie);
        file.Position = At(front, "00db", "movi") + 8;
        file.ReadExactly(picture);
        picture.Distinct().Count().ShouldBeGreaterThan(50, "a drawn view, not an empty buffer");
    }

    private static string[] Movies() =>
        Directory.Exists(ViewerApplication.CaptureFolder) ? Directory.GetDirectories(ViewerApplication.CaptureFolder, "movie-*") : [];

    /// <summary>The file's first bytes, or none while it cannot be opened so or is shorter.</summary>
    private static byte[] Front(string path, FileShare share)
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, share);
            byte[] front = new byte[FrontBytes];

            return file.ReadAtLeast(front, FrontBytes, throwOnEndOfStream: false) == FrontBytes ? front : [];
        }
        catch (IOException)
        {
            // The viewer has it open for writing.
            return [];
        }
    }

    /// <summary>The number so many bytes past a chunk's name, or 0 when there is no front yet.</summary>
    private static int Number(byte[] front, string name, int past, string from = "RIFF") =>
        front.Length == 0 ? 0 : BitConverter.ToInt32(front, At(front, name, from) + past);

    private static int At(byte[] front, string name, string from)
    {
        int start = front.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(from));
        int at = front.AsSpan(start).IndexOf(System.Text.Encoding.ASCII.GetBytes(name));
        at.ShouldBeGreaterThanOrEqualTo(0, $"{name} in the front");

        return start + at;
    }
}
