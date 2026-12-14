using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MtgDisplay.Core;

namespace MtgDisplay.App;

/// <summary>One player on a scoreboard card.</summary>
public sealed class PlayerCard : Observable
{
    private string _name = "", _life = "";
    private Brush _lifeBrush = Brushes.White, _accent = Brushes.White;
    private ImageSource? _qr;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Life { get => _life; set => Set(ref _life, value); }
    public Brush LifeBrush { get => _lifeBrush; set => Set(ref _lifeBrush, value); }
    public Brush Accent { get => _accent; set => Set(ref _accent, value); }
    public ImageSource? Qr { get => _qr; set => Set(ref _qr, value); }
}

/// <summary>One match on the scoreboard.</summary>
public sealed class MatchCard : Observable
{
    private string _title = "";
    private double _width = 357;
    private Brush _stripe = Brushes.Transparent;

    public string Title { get => _title; set => Set(ref _title, value); }
    public double Width { get => _width; set => Set(ref _width, value); }
    public Brush Stripe { get => _stripe; set => Set(ref _stripe, value); }
    public PlayerCard Player1 { get; } = new();
    public PlayerCard Player2 { get; } = new();
}

/// <summary>
/// The screen the room looks at: up to five matches with names, life totals and the QR codes for the phones.
/// It only shows; everything is changed from the operator window or the phones.
/// </summary>
public partial class ScoreboardWindow : Window
{
    private static readonly Brush NormalLife = MatchColors.Frozen(Color.FromRgb(0xEF, 0xE3, 0xC7));
    private static readonly Dictionary<string, ImageSource?> Backdrops = new();

    private readonly AppModel _model;
    private readonly ObservableCollection<MatchCard> _cards = new();
    private WindowState _stateBefore = WindowState.Normal;

    public bool IsFullScreen { get; private set; }
    public event Action? FullScreenChanged;

    public ScoreboardWindow(AppModel model)
    {
        _model = model;
        InitializeComponent();
        WindowTools.DarkTitleBar(this);
        Cards.ItemsSource = _cards;
        model.Updated += Render;
        Closed += (_, _) => model.Updated -= Render;
        MouseDoubleClick += (_, _) => ToggleFullScreen();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F11) ToggleFullScreen();
            else if (e.Key == Key.Escape && IsFullScreen) ToggleFullScreen();
            else if (e.Key is Key.Right or Key.PageDown or Key.Space) model.NextPage();
            else if (e.Key is Key.Left or Key.PageUp) model.PreviousPage();
        };
        Render();
    }

    /// <summary>Fills the monitor the window is on, without a title bar; again to go back.</summary>
    public void ToggleFullScreen()
    {
        if (!IsFullScreen)
        {
            _stateBefore = WindowState;
            WindowState = WindowState.Normal;      // a maximised window keeps its frame unless it is restored first
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            IsFullScreen = true;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBefore;
            IsFullScreen = false;
        }
        HintText.Text = IsFullScreen ? "" : "F11 or double-click for full screen";
        FullScreenChanged?.Invoke();
    }

    private void Render()
    {
        var state = _model.State;
        var matches = _model.PageMatches;
        Backdrop.Source = BackdropFor(state.LifeMode);
        PageText.Text = _model.PageCount > 1 ? $"PAGE {_model.Page + 1} OF {_model.PageCount}" : "";
        EmptyText.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        while (_cards.Count > matches.Count) _cards.RemoveAt(_cards.Count - 1);
        while (_cards.Count < matches.Count) _cards.Add(new MatchCard());
        // Five cards fill the width; with fewer each one grows, up to a size that still reads as a card.
        double width = Math.Min(520, (1920 - 42) / Math.Max(1, matches.Count) - 18);
        for (int i = 0; i < matches.Count; i++)
        {
            int index = matches[i];
            var match = state.Matches[index];
            var card = _cards[i];
            card.Width = width;
            card.Title = match.Title;
            card.Stripe = StripeFor(index);
            Fill(card.Player1, match.Players[0], index, 1, state.LifeMode);
            Fill(card.Player2, match.Players[1], index, 2, state.LifeMode);
        }
    }

    private void Fill(PlayerCard card, PlayerState player, int match, int number, string mode)
    {
        card.Name = player.Name;
        card.Life = player.Life.ToString(System.Globalization.CultureInfo.InvariantCulture);
        card.LifeBrush = AppModel.LifeBrush(player.Life, mode, NormalLife);
        card.Accent = MatchColors.AccentBrush(match);
        card.Qr = QrCode.Image(_model.PlayerUrl(match, number), MatchColors.Qr(match));
    }

    private static readonly Brush[] Stripes = Enumerable.Range(0, 5).Select(i =>
    {
        var color = MatchColors.Accent(i);
        var brush = new LinearGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B), new Point(0, 0), new Point(0.9, 0));
        brush.Freeze();
        return (Brush)brush;
    }).ToArray();

    private static Brush StripeFor(int match) => Stripes[match % Stripes.Length];

    /// <summary>The backdrop for the game being played (the same pictures the phone pages use).</summary>
    private static ImageSource? BackdropFor(string mode)
    {
        string file = mode == GameState.YuGiOh ? "Pictures/YuGiOh.png" : "Pictures/MTG.png";
        if (Backdrops.TryGetValue(file, out var cached)) return cached;
        ImageSource? image = null;
        byte[]? data = WebAssets.Read(file);
        if (data != null)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 1920;
                bitmap.StreamSource = new MemoryStream(data);
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException) { }   // no picture: the plain dark background stays
        }
        Backdrops[file] = image;
        return image;
    }
}
