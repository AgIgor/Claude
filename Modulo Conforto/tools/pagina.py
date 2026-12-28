# Gera src/pagina.h a partir de web/index.html.
import os
Import("env")  # noqa: F821
raiz = env["PROJECT_DIR"]  # noqa: F821
with open(os.path.join(raiz, "web", "index.html"), encoding="utf-8") as f:
    html = f.read()
novo = '// Gerado por tools/pagina.py. Edite web/index.html.\n#pragma once\n#include <Arduino.h>\nstatic const char PAGINA[] PROGMEM = R"PAGINA(' + html + ')PAGINA";\n'
destino = os.path.join(raiz, "src", "pagina.h")
atual = open(destino, encoding="utf-8").read() if os.path.exists(destino) else ""
if atual != novo:
    with open(destino, "w", encoding="utf-8", newline="\n") as f:
        f.write(novo)
