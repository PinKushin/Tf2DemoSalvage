using System;
using System.IO;

using Microsoft.Extensions.Logging;

using Silk.NET.OpenAL;

namespace Tf2DemoSalvage.Audio;

/// <summary>The few things <see cref="SpeakerStream"/> asks of a sound device, so that a test can take one away.</summary>
internal interface ISpeakerDevice : IDisposable
{
    /// <summary>How many blocks are queued and not yet played; what has played is taken off first.</summary>
    /// <returns>The number.</returns>
    public int Unplayed();

    /// <summary>Queues a block.</summary>
    /// <param name="block">Left and right in turn.</param>
    /// <returns>Whether the queue is playing.</returns>
    public bool Queue(ReadOnlySpan<short> block);

    /// <summary>Plays the queue on.</summary>
    /// <returns>Whether it is playing now: not on a device that is gone.</returns>
    public bool Play();

    /// <summary>Stops at once and forgets what is queued.</summary>
    public void Stop();

    /// <summary>Whether the device is still there. Can wait for a <see cref="Reopen"/> that is under way.</summary>
    public bool Connected { get; }

    /// <summary>Whether it can be moved to another device (<see cref="Reopen"/>).</summary>
    public bool CanReopen { get; }

    /// <summary>The name of the machine's default output now; empty with none. Asks the system about every output, so it takes milliseconds.</summary>
    /// <returns>The name.</returns>
    public string DefaultName();

    /// <summary>Moves everything to the machine's default output, which can take as long as opening it.</summary>
    /// <returns>False where it would not open.</returns>
    public bool Reopen();
}

/// <summary>OpenAL Soft's default output, with one source: all that is left of OpenAL here (D304).</summary>
internal sealed unsafe class OpenAlSpeaker : ISpeakerDevice
{
    /// <summary>`ALC_CONNECTED`, of `ALC_EXT_disconnect`.</summary>
    private const int ConnectedProperty = 0x313;

    /// <summary>`ALC_ALL_DEVICES_SPECIFIER`, of `ALC_ENUMERATE_ALL_EXT`: asked of no device it is a list, the default first.</summary>
    private const int AllDevices = 0x1013;

    private readonly AL _al;
    private readonly ALContext _alc;
    private readonly Device* _device;
    private readonly Context* _context;
    private readonly uint _source;
    private readonly ILogger _log;
    private readonly bool _tellsLoss;

    /// <summary>`alcReopenDeviceSOFT( device, name, attributes )`, or null in a library without it.</summary>
    private readonly delegate* unmanaged[Cdecl]<Device*, byte*, int*, byte> _reopen;

    private OpenAlSpeaker(AL al, ALContext alc, Device* device, Context* context, ILogger log)
    {
        _al = al;
        _alc = alc;
        _device = device;
        _context = context;
        _log = log;
        _source = al.GenSource();
        _tellsLoss = alc.IsExtensionPresent(device, "ALC_EXT_disconnect");

        if (alc.IsExtensionPresent(device, "ALC_SOFT_reopen_device"))
        {
            _reopen = (delegate* unmanaged[Cdecl]<Device*, byte*, int*, byte>)alc.GetProcAddress(device, "alcReopenDeviceSOFT");
        }

        // At the listener, where every distance model OpenAL has gives 1: the mix is finished before it gets here (D80).
        al.SetSourceProperty(_source, SourceBoolean.SourceRelative, true);
        al.SetSourceProperty(_source, SourceVector3.Position, 0f, 0f, 0f);
    }

    /// <summary>Opens the default output, or answers null when there is none.</summary>
    /// <param name="log">Where an ALC call that fails by return value is reported; those fail silently otherwise.</param>
    /// <returns>The device, or null when none could be opened.</returns>
    /// <remarks>
    /// Every failure answers null rather than throwing, the native library being absent included: that is not a reason to
    /// refuse to show a demo.
    /// </remarks>
    public static OpenAlSpeaker? TryOpen(ILogger log)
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

            return new OpenAlSpeaker(al, alc, device, context, log);
        }
        catch (Exception absent) when (absent is DllNotFoundException or EntryPointNotFoundException or FileNotFoundException)
        {
            // The last is what Silk.NET throws when it finds no library at all (B217). The caller says there is no sound.
            return null;
        }
    }

    /// <inheritdoc/>
    public int Unplayed()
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

    /// <inheritdoc/>
    public bool Queue(ReadOnlySpan<short> block)
    {
        uint buffer = _al.GenBuffer();

        fixed (short* data = block)
        {
            _al.BufferData(buffer, BufferFormat.Stereo16, data, block.Length * sizeof(short), SoundPaint.OutputRate);
        }

        _al.SourceQueueBuffers(_source, 1, &buffer);
        return IsPlaying();
    }

    /// <inheritdoc/>
    public bool Play()
    {
        _al.SourcePlay(_source);
        return IsPlaying();
    }

    private bool IsPlaying()
    {
        _al.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);
        return state == (int)SourceState.Playing;
    }

    /// <inheritdoc/>
    public void Stop()
    {
        // A stopped source has played all it holds, as OpenAL counts.
        _al.SourceStop(_source);
        _ = Unplayed();
    }

    /// <inheritdoc/>
    public bool Connected
    {
        get
        {
            if (!_tellsLoss)
            {
                return true;
            }

            int* connected = stackalloc int[1];
            _alc.GetContextProperty(_device, (GetContextInteger)ConnectedProperty, 1, connected);
            return *connected != 0;
        }
    }

    /// <inheritdoc/>
    public bool CanReopen => _reopen is not null;

    /// <inheritdoc/>
    /// <remarks>The list is names one after another, each ended by a zero, so what is read of it as one string is its first: the default.</remarks>
    public string DefaultName() => _alc.GetContextProperty((Device*)null, (GetContextString)AllDevices) ?? string.Empty;

    /// <inheritdoc/>
    public bool Reopen() => _reopen is not null && _reopen(_device, null, null) != 0;

    /// <inheritdoc/>
    public void Dispose()
    {
        // Only while it is still current: a newer output that took the context since keeps it (B178), and a source named here would be that
        // one's, which has the same number. This one's goes with its context, and its blocks with its device.
        if (_alc.GetCurrentContext() == _context)
        {
            Stop();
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
