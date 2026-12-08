# Painel do carro

Painel de instrumentos na multimídia Android. Um ESP32 lê os sinais do carro e manda tudo pelo cabo USB.

```
carro (12 V) ──optoacopladores──> ESP32 ──USB serial, JSON 20x/s──> multimídia (app Painel)
```

| Pasta | O que tem |
|---|---|
| `painel/index.html` | A interface: modelos, cores, editor de layout, modo demonstração |
| `android/` | App WebView: tela cheia, abre sozinho, lê a serial USB. `python build.py` gera `build/Painel.apk` |
| `esp32/` | Firmware PlatformIO. Envs `esp32c3`, `devkit` e as versões `_teste` com sinais simulados |

## Primeiro teste, sem o carro

1. Grave `esp32c3_teste` ou `devkit_teste` no ESP32: `pio run -e esp32c3_teste -t upload`.
2. Instale o `Painel.apk` na multimídia (pendrive ou ADB).
3. Ligue o ESP32 no USB da multimídia. O Android pergunta se abre o Painel. Marque "usar sempre".
4. No painel, toque na engrenagem, escolha **ESP32** em "Fonte dos sinais". Os ponteiros e as setas devem mexer sozinhos.

## Simulador pelo celular (ESP32 no modo WEB)

Grave o firmware `esp32c3_web` (ou `devkit_web`): `pio run -e esp32c3_web -t upload`.
O ESP32 não lê o carro. Ele cria a rede Wi-Fi **Painel-ESP32** (senha `painel123`),
com uma página em http://192.168.4.1 para escolher velocidade, rotação, combustível,
temperatura, bateria, setas, luzes e situações prontas (cidade, estrada, corte de giro...).
Tudo sai pelo USB igual ao carro, então o app na multimídia funciona como no uso real.
Para usar a rede de casa em vez disso, preencha `WIFI_REDE`/`WIFI_SENHA` em `config.h` e abra http://painel.local.

## Como o app abre sozinho

São três caminhos, porque cada multimídia chinesa se comporta de um jeito:

- **Pelo USB (o mais confiável):** o ESP32 é alimentado pelo pós-chave. Ao dar a partida, ele aparece no USB e o Android abre o Painel. Funciona também nas centrais que só "dormem" ao desligar o carro e nunca reiniciam de verdade.
- **Ao terminar de ligar:** o app escuta o fim da inicialização e abre 4 s depois. No Android 10 ou mais novo isso só funciona com a permissão "Sobrepor a outros apps". Peça pelo botão **Permitir** em Ajustes → "Abrir ao ligar o carro".
- **Pela configuração da central:** muitas têm, nas configurações de fábrica (senha comum: 8888, 1234 ou 3368), uma opção de "app ao iniciar". Se a sua tiver, escolha o Painel.

## Ligação no carro

Nunca ligue os 12 V direto no ESP32. Use um optoacoplador PC817 por sinal:

- **Setas, lanterna, faróis** (fio fica com +12 V quando aceso): +12 V → resistor 2,2 kΩ → LED do PC817 → GND.
- **Luzes de aviso** (óleo, freio, bateria, injeção, porta e cinto: o sensor aterra a lâmpada): +12 V pós-chave → resistor 2,2 kΩ → LED do PC817 → fio do sensor.
- **Lado do ESP32:** coletor do PC817 no GPIO, emissor no GND. O pull-up interno já está ligado no firmware.
- **Velocidade e rotação:** pulso pelo mesmo tipo de optoacoplador. Ajuste `PULSOS_POR_KM` e `PULSOS_POR_VOLTA` em `esp32/src/config.h`.
- **Boia e temperatura:** use um divisor de tensão até no máximo 3,1 V no ADC. Meça os valores reais e ajuste em `config.h`.
- **Bateria:** divisor de 47 kΩ + 10 kΩ.
- **Alimentação:** regulador buck de 12 V para 5 V no pós-chave, com fusível.

O **DevKit** atende todas as entradas. O **C3** tem poucas portas: estão ligadas setas, farol, alto, neblina, freio, óleo, porta, velocidade, rotação, boia, temperatura e bateria.

## Protocolo

Uma linha JSON por leitura, a 115200 baud:
`{"seta_e":0,"seta_d":1,"farol":1,"vel":62,"rpm":2100,"comb":48,"temp":90,"tensao":14.1,"odo":128452.3,"trip":214.6}`

O painel manda de volta `{"cmd":"zerar_trip"}` ou `{"cmd":"odo","valor":128452}` para acertar o odômetro.

## Atualização pela rede (OTA)

1. Mude o que quiser e suba o número em `android/versao.json`: `painel` para mudanças na página, `app` para mudanças no Java ou no manifesto.
2. Rode `python android/build.py`. A pasta `android/build/ota/` sai pronta, com `versao.json`, `painel.html` e `Painel.apk`.
3. Sirva essa pasta. Na rede de casa: `python -m http.server 8000 -d android/build/ota`.
4. Na multimídia: Ajustes → Atualização pela rede → `http://192.168.15.99:8000/` → **Procurar**.

O painel novo entra na hora. O app novo aparece no botão **Instalar app novo**. O Android pede um toque para confirmar e, na primeira vez, a permissão "instalar apps desconhecidos".

Com o endereço salvo, o app também procura sozinho 30 s depois de abrir. A página baixada assim passa a valer na abertura seguinte.
