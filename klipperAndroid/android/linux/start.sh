#!/bin/sh
# Sobe a ponte serial, o Klipper, o Moonraker e o Mainsail (nginx).
# Variáveis vindas do app: PONTE_PORTA (TCP da ponte USB no Android), WEB_PORTA.
PD=/root/printer_data
KH=/opt/kh
mkdir -p $PD/config $PD/logs $PD/gcodes $PD/comms $PD/database /tmp/nginx
rm -f $PD/comms/*

sed "s/@WEB_PORTA@/${WEB_PORTA:-8080}/" $KH/nginx.conf > /tmp/nginx/nginx.conf

# Correção do flock (ver khfix.py) em todo venv; vale para qualquer fork do Klipper.
for sp in /root/klippy-env/lib/python3*/site-packages /root/moonraker-env/lib/python3*/site-packages; do
    [ -d "$sp" ] || continue
    cp $KH/khfix.py "$sp/khfix.py"
    echo "import khfix" > "$sp/kh.pth"
done

# Correção do PRTOUCH_PROBE_ZOFFSET do fork jpcurti (ver patch_prtouch.py); sem efeito em outros Klippers.
python3 $KH/patch_prtouch.py /root/klipper/klippy/extras/prtouch.py

sempre() {
    nome=$1
    shift
    (
        while true; do
            echo "[$nome] iniciando $(date '+%H:%M:%S')"
            "$@"
            echo "[$nome] parou (código $?) $(date '+%H:%M:%S'), reinicia em 3 s"
            sleep 3
        done
    ) &
}

# Retrato do sistema a cada minuto em logs/kh-diag.log (dá para ler pelo Mainsail).
diagnostico() {
    while true; do
        {
            echo "== $(date)"
            echo "-- processos"
            ps -o pid,ppid,etime,args 2>/dev/null || ps
            echo "-- comms"
            ls -la $PD/comms
            echo "-- socket do Klipper"
            python3 - <<'EOF'
import socket
s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
s.settimeout(3)
try:
    s.connect("/root/printer_data/comms/klippy.sock")
    s.sendall(b'{"id": 1, "method": "info", "params": {}}\x03')
    print("resposta:", s.recv(300)[:300])
except Exception as e:
    print("falhou:", repr(e))
EOF
        } > $PD/logs/kh-diag.log 2>&1
        sleep 60
    done
}

{
    # A placa fica no USB do Android; o app expõe os bytes em TCP local e o socat
    # cria a porta serial virtual que o Klipper abre como se fosse /dev/ttyUSB0.
    sempre ponte socat -d pty,link=$PD/comms/usb_serial,rawer,echo=0 tcp:127.0.0.1:${PONTE_PORTA:-7130}
    sempre klipper /root/klippy-env/bin/python /root/klipper/klippy/klippy.py $PD/config/printer.cfg \
        -I $PD/comms/klippy.serial -l $PD/logs/klippy.log -a $PD/comms/klippy.sock
    sempre moonraker /root/moonraker-env/bin/python /root/moonraker/moonraker/moonraker.py -d $PD
    sempre web nginx -c /tmp/nginx/nginx.conf -g 'daemon off;'
    diagnostico &
    echo "Serviços iniciados $(date)"
    wait
} 2>&1 | tee $PD/logs/kh-start.log
