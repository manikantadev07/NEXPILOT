using NAudio.Wave;

namespace NexPilot.App;

public sealed record MicDeviceInfo(int DeviceNumber, string Name);

/// <summary>
/// Real 16 kHz mono PCM16 microphone capture and 24 kHz playback via NAudio.
/// Emits normalized RMS mic level (0..1) and raw PCM chunks for Gemini Live 1.
/// Never opens the microphone silently — only when explicitly started.
/// </summary>
public sealed class AudioService : IDisposable
{
    private WaveInEvent? _waveIn;
    private WaveOutEvent? _waveOut;
    private BufferedWaveProvider? _playBuffer;
    private bool _disposed;

    public bool IsCapturing { get; private set; }
    public event Action<float>? MicLevelChanged;
    public event Action<byte[]>? AudioChunkCaptured;
    public event Action<string>? DeviceError;

    public static IReadOnlyList<MicDeviceInfo> ListInputDevices()
    {
        var list = new List<MicDeviceInfo>();
        try
        {
            var count = WaveInEvent.DeviceCount;
            for (int i = 0; i < count; i++)
            {
                var caps = WaveInEvent.GetCapabilities(i);
                list.Add(new MicDeviceInfo(i, caps.ProductName));
            }
        }
        catch { }
        return list;
    }

    public (bool Ok, string? Error) StartCapture(string? preferredDeviceName = null)
    {
        StopCapture();
        try
        {
            var devices = ListInputDevices();
            if (devices.Count == 0)
                return (false, "No microphone found. Connect a mic or check Windows Sound settings.");

            int deviceNum = 0;
            if (!string.IsNullOrWhiteSpace(preferredDeviceName))
            {
                var match = devices.FirstOrDefault(d => d.Name.Contains(preferredDeviceName, StringComparison.OrdinalIgnoreCase));
                if (match is not null) deviceNum = match.DeviceNumber;
            }

            _waveIn = new WaveInEvent
            {
                DeviceNumber = deviceNum,
                WaveFormat = new WaveFormat(16000, 16, 1),
                BufferMilliseconds = 40
            };
            _waveIn.DataAvailable += OnDataAvailable;
            _waveIn.RecordingStopped += OnRecordingStopped;
            _waveIn.StartRecording();
            IsCapturing = true;
            return (true, null);
        }
        catch (Exception ex)
        {
            StopCapture();
            return (false, $"Microphone access failed: {ex.Message}");
        }
    }

    public void StopCapture()
    {
        IsCapturing = false;
        MicLevelChanged?.Invoke(0f);
        var w = _waveIn;
        _waveIn = null;
        if (w is not null)
        {
            try { w.StopRecording(); } catch { }
            w.DataAvailable -= OnDataAvailable;
            w.RecordingStopped -= OnRecordingStopped;
            w.Dispose();
        }
    }

    public void EnqueuePlaybackPcm24k(byte[] pcm24kMono)
    {
        if (_disposed || pcm24kMono.Length == 0) return;
        try
        {
            if (_waveOut is null || _playBuffer is null)
            {
                _playBuffer = new BufferedWaveProvider(new WaveFormat(24000, 16, 1))
                {
                    DiscardOnBufferOverflow = true
                };
                _waveOut = new WaveOutEvent();
                _waveOut.Init(_playBuffer);
                _waveOut.Play();
            }
            _playBuffer.AddSamples(pcm24kMono, 0, pcm24kMono.Length);
        }
        catch { }
    }

    public void StopPlayback()
    {
        try { _waveOut?.Stop(); } catch { }
        try { _playBuffer?.ClearBuffer(); } catch { }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        var chunk = new byte[e.BytesRecorded];
        Buffer.BlockCopy(e.Buffer, 0, chunk, 0, e.BytesRecorded);

        // Compute real RMS level from PCM16 samples
        double sumSq = 0;
        int samples = e.BytesRecorded / 2;
        for (int i = 0; i < samples; i++)
        {
            short s = BitConverter.ToInt16(chunk, i * 2);
            sumSq += s * s;
        }
        float rms = samples > 0 ? (float)(Math.Sqrt(sumSq / samples) / 8000.0) : 0f;
        MicLevelChanged?.Invoke(Math.Clamp(rms * 1.8f, 0f, 1f));
        AudioChunkCaptured?.Invoke(chunk);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        IsCapturing = false;
        MicLevelChanged?.Invoke(0f);
        if (e.Exception is not null)
            DeviceError?.Invoke($"Microphone disconnected: {e.Exception.Message}");
    }

    public void Dispose()
    {
        _disposed = true;
        StopCapture();
        StopPlayback();
        _waveOut?.Dispose();
        _waveOut = null;
    }
}
