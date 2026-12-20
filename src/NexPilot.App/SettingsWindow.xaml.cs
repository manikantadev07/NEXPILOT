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
    private readonly GmailApiClient _gmail;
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

        bool hasGemini = !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.GeminiTarget));
        bool hasProxy = GeminiClient.IsValidProxyUrl(settings.ProxyUrl) && !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget));
        HealthText.Text = hasGemini ? "Gemini Text: Key saved" : hasProxy ? "Gemini Text: Proxy saved" : "Gemini Text: Missing key";
        HealthLive.Text = hasGemini ? "Live Audio: Key saved" : hasProxy ? "Live Audio: Proxy saved" : "Live Audio: Missing key";
        HealthGmail.Text = settings.GmailMode == "api"
            ? (_gmail.HasStoredToken ? "Gmail API: Connected" : "Gmail API: Not connected")
            : "Gmail: Visible mode";

        PreviewKeyDown += SettingsWindow_PreviewKeyDown;
        Closed += (_, _) =>
        {
            if (_testingMic) { _audio.StopCapture(); _testingMic = false; }
            _audio.MicLevelChanged -= OnMicLevel;
            _gemini.Dispose();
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

    private void GetApiKey_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true });
    }

    private async void TestGemini_Click(object sender, RoutedEventArgs e)
    {
        var key = string.IsNullOrWhiteSpace(GeminiKeyBox.Password)
            ? _creds.Read(WindowsCredentialStore.GeminiTarget)
            : GeminiKeyBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            GeminiStatusText.Text = "Enter or save a Gemini API key first.";
            return;
        }
        GeminiStatusText.Text = $"Testing {_settings.TextModel}...";
        var res = await _gemini.TestTextConnectionAsync(key, _settings.TextModel);
        if (res.Ok)
        {
            HealthText.Text = "Gemini Text: Ready";
            HealthText.Foreground = Brushes.Green;
            GeminiStatusText.Text = $"Connected to {_settings.TextModel}: {res.Text.Trim()}";
        }
        else
        {
            HealthText.Text = "Gemini Text: Failed";
            HealthText.Foreground = Brushes.DarkRed;
            GeminiStatusText.Text = $"Failed: {res.Error}";
        }
    }

    private void SaveGemini_Click(object sender, RoutedEventArgs e)
    {
        var key = GeminiKeyBox.Password.Trim();
        if (string.IsNullOrEmpty(key))
        {
            GeminiStatusText.Text = "Paste a key first.";
            return;
        }
        _creds.Write(WindowsCredentialStore.GeminiTarget, key);
        GeminiKeyBox.Clear();
        HealthText.Text = "Gemini Text: Key saved";
        HealthLive.Text = "Live Audio: Key saved";
        GeminiStatusText.Text = "Saved securely in Windows Credential Manager (NexPilot/Gemini).";
    }

    private void ForgetGemini_Click(object sender, RoutedEventArgs e)
    {
        _creds.Delete(WindowsCredentialStore.GeminiTarget);
        GeminiKeyBox.Clear();
        bool hasProxy = GeminiClient.IsValidProxyUrl(_settings.ProxyUrl) && !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget));
        HealthText.Text = hasProxy ? "Gemini Text: Proxy saved" : "Gemini Text: Missing key";
        HealthLive.Text = hasProxy ? "Live Audio: Proxy saved" : "Live Audio: Missing key";
        GeminiStatusText.Text = "Gemini API key removed from Credential Manager.";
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
        HealthText.Text = hasToken ? "Gemini Text: Proxy saved" : HealthText.Text;
        HealthLive.Text = hasToken ? "Live Audio: Proxy saved" : HealthLive.Text;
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
        ProxyStatusText.Text = "Proxy URL and token removed.";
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
        _settings.SelectedMicDevice = MicCombo.SelectedItem as string;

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
