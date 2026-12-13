#!/usr/bin/env python3
"""Baixa o proot do Termux (e as bibliotecas dele) para assets/bin/<abi>/.

O Android do celular não tem tar com xz, então os .deb são abertos aqui no PC.
Resultado fica em vendor/<abi>/ e é reaproveitado nas próximas compilações.
"""
import io
import lzma
import sys
import tarfile
import urllib.request
from pathlib import Path

REPO = "https://packages.termux.dev/apt/termux-main"
ARCHS = {"arm64-v8a": "aarch64", "armeabi-v7a": "arm"}
PACOTES = ["proot", "libtalloc", "libandroid-shmem"]
# arquivo dentro do .deb -> nome final no app
QUERO = {
    "bin/proot": "proot",
    "libexec/proot/loader": "loader",
    "libexec/proot/loader32": "loader32",
    "lib/libtalloc.so.2": "libtalloc.so.2",
    "lib/libandroid-shmem.so": "libandroid-shmem.so",
}
VENDOR = Path(__file__).resolve().parent / "vendor"


def baixar(url):
    with urllib.request.urlopen(url, timeout=60) as r:
        return r.read()


def indice(arch):
    texto = baixar(f"{REPO}/dists/stable/main/binary-{arch}/Packages").decode()
    pacotes = {}
    for bloco in texto.split("\n\n"):
        campos = dict(l.split(": ", 1) for l in bloco.splitlines() if ": " in l and not l.startswith(" "))
        if "Package" in campos:
            pacotes[campos["Package"]] = campos
    return pacotes


def data_tar(deb):
    """Lê o arquivo ar do .deb e devolve o data.tar.* aberto."""
    assert deb[:8] == b"!<arch>\n"
    pos = 8
    while pos < len(deb):
        nome = deb[pos:pos + 16].decode().strip().rstrip("/")
        tam = int(deb[pos + 48:pos + 58].decode().strip())
        corpo = deb[pos + 60:pos + 60 + tam]
        if nome.startswith("data.tar"):
            if nome.endswith(".xz"):
                corpo = lzma.decompress(corpo)
            return tarfile.open(fileobj=io.BytesIO(corpo))
        pos += 60 + tam + (tam & 1)
    raise ValueError("data.tar não encontrado")


def preparar(abi, arch):
    destino = VENDOR / abi
    if all((destino / n).exists() for n in ("proot", "loader", "libtalloc.so.2")):
        return destino
    destino.mkdir(parents=True, exist_ok=True)
    idx = indice(arch)
    for p in PACOTES:
        info = idx[p]
        print(f"  {abi}: {p} {info['Version']}")
        tar = data_tar(baixar(f"{REPO}/{info['Filename']}"))
        membros = {m.name.split("/files/usr/", 1)[-1]: m for m in tar.getmembers()}
        for origem, final in QUERO.items():
            m = membros.get(origem)
            while m is not None and m.issym():           # libtalloc.so.2 -> libtalloc.so.2.5.0
                m = membros.get(str(Path(origem).parent / m.linkname).replace("\\", "/"))
            if m is not None and m.isfile():
                (destino / final).write_bytes(tar.extractfile(m).read())
    (destino / "versao.txt").write_text(" ".join(f"{p}={idx[p]['Version']}" for p in PACOTES))
    return destino


def main():
    for abi, arch in ARCHS.items():
        d = preparar(abi, arch)
        print(abi, sorted(f.name for f in d.iterdir()))


if __name__ == "__main__":
    sys.exit(main())
