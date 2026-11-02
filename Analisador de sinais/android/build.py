#!/usr/bin/env python3
"""Gera android/build/ACRemote.apk só com o Android SDK, sem Gradle.

Precisa de: JDK 17 ou mais novo e SDK com platforms;android-34 e build-tools;35.0.1.
SDK em ANDROID_HOME ou D:\\Android\\Sdk.
A chave fica fora do repositório. Mantê-la permite instalar versões novas por cima da anterior.
"""
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "build"
SDK = Path(os.environ.get("ANDROID_HOME") or r"D:\Android\Sdk")
TOOLS = SDK / "build-tools" / "35.0.1"
ANDROID_JAR = SDK / "platforms" / "android-34" / "android.jar"
KEY = Path.home() / ".android" / "acremote.jks"
KEY_PASS = "android"
VERSION_CODE, VERSION_NAME = "1", "1.0"
MIN_SDK = "26"
TARGET_SDK = "34"   # 35 obriga a desenhar sob as barras do sistema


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


def main():
    if not ANDROID_JAR.exists():
        sys.exit(f"Não achei {ANDROID_JAR}")
    shutil.rmtree(OUT, ignore_errors=True)
    (OUT / "classes").mkdir(parents=True)
    (OUT / "gen").mkdir()

    resources = OUT / "res.zip"
    base = OUT / "base.apk"
    run(tool("aapt2"), "compile", "--dir", ROOT / "res", "-o", resources)
    run(tool("aapt2"), "link", "-I", ANDROID_JAR, "--manifest", ROOT / "AndroidManifest.xml",
        "--java", OUT / "gen", "--min-sdk-version", MIN_SDK, "--target-sdk-version", TARGET_SDK,
        "--version-code", VERSION_CODE, "--version-name", VERSION_NAME, "-o", base, resources)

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
            "-keypass", KEY_PASS, "-alias", "acremote", "-keyalg", "RSA", "-keysize", "2048",
            "-validity", "20000", "-dname", "CN=ACRemote")

    aligned = OUT / "aligned.apk"
    final = OUT / "ACRemote.apk"
    run(tool("zipalign"), "-f", "-p", "4", base, aligned)
    run(tool("apksigner"), "sign", "--ks", KEY, "--ks-pass", f"pass:{KEY_PASS}",
        "--out", final, aligned)
    run(tool("apksigner"), "verify", final)
    print(f"{final} ({final.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
