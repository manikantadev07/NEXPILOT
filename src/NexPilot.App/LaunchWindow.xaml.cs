using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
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
    private readonly FirebaseAuthClient _firebase = new();
    private readonly ResourceDownloadManager _downloader = new();
    private HardwareProfile? _detectedHw;
    private ResourceTierPlan? _currentTierPlan;
    private bool _dlUiInitialized;
    private readonly DispatcherTimer _splashTimer;
    private readonly DispatcherTimer _typeTimer;
    private int _typeIndex;
    private bool _isSignUpMode;
    private bool _passwordVisible;
    private bool _onboardingPlaying;
    private bool _onboardingLoaded;
    private readonly HashSet<string> _revealedVaultIds = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _previewVaultSecrets;

    public event Action? StartRequested;
    public event Action<NexPilotSettings>? SettingsUpdated;
    public event Action? ClearAnnotationsRequested;

    public LaunchWindow(NexPilotSettings settings, ICredentialStore creds, bool autoAdvanceSplash = true)
    {
        InitializeComponent();
        _settings = settings;
        _creds = creds;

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
            if (OfflinePolicy.AllowsNetwork(_settings))
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var (pUrl, _) = EmbeddedFirebaseConfig.LoadProxyAuth(_settings, _creds);
                        using var gc = new GeminiClient();
                        await gc.WarmUpProxyAsync(pUrl);
                    }
                    catch { }
                });
            }
            if (autoAdvanceSplash)
                PlaySplashSequence();
        };
        Closed += (_, _) =>
        {
            _splashTimer.Stop();
            _typeTimer.Stop();
            _downloader.Dispose();
            _firebase.Dispose();
        };
    }

    private void PlaySplashSequence()
    {
        SplashTitleText.Text = "";
        SplashSubtitleText.Text = "";
        _typeIndex = 0;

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
                bw.Write((short)1);
                bw.Write((short)1);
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
        InternalSettingsScreen.Visibility = Visibility.Collapsed;
        DocsPoliciesScreen.Visibility = Visibility.Collapsed;
        OnboardingVideoScreen.Visibility = Visibility.Collapsed;
        DownloadingResourcesScreen.Visibility = Visibility.Collapsed;
        StopOnboardingVideo();
        PongGame.SetActive(false);
        TopAccountChip.Visibility = Visibility.Collapsed;
        MoreMenuBtn.Visibility = Visibility.Collapsed;
        MoreMenuDivider.Visibility = Visibility.Collapsed;
        TopBrandLogo.Visibility = Visibility.Collapsed;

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
                TopBrandLogo.Visibility = Visibility.Visible;
                LoginScreen.Visibility = Visibility.Visible;
                break;
            case "onboarding":
                TopBrandLogo.Visibility = Visibility.Visible;
                StartScreen.Visibility = Visibility.Visible;
                OnboardingVideoScreen.Visibility = Visibility.Visible;
                LoadAndPlayOnboardingVideo();
                break;
            case "downloads":
                InitializeDownloadScreenUi();
                RefreshTopAccountChip();
                TopBrandLogo.Visibility = Visibility.Visible;
                DownloadingResourcesScreen.Visibility = Visibility.Visible;
                PongDrawer.Visibility = Visibility.Collapsed;
                PongGame.SetActive(false);
                TopAccountChip.Visibility = Visibility.Visible;
                MoreMenuBtn.Visibility = Visibility.Visible;
                MoreMenuDivider.Visibility = Visibility.Visible;
                break;
            case "settings":
                LoadInternalSettingsUi();
                RefreshTopAccountChip();
                TopBrandLogo.Visibility = Visibility.Visible;
                StartScreen.Visibility = Visibility.Visible;
                InternalSettingsScreen.Visibility = Visibility.Visible;
                TopAccountChip.Visibility = Visibility.Visible;
                MoreMenuBtn.Visibility = Visibility.Visible;
                MoreMenuDivider.Visibility = Visibility.Visible;
                break;
            case "docs":
                RefreshTopAccountChip();
                TopBrandLogo.Visibility = Visibility.Visible;
                StartScreen.Visibility = Visibility.Visible;
                DocsPoliciesScreen.Visibility = Visibility.Visible;
                TopAccountChip.Visibility = Visibility.Visible;
                MoreMenuBtn.Visibility = Visibility.Visible;
                MoreMenuDivider.Visibility = Visibility.Visible;
                break;
            default:
                RefreshTopAccountChip();
                TopBrandLogo.Visibility = Visibility.Visible;
                StartScreen.Visibility = Visibility.Visible;
                TopAccountChip.Visibility = Visibility.Visible;
                MoreMenuBtn.Visibility = Visibility.Visible;
                MoreMenuDivider.Visibility = Visibility.Visible;
                break;
        }
    }

    public void OpenInternalSettings() => ShowScreen("settings");

    public void OpenOnboardingForPreview() => ShowScreen("onboarding");

    public void OpenDownloadResourcesForPreview()
    {
        ShowScreen("downloads");
        DlTierCombo.SelectedItem = ResourceTierId.Balanced;
        DlSubtitleText.Text = "Your screen and voice stay here. Works offline once downloaded.";
        DlRamChip.Text = "16 GB";
        DlRamNeedText.Text = "Needs 8 GB";
        DlDiskChip.Text = "151.7 GB free";
        DlDiskNeedText.Text = "Needs 3 GB free";
        DlItemNameText.Text = "Qwen3-4B (Offline Pack)";
        DlStatusDetailText.Text = "Good at offline commands and local editing. Optional cloud AI helps with longer web tasks.";
        DlSpeedEtaText.Text = "2.04 GB of 3.00 GB";
        UpdateDlProgressVisual(68.0);
        DlLiquidRing.PoseForPreview(68.0);
        DlStartBtn.Content = "Continue while it downloads";
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
    }

    // Kept for verify-launch-ui screenshot compatibility
    public void OpenTutorialsForPreview()
    {
        ShowScreen("settings");
        ShowSettingsSubPage("menu");
        _settings.CustomApiKeys =
        [
            new CustomApiKeyEntry { Id = "prev1", ProviderId = "groq", Label = "Fast Key 1" },
            new CustomApiKeyEntry { Id = "prev2", ProviderId = "gemini", Label = "Main Gemini" }
        ];
        _previewVaultSecrets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prev1"] = "demo-preview-placeholder-0001",
            ["prev2"] = "demo-preview-placeholder-0002"
        };
        RenderVaultKeys();
    }

    private static string? FindOnboardingVideoPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var candidates = new[]
        {
            Path.Combine(appData, "NexPilot", "onboarding.mp4"),
            Path.Combine(AppContext.BaseDirectory, "Assets", "onboarding.mp4"),
            Path.Combine(AppContext.BaseDirectory, "onboarding.mp4")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private void LoadAndPlayOnboardingVideo()
    {
        var videoPath = FindOnboardingVideoPath();
        if (videoPath is not null)
        {
            try
            {
                OnboardingPlaceholder.Visibility = Visibility.Collapsed;
                OnboardingMedia.Visibility = Visibility.Visible;
                OnboardingControlsBar.Visibility = Visibility.Visible;
                OnboardingMedia.Source = new Uri(videoPath, UriKind.Absolute);
                OnboardingMedia.Position = TimeSpan.Zero;
                OnboardingMedia.Play();
                _onboardingLoaded = true;
                _onboardingPlaying = true;
                OnboardingPlayPauseBtn.Content = "Pause";
                OnboardingStatusText.Text = $"Playing {Path.GetFileName(videoPath)}";
                return;
            }
            catch { }
        }
        _onboardingLoaded = false;
        _onboardingPlaying = false;
        OnboardingMedia.Visibility = Visibility.Collapsed;
        OnboardingControlsBar.Visibility = Visibility.Collapsed;
        OnboardingPlaceholder.Visibility = Visibility.Visible;
        OnboardingStatusText.Text = "Shown only once for first-time setup";
    }

    private void StopOnboardingVideo()
    {
        try
        {
            if (_onboardingLoaded)
            {
                OnboardingMedia.Stop();
                _onboardingPlaying = false;
            }
        }
        catch { }
    }

    private void OnboardingMedia_MediaEnded(object sender, RoutedEventArgs e)
    {
        _onboardingPlaying = false;
        OnboardingPlayPauseBtn.Content = "Play";
        OnboardingStatusText.Text = "Video finished — click Paste API Key or Skip & Start.";
    }

    private void OnboardingMedia_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _onboardingLoaded = false;
        _onboardingPlaying = false;
        OnboardingMedia.Visibility = Visibility.Collapsed;
        OnboardingControlsBar.Visibility = Visibility.Collapsed;
        OnboardingPlaceholder.Visibility = Visibility.Visible;
        OnboardingStatusText.Text = "Could not play onboarding.mp4 — showing quick setup steps.";
    }

    private void OnboardingPlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (!_onboardingLoaded) return;
        if (_onboardingPlaying)
        {
            OnboardingMedia.Pause();
            _onboardingPlaying = false;
            OnboardingPlayPauseBtn.Content = "Play";
        }
        else
        {
            OnboardingMedia.Play();
            _onboardingPlaying = true;
            OnboardingPlayPauseBtn.Content = "Pause";
        }
    }

    private void OnboardingReplay_Click(object sender, RoutedEventArgs e)
    {
        if (!_onboardingLoaded) return;
        OnboardingMedia.Position = TimeSpan.Zero;
        OnboardingMedia.Play();
        _onboardingPlaying = true;
        OnboardingPlayPauseBtn.Content = "Pause";
    }

    private void OnboardingMute_Click(object sender, RoutedEventArgs e)
    {
        OnboardingMedia.IsMuted = !OnboardingMedia.IsMuted;
        OnboardingMuteBtn.Content = OnboardingMedia.IsMuted ? "Unmute" : "Mute";
    }

    private void OnboardingPasteKey_Click(object sender, RoutedEventArgs e)
    {
        _settings.HasCompletedFirstTutorial = true;
        SettingsUpdated?.Invoke(_settings);
        ShowScreen("settings");
        Dispatcher.BeginInvoke(() => QuickApiKeyBox.Focus());
    }

    private void OnboardingSkipStart_Click(object sender, RoutedEventArgs e)
    {
        _settings.HasCompletedFirstTutorial = true;
        SettingsUpdated?.Invoke(_settings);
        StopOnboardingVideo();
        Hide();
        StartRequested?.Invoke();
    }

    private void RefreshTopAccountChip()
    {
        var fbSessRaw = _creds.Read(WindowsCredentialStore.FirebaseSessionTarget);
        var fbSess = string.IsNullOrWhiteSpace(fbSessRaw) ? null : FirebaseAuthClient.ParseAuthResponse(fbSessRaw);
        if (fbSess is null)
        {
            TopAccountName.Text = "Account";
            TopAccountInitial.Text = "N";
            TopAccountAvatarEllipse.Visibility = Visibility.Collapsed;
            return;
        }
        var display = !string.IsNullOrWhiteSpace(fbSess.DisplayName)
            ? fbSess.DisplayName
            : (!string.IsNullOrWhiteSpace(fbSess.Email) ? fbSess.Email.Split('@')[0] : "User");
        TopAccountName.Text = !string.IsNullOrWhiteSpace(fbSess.Email) ? fbSess.Email : display;
        TopAccountInitial.Text = display.Length > 0 ? display[..1].ToUpperInvariant() : "N";
        if (!string.IsNullOrWhiteSpace(fbSess.PhotoUrl) &&
            Uri.TryCreate(fbSess.PhotoUrl, UriKind.Absolute, out var photoUri) &&
            photoUri.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = photoUri;
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.EndInit();
                TopAccountAvatarBrush.ImageSource = bmp;
                TopAccountAvatarEllipse.Visibility = Visibility.Visible;
            }
            catch
            {
                TopAccountAvatarEllipse.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            TopAccountAvatarEllipse.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowSettingsSubPage(string page)
    {
        SettingsMenuPanel.Visibility = page == "menu" ? Visibility.Visible : Visibility.Collapsed;
        SettingsShortcutsPanel.Visibility = page == "shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        SettingsApiPanel.Visibility = page == "api" ? Visibility.Visible : Visibility.Collapsed;
        SettingsBackBtn.Visibility = page == "menu" ? Visibility.Collapsed : Visibility.Visible;
        SettingsHeaderTitle.Text = page switch
        {
            "shortcuts" => "Shortcuts",
            "api" => "Advanced — Optional API Keys",
            _ => "Settings"
        };
        SettingsHeaderSub.Text = page switch
        {
            "shortcuts" => "Customize your global voice and stop hotkeys",
            "api" => "Optional — add your own key with auto-model detection",
            _ => "Account, shortcuts, API keys & policies"
        };
    }

    private void OpenShortcutsSub_Click(object sender, RoutedEventArgs e) => ShowSettingsSubPage("shortcuts");
    private void OpenApiSub_Click(object sender, RoutedEventArgs e) => ShowSettingsSubPage("api");
    private void SettingsBack_Click(object sender, RoutedEventArgs e) => ShowSettingsSubPage("menu");

    private void OpenDocs_Click(object sender, RoutedEventArgs e)
    {
        DocsTitleText.Text = "NexPilot Docs & Policies";
        ShowScreen("docs");
        DocsScrollViewer.ScrollToHome();
    }

    private void OpenPolicies_Click(object sender, RoutedEventArgs e)
    {
        DocsTitleText.Text = "Privacy, Terms & Cookies";
        ShowScreen("docs");
        DocsScrollViewer.ScrollToHome();
    }

    private void CloseDocs_Click(object sender, RoutedEventArgs e) => ShowScreen("start");

    private void LoadInternalSettingsUi()
    {
        ShowSettingsSubPage("menu");
        SetVoiceShortcutBox.Text = _settings.VoiceShortcut;
        SetStopShortcutBox.Text = _settings.StopShortcut;
        MenuShortcutsHint.Text = $"Voice: {_settings.VoiceShortcut} · Stop: {_settings.StopShortcut}";
        MenuApiHint.Text = _settings.CustomApiKeys.Count > 0
            ? $"{_settings.CustomApiKeys.Count} optional key(s) saved · Local AI stays primary"
            : "Optional fallback only — local offline model needs no API key";

        var fbSessRaw = _creds.Read(WindowsCredentialStore.FirebaseSessionTarget);
        var fbSess = string.IsNullOrWhiteSpace(fbSessRaw) ? null : FirebaseAuthClient.ParseAuthResponse(fbSessRaw);
        if (fbSess is not null)
        {
            var display = !string.IsNullOrWhiteSpace(fbSess.DisplayName)
                ? fbSess.DisplayName
                : (!string.IsNullOrWhiteSpace(fbSess.Email) ? fbSess.Email.Split('@')[0] : "NexPilot User");
            InternalAccountName.Text = display;
            InternalAccountText.Text = string.IsNullOrWhiteSpace(fbSess.Email) ? fbSess.UserId : fbSess.Email;
            AccountAvatarInitial.Text = display.Length > 0 ? display[..1].ToUpperInvariant() : "N";
            if (!string.IsNullOrWhiteSpace(fbSess.PhotoUrl) &&
                Uri.TryCreate(fbSess.PhotoUrl, UriKind.Absolute, out var photoUri) &&
                photoUri.Scheme == Uri.UriSchemeHttps)
            {
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = photoUri;
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    AccountAvatarBrush.ImageSource = bmp;
                    AccountAvatarImageEllipse.Visibility = Visibility.Visible;
                }
                catch
                {
                    AccountAvatarImageEllipse.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                AccountAvatarImageEllipse.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            InternalAccountName.Text = "Not signed in";
            InternalAccountText.Text = "Signed out";
            AccountAvatarInitial.Text = "N";
            AccountAvatarImageEllipse.Visibility = Visibility.Collapsed;
        }

        _revealedVaultIds.Clear();
        RenderVaultKeys();
        QuickDetectBadge.Text = "Model: Auto";
        QuickApiStatus.Text = "";
        InternalSettingsStatus.Text = "";
    }

    private string? ReadVaultSecret(CustomApiKeyEntry entry)
    {
        if (_previewVaultSecrets is not null && _previewVaultSecrets.TryGetValue(entry.Id, out var demo))
            return demo;
        return _creds.Read(entry.CredentialTarget);
    }

    private void RenderVaultKeys()
    {
        VaultKeysPanel.Children.Clear();
        var entries = _settings.CustomApiKeys;
        VaultCountBadge.Text = entries.Count == 1 ? "1 key" : $"{entries.Count} keys";

        if (entries.Count == 0)
        {
            VaultKeysPanel.Children.Add(new TextBlock
            {
                Text = "No custom keys added yet — built-in cloud AI is ready.",
                FontSize = 10.5,
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(6, 8, 6, 8),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var entry in entries)
        {
            var prof = AiProviderCatalog.GetOrDefault(entry.ProviderId);
            bool revealed = _revealedVaultIds.Contains(entry.Id);
            var title = string.IsNullOrWhiteSpace(entry.Label)
                ? prof.DisplayName
                : $"{prof.DisplayName.Split(' ')[0]} · {entry.Label}";
            string secretDisplay = "••••••••••••";
            if (revealed)
            {
                var raw = ReadVaultSecret(entry);
                secretDisplay = string.IsNullOrWhiteSpace(raw) ? "(empty)" : raw;
            }

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            left.Children.Add(new TextBlock
            {
                Text = secretDisplay,
                FontSize = 10.5,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                Foreground = revealed
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(125, 211, 252))
                    : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 8, 0)
            });
            Grid.SetColumn(left, 0);
            rowGrid.Children.Add(left);

            var entryId = entry.Id;
            var eyeBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 34, 53)),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(65, 110, 175)),
                BorderThickness = new Thickness(1)
            };
            var eyeBtn = new System.Windows.Controls.Button
            {
                Content = revealed ? "Hide" : "👁",
                ToolTip = revealed ? "Hide key" : "View key",
                MinWidth = 34,
                Height = 26,
                Padding = new Thickness(7, 0, 7, 0),
                Background = System.Windows.Media.Brushes.Transparent,
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(125, 211, 252)),
                BorderThickness = new Thickness(0),
                FontSize = 10.5,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            eyeBtn.Click += (_, _) =>
            {
                if (!_revealedVaultIds.Add(entryId))
                    _revealedVaultIds.Remove(entryId);
                RenderVaultKeys();
            };
            eyeBorder.Child = eyeBtn;
            eyeBorder.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(eyeBorder, 1);
            rowGrid.Children.Add(eyeBorder);

            var delBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 20, 30)),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(165, 45, 65)),
                BorderThickness = new Thickness(1)
            };
            var delBtn = new System.Windows.Controls.Button
            {
                Content = "🗑",
                ToolTip = "Delete key",
                Width = 30,
                Height = 26,
                Background = System.Windows.Media.Brushes.Transparent,
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(252, 165, 165)),
                BorderThickness = new Thickness(0),
                FontSize = 10.5,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            delBtn.Click += (_, _) => DeleteVaultKey(entryId);
            delBorder.Child = delBtn;
            Grid.SetColumn(delBorder, 2);
            rowGrid.Children.Add(delBorder);

            VaultKeysPanel.Children.Add(new Border
            {
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(10, 26, 58)),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 98, 164)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(12, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Child = rowGrid
            });
        }
    }

    private void DeleteVaultKey(string entryId)
    {
        var idx = _settings.CustomApiKeys.FindIndex(k => k.Id == entryId);
        if (idx < 0) return;
        var entry = _settings.CustomApiKeys[idx];
        _settings.CustomApiKeys.RemoveAt(idx);
        _revealedVaultIds.Remove(entryId);
        if (_previewVaultSecrets is null)
        {
            try { _creds.Delete(entry.CredentialTarget); } catch { }
            if (!_settings.CustomApiKeys.Any(k => k.ProviderId.Equals(entry.ProviderId, StringComparison.OrdinalIgnoreCase)))
            {
                var prof = AiProviderCatalog.Find(entry.ProviderId);
                if (prof is not null && !string.IsNullOrEmpty(prof.CredentialTarget))
                {
                    try { _creds.Delete(prof.CredentialTarget); } catch { }
                }
            }
        }
        RenderVaultKeys();
        QuickApiStatus.Text = "Key deleted.";
        AppLogger.Info("Settings", $"Deleted vault key provider={entry.ProviderId}");
        SettingsUpdated?.Invoke(_settings);
    }

    private bool HasCompletedResourceSetup()
    {
        try
        {
            var modelsRoot = OfflineManifest.ResolveModelsRoot(_settings.OfflineModelsDir);
            if (File.Exists(Path.Combine(modelsRoot, "nex_tier_manifest.json")))
                return true;
            if (File.Exists(Path.Combine(modelsRoot, OfflineManifest.Qwen3PlannerFileName)))
                return true;
#if !NEXPILOT_LOCAL_ONLY
            if (LocalOllamaClient.IsLocalPortOpen(160))
            {
                // Synchronous lightweight cache check happens asynchronously on Downloads screen too
                var ollamaDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models", "manifests");
                if (Directory.Exists(ollamaDir) && Directory.EnumerateFiles(ollamaDir, "*", SearchOption.AllDirectories).Any())
                    return true;
            }
#endif
        }
        catch { }
        return false;
    }

    private void AdvanceAfterSplash()
    {
        // Splash NEVER auto-starts the Orb!
        // Flow: Splash -> (Login if needed) -> (Downloads on first run until saved/skipped) -> Start screen (user clicks Start!).
        if (OfflinePolicy.IsLocalOnly(_settings))
        {
            ShowScreen(HasCompletedResourceSetup() ? "start" : "downloads");
            return;
        }
        var fbRaw = _creds.Read(WindowsCredentialStore.FirebaseSessionTarget);
        var fbSess = string.IsNullOrWhiteSpace(fbRaw) ? null : FirebaseAuthClient.ParseAuthResponse(fbRaw);
        if (_settings.HasCompletedLogin || fbSess is not null)
            ShowScreen(HasCompletedResourceSetup() ? "start" : "downloads");
        else
            ShowScreen("login");
    }

    private void CompleteLoginAndGoStart()
    {
        _settings.HasCompletedLogin = true;
        SettingsUpdated?.Invoke(_settings);
        ShowScreen("downloads");
        InitializeDownloadScreenUi();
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
        if (OfflinePolicy.IsLocalOnly(_settings))
        {
            SetAuthMessage("Sign-in is disabled in Local-Only offline mode.");
            return;
        }
        var email = EmailBox.Text.Trim();
        var pwd = _passwordVisible ? PasswordVisibleBox.Text : PasswordBox.Password;
        var cfg = EmbeddedFirebaseConfig.Load(_settings, _creds);

        if (!FirebaseAuthClient.IsValidApiKey(cfg.ApiKey))
        {
            SetAuthMessage("Firebase configuration is missing in this build.");
            return;
        }
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pwd))
        {
            SetAuthMessage("Enter both email and password.");
            return;
        }

        AuthSubmitBtn.IsEnabled = false;
        SetAuthMessage(_isSignUpMode ? "Creating account..." : "Signing in...");
        try
        {
            var fbRes = _isSignUpMode
                ? await _firebase.SignUpAsync(cfg.ApiKey, email, pwd)
                : await _firebase.SignInAsync(cfg.ApiKey, email, pwd);
            if (fbRes.Ok && fbRes.Session is not null)
            {
                _creds.Write(WindowsCredentialStore.FirebaseSessionTarget, FirebaseAuthClient.SerializeSession(fbRes.Session));
                CompleteLoginAndGoStart();
                return;
            }
            SetAuthMessage(fbRes.Message);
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
        if (OfflinePolicy.IsLocalOnly(_settings))
        {
            SetAuthMessage("Browser sign-in is disabled in Local-Only offline mode.");
            return;
        }
        var cfg = EmbeddedFirebaseConfig.Load(_settings, _creds);
        if (!FirebaseAuthClient.IsValidApiKey(cfg.ApiKey))
        {
            SetAuthMessage("Firebase configuration is missing in this build.");
            return;
        }

        AuthSubmitBtn.IsEnabled = false;
        SetAuthMessage($"Opening browser for {(provider == "apple" ? "Apple" : "Google")} Sign-In...");
        try
        {
            var res = await _firebase.SignInWithBrowserPopupAsync(
                cfg.ApiKey,
                cfg.AuthDomain,
                cfg.ProjectId,
                cfg.AppId,
                provider,
                url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }));

            if (res.Ok && res.Session is not null)
            {
                _creds.Write(WindowsCredentialStore.FirebaseSessionTarget, FirebaseAuthClient.SerializeSession(res.Session));
                // Bring NexPilot right back to the foreground after browser sign-in!
                Show();
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                Topmost = true;
                Topmost = false;
                Focus();
                try
                {
                    var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    if (hwnd != IntPtr.Zero) Win32Interop.ForceForegroundWindow(hwnd);
                }
                catch { }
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
        if (OfflinePolicy.IsLocalOnly(_settings))
        {
            SetAuthMessage("Password reset requires internet (disabled in Local-Only mode).");
            return;
        }
        var cfg = EmbeddedFirebaseConfig.Load(_settings, _creds);
        if (!FirebaseAuthClient.IsValidApiKey(cfg.ApiKey))
        {
            SetAuthMessage("Firebase configuration is missing in this build.");
            return;
        }
        AuthSubmitBtn.IsEnabled = false;
        try
        {
            var (_, msg) = await _firebase.SendPasswordResetAsync(cfg.ApiKey, EmailBox.Text.Trim());
            SetAuthMessage(msg);
        }
        finally
        {
            AuthSubmitBtn.IsEnabled = true;
        }
    }

    private void StartNexPilot_Click(object sender, RoutedEventArgs e)
    {
        // Circular Start button launches the floating Orb and starts listening right away.
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
        Hide();
        StartRequested?.Invoke();
    }

    private void DlStartDownloadNow_Click(object sender, RoutedEventArgs e)
    {
#if NEXPILOT_LOCAL_ONLY
        DlStatusDetailText.Text = "Local-Only USB build: copy staged models via USB or continue offline.";
#else
        if (!_downloader.IsRunning)
            _ = BeginBackgroundDownloadAsync();
#endif
    }

    private void DlOpenCustomApi_Click(object sender, RoutedEventArgs e)
    {
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
        ShowScreen("settings");
    }

    private void MoreMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        MenuFastestMode.IsChecked = string.Equals(_settings.SpeedMode, "fastest", StringComparison.OrdinalIgnoreCase);
        if (MoreMenuBtn.ContextMenu is { } menu)
        {
            menu.PlacementTarget = MoreMenuBtn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void MenuOpenDownloads_Click(object sender, RoutedEventArgs e) => ShowScreen("downloads");
    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e) => ShowScreen("settings");
    private void MenuToggleFastestMode_Click(object sender, RoutedEventArgs e)
    {
        _settings.SpeedMode = MenuFastestMode.IsChecked ? "fastest" : "default";
        SettingsUpdated?.Invoke(_settings);
    }
    private void MenuClearAnnotations_Click(object sender, RoutedEventArgs e) => ClearAnnotationsRequested?.Invoke();
    private void MenuShowOrb_Click(object sender, RoutedEventArgs e)
    {
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
        Hide();
        StartRequested?.Invoke();
    }
    private void MenuQuitApp_Click(object sender, RoutedEventArgs e) => System.Windows.Application.Current?.Shutdown();

    private void CloseInternalSettings_Click(object sender, RoutedEventArgs e) => ShowScreen("start");

    private AiProviderProfile ResolveProfileFromKey(string key)
    {
        var detectedId = AiProviderCatalog.DetectProviderIdFromKey(key);
        return AiProviderCatalog.GetOrDefault(string.IsNullOrEmpty(detectedId) ? _settings.ActiveAiProvider : detectedId);
    }

    private void QuickApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        var detectedId = AiProviderCatalog.DetectProviderIdFromKey(QuickApiKeyBox.Password);
        if (!string.IsNullOrEmpty(detectedId))
        {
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
        var key = QuickApiKeyBox.Password.Trim();
        var profile = ResolveProfileFromKey(key);

        if (profile.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            QuickApiStatus.Text = "Please paste your API key first.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(key))
        {
            var entry = new CustomApiKeyEntry
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                ProviderId = profile.Id,
                Label = QuickKeyLabelBox.Text.Trim(),
                BaseUrl = null,
                Model = profile.DefaultModel,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            _creds.Write(entry.CredentialTarget, key);
            _settings.CustomApiKeys.Add(entry);
            if (!string.IsNullOrEmpty(profile.CredentialTarget))
                _creds.Write(profile.CredentialTarget, key);
        }

        _settings.CentralManagedMode = false;
        _settings.ActiveAiProvider = profile.Id;
        _settings.ProviderModels[profile.Id] = profile.DefaultModel;
        if (profile.Id == "gemini") _settings.TextModel = profile.DefaultModel;
        QuickApiKeyBox.Clear();
        QuickKeyLabelBox.Clear();
        RenderVaultKeys();
        QuickApiStatus.Text = $"Added ({_settings.CustomApiKeys.Count} total).";
        AppLogger.Info("Settings", $"Added vault key provider={profile.Id} total={_settings.CustomApiKeys.Count}");
        SettingsUpdated?.Invoke(_settings);
    }

    private async void QuickTestKey_Click(object sender, RoutedEventArgs e)
    {
        if (OfflinePolicy.IsLocalOnly(_settings))
        {
            QuickApiStatus.Text = "Blocked in Local-Only offline mode (zero network calls).";
            return;
        }
        var typedKey = QuickApiKeyBox.Password.Trim();
        var profile = ResolveProfileFromKey(typedKey);
        var key = !string.IsNullOrEmpty(typedKey)
            ? typedKey
            : (!string.IsNullOrEmpty(profile.CredentialTarget) ? _creds.Read(profile.CredentialTarget) : null);
        if (profile.RequiresKey && string.IsNullOrWhiteSpace(key))
        {
            QuickApiStatus.Text = "Paste or save an API key first to test.";
            return;
        }
        var baseUrl = _settings.ProviderBaseUrls.TryGetValue(profile.Id, out var savedUrl) ? savedUrl : profile.DefaultBaseUrl;

        QuickTestKeyBtn.IsEnabled = false;
        QuickApiStatus.Text = "Testing key...";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            GeminiTextResult res;
            if (profile.Kind == AiProviderKind.Gemini)
            {
                using var gc = new GeminiClient();
                res = await gc.TestTextConnectionAsync(key!, _settings.TextModel);
            }
            else
            {
                using var mc = new MultiProviderAiClient();
                res = await mc.TestConnectionAsync(profile, key, baseUrl, profile.DefaultModel);
            }
            sw.Stop();
            var msg = res.Ok
                ? $"OK in {sw.ElapsedMilliseconds} ms!"
                : $"Failed ({sw.ElapsedMilliseconds} ms): {res.Error}";
            QuickApiStatus.Text = msg;
            AppLogger.Info("TestKey", $"{profile.Id} ok={res.Ok} ms={sw.ElapsedMilliseconds} err={res.Error}");
        }
        catch (Exception ex)
        {
            sw.Stop();
            QuickApiStatus.Text = $"Error: {ex.Message}";
            AppLogger.Error("TestKey", ex.Message);
        }
        finally
        {
            QuickTestKeyBtn.IsEnabled = true;
        }
    }

    private void InternalSignOut_Click(object sender, RoutedEventArgs e)
    {
        _creds.Delete(WindowsCredentialStore.FirebaseSessionTarget);
        _settings.HasCompletedLogin = false;
        InternalAccountName.Text = "Not signed in";
        InternalAccountText.Text = "Signed out";
        AccountAvatarInitial.Text = "N";
        AccountAvatarImageEllipse.Visibility = Visibility.Collapsed;
        SettingsUpdated?.Invoke(_settings);
        ShowScreen("login");
    }

    private void StartDownloadSpinner(bool active)
    {
        if (!active) DlLiquidRing.SetProgress(0);
    }

    private void UpdateDlProgressVisual(double pct)
    {
        double trackW = DlTrackGrid.ActualWidth > 40 ? DlTrackGrid.ActualWidth : 756.0;
        double frac = Math.Clamp(pct / 100.0, 0.0, 1.0);
        double fillW = Math.Max(4.0, Math.Round((trackW - 4.0) * frac));
        DlProgressFill.Width = fillW;
        DlProgressDot.Margin = new Thickness(Math.Max(0, fillW - 4.0), 0, 0, 0);
    }

    private void InitializeDownloadScreenUi()
    {
        if (!_dlUiInitialized)
        {
            _dlUiInitialized = true;
            DlTierCombo.ItemsSource = Enum.GetValues<ResourceTierId>();
            _detectedHw = SystemHardwareProbe.Probe(OfflineManifest.ResolveModelsRoot(_settings.OfflineModelsDir));
            var defaultEngine = OfflinePolicy.IsCompileTimeLocalOnly ? LocalEngineChoice.PrivateGgufStdio : LocalEngineChoice.OllamaLocal;
            var autoPlan = ResourceTierPlanner.SelectBestTier(_detectedHw, defaultEngine);
            DlTierCombo.SelectedItem = autoPlan.TierId;
#if NEXPILOT_LOCAL_ONLY
            DlEngineOllama.IsEnabled = false;
            DlEngineGguf.IsChecked = true;
            DlStatusDetailText.Text = "Local-Only USB build: internet disabled. Copy staged models via USB or use Standard build.";
#else
            _ = DetectOllamaStatusAsync();
#endif
        }
        RefreshDownloadTierPlan();
    }

#if !NEXPILOT_LOCAL_ONLY
    private async Task DetectOllamaStatusAsync()
    {
        try
        {
            var hw = _detectedHw ?? SystemHardwareProbe.Probe(OfflineManifest.ResolveModelsRoot(_settings.OfflineModelsDir));
            bool installed = LocalOllamaClient.IsInstalled();
            bool running = LocalOllamaClient.IsLocalPortOpen(200);
            var models = running ? await LocalOllamaClient.ListLocalModelsAsync() : [];
            var chosen = OllamaModelSelector.GetPreferredTag(hw);
            var vision = OllamaModelSelector.SelectVisionTag(models);
            var small = OllamaModelSelector.SelectSmallIntentTag(models);
            var hwNote = hw.GpuVramGb is double v && v >= 6.0
                ? $"NVIDIA {hw.GpuName ?? "GPU"} ({v:0.#} GB VRAM) → {chosen}"
                : $"CPU mode ({hw.TotalRamGb:0.#} GB RAM) → {chosen}";
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (models.Count > 0)
                {
                    var roleNote = vision is not null && !string.Equals(vision, small, StringComparison.OrdinalIgnoreCase)
                        ? $"Fast: {small ?? models[0]} · Vision: {vision}"
                        : (vision is not null ? $"Vision + Text: {vision}" : $"Text: {small ?? models[0]}");
                    DlItemNameText.Text = $"Cached: {roleNote}";
                    DlStatusDetailText.Text = $"Ollama running — {hwNote}. Zero download needed!";
                    StartStatusSubtitle.Text = $"Offline AI ready ({small ?? models[0]})";
                }
                else if (installed)
                {
                    DlItemNameText.Text = $"Ollama installed · {chosen}";
                    DlStatusDetailText.Text = $"Detected {hwNote}. Click Download Offline Model once to save it locally.";
                }
                else
                {
                    DlItemNameText.Text = $"One-click Ollama + {chosen}";
                    DlStatusDetailText.Text = $"Detected {hwNote}. Click Download Offline Model — no API key needed!";
                }
            });
        }
        catch { }
    }
#endif

    private void DlEngineOrTierChanged(object sender, RoutedEventArgs e)
    {
        if (!_dlUiInitialized) return;
        RefreshDownloadTierPlan();
    }

    private void RefreshDownloadTierPlan()
    {
        var hw = _detectedHw ?? SystemHardwareProbe.Probe(OfflineManifest.ResolveModelsRoot(_settings.OfflineModelsDir));
        var eng = DlEngineOllama.IsChecked == true ? LocalEngineChoice.OllamaLocal : LocalEngineChoice.PrivateGgufStdio;
        var tier = DlTierCombo.SelectedItem is ResourceTierId t ? t : ResourceTierPlanner.SelectBestTier(hw, eng).TierId;
        _currentTierPlan = ResourceTierPlanner.BuildPlanForTier(tier, hw, eng);

        double ramNeed = tier switch
        {
            ResourceTierId.UltraLight => 4.0,
            ResourceTierId.Performance => 12.0,
            ResourceTierId.StudioPro => 24.0,
            _ => 8.0
        };
        double diskNeed = Math.Ceiling((_currentTierPlan.TotalBytes / (1024.0 * 1024.0 * 1024.0)) + 0.5);

        bool ramOk = hw.TotalRamGb >= ramNeed - 0.5;
        bool diskOk = hw.FreeDiskGb >= diskNeed;

        DlRamNeedText.Text = $"Needs {ramNeed:0} GB";
        DlRamChip.Text = $"{hw.TotalRamGb:0.#} GB";
        DlRamBadge.Background = new System.Windows.Media.SolidColorBrush(ramOk
            ? System.Windows.Media.Color.FromRgb(52, 211, 153)
            : System.Windows.Media.Color.FromRgb(251, 191, 36));
        DlRamCheck.Text = ramOk ? "✓" : "!";

        DlDiskNeedText.Text = $"Needs {diskNeed:0} GB free";
        DlDiskChip.Text = $"{hw.FreeDiskGb:0.#} GB free";
        DlDiskBadge.Background = new System.Windows.Media.SolidColorBrush(diskOk
            ? System.Windows.Media.Color.FromRgb(52, 211, 153)
            : System.Windows.Media.Color.FromRgb(251, 191, 36));
        DlDiskCheck.Text = diskOk ? "✓" : "!";

        DlItemNameText.Text = eng == LocalEngineChoice.OllamaLocal
            ? $"Ollama · {_currentTierPlan.OllamaModelTag}"
            : $"{_currentTierPlan.LlmModelFile.Replace("-Q4_K_M.gguf", "")} + Speech";
        DlSubtitleText.Text = "Your screen and voice stay here. Works offline once downloaded.";
        DlSpeedEtaText.Text = $"0.0 of {ResourceTierPlanner.FormatBytes(_currentTierPlan.TotalBytes)}";
        if (!_downloader.IsRunning)
        {
            DlLiquidRing.SetProgress(0);
            UpdateDlProgressVisual(0);
            DlStatusDetailText.Text = !string.IsNullOrWhiteSpace(_currentTierPlan.Warning)
                ? _currentTierPlan.Warning
                : "Choose Download Offline Model, Advanced — Optional API Keys, or continue with Proxy.";
            DlStartBtn.Content = OfflinePolicy.IsCompileTimeLocalOnly ? "Continue offline" : "Skip — Use Proxy";
        }
    }

    private void DlPrimaryCta_Click(object sender, RoutedEventArgs e)
    {
        // After skipping or downloading, present the circular Start screen to launch NexPilot.
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
        ShowScreen("start");
    }

    private async Task BeginBackgroundDownloadAsync()
    {
        if (_currentTierPlan is null) RefreshDownloadTierPlan();
        if (_currentTierPlan is null) return;

        DlTierCombo.IsEnabled = false;
        DlEngineGguf.IsEnabled = false;
        DlEngineOllama.IsEnabled = false;
        StartDownloadSpinner(true);

        var modelsRoot = OfflineManifest.ResolveModelsRoot(_settings.OfflineModelsDir);
        var (ok, _) = await _downloader.DownloadAndSetupTierAsync(_currentTierPlan, modelsRoot, _settings, p =>
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                DlItemNameText.Text = p.ItemName;
                DlLiquidRing.SetProgress(p.Percent);
                UpdateDlProgressVisual(p.Percent);
                DlStatusDetailText.Text = p.StatusText;
                DlSpeedEtaText.Text = p.TotalBytes > 0
                    ? $"{ResourceTierPlanner.FormatBytes(p.DownloadedBytes)} of {ResourceTierPlanner.FormatBytes(p.TotalBytes)}"
                    : p.Step.ToUpperInvariant();
                if (p.Step == "completed")
                {
                    DlLiquidRing.SetProgress(100);
                    StartStatusSubtitle.Text = "All resources downloaded";
                    ShowScreen("start");
                }
            });
        });

        DlTierCombo.IsEnabled = true;
        DlEngineGguf.IsEnabled = true;
#if !NEXPILOT_LOCAL_ONLY
        DlEngineOllama.IsEnabled = true;
#endif
        if (ok) SettingsUpdated?.Invoke(_settings);
    }

    private void DlCancel_Click(object sender, RoutedEventArgs e)
    {
        _downloader.CancelOrPause();
        StartDownloadSpinner(false);
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
        ShowScreen("start");
    }

    private void AuthEmailBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        EmailPlaceholder.Visibility = string.IsNullOrEmpty(EmailBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AuthPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        bool empty = _passwordVisible
            ? string.IsNullOrEmpty(PasswordVisibleBox.Text)
            : string.IsNullOrEmpty(PasswordBox.Password);
        PasswordPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ContinueOffline_Click(object sender, RoutedEventArgs e)
    {
        _settings.LocalOnly = true;
        SettingsUpdated?.Invoke(_settings);
        StartStatusSubtitle.Text = "Ready in offline mode";
        ShowScreen("start");
    }

    private void DlTogglePong_Click(object sender, RoutedEventArgs e)
    {
        bool open = PongDrawer.Visibility != Visibility.Visible;
        PongDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PongGame.SetActive(open);
    }

    private void DlClose_Click(object sender, RoutedEventArgs e)
    {
        PongDrawer.Visibility = Visibility.Collapsed;
        PongGame.SetActive(false);
        ShowScreen("start");
    }

    private void SaveInternalSettings_Click(object sender, RoutedEventArgs e)
    {
        // Keep core background capabilities automatically active by default.
        _settings.StartWithWindows = true;
        _settings.ShowOnDesktop = true;
        _settings.ListenOnLaunch = true;
        _settings.VisualSharingEnabled = true;
        _settings.ScreenControlPermissionGranted = true;
        _settings.AlwaysShowVirtualCursor = true;
        _settings.LocalOnly = OfflinePolicy.IsCompileTimeLocalOnly;
        if (!string.IsNullOrWhiteSpace(SetVoiceShortcutBox.Text))
            _settings.VoiceShortcut = SetVoiceShortcutBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(SetStopShortcutBox.Text))
            _settings.StopShortcut = SetStopShortcutBox.Text.Trim();

        SettingsUpdated?.Invoke(_settings);
        InternalSettingsStatus.Text = "Saved!";
        ShowScreen("start");
    }
}
