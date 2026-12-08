# Compacta web/index.html (gzip) e gera src/web_index.h para o firmware servir a página.
# Roda sozinho antes de cada compilação (extra_scripts = pre:tools/embed_web.py).
import gzip, os, re

try:
    Import("env")  # noqa: F821  (PlatformIO)
    ROOT = env.subst("$PROJECT_DIR")  # noqa: F821
except NameError:
    ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

src = os.path.join(ROOT, "web", "index.html")
dst = os.path.join(ROOT, "src", "web_index.h")

if not os.path.exists(dst) or os.path.getmtime(src) > os.path.getmtime(dst):
    html = open(src, encoding="utf-8").read()
    # remove só comentários HTML e espaço de indentação (sem mexer em JS/CSS)
    html = re.sub(r"<!--.*?-->", "", html, flags=re.S)
    html = "\n".join(l.strip() for l in html.splitlines() if l.strip())
    gz = gzip.compress(html.encode("utf-8"), 9, mtime=0)
    lines = []
    for i in range(0, len(gz), 20):
        lines.append(",".join(str(b) for b in gz[i:i + 20]))
    with open(dst, "w") as f:
        f.write("// Gerado por tools/embed_web.py a partir de web/index.html - não edite.\n#pragma once\n")
        f.write("#include <pgmspace.h>\n")
        f.write("static const size_t INDEX_GZ_LEN = %d;\n" % len(gz))
        f.write("static const uint8_t INDEX_GZ[] PROGMEM = {\n" + ",\n".join(lines) + "\n};\n")
    print("embed_web: index.html %d bytes -> %d bytes gzip" % (len(html), len(gz)))
