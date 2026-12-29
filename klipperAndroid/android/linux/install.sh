#!/bin/sh
# Roda dentro do Alpine (proot). Variáveis vindas do app:
#   MODO           tudo | klipper | atualizar
#   KLIPPER_REPO   URL git do Klipper ou de um fork
#   KLIPPER_BRANCH branch (vazio = padrão do repositório)
set -e
PD=/root/printer_data
KH=/opt/kh
MOONRAKER_REPO=https://github.com/Arksine/moonraker.git
MAINSAIL_ZIP=https://github.com/mainsail-crew/mainsail/releases/latest/download/mainsail.zip

passo() { echo; echo "== $*"; }

pastas() {
    mkdir -p $PD/config $PD/logs $PD/gcodes $PD/comms $PD/database /tmp
}

pacotes() {
    passo "Pacotes do Alpine (demora na primeira vez)"
    apk update
    apk add --no-progress \
        git python3 python3-dev py3-pip py3-setuptools py3-wheel \
        build-base linux-headers libffi-dev \
        jpeg-dev zlib-dev freetype-dev libsodium libsodium-dev openssl-dev \
        nginx socat curl unzip ca-certificates tzdata procps
}

# pip com versões fixas do projeto; se alguma não compilar no musl, tenta as mais novas.
pip_req() {
    py=$1
    req=$2
    if ! $py -m pip install --prefer-binary --disable-pip-version-check -r "$req"; then
        echo "-- versões fixas falharam; tentando versões mais novas"
        sed -e 's/#.*//' -e 's/[;=<>~!].*//' -e 's/[[:space:]]//g' "$req" | grep -v -e '^$' -e '^-' | sort -u > /tmp/req-livre.txt
        $py -m pip install --prefer-binary --disable-pip-version-check -r /tmp/req-livre.txt
    fi
}

venv() {
    rm -rf "$1"
    python3 -m venv --system-site-packages "$1" || python3 -m venv --without-pip --system-site-packages "$1"
}

klipper() {
    passo "Klipper: $KLIPPER_REPO ${KLIPPER_BRANCH:-(branch padrão)}"
    rm -rf /root/klipper
    if [ -n "$KLIPPER_BRANCH" ]; then
        git clone --branch "$KLIPPER_BRANCH" "$KLIPPER_REPO" /root/klipper
    else
        git clone "$KLIPPER_REPO" /root/klipper
    fi
    klipper_env
}

klipper_env() {
    passo "Ambiente Python do Klipper"
    venv /root/klippy-env
    req=/root/klipper/scripts/klippy-requirements.txt
    [ -f "$req" ] && pip_req /root/klippy-env/bin/python "$req"
    passo "Compilando o chelper do Klipper"
    cd /root/klipper/klippy
    /root/klippy-env/bin/python -c 'import chelper; chelper.get_ffi(); print("chelper ok")'
    cd /root
    registrar
}

registrar() {
    cd /root/klipper
    echo "$(git remote get-url origin) $(git rev-parse --abbrev-ref HEAD) $(git describe --always --tags 2>/dev/null)" > $KH/klipper.txt
    cd /root
}

moonraker() {
    passo "Moonraker"
    rm -rf /root/moonraker
    git clone "$MOONRAKER_REPO" /root/moonraker
    moonraker_env
}

moonraker_env() {
    venv /root/moonraker-env
    pip_req /root/moonraker-env/bin/python /root/moonraker/scripts/moonraker-requirements.txt
}

mainsail() {
    passo "Mainsail"
    rm -rf /root/mainsail /tmp/mainsail.zip
    curl -fL --retry 3 -o /tmp/mainsail.zip "$MAINSAIL_ZIP"
    mkdir -p /root/mainsail
    unzip -q -o /tmp/mainsail.zip -d /root/mainsail
    rm -f /tmp/mainsail.zip
}

configs() {
    passo "Configurações"
    [ -f $PD/config/moonraker.conf ] || cp $KH/moonraker.conf $PD/config/moonraker.conf
    [ -f $PD/config/printer.cfg ] || cp $KH/printer.cfg $PD/config/printer.cfg
    [ -f $PD/config/mainsail.cfg ] || cp $KH/mainsail.cfg $PD/config/mainsail.cfg
    echo "printer.cfg, moonraker.conf e mainsail.cfg em $PD/config"
}

atualizar() {
    passo "Atualizando Klipper"
    cd /root/klipper && git checkout -- klippy/extras/prtouch.py klippy/extras/hx711s.py 2>/dev/null; git pull --ff-only
    klipper_env
    passo "Atualizando Moonraker"
    cd /root/moonraker && git pull --ff-only
    moonraker_env
    mainsail
}

pastas
case "$MODO" in
    tudo)      pacotes; klipper; moonraker; mainsail; configs ;;
    klipper)   klipper ;;
    atualizar) atualizar ;;
    *)         echo "MODO desconhecido: $MODO"; exit 2 ;;
esac
touch $KH/instalado
passo "Pronto"
