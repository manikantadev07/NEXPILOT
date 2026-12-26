using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NexPilot.Core;

namespace NexPilot.App;

public partial class LaunchWindow : Window
{
    private readonly NexPilotSettings _settings;
    private readonly ICredentialStore _creds;
    private readonly SupabaseClient _supabase = new();
    private readonly DispatcherTimer _splashTimer;
    private bool _isSignUpMode;
    private bool _passwordVisible;

    public event Action? StartRequested;
    public event Action? SettingsRequested;
    public event Action<NexPilotSettings>? SettingsUpdated;

    public LaunchWindow(NexPilotSettings settings, ICredentialStore creds, bool autoAdvanceSplash = true)
    {
        InitializeComponent();
        _settings = settings;
        _creds = creds;

        QuickProviderCombo.ItemsSource = AiProviderCatalog.All;
        QuickProviderCombo.DisplayMemberPath = nameof(AiProviderProfile.DisplayName);
        QuickProviderCombo.SelectedValuePath = nameof(AiProviderProfile.Id);
        QuickProviderCombo.SelectedValue = AiProviderCatalog.GetOrDefault(settings.ActiveAiProvider).Id;

        _splashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _splashTimer.Tick += (_, _) =>
        {
            _splashTimer.Stop();
            AdvanceAfterSplash();
        };

        Loaded += (_, _) =>
        {
            if (autoAdvanceSplash)
                _splashTimer.Start();
        };
        Closed += (_, _) =>
        {
            _splashTimer.Stop();
            _supabase.Dispose();
        };
    }

    public void ShowScreen(string screenName)
    {
        _splashTimer.Stop();
        SplashScreen.Visibility = Visibility.Collapsed;
        LoginScreen.Visibility = Visibility.Collapsed;
        StartScreen.Visibility = Visibility.Collapsed;
        QuickApiPanel.Visibility = Visibility.Collapsed;
        MoreMenuBtn.Visibility = Visibility.Collapsed;
        MoreMenuDivider.Visibility = Visibility.Collapsed;

        switch (screenName.Trim().ToLowerInvariant())
        {
            case "splash":
                SplashScreen.Visibility = Visibility.Visible;
                break;
            case "login":
                LoginScreen.Visibility = Visibility.Visible;
                break;
            default:
                StartScreen.Visibility = Visibility.Visible;
                MoreMenuBtn.Visibility = Visibility.Visible;
                MoreMenuDivider.Visibility = Visibility.Visible;
                break;
        }
    }

    private void AdvanceAfterSplash()
    {
        var savedRaw = _creds.Read(WindowsCredentialStore.SupabaseSessionTarget);
        var sess = string.IsNullOrWhiteSpace(savedRaw) ? null : SupabaseClient.ParseAuthSession(savedRaw);
        bool hasVercelProxy = GeminiClient.IsValidProxyUrl(_settings.ProxyUrl) &&
                              !string.IsNullOrWhiteSpace(_creds.Read(WindowsCredentialStore.ProxyTokenTarget));
        if (sess is not null || hasVercelProxy)
            ShowScreen("start");
        else
            ShowScreen("login");
    }

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    private void TogglePassword_Click(object sender, RoutedEventArgs e)
    {
        _passwordVisible = !_passwordVisible;
        if (_passwordVisible)
        {
            PasswordVisibleBox.Text = PasswordBox.Password;
            PasswordVisibleBox.Visibility = Visibility.Visible;
            PasswordBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            PasswordBox.Password = PasswordVisibleBox.Text;
            PasswordBox.Visibility = Visibility.Visible;
            PasswordVisibleBox.Visibility = Visibility.Collapsed;
        }
    }

    private void ToggleAuthMode_Click(object sender, RoutedEventArgs e)
    {
        _isSignUpMode = !_isSignUpMode;
        AuthHeading.Text = _isSignUpMode ? "Create NexPilot account" : "Sign in to NexPilot";
        AuthSubmitBtn.Content = _isSignUpMode ? "Sign Up" : "Sign In";
        AuthSwitchLabel.Text = _isSignUpMode ? "Already have an account? " : "Don't have an account? ";
        AuthSwitchBtn.Content = _isSignUpMode ? "Sign in" : "Sign up";
        SetAuthMessage("");
    }

    private void SetAuthMessage(string msg)
    {
        AuthMessageText.Text = msg;
        AuthMessageText.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var email = EmailBox.Text.Trim();
        var pwd = _passwordVisible ? PasswordVisibleBox.Text : PasswordBox.Password;
        var sbUrl = _settings.SupabaseUrl?.Trim();
        var sbKey = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);

        if (!SupabaseClient.IsValidSupabaseUrl(sbUrl) || string.IsNullOrWhiteSpace(sbKey))
        {
            // Vercel Proxy mode requires no Supabase login — proceed smoothly to Start screen!
            ShowScreen("start");
            return;
        }
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pwd))
        {
            SetAuthMessage("Enter email and password, or continue with Vercel Proxy.");
            return;
        }

        AuthSubmitBtn.IsEnabled = false;
        SetAuthMessage(_isSignUpMode ? "Creating account..." : "Signing in...");
        try
        {
            var res = _isSignUpMode
                ? await _supabase.SignUpAsync(sbUrl!, sbKey!, email, pwd)
                : await _supabase.SignInAsync(sbUrl!, sbKey!, email, pwd);

            if (res.Ok && res.Session is not null)
            {
                _creds.Write(WindowsCredentialStore.SupabaseSessionTarget, System.Text.Json.JsonSerializer.Serialize(new
                {
                    access_token = res.Session.AccessToken,
                    refresh_token = res.Session.RefreshToken,
                    expires_at = res.Session.ExpiresAtUnix,
                    user = new { id = res.Session.UserId, email = res.Session.Email }
                }));
                ShowScreen("start");
                return;
            }
            SetAuthMessage(res.Message);
        }
        finally
        {
            AuthSubmitBtn.IsEnabled = true;
        }
    }

    private void GoogleSignIn_Click(object sender, RoutedEventArgs e)
    {
        SetAuthMessage("Google OAuth needs Supabase OAuth setup. Use Vercel Proxy below or email sign-in.");
    }

    private void AppleSignIn_Click(object sender, RoutedEventArgs e)
    {
        SetAuthMessage("Apple Sign-In needs Supabase OAuth setup. Use Vercel Proxy below or email sign-in.");
    }

    private void ForgotPassword_Click(object sender, RoutedEventArgs e)
    {
        SetAuthMessage("Use 'Continue with Vercel Proxy / Local' below, or reset your password in Settings.");
    }

    private void SkipToStart_Click(object sender, RoutedEventArgs e) => ShowScreen("start");

    private void StartNexPilot_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        StartRequested?.Invoke();
    }

    private void MoreMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        QuickApiPanel.Visibility = QuickApiPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void QuickProviderCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var p = QuickProviderCombo.SelectedItem as AiProviderProfile;
        if (p is null) return;
        QuickDetectBadge.Text = "Model: Auto";
        QuickApiStatus.Text = $"Auto-selects best {p.DisplayName} model.";
    }

    private void QuickApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        var detectedId = AiProviderCatalog.DetectProviderIdFromKey(QuickApiKeyBox.Password);
        if (!string.IsNullOrEmpty(detectedId))
        {
            QuickProviderCombo.SelectedValue = detectedId;
            var prof = AiProviderCatalog.GetOrDefault(detectedId);
            QuickDetectBadge.Text = $"Auto: {prof.DisplayName.Split(' ')[0]}";
        }
        else
        {
            QuickDetectBadge.Text = "Model: Auto";
        }
    }

    private void QuickSaveKey_Click(object sender, RoutedEventArgs e)
    {
        var profile = QuickProviderCombo.SelectedItem as AiProviderProfile;
        var key = QuickApiKeyBox.Password.Trim();
        if (profile is null) return;

        if (profile.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            QuickApiStatus.Text = "Please paste your API key first.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrEmpty(profile.CredentialTarget))
            _creds.Write(profile.CredentialTarget, key);

        // Auto-select provider + default model (user NEVER has to type a model name!)
        _settings.CentralManagedMode = false;
        _settings.ActiveAiProvider = profile.Id;
        _settings.ProviderModels[profile.Id] = profile.DefaultModel;
        if (profile.Id == "gemini") _settings.TextModel = profile.DefaultModel;
        QuickApiKeyBox.Clear();
        QuickApiStatus.Text = $"Saved securely! Active: {profile.DisplayName} (auto model).";
        SettingsUpdated?.Invoke(_settings);
    }

    private void OpenFullSettings_Click(object sender, RoutedEventArgs e)
    {
        QuickApiPanel.Visibility = Visibility.Collapsed;
        SettingsRequested?.Invoke();
    }
}
