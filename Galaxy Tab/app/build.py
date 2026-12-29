#!/usr/bin/env python3
"""Gera app/build/PainelPC.apk só com o Android SDK, sem Gradle.

Precisa de JDK 17 ou 21 (JAVA_HOME), build-tools;35.0.1 e platforms;android-19.
Compilar contra a API 19 garante que nada mais novo que o Android 4.4 seja usado.
A chave fica fora do repositório: sem ela não dá para atualizar o app já instalado.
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
JAR = SDK / "platforms" / "android-19" / "android.jar"
JAVA = Path(os.environ.get("JAVA_HOME") or r"C:\Program Files\Java\jdk-21")
KEY = Path.home() / ".android" / "painelpc.jks"
SENHA = "android"
VERSAO = ("3", "2.1")


def tool(nome):
    for s in (".exe", ".bat", ""):
        if (TOOLS / (nome + s)).exists():
            return TOOLS / (nome + s)
    sys.exit(f"Não achei {nome} em {TOOLS}")


def run(*a):
    subprocess.run([str(x) for x in a], check=True, env={**os.environ, "JAVA_HOME": str(JAVA)})


def main():
    if not JAR.exists():
        sys.exit(f"Não achei {JAR}")
    shutil.rmtree(OUT, ignore_errors=True)
    (OUT / "classes").mkdir(parents=True)
    (OUT / "gen").mkdir()
    base, alinhado, final = OUT / "base.apk", OUT / "alinhado.apk", OUT / "PainelPC.apk"
    run(tool("aapt2"), "compile", "--dir", ROOT / "res", "-o", OUT / "res.zip")
    run(tool("aapt2"), "link", "-I", JAR, "--manifest", ROOT / "AndroidManifest.xml", "--java", OUT / "gen",
        "--min-sdk-version", "19", "--target-sdk-version", "19", "--version-code", VERSAO[0],
        "--version-name", VERSAO[1], "-o", base, OUT / "res.zip")
    run(JAVA / "bin" / "javac", "-source", "8", "-target", "8", "-Xlint:-options", "-encoding", "UTF-8",
        "-bootclasspath", JAR, "-d", OUT / "classes", *(ROOT / "java").rglob("*.java"), *(OUT / "gen").rglob("*.java"))
    run(tool("d8"), "--release", "--min-api", "19", "--lib", JAR, "--output", OUT, *(OUT / "classes").rglob("*.class"))
    with zipfile.ZipFile(base, "a", zipfile.ZIP_DEFLATED) as apk:
        apk.write(OUT / "classes.dex", "classes.dex")
    if not KEY.exists():
        KEY.parent.mkdir(exist_ok=True)
        run(JAVA / "bin" / "keytool", "-genkeypair", "-keystore", KEY, "-storepass", SENHA, "-keypass", SENHA,
            "-alias", "painelpc", "-keyalg", "RSA", "-keysize", "2048", "-validity", "20000", "-dname", "CN=Painel PC")
    run(tool("zipalign"), "-f", "4", base, alinhado)
    run(tool("apksigner"), "sign", "--ks", KEY, "--ks-pass", f"pass:{SENHA}", "--v4-signing-enabled", "false", "--out", final, alinhado)
    run(tool("apksigner"), "verify", "--min-sdk-version", "19", final)
    print(f"{final} ({final.stat().st_size / 1024:.0f} KB)")


if __name__ == "__main__":
    main()
