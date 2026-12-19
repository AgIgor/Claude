#!/bin/sh
# Primeiro os laços que reiniciam os serviços, depois os serviços.
pkill -f /opt/kh/start.sh
pkill -f klippy.py
pkill -f moonraker.py
pkill socat
pkill nginx
pkill tee
sleep 1
pkill -9 -f klippy.py
pkill -9 -f moonraker.py
pkill -9 nginx
exit 0
