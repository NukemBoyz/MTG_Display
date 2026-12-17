using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Threading;
using MtgDisplay.Core;

namespace MtgDisplay.App;

/// <summary>What was asked for on the command line.</summary>
public sealed record Options(int Port, string? Ip, bool OpenScoreboard, string? DataDir, bool ThisPcOnly, string? ScreenshotDir, double ScreenshotScale = 1)
{
    public static Options Parse(string[] args, out string? error)
    {
        error = null;
        int port = 8080; string? ip = null, data = null, shots = null; bool board = true, local = false; double scale = 1;
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--port":
                    if (!int.TryParse(Next(), out port) || port < 1 || port > 65535) error = "The port must be a number between 1 and 65535.";
                    break;
                case "--ip":
                    ip = Next();
                    if (ip == null || LanAddress.Score(ip) < 0) error = "Enter a valid local network address for --ip, for example 192.168.1.50.";
                    break;
                case "--no-scoreboard" or "--no-browser": board = false; break;   // --no-browser: the name earlier versions used
                case "--data-dir": data = Next(); break;
                case "--this-pc-only": local = true; break;
                case "--screenshot": shots = Next(); break;
                case "--screenshot-scale":      // pictures at 1.5 or 2 times the size, for the Store listing
                    if (!double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale) || scale < 1 || scale > 3) error = "--screenshot-scale is a number from 1 to 3.";
                    break;
            }
        }
        return new Options(port, ip, board, data, local, shots, scale);
    }
}

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new App();
        app.InitializeComponent();
        return app.Start(args) ? app.Run() : 1;
    }
}

public partial class App : Application
{
    private WebServer? _server;

    /// <summary>Starts the server and opens the windows. False (after telling the user why) when it cannot.</summary>
    public bool Start(string[] args)
    {
        var options = Options.Parse(args, out string? problem);
        if (problem != null)
        {
            MessageBox.Show(problem, "TCG GameNight", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var store = new StateStore(options.DataDir ?? StateStore.DefaultFolder());
        string lanIp = options.ThisPcOnly ? options.Ip ?? "127.0.0.1" : LanAddress.Best(options.Ip);
        var display = new DisplayState();
        _server = new WebServer(store, options.Port, () => lanIp, options.ThisPcOnly ? IPAddress.Loopback : IPAddress.Any, display);
        try { _server.Start(); }
        catch (SocketException)
        {
            MessageBox.Show(
                $"Port {options.Port} is already in use. TCG GameNight may already be running; look for its window on the taskbar.\n\n" +
                "To run a second copy, start it with another port, for example:  MTG_Display.exe --port 8090",
                "TCG GameNight could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var model = new AppModel(store, lanIp, _server.Port, display);
        var window = new MainWindow(model);
        MainWindow = window;
        window.Show();
        if (options.OpenScoreboard) window.OpenScoreboard();

        if (options.ScreenshotDir != null)
        {
            // Developer aid: save a picture of both windows and leave (used for the README and for checking layouts).
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                window.SavePictures(options.ScreenshotDir, options.ScreenshotScale);
                window.CloseWithoutAsking();
            };
            timer.Start();
        }
        return true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _server?.Dispose();
        base.OnExit(e);
    }
}
