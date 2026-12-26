using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using NexPilot.Core;

namespace NexPilot.App;

public partial class SettingsWindow : Window
{
    private readonly NexPilotSettings _settings;
    private readonly ICredentialStore _creds;
    private readonly AudioService _audio;
    private readonly GeminiClient _gemini = new();
    private readonly MultiProviderAiClient _multiAi = new();
    private readonly SupabaseClient _supabase = new();
    private readonly CentralBrainClient _central = new();
    private readonly GmailApiClient _gmail;
    private bool _loadingProviderUi;
    private string? _rebindingTarget; // "voice" | "stop"
    private bool _testingMic;

    public event Action<NexPilotSettings>? SettingsSaved;

    public SettingsWindow(NexPilotSettings settings, ICredentialStore creds, AudioService audio)
    {
        InitializeComponent();
        _settings = settings;
        _creds = creds;
        _audio = audio;
        _gmail = new GmailApiClient(creds);

        StartWithWindowsToggle.IsChecked = settings.StartWithWindows;
        ShowOnDesktopToggle.IsChecked = settings.ShowOnDesktop;
        ListenOnLaunchToggle.IsChecked = settings.ListenOnLaunch;
        ReducedMotionCheck.IsChecked = settings.ReducedMotion;
        PrivacyConsentCheck.IsChecked = settings.PrivacyConsentAccepted;
        BrowserChrome.IsChecked = settings.PreferredBrowser != "edge";
        BrowserEdge.IsChecked = settings.PreferredBrowser == "edge";
        GmailVisible.IsChecked = settings.GmailMode != "api";
        GmailApi.IsChecked = settings.GmailMode == "api";
        OAuthClientIdBox.Text = settings.GmailOAuthClientId ?? "";
        ProxyUrlBox.Text = string.IsNullOrWhiteSpace(settings.ProxyUrl) ? "https://nexpilot-proxy.vercel.app" : settings.ProxyUrl;
        FirebaseProjectIdBox.Text = settings.FirebaseProjectId ?? "";
        var fbSessRaw = _creds.Read(WindowsCredentialStore.FirebaseSessionTarget);
        var fbSess = string.IsNullOrWhiteSpace(fbSessRaw) ? null : FirebaseAuthClient.ParseAuthResponse(fbSessRaw);
        bool hasFbKey = FirebaseAuthClient.IsValidApiKey(_creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget));
        FirebaseStatusText.Text = fbSess is not null
            ? $"Signed in via Firebase as {fbSess.Email}"
            : (hasFbKey ? "Firebase Web API key saved. Ready on Login screen." : "Optional: paste your Firebase Web API key.");
        SupabaseUrlBox.Text = settings.SupabaseUrl ?? "";
        SupabaseCacheQaCheck.IsChecked = settings.SupabaseCachePublicQa;
        SyncHistoryCheck.IsChecked = settings.SupabaseSyncHistory;
        var savedSessRaw = _creds.Read(WindowsCredentialStore.SupabaseSessionTarget);
        var savedSess = string.IsNullOrWhiteSpace(savedSessRaw) ? null : SupabaseClient.ParseAuthSession(savedSessRaw);
        AuthStatusText.Text = savedSess is not null ? $"Signed in as {savedSess.Email}" : "Not signed in.";
        AddressBookBox.Text = string.Join(Environment.NewLine, settings.AddressBook.Select(kv => $"{kv.Key} = {kv.Value}"));

        RenderKeycaps(VoiceKeycaps, settings.VoiceShortcut);
        RenderKeycaps(StopKeycaps, settings.StopShortcut);

        var devices = AudioService.ListInputDevices();
        MicCombo.ItemsSource = devices.Select(d => d.Name).ToList();
        if (!string.IsNullOrEmpty(settings.SelectedMicDevice) && MicCombo.Items.Contains(settings.SelectedMicDevice))
            MicCombo.SelectedItem = settings.SelectedMicDevice;
        else if (MicCombo.Items.Count > 0)
            MicCombo.SelectedIndex = 0;

        HealthMic.Text = devices.Count > 0 ? $"Mic: Ready ({devices.Count})" : "Mic: No device";
        HealthMic.Foreground = devices.Count > 0 ? Brushes.Green : Brushes.DarkRed;

        ProviderCombo.ItemsSource = AiProviderCatalog.All;
        ProviderCombo.DisplayMemberPath = nameof(AiProviderProfile.DisplayName);
        ProviderCombo.SelectedValuePath = nameof(AiProviderProfile.Id);
        ProviderCombo.SelectedValue = AiProviderCatalog.GetOrDefault(settings.ActiveAiProvider).Id;
        RefreshSelectedProviderUi();
        RefreshHealthPills();
        if (settings.CentralManagedMode)
        {
            ProviderCombo.IsEnabled = false;
            ProviderModelBox.IsEnabled = false;
            ProviderBaseUrlPanel.Visibility = Visibility.Collapsed;
            ProviderKeyPanel.Visibility = Visibility.Collapsed;
            GetKeyBtn.IsEnabled = false;
            ForgetKeyBtn.IsEnabled = false;
            GeminiStatusText.Text = "Centralized Online AI active — no personal API key or local model needed. Just sign in below!";
        }

        PreviewKeyDown += SettingsWindow_PreviewKeyDown;
        Closed += (_, _) =>
        {
            if (_testingMic) { _audio.StopCapture(); _testingMic = false; }
            _audio.MicLevelChanged -= OnMicLevel;
            _gemini.Dispose();
            _multiAi.Dispose();
            _supabase.Dispose();
            _central.Dispose();
            _gmail.Dispose();
        };
    }

    public void OpenSetupSection() => SetupExpander.IsExpanded = true;

    private static void RenderKeycaps(StackPanel panel, string shortcut)
    {
        panel.Children.Clear();
        var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0)
                panel.Children.Add(new TextBlock { Text = "+", FontSize = 12, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) });
            panel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 9, 4),
                Child = new TextBlock { Text = parts[i], FontSize = 12, FontWeight = FontWeights.Medium, Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)) }
            });
        }
    }

    private void RebindVoice_Click(object sender, RoutedEventArgs e)
    {
        _rebindingTarget = "voice";
        RenderKeycaps(VoiceKeycaps, "Press shortcut...");
    }

    private void RebindStop_Click(object sender, RoutedEventArgs e)
    {
        _rebindingTarget = "stop";
        RenderKeycaps(StopKeycaps, "Press shortcut...");
    }

    private void SettingsWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_rebindingTarget is null) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;

        var parts = new List<string>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());
        var combo = string.Join("+", parts);

        if (_rebindingTarget == "voice")
        {
            _settings.VoiceShortcut = combo;
            RenderKeycaps(VoiceKeycaps, combo);
        }
        else
        {
            _settings.StopShortcut = combo;
            RenderKeycaps(StopKeycaps, combo);
        }
        _rebindingTarget = null;
    }

    private AiProviderProfile SelectedProvider =>
        ProviderCombo.SelectedItem as AiProviderProfile ?? AiProviderCatalog.GetOrDefault(_settings.ActiveAiProvider);

    private void ProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingProviderUi) return;
        RefreshSelectedProviderUi();
    }

    private void RefreshSelectedProviderUi()
    {
        _loadingProviderUi = true;
        try
        {
            var p = SelectedProvider;
            var savedModel = _settings.ProviderModels.TryGetValue(p.Id, out var m) && !string.IsNullOrWhiteSpace(m)
                ? m
                : (p.Id == "gemini" ? _settings.TextModel : p.DefaultModel);
            ProviderModelBox.Text = savedModel;

            ProviderBaseUrlPanel.Visibility = p.EditableBaseUrl ? Visibility.Visible : Visibility.Collapsed;
            var savedUrl = _settings.ProviderBaseUrls.TryGetValue(p.Id, out var u) && !string.IsNullOrWhiteSpace(u)
                ? u
                : p.DefaultBaseUrl;
            ProviderBaseUrlBox.Text = savedUrl;

            bool showKey = !string.IsNullOrEmpty(p.CredentialTarget);
            ProviderKeyPanel.Visibility = showKey ? Visibility.Visible : Visibility.Collapsed;
            ForgetKeyBtn.IsEnabled = showKey;
            ProviderKeyLabel.Text = p.RequiresKey
                ? $"{p.DisplayName} API Key ({p.EnvVarHint})"
                : $"{p.DisplayName} API Key (optional)";
            GeminiKeyBox.Clear();
            GetKeyBtn.IsEnabled = !string.IsNullOrEmpty(p.GetKeyUrl);

            var hasSavedKey = showKey && !string.IsNullOrWhiteSpace(_creds.Read(p.CredentialTarget));
            var vision = p.SupportsVision ? "Vision ✓" : "Vision: Gemini/Proxy";
            var live = p.SupportsLiveVoice ? "Live Voice ✓" : "Live Voice: Gemini/Proxy";
            ProviderCapsText.Text = $"Text ✓ · Email ✓ · {vision} · {live}";
            GeminiStatusText.Text = p.Id == "ollama"
                ? "Local Ollama runs free on this PC (no key needed). Start Ollama and pull a model (e.g. gemma3:4b)."
                : hasSavedKey
                    ? $"Key already saved in Windows Credential Manager ({p.CredentialTarget})."
                    : $"No key saved yet for {p.DisplayName}.";
            RefreshSavedProvidersSummary();
        }
        finally
        {
            _loadingProviderUi = false;
        }
    }

    private void RefreshSavedProvidersSummary()
    {
        var saved = new List<string>();
        foreach (var p in AiProviderCatalog.All)
        {
            if (p.Id == "ollama") continue;
            if (!string.IsNullOrEmpty(p.CredentialTarget) && !string.IsNullOrWhiteSpace(_creds.Read(p.CredentialTarget)))
                saved.Add(p.DisplayName);
        }
        if (GeminiClient.IsValidProxyUrl(_settings.ProxyUrl) && !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget)))
            saved.Add("Vercel Proxy");
        if (SupabaseClient.IsValidSupabaseUrl(_settings.SupabaseUrl) && !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget)))
            saved.Add("Supabase DB");
        SavedProvidersText.Text = saved.Count == 0
            ? "Saved keys: None yet (Ollama & local commands work without a key)."
            : $"Active: {AiProviderCatalog.GetOrDefault(_settings.ActiveAiProvider).DisplayName}  |  Saved keys: {string.Join(", ", saved)}";
    }

    private void RefreshHealthPills()
    {
        var active = AiProviderCatalog.GetOrDefault(_settings.ActiveAiProvider);
        bool hasActive = active.Id == "ollama" ||
                         (!string.IsNullOrEmpty(active.CredentialTarget) && !string.IsNullOrWhiteSpace(_creds.Read(active.CredentialTarget)));
        bool hasGemini = !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.GeminiTarget));
        bool hasProxy = GeminiClient.IsValidProxyUrl(_settings.ProxyUrl) && !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget));

        HealthText.Text = hasActive ? $"AI Text: {active.DisplayName}"
            : hasGemini ? "AI Text: Gemini saved"
            : hasProxy ? "AI Text: Proxy saved"
            : "AI Text: Missing key";
        HealthLive.Text = hasGemini ? "Live Audio: Gemini saved"
            : hasProxy ? "Live Audio: Proxy saved"
            : "Live Audio: Needs Gemini/Proxy";
        HealthGmail.Text = _settings.GmailMode == "api"
            ? (_gmail.HasStoredToken ? "Gmail API: Connected" : "Gmail API: Not connected")
            : "Gmail: Visible mode";
        RefreshSavedProvidersSummary();
    }

    private void GetApiKey_Click(object sender, RoutedEventArgs e)
    {
        var url = SelectedProvider.GetKeyUrl;
        if (!string.IsNullOrWhiteSpace(url))
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private async void TestGemini_Click(object sender, RoutedEventArgs e)
    {
        var p = SelectedProvider;
        var model = string.IsNullOrWhiteSpace(ProviderModelBox.Text) ? p.DefaultModel : ProviderModelBox.Text.Trim();
        var baseUrl = p.EditableBaseUrl ? ProviderBaseUrlBox.Text.Trim() : p.DefaultBaseUrl;
        var key = !string.IsNullOrEmpty(p.CredentialTarget)
            ? (string.IsNullOrWhiteSpace(GeminiKeyBox.Password) ? _creds.Read(p.CredentialTarget) : GeminiKeyBox.Password.Trim())
            : null;

        if (p.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            GeminiStatusText.Text = $"Enter or save a {p.DisplayName} API key first.";
            return;
        }
        GeminiStatusText.Text = $"Testing {p.DisplayName} ({model})...";
        var res = p.Kind == AiProviderKind.Gemini
            ? await _gemini.TestTextConnectionAsync(key!, model)
            : await _multiAi.TestConnectionAsync(p, key, baseUrl, model);
        if (res.Ok)
        {
            HealthText.Text = $"AI Text: {p.DisplayName} Ready";
            HealthText.Foreground = Brushes.Green;
            GeminiStatusText.Text = $"Connected to {p.DisplayName} ({model}): {res.Text.Trim()}";
        }
        else
        {
            HealthText.Text = $"AI Text: {p.DisplayName} Failed";
            HealthText.Foreground = Brushes.DarkRed;
            GeminiStatusText.Text = $"Failed: {res.Error}";
        }
    }

    private void SaveGemini_Click(object sender, RoutedEventArgs e)
    {
        var p = SelectedProvider;
        var model = string.IsNullOrWhiteSpace(ProviderModelBox.Text) ? p.DefaultModel : ProviderModelBox.Text.Trim();
        _settings.ProviderModels[p.Id] = model;
        if (p.Id == "gemini") _settings.TextModel = model;

        if (p.EditableBaseUrl)
        {
            var url = ProviderBaseUrlBox.Text.Trim().TrimEnd('/');
            if (!MultiProviderAiClient.IsValidProviderBaseUrl(url))
            {
                GeminiStatusText.Text = "Base URL must use https:// (or http://localhost for local AI).";
                return;
            }
            _settings.ProviderBaseUrls[p.Id] = url;
        }

        if (!string.IsNullOrEmpty(p.CredentialTarget))
        {
            var key = GeminiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(key))
            {
                _creds.Write(p.CredentialTarget, key);
                GeminiKeyBox.Clear();
            }
            else if (p.RequiresKey && string.IsNullOrWhiteSpace(_creds.Read(p.CredentialTarget)))
            {
                GeminiStatusText.Text = $"Paste a {p.DisplayName} API key first.";
                return;
            }
        }

        _settings.ActiveAiProvider = p.Id;
        RefreshHealthPills();
        GeminiStatusText.Text = string.IsNullOrEmpty(p.CredentialTarget)
            ? $"Active provider set to {p.DisplayName} ({model})."
            : $"Active provider set to {p.DisplayName} ({model}) — key stored securely in Windows Credential Manager ({p.CredentialTarget}).";
    }

    private void ForgetGemini_Click(object sender, RoutedEventArgs e)
    {
        var p = SelectedProvider;
        if (!string.IsNullOrEmpty(p.CredentialTarget))
            _creds.Delete(p.CredentialTarget);
        GeminiKeyBox.Clear();
        RefreshHealthPills();
        GeminiStatusText.Text = $"{p.DisplayName} API key removed from Credential Manager.";
    }

    private void SaveProxy_Click(object sender, RoutedEventArgs e)
    {
        var url = ProxyUrlBox.Text.Trim().TrimEnd('/');
        var tok = ProxyTokenBox.Password.Trim();
        if (!GeminiClient.IsValidProxyUrl(url))
        {
            ProxyStatusText.Text = "Enter a valid https:// proxy URL first.";
            return;
        }
        _settings.ProxyUrl = url;
        if (!string.IsNullOrEmpty(tok))
        {
            _creds.Write(WindowsCredentialStore.ProxyTokenTarget, tok);
            ProxyTokenBox.Clear();
        }
        bool hasToken = !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget));
        RefreshHealthPills();
        ProxyStatusText.Text = hasToken
            ? "Proxy URL saved and token stored securely in Windows Credential Manager (NexPilot/ProxyToken)."
            : "Proxy URL saved. Enter and save your proxy token too.";
    }

    private async void TestProxy_Click(object sender, RoutedEventArgs e)
    {
        var url = ProxyUrlBox.Text.Trim().TrimEnd('/');
        var tok = string.IsNullOrWhiteSpace(ProxyTokenBox.Password)
            ? _creds.Read(WindowsCredentialStore.ProxyTokenTarget)
            : ProxyTokenBox.Password.Trim();
        if (!GeminiClient.IsValidProxyUrl(url) || string.IsNullOrWhiteSpace(tok))
        {
            ProxyStatusText.Text = "Enter proxy URL and token first.";
            return;
        }
        ProxyStatusText.Text = "Testing proxy connection...";
        var res = await _gemini.TestProxyHealthAsync(url, tok);
        if (res.Ok)
        {
            HealthText.Text = "Gemini Text: Proxy Ready";
            HealthText.Foreground = Brushes.Green;
            ProxyStatusText.Text = $"Connected via proxy: {res.Text.Trim()}";
        }
        else
        {
            HealthText.Text = "Gemini Text: Proxy Failed";
            HealthText.Foreground = Brushes.DarkRed;
            ProxyStatusText.Text = $"Failed: {res.Error}";
        }
    }

    private void ForgetProxy_Click(object sender, RoutedEventArgs e)
    {
        _settings.ProxyUrl = "";
        _creds.Delete(WindowsCredentialStore.ProxyTokenTarget);
        ProxyTokenBox.Clear();
        RefreshHealthPills();
        ProxyStatusText.Text = "Proxy URL and token removed.";
    }

    private void SaveFirebase_Click(object sender, RoutedEventArgs e)
    {
        _settings.FirebaseProjectId = FirebaseProjectIdBox.Text.Trim();
        var key = FirebaseApiKeyBox.Password.Trim();
        if (!string.IsNullOrEmpty(key))
        {
            if (!FirebaseAuthClient.IsValidApiKey(key))
            {
                FirebaseStatusText.Text = "Firebase Web API key should start with AIza...";
                return;
            }
            _creds.Write(WindowsCredentialStore.FirebaseApiKeyTarget, key);
            FirebaseApiKeyBox.Clear();
        }
        bool ready = FirebaseAuthClient.IsValidApiKey(_creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget));
        FirebaseStatusText.Text = ready
            ? "Firebase Auth saved securely on this PC (Credential Manager / DPAPI)."
            : "Project ID saved. Paste your Firebase Web API key (AIza...) to enable Email/Password sign-in.";
    }

    private void SignOutFirebase_Click(object sender, RoutedEventArgs e)
    {
        _creds.Delete(WindowsCredentialStore.FirebaseSessionTarget);
        _settings.HasCompletedLogin = false;
        FirebaseStatusText.Text = "Signed out of Firebase.";
    }

    private void ForgetFirebase_Click(object sender, RoutedEventArgs e)
    {
        _settings.FirebaseProjectId = "";
        FirebaseProjectIdBox.Clear();
        FirebaseApiKeyBox.Clear();
        _creds.Delete(WindowsCredentialStore.FirebaseApiKeyTarget);
        _creds.Delete(WindowsCredentialStore.FirebaseSessionTarget);
        FirebaseStatusText.Text = "Firebase configuration and session removed.";
    }

    private void SaveSupabase_Click(object sender, RoutedEventArgs e)
    {
        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = SupabaseKeyBox.Password.Trim();
        if (!SupabaseClient.IsValidSupabaseUrl(url))
        {
            SupabaseStatusText.Text = "Enter a valid https:// Supabase project URL first.";
            return;
        }
        _settings.SupabaseUrl = url;
        _settings.SupabaseCachePublicQa = SupabaseCacheQaCheck.IsChecked == true;
        _settings.SupabaseSyncHistory = SyncHistoryCheck.IsChecked == true;
        if (!string.IsNullOrEmpty(key))
        {
            _creds.Write(WindowsCredentialStore.SupabaseAnonKeyTarget, key);
            SupabaseKeyBox.Clear();
        }
        bool hasKey = !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget));
        RefreshSavedProvidersSummary();
        SupabaseStatusText.Text = hasKey
            ? "Supabase URL saved and anon key stored securely in Windows Credential Manager (NexPilot/SupabaseAnonKey)."
            : "Supabase URL saved. Enter and save your anon key too.";
    }

    private async void TestSupabase_Click(object sender, RoutedEventArgs e)
    {
        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = string.IsNullOrWhiteSpace(SupabaseKeyBox.Password)
            ? _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget)
            : SupabaseKeyBox.Password.Trim();
        if (!SupabaseClient.IsValidSupabaseUrl(url) || string.IsNullOrWhiteSpace(key))
        {
            SupabaseStatusText.Text = "Enter Supabase URL and anon key first.";
            return;
        }
        SupabaseStatusText.Text = "Testing Supabase connection...";
        var (ok, _, msg) = await _supabase.TestConnectionAsync(url, key);
        SupabaseStatusText.Text = ok ? msg : $"Failed: {msg}";
        SupabaseStatusText.Foreground = ok ? Brushes.Green : Brushes.DarkRed;
    }

    private void ForgetSupabase_Click(object sender, RoutedEventArgs e)
    {
        _settings.SupabaseUrl = "";
        _settings.SupabaseCachePublicQa = false;
        SupabaseUrlBox.Clear();
        SupabaseKeyBox.Clear();
        SupabaseCacheQaCheck.IsChecked = false;
        _creds.Delete(WindowsCredentialStore.SupabaseAnonKeyTarget);
        RefreshSavedProvidersSummary();
        SupabaseStatusText.Text = "Supabase URL and anon key removed.";
        SupabaseStatusText.Foreground = Brushes.SlateGray;
    }

    private async void SupabaseSignUp_Click(object sender, RoutedEventArgs e)
    {
        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);
        if (!SupabaseClient.IsValidSupabaseUrl(url) || string.IsNullOrWhiteSpace(key))
        {
            AuthStatusText.Text = "Save your Supabase URL and anon key first.";
            return;
        }
        AuthStatusText.Text = "Creating account...";
        var (ok, sess, msg) = await _supabase.SignUpAsync(url, key, AuthEmailBox.Text, AuthPasswordBox.Password);
        if (ok && sess is not null)
        {
            SaveSessionToCreds(sess);
            AuthPasswordBox.Clear();
        }
        AuthStatusText.Text = msg;
        AuthStatusText.Foreground = ok ? Brushes.Green : Brushes.DarkRed;
    }

    private async void SupabaseSignIn_Click(object sender, RoutedEventArgs e)
    {
        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);
        if (!SupabaseClient.IsValidSupabaseUrl(url) || string.IsNullOrWhiteSpace(key))
        {
            AuthStatusText.Text = "Save your Supabase URL and anon key first.";
            return;
        }
        AuthStatusText.Text = "Signing in...";
        var (ok, sess, msg) = await _supabase.SignInAsync(url, key, AuthEmailBox.Text, AuthPasswordBox.Password);
        if (ok && sess is not null)
        {
            SaveSessionToCreds(sess);
            AuthPasswordBox.Clear();
        }
        AuthStatusText.Text = msg;
        AuthStatusText.Foreground = ok ? Brushes.Green : Brushes.DarkRed;
    }

    private async void SupabaseSignOut_Click(object sender, RoutedEventArgs e)
    {
        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);
        var raw = _creds.Read(WindowsCredentialStore.SupabaseSessionTarget);
        var sess = string.IsNullOrWhiteSpace(raw) ? null : SupabaseClient.ParseAuthSession(raw);
        if (sess is not null && SupabaseClient.IsValidSupabaseUrl(url) && !string.IsNullOrWhiteSpace(key))
            await _supabase.SignOutAsync(url, key, sess.AccessToken);
        _creds.Delete(WindowsCredentialStore.SupabaseSessionTarget);
        AuthStatusText.Text = "Signed out.";
        AuthStatusText.Foreground = Brushes.SlateGray;
    }

    private async void CheckQuota_Click(object sender, RoutedEventArgs e)
    {
        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);
        var raw = _creds.Read(WindowsCredentialStore.SupabaseSessionTarget);
        var sess = string.IsNullOrWhiteSpace(raw) ? null : SupabaseClient.ParseAuthSession(raw);
        if (sess is null || !SupabaseClient.IsValidSupabaseUrl(url) || string.IsNullOrWhiteSpace(key))
        {
            AuthStatusText.Text = "Sign in first to view your daily quota.";
            return;
        }
        AuthStatusText.Text = "Checking quota...";
        var q = await _central.GetQuotaAsync(url, key, sess.AccessToken);
        AuthStatusText.Text = q.Message;
        AuthStatusText.Foreground = q.Ok && !q.Shutdown ? Brushes.Green : Brushes.DarkRed;
    }

    private async void DeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        var confirm = System.Windows.MessageBox.Show(
            "Permanently delete your NexPilot account and private synced data? This cannot be undone.",
            "Confirm Account Deletion",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var url = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        var key = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);
        var raw = _creds.Read(WindowsCredentialStore.SupabaseSessionTarget);
        var sess = string.IsNullOrWhiteSpace(raw) ? null : SupabaseClient.ParseAuthSession(raw);
        if (sess is null || !SupabaseClient.IsValidSupabaseUrl(url) || string.IsNullOrWhiteSpace(key))
        {
            AuthStatusText.Text = "Sign in first to delete your account.";
            return;
        }
        var (ok, msg) = await _central.DeleteAccountAsync(url, key, sess.AccessToken);
        if (ok) _creds.Delete(WindowsCredentialStore.SupabaseSessionTarget);
        AuthStatusText.Text = msg;
        AuthStatusText.Foreground = ok ? Brushes.Green : Brushes.DarkRed;
    }

    private void SaveSessionToCreds(SupabaseAuthSession sess)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            access_token = sess.AccessToken,
            refresh_token = sess.RefreshToken,
            expires_at = sess.ExpiresAtUnix,
            user = new { id = sess.UserId, email = sess.Email }
        });
        _creds.Write(WindowsCredentialStore.SupabaseSessionTarget, json);
    }

    private void TestMic_Click(object sender, RoutedEventArgs e)
    {
        if (_testingMic)
        {
            _audio.StopCapture();
            _audio.MicLevelChanged -= OnMicLevel;
            _testingMic = false;
            MicMeter.Value = 0;
            return;
        }
        _audio.MicLevelChanged += OnMicLevel;
        var (ok, err) = _audio.StartCapture(MicCombo.SelectedItem as string);
        if (!ok)
        {
            _audio.MicLevelChanged -= OnMicLevel;
            HealthMic.Text = "Mic: Failed";
            HealthMic.Foreground = Brushes.DarkRed;
            System.Windows.MessageBox.Show(err, "NexPilot Microphone", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _testingMic = true;
        HealthMic.Text = "Mic: Listening";
        HealthMic.Foreground = Brushes.Green;
    }

    private void OnMicLevel(float level)
    {
        Dispatcher.BeginInvoke(() => MicMeter.Value = level);
    }

    private void OpenMicSettings_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
    }

    private async void ConnectGmail_Click(object sender, RoutedEventArgs e)
    {
        var cid = OAuthClientIdBox.Text.Trim();
        var (ok, msg) = await _gmail.ConnectOAuthPkceAsync(
            cid,
            _creds.Read(WindowsCredentialStore.GmailClientSecretTarget),
            url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })
        );
        HealthGmail.Text = ok ? "Gmail API: Connected" : "Gmail API: Failed";
        System.Windows.MessageBox.Show(msg, "NexPilot Gmail", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void DisconnectGmail_Click(object sender, RoutedEventArgs e)
    {
        _gmail.Disconnect();
        HealthGmail.Text = "Gmail API: Disconnected";
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        _settings.StartWithWindows = StartWithWindowsToggle.IsChecked == true;
        _settings.ShowOnDesktop = ShowOnDesktopToggle.IsChecked == true;
        _settings.ListenOnLaunch = ListenOnLaunchToggle.IsChecked == true;
        _settings.ReducedMotion = ReducedMotionCheck.IsChecked == true;
        _settings.PrivacyConsentAccepted = PrivacyConsentCheck.IsChecked == true;
        _settings.PreferredBrowser = BrowserEdge.IsChecked == true ? "edge" : "chrome";
        _settings.GmailMode = GmailApi.IsChecked == true ? "api" : "visible";
        _settings.GmailOAuthClientId = OAuthClientIdBox.Text.Trim();
        _settings.ProxyUrl = ProxyUrlBox.Text.Trim().TrimEnd('/');
        _settings.FirebaseProjectId = FirebaseProjectIdBox.Text.Trim();
        _settings.SupabaseUrl = SupabaseUrlBox.Text.Trim().TrimEnd('/');
        _settings.SupabaseCachePublicQa = SupabaseCacheQaCheck.IsChecked == true;
        _settings.SupabaseSyncHistory = SyncHistoryCheck.IsChecked == true;
        _settings.SelectedMicDevice = MicCombo.SelectedItem as string;
        var sp = SelectedProvider;
        _settings.ActiveAiProvider = sp.Id;
        if (!string.IsNullOrWhiteSpace(ProviderModelBox.Text))
        {
            var m = ProviderModelBox.Text.Trim();
            _settings.ProviderModels[sp.Id] = m;
            if (sp.Id == "gemini") _settings.TextModel = m;
        }
        if (sp.EditableBaseUrl && MultiProviderAiClient.IsValidProviderBaseUrl(ProviderBaseUrlBox.Text))
            _settings.ProviderBaseUrls[sp.Id] = ProviderBaseUrlBox.Text.Trim().TrimEnd('/');

        var ab = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in AddressBookBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx > 0)
            {
                var name = line[..idx].Trim();
                var email = line[(idx + 1)..].Trim();
                if (!string.IsNullOrEmpty(name) && email.Contains('@')) ab[name] = email;
            }
        }
        _settings.AddressBook = ab;

        SettingsSaved?.Invoke(_settings);
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
