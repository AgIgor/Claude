"""Controle IR Tuya (WB3S) pela rede local, sem nuvem.

Uso:
  python ir.py status              mostra se o aparelho responde
  python ir.py aprender NOME       aponte o controle original e aperte o botão
  python ir.py enviar NOME [NOME…] dispara um ou mais códigos salvos
  python ir.py listar              lista os códigos salvos

A chave local vem de devices.json (gerado por `python -m tinytuya wizard`)
ou de config.json: {"id": "...", "ip": "...", "key": "..."}.
"""
import json
import sys
import time
from pathlib import Path

import tinytuya
from tinytuya.Contrib import IRRemoteControlDevice

AQUI = Path(__file__).resolve().parent
CODIGOS = AQUI / "codigos.json"
ID_PADRAO = "ebcc24a1067585674azsua"
IP_PADRAO = "192.168.15.41"


def carregar_config():
    cfg = AQUI / "config.json"
    if cfg.exists():
        c = json.loads(cfg.read_text(encoding="utf-8"))
        return c["id"], c.get("ip", IP_PADRAO), c["key"], c.get("versao", 3.3)
    dev = AQUI / "devices.json"
    if dev.exists():
        for d in json.loads(dev.read_text(encoding="utf-8")):
            if d.get("id") == ID_PADRAO:
                return d["id"], d.get("ip") or IP_PADRAO, d["key"], float(d.get("version") or 3.3)
    sys.exit("Sem chave local: rode `python -m tinytuya wizard` nesta pasta ou crie config.json.")


def conectar():
    dev_id, ip, key, versao = carregar_config()
    ir = IRRemoteControlDevice(dev_id, ip, key, version=versao, persist=True)
    if not ir.control_type:
        sys.exit("Não consegui detectar o tipo do controle (DPS 201 ou 1-13). Veja `python ir.py status`.")
    return ir


def ler_codigos():
    return json.loads(CODIGOS.read_text(encoding="utf-8")) if CODIGOS.exists() else {}


def salvar_codigos(c):
    CODIGOS.write_text(json.dumps(c, indent=2, ensure_ascii=False), encoding="utf-8")


def main(args):
    if not args or args[0] in ("-h", "--help", "ajuda"):
        print(__doc__)
        return
    cmd, resto = args[0], args[1:]

    if cmd == "listar":
        for nome in sorted(ler_codigos()):
            print(nome)
        return

    if cmd == "status":
        dev_id, ip, key, versao = carregar_config()
        d = tinytuya.Device(dev_id, ip, key, version=versao)
        print(json.dumps(d.status(), indent=2, ensure_ascii=False))
        return

    ir = conectar()

    if cmd == "aprender":
        if len(resto) != 1:
            sys.exit("uso: python ir.py aprender NOME")
        print("Aperte o botão do controle original apontado para o aparelho (30 s)…")
        codigo = ir.receive_button(timeout=30)
        if not codigo:
            sys.exit("Nada recebido.")
        c = ler_codigos()
        c[resto[0]] = codigo
        salvar_codigos(c)
        print(f"'{resto[0]}' salvo ({len(codigo)} caracteres).")
        return

    if cmd == "enviar":
        c = ler_codigos()
        for i, nome in enumerate(resto):
            if nome not in c:
                sys.exit(f"Código '{nome}' não existe. Use `python ir.py listar`.")
            if i:
                time.sleep(0.4)
            ir.send_button(c[nome])
            print(f"enviado: {nome}")
        return

    sys.exit(f"Comando desconhecido: {cmd}")


if __name__ == "__main__":
    main(sys.argv[1:])
