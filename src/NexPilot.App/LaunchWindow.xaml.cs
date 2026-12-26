using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NexPilot.Core;

namespace NexPilot.App;

public partial class LaunchWindow : Window
{
    private const string FullSplashTitle = "NexPilot";
    private const string FullSplashSubtitle = "D E S K T O P";

    private readonly NexPilotSettings _settings;
    private readonly ICredentialStore _creds;
    private readonly SupabaseClient _supabase = new();
    private readonly FirebaseAuthClient _firebase = new();
    private readonly DispatcherTimer _splashTimer;
    private readonly DispatcherTimer _typeTimer;
    private int _typeIndex;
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
        ApplyTutorialLanguage();

        _typeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(42) };
        _typeTimer.Tick += (_, _) =>
        {
            _typeIndex++;
            if (_typeIndex <= FullSplashTitle.Length)
            {
                SplashTitleText.Text = FullSplashTitle[.._typeIndex];
                if (_typeIndex == 1) PlaySubtleTone(740, 45, 0.14);
            }
            else if (_typeIndex <= FullSplashTitle.Length + FullSplashSubtitle.Length)
            {
                int subLen = _typeIndex - FullSplashTitle.Length;
                SplashSubtitleText.Text = FullSplashSubtitle[..subLen];
            }
            else
            {
                _typeTimer.Stop();
            }
        };

        _splashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1350) };
        _splashTimer.Tick += (_, _) =>
        {
            _splashTimer.Stop();
            _typeTimer.Stop();
            AdvanceAfterSplash();
        };

        Loaded += (_, _) =>
        {
            if (autoAdvanceSplash)
                PlaySplashSequence();
        };
        Closed += (_, _) =>
        {
            _splashTimer.Stop();
            _typeTimer.Stop();
            _supabase.Dispose();
            _firebase.Dispose();
        };
    }

    private void PlaySplashSequence()
    {
        SplashTitleText.Text = "";
        SplashSubtitleText.Text = "";
        _typeIndex = 0;

        // Orb drops from top and bounces smoothly into place!
        SplashOrbTranslate.Y = -170;
        var drop = new DoubleAnimation(-170, 0, TimeSpan.FromMilliseconds(620))
        {
            EasingFunction = new BounceEase { Bounces = 2, Bounciness = 2.6, EasingMode = EasingMode.EaseOut }
        };
        drop.Completed += (_, _) =>
        {
            PlaySubtleTone(520, 75, 0.18);
            _typeTimer.Start();
        };
        SplashOrbTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, drop);
        PlaySubtleTone(380, 65, 0.10);
        _splashTimer.Start();
    }

    private static void PlaySubtleTone(double freqHz, int durationMs, double volume)
    {
        _ = Task.Run(() =>
        {
            try
            {
                const int sampleRate = 22050;
                int samples = Math.Max(1, sampleRate * durationMs / 1000);
                using var ms = new MemoryStream(44 + samples * 2);
                using var bw = new BinaryWriter(ms);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + samples * 2);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                bw.Write(samples * 2);
                for (int i = 0; i < samples; i++)
                {
                    double env = Math.Sin(Math.PI * i / samples);
                    double s = Math.Sin(2.0 * Math.PI * freqHz * i / sampleRate) * env * volume;
                    bw.Write((short)(s * short.MaxValue));
                }
                ms.Position = 0;
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch { }
        });
    }

    public void ShowScreen(string screenName)
    {
        _splashTimer.Stop();
        _typeTimer.Stop();
        SplashScreen.Visibility = Visibility.Collapsed;
        LoginScreen.Visibility = Visibility.Collapsed;
        StartScreen.Visibility = Visibility.Collapsed;
        QuickApiPanel.Visibility = Visibility.Collapsed;
        MoreMenuBtn.Visibility = Visibility.Collapsed;
        MoreMenuDivider.Visibility = Visibility.Collapsed;

        switch (screenName.Trim().ToLowerInvariant())
        {
            case "splash":
                SplashOrbTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
                SplashOrbTranslate.Y = 0;
                SplashTitleText.Text = FullSplashTitle;
                SplashSubtitleText.Text = FullSplashSubtitle;
                SplashScreen.Visibility = Visibility.Visible;
                break;
            case "login":
                LoginScreen.Visibility = Visibility.Visible;
                break;
            default:
                StartScreen.Visibility = Visibility.Visible;
                MoreMenuBtn.Visibility = Visibility.Visible;
                MoreMenuDivider.Visibility = Visibility.Visible;
                RefreshTutorialGate();
                break;
        }
    }

    private void RefreshTutorialGate()
    {
        bool unlocked = _settings.HasCompletedFirstTutorial;
        StartRingBtn.Opacity = unlocked ? 1.0 : 0.45;
        TutorialCoachBanner.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
        if (!unlocked)
        {
            TutorialCoachText.Text = _settings.TutorialLanguage == "en"
                ? "Step 1: Click ••• above → Tutorials → tap Lesson 1 to unlock Start."
                : "మొదటి దశ: పైన ఉన్న ••• క్లిక్ చేసి → Tutorials → Lesson 1 చూడండి (Start అన్‌లాక్ అవుతుంది).";
        }
    }

    private void ApplyTutorialLanguage()
    {
        bool isTe = _settings.TutorialLanguage != "en";
        var blue = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 144, 255));
        var dark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 32, 47));
        LangTeBtn.Background = isTe ? blue : dark;
        LangEnBtn.Background = isTe ? dark : blue;

        Tut1Title.Text = isTe ? "1. యాప్స్ ఓపెన్ & క్లోజ్ (మొదట తప్పనిసరి)" : "1. Open & Close Apps (Required First)";
        Tut1Desc.Text = isTe
            ? "ఓపెన్, క్లోజ్, స్క్రోల్, వాల్యూమ్ — ఉచితంగా 1-2 సెకన్లలో. ఇది క్లిక్ చేస్తే Start అన్‌లాక్!"
            : "Open/close apps, scroll, volume in 1-2s. Click to unlock Start!";
        Tut2Title.Text = isTe ? "2. మెయిల్ ట్రాన్స్‌లేట్ & డ్రాఫ్ట్" : "2. Email Translate & Draft";
        Tut2Desc.Text = isTe
            ? "తెలుగులో చెబితే ఇంగ్లీష్ / హిందీలోకి మార్చి మెయిల్ డ్రాఫ్ట్ (కన్ఫర్మ్ తర్వాతే సెండ్)."
            : "Speak in Telugu to draft English/Hindi emails (always confirms before send).";
        Tut3Title.Text = isTe ? "3. బ్లెండర్, యూనిటీ & Linux గైడ్" : "3. 3D Blender, Unity & Linux Guide";
        Tut3Desc.Text = isTe
            ? "3D మోడల్స్, సాఫ్ట్‌వేర్ ఇన్‌స్టాల్ సెర్చ్ & Linux ప్రాక్టీస్ లెసన్స్."
            : "3D models, Microsoft Store/winget search, and beginner Linux tutor.";
        RefreshTutorialGate();
    }

    private void AdvanceAfterSplash()
    {
        var fbRaw = _creds.Read(WindowsCredentialStore.FirebaseSessionTarget);
        var fbSess = string.IsNullOrWhiteSpace(fbRaw) ? null : FirebaseAuthClient.ParseAuthResponse(fbRaw);
        var savedRaw = _creds.Read(WindowsCredentialStore.SupabaseSessionTarget);
        var sess = string.IsNullOrWhiteSpace(savedRaw) ? null : SupabaseClient.ParseAuthSession(savedRaw);
        // Once logged in, NEVER show Login Screen again — Splash -> glowing Start ring!
        if (_settings.HasCompletedLogin || fbSess is not null || sess is not null)
            ShowScreen("start");
        else
            ShowScreen("login");
    }

    private void CompleteLoginAndGoStart()
    {
        _settings.HasCompletedLogin = true;
        SettingsUpdated?.Invoke(_settings);
        ShowScreen("start");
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
        var fbKey = _creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget);

        // 1. Preferred: Firebase Authentication (Email/Password)
        if (FirebaseAuthClient.IsValidApiKey(fbKey))
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pwd))
            {
                SetAuthMessage("Enter email and password, or continue with Vercel Proxy.");
                return;
            }
            AuthSubmitBtn.IsEnabled = false;
            SetAuthMessage(_isSignUpMode ? "Creating Firebase account..." : "Signing in with Firebase...");
            try
            {
                var fbRes = _isSignUpMode
                    ? await _firebase.SignUpAsync(fbKey!, email, pwd)
                    : await _firebase.SignInAsync(fbKey!, email, pwd);
                if (fbRes.Ok && fbRes.Session is not null)
                {
                    _creds.Write(WindowsCredentialStore.FirebaseSessionTarget, FirebaseAuthClient.SerializeSession(fbRes.Session));
                    CompleteLoginAndGoStart();
                    return;
                }
                SetAuthMessage(fbRes.Message);
                return;
            }
            finally
            {
                AuthSubmitBtn.IsEnabled = true;
            }
        }

        // 2. Legacy optional fallback: Supabase Auth if configured
        var sbUrl = _settings.SupabaseUrl?.Trim();
        var sbKey = _creds.Read(WindowsCredentialStore.SupabaseAnonKeyTarget);
        if (!SupabaseClient.IsValidSupabaseUrl(sbUrl) || string.IsNullOrWhiteSpace(sbKey))
        {
            SetAuthMessage("Add your Firebase Web API key in Settings > Setup (or configure Supabase) to enable account sign-in.");
            return;
        }
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pwd))
        {
            SetAuthMessage("Enter email and password.");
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
                CompleteLoginAndGoStart();
                return;
            }
            SetAuthMessage(res.Message);
        }
        finally
        {
            AuthSubmitBtn.IsEnabled = true;
        }
    }

    private void GoogleSignIn_Click(object sender, RoutedEventArgs e) => _ = RunBrowserProviderSignInAsync("google");

    private void AppleSignIn_Click(object sender, RoutedEventArgs e) => _ = RunBrowserProviderSignInAsync("apple");

    private async Task RunBrowserProviderSignInAsync(string provider)
    {
        var fbKey = _creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget);
        var projectId = string.IsNullOrWhiteSpace(_settings.FirebaseProjectId) ? "nexpilotdesktop" : _settings.FirebaseProjectId.Trim();
        var authDomain = string.IsNullOrWhiteSpace(_settings.FirebaseAuthDomain) ? $"{projectId}.firebaseapp.com" : _settings.FirebaseAuthDomain.Trim();
        if (!FirebaseAuthClient.IsValidApiKey(fbKey))
        {
            SetAuthMessage("Open Settings → Setup → Firebase Auth and paste your Web API Key (AIza...) once first, then click Continue with " + (provider == "apple" ? "Apple." : "Google."));
            SettingsRequested?.Invoke();
            return;
        }

        AuthSubmitBtn.IsEnabled = false;
        SetAuthMessage($"Opening browser for {(provider == "apple" ? "Apple" : "Google")} Sign-In...");
        try
        {
            var res = await _firebase.SignInWithBrowserPopupAsync(
                fbKey!,
                authDomain,
                projectId,
                _settings.FirebaseAppId,
                provider,
                url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }));

            if (res.Ok && res.Session is not null)
            {
                _creds.Write(WindowsCredentialStore.FirebaseSessionTarget, FirebaseAuthClient.SerializeSession(res.Session));
                CompleteLoginAndGoStart();
                return;
            }
            SetAuthMessage(res.Message);
        }
        finally
        {
            AuthSubmitBtn.IsEnabled = true;
        }
    }

    private async void ForgotPassword_Click(object sender, RoutedEventArgs e)
    {
        var fbKey = _creds.Read(WindowsCredentialStore.FirebaseApiKeyTarget);
        if (FirebaseAuthClient.IsValidApiKey(fbKey))
        {
            AuthSubmitBtn.IsEnabled = false;
            try
            {
                var (_, msg) = await _firebase.SendPasswordResetAsync(fbKey!, EmailBox.Text.Trim());
                SetAuthMessage(msg);
            }
            finally
            {
                AuthSubmitBtn.IsEnabled = true;
            }
            return;
        }
        SetAuthMessage("Add your Firebase Web API key in Settings > Setup to enable password resets.");
    }

    private void SkipToStart_Click(object sender, RoutedEventArgs e) => ShowScreen("start");

    private void StartNexPilot_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.HasCompletedFirstTutorial)
        {
            // Enforce mandatory first tutorial click! Open ••• directly on Tutorials tab.
            QuickApiPanel.Visibility = Visibility.Visible;
            ShowQuickTab(showTutorials: true);
            TutorialCoachBanner.Visibility = Visibility.Visible;
            PlaySubtleTone(460, 70, 0.16);
            return;
        }
        Hide();
        StartRequested?.Invoke();
    }

    public void OpenTutorialsForPreview()
    {
        ShowScreen("start");
        QuickApiPanel.Visibility = Visibility.Visible;
        ShowQuickTab(showTutorials: true);
        TutorialLesson1_Click(this, new RoutedEventArgs());
    }

    private void MoreMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        QuickApiPanel.Visibility = QuickApiPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (QuickApiPanel.Visibility == Visibility.Visible)
            ShowQuickTab(showTutorials: !_settings.HasCompletedFirstTutorial);
    }

    private void ShowQuickTab(bool showTutorials)
    {
        var blue = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(14, 144, 255));
        var dark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 32, 47));
        TutorialsTabPanel.Visibility = showTutorials ? Visibility.Visible : Visibility.Collapsed;
        CustomApiTabPanel.Visibility = showTutorials ? Visibility.Collapsed : Visibility.Visible;
        TabTutorialsBtn.Background = showTutorials ? blue : dark;
        TabCustomApiBtn.Background = showTutorials ? dark : blue;
    }

    private void TabTutorials_Click(object sender, RoutedEventArgs e) => ShowQuickTab(showTutorials: true);
    private void TabCustomApi_Click(object sender, RoutedEventArgs e) => ShowQuickTab(showTutorials: false);

    private void TutorialLangTe_Click(object sender, RoutedEventArgs e)
    {
        _settings.TutorialLanguage = "te";
        ApplyTutorialLanguage();
        SettingsUpdated?.Invoke(_settings);
    }

    private void TutorialLangEn_Click(object sender, RoutedEventArgs e)
    {
        _settings.TutorialLanguage = "en";
        ApplyTutorialLanguage();
        SettingsUpdated?.Invoke(_settings);
    }

    private void TutorialLesson1_Click(object sender, RoutedEventArgs e)
    {
        bool isTe = _settings.TutorialLanguage != "en";
        TutorialPreviewCard.Visibility = Visibility.Visible;
        TutorialPreviewTitle.Text = isTe ? "లెసన్ 1: బేసిక్ వాయిస్ కమాండ్స్ (Start అన్‌లాక్ అయింది!)" : "Lesson 1: Voice Basics (Start Unlocked!)";
        TutorialPreviewSteps.Text = isTe
            ? "• 'Open Chrome' / 'క్రోమ్ ఓపెన్ చేయి'\n• 'Close Notepad' / 'స్క్రోల్ డౌన్'\n• 'Volume up' / 'బ్యాటరీ ఎంత'\n• 'Stop' / 'ఆపు' — వెంటనే ఆగుతుంది."
            : "• Say 'Open Chrome' or 'Close Notepad'\n• Say 'Scroll down' or 'Volume up'\n• Say 'Battery status'\n• Say 'Stop' anytime to cancel instantly.";

        if (!_settings.HasCompletedFirstTutorial)
        {
            _settings.HasCompletedFirstTutorial = true;
            RefreshTutorialGate();
            PlaySubtleTone(880, 90, 0.16);
            SettingsUpdated?.Invoke(_settings);
        }
    }

    private void TutorialLesson2_Click(object sender, RoutedEventArgs e)
    {
        bool isTe = _settings.TutorialLanguage != "en";
        TutorialPreviewCard.Visibility = Visibility.Visible;
        TutorialPreviewTitle.Text = isTe ? "లెసన్ 2: మెయిల్ ట్రాన్స్‌లేషన్ & సేఫ్ సెండ్" : "Lesson 2: Email Translation & Safe Send";
        TutorialPreviewSteps.Text = isTe
            ? "• 'రేపు లీవ్ కావాలని ఇంగ్లీష్‌లో మెయిల్ రాయి'\n• 'హిందీలో మెయిల్ డ్రాఫ్ట్ చేయి'\n• స్క్రీన్‌పై ప్రివ్యూ చూశాక మాత్రమే 'Send now' అనండి."
            : "• 'Draft an email in English asking for leave tomorrow'\n• 'Translate from Telugu to Hindi and draft mail'\n• Review draft visibly, then say 'Send now'.";
    }

    private void TutorialLesson3_Click(object sender, RoutedEventArgs e)
    {
        bool isTe = _settings.TutorialLanguage != "en";
        TutorialPreviewCard.Visibility = Visibility.Visible;
        TutorialPreviewTitle.Text = isTe ? "లెసన్ 3: 3D, ఇన్‌స్టాల్ & Linux ట్యూటర్" : "Lesson 3: 3D Studio, Install & Linux Tutor";
        TutorialPreviewSteps.Text = isTe
            ? "• 'బ్లెండర్‌లో కారు మోడల్ తయారు చేయి'\n• 'Install Blender' / 'Download ChatGPT'\n• 'Learn Kali Linux' → 'linux practice pwd'"
            : "• 'Create a car in Blender' / 'Create racing game in Unity'\n• 'Install Blender' (opens Store + official link)\n• 'Learn Kali Linux' → 'linux practice pwd'";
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
