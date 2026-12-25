using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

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

    /// <summary>How long every frame is: real time, `host_framerate`'s step, or the movie's.</summary>
    private readonly FrameTime _time = new();

    /// <summary>The movie being recorded, or null.</summary>
    private MovieRecorder? _movie;

    /// <summary>Whether `--movie`'s clip has begun: it is asked for once.</summary>
    private bool _launchMovieBegun;

    /// <summary>Why a picture could not be written, set by whichever thread draws; null while all is well.</summary>
    private volatile string? _movieFailure;

    /// <summary>The frame's length from here on.</summary>
    /// <remarks>`host_framerate` counts only with cheats on or a demo playing back (`0x1801a1a03`), and here nothing else steps.</remarks>
    private void BeginFrameTime()
    {
        double? step = _presenter.HasDemo ? FrameTime.StepOf(HostFramerate()) : null;
        _time.BeginFrame(_movie?.FrameSeconds ?? step);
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

    /// <summary>What the menu's movie has when `host_framerate` says nothing: twice TF2's 30, which is what a clip for an editor wants.</summary>
    private const float MenuFrameRate = 60f;

    /// <summary>The menu's item: ends the movie being recorded, or begins one in a folder of its own, named by the time.</summary>
    public void ToggleMovie()
    {
        if (_movie is not null)
        {
            EndMovie();
        }
        else
        {
            _ = StartMovie([string.Create(CultureInfo.InvariantCulture, $"movie-{DateTime.Now:yyyyMMdd-HHmmss}/clip")], MenuFrameRate);
        }
    }

    /// <summary>Begins a movie; its first picture is the next frame a demo draws.</summary>
    /// <param name="words">What `startmovie` takes after its name.</param>
    /// <param name="otherwise">The frames a second when `host_framerate` is 0; null for TF2's.</param>
    private bool StartMovie(List<string> words, float? otherwise = null)
    {
        if (_movie is not null)
        {
            SayMovie("Already recording movie!");
            return false;
        }

        if (MovieRequest.Parse(words, out string? refusal) is { } request)
        {
            // ponytail: no JPEG writer here; TGA is what editors read without loss. Add one if a clip's size ever matters.
            if (request.Files.HasFlag(MovieFiles.Jpeg))
            {
                refusal = "jpg is not written by this viewer; use tga";
            }
            else
            {
                _movieFailure = null;

                float asked = HostFramerate();

                try
                {
                    _movie = MovieRecorder.Start(
                        request, MovieRequest.FrameRate(asked > 0f ? asked : otherwise ?? 0f), CaptureFolder, out refusal);
                }
                catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
                {
                    refusal = $"StartMovie: {failed.Message}";
                }
            }
        }

        SayMovie(_movie is null
            ? refusal ?? "StartMovie: nothing was recorded"
            : $"Started recording movie, frames will record after console is cleared... ({Path.Combine(CaptureFolder, words[0])})");

        return _movie is not null;
    }

    /// <summary>Ends the movie being recorded, if one is: its sound file is completed and what plays goes back to the speakers.</summary>
    private void EndMovie()
    {
        if (_movie is not { } movie)
        {
            return;
        }

        _movie = null;
        _presenter.EndMovieSound();

        try
        {
            movie.Dispose();
        }
        catch (IOException failed)
        {
            _movieFailure = failed.Message;
        }

        SayMovie(string.Create(CultureInfo.InvariantCulture, $"Stopped recording movie: {movie.Frames} frames, {movie.Frames * movie.FrameSeconds:0.##} seconds, in {Path.GetDirectoryName(movie.PicturePath("tga"))}"));
    }

    /// <summary>
    /// Whether this frame is one of the movie's: a demo's, once it stands where the command line opens it, and not a seek's
    /// on its way, which TF2 reads inside one frame.
    /// </summary>
    private bool MovieTakesFrame =>
        _movie is not null && _presenter.HasDemo && _opening.Applied && !_openingLanding && !_presenter.Skipping;

    /// <summary>Asks the device for this frame's picture: before the draw, since it reads the buffer as the frame is shown.</summary>
    private void TakeMoviePicture()
    {
        if (MovieTakesFrame && _movie is { } movie && movie.Files.HasFlag(MovieFiles.Tga))
        {
            _device?.CaptureNextFrame(movie.PicturePath("tga"), why => _movieFailure = why);
        }
    }

    /// <summary>Ends the movie's frame: the sound that belongs to it, and the next picture's number.</summary>
    private void EndMovieFrame()
    {
        if (!MovieTakesFrame || _movie is not { } movie)
        {
            return;
        }

        try
        {
            movie.Sound(_presenter.MovieSound(movie.SoundDue()));
            movie.FrameTaken();
        }
        catch (IOException failed)
        {
            _movieFailure = failed.Message;
        }

        // A full disk ends the movie with what it has rather than the viewer.
        if (_movieFailure is { } failure)
        {
            SayMovie("The movie could not be written: " + failure);
            EndMovie();
        }
    }

    /// <summary>`--movie`: begins the clip at its first tick, and at its last ends it and closes.</summary>
    private void StepLaunchMovie()
    {
        if (_launchMovieDone || _launch.Movie is not { } asked || !_presenter.HasDemo || !_opening.Applied || _openingLanding || _presenter.Skipping)
        {
            return;
        }

        double position = _playback.Position ?? 0d;

        if (!_launchMovieBegun)
        {
            if (position < asked.From && _transport.Playing)
            {
                return;
            }

            _launchMovieBegun = true;

            if (!StartMovie([asked.Name]))
            {
                _launchMovieDone = true;
                FailHeadless(_movieSaid);
            }
        }
        else if (_movie is null)
        {
            _launchMovieDone = true;
            FailHeadless("the movie stopped before its last tick: " + (_movieFailure ?? "endmovie"));
        }
        else if (position >= asked.To || !_transport.Playing)
        {
            _launchMovieDone = true;
            EndMovie();
            _host.Out.WriteLine(_movieSaid);
            _window.Close(posted: false);
        }
    }

    /// <summary>Whether `--movie`'s run is over and only the window's close is awaited.</summary>
    private bool _launchMovieDone;

    /// <summary>The last thing said of a movie.</summary>
    private string _movieSaid = string.Empty;

    private void SayMovie(string text)
    {
        _movieSaid = text;
        _log.LogInformation("{Message}", text);
        _window.Status = text;
    }
}
