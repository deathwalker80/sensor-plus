using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;
using SensorPlus.Boards;

namespace SensorPlus;

/// <summary>What Windows is playing, and its volume. Listens only while somebody asks; nothing is recorded.</summary>
internal static class Sound
{
    private const int Size = 2048;
    private const double Low = 60;
    private const double High = 16000;
    private const double Sensitivity = 32;

    private static readonly object Lock = new();
    private static readonly AutoResetEvent Wake = new(false);
    private static readonly float[] Samples = new float[Size];
    private static readonly float[] Shape = Enumerable.Range(0, Size).Select(i => (float)FastFourierTransform.HannWindow(i, Size)).ToArray();
    private static readonly Complex[] Data = new Complex[Size];
    private static readonly double[] Heights = new double[Spectrum.Bars];
    private static int _at;
    private static int _rate = 48000;
    private static DateTime _heard;
    private static long _musicAsked;
    private static long _volumeAsked;
    private static (double Level, bool Muted)? _volume;
    private static Action<AudioEndpointVolume>? _wish;
    private static Thread? _thread;

    /// <summary>Null: nothing to listen to. From the UI thread only; the same array every time.</summary>
    public static double[]? Bands()
    {
        Ask(ref _musicAsked);
        Complex[] data = Data;
        int rate;
        lock (Lock)
        {
            // no sound, no samples: Windows sends nothing while it is silent
            if (DateTime.UtcNow - _heard > TimeSpan.FromMilliseconds(250))
            {
                return null;
            }
            for (int i = 0; i < Size; i++)
            {
                data[i].X = Samples[(_at + i) % Size] * Shape[i];
                data[i].Y = 0;
            }
            rate = _rate;
        }
        FastFourierTransform.FFT(true, 11, data);
        double[] bands = Heights;
        double step = rate / (double)Size;
        for (int b = 0; b < bands.Length; b++)
        {
            double from = Low * Math.Pow(High / Low, b / (double)bands.Length);
            double to = Low * Math.Pow(High / Low, (b + 1) / (double)bands.Length);
            int first = Math.Clamp((int)(from / step), 1, Size / 2 - 1);
            int last = Math.Clamp((int)(to / step), first, Size / 2 - 1);
            double top = 0;
            for (int i = first; i <= last; i++)
            {
                top = Math.Max(top, Math.Sqrt(data[i].X * data[i].X + data[i].Y * data[i].Y) * 4);
            }
            // quieter as the notes rise: without this the right half would never move
            double db = 20 * Math.Log10(top + 1e-9) + 14.0 * b / bands.Length;
            bands[b] = Math.Clamp(1 + (db + 8) / (Sensitivity + 8), 0, 1);
        }
        return bands;
    }

    public static (double Level, bool Muted)? Volume()
    {
        Ask(ref _volumeAsked);
        return _volume;
    }

    public static void Mute() => Do(v => v.Mute = !v.Mute);

    public static void Set(double level) => Do(v => v.MasterVolumeLevelScalar = (float)Math.Clamp(level, 0, 1));

    public static void Change(double by) => Do(v => v.MasterVolumeLevelScalar = (float)Math.Clamp(v.MasterVolumeLevelScalar + by, 0, 1));

    private static void Do(Action<AudioEndpointVolume> wish)
    {
        lock (Lock)
        {
            _wish += wish;
        }
        Wake.Set();
    }

    private static void Ask(ref long when)
    {
        Interlocked.Exchange(ref when, Environment.TickCount64);
        if (_thread == null && OperatingSystem.IsWindows())
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Sound" };
            _thread.Start();
        }
    }

    private static bool Asked(ref long when) => Environment.TickCount64 - Interlocked.Read(ref when) < 3000;

    private static void Run()
    {
        MMDevice? device = null;
        WasapiLoopbackCapture? capture = null;
        long looked = 0;
        while (true)
        {
            Wake.WaitOne(Asked(ref _volumeAsked) || Asked(ref _musicAsked) ? 150 : 2000);
            try
            {
                if (!Asked(ref _volumeAsked) && !Asked(ref _musicAsked))
                {
                    Stop();
                    continue;
                }
                // the user can change the output at any time
                if (device == null || Environment.TickCount64 - looked > 5000)
                {
                    looked = Environment.TickCount64;
                    using var all = new MMDeviceEnumerator();
                    if (!all.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                    {
                        Stop();
                        _volume = null;
                        Thread.Sleep(500);
                        continue;
                    }
                    MMDevice now = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (device == null || now.ID != device.ID)
                    {
                        Stop();
                        device = now;
                    }
                    else
                    {
                        now.Dispose();
                    }
                }
                AudioEndpointVolume volume = device.AudioEndpointVolume;
                Action<AudioEndpointVolume>? wish;
                lock (Lock)
                {
                    (wish, _wish) = (_wish, null);
                }
                wish?.Invoke(volume);
                _volume = (volume.MasterVolumeLevelScalar, volume.Mute);
                if (capture == null && Asked(ref _musicAsked))
                {
                    capture = new WasapiLoopbackCapture(device);
                    capture.DataAvailable += Take;
                    capture.StartRecording();
                }
                else if (capture != null && !Asked(ref _musicAsked))
                {
                    End();
                }
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or InvalidCastException or NAudio.MmException)
            {
                // the device went away, or another program has it all for itself: tried again later
                Stop();
                _volume = null;
                Thread.Sleep(2000);
            }
        }

        void End()
        {
            WasapiLoopbackCapture? c = capture;
            capture = null;
            if (c != null)
            {
                c.DataAvailable -= Take;
                try
                {
                    c.StopRecording();
                    c.Dispose();
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
                {
                    // already gone with its device
                }
            }
        }

        void Stop()
        {
            End();
            device?.Dispose();
            device = null;
        }
    }

    private static void Take(object? sender, WaveInEventArgs e)
    {
        WaveFormat f = ((WasapiLoopbackCapture)sender!).WaveFormat;
        if (f.BitsPerSample != 32)
        {
            return;
        }
        lock (Lock)
        {
            _rate = f.SampleRate;
            for (int i = 0; i + f.BlockAlign <= e.BytesRecorded; i += f.BlockAlign)
            {
                float sum = 0;
                for (int c = 0; c < f.Channels; c++)
                {
                    sum += BitConverter.ToSingle(e.Buffer, i + c * 4);
                }
                Samples[_at] = sum / f.Channels;
                _at = (_at + 1) % Size;
            }
            if (e.BytesRecorded > 0)
            {
                _heard = DateTime.UtcNow;
            }
        }
    }
}
