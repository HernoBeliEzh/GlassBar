using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Windows.Media.Control;
using Windows.Media.Devices;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace GlassBar;

// The loopback input is the default output mix, never a microphone.
internal sealed class MusicLine : IDisposable
{
    private readonly DispatcherQueue queue;
    private readonly DispatcherQueueTimer beat;
    private readonly Action<double[]> paint;
    private Manager? manager;
    private Session? session;
    private Loopback? capture;
    private MMDevice? output;
    private static readonly double[] Silence = new double[Spectrum.Bands + 2];
    private double[]? latest;
    private long lastData;

    private sealed class Loopback(MMDevice endpoint) : WasapiCapture(endpoint, false, 40)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags() =>
            base.GetAudioClientStreamFlags() | AudioClientStreamFlags.Loopback;
    }

    private bool disposed;

    internal MusicLine(DispatcherQueue queue, Action<double[]> paint)
    {
        this.queue = queue;
        this.paint = paint;
        beat = queue.CreateTimer();
        beat.Interval = TimeSpan.FromMilliseconds(32);
        beat.Tick += (_, _) => Sample();
        _ = Listen();
    }

    private async Task Listen()
    {
        try
        {
            var source = await Manager.RequestAsync();
            if (disposed || source == null)
                return;
            manager = source;
            manager.CurrentSessionChanged += SessionChanged;
            MediaDevice.DefaultAudioRenderDeviceChanged += OutputChanged;
            Attach();
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
    }

    private void SessionChanged(Manager sender, CurrentSessionChangedEventArgs args) =>
        queue.TryEnqueue(Attach);

    private void PlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args) =>
        queue.TryEnqueue(Sync);

    private void OutputChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args) =>
        queue.TryEnqueue(() =>
        {
            if (!disposed)
            {
                StopCapture();
                Sync();
            }
        });

    private void Attach()
    {
        if (disposed)
            return;
        try
        {
            if (session != null)
                session.PlaybackInfoChanged -= PlaybackChanged;
            session = manager?.GetCurrentSession();
            if (session != null)
                session.PlaybackInfoChanged += PlaybackChanged;
            Sync();
        }
        catch (COMException)
        {
            StopCapture();
        }
    }

    private void Sync()
    {
        if (disposed)
            return;
        try
        {
            if (
                session?.GetPlaybackInfo()?.PlaybackStatus
                != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
            )
            {
                StopCapture();
                return;
            }
            if (capture != null)
                return;
            using var devices = new MMDeviceEnumerator();
            output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var active = capture = new Loopback(output);
            int rate = active.WaveFormat.SampleRate;
            int channels = active.WaveFormat.Channels;
            active.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
            var spectrum = new Spectrum(rate);
            active.DataAvailable += (_, e) =>
            {
                var values = spectrum.Feed(
                    MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)),
                    channels
                );
                if (values != null && ReferenceEquals(active, capture))
                    Interlocked.Exchange(ref latest, values);
            };
            active.RecordingStopped += (_, _) =>
                queue.TryEnqueue(() =>
                {
                    if (ReferenceEquals(active, capture))
                        StopCapture();
                });
            active.StartRecording();
            beat.Start();
        }
        catch (Exception)
        {
            // Device changes and exclusive output can make loopback unavailable.
            StopCapture();
        }
    }

    private void Sample()
    {
        var levels = Interlocked.Exchange(ref latest, null);
        if (levels != null)
        {
            lastData = Stopwatch.GetTimestamp();
            paint(levels);
        }
        else if (lastData != 0 && Stopwatch.GetElapsedTime(lastData).TotalMilliseconds > 125)
        {
            lastData = 0;
            paint(Silence);
        }
    }

    private void StopCapture()
    {
        beat.Stop();
        var previous = capture;
        capture = null;
        try
        {
            previous?.Dispose();
        }
        catch (COMException) { }
        output?.Dispose();
        output = null;
        lastData = 0;
        latest = null;
        paint(Silence);
    }

    public void Dispose()
    {
        disposed = true;
        if (manager != null)
        {
            manager.CurrentSessionChanged -= SessionChanged;
            MediaDevice.DefaultAudioRenderDeviceChanged -= OutputChanged;
        }
        if (session != null)
            session.PlaybackInfoChanged -= PlaybackChanged;
        StopCapture();
    }
}
