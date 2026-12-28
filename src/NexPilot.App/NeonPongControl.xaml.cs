using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace NexPilot.App;

/// <summary>
/// Lightweight 60fps offline Neon Pong arcade mini-game shown beneath the
/// Downloading Resources progress bar so users stay entertained while models download.
/// Zero internet, zero assets, mouse or arrow/W-S controls.
/// </summary>
public partial class NeonPongControl : System.Windows.Controls.UserControl
{
    private const double CourtW = 744;
    private const double CourtH = 162;
    private const double PaddleH = 46;
    private const double PaddleW = 10;
    private const double BallSize = 12;

    private readonly DispatcherTimer _timer;
    private double _playerY = (CourtH - PaddleH) / 2.0;
    private double _aiY = (CourtH - PaddleH) / 2.0;
    private double _ballX = CourtW / 2.0;
    private double _ballY = CourtH / 2.0;
    private double _vx = 4.6;
    private double _vy = 2.7;
    private double _t1x = CourtW / 2.0, _t1y = CourtH / 2.0;
    private double _t2x = CourtW / 2.0, _t2y = CourtH / 2.0;
    private int _playerScore;
    private int _aiScore;
    private int _bestScore;
    private bool _running = true;
    private bool _upHeld;
    private bool _downHeld;

    public NeonPongControl()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Tick;
        RenderPositions();
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        if (_running) _timer.Start();
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e) => _timer.Stop();

    public void SetActive(bool active)
    {
        _running = active;
        PausePlayBtn.Content = active ? "Pause" : "Play";
        BannerText.Text = active ? "" : "PAUSED";
        if (active && IsLoaded) _timer.Start();
        else _timer.Stop();
    }

    public void PoseForPreview()
    {
        _timer.Stop();
        _playerScore = 3;
        _aiScore = 1;
        _bestScore = 7;
        _playerY = 52;
        _aiY = 74;
        _ballX = 486;
        _ballY = 66;
        _t1x = 472; _t1y = 70;
        _t2x = 458; _t2y = 74;
        ScoreText.Text = "YOU 3 : 1 AI";
        BestText.Text = "BEST 7";
        BannerText.Text = "";
        RenderPositions();
    }

    private void Court_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var p = e.GetPosition(Court);
        _playerY = Math.Clamp(p.Y - PaddleH / 2.0, 4, CourtH - PaddleH - 4);
    }

    private void UserControl_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.W) _upHeld = true;
        if (e.Key is Key.Down or Key.S) _downHeld = true;
    }

    private void UserControl_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.W) _upHeld = false;
        if (e.Key is Key.Down or Key.S) _downHeld = false;
    }

    private void PausePlay_Click(object sender, RoutedEventArgs e) => SetActive(!_running);

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _playerScore = 0;
        _aiScore = 0;
        ResetBall(towardRight: true);
        UpdateScore();
        SetActive(true);
    }

    private void ResetBall(bool towardRight)
    {
        _ballX = CourtW / 2.0;
        _ballY = CourtH / 2.0;
        _t1x = _t2x = _ballX;
        _t1y = _t2y = _ballY;
        _vx = towardRight ? 4.6 : -4.6;
        _vy = (Random.Shared.NextDouble() * 3.0 + 1.8) * (Random.Shared.Next(2) == 0 ? 1 : -1);
    }

    private void UpdateScore()
    {
        if (_playerScore > _bestScore) _bestScore = _playerScore;
        ScoreText.Text = $"YOU {_playerScore} : {_aiScore} AI";
        BestText.Text = $"BEST {_bestScore}";
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (!_running) return;
        if (_upHeld) _playerY = Math.Max(4, _playerY - 6.0);
        if (_downHeld) _playerY = Math.Min(CourtH - PaddleH - 4, _playerY + 6.0);

        // Adaptive AI paddle (challenging but genuinely beatable!)
        double aiTarget = _ballY - PaddleH / 2.0;
        double aiSpeed = _vx > 0 ? 3.55 : 2.1;
        if (_aiY < aiTarget - 3) _aiY += Math.Min(aiSpeed, aiTarget - _aiY);
        else if (_aiY > aiTarget + 3) _aiY -= Math.Min(aiSpeed, _aiY - aiTarget);
        _aiY = Math.Clamp(_aiY, 4, CourtH - PaddleH - 4);

        _t2x = _t1x; _t2y = _t1y;
        _t1x = _ballX; _t1y = _ballY;
        _ballX += _vx;
        _ballY += _vy;

        // Top / bottom bounce
        if (_ballY <= BallSize / 2.0) { _ballY = BallSize / 2.0; _vy = Math.Abs(_vy); }
        if (_ballY >= CourtH - BallSize / 2.0) { _ballY = CourtH - BallSize / 2.0; _vy = -Math.Abs(_vy); }

        // Player paddle hit
        if (_vx < 0 && _ballX - BallSize / 2.0 <= 16 + PaddleW && _ballX >= 10 &&
            _ballY >= _playerY - 4 && _ballY <= _playerY + PaddleH + 4)
        {
            double rel = (_ballY - (_playerY + PaddleH / 2.0)) / (PaddleH / 2.0);
            _vx = Math.Min(8.2, Math.Abs(_vx) * 1.06);
            _vy = rel * 4.8;
            _ballX = 16 + PaddleW + BallSize / 2.0 + 1;
        }

        // AI paddle hit
        if (_vx > 0 && _ballX + BallSize / 2.0 >= 718 && _ballX <= 730 &&
            _ballY >= _aiY - 4 && _ballY <= _aiY + PaddleH + 4)
        {
            double rel = (_ballY - (_aiY + PaddleH / 2.0)) / (PaddleH / 2.0);
            _vx = -Math.Min(8.2, Math.Abs(_vx) * 1.04);
            _vy = rel * 4.6;
            _ballX = 718 - BallSize / 2.0 - 1;
        }

        // Scoring
        if (_ballX < 0)
        {
            _aiScore++;
            UpdateScore();
            ResetBall(towardRight: true);
        }
        else if (_ballX > CourtW)
        {
            _playerScore++;
            UpdateScore();
            ResetBall(towardRight: false);
        }

        RenderPositions();
    }

    private void RenderPositions()
    {
        Canvas.SetTop(PlayerPaddle, _playerY);
        Canvas.SetTop(AiPaddle, _aiY);
        Canvas.SetLeft(Ball, _ballX - BallSize / 2.0);
        Canvas.SetTop(Ball, _ballY - BallSize / 2.0);
        Canvas.SetLeft(Trail1, _t1x - 5);
        Canvas.SetTop(Trail1, _t1y - 5);
        Canvas.SetLeft(Trail2, _t2x - 4);
        Canvas.SetTop(Trail2, _t2y - 4);
    }
}
