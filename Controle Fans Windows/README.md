# Controle de Fans USB

Controle de fans PWM (4 pinos) com microcontrolador na USB e app para Windows.

- **Placa** (Arduino Nano/Uno ou ESP32): gera o PWM de 25 kHz, lê o RPM pelo tacômetro e a temperatura interna do gabinete com sensores DS18B20.
- **App Windows**: lê a temperatura e o uso de CPU/GPU (LibreHardwareMonitor) e a temperatura do gabinete. Calcula a curva de cada fan e envia o PWM pela USB.
- **Segurança**: se o app fechar, travar ou o cabo soltar, em 5 s a placa assume sozinha com uma curva interna baseada no gabinete (40% até 30 °C, 100% a partir de 45 °C; 100% se não houver sensor).

```
firmware/   PlatformIO (envs: nano, uno, esp32)
app/        C# WinForms .NET 9
```

## Hardware

| Item | Qtde |
|---|---|
| Arduino Nano (ou Uno) **ou** ESP32 DevKit | 1 |
| Fans PWM 4 pinos | até 3 (Nano) / 4 (ESP32) |
| DS18B20 (de preferência a versão com cabo e ponta inox) | 1 a 4 |
| Resistor 4k7 (pull-up do DS18B20) | 1 |
| Resistor 10k (pull-up do tacômetro) | 1 por fan |
| Conectores de fan 4 pinos, alimentação 12 V da fonte (SATA/Molex) | — |

A placa é alimentada pela própria USB. Dá para usar um cabo interno ligado num header USB 2.0 da placa-mãe.

### Conector da fan (4 pinos)

```
 pino 1  GND (preto)
 pino 2  +12 V (amarelo/vermelho)  <- direto da fonte, nunca do Arduino
 pino 3  Tacômetro (verde)         -> entrada da placa + pull-up 10k
 pino 4  PWM (azul)                <- saída da placa
```

**O GND da fonte de 12 V tem que estar ligado ao GND da placa.**

### Arduino Nano / Uno

| Fan | PWM | Tacômetro |
|---|---|---|
| 1 | D9 | D4 |
| 2 | D10 | D5 |
| 3 | D3 | D6 |

- DS18B20: VDD → 5V, GND → GND, DQ → **D2** com 4k7 entre DQ e 5V. Vários sensores podem dividir o mesmo fio.
- Pull-up do tacômetro: 10k entre o pino do tacômetro e **5V**.
- O PWM sai direto do pino (5 V), o que funciona com praticamente todas as fans.
- A fan 3 (D3, Timer2) tem resolução de 2,5% por passo; as fans 1 e 2 têm 0,3%.

### ESP32 DevKit

| Fan | PWM | Tacômetro |
|---|---|---|
| 1 | GPIO25 | GPIO34 |
| 2 | GPIO26 | GPIO35 |
| 3 | GPIO27 | GPIO32 |
| 4 | GPIO14 | GPIO33 |

- DS18B20: DQ → **GPIO4** com 4k7 para **3,3V**.
- Pull-up do tacômetro: 10k para **3,3V**, nunca 5 V ou 12 V. GPIO34 e GPIO35 não têm pull-up interno, então o resistor externo é obrigatório.
- PWM de 3,3 V: a maioria das fans aceita. Se alguma não responder, use um transistor NPN/MOSFET em dreno aberto no fio PWM e mude `PWM_INVERT` para `1` em `firmware/src/config.h`.

## Firmware

```
cd firmware
pio run -e nano -t upload      # ou -e uno / -e esp32
```

Se o upload do Nano falhar com "not in sync", troque `board = nanoatmega328` por `nanoatmega328new` (bootloader novo).

Pinagem, limites da curva de segurança e intervalo de status ficam em `firmware/src/config.h`.

### Protocolo serial (115200 8N1, texto, linhas com `\n`)

| PC → placa | Descrição |
|---|---|
| `HELLO` | responde `HELLO FANCTRL <versão> <placa> <n_fans> <n_sensores>` |
| `P <d0> <d1> ...` | duty de cada fan em % (0–100); também serve de heartbeat |
| `F` | devolve o controle para a curva interna |
| `SCAN` | reprocura os DS18B20 → `SENS <n> <endereços>` |

A placa envia a cada 1 s: `S H;T=25.31,24.00;R=1200,980,0;P=40,40,40`
(`H` = controle do PC, `F` = modo de segurança, `nan` = sensor com falha).

Dá para testar pelo `pio device monitor`: digite `P 30 60 100`.

## App Windows

Requer o **.NET 9 Desktop Runtime** (já instalado neste PC).

Para compilar, é preciso o .NET 9 SDK (`winget install Microsoft.DotNet.SDK.9`):

```
cd app
dotnet publish -c Release -o ..\dist -p:PublishSingleFile=true --self-contained false
```

O executável fica em `dist\FanControlUSB.exe`.

### Temperatura da CPU

O Windows só deixa ler a temperatura da CPU com **privilégio de administrador** e o driver **PawnIO**. O PawnIO já está instalado neste PC; em outros, instale com `winget install namazso.PawnIO`. A temperatura da GPU (NVIDIA/AMD) e o uso de CPU/GPU funcionam sem admin.

- Sem admin, o app mostra o botão **Reiniciar como administrador**.
- **Iniciar com o Windows** cria uma tarefa agendada com privilégio máximo. Assim o app sobe como admin no logon sem pedir UAC. Ative essa opção com o app já rodando como administrador.

### Funcionamento

- A porta COM é encontrada sozinha: o app manda `HELLO` em cada porta e guarda a que respondeu. Se o cabo cair, ele reconecta.
- Cada fan tem:
  - **Modo**: curva ou fixo.
  - **Fonte de temperatura**: CPU, GPU, maior entre CPU/GPU, gabinete (um sensor ou o maior), maior de todos, ou qualquer sensor que o LibreHardwareMonitor encontrar (SSD, hotspot da GPU, chipset…).
  - **Curva**: arraste os pontos; duplo clique adiciona e botão direito remove. Os presets são Silencioso, Equilibrado e Desempenho.
  - **PWM mínimo** e **Parar abaixo do mínimo**, para fans que param em 0%.
  - **Histerese**: a temperatura precisa cair X °C para a fan desacelerar, o que evita oscilação.
  - **Rampa de subida e de descida** em %/s.
- **Proteção**: se CPU/GPU ou o gabinete passarem do limite configurado, todas as fans vão a 100%. Fonte de temperatura indisponível também leva a fan a 100%.
- O gráfico mostra os últimos 5 minutos de temperaturas, uso e PWM.
- Ao fechar, o app vai para a bandeja. "Sair" pelo ícone da bandeja devolve a placa ao modo de segurança.
- A configuração fica em `%APPDATA%\FanControlUSB\config.json`.
