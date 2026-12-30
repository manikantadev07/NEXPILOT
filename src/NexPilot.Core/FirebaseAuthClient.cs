using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NexPilot.Core;

public sealed record FirebaseAuthSession(
    string IdToken,
    string RefreshToken,
    string UserId,
    string Email,
    long ExpiresAtUnix,
    string DisplayName = "",
    string PhotoUrl = ""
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
            var displayName = r.TryGetProperty("displayName", out var dn) ? dn.GetString() ?? "" : "";
            var photoUrl = r.TryGetProperty("photoUrl", out var pu) ? pu.GetString() ?? "" : "";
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
            return new FirebaseAuthSession(idToken, refresh, uid, email, exp, displayName, photoUrl);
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
            expiresAt = sess.ExpiresAtUnix,
            displayName = sess.DisplayName,
            photoUrl = sess.PhotoUrl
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

    /// <summary>
    /// Opens the user's normal system browser to a temporary one-shot localhost page using the
    /// official Firebase JS Web SDK popup flow (supports Google &amp; Apple with Web App config!).
    /// Enforces a random one-shot state nonce + Origin check + 180s timeout.
    /// </summary>
    public async Task<FirebaseAuthResult> SignInWithBrowserPopupAsync(
        string apiKey,
        string authDomain,
        string projectId,
        string? appId,
        string provider,
        Action<string> openBrowser,
        CancellationToken ct = default)
    {
        if (!IsValidApiKey(apiKey))
            return new FirebaseAuthResult(false, null, "Firebase Web API key is missing. Save it in Settings > Firebase Auth first.");
        if (string.IsNullOrWhiteSpace(authDomain) || string.IsNullOrWhiteSpace(projectId))
            return new FirebaseAuthResult(false, null, "Firebase projectId or authDomain is missing.");

        var normalizedProvider = string.Equals(provider, "apple", StringComparison.OrdinalIgnoreCase) ? "apple" : "google";
        var port = GetFreeLoopbackPort();
        var prefix = $"http://localhost:{port}/";
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var html = BuildBrowserLoginHtml(apiKey.Trim(), authDomain.Trim(), projectId.Trim(), appId?.Trim() ?? "", normalizedProvider, state, port);

        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        try
        {
            listener.Start();
        }
        catch (Exception ex)
        {
            return new FirebaseAuthResult(false, null, $"Could not start local sign-in listener: {ex.Message}");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(180));
        try
        {
            openBrowser(prefix);
        }
        catch (Exception ex)
        {
            return new FirebaseAuthResult(false, null, $"Could not open browser: {ex.Message}");
        }

        while (!timeoutCts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                var getTask = listener.GetContextAsync();
                ctx = await getTask.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                return new FirebaseAuthResult(false, null, "Sign-in timed out or was cancelled.");
            }
            catch (Exception ex)
            {
                return new FirebaseAuthResult(false, null, $"Local sign-in listener error: {ex.Message}");
            }

            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            if (ctx.Request.HttpMethod == "GET" && (path == "/" || path == "/login"))
            {
                var bytes = Encoding.UTF8.GetBytes(html);
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, timeoutCts.Token);
                ctx.Response.Close();
                continue;
            }

            if (ctx.Request.HttpMethod == "POST" && path == "/callback")
            {
                var origin = ctx.Request.Headers["Origin"];
                if (!string.IsNullOrEmpty(origin) && !string.Equals(origin.TrimEnd('/'), $"http://localhost:{port}", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.StatusCode = 403;
                    ctx.Response.Close();
                    continue;
                }

                string body;
                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    body = await reader.ReadToEndAsync(timeoutCts.Token);

                var res = ParseBrowserCallbackJson(body, state);
                var respBytes = Encoding.UTF8.GetBytes(res.Ok ? "{\"ok\":true}" : "{\"ok\":false}");
                ctx.Response.ContentType = "application/json";
                ctx.Response.StatusCode = res.Ok ? 200 : 400;
                ctx.Response.ContentLength64 = respBytes.Length;
                await ctx.Response.OutputStream.WriteAsync(respBytes, timeoutCts.Token);
                ctx.Response.Close();
                return res;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }

        return new FirebaseAuthResult(false, null, "Sign-in timed out.");
    }

    public static FirebaseAuthResult ParseBrowserCallbackJson(string json, string expectedState, long? nowUnixOverride = null)
    {
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(expectedState))
            return new FirebaseAuthResult(false, null, "Empty sign-in callback.");
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var gotState = r.TryGetProperty("state", out var st) ? st.GetString() ?? "" : "";
            var a = Encoding.UTF8.GetBytes(expectedState);
            var b = Encoding.UTF8.GetBytes(gotState);
            if (a.Length != b.Length || !CryptographicOperations.FixedTimeEquals(a, b))
                return new FirebaseAuthResult(false, null, "Invalid sign-in state token.");

            if (r.TryGetProperty("error", out var errEl) && !string.IsNullOrWhiteSpace(errEl.GetString()))
                return new FirebaseAuthResult(false, null, $"Sign-in error: {errEl.GetString()}");

            var idToken = r.TryGetProperty("idToken", out var it) ? it.GetString() : null;
            if (string.IsNullOrWhiteSpace(idToken))
                return new FirebaseAuthResult(false, null, "Missing Firebase ID token.");

            var refresh = r.TryGetProperty("refreshToken", out var rt) ? rt.GetString() ?? "" : "";
            var uid = r.TryGetProperty("uid", out var ui) ? ui.GetString() ?? "" : "";
            var email = r.TryGetProperty("email", out var em) ? em.GetString() ?? "" : "";
            var displayName = r.TryGetProperty("displayName", out var dn) ? dn.GetString() ?? "" : "";
            var photoUrl = r.TryGetProperty("photoUrl", out var pu) ? pu.GetString() ?? "" : "";
            long exp = (nowUnixOverride ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()) + 3600;
            if (r.TryGetProperty("expirationTime", out var et) && et.TryGetInt64(out var etMs) && etMs > 0)
                exp = etMs / 1000;

            return new FirebaseAuthResult(true, new FirebaseAuthSession(idToken, refresh, uid, email, exp, displayName, photoUrl), "Signed in.");
        }
        catch
        {
            return new FirebaseAuthResult(false, null, "Could not parse sign-in callback.");
        }
    }

    public static string BuildBrowserLoginHtml(string apiKey, string authDomain, string projectId, string appId, string provider, string state, int port)
    {
        var cfgJson = JsonSerializer.Serialize(new { apiKey, authDomain, projectId, appId });
        var providerLabel = provider == "apple" ? "Apple" : "Google";
        var safeState = JsonSerializer.Serialize(state);
        var callbackUrl = JsonSerializer.Serialize($"http://localhost:{port}/callback");
        var providerExpr = provider == "apple"
            ? "new OAuthProvider('apple.com')"
            : "new GoogleAuthProvider()";

        return $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <title>Sign in to NexPilot</title>
  <style>
    body { margin:0; font-family: Segoe UI, sans-serif; background:#070A10; color:#F8FAFC; display:flex; align-items:center; justify-content:center; min-height:100vh; }
    .card { width:360px; padding:30px; border-radius:16px; background:#0D141F; border:1px solid #243246; text-align:center; }
    h2 { margin:0 0 8px; font-size:20px; }
    p { margin:0 0 18px; color:#94A3B8; font-size:13px; line-height:1.5; }
    button { width:100%; padding:11px 16px; border:0; border-radius:8px; background:#0E90FF; color:#fff; font-weight:600; font-size:14px; cursor:pointer; }
    button:hover { background:#229DFF; }
    .msg { margin-top:14px; font-size:12px; color:#7DD3FC; word-break:break-word; }
  </style>
</head>
<body>
  <div class="card">
    <h2>NexPilot Sign In</h2>
    <p>Continue with {{providerLabel}} to sign in securely to your NexPilot desktop app.</p>
    <button id="go">Continue with {{providerLabel}}</button>
    <div id="msg" class="msg">Click the button above if the popup does not open automatically.</div>
  </div>
  <script type="module">
    import { initializeApp } from "https://www.gstatic.com/firebasejs/11.0.2/firebase-app.js";
    import { getAuth, signInWithPopup, GoogleAuthProvider, OAuthProvider } from "https://www.gstatic.com/firebasejs/11.0.2/firebase-auth.js";

    const app = initializeApp({{cfgJson}});
    const auth = getAuth(app);
    const provider = {{providerExpr}};
    const state = {{safeState}};
    const callbackUrl = {{callbackUrl}};
    const msg = document.getElementById('msg');

    async function send(payload) {
      await fetch(callbackUrl, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify(payload)
      });
    }

    async function run() {
      msg.textContent = 'Opening {{providerLabel}} sign-in...';
      try {
        const res = await signInWithPopup(auth, provider);
        const user = res.user;
        const idToken = await user.getIdToken();
        await send({
          state,
          idToken,
          refreshToken: user.refreshToken || '',
          uid: user.uid || '',
          email: user.email || '',
          displayName: user.displayName || '',
          photoUrl: user.photoURL || '',
          expirationTime: user.stsTokenManager?.expirationTime || 0
        });
        let left = 3;
        msg.textContent = `Signed in! Returning to NexPilot in ${left}s...`;
        const iv = setInterval(() => {
          left -= 1;
          if (left <= 0) {
            clearInterval(iv);
            msg.textContent = 'Signed in! Returning to NexPilot now...';
            try { window.close(); } catch {}
          } else {
            msg.textContent = `Signed in! Returning to NexPilot in ${left}s...`;
          }
        }, 1000);
        setTimeout(() => { try { window.close(); } catch {} }, 3000);
      } catch (e) {
        const text = (e && (e.code || e.message)) ? String(e.code || e.message) : 'Cancelled';
        msg.textContent = 'Sign-in issue: ' + text;
        if (text.includes('unauthorized-domain')) {
          msg.textContent += ' (Add localhost under Firebase Console -> Authentication -> Settings -> Authorized domains.)';
        } else if (!text.includes('popup-blocked')) {
          await send({ state, error: text }).catch(() => {});
        }
      }
    }

    document.getElementById('go').addEventListener('click', run);
    setTimeout(run, 250);
  </script>
</body>
</html>
""";
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }
}
