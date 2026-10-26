import os, sys, tempfile, socket, json, urllib.request, tkinter as tk
from unittest.mock import patch
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
with tempfile.TemporaryDirectory() as tmp:
    os.environ['LOCALAPPDATA'] = tmp
    import desktop, server
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    original_tk = tk.Tk
    results = []
    def factory():
        root = original_tk()
        root.withdraw()
        def verify():
            try:
                base = f'http://127.0.0.1:{port}'
                for path in ['/', '/operator.html', '/match/1/player/1', '/styles.css']:
                    with urllib.request.urlopen(base + path) as response:
                        assert response.status == 200
                payload = json.dumps({'player':1, 'delta':-3}).encode()
                req = urllib.request.Request(base+'/api/match/1/adjust',data=payload,headers={'Content-Type':'application/json'})
                with urllib.request.urlopen(req) as response:
                    assert json.load(response)['matches'][0]['players'][0]['life'] == 17
                assert json.loads(server.STATE_FILE.read_text())['matches'][0]['players'][0]['life'] == 17
                with urllib.request.urlopen(base+'/api/server-info') as response:
                    assert json.load(response)['port'] == port
                buttons = [w for f in root.winfo_children() for w in f.winfo_children() if isinstance(w, desktop.ttk.Button)]
                for button in buttons[:2]: button.invoke()
                assert browser.call_count == 2
                results.append('PASS: board, operator, phone, assets, adjusted life persistence, port, and window buttons')
            finally:
                root.tk.call(root.protocol('WM_DELETE_WINDOW'))
        root.after(100, verify)
        return root
    with patch.object(tk, 'Tk', factory), patch.object(desktop.messagebox,'askyesno',return_value=True), patch.object(desktop.webbrowser,'open') as browser, patch.object(sys,'argv',['desktop.py','--port',str(port),'--no-browser']):
        assert desktop.main() == 0
    assert results
    with socket.socket() as sock:
        assert sock.connect_ex(('127.0.0.1', port)) != 0
    print(results[0])
    print('PASS: server socket closed after Stop and exit')

