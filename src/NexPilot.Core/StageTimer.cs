using System.Diagnostics;
using System.Text;

namespace NexPilot.Core;

public sealed record StageTimingRecord(
    string CommandPreview,
    string Route, // local_rule | ollama_stream | cloud_fallback
    long VoiceInputMs,
    long IntentDetectionMs,
    long ModelCallMs,
    long FirstTokenMs,
    long ActionExecutionMs,
    long TotalMs,
    DateTimeOffset RecordedUtc
);

/// <summary>
/// Thread-safe per-stage latency tracker for NexPilot commands.
/// Tracks: voice_input, intent_detection, model_call, first_token, action_execution, and total time.
/// Logs one compact line per command to AppLogger and prints a slowest-step summary report.
/// Target: first visible reaction &lt;= 1000 ms, most commands finished within 1000-5000 ms.
/// </summary>
public sealed class StageTimer
{
    private const int MaxHistory = 50;
    private readonly object _gate = new();
    private readonly Queue<StageTimingRecord> _history = new();

    public CommandTrace StartTrace(string command, long voiceInputMs = 0) => new(this, command, voiceInputMs);

    public void Record(StageTimingRecord record)
    {
        lock (_gate)
        {
            while (_history.Count >= MaxHistory)
                _history.Dequeue();
            _history.Enqueue(record);
        }

        AppLogger.Info("Perf",
            $"route={record.Route} voice={record.VoiceInputMs}ms intent={record.IntentDetectionMs}ms " +
            $"model={record.ModelCallMs}ms firstTok={record.FirstTokenMs}ms action={record.ActionExecutionMs}ms " +
            $"total={record.TotalMs}ms cmd='{Truncate(record.CommandPreview, 42)}'");
    }

    public IReadOnlyList<StageTimingRecord> GetSnapshot()
    {
        lock (_gate)
            return _history.ToArray();
    }

    public string BuildSummaryReport()
    {
        var items = GetSnapshot();
        if (items.Count == 0)
            return "No command timings recorded yet.";

        var stages = new (string Name, long[] Values)[]
        {
            ("voice_input", items.Select(x => x.VoiceInputMs).ToArray()),
            ("intent_detection", items.Select(x => x.IntentDetectionMs).ToArray()),
            ("model_call", items.Select(x => x.ModelCallMs).ToArray()),
            ("first_token", items.Select(x => x.FirstTokenMs).ToArray()),
            ("action_execution", items.Select(x => x.ActionExecutionMs).ToArray()),
            ("total", items.Select(x => x.TotalMs).ToArray())
        };

        var sb = new StringBuilder();
        sb.AppendLine($"NexPilot Timing Report ({items.Count} commands)");
        sb.AppendLine("Stage | Avg (ms) | P95 (ms) | Max (ms)");
        sb.AppendLine("---|---|---|---");

        string slowestName = "intent_detection";
        double slowestAvg = -1;
        foreach (var (name, vals) in stages)
        {
            double avg = vals.Average();
            long p95 = Percentile(vals, 0.95);
            long max = vals.Max();
            sb.AppendLine($"{name} | {avg:0.0} | {p95} | {max}");
            if (name != "total" && avg > slowestAvg)
            {
                slowestAvg = avg;
                slowestName = name;
            }
        }

        double within5s = items.Count(x => x.TotalMs <= 5000) * 100.0 / items.Count;
        double fastFirst = items.Count(x => (x.FirstTokenMs > 0 ? x.FirstTokenMs : x.TotalMs) <= 1000) * 100.0 / items.Count;
        sb.AppendLine($"Slowest stage: {slowestName} (avg {slowestAvg:0.0} ms)");
        sb.AppendLine($"Targets: <=1s first reaction: {fastFirst:0}% | <=5s total: {within5s:0}%");
        return sb.ToString().TrimEnd();
    }

    private static long Percentile(long[] values, double p)
    {
        if (values.Length == 0) return 0;
        var sorted = (long[])values.Clone();
        Array.Sort(sorted);
        int idx = (int)Math.Clamp(Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1);
        return sorted[idx];
    }

    private static string Truncate(string? s, int max)
    {
        var clean = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length <= max ? clean : clean[..max] + "...";
    }

    public sealed class CommandTrace
    {
        private readonly StageTimer _owner;
        private readonly string _command;
        private readonly Stopwatch _totalSw = Stopwatch.StartNew();
        private readonly long _voiceMs;
        private long _intentMs;
        private long _modelMs;
        private long _firstTokenMs;
        private long _actionMs;
        private string _route = "unknown";
        private bool _completed;

        internal CommandTrace(StageTimer owner, string command, long voiceInputMs)
        {
            _owner = owner;
            _command = command;
            _voiceMs = Math.Max(0, voiceInputMs);
        }

        public void SetRoute(string route) => _route = route;
        public void MarkIntentMs(long ms) => _intentMs = Math.Max(0, ms);
        public void MarkModelMs(long ms) => _modelMs = Math.Max(0, ms);
        public void MarkFirstToken()
        {
            if (_firstTokenMs == 0)
                _firstTokenMs = Math.Max(1, _totalSw.ElapsedMilliseconds);
        }
        public void AddActionMs(long ms) => _actionMs += Math.Max(0, ms);

        public StageTimingRecord Complete()
        {
            _totalSw.Stop();
            var rec = new StageTimingRecord(
                _command,
                _route,
                _voiceMs,
                _intentMs,
                _modelMs,
                _firstTokenMs,
                _actionMs,
                _totalSw.ElapsedMilliseconds + _voiceMs,
                DateTimeOffset.UtcNow);
            if (!_completed)
            {
                _completed = true;
                _owner.Record(rec);
            }
            return rec;
        }
    }
}
