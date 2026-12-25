namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// `startmovie`'s words as TF2 reads them (`engine.dll` x64 build 1007, FUN_180091460; finding 122): in order, their flags added.
/// </summary>
public sealed class MovieRequestConformanceTests
{
    [TestCase("a", MovieFiles.Tga | MovieFiles.Wav, TestName = "Parse_ANameAlone_IsPicturesAndSound")]
    [TestCase("a raw", MovieFiles.Tga | MovieFiles.Wav, TestName = "Parse_Raw_IsPicturesAndSound")]
    [TestCase("a TGA", MovieFiles.Tga, TestName = "Parse_Tga_IsPicturesAlone")]
    [TestCase("a wav", MovieFiles.Wav, TestName = "Parse_Wav_IsSoundAlone")]
    [TestCase("a jpg wav", MovieFiles.Jpeg | MovieFiles.Wav, TestName = "Parse_JpgAndWav_IsJpegsAndSound")]
    [TestCase("a raw jpeg", MovieFiles.Jpeg | MovieFiles.Wav, TestName = "Parse_JpegAfterRaw_TakesTheTgasOff")]
    [TestCase("a jpeg raw", MovieFiles.Jpeg | MovieFiles.Tga | MovieFiles.Wav, TestName = "Parse_RawAfterJpeg_WritesBoth")]
    [TestCase("a nonsense wav", MovieFiles.Wav, TestName = "Parse_AnUnknownWordBesideAKnownOne_IsPassedOver")]
    public void Parse_Words_AreTheFilesTheyName(string line, MovieFiles files)
    {
        MovieRequest request = MovieRequest.Parse(Words(line), out string? refusal).ShouldNotBeNull();

        refusal.ShouldBeNull();
        (request.Name, request.Files, request.JpegQuality).ShouldBe(("a", files, 50));
    }

    [TestCase("a jpg jpeg_quality 75", 75)]
    [TestCase("a jpg jpeg_quality 0", 1)]
    [TestCase("a jpg jpeg_quality 400", 100)]
    [TestCase("a jpg jpeg_quality", 1)]
    public void Parse_JpegQuality_IsHeldFromOneToAHundred(string line, int quality) =>
        MovieRequest.Parse(Words(line), out _).ShouldNotBeNull().JpegQuality.ShouldBe(quality);

    private static string[] Words(string? line) => (line ?? string.Empty).Split(' ', System.StringSplitOptions.RemoveEmptyEntries);

    [TestCase("a nonsense", "Missing or unknown recording types")]
    [TestCase("a avi", "AVI is no longer supported")]
    [TestCase("a tga webm", "WebM is not supported")]
    [TestCase("a h264", "h264")]
    [TestCase("", "startmovie <filename>")]
    public void Parse_WhatCannotBeRecorded_IsRefusedAndSaysWhy(string line, string says)
    {
        MovieRequest.Parse(Words(line), out string? refusal).ShouldBeNull();

        refusal.ShouldNotBeNull().ShouldContain(says);
    }

    /// <remarks>`%s%04d.tga` from 0, a digit more past 9999, and `%s.WAV` (FUN_180212010, FUN_18008f400).</remarks>
    [Test]
    public void FileNames_OfAMovie_AreTheEnginesOwn()
    {
        MovieRequest request = new("clips/one", MovieFiles.Tga | MovieFiles.Wav, 50);

        (request.Picture(0, "tga"), request.Picture(10000, "jpg"), request.Sound).ShouldBe(("clips/one0000.tga", "clips/one10000.jpg", "clips/one.WAV"));
    }

    /// <remarks>`host_framerate`, and 30 when that is 0.</remarks>
    [TestCase(0f, 30f)]
    [TestCase(60f, 60f)]
    [TestCase(23.976f, 23.976f)]
    public void FrameRate_OfHostFramerate_IsThirtyWhenItIsZero(float hostFramerate, float rate) =>
        MovieRequest.FrameRate(hostFramerate).ShouldBe(rate);
}
