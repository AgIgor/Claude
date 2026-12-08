# Xbox Fan — ventoinha + fita WS2811 no ESP-01

Controle da ventoinha do Xbox Series S por PWM, temperatura por NTC 10k no pino TOUT do ESP8266EX,
fita endereçável WS2811 com efeitos e página web com tema, personalização e atualização OTA.

## Estrutura

| Arquivo | O quê |
|---|---|
| `web/index.html` | A página inteira (HTML/CSS/JS, sem internet). Aberta direto do disco, roda em **modo demonstração**. |
| `src/main.cpp` | Firmware: sensor, curva, PWM, tacômetro, efeitos da fita, Wi-Fi/AP, API, OTA. |
| `tools/embed_web.py` | Compacta a página (gzip, ~25 KB) e gera `src/web_index.h` a cada compilação. |

## Gravar

```
pio run -e esp01 -t upload          # primeira vez, pela serial (GPIO0 no GND ao ligar)
pio run -e esp01_ota -t upload      # depois, pela rede (xboxfan.local)
```

Ou na página **Sistema → Atualização**, arrastando `.pio/build/esp01/firmware.bin`.
A página fica embutida no firmware, então atualizar o firmware também atualiza a interface.

Na primeira vez o ESP cria a rede **XboxFan-XXXX** (senha `ventoinha`). Conecte e abra http://192.168.4.1
(costuma abrir sozinho). Em **Sistema → Wi-Fi**, escolha sua rede. Depois acesse http://xboxfan.local.

## Ligações

```
ESP-01        destino
GPIO0  ──────  gate do MOSFET 2N7002/AO3400 (source no GND, dreno no fio PWM da ventoinha)
GPIO2  ──────  74HCT125 (ou 74AHCT1G125) → 330 Ω → DIN da WS2811
GPIO3 (RX) ──  tacômetro da ventoinha + pull-up 10k para 3,3 V
TOUT (pino 6 do chip) ── nó do divisor:  3,3 V ── 47k ── TOUT ── NTC 10k ── GND   (+100 nF no TOUT)
GND    ──────  comum: Xbox, ventoinha, fita
```

- **TOUT não sai no conector do ESP-01**: precisa soldar um fio fino direto no pino 6 do ESP8266EX.
  O TOUT mede de 0 a **1,0 V**; com 47k em cima, o NTC no GND mantém o pino abaixo de 1 V a partir de ~10 °C.
  Abaixo disso a leitura satura e o firmware trata como falha do sensor (ventoinha no valor de "falha").
- **PWM invertido**: com MOSFET em dreno aberto, nível alto no GPIO0 puxa o PWM para baixo. Deixe
  "Sinal invertido" ligado. Bônus: se o ESP travar com o pino em nível baixo, a ventoinha vai a 100%.
- **GPIO0 e GPIO2 precisam estar em nível alto no boot.** Por isso o MOSFET (gate isolado) e não um transistor
  bipolar no GPIO0. Durante o boot (~0,1 s) a ventoinha pode desacelerar; não é um problema.
- **Tacômetro no RX**: o log serial continua saindo no TX (115200).
- Confira o conector da ventoinha do Series S com o multímetro antes de cortar fios (12 V, GND, tacômetro, PWM).
  O PWM original da placa deixa de ser usado: quem manda é o ESP.
- **Alimentação**: ESP-01 com regulador 3,3 V próprio (AMS1117 não serve direto de 12 V por muito tempo;
  prefira um buck 12 V→3,3 V). A fita WS2811 de 12 V tem 1 CI a cada 3 LEDs: em "Quantidade de pixels", conte os CIs.

## Segurança do controle

- Subir a velocidade é imediato; baixar é gradual (padrão 5 %/s) com histerese de 2 °C.
- Acima da temperatura de alarme (padrão 75 °C): 100 % e a fita pisca em vermelho.
- Sensor aberto ou em curto: PWM de falha (padrão 100 %).
- Durante a atualização OTA: 100 %.
- O ESP liga com a ventoinha em 100 % e desce até o valor da curva.

## API (para integrar com outras coisas)

`GET /api/state`, `GET /api/history`, `GET /api/config`, `POST /api/config` (JSON parcial), `POST /api/led`,
`GET /api/scan`, `POST /api/wifi`, `POST /api/reboot`, `POST /api/factory`, `POST /update` (multipart).
Com senha de administrador definida, os POST pedem autenticação básica (usuário `admin`).
