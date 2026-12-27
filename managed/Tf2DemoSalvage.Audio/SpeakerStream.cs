using System;
using System.IO;

using Microsoft.Extensions.Logging;

using Silk.NET.OpenAL;

namespace Tf2DemoSalvage.Audio;

/// <summary>The machine's sound output: one queue of finished stereo blocks, and all that is left of OpenAL here (D304).</summary>
/// <remarks>
/// The engine's XAudio2 device is the same: blocks of <see cref="SoundPaint.BufferSamples"/> queued, at most
/// <see cref="SoundPaint.MostQueued"/>, and silence when it is played dry until another arrives.
/// </remarks>
internal sealed unsafe class SpeakerStream : IDisposable
{
    private readonly AL _al;
    private readonly ALContext _alc;
    private readonly Device* _device;
    private readonly Context* _context;
    private readonly uint _source;
    private readonly ILogger _log;
    private bool _disposed;

    private SpeakerStream(AL al, ALContext alc, Device* device, Context* context, ILogger log)
    {
        _al = al;
        _alc = alc;
        _device = device;
        _context = context;
        _log = log;
        _source = al.GenSource();

        // At the listener, where every distance model OpenAL has gives 1: the mix is finished before it gets here (D80).
        al.SetSourceProperty(_source, SourceBoolean.SourceRelative, true);
        al.SetSourceProperty(_source, SourceVector3.Position, 0f, 0f, 0f);
    }

    /// <summary>Opens the default output, or answers null when there is none.</summary>
    /// <param name="log">Where an ALC call that fails by return value is reported; those fail silently otherwise.</param>
    /// <returns>The stream, or null when no device could be opened.</returns>
    /// <remarks>
    /// Every failure answers null rather than throwing, the native library being absent included: that is not a reason to
    /// refuse to show a demo.
    /// </remarks>
    public static SpeakerStream? TryCreate(ILogger log)
    {
        try
        {
            // The shipped library by absolute path first: .NET's probing does not reach `runtimes/<rid>/native/` for a load issued by
            // Silk.NET (B217). Ignored on failure: a machine with OpenAL of its own needs nothing from us.
            _ = NativeLibraryResolver.TryLoadOpenAl();

            AL al = AL.GetApi();
            ALContext alc = ALContext.GetApi();
            Device* device = alc.OpenDevice(string.Empty);

            if (device is null)
            {
                return null;
            }

            Context* context = alc.CreateContext(device, null);

            if (context is null)
            {
                CloseDevice(alc, device, log);
                return null;
            }

            if (!alc.MakeContextCurrent(context))
            {
                // No context being current makes every later AL call fail without an exception: it would look open and play nothing.
                log.LogError("alcMakeContextCurrent refused the context just created; audio output is not opened");
                alc.DestroyContext(context);
                CloseDevice(alc, device, log);
                return null;
            }

            return new SpeakerStream(al, alc, device, context, log);
        }
        catch (Exception absent) when (absent is DllNotFoundException or EntryPointNotFoundException or FileNotFoundException)
        {
            // The last is what Silk.NET throws when it finds no library at all (B217). The caller says there is no sound.
            return null;
        }
    }

    /// <summary>How many blocks are queued and not yet played.</summary>
    /// <returns>The number; what has played is taken off first.</returns>
    public int Queued()
    {
        _al.GetSourceProperty(_source, GetSourceInteger.BuffersProcessed, out int processed);

        for (int index = 0; index < processed; index++)
        {
            uint buffer;
            _al.SourceUnqueueBuffers(_source, 1, &buffer);
            _al.DeleteBuffer(buffer);
        }

        _al.GetSourceProperty(_source, GetSourceInteger.BuffersQueued, out int queued);
        return queued;
    }

    /// <summary>Queues a block, and plays on if the queue had run dry.</summary>
    /// <param name="block">Left and right in turn.</param>
    /// <param name="sounds">Whether it holds any sound, at whatever volume it is played.</param>
    public void Queue(ReadOnlySpan<short> block, bool sounds)
    {
        uint buffer = _al.GenBuffer();

        fixed (short* data = block)
        {
            _al.BufferData(buffer, BufferFormat.Stereo16, data, block.Length * sizeof(short), SoundPaint.OutputRate);
        }

        _al.SourceQueueBuffers(_source, 1, &buffer);
        _al.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);

        if (state != (int)SourceState.Playing)
        {
            Gaps += _playing && _sounding ? 1 : 0;
            _playing = true;
            _al.SourcePlay(_source);
        }

        _sounding = sounds;
    }

    /// <summary>How often it has been played dry in the middle of a sound: each is a silence, heard, until the block that ended it.</summary>
    /// <remarks>After a silent block it is no gap: a demo that is still loading has nothing to hear, and stands still for longer than any queue.</remarks>
    public int Gaps { get; private set; }

    /// <summary>Whether the last block queued held any sound.</summary>
    private bool _sounding;

    /// <summary>Whether it has been fed since it was last cleared, so that standing still is a gap.</summary>
    private bool _playing;

    /// <summary>Whether nothing has been queued since it was opened or last cleared.</summary>
    public bool Silent => !_playing;

    /// <summary>Stops at once and forgets what is queued: `S_ClearBuffer`.</summary>
    public void Clear()
    {
        // A stopped source has played all it holds, as OpenAL counts.
        _al.SourceStop(_source);
        _ = Queued();
        _playing = false;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Only while it is still current: a newer output that took the context since keeps it (B178), and a source named here would be that
        // one's, which has the same number. This one's goes with its context, and its blocks with its device.
        if (_alc.GetCurrentContext() == _context)
        {
            Clear();
            _al.DeleteSource(_source);

            if (!_alc.MakeContextCurrent(null))
            {
                _log.LogError("alcMakeContextCurrent could not let go of this output's context");
            }
        }

        _alc.DestroyContext(_context);
        CloseDevice(_alc, _device, _log);
        _al.Dispose();
        _alc.Dispose();
    }

    /// <summary>Closes a device, reporting a refusal: one left open keeps the endpoint busy.</summary>
    private static void CloseDevice(ALContext alc, Device* device, ILogger log)
    {
        if (!alc.CloseDevice(device))
        {
            log.LogWarning("alcCloseDevice refused to close the audio device; it stays open until the process exits");
        }
    }
}
