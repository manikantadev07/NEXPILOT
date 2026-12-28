namespace NexPilot.Core;

public sealed record OfflineUtteranceEvent(
    byte[] Pcm16Mono16k,
    double DurationSec,
    float PeakLevel,
    bool Clipped,
    DateTimeOffset FinalizedAtUtc
);

/// <summary>
/// Bounded in-memory 16 kHz mono PCM16 ring buffer with energy VAD, short pre-roll,
/// configurable end-of-speech silence, max utterance length, clipping detection,
/// wake-phrase matching ("Hey NexPilot" / "హే నెక్స్ పైలట్"), and transcript deduplication.
/// NEVER writes raw microphone audio to disk!
/// </summary>
public sealed class OfflineVoiceBuffer
{
    public const int SampleRate = 16000;
    public const int BytesPerSecond = SampleRate * 2; // 16-bit mono

    private readonly object _gate = new();
    private readonly Queue<byte[]> _preRoll = new();
    private readonly MemoryStream _active = new();
    private readonly int _preRollMaxBytes;
    private readonly int _maxUtteranceBytes;
    private readonly int _silenceFramesToFinalize;
    private readonly float _energyThreshold;

    private bool _inSpeech;
    private int _silenceFrames;
    private float _peak;
    private bool _clipped;
    private string? _lastTranscriptNorm;
    private DateTimeOffset _lastTranscriptAtUtc = DateTimeOffset.MinValue;

    public bool IsInSpeech { get { lock (_gate) return _inSpeech; } }
    public bool LastUtteranceClipped { get { lock (_gate) return _clipped; } }

    public OfflineVoiceBuffer(
        double preRollSec = 0.4,
        double maxUtteranceSec = 20.0,
        double endSilenceSec = 0.9,
        float energyThreshold = 0.018f)
    {
        _preRollMaxBytes = (int)(preRollSec * BytesPerSecond);
        _maxUtteranceBytes = (int)(maxUtteranceSec * BytesPerSecond);
        _silenceFramesToFinalize = Math.Max(3, (int)Math.Ceiling(endSilenceSec / 0.04)); // 40ms NAudio chunks
        _energyThreshold = Math.Clamp(energyThreshold, 0.004f, 0.25f);
    }

    public OfflineUtteranceEvent? PushChunk(byte[] pcm16, bool assistantSpeaking)
    {
        if (pcm16 is null || pcm16.Length < 2) return null;

        // Avoid feeding assistant's own TTS reply back as a user command!
        if (assistantSpeaking)
        {
            Reset();
            return null;
        }

        ComputeLevels(pcm16, out var rms, out var peak, out var clipped);
        bool voiced = rms >= _energyThreshold;

        lock (_gate)
        {
            if (!_inSpeech)
            {
                _preRoll.Enqueue(pcm16);
                while (TotalQueueBytes(_preRoll) > _preRollMaxBytes && _preRoll.Count > 1)
                    _preRoll.Dequeue();

                if (!voiced) return null;

                _inSpeech = true;
                _silenceFrames = 0;
                _peak = peak;
                _clipped = clipped;
                _active.SetLength(0);
                while (_preRoll.Count > 0)
                {
                    var pr = _preRoll.Dequeue();
                    _active.Write(pr, 0, pr.Length);
                }
                return null;
            }

            if (_active.Length + pcm16.Length <= _maxUtteranceBytes)
                _active.Write(pcm16, 0, pcm16.Length);
            if (peak > _peak) _peak = peak;
            if (clipped) _clipped = true;

            if (voiced) _silenceFrames = 0;
            else _silenceFrames++;

            if (_silenceFrames >= _silenceFramesToFinalize || _active.Length >= _maxUtteranceBytes)
            {
                var bytes = _active.ToArray();
                double dur = (double)bytes.Length / BytesPerSecond;
                var ev = new OfflineUtteranceEvent(bytes, dur, _peak, _clipped, DateTimeOffset.UtcNow);
                _inSpeech = false;
                _silenceFrames = 0;
                _active.SetLength(0);
                return dur >= 0.25 ? ev : null;
            }
            return null;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _inSpeech = false;
            _silenceFrames = 0;
            _preRoll.Clear();
            _active.SetLength(0);
            _peak = 0;
            _clipped = false;
        }
    }

    public bool ShouldDeduplicateTranscript(string? transcript, DateTimeOffset nowUtc, double windowSec = 3.0)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return true;
        var norm = System.Text.RegularExpressions.Regex.Replace(transcript.Trim().ToLowerInvariant(), @"\s+", " ");
        lock (_gate)
        {
            if (norm == _lastTranscriptNorm && (nowUtc - _lastTranscriptAtUtc).TotalSeconds < windowSec)
                return true;
            _lastTranscriptNorm = norm;
            _lastTranscriptAtUtc = nowUtc;
            return false;
        }
    }

    public static (bool Matched, string Remainder) CheckWakePhrase(string? transcript)
    {
        var raw = (transcript ?? "").Trim();
        var patterns = new[] { "hey nexpilot", "hey next pilot", "హే నెక్స్ పైలట్", "హే నెక్స్‌పైలట్" };
        foreach (var p in patterns)
        {
            int idx = raw.IndexOf(p, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var rem = raw[(idx + p.Length)..].Trim(' ', ',', '.', '!', ':');
                return (true, rem);
            }
        }
        return (false, raw);
    }

    private static int TotalQueueBytes(Queue<byte[]> q)
    {
        int sum = 0;
        foreach (var b in q) sum += b.Length;
        return sum;
    }

    private static void ComputeLevels(byte[] pcm16, out float rms, out float peak, out bool clipped)
    {
        int count = pcm16.Length / 2;
        if (count == 0) { rms = 0; peak = 0; clipped = false; return; }
        double sq = 0;
        int maxAbs = 0;
        for (int i = 0; i + 1 < pcm16.Length; i += 2)
        {
            short s = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            int a = Math.Abs((int)s);
            if (a > maxAbs) maxAbs = a;
            double f = s / 32768.0;
            sq += f * f;
        }
        rms = (float)Math.Sqrt(sq / count);
        peak = maxAbs / 32768f;
        clipped = maxAbs >= 32400;
    }
}
