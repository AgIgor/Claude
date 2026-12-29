#!/usr/bin/env python3
"""Gera android/build/KlipperHost.apk só com o Android SDK, sem Gradle.

Precisa de: JDK 17+ e SDK com platforms;android-34 e build-tools;35.0.1
(ANDROID_HOME ou D:\\Android\\Sdk). Na primeira vez baixa o proot do Termux (vendor.py).
A chave fica fora do repositório; mantê-la permite instalar versões novas por cima.
"""
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

import vendor

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "build"
SDK = Path(os.environ.get("ANDROID_HOME") or r"D:\Android\Sdk")
TOOLS = SDK / "build-tools" / "35.0.1"
ANDROID_JAR = SDK / "platforms" / "android-34" / "android.jar"
KEY = Path.home() / ".android" / "klipper-host.jks"
KEY_PASS = "android"
VERSION_CODE, VERSION_NAME = "10", "1.9"
MIN_SDK = "24"     # Android 7: o mínimo dos binários do Termux
TARGET_SDK = "28"  # acima disso o Android 10+ proíbe executar o proot da pasta do app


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
    destino.mkdir(parents=True)
    for abi, arch in vendor.ARCHS.items():
        origem = vendor.preparar(abi, arch)
        alvo = destino / "bin" / abi
        alvo.mkdir(parents=True)
        for f in origem.iterdir():
            if f.name != "versao.txt":
                shutil.copy(f, alvo / f.name)
    linux = destino / "linux"
    linux.mkdir()
    for f in (ROOT / "linux").iterdir():
        # scripts do Linux precisam de fim de linha \n mesmo vindo do Windows
        (linux / f.name).write_bytes(f.read_bytes().replace(b"\r\n", b"\n"))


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
            "-keypass", KEY_PASS, "-alias", "klipperhost", "-keyalg", "RSA", "-keysize", "2048",
            "-validity", "20000", "-dname", "CN=Klipper Host")

    aligned = OUT / "aligned.apk"
    final = OUT / "KlipperHost.apk"
    run(tool("zipalign"), "-f", "-p", "4", base, aligned)
    run(tool("apksigner"), "sign", "--ks", KEY, "--ks-pass", f"pass:{KEY_PASS}",
        "--out", final, aligned)
    run(tool("apksigner"), "verify", final)
    print(f"{final} ({final.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
