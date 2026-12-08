#!/usr/bin/env python3
"""PCB Caneta: abre no navegador a tela que converte PNG/SVG em desenho com
caneta e conversa com o Klipper.

O servidor fica so neste PC (127.0.0.1) e repassa /api/... para o Moonraker
da impressora, entao nao depende da configuracao de CORS dela.
"""
import argparse
import sys
import urllib.error
import urllib.request
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

WEB = Path(__file__).resolve().parent / "web"
PAGES = {
    "/": ("index.html", "text/html; charset=utf-8"),
    "/index.html": ("index.html", "text/html; charset=utf-8"),
    "/app.js": ("app.js", "text/javascript; charset=utf-8"),
    "/core.js": ("core.js", "text/javascript; charset=utf-8"),
    "/style.css": ("style.css", "text/css; charset=utf-8"),
}


def make_handler(printer):
    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            if self.path.startswith("/api/"):
                self.proxy("GET")
                return
            page = PAGES.get(self.path.split("?")[0])
            if page is None:
                self.send_error(404)
                return
            body = (WEB / page[0]).read_bytes()
            self.reply(200, page[1], body)

        def do_POST(self):
            if self.path.startswith("/api/"):
                self.proxy("POST")
            else:
                self.send_error(404)

        def proxy(self, method):
            length = int(self.headers.get("Content-Length") or 0)
            body = self.rfile.read(length) if length else None
            headers = {}
            if self.headers.get("Content-Type"):
                headers["Content-Type"] = self.headers["Content-Type"]
            request = urllib.request.Request(
                printer + self.path[4:], data=body, method=method, headers=headers)
            try:
                with urllib.request.urlopen(request, timeout=120) as response:
                    self.reply(response.status, response.headers.get("Content-Type", "application/json"),
                               response.read())
            except urllib.error.HTTPError as error:
                self.reply(error.code, error.headers.get("Content-Type", "application/json"), error.read())
            except (urllib.error.URLError, OSError) as error:
                message = f'{{"error": {{"message": "impressora inacessivel: {error}"}}}}'
                self.reply(502, "application/json", message.encode())

        def reply(self, status, content_type, body):
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *args):
            pass

    return Handler


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--impressora", default="http://192.168.15.51",
                        help="endereco do Mainsail/Moonraker")
    parser.add_argument("--porta", type=int, default=8765)
    parser.add_argument("--sem-navegador", action="store_true")
    args = parser.parse_args()

    handler = make_handler(args.impressora.rstrip("/"))
    for port in range(args.porta, args.porta + 10):
        try:
            server = ThreadingHTTPServer(("127.0.0.1", port), handler)
            break
        except OSError:
            continue
    else:
        print("ERRO: nenhuma porta livre", file=sys.stderr)
        return 1

    url = f"http://127.0.0.1:{port}/"
    print(f"PCB Caneta em {url} (impressora {args.impressora}). Feche esta janela para sair.")
    if not args.sem_navegador:
        webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
