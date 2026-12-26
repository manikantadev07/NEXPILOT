using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace NexPilot.Core;

public sealed record FirebaseAuthSession(
    string IdToken,
    string RefreshToken,
    string UserId,
    string Email,
    long ExpiresAtUnix
)
{
    public bool IsExpired(long nowUnix) => nowUnix >= ExpiresAtUnix - 60;
}

public sealed record FirebaseAuthResult(bool Ok, FirebaseAuthSession? Session, string Message);

/// <summary>
/// Lightweight Firebase Authentication REST client (Identity Toolkit v1) with zero heavy SDK dependencies.
/// Never hardcodes API keys — reads the admin/user-provided Firebase Web API key from Windows Credential Manager / DPAPI.
/// </summary>
public sealed class FirebaseAuthClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public void Dispose() => _http.Dispose();

    public static bool IsValidApiKey(string? apiKey) =>
        !string.IsNullOrWhiteSpace(apiKey) && apiKey.Trim().Length >= 20 && apiKey.Trim().StartsWith("AIza", StringComparison.Ordinal);

    public async Task<FirebaseAuthResult> SignInAsync(string apiKey, string email, string password, CancellationToken ct = default)
    {
        if (!IsValidApiKey(apiKey))
            return new FirebaseAuthResult(false, null, "Firebase Web API key is not configured.");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            return new FirebaseAuthResult(false, null, "Enter both email and password.");

        var url = $"https://identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key={Uri.EscapeDataString(apiKey.Trim())}";
        return await SendAuthRequestAsync(url, new { email = email.Trim(), password, returnSecureToken = true }, "Signed in.", ct);
    }

    public async Task<FirebaseAuthResult> SignUpAsync(string apiKey, string email, string password, CancellationToken ct = default)
    {
        if (!IsValidApiKey(apiKey))
            return new FirebaseAuthResult(false, null, "Firebase Web API key is not configured.");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || password.Length < 6)
            return new FirebaseAuthResult(false, null, "Enter a valid email and a password of 6+ characters.");

        var url = $"https://identitytoolkit.googleapis.com/v1/accounts:signUp?key={Uri.EscapeDataString(apiKey.Trim())}";
        return await SendAuthRequestAsync(url, new { email = email.Trim(), password, returnSecureToken = true }, "Account created.", ct);
    }

    public async Task<(bool Ok, string Message)> SendPasswordResetAsync(string apiKey, string email, CancellationToken ct = default)
    {
        if (!IsValidApiKey(apiKey))
            return (false, "Firebase Web API key is not configured. Save it in Settings first.");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return (false, "Enter your email address first, then click Forgot password.");

        var url = $"https://identitytoolkit.googleapis.com/v1/accounts:sendOobCode?key={Uri.EscapeDataString(apiKey.Trim())}";
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(new { requestType = "PASSWORD_RESET", email = email.Trim() }), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(url, content, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return (false, MapFirebaseError(ExtractErrorCode(body)));
            return (true, "Password reset email sent. Check your inbox.");
        }
        catch (Exception ex)
        {
            return (false, $"Reset failed: {ex.Message}");
        }
    }

    public async Task<FirebaseAuthSession?> RefreshSessionAsync(string apiKey, string refreshToken, CancellationToken ct = default)
    {
        if (!IsValidApiKey(apiKey) || string.IsNullOrWhiteSpace(refreshToken)) return null;
        var url = $"https://securetoken.googleapis.com/v1/token?key={Uri.EscapeDataString(apiKey.Trim())}";
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken.Trim()
            });
            using var resp = await _http.PostAsync(url, content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadAsStringAsync(ct);
            return ParseRefreshResponse(body);
        }
        catch
        {
            return null;
        }
    }

    private async Task<FirebaseAuthResult> SendAuthRequestAsync(string url, object payload, string okMsg, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(url, content, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return new FirebaseAuthResult(false, null, MapFirebaseError(ExtractErrorCode(body)));

            var sess = ParseAuthResponse(body);
            if (sess is null)
                return new FirebaseAuthResult(false, null, "Could not read authentication response.");
            return new FirebaseAuthResult(true, sess, okMsg);
        }
        catch (TaskCanceledException)
        {
            return new FirebaseAuthResult(false, null, "Sign-in timed out. Please try again.");
        }
        catch (Exception ex)
        {
            return new FirebaseAuthResult(false, null, $"Sign-in error: {ex.Message}");
        }
    }

    public static FirebaseAuthSession? ParseAuthResponse(string json, long? nowUnixOverride = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var idToken = r.TryGetProperty("idToken", out var it) ? it.GetString() : null;
            if (string.IsNullOrWhiteSpace(idToken)) return null;
            var refresh = r.TryGetProperty("refreshToken", out var rt) ? rt.GetString() ?? "" : "";
            var uid = r.TryGetProperty("localId", out var li) ? li.GetString() ?? "" : "";
            var email = r.TryGetProperty("email", out var em) ? em.GetString() ?? "" : "";
            long exp;
            if (r.TryGetProperty("expiresAt", out var ea) && ea.TryGetInt64(out var eav))
            {
                exp = eav;
            }
            else
            {
                long expiresIn = 3600;
                if (r.TryGetProperty("expiresIn", out var ei))
                {
                    if (ei.ValueKind == JsonValueKind.String && long.TryParse(ei.GetString(), out var parsed)) expiresIn = parsed;
                    else if (ei.ValueKind == JsonValueKind.Number && ei.TryGetInt64(out var num)) expiresIn = num;
                }
                exp = (nowUnixOverride ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()) + expiresIn;
            }
            return new FirebaseAuthSession(idToken, refresh, uid, email, exp);
        }
        catch
        {
            return null;
        }
    }

    public static FirebaseAuthSession? ParseRefreshResponse(string json, long? nowUnixOverride = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var idToken = r.TryGetProperty("id_token", out var it) ? it.GetString() : null;
            if (string.IsNullOrWhiteSpace(idToken)) return null;
            var refresh = r.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? "" : "";
            var uid = r.TryGetProperty("user_id", out var ui) ? ui.GetString() ?? "" : "";
            long expiresIn = 3600;
            if (r.TryGetProperty("expires_in", out var ei) && long.TryParse(ei.GetString(), out var parsed))
                expiresIn = parsed;
            var exp = (nowUnixOverride ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()) + expiresIn;
            return new FirebaseAuthSession(idToken, refresh, uid, "", exp);
        }
        catch
        {
            return null;
        }
    }

    public static string SerializeSession(FirebaseAuthSession sess) =>
        JsonSerializer.Serialize(new
        {
            idToken = sess.IdToken,
            refreshToken = sess.RefreshToken,
            localId = sess.UserId,
            email = sess.Email,
            expiresAt = sess.ExpiresAtUnix
        });

    public static string ExtractErrorCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg))
                return msg.GetString() ?? "";
        }
        catch { }
        return "";
    }

    public static string MapFirebaseError(string code)
    {
        var c = (code ?? "").Split(':')[0].Trim().ToUpperInvariant();
        return c switch
        {
            "EMAIL_EXISTS" => "This email is already registered. Try signing in.",
            "INVALID_LOGIN_CREDENTIALS" or "INVALID_PASSWORD" or "EMAIL_NOT_FOUND" => "Incorrect email or password.",
            "INVALID_EMAIL" => "Please enter a valid email address.",
            "WEAK_PASSWORD" => "Password must be at least 6 characters.",
            "USER_DISABLED" => "This account has been disabled.",
            "TOO_MANY_ATTEMPTS_TRY_LATER" => "Too many attempts. Please wait a minute and try again.",
            "OPERATION_NOT_ALLOWED" => "Email/Password sign-in is not enabled in Firebase Console.",
            "API_KEY_INVALID" => "Invalid Firebase Web API key.",
            _ => string.IsNullOrWhiteSpace(c) ? "Authentication failed. Please check your Firebase settings." : $"Sign-in failed: {c}"
        };
    }
}
