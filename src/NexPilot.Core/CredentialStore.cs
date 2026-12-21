using System.Runtime.InteropServices;
using System.Text;

namespace NexPilot.Core;

public interface ICredentialStore
{
    string? Read(string target);
    void Write(string target, string secret);
    void Delete(string target);
}

/// <summary>
/// Stores secrets in Windows Credential Manager (e.g., NexPilot/Gemini, NexPilot/GmailOAuth).
/// Falls back to dev-only GEMINI_API_KEY env var ONLY for reading Gemini key when none is saved.
/// Never logs or prints secret values.
/// </summary>
public sealed class WindowsCredentialStore : ICredentialStore
{
    public const string GeminiTarget = "NexPilot/Gemini";
    public const string OpenAiTarget = "NexPilot/OpenAI";
    public const string AnthropicTarget = "NexPilot/Anthropic";
    public const string OpenRouterTarget = "NexPilot/OpenRouter";
    public const string GroqTarget = "NexPilot/Groq";
    public const string DeepSeekTarget = "NexPilot/DeepSeek";
    public const string OllamaTarget = "NexPilot/Ollama";
    public const string CustomAiTarget = "NexPilot/CustomAi";
    public const string ProxyTokenTarget = "NexPilot/ProxyToken";
    public const string SupabaseAnonKeyTarget = "NexPilot/SupabaseAnonKey";
    public const string SupabaseSessionTarget = "NexPilot/SupabaseSession";
    public const string GmailTokenTarget = "NexPilot/GmailOAuth";
    public const string GmailClientSecretTarget = "NexPilot/GmailClientSecret";

    private static readonly Dictionary<string, string[]> EnvFallbacks = new(StringComparer.OrdinalIgnoreCase)
    {
        [GeminiTarget] = ["GEMINI_API_KEY", "GOOGLE_API_KEY"],
        [OpenAiTarget] = ["OPENAI_API_KEY"],
        [AnthropicTarget] = ["ANTHROPIC_API_KEY", "CLAUDE_API_KEY"],
        [OpenRouterTarget] = ["OPENROUTER_API_KEY"],
        [GroqTarget] = ["GROQ_API_KEY"],
        [DeepSeekTarget] = ["DEEPSEEK_API_KEY"],
        [OllamaTarget] = ["OLLAMA_API_KEY"],
        [CustomAiTarget] = ["OPENAI_COMPATIBLE_API_KEY"],
        [SupabaseAnonKeyTarget] = ["SUPABASE_ANON_KEY"]
    };

    private static string? ReadEnvFallback(string target)
    {
        if (!EnvFallbacks.TryGetValue(target, out var names)) return null;
        foreach (var name in names)
        {
            var val = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(val)) return val.Trim();
        }
        return null;
    }

    private const uint CRED_TYPE_GENERIC = 1;
    private const uint CRED_PERSIST_LOCAL_MACHINE = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW([In] ref CREDENTIAL userCredential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, int reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);

    public string? Read(string target)
    {
        if (!OperatingSystem.IsWindows())
            return ReadEnvFallback(target);

        if (CredReadW(target, CRED_TYPE_GENERIC, 0, out var credPtr))
        {
            try
            {
                var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
                if (cred.CredentialBlob != IntPtr.Zero && cred.CredentialBlobSize > 0)
                {
                    var bytes = new byte[cred.CredentialBlobSize];
                    Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                    var value = Encoding.UTF8.GetString(bytes).Trim();
                    return string.IsNullOrEmpty(value) ? null : value;
                }
            }
            finally
            {
                CredFree(credPtr);
            }
        }

        return ReadEnvFallback(target);
    }

    public void Write(string target, string secret)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows Credential Manager requires Windows.");

        var bytes = Encoding.UTF8.GetBytes(secret.Trim());
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var cred = new CREDENTIAL
            {
                Type = CRED_TYPE_GENERIC,
                TargetName = target,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CRED_PERSIST_LOCAL_MACHINE,
                UserName = "NexPilot"
            };
            if (!CredWriteW(ref cred, 0))
                throw new InvalidOperationException($"Failed to save credential (Win32 error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Array.Clear(bytes, 0, bytes.Length);
            Marshal.FreeHGlobal(blob);
        }
    }

    public void Delete(string target)
    {
        if (!OperatingSystem.IsWindows()) return;
        CredDeleteW(target, CRED_TYPE_GENERIC, 0);
    }
}
