using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace NexPilot.Core;

public interface ICredentialStore
{
    string? Read(string target);
    void Write(string target, string secret);
    void Delete(string target);
}

public sealed record CredentialDiagnosticResult(bool Ok, int Win32Error, string Backend, string Detail);

/// <summary>
/// Stores per-user local secrets (e.g., Supabase session token, Gmail OAuth token) securely in
/// Windows Credential Manager (advapi32 CredWriteW/CredReadW/CredDeleteW).
/// Automatically falls back to Windows DPAPI (crypt32 CryptProtectData, CurrentUser scope) when
/// Credential Manager returns Access Denied (Win32 error 5) in restricted user environments.
/// Administrator-managed AI provider API keys are NEVER stored here — only in Supabase Edge Function Secrets.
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
    public const string CustomVaultPrefix = "NexPilot/Vault/";
    public const string ProxyTokenTarget = "NexPilot/ProxyToken";
    public const string FirebaseApiKeyTarget = "NexPilot/FirebaseApiKey";
    public const string FirebaseSessionTarget = "NexPilot/FirebaseSession";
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
        [FirebaseApiKeyTarget] = ["FIREBASE_WEB_API_KEY", "FIREBASE_API_KEY"],
        [SupabaseAnonKeyTarget] = ["SUPABASE_ANON_KEY"]
    };

    private const uint CRED_TYPE_GENERIC = 1;
    private const uint CRED_PERSIST_LOCAL_MACHINE = 2;
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    private readonly string _dpapiDir;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, (string? Value, DateTimeOffset ExpiresAtUtc)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan PositiveCacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromSeconds(30);

    public WindowsCredentialStore(string? dpapiDirectory = null)
    {
        _dpapiDir = dpapiDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NexPilot",
            "secure_store");
    }

    public void InvalidateCache(string? target = null)
    {
        lock (_cacheLock)
        {
            if (target is null) _cache.Clear();
            else _cache.Remove(target);
        }
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW([In] ref CREDENTIAL userCredential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, int reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public string? Read(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var now = DateTimeOffset.UtcNow;
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(target, out var hit) && now < hit.ExpiresAtUtc)
                return hit.Value;
        }

        string? result = ReadUncached(target);
        lock (_cacheLock)
        {
            _cache[target] = (result, now.Add(result is not null ? PositiveCacheTtl : NegativeCacheTtl));
        }
        return result;
    }

    private string? ReadUncached(string target)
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

        // Check DPAPI encrypted local fallback (CurrentUser scope)
        var dpapiVal = ReadDpapi(target);
        if (!string.IsNullOrEmpty(dpapiVal)) return dpapiVal;

        return ReadEnvFallback(target);
    }

    public void Write(string target, string secret)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows Credential Manager requires Windows.");

        var credErr = WriteCredentialManagerRaw(target, secret);
        if (credErr == 0)
        {
            DeleteDpapi(target); // Keep single authoritative copy
            lock (_cacheLock) _cache[target] = (secret.Trim(), DateTimeOffset.UtcNow.Add(PositiveCacheTtl));
            return;
        }

        // Fall back safely to Windows DPAPI (CurrentUser scope) when Credential Manager denies access (e.g., error 5)
        var dpapiErr = WriteDpapi(target, secret);
        if (dpapiErr == 0)
        {
            lock (_cacheLock) _cache[target] = (secret.Trim(), DateTimeOffset.UtcNow.Add(PositiveCacheTtl));
            return;
        }

        throw new InvalidOperationException(
            $"Failed to save credential (Credential Manager Win32 error {credErr}; DPAPI Win32 error {dpapiErr}).");
    }

    public void Delete(string target)
    {
        if (!OperatingSystem.IsWindows()) return;
        CredDeleteW(target, CRED_TYPE_GENERIC, 0);
        DeleteDpapi(target);
        InvalidateCache(target);
    }

    public CredentialDiagnosticResult TestCredentialManagerOnly(string target, string testValue)
    {
        if (!OperatingSystem.IsWindows())
            return new CredentialDiagnosticResult(false, -1, "CredMan", "Not running on Windows.");
        int wErr = WriteCredentialManagerRaw(target, testValue);
        if (wErr != 0)
            return new CredentialDiagnosticResult(false, wErr, "CredMan", $"CredWriteW failed with Win32 error {wErr}.");
        try
        {
            if (!CredReadW(target, CRED_TYPE_GENERIC, 0, out var ptr))
                return new CredentialDiagnosticResult(false, Marshal.GetLastWin32Error(), "CredMan", "CredReadW failed.");
            try
            {
                var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
                var bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                var read = Encoding.UTF8.GetString(bytes).Trim();
                return new CredentialDiagnosticResult(read == testValue, 0, "CredMan",
                    read == testValue ? "CredWriteW/CredReadW/CredDeleteW succeeded." : "Read value mismatch.");
            }
            finally { CredFree(ptr); }
        }
        finally
        {
            CredDeleteW(target, CRED_TYPE_GENERIC, 0);
        }
    }

    public CredentialDiagnosticResult TestDpapiOnly(string target, string testValue)
    {
        if (!OperatingSystem.IsWindows())
            return new CredentialDiagnosticResult(false, -1, "DPAPI", "Not running on Windows.");
        try
        {
            int wErr = WriteDpapi(target, testValue);
            if (wErr != 0)
                return new CredentialDiagnosticResult(false, wErr, "DPAPI", $"CryptProtectData failed with Win32 error {wErr}.");
            var read = ReadDpapi(target);
            return new CredentialDiagnosticResult(read == testValue, 0, "DPAPI",
                read == testValue ? "DPAPI CurrentUser protect/unprotect/cleanup succeeded." : "Read value mismatch.");
        }
        finally
        {
            DeleteDpapi(target);
        }
    }

    private static int WriteCredentialManagerRaw(string target, string secret)
    {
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
            return CredWriteW(ref cred, 0) ? 0 : Marshal.GetLastWin32Error();
        }
        finally
        {
            Array.Clear(bytes, 0, bytes.Length);
            Marshal.FreeHGlobal(blob);
        }
    }

    private string DpapiPathFor(string target)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target)))[..24].ToLowerInvariant();
        return Path.Combine(_dpapiDir, $"{hash}.bin");
    }

    private int WriteDpapi(string target, string secret)
    {
        var plain = Encoding.UTF8.GetBytes(secret.Trim());
        var inPtr = Marshal.AllocHGlobal(plain.Length);
        DATA_BLOB outBlob = default;
        try
        {
            Marshal.Copy(plain, 0, inPtr, plain.Length);
            var inBlob = new DATA_BLOB { cbData = plain.Length, pbData = inPtr };
            if (!CryptProtectData(ref inBlob, "NexPilot", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                return Marshal.GetLastWin32Error();

            var cipher = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, cipher, 0, cipher.Length);
            Directory.CreateDirectory(_dpapiDir);
            var path = DpapiPathFor(target);
            File.WriteAllBytes(path, cipher);
            return 0;
        }
        catch
        {
            return -1;
        }
        finally
        {
            Array.Clear(plain, 0, plain.Length);
            Marshal.FreeHGlobal(inPtr);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private string? ReadDpapi(string target)
    {
        var path = DpapiPathFor(target);
        if (!File.Exists(path)) return null;
        byte[] cipher;
        try { cipher = File.ReadAllBytes(path); } catch { return null; }
        if (cipher.Length == 0) return null;

        var inPtr = Marshal.AllocHGlobal(cipher.Length);
        DATA_BLOB outBlob = default;
        try
        {
            Marshal.Copy(cipher, 0, inPtr, cipher.Length);
            var inBlob = new DATA_BLOB { cbData = cipher.Length, pbData = inPtr };
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                return null;

            var plain = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plain, 0, plain.Length);
            try { return Encoding.UTF8.GetString(plain).Trim(); }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(inPtr);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private void DeleteDpapi(string target)
    {
        try
        {
            var path = DpapiPathFor(target);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
