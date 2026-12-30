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
        VisualSharingCheck.IsChecked = settings.VisualSharingEnabled;
        ScreenControlCheck.IsChecked = settings.ScreenControlPermissionGranted;
        ReducedMotionCheck.IsChecked = settings.ReducedMotion;
        PrivacyConsentCheck.IsChecked = settings.PrivacyConsentAccepted;
        BrowserChrome.IsChecked = settings.PreferredBrowser != "edge";
        BrowserEdge.IsChecked = settings.PreferredBrowser == "edge";
        GmailVisible.IsChecked = settings.GmailMode != "api";
        GmailApi.IsChecked = settings.GmailMode == "api";
        OAuthClientIdBox.Text = settings.GmailOAuthClientId ?? "";
        AddressBookBox.Text = string.Join(Environment.NewLine, settings.AddressBook.Select(kv => $"{kv.Key} = {kv.Value}"));

        var fbSessRaw = _creds.Read(WindowsCredentialStore.FirebaseSessionTarget);
        var fbSess = string.IsNullOrWhiteSpace(fbSessRaw) ? null : FirebaseAuthClient.ParseAuthResponse(fbSessRaw);
        FirebaseStatusText.Text = fbSess is not null
            ? $"Signed in as {(string.IsNullOrWhiteSpace(fbSess.Email) ? fbSess.UserId : fbSess.Email)}"
            : "Signed out.";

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
        RefreshHealthPills();

        PreviewKeyDown += SettingsWindow_PreviewKeyDown;
        Closed += (_, _) =>
        {
            if (_testingMic) { _audio.StopCapture(); _testingMic = false; }
            _audio.MicLevelChanged -= OnMicLevel;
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

    private void RefreshHealthPills()
    {
        var active = AiProviderCatalog.GetOrDefault(_settings.ActiveAiProvider);
        bool hasKey = !active.RequiresKey || (!string.IsNullOrEmpty(active.CredentialTarget) && !string.IsNullOrWhiteSpace(_creds.Read(active.CredentialTarget)));
        bool hasProxy = GeminiClient.IsValidProxyUrl(_settings.ProxyUrl) && !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget));

        HealthText.Text = hasKey ? $"AI Text: {active.DisplayName}" : (hasProxy ? "AI Text: Proxy Ready" : "AI Text: Local only");
        HealthText.Foreground = (hasKey || hasProxy) ? Brushes.Green : Brushes.SlateGray;

        bool hasGemini = !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.GeminiTarget));
        HealthLive.Text = hasGemini ? "Live Audio: Ready" : (hasProxy ? "Live Audio: Proxy" : "Live Audio: Add key in •••");
        HealthLive.Foreground = (hasGemini || hasProxy) ? Brushes.Green : Brushes.SlateGray;

        HealthGmail.Text = _settings.GmailMode == "api"
            ? (_gmail.HasStoredToken ? "Gmail API: Connected" : "Gmail API: Not connected")
            : "Gmail: Visible mode";
    }

    private void SignOutFirebase_Click(object sender, RoutedEventArgs e)
    {
        _creds.Delete(WindowsCredentialStore.FirebaseSessionTarget);
        _settings.HasCompletedLogin = false;
        FirebaseStatusText.Text = "Signed out.";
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
        _settings.VisualSharingEnabled = VisualSharingCheck.IsChecked == true;
        _settings.ScreenControlPermissionGranted = ScreenControlCheck.IsChecked == true;
        _settings.ReducedMotion = ReducedMotionCheck.IsChecked == true;
        _settings.PrivacyConsentAccepted = PrivacyConsentCheck.IsChecked == true;
        _settings.PreferredBrowser = BrowserEdge.IsChecked == true ? "edge" : "chrome";
        _settings.GmailMode = GmailApi.IsChecked == true ? "api" : "visible";
        _settings.GmailOAuthClientId = OAuthClientIdBox.Text.Trim();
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
