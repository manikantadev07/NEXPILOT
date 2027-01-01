using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using NAudio.Wave;
using NexPilot.Core;

namespace NexPilot.App;

public sealed record MicDeviceInfo(int DeviceNumber, string Name);

/// <summary>
/// Real 16 kHz mono PCM16 microphone capture and 24 kHz playback via NAudio.
/// Emits normalized RMS mic level (0..1) and raw PCM chunks for Gemini Live 1.
/// Never opens the microphone silently — only when explicitly started.
/// </summary>
public sealed class AudioService : IDisposable
{
    private readonly object _playLock = new();
    private WaveInEvent? _waveIn;
    private WaveOutEvent? _waveOut;
    private BufferedWaveProvider? _playBuffer;
    private bool _disposed;

    public bool IsCapturing { get; private set; }
    private DateTimeOffset _playbackActiveUntilUtc = DateTimeOffset.MinValue;
    public bool IsPlayingOutput
    {
        get
        {
            lock (_playLock)
            {
                // BufferedWaveProvider never stops WaveOutEvent on drain — check REAL buffered bytes!
                return _waveOut?.PlaybackState == PlaybackState.Playing &&
                       (_playBuffer?.BufferedBytes > 0 || DateTimeOffset.UtcNow < _playbackActiveUntilUtc);
            }
        }
    }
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
        lock (_playLock)
        {
            if (_disposed) return;
            try
            {
                if (_waveOut is null || _playBuffer is null)
                {
                    _playBuffer = new BufferedWaveProvider(new WaveFormat(24000, 16, 1))
                    {
                        DiscardOnBufferOverflow = true,
                        BufferDuration = TimeSpan.FromSeconds(15)
                    };
                    _waveOut = new WaveOutEvent { DesiredLatency = 60 };
                    _waveOut.Init(_playBuffer);
                }
                _playBuffer.AddSamples(pcm24kMono, 0, pcm24kMono.Length);
                // Track exact duration of audio in flight (24kHz * 2 bytes/sample = 48000 B/s)
                var remainingSec = _playBuffer.BufferedBytes / 48000.0 + 0.08;
                _playbackActiveUntilUtc = DateTimeOffset.UtcNow.AddSeconds(remainingSec);
                if (_waveOut.PlaybackState != PlaybackState.Playing)
                    _waveOut.Play();
            }
            catch
            {
                try { _waveOut?.Dispose(); } catch { }
                _waveOut = null;
                _playBuffer = null;
            }
        }
    }

    public void StopPlayback()
    {
        lock (_playLock)
        {
            _playbackActiveUntilUtc = DateTimeOffset.MinValue;
            try { _waveOut?.Stop(); } catch { }
            try { _playBuffer?.ClearBuffer(); } catch { }
        }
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
        float level = Math.Clamp(rms * 1.8f, 0f, 1f);
        MicLevelChanged?.Invoke(level);
        // Simple acoustic echo suppression: while AI audio plays on speakers, ignore low speaker bleed
        // but still allow sharp loud voice barge-in (level > 0.42) so the user can interrupt anytime!
        if (IsPlayingOutput && level < 0.42f) return;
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
        lock (_playLock)
        {
            _waveOut?.Dispose();
            _waveOut = null;
        }
    }
}

/// <summary>
/// Real Windows Master Volume control via NAudio CoreAudio (instant, works in background).
/// </summary>
public static class SystemVolumeHelper
{
    public static (bool Ok, int LevelPercent, bool Muted, string Message) Apply(string action, int amount)
    {
        try
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(
                NAudio.CoreAudioApi.DataFlow.Render,
                NAudio.CoreAudioApi.Role.Multimedia);
            var vol = device.AudioEndpointVolume;
            switch (action.Trim().ToLowerInvariant())
            {
                case "up":
                    vol.Mute = false;
                    vol.MasterVolumeLevelScalar = Math.Clamp(vol.MasterVolumeLevelScalar + amount / 100f, 0f, 1f);
                    break;
                case "down":
                    vol.MasterVolumeLevelScalar = Math.Clamp(vol.MasterVolumeLevelScalar - amount / 100f, 0f, 1f);
                    break;
                case "set":
                    vol.Mute = false;
                    vol.MasterVolumeLevelScalar = Math.Clamp(amount / 100f, 0f, 1f);
                    break;
                case "mute":
                    vol.Mute = true;
                    break;
                case "unmute":
                    vol.Mute = false;
                    break;
                default:
                    return (false, 0, false, $"Unsupported volume action '{action}'.");
            }
            int pct = (int)Math.Round(vol.MasterVolumeLevelScalar * 100f);
            string msg = vol.Mute ? "Volume muted." : $"Volume set to {pct} percent.";
            return (true, pct, vol.Mute, msg);
        }
        catch (Exception ex)
        {
            return (false, 0, false, $"Could not change volume: {ex.Message}");
        }
    }
}

/// <summary>
/// Real Windows Master Volume, Laptop Brightness (WMI), and Battery % controls.
/// </summary>
public static class SystemControlsHelper
{
    public static (bool Ok, int Percent, string Message) AdjustBrightness(string action, int amount)
    {
        try
        {
            string act = action.Trim().ToLowerInvariant();
            string script = act switch
            {
                "set" => $"$t = [int]{Math.Clamp(amount, 0, 100)}; (Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightnessMethods).WmiSetBrightness(1, $t); Write-Output $t",
                "up" => $"$c = (Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightness).CurrentBrightness; $t = [Math]::Min(100, $c + {Math.Clamp(amount, 1, 100)}); (Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightnessMethods).WmiSetBrightness(1, $t); Write-Output $t",
                "down" => $"$c = (Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightness).CurrentBrightness; $t = [Math]::Max(0, $c - {Math.Clamp(amount, 1, 100)}); (Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightnessMethods).WmiSetBrightness(1, $t); Write-Output $t",
                _ => ""
            };
            if (string.IsNullOrEmpty(script))
                return (false, 0, $"Unsupported brightness action '{action}'.");

            var psi = new ProcessStartInfo("powershell", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p is null) return (false, 0, "Could not start brightness controller.");
            var output = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(3000);
            if (int.TryParse(output, out var pct))
                return (true, pct, $"Brightness set to {pct} percent.");
            return (false, 0, "Display brightness control is not supported on this monitor.");
        }
        catch (Exception ex)
        {
            return (false, 0, $"Could not change brightness: {ex.Message}");
        }
    }

    public static (bool Ok, int Percent, bool Charging, string Message) GetBatteryStatus()
    {
        try
        {
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                return (true, 100, true, "This computer is running on AC power with no battery.");
            int pct = (int)Math.Clamp(Math.Round(ps.BatteryLifePercent * 100f), 0, 100);
            bool charging = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            return (true, pct, charging, charging ? $"Battery is at {pct} percent and charging." : $"Battery is at {pct} percent.");
        }
        catch (Exception ex)
        {
            return (false, 0, false, $"Could not read battery status: {ex.Message}");
        }
    }
}

/// <summary>
/// Persistent low-latency offline Windows TTS queue (System.Speech via hidden PowerShell worker).
/// Pinned to ONE consistent voice so replies never flip between male and female.
/// </summary>
public sealed class OfflineSpeechService : IDisposable
{
    private readonly object _lock = new();
    private Process? _proc;
    private bool _disposed;
    private bool _loggedNoTeluguVoice;
    private bool _spokenNoOfflineTeluguHint;
    private DateTimeOffset _speechBusyUntilUtc = DateTimeOffset.MinValue;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _onlineQueue = new();
    private bool _onlinePumpRunning;
#if !NEXPILOT_LOCAL_ONLY
    private static readonly HttpClient TtsHttp = new() { Timeout = TimeSpan.FromSeconds(5) };
    private CancellationTokenSource? _onlineTtsCts;
    private WaveOutEvent? _onlineWaveOut;
#endif
    public bool AllowOnlineTtsFallback { get; set; } = true;
    public bool IsSpeaking
    {
        get
        {
            if (DateTimeOffset.UtcNow < _speechBusyUntilUtc) return true;
#if !NEXPILOT_LOCAL_ONLY
            lock (_lock)
            {
                if (_onlineWaveOut?.PlaybackState == PlaybackState.Playing || _onlinePumpRunning)
                    return true;
            }
#endif
            return false;
        }
    }

    public static bool HasTeluguScript(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (char ch in text)
        {
            if (ch is >= '\u0C00' and <= '\u0C7F') return true;
        }
        return false;
    }

    /// <summary>
    /// Speaks a single reply immediately, cancelling any previous speech.
    /// </summary>
    public void Speak(string text) => SpeakInternal(text, interruptPrevious: true);

    /// <summary>
    /// Queues one completed sentence during streaming so speech starts on sentence 1
    /// while later sentences play cleanly back-to-back without cutting each other off.
    /// </summary>
    public void EnqueueSentence(string sentence) => SpeakInternal(sentence, interruptPrevious: false);

    private void SpeakInternal(string text, bool interruptPrevious)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text)) return;
        var clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (clean.Length > 420) clean = clean[..420];

        bool hasTe = HasTeluguScript(clean);
        if (hasTe && !_loggedNoTeluguVoice)
        {
            _loggedNoTeluguVoice = true;
            AppLogger.Info("TTS", "Telugu reply detected — using neural online Telugu TTS when connected, or local Windows Telugu voice when offline.");
        }

        // Rough duration estimate (~75 ms per char, minimum 900 ms) for barge-in tracking when SAPI runs in worker.
        var estDuration = TimeSpan.FromMilliseconds(Math.Clamp(clean.Length * 75, 900, 12000));
        var now = DateTimeOffset.UtcNow;
        _speechBusyUntilUtc = interruptPrevious || _speechBusyUntilUtc < now
            ? now + estDuration
            : _speechBusyUntilUtc + estDuration;

#if !NEXPILOT_LOCAL_ONLY
        if (hasTe && AllowOnlineTtsFallback && OfflinePolicy.HasActiveNetwork())
        {
            if (interruptPrevious)
            {
                CancelOnlineTts();
                StopSapiOnly();
            }
            _onlineQueue.Enqueue(clean);
            StartOnlinePumpIfNeeded();
            return;
        }
#endif

        if (hasTe)
        {
            if (!_spokenNoOfflineTeluguHint)
            {
                _spokenNoOfflineTeluguHint = true;
                SpeakViaSapiLocked("Telugu voice pack is not installed for offline audio.", interruptPrevious);
            }
            return;
        }

        SpeakViaSapiLocked(clean, interruptPrevious);
    }

    private void SpeakViaSapiLocked(string line, bool interruptPrevious)
    {
        lock (_lock)
        {
            if (_disposed) return;
            try
            {
                EnsureWorkerLocked();
                var payload = interruptPrevious ? line : "__QUEUE__:" + line;
                _proc?.StandardInput.WriteLine(payload);
                _proc?.StandardInput.Flush();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("TTS", $"Offline TTS write failed: {ex.Message}");
                ResetWorkerLocked();
            }
        }
    }

#if !NEXPILOT_LOCAL_ONLY
    private void StartOnlinePumpIfNeeded()
    {
        CancellationToken token;
        lock (_lock)
        {
            if (_disposed || _onlinePumpRunning) return;
            _onlinePumpRunning = true;
            _onlineTtsCts ??= new CancellationTokenSource();
            token = _onlineTtsCts.Token;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested && _onlineQueue.TryDequeue(out var next))
                {
                    await PlayOnlineTeluguTtsAsync(next, token);
                }
            }
            finally
            {
                lock (_lock)
                {
                    _onlinePumpRunning = false;
                }
                if (!_disposed && !_onlineQueue.IsEmpty)
                    StartOnlinePumpIfNeeded();
            }
        }, token);
    }

    private async Task PlayOnlineTeluguTtsAsync(string text, CancellationToken ct)
    {
        var chunks = SplitTtsChunks(text, 180);
        try
        {
            foreach (var chunk in chunks)
            {
                ct.ThrowIfCancellationRequested();
                var url = $"https://translate.googleapis.com/translate_tts?ie=UTF-8&tl=te&client=tw-ob&q={Uri.EscapeDataString(chunk)}";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NexPilot/18.5");
                using var resp = await TtsHttp.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    AppLogger.Warn("TTS", $"Online Telugu TTS returned HTTP {(int)resp.StatusCode}");
                    return;
                }
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                if (bytes.Length < 100) return;

                using var ms = new MemoryStream(bytes);
                using var reader = new Mp3FileReader(ms);
                using var waveOut = new WaveOutEvent();
                lock (_lock)
                {
                    if (_disposed || ct.IsCancellationRequested) return;
                    _onlineWaveOut = waveOut;
                }
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                waveOut.PlaybackStopped += (_, _) => tcs.TrySetResult(true);
                waveOut.Init(reader);
                waveOut.Play();
                using (ct.Register(() => { try { waveOut.Stop(); } catch { } tcs.TrySetResult(false); }))
                {
                    await tcs.Task;
                }
                lock (_lock)
                {
                    if (ReferenceEquals(_onlineWaveOut, waveOut)) _onlineWaveOut = null;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppLogger.Warn("TTS", $"Online Telugu TTS failed: {ex.Message}");
        }
    }

    private static List<string> SplitTtsChunks(string text, int maxLen)
    {
        var list = new List<string>();
        var rem = text.Trim();
        while (rem.Length > maxLen)
        {
            int cut = rem.LastIndexOfAny(['.', '!', '?', ',', '।', ' '], maxLen);
            if (cut < 40) cut = maxLen;
            list.Add(rem[..cut].Trim());
            rem = rem[cut..].Trim();
        }
        if (rem.Length > 0) list.Add(rem);
        return list;
    }

    private void CancelOnlineTts()
    {
        while (_onlineQueue.TryDequeue(out _)) { }
        CancellationTokenSource? oldCts;
        WaveOutEvent? oldWave;
        lock (_lock)
        {
            _onlinePumpRunning = false;
            oldCts = _onlineTtsCts;
            _onlineTtsCts = null;
            oldWave = _onlineWaveOut;
            _onlineWaveOut = null;
        }
        try { oldCts?.Cancel(); } catch { }
        try { oldWave?.Stop(); } catch { }
        try { oldCts?.Dispose(); } catch { }
    }
#endif

    public void WarmUpAsync()
    {
        _ = Task.Run(() =>
        {
            lock (_lock)
            {
                if (_disposed) return;
                try { EnsureWorkerLocked(); } catch { }
            }
        });
    }

    public void Stop()
    {
        _speechBusyUntilUtc = DateTimeOffset.MinValue;
#if !NEXPILOT_LOCAL_ONLY
        CancelOnlineTts();
#endif
        StopSapiOnly();
    }

    private void StopSapiOnly()
    {
        lock (_lock)
        {
            if (_proc is { HasExited: false })
            {
                try
                {
                    // Cancel current speech WITHOUT killing the PowerShell worker (avoids 1.5s cold start!)
                    _proc.StandardInput.WriteLine("__STOP__");
                    _proc.StandardInput.Flush();
                    return;
                }
                catch { }
            }
            ResetWorkerLocked();
        }
    }

    private void EnsureWorkerLocked()
    {
        if (_proc is { HasExited: false }) return;
        ResetWorkerLocked();
        var script =
            "[Console]::InputEncoding = [System.Text.Encoding]::UTF8; " +
            "Add-Type -AssemblyName System.Speech; " +
            "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
            "$teVoice = $null; " +
            "try { $teVoice = $s.GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Culture.Name -like 'te*' } | Select-Object -First 1 } catch {}; " +
            "$enVoice = $null; " +
            "try { $enVoice = $s.GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Gender -eq 'Female' -and $_.VoiceInfo.Culture.Name -like 'en*' } | Select-Object -First 1 } catch {}; " +
            "if ($enVoice) { try { $s.SelectVoice($enVoice.VoiceInfo.Name) } catch {} } else { try { $s.SelectVoiceByHints([System.Speech.Synthesis.VoiceGender]::Female) } catch {} }; " +
            "$s.Volume = 100; $s.Rate = 2; " +
            "while ($null -ne ($line = [Console]::In.ReadLine())) { " +
            "if ($line -eq '__STOP__') { $s.SpeakAsyncCancelAll() } " +
            "elseif ($line.StartsWith('__QUEUE__:')) { " +
            "$txt = $line.Substring(10); " +
            "if ($txt.Length -gt 0) { " +
            "if ($txt -match '[\\u0C00-\\u0C7F]') { " +
            "if ($teVoice) { try { $s.SelectVoice($teVoice.VoiceInfo.Name); [void]$s.SpeakAsync($txt) } catch {} } " +
            "} else { " +
            "if ($enVoice) { try { $s.SelectVoice($enVoice.VoiceInfo.Name) } catch {} }; try { [void]$s.SpeakAsync($txt) } catch {} " +
            "} } } " +
            "elseif ($line.Length -gt 0) { " +
            "$s.SpeakAsyncCancelAll(); " +
            "if ($line -match '[\\u0C00-\\u0C7F]') { " +
            "if ($teVoice) { try { $s.SelectVoice($teVoice.VoiceInfo.Name); [void]$s.SpeakAsync($line) } catch {} } " +
            "} else { " +
            "if ($enVoice) { try { $s.SelectVoice($enVoice.VoiceInfo.Name) } catch {} }; try { [void]$s.SpeakAsync($line) } catch {} " +
            "} } }";
        var psi = new ProcessStartInfo("powershell", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };
        _proc = Process.Start(psi);
    }

    private void ResetWorkerLocked()
    {
        try
        {
            if (_proc is { HasExited: false })
                _proc.Kill(entireProcessTree: true);
        }
        catch { }
        try { _proc?.Dispose(); } catch { }
        _proc = null;
    }

    public void Dispose()
    {
        _disposed = true;
#if !NEXPILOT_LOCAL_ONLY
        CancelOnlineTts();
#endif
        lock (_lock) ResetWorkerLocked();
    }
}
