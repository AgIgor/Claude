# Klipper Host (Android)

App que transforma um celular Android 7 ou mais novo, sem root, em host do Klipper.
A impressora vai no USB do celular, por cabo OTG.

- **Linux:** Alpine 3.23 (Python 3.12) dentro do proot, que vem do Termux. Fica em `files/rootfs` do app.
- **Klipper:** o app clona a URL e o branch escolhidos na tela. Há presets para o Klipper oficial e o Kalico, ou se digita a URL de outro fork. O botão **Trocar Klipper** reinstala só o Klipper e mantém as configurações.
- **Moonraker + Mainsail (nginx):** a página fica em `http://IP-do-celular:8080`, ou no botão **Abrir Mainsail**.
- **USB sem root:** o app lê a placa pela API USB do Android (CH340, CP210x e CDC) e expõe os bytes em `127.0.0.1:7130`. Dentro do Linux, o `socat` cria `/root/printer_data/comms/usb_serial`.

## Compilar

```
cd android
python build.py      # gera build/KlipperHost.apk (baixa o proot do Termux na 1ª vez)
```

Precisa de JDK 17 ou mais novo e do SDK em `D:\Android\Sdk` (platforms;android-34 e build-tools;35.0.1).
O `targetSdk` é 28 de propósito: com alvo acima disso, o Android 10+ não deixa executar o proot da pasta do app.

## Usar

1. Instale o APK, abra o app e toque em **Instalar tudo**. Leva de 10 a 30 minutos e baixa uns 400 MB; deixe o celular na tomada e no Wi-Fi.
2. Ligue a impressora no USB e aceite a permissão. Marque "sempre" para não perguntar de novo.
3. Abra o Mainsail e cole o seu `printer.cfg` em Máquina > printer.cfg. Na seção `[mcu]`, troque a linha `serial` por:
   `serial: /root/printer_data/comms/usb_serial`
   O baud é escolhido no app (a Ender 3 V3 SE usa 250000).
4. Desative a otimização de bateria do app nas configurações do Android.

No Android 12 ou mais novo também é preciso, uma vez, pelo ADB:
`adb shell device_config put activity_manager max_phantom_processes 2147483647`

## Arquivos

- `android/java/br/klipper/host/`: `PonteUsb` (USB↔TCP), `Linux` (proot, download do Alpine), `Tar`, `HostService` (serviço em primeiro plano), `MainActivity`, `WebActivity`.
- `android/linux/`: scripts e configs copiados para `/opt/kh` dentro do Alpine: `install.sh`, `start.sh`, `stop.sh`, `nginx.conf`, `moonraker.conf`, `printer.cfg` provisório e `mainsail.cfg`.
- `android/vendor.py`: baixa `proot`, `loader`, `libtalloc` e `libandroid-shmem` do repositório do Termux para arm64 e armv7.
