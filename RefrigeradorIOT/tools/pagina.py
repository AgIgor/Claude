# Gera src/pagina.h (gzip de web/index.html) antes de compilar.
Import("env")
import gzip, os

proj = env.subst("$PROJECT_DIR")
origem = os.path.join(proj, "web", "index.html")
destino = os.path.join(proj, "src", "pagina.h")

with open(origem, "rb") as f:
    dados = gzip.compress(f.read(), 9, mtime=0)

linhas = []
for i in range(0, len(dados), 20):
    linhas.append("  " + ",".join("0x%02x" % b for b in dados[i:i + 20]) + ",")
texto = (
    "// Gerado por tools/pagina.py a partir de web/index.html. Não edite.\n"
    "#pragma once\n#include <Arduino.h>\n"
    "const size_t PAGINA_LEN = %d;\n"
    "const uint8_t PAGINA[] PROGMEM = {\n%s\n};\n" % (len(dados), "\n".join(linhas))
)

antigo = open(destino, encoding="utf-8").read() if os.path.exists(destino) else ""
if antigo != texto:
    with open(destino, "w", encoding="utf-8") as f:
        f.write(texto)
    print("pagina.h: %d bytes (gzip)" % len(dados))
