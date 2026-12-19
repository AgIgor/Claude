# Refrigerador IOT

Substitui a placa eletrônica **F** do refrigerador frost free (diagrama W10345908, foto em
`esquema eletrico/`) por um **ESP32-C3 Super Mini** com relés e interface web.

## Pinos do ESP32-C3 Super Mini

| GPIO | Função | Ligação |
|---|---|---|
| 0 | NTC evaporador (H) | fios vermelhos do antigo CN3-3/6 |
| 1 | NTC freezer (I) | fios marrons do antigo CN3-2/5 |
| 3 | NTC refrigerador (J) | fios brancos do antigo CN3-1/4 |
| 5 | Relé compressor | |
| 6 | Relé resistência de degelo | |
| 7 | Relé ventilador | |
| 10 | Relé do pulso do damper | |
| 20 | Detector de porta (optoacoplador) | LOW = porta aberta |
| 8 | LED da placa | pisca a cada 2 s; rápido com alarme |

Os GPIO 2, 8 e 9 definem o modo de boot e ficam livres. O 8 só acende o LED.

### Sensores NTC
Cada sensor tem dois fios. Um vai ao **3,3 V**, o outro ao GPIO. Desse mesmo GPIO saem um resistor
de **5k1** para o GND e um capacitor de 100 nF para o GND. A placa calcula a temperatura com
R25 = 2700 Ω e Beta 3950, valores que podem ser mudados em Ajustes. Para calibrar, ponha o sensor
em água com gelo e corrija o "Ajuste" de cada um até marcar 0 °C.

### Cargas (127 V)
Fios conforme o diagrama: **marrom (6) = fase** e **azul (10) = neutro**. Cada relé liga a **fase** à carga.

| Carga | Fio que ia na placa original | No relé |
|---|---|---|
| Compressor (via relé de partida/PTC e protetor B) | branco, CN1-4 | NA do relé de GPIO5 |
| Resistência de degelo O (via termofusível N) | branco, CN2-10 | NA do relé de GPIO6 |
| Ventilador M | laranja, CN2-8 | NA do relé de GPIO7 |
| Damper L | azul, CN2-5 (pulso) | NA do relé de GPIO10 |

- Os azuis CN1-2 e CN1-3 são o neutro do cordão e o do compressor: emende os dois.
- Damper: o vermelho (CN2-1) sai do came e o preto (CN2-9) é o retorno. **Confirme com
  multímetro** antes de ligar. Cada pulso leva o motor à posição seguinte (aberto ↔ fechado), e o
  firmware conta os pulsos. O tempo do pulso fica em Ajustes, e na aba Teste dá para corrigir a
  posição registrada.
- O COM de todos os relés vai à fase (marrom), com fusível.
- **Relé do compressor**: no mínimo 10 A/250 VCA. A corrente de partida do compressor é alta.
  Prefira relé de 16 A ou contator.
- Não use SSR comum no compressor.

### Porta e lâmpada
A lâmpada **P** e o interruptor duplo **K** continuam ligados de fábrica. Um detector AC com
optoacoplador fica **em paralelo com a lâmpada** e vai ao GPIO20 (porta aberta = lâmpada com
tensão = LOW). Pode ser um módulo pronto de "detector de 220 V" ou um PC817 com 2× 47 kΩ 1/2 W em
série e um 1N4148 invertido sobre o LED. O firmware trata os pulsos de 60 Hz.

### Alimentação
Use uma fonte isolada 127 V → 5 V (tipo HLK-PM01) ligada ao pino 5V do Super Mini. Os relés
podem ser um módulo de 5 V com optoacoplador ou um ULN2003. Se o relé ligar com nível baixo,
desmarque "Relé liga em nível alto" em Ajustes.

## Lógica de controle

- **Freezer**: o compressor liga em `set + dif/2` e desliga em `set − dif/2`. Ele respeita o tempo
  mínimo desligado (5 min), o mínimo ligado (2 min) e a espera ao energizar (3 min).
- **Refrigerador**: o damper abre quando o refrigerador pede frio, e o compressor liga se o freezer
  **ou** o refrigerador pedir.
- **Ventilador**: gira com o compressor. Para com a porta aberta. Depois do degelo, só volta
  quando o evaporador estiver abaixo de −5 °C (ou após 5 min).
- **Degelo**: começa a cada 8 h de compressor ligado, ou pelo botão. A resistência aquece até o
  evaporador chegar a 12 °C e continua por mais 3 min, com limite de 45 min. Depois vêm 6 min
  de gotejamento com tudo desligado.
- **Falhas de sensor**:
  - sem sensor do freezer: compressor em ciclo de 20/20 min;
  - sem sensor do refrigerador: damper aberto;
  - sem sensor do evaporador: degelo termina pelo tempo máximo.
- **Proteções**: o compressor e a resistência nunca ligam juntos. No modo teste, o controle volta
  ao normal sozinho depois de 10 min.

## Rede

Sem Wi-Fi configurado, ou se a rede cair por mais de 1 min, a placa abre o AP
**Refrigerador-Setup** (senha `geladeira`) em http://192.168.4.1. Configure a rede na aba
Sistema. Depois disso, o acesso é por http://refrigerador.local ou pelo IP.

Rotas: `/estado`, `/hist` (24 h, 1 ponto/min), `/cfg` (GET/POST), `/cmd`, `/wifi`, `/update` (OTA).

## Compilar e gravar

```
set PLATFORMIO_CORE_DIR=D:\Dev\.platformio
python -m platformio run -t upload          (USB)
python -m platformio run -e ota -t upload   (rede; ajuste upload_port)
```
