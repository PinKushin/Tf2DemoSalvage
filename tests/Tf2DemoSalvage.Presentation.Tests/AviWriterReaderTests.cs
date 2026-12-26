using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A movie in one file, opened by a reader that is not ours: Windows' own, `avifil32.dll` (D300 step 1).</summary>
/// <remarks>It reads the first piece by its `idx1`. The pieces after it are what `ffmpeg` and Media Foundation were asked, by hand (finding 122).</remarks>
[Platform("Win")]
[NonParallelizable]
public sealed class AviWriterReaderTests
{
    private const int Video = 0x73646976, Audio = 0x73647561;

    [Test]
    public void AviFileOpen_AMovie_ReadsItsPicturesAndItsSound()
    {
        string path = Path.Combine(Path.GetTempPath(), $"avi-{Guid.NewGuid():N}.avi");
        const int Width = 6, Height = 4, Pictures = 90, PerPicture = 735;

        try
        {
            using (AviWriter movie = new(path, 60d, 44100))
            {
                for (int number = 0; number < Pictures; number++)
                {
                    movie.Picture(Width, Height, [.. Enumerable.Range(0, Width * Height).SelectMany(at => (byte[])[(byte)number, (byte)at, 200, 9])], Width * 4);
                    movie.Sound([.. Enumerable.Range(0, PerPicture).SelectMany(at => (short[])[(short)((number * PerPicture) + at - 30000), (short)number])]);
                }
            }

            Read(path);
        }
        finally
        {
            File.Delete(path);
        }

        static void Read(string path)
        {
            AVIFileInit();
            AVIFileOpenW(out nint file, path, 0, 0).ShouldBe(0);

            try
            {
                AVIFileGetStream(file, out nint video, Video, 0).ShouldBe(0);
                AVIFileGetStream(file, out nint audio, Audio, 0).ShouldBe(0);

                try
                {
                    AVIStreamLength(video).ShouldBe(Pictures);
                    AVIStreamLength(audio).ShouldBe(Pictures * PerPicture);
                    AVIStreamSampleToTime(video, 60).ShouldBe(1000, "sixty a second");

                    byte[] picture = new byte[20 * Height];
                    AVIStreamRead(video, 89, 1, picture, picture.Length, out int bytes, out _).ShouldBe(0);
                    bytes.ShouldBe(picture.Length);
                    picture[..3].ShouldBe([(byte)89, (byte)((Height - 1) * Width), (byte)200], "the bottom row's first pixel");
                    picture[(20 * 3)..((20 * 3) + 3)].ShouldBe([(byte)89, (byte)0, (byte)200], "the top row's");

                    byte[] sound = new byte[4];
                    AVIStreamRead(audio, (PerPicture * 2) + 5, 1, sound, sound.Length, out _, out int samples).ShouldBe(0);
                    samples.ShouldBe(1);
                    MemoryMarshal.Cast<byte, short>(sound).ToArray().ShouldBe([(short)((PerPicture * 2) + 5 - 30000), (short)2]);
                }
                finally
                {
                    _ = AVIStreamRelease(video);
                    _ = AVIStreamRelease(audio);
                }
            }
            finally
            {
                _ = AVIFileRelease(file);
                AVIFileExit();
            }
        }
    }

#pragma warning disable SYSLIB1054 // Generated marshalling would make this whole test assembly unsafe for one test's reader.
    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void AVIFileInit();

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void AVIFileExit();

    [DllImport("avifil32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int AVIFileOpenW(out nint file, string path, uint mode, nint handler);

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int AVIFileGetStream(nint file, out nint stream, int type, int number);

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int AVIStreamLength(nint stream);

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int AVIStreamSampleToTime(nint stream, int sample);

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int AVIStreamRead(nint stream, int start, int samples, byte[] into, int size, out int bytes, out int read);

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint AVIStreamRelease(nint stream);

    [DllImport("avifil32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint AVIFileRelease(nint file);
#pragma warning restore SYSLIB1054
}
