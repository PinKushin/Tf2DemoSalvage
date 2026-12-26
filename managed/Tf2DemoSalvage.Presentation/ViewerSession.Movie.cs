using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <content>`startmovie` and `endmovie`, and `--movie`'s clip (D300 step 1; what TF2's writes: finding 122).</content>
public sealed partial class ViewerSession
{
    /// <summary>
    /// How long before `--movie`'s first tick playback begins, in ticks: about four seconds, so a rocket's sound or a voice
    /// line already going is in the file from its first frame. A seek alone starts only what loops.
    /// </summary>
    internal const int MovieLeadTicks = 266;

    /// <summary>What the menu's movie has when `host_framerate` says nothing: twice TF2's 30, which is what a clip for an editor wants.</summary>
    private const float MenuFrameRate = 60f;

    /// <summary>How long every frame is: real time, `host_framerate`'s step, or the movie's.</summary>
    private readonly FrameTime _time = new();

    /// <summary>The movie being recorded, or null.</summary>
    private MovieRecorder? _movie;

    /// <summary>The size a movie's pictures are, held from its first; null while none records.</summary>
    private (int Width, int Height)? _movieView;

    /// <summary>Whether `--movie`'s clip has begun: it is asked for once.</summary>
    private bool _launchMovieBegun;

    /// <summary>Whether `--movie`'s run is over and only the window's close is awaited.</summary>
    private bool _launchMovieDone;

    /// <summary>Why a picture could not be written, set by whichever thread draws; null while all is well.</summary>
    private volatile string? _movieFailure;

    /// <summary>The last thing said of a movie.</summary>
    private string _movieSaid = string.Empty;

    /// <summary>The frame's length from here on: a movie's, `--movie`'s own while it leads in, or `host_framerate`'s.</summary>
    /// <remarks>`host_framerate` counts only with cheats on or a demo playing back (`0x1801a1a03`), and here nothing else steps.</remarks>
    private void BeginFrameTime()
    {
        double? step = _presenter.HasDemo ? FrameTime.StepOf(HostFramerate()) : null;
        _time.BeginFrame(_movie?.FrameSeconds ?? (MovieLeads ? LeadSeconds : step));
    }

    private float HostFramerate() => ConVarNumber.GetFloat(ClientConVar(EngineConVars.HostFramerateName) ?? "0");

    /// <summary>Runs `startmovie` or `endmovie`.</summary>
    /// <param name="command">The command's words, its name first.</param>
    private void OnMovieCommand(IReadOnlyList<string> command)
    {
        if (command[0].Equals(ConfigConsole.EndMovieCommand, StringComparison.OrdinalIgnoreCase))
        {
            if (_movie is null)
            {
                SayMovie("No movie started.");
                return;
            }

            EndMovie();
            return;
        }

        List<string> words = [.. command];
        words.RemoveAt(0);
        _ = StartMovie(words);
    }

    /// <summary>The menu's item: ends the movie being recorded, or begins one in a folder of its own, named by the time.</summary>
    public void ToggleMovie()
    {
        if (_movie is not null)
        {
            EndMovie();
        }
        else
        {
            _ = StartMovie([string.Create(CultureInfo.InvariantCulture, $"movie-{DateTime.Now:yyyyMMdd-HHmmss}/clip"), MovieRequest.AviWord], MenuFrameRate);
        }
    }

    /// <summary>Begins a movie; its first picture is the next frame a demo draws.</summary>
    /// <param name="words">What `startmovie` takes after its name.</param>
    /// <param name="otherwise">The frames a second when `host_framerate` is 0; 0 for TF2's.</param>
    /// <param name="ticks">How many ticks the clip is, or null when only its end will say.</param>
    private bool StartMovie(List<string> words, float otherwise = 0f, int? ticks = null)
    {
        if (_movie is not null)
        {
            SayMovie("Already recording movie!");
            return false;
        }

        _movieFailure = null;

        if (MovieRequest.Parse(words, out string? refusal) is { } request)
        {
            // ponytail: no JPEG writer here; TGA is what editors read without loss. Add one if a clip's size ever matters.
            if (request.Files.HasFlag(MovieFiles.Jpeg))
            {
                refusal = "jpg is not written by this viewer; use tga";
            }
            else
            {
                float asked = HostFramerate();

                try
                {
                    _movie = MovieRecorder.Start(request, MovieRequest.FrameRate(asked > 0f ? asked : otherwise), CaptureFolder, out refusal, _host.FreeSpace);
                }
                catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
                {
                    refusal = $"StartMovie: {failed.Message}";
                }
            }
        }

        if (_movie is null)
        {
            SayMovie(refusal ?? "StartMovie: nothing was recorded");
            return false;
        }

        // A second of the demo in its own ticks, by the clock that plays it.
        double? seconds = ticks is { } many && _playback.PositionAfter(1d) - _playback.PositionAfter(0d) is > 0d and { } aSecond ? many / aSecond : null;
        SayMovie(
            $"Started recording movie, frames will record after console is cleared... ({Path.Combine(CaptureFolder, words[0])}) {_movie.Cost(Viewport, seconds)}");

        return true;
    }

    /// <summary>Ends the movie being recorded, if one is: its files are completed and what plays goes back to the speakers.</summary>
    /// <param name="early">Why it ends before anyone asked, or null.</param>
    private void EndMovie(string? early = null)
    {
        if (_movie is not { } movie)
        {
            return;
        }

        // The last picture may still be the render thread's.
        _device?.FinishCapture();
        _movie = null;
        _movieView = null;

        if (!_deviceReleased)
        {
            ViewportResized();
        }

        _presenter.EndMovieSound();

        try
        {
            movie.Dispose();
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            MovieFailed(failed.Message);
        }

        string kept = string.Create(
            CultureInfo.InvariantCulture,
            $"Stopped recording movie: {movie.Frames} frames, {movie.Frames * movie.FrameSeconds:0.##} seconds, in {Path.GetDirectoryName(movie.PicturePath)}");

        if (_movieFailure is { } why)
        {
            kept = $"The movie could not be written: {why} {kept}";
        }
        else if (early is not null)
        {
            kept = $"The movie ended early, whole as far as it goes: {early}. {kept}";
        }

        SayMovie(kept);
    }

    /// <summary>Whether this frame could be a movie's: a demo's, once it stands where the command line opens it, and not a
    /// seek's on its way, which TF2 reads inside one frame.</summary>
    private bool MovieCouldTakeFrame => _presenter.HasDemo && _opening.Applied && !_openingLanding && !_presenter.Skipping;

    /// <summary>Whether this frame is one of the movie's.</summary>
    private bool MovieTakesFrame => _movie is not null && MovieCouldTakeFrame;

    /// <summary>
    /// Whether this frame is one of `--movie`'s before its first tick: stepped and mixed as the movie is, so the clip begins
    /// at the same moment every run with whatever is sounding there, and written nowhere.
    /// </summary>
    private bool MovieLeads => _launch.Movie is not null && !_launchMovieBegun && MovieCouldTakeFrame;

    /// <summary>A frame of the lead: the movie's own length.</summary>
    private double LeadSeconds => 1d / MovieRequest.FrameRate(HostFramerate());

    /// <summary>Opens a movie's sound before the first frame of it starts any.</summary>
    private void BeginMovieSound()
    {
        if (MovieTakesFrame || MovieLeads)
        {
            _presenter.BeginMovieSound();
        }
    }

    /// <summary>Asks the device for this frame's picture, which it takes as the frame is shown.</summary>
    private void TakeMoviePicture()
    {
        if (!MovieTakesFrame || _movie is not { } movie)
        {
            return;
        }

        if (movie.Picture() is { } reader)
        {
            _movieView ??= Viewport;
            _device?.CaptureNextFrame(reader, MovieFailed);
        }
        else if (movie.Files.HasFlag(MovieFiles.Tga))
        {
            _movieView ??= Viewport;
            _device?.CaptureNextFrame(movie.PicturePath, MovieFailed);
        }
    }

    /// <summary>Keeps the first reason: every write after it fails for having failed before. Called by whichever thread draws.</summary>
    private void MovieFailed(string why) => Interlocked.CompareExchange(ref _movieFailure, why, null);

    /// <summary>Ends the movie's frame: the sound that belongs to it, and the next picture's number.</summary>
    private void EndMovieFrame()
    {
        if (MovieLeads)
        {
            _ = _presenter.MovieSound((int)Math.Round(LeadSeconds * MovieRecorder.SoundRate));
            return;
        }

        if (!MovieTakesFrame || _movie is not { } movie)
        {
            return;
        }

        if (_movieFailure is null)
        {
            try
            {
                movie.Sound(_presenter.MovieSound(movie.SoundDue()));
                movie.FrameTaken();
            }
            catch (IOException failed)
            {
                MovieFailed(failed.Message);
            }
        }

        // A full disk ends the movie with what it has rather than the viewer, and a nearly full one before a write fails.
        if (_movieFailure is not null)
        {
            EndMovie();
        }
        else if (movie.MustEnd() is { } why)
        {
            EndMovie(why);
        }
    }

    /// <summary>`--movie`: begins the clip at its first tick, and at its last ends it and closes.</summary>
    private void StepLaunchMovie()
    {
        if (_launchMovieDone || _launch.Movie is not { } asked || !MovieCouldTakeFrame)
        {
            return;
        }

        // Where the frame about to be drawn will stand, so the first picture is of the first tick at or past the one asked
        // for. A thousandth of a tick: what a sum of steps may fall short of a whole one by.
        double position = (_playback.PositionAfter(_movie?.FrameSeconds ?? LeadSeconds) ?? 0d) + 0.001;

        if (_launchMovieBegun)
        {
            if (_movie is null)
            {
                FailLaunchMovie(_movieSaid);
            }
            else if (position >= asked.To || !_transport.Playing)
            {
                EndMovie();

                if (_movieFailure is not null || position < asked.To)
                {
                    FailLaunchMovie(_movieFailure is not null ? _movieSaid : $"{_movieSaid}; playback stopped before tick {asked.To}");
                    return;
                }

                _launchMovieDone = true;
                _host.Out.WriteLine(_movieSaid);
                _window.Close();
            }
        }
        else if (!_transport.Playing)
        {
            FailLaunchMovie($"playback stopped before tick {asked.From}, so no movie was recorded");
        }
        else if (position >= asked.From)
        {
            _launchMovieBegun = true;

            if (!StartMovie([asked.Name, .. asked.Types], ticks: asked.To - asked.From))
            {
                FailLaunchMovie(_movieSaid);
            }
        }
    }

    private void FailLaunchMovie(string reason)
    {
        _launchMovieDone = true;
        _presenter.EndMovieSound();
        FailHeadless(reason);
    }

    private void SayMovie(string text)
    {
        _movieSaid = text;

        if (_movieFailure is null)
        {
            _log.LogInformation("{Message}", text);
        }
        else
        {
            _log.LogError("{Message}", text);
        }

        _window.Status = text;
    }
}
