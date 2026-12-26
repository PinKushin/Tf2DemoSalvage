using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Tests.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`startmovie`, `endmovie` and `--movie` through the session's own frames (D300 step 1, finding 122).</summary>
/// <remarks>The device is a stand-in, so what is asserted of a picture is its file's name; its bytes are `TgaWriterTests`'.</remarks>
[NonParallelizable]
public sealed class ViewerSessionMovieTests
{
    private const string Map = "ctf_written_by_a_test";

    /// <summary>What a real frame took, far from any movie's step.</summary>
    private const double WallSeconds = 0.5;

    private string _folder = string.Empty;

    private readonly List<IDisposable> _open = [];

    private RecordingLoggers? _log;

    [SetUp]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "tf2salvage-tests", Path.GetRandomFileName());
        Directory.CreateDirectory(Path.Combine(_folder, "maps"));
        File.WriteAllBytes(Path.Combine(_folder, "maps", Map + ".bsp"), SyntheticBsp.Build(new Dictionary<int, byte[]>()));
    }

    [TearDown]
    public void RemoveFolder()
    {
        // What the session said, beside a failure.
        TestContext.Out.WriteLine(string.Join('\n', _log?.Lines ?? []));
        _open.ForEach(static open => open.Dispose());
        _open.Clear();

        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException held)
        {
            // A disposable temp folder: a file still held open is reported and left, and fails no test.
            TestContext.Out.WriteLine($"left {_folder} behind: {held.Message}");
        }
    }

    private string Movies => Path.Combine(_folder, "movies");

    /// <summary>What the disk says is free.</summary>
    private long? _free = 1_000_000_000_000;

    private sealed record Rig(
        ViewerSession Session, FakeViewerWindow Window, FakePlaybackView Transport, FakeRenderDevice Device, StringWriter Out, StringWriter Error, List<int> Exits)
    {
        public IReadOnlyList<string> Pictures => [.. Device.Captured.Select(static path => Path.GetFileName(path))];
    }

    /// <summary>A session with a one-player demo of 12,345 ticks open.</summary>
    private async Task<Rig> Open(params string[] options)
    {
        string demo = Path.Combine(_folder, "one.dem");
        await File.WriteAllBytesAsync(demo, Core.Tests.SyntheticPlayer.DemoPlayedTo(Map, 12345)).ConfigureAwait(false);

        // Without a size until it is up, as the real one is while its session is built.
        FakeViewerWindow window = new() { Viewport = (0, 0) };
        FakePlaybackView transport = new();
        RecordingLoggers log = new();
        StringWriter output = new();
        StringWriter error = new();
        List<int> exits = [];
#pragma warning disable CA2000 // The session disposes the provider; the teardown disposes the session.
        MapProvider maps = new(
            Path.Combine(_folder, "no-steam-library.vdf"),
            Path.Combine(_folder, "maps"),
            static () => throw new InvalidOperationException("no test here downloads a map"),
            gameFolder: static () => null);
        ViewerSession session = new(
            window,
            transport,
            log,
            [demo, "+cl_screenshot_folder", Movies, "+bind", "F6 \"startmovie clip\"", "+bind", "F7 \"startmovie other\"", "+bind", "F8 \"startmovie clip jpg\"", "+bind", "F9 endmovie", .. options],
            new FpsPanelTests.SolidGdi(),
            new ViewerHost(output, error, exits.Add, static _ => null, static () => new FixedTime(WallSeconds)) { FreeSpace = _ => _free },
            maps,
            new SettingsPresenter(log, new ViewerSettings { FrameRateLimit = 0 }, Path.Combine(_folder, "settings.cfg")));
#pragma warning restore CA2000
        _open.Add(session);
        _open.Add(log);
        _log = log;

        window.Count("Status: Started").ShouldBe(0, "nothing is said to a window still being built");
        window.Viewport = (1280, 720);
        FakeRenderDevice device = new();
        session.OpenDevice((_, _) => device, static (_, _, _) => { }).ShouldBeTrue();
        session.PlanStartup();
        session.WindowShown();
        (await session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        return new Rig(session, window, transport, device, output, error, exits);
    }

    /// <summary>Presses one of the keys <see cref="Open"/> binds to a movie's command.</summary>
    private static void Press(Rig rig, string key)
    {
        rig.Session.KeyPressed(new KeyPress(
            key, false, FocusedWidget.None, binding => string.Equals(binding, key, StringComparison.OrdinalIgnoreCase), false, key, false)).ShouldBeTrue();
        rig.Session.KeyUp(key);
    }

    /// <summary>Draws the opening's frames, which are no part of a movie, and the first that is.</summary>
    private static void RunToTheFirstPicture(Rig rig)
    {
        for (int frame = 0; frame < 10 && rig.Device.Captured.Count == 0; frame++)
        {
            rig.Session.RenderFrame();
        }

        rig.Device.Captured.Count.ShouldBe(1);
    }

    /// <summary>Draws until the session closes its window: a run's opening waits on the read ahead, which no count of frames bounds.</summary>
    private static void RunToTheClose(Rig rig) =>
        System.Threading.SpinWait.SpinUntil(
            () =>
            {
                rig.Session.RenderFrame();
                return rig.Window.Count("Close") > 0;
            },
            TimeSpan.FromSeconds(60)).ShouldBeTrue($"still at tick {rig.Session.PlaybackPosition}, playing {rig.Transport.Playing}");

    private static void Run(Rig rig, int frames)
    {
        for (int frame = 0; frame < frames && rig.Window.Count("Close") == 0; frame++)
        {
            rig.Session.RenderFrame();
        }
    }

    private RiffWave Sound(string name) => RiffWave.Read(File.ReadAllBytes(Path.Combine(Movies, name))).ShouldNotBeNull();

    [Test]
    public async Task RenderFrame_WithStartMovieOnTheLine_TakesANumberedPictureAFrameAndStepsByTheRate()
    {
        Rig rig = await Open("--autoplay", "+host_framerate", "50", "+startmovie", "clip").ConfigureAwait(false);
        RunToTheFirstPicture(rig);
        double first = rig.Session.PlaybackPosition.ShouldNotBeNull();

        Run(rig, 10);

        rig.Pictures.ShouldBe([.. Enumerable.Range(0, 11).Select(static number => $"clip{number:0000}.tga")]);
        rig.Session.Viewport.ShouldBe((1280, 720), "the size the window came up at");
        (rig.Session.PlaybackPosition.ShouldNotBeNull() - first).ShouldBe(
            10d / 50d / PlaybackClock.DefaultIntervalPerTick, 0.01, "a fiftieth of a second a picture, not the half second each took");
    }

    [Test]
    public async Task EndMovie_AfterThirtyFrames_LeavesASecondOfSoundAndNoMorePictures()
    {
        Rig rig = await Open("--autoplay", "+startmovie", "clip").ConfigureAwait(false);
        RunToTheFirstPicture(rig);
        Run(rig, 29);
        Press(rig, "F9");
        Run(rig, 5);

        rig.Pictures.Count.ShouldBe(30, "the default rate is 30");
        RiffWave wave = Sound("clip.WAV");
        (wave.SampleRate, wave.Channels, wave.BitsPerSample, wave.Data.Length).ShouldBe((44100, 2, 16, 44100 * 4));
        rig.Window.Status.ShouldBe($"Stopped recording movie: 30 frames, 1 seconds, in {Movies}");
    }

    [Test]
    public async Task ToggleMovie_TwiceWithNoHostFramerate_RecordsSixtyASecondInAFolderOfItsOwn()
    {
        Rig rig = await Open("--autoplay").ConfigureAwait(false);
        Run(rig, 10);

        rig.Session.ToggleMovie();
        Run(rig, 60);
        rig.Session.ToggleMovie();
        Run(rig, 5);

        rig.Pictures.Count.ShouldBe(60);
        string folder = Directory.GetDirectories(Movies).ShouldHaveSingleItem();
        Path.GetFileName(folder).ShouldStartWith("movie-");
        Path.GetFileName(Directory.GetFiles(folder).ShouldHaveSingleItem()).ShouldBe("clip.avi", "one file an editor opens as it is");
        AviFile movie = AviFile.Read(await File.ReadAllBytesAsync(Path.Combine(folder, "clip.avi")).ConfigureAwait(false));
        (movie.Pictures.Count, movie.Sound.Count, movie.Rate).ShouldBe((60, 44100 * 2, (60, 1)));
        movie.Pictures.Select(static picture => picture[0]).ShouldBe(Enumerable.Range(1, 60).Select(static number => (byte)number), "in order, each once");
    }

    /// <remarks>1280 by 720 at 60 a second is 166 MB a second, 176,400 bytes of it sound: 9.96 GB a minute, by arithmetic.</remarks>
    [Test]
    public async Task ToggleMovie_Beginning_SaysWhatAMinuteTakesAndWhatTheDiskHas()
    {
        Rig rig = await Open("--autoplay").ConfigureAwait(false);
        Run(rig, 10);

        rig.Session.ToggleMovie();

        string root = Path.GetPathRoot(_folder)!;
        rig.Window.Status.ShouldNotBeNull().ShouldEndWith($"It takes about 10 GB a minute; {root} has 1000 GB free, room for 100.3 minutes.");
        _log.ShouldNotBeNull().Count("It takes about 10 GB a minute").ShouldBe(1);
    }

    /// <remarks>30 pictures a second here, so the look after the first second is after the 30th; the file is whole and says so.</remarks>
    [Test]
    public async Task RenderFrame_AsTheDiskNearsFull_EndsTheMovieWithAWholeFile()
    {
        Rig rig = await Open("--autoplay", "+startmovie", "clip avi").ConfigureAwait(false);
        RunToTheFirstPicture(rig);
        Run(rig, 5);
        _free = MovieDisk.Spare;
        Run(rig, 60);

        rig.Window.Status.ShouldNotBeNull().ShouldStartWith("The movie ended early, whole as far as it goes: the disk is nearly full.");
        rig.Transport.Playing.ShouldBeTrue();
        AviFile.Read(await File.ReadAllBytesAsync(Path.Combine(Movies, "clip.avi")).ConfigureAwait(false)).Pictures.Count.ShouldBe(rig.Device.Captured.Count);
        rig.Device.Captured.Count.ShouldBeInRange(29, 31);
    }

    /// <summary>`--movie` knows its length, so it says the clip's own size, and an early end is no success.</summary>
    [Test]
    public async Task RenderFrame_OnAMovieRunTheDiskCannotHold_SaysSoAndExitsOne()
    {
        _free = MovieDisk.Spare + 1_000_000;
        Rig rig = await Open("--movie", "clip", "10", "410").ConfigureAwait(false);

        RunToTheClose(rig);

        _log.ShouldNotBeNull().Lines.ShouldContain(static line => line.Contains("It takes about 499 MB", StringComparison.Ordinal) && line.Contains("so it will end early", StringComparison.Ordinal));
        rig.Exits.ShouldBe([1]);
        rig.Error.ToString().ShouldContain("the disk is nearly full");
    }

    [Test]
    public async Task Command_StartTwiceAndEndTwice_SaysWhatTf2Says()
    {
        Rig rig = await Open().ConfigureAwait(false);

        Press(rig, "F9");
        rig.Window.Status.ShouldBe("No movie started.");

        Press(rig, "F6");
        rig.Window.Status.ShouldNotBeNull().ShouldStartWith("Started recording movie, frames will record after console is cleared...");
        Press(rig, "F7");
        rig.Window.Status.ShouldBe("Already recording movie!");

        Press(rig, "F9");
        rig.Window.Status.ShouldNotBeNull().ShouldStartWith("Stopped recording movie");
    }

    [Test]
    public async Task Command_StartMovieAsJpeg_IsRefusedAndTakesNothing()
    {
        Rig rig = await Open("--autoplay").ConfigureAwait(false);

        Press(rig, "F8");
        Run(rig, 3);

        rig.Window.Status.ShouldBe("jpg is not written by this viewer; use tga");
        rig.Device.Captured.ShouldBeEmpty();
    }

    [Test]
    public async Task RenderFrame_WhenAPictureCannotBeWritten_EndsTheMovieAndPlaysOn()
    {
        Rig rig = await Open("--autoplay", "+startmovie", "clip").ConfigureAwait(false);
        RunToTheFirstPicture(rig);
        Run(rig, 2);
        rig.Device.CaptureFailure = "the disk is full";
        Run(rig, 5);

        // The third picture's failure is told as the fourth is asked for, which is the fourth's frame.
        rig.Pictures.Count.ShouldBe(4);
        rig.Transport.Playing.ShouldBeTrue();
        rig.Window.Status.ShouldNotBeNull().ShouldStartWith("The movie could not be written: the disk is full");
        Sound("clip.WAV").Data.Length.ShouldBe(3 * 1470 * 4, "what it had is a whole file");
    }

    [Test]
    public async Task RenderFrame_OnAMovieRunWhoseLastPictureFails_ExitsOne()
    {
        Rig rig = await Open("--movie", "clip", "10", "12").ConfigureAwait(false);
        RunToTheFirstPicture(rig);
        rig.Device.CaptureFailure = "the disk is full";

        Run(rig, 50);

        rig.Exits.ShouldBe([1]);
        rig.Error.ToString().ShouldContain("the disk is full");
    }

    [TestCase("20000", "20100", 0, "before tick 20000")]
    [TestCase("12300", "20000", 1, "before tick 20000")]
    public async Task RenderFrame_OnAMovieRunPastTheDemosEnd_ExitsOneAndSaysWhere(string from, string to, int movies, string says)
    {
        Rig rig = await Open("--movie", "clip", from, to, "+host_framerate", "10").ConfigureAwait(false);

        RunToTheClose(rig);

        rig.Exits.ShouldBe([1]);
        rig.Error.ToString().ShouldContain(says);
        (Directory.Exists(Movies) ? Directory.GetFiles(Movies).Length : 0).ShouldBe(movies, "what was recorded is kept");
    }

    [Test]
    public async Task CaptureViewport_WhileAMovieRecords_SaysSoAndTakesNothing()
    {
        Rig rig = await Open("--autoplay", "+startmovie", "clip").ConfigureAwait(false);
        RunToTheFirstPicture(rig);

        rig.Session.CaptureViewport(Path.Combine(_folder, "shot.png"));
        rig.Window.Status.ShouldNotBeNull().ShouldStartWith("No screenshot while a movie records");
        Run(rig, 2);

        rig.Pictures.ShouldBe(["clip0000.tga", "clip0001.tga", "clip0002.tga"]);
    }

    [Test]
    public async Task Viewport_WhenTheWindowChangesDuringAMovie_StaysTheMoviesUntilItEnds()
    {
        Rig rig = await Open("--autoplay", "+startmovie", "clip").ConfigureAwait(false);
        RunToTheFirstPicture(rig);

        rig.Window.Viewport = (900, 500);
        rig.Session.ViewportResized();
        rig.Session.Viewport.ShouldBe((1280, 720));

        Press(rig, "F9");
        rig.Session.Viewport.ShouldBe((900, 500));
    }

    /// <remarks>A config from elsewhere, read at startup, would record unasked; one on a key, or the command line, is asked for.</remarks>
    [Test]
    public void Load_AConfigThatStartsAMovie_DoesNot()
    {
        ConfigConsole console = new();
        List<string> ran = [];
        console.MovieCommanded = words => ran.Add(string.Join(' ', words));

        console.Load("startmovie unasked\nbind F6 \"startmovie asked\"\n");
        ran.ShouldBeEmpty();

        console.KeyDown("F6").ShouldBeTrue();
        console.Stuff("startmovie line");
        ran.ShouldBe(["startmovie asked", "startmovie line"]);
    }

    [Test]
    public async Task RenderFrame_WithHostFramerateAndNoMovie_StepsByItWhilePlaying()
    {
        Rig rig = await Open("--autoplay", "+host_framerate", "0.03").ConfigureAwait(false);

        // Past the opening, which starts playback again from its tick.
        Run(rig, 10);
        double first = rig.Session.PlaybackPosition.ShouldNotBeNull();

        Run(rig, 5);

        (rig.Session.PlaybackPosition.ShouldNotBeNull() - first).ShouldBe(5d * 0.03 / PlaybackClock.DefaultIntervalPerTick, 0.01);
    }

    [TestCase("avi")]
    [TestCase("raw")]
    [TestCase(null)]
    public async Task RenderFrame_OnAMovieRun_RecordsFromTheFirstTickToTheLastAndCloses(string? type)
    {
        Rig rig = await Open(["--movie", "clip", "1000", "1100", .. type is null ? (string[])[] : [type], "+host_framerate", "60"]).ConfigureAwait(false);
        System.Threading.SpinWait.SpinUntil(
            () =>
            {
                rig.Session.RenderFrame();
                return rig.Device.Captured.Count > 0;
            },
            TimeSpan.FromSeconds(60)).ShouldBeTrue();

        // The lead is 266 ticks, stepped as the clip is at 1.11 a frame: the 240th is the first at or past 1000.
        rig.Session.PlaybackPosition.ShouldNotBeNull().ShouldBe(1000.67, 0.01);

        RunToTheClose(rig);

        rig.Window.Count("Close posted").ShouldBe(1);
        rig.Exits.ShouldBeEmpty();
        rig.Session.PlaybackPosition.ShouldNotBeNull().ShouldBe(1100.67, 0.01, "the first past the clip, drawn before the window closes and not recorded");
        rig.Pictures.Count.ShouldBe(90, "a hundred ticks at 1.11 a picture");
        rig.Pictures[0].ShouldBe(type == "raw" ? "clip0000.tga" : "picture");
        Directory.GetFiles(Movies).Select(Path.GetFileName).ShouldBe([type == "raw" ? "clip.WAV" : "clip.avi"], "the stand-in device writes no TGA");
        rig.Out.ToString().ShouldContain($"Stopped recording movie: {rig.Pictures.Count} frames");
    }

    [Test]
    public async Task RenderFrame_OnAMovieRunWhoseFileIsThere_ExitsOneAndSaysWhy()
    {
        Directory.CreateDirectory(Movies);
        await File.WriteAllTextAsync(Path.Combine(Movies, "clip.avi"), "kept").ConfigureAwait(false);
        Rig rig = await Open("--movie", "clip", "10", "50").ConfigureAwait(false);

        RunToTheClose(rig);

        rig.Exits.ShouldBe([1]);
        rig.Error.ToString().ShouldContain("already exists");
        rig.Window.Count("Close").ShouldBe(1);
        (await File.ReadAllTextAsync(Path.Combine(Movies, "clip.avi")).ConfigureAwait(false)).ShouldBe("kept");
    }

    /// <remarks>The control is the first look: the same session and settings, before the movie, sleeps.</remarks>
    [Test]
    public async Task Idle_WhileAMovieRecordsBehindAnotherWindow_NeverSleeps()
    {
        Rig rig = await Open("--autoplay", "+engine_no_focus_sleep", "50").ConfigureAwait(false);
        rig.Window.IsActiveApp = false;
        FakeIdleHost before = new();
        before.Queue.Enqueue(0x0200);
        rig.Session.Idle(before);
        before.Sleeps.ShouldBe([50]);

        Press(rig, "F6");
        FakeIdleHost during = new();
        during.Queue.Enqueue(0x0200);
        rig.Session.Idle(during);

        during.Sleeps.ShouldBeEmpty();
    }

    [Test]
    public async Task Viewport_WithASizeOnTheLine_IsThatWhateverTheWindows()
    {
        Rig rig = await Open("-w", "3840", "-h", "2160").ConfigureAwait(false);

        rig.Session.Viewport.ShouldBe((3840, 2160));
        rig.Window.Viewport.ShouldBe((1280, 720), "the control: the window is no such size");
    }

    [TestCase("clip 10 10")]
    [TestCase("clip 50 10")]
    [TestCase("clip x 10")]
    [TestCase("clip -5 10")]
    [TestCase("clip 10")]
    [TestCase("clip")]
    [TestCase("")]
    public void Read_AMovieWithoutALaterLastTick_IsRefusedWithAWarning(string words)
    {
        using RecordingLoggers log = new();

        LaunchOptions read = LaunchOptionsReader.Read(
            ["--movie", .. (words ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)], new ViewerSettings(), log.CreateLogger("test"));

        read.Movie.ShouldBeNull();
        read.MovieRefusal.ShouldNotBeNull();
        read.Paths.ShouldBeEmpty();
        log.Count("--movie wants").ShouldBe(1);
    }

    /// <remarks>
    /// Five pictures a second: each is a fifth of a second of the demo, 13.33 ticks. A frame that runs long is held to a tenth,
    /// and this is not one.
    /// </remarks>
    [Test]
    public async Task RenderFrame_WithAStepLongerThanALongFramesCap_StepsByAllOfIt()
    {
        Rig rig = await Open("--autoplay", "+host_framerate", "5", "+startmovie", "clip").ConfigureAwait(false);
        RunToTheFirstPicture(rig);
        double first = rig.Session.PlaybackPosition.ShouldNotBeNull();

        Run(rig, 10);

        (rig.Session.PlaybackPosition.ShouldNotBeNull() - first).ShouldBe(2d / PlaybackClock.DefaultIntervalPerTick, 0.01);
    }

    [Test]
    public async Task RenderFrame_OnAMovieRunFromUnderAFramePastTheEnd_RecordsNothing()
    {
        Rig rig = await Open("--movie", "clip", "12350", "12360", "+host_framerate", "5").ConfigureAwait(false);

        RunToTheClose(rig);

        rig.Exits.ShouldBe([1]);
        rig.Device.Captured.ShouldBeEmpty();
    }

    [Test]
    public void WindowShown_AfterAMovieLineThatNamesNoClip_ExitsOneAndCloses()
    {
        string demo = Path.Combine(_folder, "one.dem");
        File.WriteAllBytes(demo, Core.Tests.SyntheticPlayer.DemoPlayedTo(Map, 100));
        List<int> exits = [];
        using StringWriter output = new();
        using StringWriter error = new();
        using RecordingLoggers log = new();
        FakeViewerWindow window = new();
#pragma warning disable CA2000 // The session disposes the provider.
        using ViewerSession session = new(
            window,
            new FakePlaybackView(),
            log,
            [demo, "--movie", "clip", "50", "10", "+startmovie", "other", "+cl_screenshot_folder", Movies],
            new FpsPanelTests.SolidGdi(),
            new ViewerHost(output, error, exits.Add, static _ => null, static () => new FixedTime(WallSeconds)),
            new MapProvider(
                Path.Combine(_folder, "no-steam-library.vdf"),
                Path.Combine(_folder, "maps"),
                static () => throw new InvalidOperationException("no test here downloads a map"),
                gameFolder: static () => null),
            new SettingsPresenter(log, new ViewerSettings(), Path.Combine(_folder, "settings.cfg")));
#pragma warning restore CA2000

        session.PlanStartup();
        session.WindowShown();

        exits.ShouldBe([1]);
        error.ToString().ShouldContain("--movie wants");
        window.Count("Close").ShouldBe(1);
        session.Loading.IsCompletedSuccessfully.ShouldBeTrue("the demo beside it was not opened");
        Directory.Exists(Movies).ShouldBeFalse("nor the other movie begun");
    }

    [TestCase("1000", 734)]
    [TestCase("100", 0)]
    public void Read_AMovie_OpensAheadOfItsFirstTick(string from, int opens)
    {
        using RecordingLoggers log = new();

        LaunchOptions read = LaunchOptionsReader.Read(["--movie", "clip", from, "2000"], new ViewerSettings(), log.CreateLogger("test"));

        read.Movie.ShouldBe(new LaunchMovie("clip", int.Parse(from, System.Globalization.CultureInfo.InvariantCulture), 2000));
        read.ShotTick.ShouldBe(opens);
    }

    [Test]
    public void Read_AMovieWithTypes_TakesThemAndLeavesTheRest()
    {
        using RecordingLoggers log = new();

        LaunchOptions read = LaunchOptionsReader.Read(
            ["--movie", "clip", "10", "20", "tga", "wav", "one.dem"], new ViewerSettings(), log.CreateLogger("test"));

        read.Movie.ShouldNotBeNull().Types.ShouldBe(["tga", "wav"]);
        read.Paths.ShouldBe(["one.dem"]);
    }

    [Test]
    public void Read_AMovieBesideAShotAMeasurementAndATick_RunsAloneAndSaysSo()
    {
        using RecordingLoggers log = new();

        LaunchOptions read = LaunchOptionsReader.Read(
            ["--movie", "clip", "1000", "2000", "--shot", "a.png", "--measure", "5", "--tick", "50"], new ViewerSettings(), log.CreateLogger("test"));

        (read.ShotPath, read.MeasureSeconds, read.ShotTick).ShouldBe((null, null, 734));
        log.Count("--movie runs alone").ShouldBe(1);
    }
}
