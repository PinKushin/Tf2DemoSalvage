using System;
using System.IO;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Render;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A recording's files, numbers and sound (finding 122).</summary>
public sealed class MovieRecorderTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void MakeAFolder() => _folder = Directory.CreateTempSubdirectory("movie").FullName;

    [TearDown]
    public void RemoveIt() => Directory.Delete(_folder, recursive: true);

    private MovieRecorder? Start(string name, MovieFiles files, out string? refusal, float rate = 30f) =>
        MovieRecorder.Start(new MovieRequest(name, files), rate, _folder, out refusal);

    /// <remarks>44,100 by the frame count passes a 32-bit number at 48,696 frames: 13 and a half minutes at 60.</remarks>
    [Test]
    public void SoundDue_PastThirteenMinutes_IsStillAFramesWorth()
    {
        using MovieRecorder movie = Start("long", MovieFiles.Tga, out _, 60f).ShouldNotBeNull();
        float[] frame = new float[735 * 2];

        for (int taken = 0; taken < 49000; taken++)
        {
            movie.Sound(frame);
            movie.FrameTaken();
        }

        movie.SoundDue().ShouldBe(735);
    }

    [Test]
    public void Start_InADrivesRoot_IsNotRefusedForItsPath()
    {
        string root = Path.GetPathRoot(_folder)!;

        // Into this test's own folder, by its way from the root, so nothing is left behind.
        using MovieRecorder? movie = MovieRecorder.Start(
            new MovieRequest(Path.GetRelativePath(root, _folder) + "/one", MovieFiles.Tga), 30d, root, out string? refusal);

        refusal.ShouldBeNull();
    }

    [Test]
    public void PicturePath_AsFramesAreTaken_CountsFromZero()
    {
        using MovieRecorder movie = Start("clips/one", MovieFiles.Tga, out string? refusal).ShouldNotBeNull();

        refusal.ShouldBeNull();
        movie.PicturePath.ShouldBe(Path.Combine(_folder, "clips/one0000.tga"));
        movie.FrameTaken();
        movie.PicturePath.ShouldBe(Path.Combine(_folder, "clips/one0001.tga"));
        Directory.Exists(Path.Combine(_folder, "clips")).ShouldBeTrue("a folder in the name is made");
        movie.Sound(new float[8]);
        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).ShouldBeEmpty("no sound was asked for");
    }

    /// <remarks>44,100 by 23.976 is no whole number: each frame's share differs by one, and the sum never drifts.</remarks>
    [TestCase(30f)]
    [TestCase(60f)]
    [TestCase(23.976f)]
    public void Sound_OverTenSecondsOfVideo_IsAsLongAsThePictures(float rate)
    {
        int frames = (int)(rate * 10f);

        using (MovieRecorder movie = Start("one", MovieFiles.Wav, out _, rate).ShouldNotBeNull())
        {
            for (int frame = 0; frame < frames; frame++)
            {
                int due = movie.SoundDue();
                due.ShouldBeInRange((int)(MovieRecorder.SoundRate / rate), (int)(MovieRecorder.SoundRate / rate) + 1);
                movie.Sound(new float[due * 2]);
                movie.FrameTaken();
            }
        }

        RiffWave wave = RiffWave.Read(File.ReadAllBytes(Path.Combine(_folder, "one.WAV"))).ShouldNotBeNull();
        (wave.Data.Length / 4).ShouldBe((int)Math.Round(frames * (double)MovieRecorder.SoundRate / rate));
    }

    [Test]
    public void Sound_PastFullScale_IsHeldThereRatherThanWrapped()
    {
        using (MovieRecorder movie = Start("loud", MovieFiles.Wav, out _).ShouldNotBeNull())
        {
            movie.Sound([2f, -2f, 0.5f, 0f]);
        }

        RiffWave wave = RiffWave.Read(File.ReadAllBytes(Path.Combine(_folder, "loud.WAV"))).ShouldNotBeNull();
        wave.Data.ToArray().ShouldBe([255, 127, 0, 128, 0, 64, 0, 0]);
    }

    /// <remarks>`COM_IsValidPath`'s refusals (FUN_180176d10), and a rooted name, which would leave the folder without one of them.</remarks>
    [TestCase("")]
    [TestCase("..")]
    [TestCase("../out")]
    [TestCase("a/../../out")]
    [TestCase("C:/out")]
    [TestCase("/out")]
    [TestCase(@"\\server\share")]
    [TestCase("a\nb")]
    public void Start_ANameThatLeavesTheFolder_IsRefusedAndWritesNothing(string name)
    {
        Start(name, MovieFiles.Tga | MovieFiles.Wav, out string? refusal).ShouldBeNull();

        refusal.ShouldNotBeNull().ShouldStartWith("StartMovie: invalid path");
        Directory.GetFileSystemEntries(_folder).ShouldBeEmpty();
    }

    /// <remarks>
    /// `COM_IsValidPath` has nothing against a device's name (FUN_180176d10: five strings, none of them these), and Windows' versions differ on
    /// which are left. Either answer is right; a movie written to a device is not.
    /// </remarks>
    [TestCase("CON")]
    [TestCase("nul")]
    [TestCase("AUX")]
    [TestCase("PRN")]
    [TestCase("COM1")]
    [TestCase("LPT9")]
    public void Start_ADevicesName_IsAFileInTheFolderOrRefused(string name)
    {
        using (MovieRecorder? movie = Start(name, MovieFiles.Avi, out string? refusal))
        {
            TestContext.Out.WriteLine(refusal ?? "a file");

            if (movie is null)
            {
                refusal.ShouldNotBeNull().ShouldStartWith("StartMovie: invalid path");
                Directory.GetFileSystemEntries(_folder).ShouldBeEmpty();
                return;
            }

            movie.Picture().ShouldNotBeNull()(1, 1, [1, 2, 3, 4], 4);
        }

        Path.GetFileName(Directory.GetFiles(_folder).ShouldHaveSingleItem()).ShouldBe(name + ".avi");
    }

    /// <remarks>A folder of the file's name is in its way, which only making the file finds out.</remarks>
    [TestCase("one.avi")]
    [TestCase("one.WAV")]
    public void Start_WhenOneFileCannotBeMade_LeavesNoOther(string blocked)
    {
        Directory.CreateDirectory(Path.Combine(_folder, blocked));

        // Windows says a folder may not be opened so, Linux that it is there.
        Exception why = Should.Throw<Exception>(() => Start("one", MovieFiles.Avi | MovieFiles.Tga | MovieFiles.Wav, out _));

        (why is UnauthorizedAccessException or IOException).ShouldBeTrue(why.ToString());
        Directory.GetFiles(_folder).ShouldBeEmpty();
    }

    /// <summary>`avi raw`: the same picture and the same sound, in all three files.</summary>
    [Test]
    public void Picture_OfAviAndRaw_IsInBoth()
    {
        using (MovieRecorder movie = Start("one", MovieFiles.Avi | MovieFiles.Tga | MovieFiles.Wav, out _).ShouldNotBeNull())
        {
            for (byte frame = 0; frame < 2; frame++)
            {
                movie.Picture().ShouldNotBeNull()(1, 1, [frame, 2, 3, 4], 4);
                movie.Sound([0.5f, -0.5f]);
                movie.FrameTaken();
            }
        }

        AviFile avi = AviFile.Read(File.ReadAllBytes(Path.Combine(_folder, "one.avi")));
        avi.Pictures.ShouldBe([[0, 2, 3, 0], [1, 2, 3, 0]]);
        avi.Sound.ShouldBe([16384, -16384, 16384, -16384]);
        File.ReadAllBytes(Path.Combine(_folder, "one0000.tga"))[18..].ShouldBe([0, 2, 3]);
        File.ReadAllBytes(Path.Combine(_folder, "one0001.tga"))[18..].ShouldBe([1, 2, 3]);
        RiffWave.Read(File.ReadAllBytes(Path.Combine(_folder, "one.WAV"))).ShouldNotBeNull().Data.Length.ShouldBe(8);
    }

    /// <remarks>The index in front has 4,096 parts and two are kept for the end: 1,024 of a picture each at one a second, then of two, four and eight.</remarks>
    [Test]
    public void MustEnd_WhenTheAviIsFull_SaysSo()
    {
        using MovieRecorder movie = MovieRecorder.Start(new MovieRequest("long", MovieFiles.Avi), 1d, _folder, out _, static _ => null).ShouldNotBeNull();
        PictureReader picture = movie.Picture().ShouldNotBeNull();
        string? why = null;

        while (why is null && movie.Frames < 20000)
        {
            picture(1, 1, [1, 2, 3, 4], 4);
            movie.Sound([0f, 0f]);
            movie.FrameTaken();
            why = movie.MustEnd();
        }

        why.ShouldBe("the movie is as long as one AVI can be here");
        movie.Frames.ShouldBe((1024 * (1 + 2 + 4 + 8)) - (2 * 8));
    }

    [TestCase("one.WAV", MovieFiles.Wav, true)]
    [TestCase("one0000.tga", MovieFiles.Tga, true)]
    [TestCase("one.WAV", MovieFiles.Tga, false)]
    public void Start_OverAMovieAlreadyThere_IsRefusedOnlyWhenItWouldWriteOverIt(string there, MovieFiles files, bool refused)
    {
        File.WriteAllText(Path.Combine(_folder, there), "kept");

        using MovieRecorder? movie = Start("one", files, out string? refusal);

        (movie is null, refusal is not null).ShouldBe((refused, refused));
        File.ReadAllText(Path.Combine(_folder, there)).ShouldBe("kept");
    }
}
