using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NexPilot.Core;

public interface IEmailTransport
{
    Task<(bool Ok, string Message)> SendAsync(EmailReviewDraft draft, CancellationToken ct);
}

/// <summary>
/// Optional direct Gmail API sender using OAuth 2.0 Desktop loopback + PKCE.
/// Scope strictly limited to https://www.googleapis.com/auth/gmail.send (no mailbox-wide read access).
/// Never uses Gmail API to create drafts. Only sends UTF-8 MIME after fresh confirmation.
/// </summary>
public sealed class GmailApiClient : IEmailTransport, IDisposable
{
    public const string SendScope = "https://www.googleapis.com/auth/gmail.send";
    private readonly ICredentialStore _creds;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public GmailApiClient(ICredentialStore creds) => _creds = creds;

    public void Dispose() => _http.Dispose();

    public bool HasStoredToken => !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.GmailTokenTarget));

    public void Disconnect() => _creds.Delete(WindowsCredentialStore.GmailTokenTarget);

    public static string BuildRfc2822MimeBase64Url(string to, string subject, string body)
    {
        var subjB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(subject));
        var bodyB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(body));
        var mime =
            $"To: {to}\r\n" +
            $"Subject: =?UTF-8?B?{subjB64}?=\r\n" +
            "MIME-Version: 1.0\r\n" +
            "Content-Type: text/plain; charset=UTF-8\r\n" +
            "Content-Transfer-Encoding: base64\r\n\r\n" +
            bodyB64;
        return Base64UrlEncode(Encoding.UTF8.GetBytes(mime));
    }

    public async Task<(bool Ok, string Message)> SendAsync(EmailReviewDraft draft, CancellationToken ct)
    {
        var token = _creds.Read(WindowsCredentialStore.GmailTokenTarget);
        if (string.IsNullOrWhiteSpace(token))
            return (false, "Gmail API is not connected. Connect OAuth in Settings or switch to Visible Gmail mode.");

        var raw = BuildRfc2822MimeBase64Url(draft.To, draft.Subject, draft.Body);
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://gmail.googleapis.com/gmail/v1/users/me/messages/send");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = new StringContent(JsonSerializer.Serialize(new { raw }), Encoding.UTF8, "application/json");
        try
        {
            using var resp = await _http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return (false, $"Gmail API send failed: HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}). Do not retry automatically until verified.");
            return (true, "Email sent via Gmail API.");
        }
        catch (Exception ex)
        {
            return (false, $"Gmail API send outcome unknown ({ex.Message}). Check Sent folder before retrying.");
        }
    }

    /// <summary>Runs OAuth 2.0 Authorization Code Flow with PKCE and loopback redirect.</summary>
    public async Task<(bool Ok, string Message)> ConnectOAuthPkceAsync(
        string clientId,
        string? clientSecret,
        Action<string> openBrowser,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            return (false, "Desktop OAuth Client ID is required.");

        var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var verifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var listener = new HttpListener();
        var port = GetFreeLoopbackPort();
        var redirectUri = $"http://127.0.0.1:{port}/callback/";
        listener.Prefixes.Add(redirectUri);
        listener.Start();
        try
        {
            var authUrl =
                "https://accounts.google.com/o/oauth2/v2/auth" +
                $"?client_id={Uri.EscapeDataString(clientId.Trim())}" +
                $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                "&response_type=code" +
                $"&scope={Uri.EscapeDataString(SendScope)}" +
                $"&state={Uri.EscapeDataString(state)}" +
                $"&code_challenge={Uri.EscapeDataString(challenge)}" +
                "&code_challenge_method=S256" +
                "&access_type=offline&prompt=consent";

            openBrowser(authUrl);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
            var ctx = await listener.GetContextAsync().WaitAsync(timeoutCts.Token);
            var qs = ctx.Request.QueryString;
            var gotState = qs["state"];
            var code = qs["code"];

            var html = "<html><body style='font-family:Segoe UI;padding:32px'><h2>NexPilot Gmail connected.</h2><p>You can close this tab.</p></body></html>";
            var respBytes = Encoding.UTF8.GetBytes(html);
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.ContentLength64 = respBytes.Length;
            await ctx.Response.OutputStream.WriteAsync(respBytes, timeoutCts.Token);
            ctx.Response.Close();

            if (gotState != state || string.IsNullOrWhiteSpace(code))
                return (false, "OAuth state mismatch or missing authorization code.");

            var form = new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = clientId.Trim(),
                ["redirect_uri"] = redirectUri,
                ["grant_type"] = "authorization_code",
                ["code_verifier"] = verifier
            };
            if (!string.IsNullOrWhiteSpace(clientSecret)) form["client_secret"] = clientSecret.Trim();

            using var tokenResp = await _http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
            var tokenJson = await tokenResp.Content.ReadAsStringAsync(ct);
            if (!tokenResp.IsSuccessStatusCode)
                return (false, $"Token exchange failed: HTTP {(int)tokenResp.StatusCode}.");

            using var doc = JsonDocument.Parse(tokenJson);
            if (!doc.RootElement.TryGetProperty("access_token", out var at))
                return (false, "No access_token returned.");

            _creds.Write(WindowsCredentialStore.GmailTokenTarget, at.GetString()!);
            return (true, "Gmail API connected (gmail.send scope only).");
        }
        catch (Exception ex)
        {
            return (false, $"OAuth connection failed: {ex.Message}");
        }
        finally
        {
            listener.Stop();
            listener.Close();
        }
    }

    private static int GetFreeLoopbackPort()
    {
        var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return port;
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
