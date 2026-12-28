#!/bin/sh
# Compila o núcleo do ESP para o PC, com as duas bibliotecas de criptografia (Git Bash, gcc do PlatformIO).
# Na primeira vez baixa BearSSL, mbedTLS e ArduinoJson para teste/build.
set -e
cd "$(dirname "$0")"; mkdir -p build/shim/bearssl build/b build/m
export PATH="${GCC:-/d/Dev/.platformio/packages/toolchain-gccmingw32/bin}:$PATH"
cd build
pega() { [ -d "$1" ] || git clone -q --depth 1 $3 "$2" "$1"; }
pega bearssl https://github.com/earlephilhower/bearssl-esp8266 & p1=$!
pega mbedtls https://github.com/Mbed-TLS/mbedtls "-b v2.28.7" 2>/dev/null & p2=$!
pega json https://github.com/bblanchon/ArduinoJson "-b v7.4.3" 2>/dev/null & p3=$!
wait $p1; wait $p2; wait $p3
echo '#include <malloc.h>' > shim/alloca.h; cp bearssl/inc/*.h shim/bearssl/
# alguns arquivos do BearSSL (sorteio do sistema) não compilam no Windows e não são usados aqui
[ -f libbear.a ] || { find bearssl/src -name '*.c' | xargs -P 8 -I{} sh -c 'gcc -O1 -w -Ibearssl/inc -Ibearssl/src -Ishim -c {} -o b/$(basename {} .c).o 2>/dev/null || true'; ar rcs libbear.a b/*.o; }
[ -f libmbed.a ] || { find mbedtls/library -name '*.c' | xargs -P 8 -I{} sh -c 'gcc -O1 -w -Imbedtls/include -Imbedtls/library -c {} -o m/$(basename {} .c).o'; ar rcs libmbed.a m/*.o; }
F="../aparelho_pc.cpp ../../esp/CasaMqtt/src/CasaNucleo.cpp ../../esp/CasaMqtt/src/CasaCripto.cpp"
G="g++ -std=c++14 -O1 -static -Ijson/src -I../../esp/CasaMqtt/src"
$G -DCASA_BEARSSL -Ishim -Ishim/bearssl $F libbear.a -ladvapi32 -o bearssl.exe & p1=$!
$G -Imbedtls/include $F libmbed.a -ladvapi32 -lws2_32 -o mbedtls.exe & p2=$!
wait $p1; wait $p2
echo pronto
