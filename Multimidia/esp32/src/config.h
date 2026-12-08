#pragma once
// Pinos e calibração. -1 desliga a entrada (o painel mostra a luz apagada).
// Entradas digitais: saída de optoacoplador (PC817) com pull-up, ATIVA EM NÍVEL BAIXO.
// Nunca ligue os 12 V do carro direto no ESP32.

#ifndef MODO_TESTE
#define MODO_TESTE 0
#endif
// MODO_WEB: não lê o carro; cria a rede Wi-Fi abaixo com uma página (http://192.168.4.1) onde você
// escolhe velocidade, luzes etc. e o ESP32 manda pelo USB como se fosse o carro.
#ifndef MODO_WEB
#define MODO_WEB 0
#endif
#define WEB_REDE   "Painel-ESP32"
#define WEB_SENHA  "painel123"      // mínimo 8 letras
// Opcional: também entra na rede de casa (deixe "" para não usar). A página fica em http://painel.local
#define WIFI_REDE  ""
#define WIFI_SENHA ""

#if defined(PLACA_C3)
// ESP32-C3 (SuperMini e afins): GPIO 0-10, 20, 21. 18/19 são o USB.
// GPIO 8 e 9 definem o modo de boot: use só para luzes que não estejam acesas ao ligar.
#define PINO_SETA_E   5
#define PINO_SETA_D   6
#define PINO_LANTERNA -1
#define PINO_FAROL    7
#define PINO_ALTO     9
#define PINO_NEBLINA  8
#define PINO_FREIO    10
#define PINO_OLEO     20
#define PINO_BATERIA  -1
#define PINO_MOTOR    -1
#define PINO_ABS      -1
#define PINO_CINTO    -1
#define PINO_PORTA    21
#define PINO_VEL      3     // pulso do sensor de velocidade (VSS)
#define PINO_RPM      4     // pulso de rotação (sinal de conta-giros)
#define PINO_COMB     0     // ADC: boia do tanque
#define PINO_TEMP     1     // ADC: sensor de temperatura do painel
#define PINO_TENSAO   2     // ADC: divisor dos 12 V
#else
// ESP32 DevKit (WROOM-32). Evita 0, 2, 5, 12, 15 (boot) e 6-11 (flash). ADC só do ADC1 (32-39).
#define PINO_SETA_E   13
#define PINO_SETA_D   14
#define PINO_LANTERNA 16
#define PINO_FAROL    17
#define PINO_ALTO     18
#define PINO_NEBLINA  19
#define PINO_FREIO    21
#define PINO_OLEO     22
#define PINO_BATERIA  23
#define PINO_MOTOR    25
#define PINO_ABS      32
#define PINO_CINTO    33
#define PINO_PORTA    4
#define PINO_VEL      27
#define PINO_RPM      26
#define PINO_COMB     34
#define PINO_TEMP     35
#define PINO_TENSAO   36
#endif

// Velocidade: pulsos do VSS por km rodado (varia por carro; muitos usam 4000 a 8000).
#define PULSOS_POR_KM     6000.0f
// Rotação: pulsos por volta do motor (4 cilindros com sinal de bobina = 2).
#define PULSOS_POR_VOLTA  2.0f

// Boia: tensão no ADC (mV) com tanque vazio e cheio. Meça no seu carro e ajuste.
#define COMB_VAZIO_MV     2600
#define COMB_CHEIO_MV     400
// Temperatura: dois pontos medidos (mV no ADC -> °C). Sensor NTC: a tensão cai ao esquentar.
#define TEMP_FRIO_MV      2400
#define TEMP_FRIO_C       30
#define TEMP_QUENTE_MV    900
#define TEMP_QUENTE_C     95
// Bateria: divisor 47k (do 12 V) + 10k (para o GND) => fator 5,7.
#define TENSAO_FATOR      5.7f

#define INTERVALO_ENVIO_MS 50   // 20 leituras por segundo
