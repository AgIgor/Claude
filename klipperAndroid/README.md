# Klipper Host (Android)

App que transforma um celular Android 7 ou mais novo, sem root, em host do Klipper.
A impressora vai no USB do celular, por cabo OTG.

- **Linux:** Alpine 3.23 (Python 3.12) dentro do proot, que vem do Termux. Fica em `files/rootfs` do app.
- **Klipper:** o app clona a URL e o branch escolhidos na tela. Há presets para o Klipper oficial, o Kalico e o fork da Ender 3 V3 SE com PRTouch (jpcurti); também se pode digitar a URL de outro fork. O botão **Trocar Klipper** reinstala só o Klipper e mantém as configurações.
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
4. Desative a otimização de bateria do app (o botão no app abre o pedido). Em celulares Xiaomi/MIUI, deixe também a economia de bateria em "Sem restrições", ligue o início automático e trave o app nos recentes.
5. Deixe marcada a opção **tela**: ela mantém a tela acesa no brilho mínimo enquanto o host roda. Com o celular dormindo, o Android atrasa o Klipper e a impressão para com "Timer too close".

Outros apps podem ficar abertos: o Klipper roda num serviço em primeiro plano. O Mobileraker (ou outra interface do Moonraker) conecta em `http://IP-do-celular:8080`. A porta 7125 também funciona, sem senha na rede local.

Os logs ficam em `http://IP-do-celular:8080/kh-logs/` (`klippy.log`, `moonraker.log`, `kh-start.log`, `kh-app.log`).

No Android 12 ou mais novo também é preciso, uma vez, pelo ADB:
`adb shell device_config put activity_manager max_phantom_processes 2147483647`

## Arquivos

- `android/java/br/klipper/host/`: `PonteUsb` (USB↔TCP), `Linux` (proot, download do Alpine), `Tar`, `HostService` (serviço em primeiro plano), `MainActivity`, `WebActivity`.
- `android/linux/`: scripts e configs copiados para `/opt/kh` dentro do Alpine: `install.sh`, `start.sh`, `stop.sh`, `nginx.conf`, `moonraker.conf`, `printer.cfg` provisório e `mainsail.cfg`.
- `android/linux/khfix.py`: o SELinux do Android bloqueia `flock` e alguns ioctl de terminal (baud personalizado) no pty. O `start.sh` instala isto nos venvs para ignorar esses erros.
- `android/linux/patch_prtouch.py`: corrige o fork jpcurti a cada início (não afeta outros Klippers). No `PRTOUCH_PROBE_ZOFFSET`, corrige o erro com o Klipper novo e a conta do z_offset com CR-Touch. No `hx711s.py`, corrige a leitura do sensor de pressão feita na thread errada. O botão **Atualizar** desfaz o patch antes do `git pull`.
- `android/vendor.py`: baixa `proot`, `loader`, `libtalloc` e `libandroid-shmem` do repositório do Termux para arm64 e armv7.

## Configuração de exemplo: Ender 3 V3 SE

`config android/` tem o conjunto testado no celular com o fork jpcurti:
- `printer.cfg`, `mainsail.cfg` e `macro.cfg`;
- `prtouch.cfg`: o sensor de pressão da mesa;
- `KAMP_Settings.cfg` e `KAMP/`: o mesh adaptativo e a linha de purga;
- `TEST_SPEED.cfg`.

Para usar, envie os arquivos pelo Mainsail e depois rode `FIRMWARE_RESTART`. O bloco `SAVE_CONFIG` no fim do `printer.cfg` é dessa impressora (z_offset, PID, mesh, input shaper); refaça as calibrações na sua.

Macros de calibração (em `macro.cfg`):

| Macro | O que faz |
|---|---|
| `CALIBRAR_PID` | PID do bico e da mesa, com um só `SAVE_CONFIG`. |
| `CALIBRAR_Z` | Mesa aquecida, limpeza do bico, z_offset pelo sensor de pressão e mesh 7×7. Não grava sozinho; mostra o z_offset antigo e o novo. |
| `CALIBRAR_SENSOR` | Testa a repetibilidade do sensor de pressão. Medido nesta impressora: cerca de 0,03 mm, contra 0,001 mm do CR-Touch. |
| `CALIBRAR_EXTRUSORA` | `rotation_distance` em 3 passos, com régua. |

O sensor de pressão é muito sensível a resto de filamento no bico: um resto mudou a medida em 0,4 mm. Limpe o bico antes do `CALIBRAR_Z`. O `START_PRINT AUTO_Z=1` (medir em toda impressão) existe, mas não é recomendado.
