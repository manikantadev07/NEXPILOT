using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace NexPilot.App;

/// <summary>
/// Lightweight 60fps offline Neon Pong arcade mini-game harmonized with NexPilot's
/// midnight-glass "Private on this PC" download screen. Zero internet, zero assets.
/// </summary>
public partial class NeonPongControl : System.Windows.Controls.UserControl
{
    private const double CourtW = 776;
    private const double CourtH = 116;
    private const double PaddleH = 38;
    private const double PaddleW = 8;
    private const double BallSize = 10;

    private readonly DispatcherTimer _timer;
    private double _playerY = (CourtH - PaddleH) / 2.0;
    private double _aiY = (CourtH - PaddleH) / 2.0;
    private double _ballX = CourtW / 2.0;
    private double _ballY = CourtH / 2.0;
    private double _vx = 4.5;
    private double _vy = 2.3;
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
        _playerY = 34;
        _aiY = 50;
        _ballX = 508;
        _ballY = 46;
        _t1x = 494; _t1y = 50;
        _t2x = 480; _t2y = 54;
        ScoreText.Text = "YOU 3 : 1 AI";
        BestText.Text = "BEST 7";
        BannerText.Text = "";
        RenderPositions();
    }

    private void Court_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var p = e.GetPosition(Court);
        _playerY = Math.Clamp(p.Y - PaddleH / 2.0, 3, CourtH - PaddleH - 3);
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
        _vx = towardRight ? 4.5 : -4.5;
        _vy = (Random.Shared.NextDouble() * 2.4 + 1.5) * (Random.Shared.Next(2) == 0 ? 1 : -1);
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
        if (_upHeld) _playerY = Math.Max(3, _playerY - 5.5);
        if (_downHeld) _playerY = Math.Min(CourtH - PaddleH - 3, _playerY + 5.5);

        double aiTarget = _ballY - PaddleH / 2.0;
        double aiSpeed = _vx > 0 ? 3.3 : 1.95;
        if (_aiY < aiTarget - 3) _aiY += Math.Min(aiSpeed, aiTarget - _aiY);
        else if (_aiY > aiTarget + 3) _aiY -= Math.Min(aiSpeed, _aiY - aiTarget);
        _aiY = Math.Clamp(_aiY, 3, CourtH - PaddleH - 3);

        _t2x = _t1x; _t2y = _t1y;
        _t1x = _ballX; _t1y = _ballY;
        _ballX += _vx;
        _ballY += _vy;

        if (_ballY <= BallSize / 2.0) { _ballY = BallSize / 2.0; _vy = Math.Abs(_vy); }
        if (_ballY >= CourtH - BallSize / 2.0) { _ballY = CourtH - BallSize / 2.0; _vy = -Math.Abs(_vy); }

        if (_vx < 0 && _ballX - BallSize / 2.0 <= 16 + PaddleW && _ballX >= 10 &&
            _ballY >= _playerY - 4 && _ballY <= _playerY + PaddleH + 4)
        {
            double rel = (_ballY - (_playerY + PaddleH / 2.0)) / (PaddleH / 2.0);
            _vx = Math.Min(8.0, Math.Abs(_vx) * 1.06);
            _vy = rel * 4.2;
            _ballX = 16 + PaddleW + BallSize / 2.0 + 1;
        }

        if (_vx > 0 && _ballX + BallSize / 2.0 >= 752 && _ballX <= 764 &&
            _ballY >= _aiY - 4 && _ballY <= _aiY + PaddleH + 4)
        {
            double rel = (_ballY - (_aiY + PaddleH / 2.0)) / (PaddleH / 2.0);
            _vx = -Math.Min(8.0, Math.Abs(_vx) * 1.04);
            _vy = rel * 4.0;
            _ballX = 752 - BallSize / 2.0 - 1;
        }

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
        Canvas.SetLeft(Trail1, _t1x - 4.5);
        Canvas.SetTop(Trail1, _t1y - 4.5);
        Canvas.SetLeft(Trail2, _t2x - 3.5);
        Canvas.SetTop(Trail2, _t2y - 3.5);
    }
}
