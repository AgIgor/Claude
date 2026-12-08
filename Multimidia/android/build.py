#!/usr/bin/env python3
"""Gera android/build/Painel.apk só com o Android SDK, sem Gradle.

Precisa de: JDK 17 ou mais novo e SDK com platforms;android-34 e build-tools;35.0.1.
SDK em ANDROID_HOME ou D:\\Android\\Sdk.
A página vem de ../painel/index.html; a fonte vai embutida, porque no carro pode não haver internet.
A chave fica fora do repositório. Mantê-la permite instalar versões novas por cima da anterior.
"""
import base64
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "build"
PAGINA = ROOT.parent / "painel" / "index.html"
FONTES = ROOT / "fontes"
SDK = Path(os.environ.get("ANDROID_HOME") or r"D:\Android\Sdk")
TOOLS = SDK / "build-tools" / "35.0.1"
ANDROID_JAR = SDK / "platforms" / "android-34" / "android.jar"
KEY = Path.home() / ".android" / "painel-carro.jks"
KEY_PASS = "android"
# Suba "painel" a cada mudança na página e "app" a cada mudança no Java/manifesto.
VERSOES = json.loads((ROOT / "versao.json").read_text(encoding="utf-8"))
VERSION_CODE, VERSION_NAME = str(VERSOES["app"]), f'{VERSOES["app"]}.{VERSOES["painel"]}'
MIN_SDK = "26"
TARGET_SDK = "34"


def tool(name):
    for suffix in ("", ".exe", ".bat"):
        path = TOOLS / (name + suffix)
        if path.exists():
            return str(path)
    sys.exit(f"Não achei {name} em {TOOLS}")


def jdk(name):
    home = os.environ.get("JAVA_HOME")
    path = Path(home) / "bin" / name if home else None
    return str(path) if path and path.with_suffix(".exe").exists() else name


def run(*args):
    subprocess.run([str(a) for a in args], check=True)


def montar_assets(destino):
    """Copia a página para assets/painel.html como documento completo, com a fonte local."""
    destino.mkdir(parents=True)
    corpo = PAGINA.read_text(encoding="utf-8")
    corpo = re.sub(r'<link rel="(preconnect|stylesheet)" href="https://fonts\.[^"]+"[^>]*>\n?', "", corpo)
    faces = "".join(
        f'@font-face{{font-family:"Saira Semi Condensed";font-weight:{p};font-display:block;'
        f'src:url(fontes/saira-{p}.woff2) format("woff2")}}'
        for p in (300, 500, 700))
    # Barlow vai dentro da página (base64): assim chega também pela atualização só da página
    faces += "".join(
        f'@font-face{{font-family:"Barlow Semi Condensed";font-weight:{p};font-display:block;'
        f'src:url(data:font/woff2;base64,{base64.b64encode((FONTES / f"barlow-{p}.woff2").read_bytes()).decode()}) format("woff2")}}'
        for p in (400, 500, 600))
    html = ('<!doctype html>\n<html lang="pt-BR"><head><meta charset="utf-8">\n'
            '<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no,viewport-fit=cover">\n'
            f'<style>{faces}</style>\n</head><body>\n{corpo}\n</body></html>\n')
    (destino / "painel.html").write_text(html, encoding="utf-8")
    (destino / "painel.versao").write_text(str(VERSOES["painel"]), encoding="ascii")
    shutil.copytree(FONTES, destino / "fontes")


def main():
    if not ANDROID_JAR.exists():
        sys.exit(f"Não achei {ANDROID_JAR}")
    shutil.rmtree(OUT, ignore_errors=True)
    (OUT / "classes").mkdir(parents=True)
    (OUT / "gen").mkdir()
    montar_assets(OUT / "assets")

    resources = OUT / "res.zip"
    base = OUT / "base.apk"
    run(tool("aapt2"), "compile", "--dir", ROOT / "res", "-o", resources)
    run(tool("aapt2"), "link", "-I", ANDROID_JAR, "--manifest", ROOT / "AndroidManifest.xml",
        "--java", OUT / "gen", "--min-sdk-version", MIN_SDK, "--target-sdk-version", TARGET_SDK,
        "--version-code", VERSION_CODE, "--version-name", VERSION_NAME,
        "-A", OUT / "assets", "-o", base, resources)

    sources = [*(ROOT / "java").rglob("*.java"), *(OUT / "gen").rglob("*.java")]
    run(jdk("javac"), "-source", "8", "-target", "8", "-Xlint:-options", "-encoding", "UTF-8",
        "-bootclasspath", os.pathsep.join([str(ANDROID_JAR), str(TOOLS / "core-lambda-stubs.jar")]),
        "-d", OUT / "classes", *sources)
    run(tool("d8"), "--release", "--min-api", MIN_SDK, "--lib", ANDROID_JAR, "--output", OUT,
        *(OUT / "classes").rglob("*.class"))

    with zipfile.ZipFile(base, "a", zipfile.ZIP_DEFLATED) as apk:
        apk.write(OUT / "classes.dex", "classes.dex")

    if not KEY.exists():
        KEY.parent.mkdir(exist_ok=True)
        run(jdk("keytool"), "-genkeypair", "-keystore", KEY, "-storepass", KEY_PASS,
            "-keypass", KEY_PASS, "-alias", "painel", "-keyalg", "RSA", "-keysize", "2048",
            "-validity", "20000", "-dname", "CN=Painel")

    aligned = OUT / "aligned.apk"
    final = OUT / "Painel.apk"
    run(tool("zipalign"), "-f", "-p", "4", base, aligned)
    run(tool("apksigner"), "sign", "--ks", KEY, "--ks-pass", f"pass:{KEY_PASS}",
        "--out", final, aligned)
    run(tool("apksigner"), "verify", final)
    print(f"{final} ({final.stat().st_size} bytes)")

    # pasta pronta para servir as atualizações (servidor local, GitHub Pages, etc.)
    ota = OUT / "ota"
    ota.mkdir()
    shutil.copy(final, ota / "Painel.apk")
    shutil.copy(OUT / "assets" / "painel.html", ota / "painel.html")
    (ota / "versao.json").write_text(json.dumps(VERSOES), encoding="utf-8")
    print(f"OTA em {ota}: app {VERSOES['app']}, painel {VERSOES['painel']}")


if __name__ == "__main__":
    main()
