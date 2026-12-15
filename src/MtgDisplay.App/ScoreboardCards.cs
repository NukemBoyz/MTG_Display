using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MtgDisplay.App;

// What the scoreboard's life-counter pages are bound to: a card for each table and a tile for each player on it.

/// <summary>One player on a scoreboard card.</summary>
public sealed class PlayerCard : Observable
{
    private string _name = "", _life = "", _detail = "";
    private Brush _lifeBrush = Brushes.White, _accent = Brushes.White;
    private ImageSource? _qr;
    private double _opacity = 1, _qrSize = 132, _deltaSize = 50;
    private Visibility _detailVisibility = Visibility.Collapsed;
    private string _delta = "";
    private Brush _deltaBrush = Brushes.White;
    private long _deltaStamp;
    private (string Mode, int Match, int Seat) _seen;
    private int _seenLife, _change;
    private bool _tracking;
    private string _role = "";
    private Brush _roleBrush = Brushes.White, _statusBrush = Brushes.White, _edge = Brushes.Transparent;
    private Thickness _edgeThickness;
    private double _lifeHeight = 150;

    /// <summary>Team games: "♛ KING" or "LORD", the colour of the tile's edge (the team's), and how tall the life total may be.</summary>
    public string Role { get => _role; set => Set(ref _role, value); }
    public Brush RoleBrush { get => _roleBrush; set => Set(ref _roleBrush, value); }
    public Brush StatusBrush { get => _statusBrush; set => Set(ref _statusBrush, value); }
    public Brush Edge { get => _edge; set => Set(ref _edge, value); }
    public Thickness EdgeThickness { get => _edgeThickness; set => Set(ref _edgeThickness, value); }
    public double LifeHeight { get => _lifeHeight; set => Set(ref _lifeHeight, value); }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Life { get => _life; set => Set(ref _life, value); }
    public Brush LifeBrush { get => _lifeBrush; set => Set(ref _lifeBrush, value); }
    public Brush Accent { get => _accent; set => Set(ref _accent, value); }
    public ImageSource? Qr { get => _qr; set => Set(ref _qr, value); }

    /// <summary>Commander: the commander damage taken, or "OUT". Kings: whether the king is shielded, out or has won.</summary>
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    public Visibility DetailVisibility { get => _detailVisibility; set => Set(ref _detailVisibility, value); }
    public double Opacity { get => _opacity; set => Set(ref _opacity, value); }
    public double QrSize { get => _qrSize; set => Set(ref _qrSize, value); }

    /// <summary>Collapsed when the operator has taken the QR codes off the scoreboard.</summary>
    public Visibility QrVisibility { get => _qrVisibility; set => Set(ref _qrVisibility, value); }
    private Visibility _qrVisibility = Visibility.Visible;

    /// <summary>The change that has just been made to the life total ("+3", "−5"), shown beside it for a moment.</summary>
    public string Delta { get => _delta; private set => Set(ref _delta, value); }
    public Brush DeltaBrush { get => _deltaBrush; private set => Set(ref _deltaBrush, value); }
    public double DeltaSize { get => _deltaSize; set => Set(ref _deltaSize, value); }

    /// <summary>When <see cref="Delta"/> was last set (Environment.TickCount64); 0 before the first change.</summary>
    public long DeltaStamp { get => _deltaStamp; private set => Set(ref _deltaStamp, value); }

    /// <summary>How long changes that follow each other count as one: −1, −1, −1 in a row reads "−3".</summary>
    public const int DeltaWindowMs = 2600;

    /// <summary>
    /// Notes the life total this card is showing. When the same seat's total has changed since the last look, the
    /// difference becomes <see cref="Delta"/>; a card that has moved on to another table or game starts afresh.
    /// </summary>
    public void Track(string mode, int match, int seat, int life, Brush gain, Brush loss)
    {
        var key = (mode, match, seat);
        if (_tracking && key == _seen && life != _seenLife)
        {
            long now = Environment.TickCount64;
            _change = now - _deltaStamp < DeltaWindowMs ? _change + life - _seenLife : life - _seenLife;
            Delta = _change == 0 ? "±0" : (_change > 0 ? "+" : "−") + Math.Abs(_change).ToString(CultureInfo.InvariantCulture);
            DeltaBrush = _change >= 0 ? gain : loss;
            DeltaStamp = now > _deltaStamp ? now : _deltaStamp + 1;
        }
        _seen = key; _seenLife = life; _tracking = true;
    }
}

/// <summary>The chip a life change is shown in: it pops up when <see cref="Stamp"/> changes and fades out again by itself.</summary>
public sealed class DeltaFlash : Border
{
    public static readonly DependencyProperty StampProperty = DependencyProperty.Register(nameof(Stamp), typeof(long), typeof(DeltaFlash),
        new PropertyMetadata(0L, (d, e) => ((DeltaFlash)d).Flash((long)e.NewValue)));

    private readonly ScaleTransform _scale = new(1, 1);

    public DeltaFlash()
    {
        RenderTransformOrigin = new Point(1, 0);
        RenderTransform = _scale;
    }

    public long Stamp { get => (long)GetValue(StampProperty); set => SetValue(StampProperty, value); }

    private void Flash(long stamp)
    {
        // A card drawn again later (another page, another game) carries an old change: that one is not shown again.
        if (stamp == 0 || Environment.TickCount64 - stamp > 1500) return;
        var show = new DoubleAnimationUsingKeyFrames();
        show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        show.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(PlayerCard.DeltaWindowMs))));
        show.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(PlayerCard.DeltaWindowMs + 600))));
        BeginAnimation(OpacityProperty, show);
        var pop = new DoubleAnimation(1.45, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}

/// <summary>One table on the scoreboard.</summary>
public sealed class MatchCard : Observable
{
    private string _title = "";
    private double _width = 357;
    private Brush _stripe = Brushes.Transparent, _band = Brushes.Transparent, _middleBrush = Brushes.White;
    private string _middle = "";

    /// <summary>The words on the line between the two sides of a table: "VS", "FRONT LINE", or who has won.</summary>
    public string Middle { get => _middle; set => Set(ref _middle, value); }
    public Brush MiddleBrush { get => _middleBrush; set => Set(ref _middleBrush, value); }

    public string Title { get => _title; set => Set(ref _title, value); }
    public double Width { get => _width; set => Set(ref _width, value); }
    /// <summary>The table's colour: a line along the top of the card and a wash behind its title.</summary>
    public Brush Stripe { get => _stripe; set => Set(ref _stripe, value); }
    public Brush Band { get => _band; set => Set(ref _band, value); }
    public ObservableCollection<PlayerCard> Players { get; } = new();
    public PlayerCard Player1 => Players[0];
    public PlayerCard Player2 => Players[1];
}
