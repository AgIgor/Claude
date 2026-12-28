"""Deixa o tablet baixar o APK pelo Wi-Fi. Serve só este arquivo, para a rede local. Ctrl+C encerra."""
import socket
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

APK = Path(__file__).resolve().parent / "app" / "build" / "PainelPC.apk"
PORTA = 8099


class Pagina(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path == "/PainelPC.apk" and APK.exists():
            corpo, tipo = APK.read_bytes(), "application/vnd.android.package-archive"
        elif self.path == "/":
            corpo, tipo = ("<!DOCTYPE html><meta charset=utf-8><meta name=viewport content='width=device-width'>"
                           "<title>Painel PC</title><body style='font:22px sans-serif;margin:40px'>"
                           "<h1>Painel PC</h1><a href='/PainelPC.apk'>Baixar o aplicativo</a>").encode(), "text/html"
        else:
            return self.send_error(404)
        self.send_response(200)
        self.send_header("Content-Type", tipo)
        self.send_header("Content-Length", str(len(corpo)))
        self.end_headers()
        self.wfile.write(corpo)


s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.connect(("192.168.0.1", 9))  # não envia nada: só descobre o IP deste PC na rede
print(f"No navegador do tablet, abra:  http://{s.getsockname()[0]}:{PORTA}", flush=True)
ThreadingHTTPServer(("", PORTA), Pagina).serve_forever()
