using System;
using System.IO;
using System.Linq;

using FlaUI.Core.Tools;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>A movie recorded from the menu (D300): the pictures the real device wrote and the sound beside them.</summary>
public sealed class MovieUiTests
{
    private static ViewerApplication Viewer => ViewerSession.App;

    [Test]
    public void MovieItem_ChosenTwice_WritesPicturesOfTheViewportAndASoundFileAsLong()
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
        string folder = string.Empty;

        try
        {
            Retry.WhileFalse(
                () =>
                {
                    folder = Movies().Except(before).FirstOrDefault() ?? string.Empty;
                    return folder.Length > 0 && Pictures(folder).Length > 10;
                },
                TimeSpan.FromSeconds(30),
                throwOnTimeout: true,
                timeoutMessage: "the movie item wrote no pictures.");
        }
        finally
        {
            Viewer.InvokeMenuItem(MainForm.ViewMenuName, MainForm.MovieItemName);
        }

        // The sizes are filled in as the file closes, so a whole header says the movie ended.
        string sound = Path.Combine(folder, "clip.WAV");
        Retry.WhileFalse(
            () => DataLength(sound) > 0,
            TimeSpan.FromSeconds(10),
            throwOnTimeout: true,
            timeoutMessage: "the sound file was never completed.");

        string[] pictures = Pictures(folder);
        DataLength(sound).ShouldBe(pictures.Length * 44100L / 60L * 4L, "a sixtieth of a second a picture");

        byte[] picture = File.ReadAllBytes(pictures[5]);
        int width = BitConverter.ToUInt16(picture, 12);
        int height = BitConverter.ToUInt16(picture, 14);
        picture.Length.ShouldBe(18 + (width * height * 3));
        picture.Skip(18).Distinct().Count().ShouldBeGreaterThan(50, "a drawn view, not an empty buffer");
    }

    private static string[] Movies() =>
        Directory.Exists(ViewerApplication.CaptureFolder) ? Directory.GetDirectories(ViewerApplication.CaptureFolder, "movie-*") : [];

    private static string[] Pictures(string folder) => [.. Directory.GetFiles(folder, "clip*.tga").Order(StringComparer.Ordinal)];

    /// <summary>The data chunk's size as the header says it, or 0 while the viewer still holds the file.</summary>
    private static long DataLength(string path)
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using BinaryReader reader = new(file);
            file.Position = 40;

            return reader.ReadUInt32();
        }
        catch (IOException)
        {
            // The viewer shares the file with nobody until it is whole.
            return 0;
        }
    }
}
