using System.Text;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

/// <summary>
/// Incremental streaming sentence splitter for voice-first replies.
/// Accumulates streamed LLM tokens and emits each complete natural sentence the moment
/// its terminator arrives (so TTS starts speaking while the model is still generating).
/// Automatically suppresses JSON action lines and strips markdown clutter so replies
/// sound clean and natural in Telugu and English.
/// </summary>
public sealed class SentenceStreamSplitter
{
    private static readonly HashSet<string> CommonAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "prof", "st", "vs", "etc", "eg", "ie", "e.g", "i.e", "no", "vol"
    };

    private readonly StringBuilder _buffer = new();
    private readonly int _maxSpeechLength;

    public SentenceStreamSplitter(int maxSpeechLength = 220)
    {
        _maxSpeechLength = Math.Clamp(maxSpeechLength, 60, 480);
    }

    public IReadOnlyList<string> Push(string? delta)
    {
        if (string.IsNullOrEmpty(delta)) return Array.Empty<string>();
        _buffer.Append(delta);
        return ExtractCompleteSentences(flush: false);
    }

    public IReadOnlyList<string> Flush() => ExtractCompleteSentences(flush: true);

    public void Reset() => _buffer.Clear();

    private IReadOnlyList<string> ExtractCompleteSentences(bool flush)
    {
        var results = new List<string>();
        while (_buffer.Length > 0)
        {
            var cur = _buffer.ToString();

            // Skip complete or in-progress JSON action lines so raw {"action":...} is never spoken aloud.
            var trimmedStart = cur.TrimStart();
            if (trimmedStart.StartsWith('{'))
            {
                int nl = cur.IndexOf('\n');
                if (nl >= 0)
                {
                    _buffer.Remove(0, nl + 1);
                    continue;
                }
                if (flush)
                {
                    _buffer.Clear();
                }
                break;
            }

            int cutIdx = FindSentenceBoundary(cur);
            if (cutIdx < 0)
            {
                // Keep long run-on replies speaking promptly at a clause/space boundary.
                if (cur.Length >= _maxSpeechLength)
                {
                    int softCut = cur.LastIndexOfAny([',', ';', ':', ' '], Math.Min(cur.Length - 1, _maxSpeechLength));
                    if (softCut >= 40)
                    {
                        var piece = CleanForSpeech(cur[..softCut]);
                        _buffer.Remove(0, softCut + 1);
                        if (!string.IsNullOrWhiteSpace(piece)) results.Add(piece);
                        continue;
                    }
                }
                if (flush)
                {
                    var tail = CleanForSpeech(cur);
                    _buffer.Clear();
                    if (!string.IsNullOrWhiteSpace(tail)) results.Add(tail);
                }
                break;
            }

            var rawSentence = cur[..(cutIdx + 1)];
            _buffer.Remove(0, cutIdx + 1);
            var clean = CleanForSpeech(rawSentence);
            if (!string.IsNullOrWhiteSpace(clean))
                results.Add(clean);
        }

        return results;
    }

    private static int FindSentenceBoundary(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\n')
                return i;

            if (ch is '.' or '!' or '?' or '।' or '॥')
            {
                // Avoid splitting inside numbers (18.9), ellipses (...), or mid-token URLs (ollama.com)
                if (ch == '.')
                {
                    bool prevDigit = i > 0 && char.IsDigit(text[i - 1]);
                    bool nextDigit = i + 1 < text.Length && char.IsDigit(text[i + 1]);
                    if (prevDigit && nextDigit) continue;
                    if (i + 1 < text.Length && text[i + 1] == '.') continue;
                    if (i > 0 && text[i - 1] == '.') continue;

                    // Wait until whitespace/EOF confirms the sentence actually ended (skips foo.com, v18.9)
                    if (i + 1 >= text.Length) return -1;
                    if (!char.IsWhiteSpace(text[i + 1])) continue;

                    // Skip short common abbreviations ("Dr. Smith", "Mr. Rao")
                    int wordStart = i - 1;
                    while (wordStart >= 0 && (char.IsLetter(text[wordStart]) || text[wordStart] == '.'))
                        wordStart--;
                    var prevWord = text[(wordStart + 1)..i];
                    if (CommonAbbreviations.Contains(prevWord)) continue;
                }
                else if (i + 1 >= text.Length)
                {
                    // For ! ? । wait for space/newline only if tiny, else emit immediately for snappier speech!
                    return i >= 3 ? i : -1;
                }
                else if (!char.IsWhiteSpace(text[i + 1]) && text[i + 1] is not ('"' or '\'' or ')'))
                {
                    continue;
                }

                // Require a meaningful chunk so lone punctuation never gets queued.
                if (i >= 2)
                    return i;
            }
        }
        return -1;
    }

    public static string CleanForSpeech(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        // Drop JSON lines or fenced code blocks
        if (s.StartsWith('{') || s.StartsWith("```", StringComparison.Ordinal)) return "";
        s = Regex.Replace(s, @"`([^`]*)`", "$1");
        s = Regex.Replace(s, @"\*\*([^*]+)\*\*", "$1");
        s = Regex.Replace(s, @"^\s*[-*•#]+\s*", "");
        s = s.Replace("\r", " ").Replace("\n", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        if (s.Length < 2) return "";
        return s.Length <= 320 ? s : s[..320].TrimEnd();
    }
}
