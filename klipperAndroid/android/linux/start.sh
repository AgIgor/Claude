#!/bin/sh
# Sobe a ponte serial, o Klipper, o Moonraker e o Mainsail (nginx).
# Variáveis vindas do app: PONTE_PORTA (TCP da ponte USB no Android), WEB_PORTA.
PD=/root/printer_data
KH=/opt/kh
mkdir -p $PD/config $PD/logs $PD/gcodes $PD/comms $PD/database /tmp/nginx
rm -f $PD/comms/*

sed "s/@WEB_PORTA@/${WEB_PORTA:-8080}/" $KH/nginx.conf > /tmp/nginx/nginx.conf

sempre() {
    nome=$1
    shift
    (
        while true; do
            echo "[$nome] iniciando"
            "$@"
            echo "[$nome] parou (código $?), reinicia em 3 s"
            sleep 3
        done
    ) &
}

# A placa fica no USB do Android; o app expõe os bytes em TCP local e o socat
# cria a porta serial virtual que o Klipper abre como se fosse /dev/ttyUSB0.
sempre ponte socat -d pty,link=$PD/comms/usb_serial,rawer,echo=0 tcp:127.0.0.1:${PONTE_PORTA:-7130}
sempre klipper /root/klippy-env/bin/python /root/klipper/klippy/klippy.py $PD/config/printer.cfg \
    -I $PD/comms/klippy.serial -l $PD/logs/klippy.log -a $PD/comms/klippy.sock
sempre moonraker /root/moonraker-env/bin/python /root/moonraker/moonraker/moonraker.py -d $PD
sempre web nginx -c /tmp/nginx/nginx.conf -g 'daemon off;'
echo "Serviços iniciados"
wait
