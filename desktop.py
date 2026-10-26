"""Windows desktop entry point. The browser remains the scoreboard display."""
import sys
import threading
import tkinter as tk
from tkinter import messagebox, ttk
import webbrowser
import server


def main():
    root = tk.Tk()
    root.title("MTG Display")
    root.resizable(False, False)
    try:
        root.iconbitmap(str(server.ASSET_ROOT / "Icons" / "MTG_Cards.ico"))
    except tk.TclError:
        pass
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=8080)
    parser.add_argument("--ip")
    parser.add_argument("--no-browser", action="store_true")
    args = parser.parse_args()
    if not 1 <= args.port <= 65535:
        messagebox.showerror("MTG Display", "The port must be between 1 and 65535.")
        root.destroy()
        return 1
    server.PORT = args.port
    if args.ip and server.score_ip(args.ip) < 0:
        messagebox.showerror("MTG Display", "Enter a valid LAN IPv4 address for --ip.")
        root.destroy()
        return 1
    server.FORCED_IP = args.ip
    try:
        httpd = server.ThreadingHTTPServer((server.HOST, args.port), server.Handler)
    except OSError as exc:
        messagebox.showerror("MTG Display could not start",
                             f"Port {args.port} is unavailable. MTG Display may already be running.\n\n{exc}")
        root.destroy()
        return 1
    worker = threading.Thread(target=httpd.serve_forever, daemon=True)
    worker.start()
    url = f"http://127.0.0.1:{args.port}"
    frame = ttk.Frame(root, padding=24)
    frame.grid()
    ttk.Label(frame, text="MTG Display", font=("Segoe UI", 20, "bold")).grid(sticky="w")
    ttk.Label(frame, text="Running • Ready for players", padding=(0, 12)).grid(sticky="w")
    ttk.Label(frame, text=f"Phone address: http://{server.get_lan_ip()}:{args.port}").grid(sticky="w")
    ttk.Label(frame, text="Connect phones to the same local network.\nKeep this window open during your games.",
              padding=(0, 12)).grid(sticky="w")
    ttk.Button(frame, text="Open scoreboard", command=lambda: webbrowser.open(url)).grid(sticky="ew", pady=4)
    ttk.Button(frame, text="Open operator controls", command=lambda: webbrowser.open(url + "/operator.html")).grid(sticky="ew", pady=4)

    def close():
        if messagebox.askyesno("Stop MTG Display?", "This disconnects player counters. Your match data stays saved.", parent=root):
            httpd.shutdown()
            httpd.server_close()
            root.destroy()

    ttk.Button(frame, text="Stop and exit", command=close).grid(sticky="ew", pady=(16, 0))
    root.protocol("WM_DELETE_WINDOW", close)
    if not args.no_browser:
        root.after(500, lambda: webbrowser.open(url))
    root.mainloop()
    return 0


if __name__ == "__main__":
    sys.exit(main())
