using System;
using System.Runtime.InteropServices;
using System.Threading;
using Cubicolor.Audio;
using Cubicolor.Game;
using Cubicolor.Utilities;

namespace Cubicolor.Platform.Linux;

// Sound out through ALSA's "default" device (libasound.so.2), which on a desktop is PipeWire or PulseAudio, so the
// output follows the device the desktop has chosen (headphones plugged in) without the game doing anything: stereo
// 32-bit floats at the mixer's rate, converted by ALSA where the device wants another format, on a thread of its own
// that blocks writing a few milliseconds at a time with about 40 ms queued.
//
// A device can still fail (a USB card pulled out, the sound server restarted). Watch, called every frame, notices
// and opens the output again.
internal sealed unsafe partial class AlsaOutput : IAudioOutput
{
    private const int Latency = 40_000;   // microseconds
    private const int BlockFrames = 256;

    private readonly Mixer _mixer;
    private IntPtr _pcm;
    private Thread? _thread;
    private volatile bool _stopping, _failed;
    private long _lastAttempt;

    private AlsaOutput(Mixer mixer) => _mixer = mixer;

    // An output playing `mixer`, or null (with a warning) when the system gives none: the game runs silent.
    public static AlsaOutput? Start(Mixer mixer)
    {
        var output = new AlsaOutput(mixer);
        try
        {
            output.Open();
            Log.Info($"Sound: ALSA, {Mixer.Rate} Hz stereo");
            return output;
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException)
        {
            Log.Warn($"No sound: {e.Message}");
            output.Dispose();
            return null;
        }
    }

    private void Open()
    {
        IntPtr pcm;
        Check(snd_pcm_open(&pcm, "default", 0 /* PLAYBACK */, 0), "Opening the default sound device");
        _pcm = pcm;
        Check(snd_pcm_set_params(_pcm, 14 /* FLOAT_LE */, 3 /* RW_INTERLEAVED */, 2, Mixer.Rate, 1 /* resample if need be */, Latency),
            "Setting up the sound device");
        _stopping = _failed = false;
        _thread = new Thread(Run) { Name = "Sound", IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    private void Run()
    {
        var block = new float[BlockFrames * 2];
        try
        {
            while (!_stopping)
            {
                _mixer.Render(block);
                fixed (float* samples = block)
                {
                    int written = 0;
                    while (written < BlockFrames && !_stopping)
                    {
                        nint result = snd_pcm_writei(_pcm, samples + written * 2, (nuint) (BlockFrames - written));
                        if (result < 0)
                        {
                            // An underrun (or the device suspended) starts again; anything else ends the output.
                            int recovered = snd_pcm_recover(_pcm, (int) result, 1);
                            if (recovered < 0) throw new InvalidOperationException($"writing failed: {Error(recovered)}");
                            continue;
                        }
                        written += (int) result;
                    }
                }
            }
        }
        catch (Exception e)
        {
            // An exception must not end the process from this thread; the output restarts instead.
            Log.Error($"Sound failed: {e.Message}");
            _failed = true;
        }
    }

    public void Watch()
    {
        if (!_failed) return;
        long now = Environment.TickCount64;
        if (now - _lastAttempt < 1000) return;
        _lastAttempt = now;
        Log.Warn("Sound: the output device went away; starting again");
        Stop();
        try
        {
            Open();
        }
        catch (InvalidOperationException e)
        {
            Log.Warn($"No sound: {e.Message}");
            Stop();
            _failed = true;
        }
    }

    private void Stop()
    {
        _stopping = true;
        _thread?.Join();
        _thread = null;
        if (_pcm != IntPtr.Zero)
        {
            snd_pcm_drop(_pcm);
            snd_pcm_close(_pcm);
        }
        _pcm = IntPtr.Zero;
    }

    public void Dispose() => Stop();

    private static void Check(int result, string what)
    {
        if (result < 0) throw new InvalidOperationException($"{what}: {Error(result)}");
    }

    private static string Error(int code) => Marshal.PtrToStringUTF8(snd_strerror(code)) ?? code.ToString();

    private const string Lib = "libasound.so.2";
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial int snd_pcm_open(IntPtr* pcm, string name, int stream, int mode);
    [LibraryImport(Lib)] private static partial int snd_pcm_set_params(IntPtr pcm, int format, int access, uint channels, uint rate, int softResample, uint latency);
    [LibraryImport(Lib)] private static partial nint snd_pcm_writei(IntPtr pcm, void* buffer, nuint frames);
    [LibraryImport(Lib)] private static partial int snd_pcm_recover(IntPtr pcm, int error, int silent);
    [LibraryImport(Lib)] private static partial int snd_pcm_drop(IntPtr pcm);
    [LibraryImport(Lib)] private static partial int snd_pcm_close(IntPtr pcm);
    [LibraryImport(Lib)] private static partial IntPtr snd_strerror(int error);
}
