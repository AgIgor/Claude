// Mapa de pinos e tempos do MODULO DE PORTA (ESP32-C3 Super Mini).
// O mesmo firmware serve para todas as portas: a posicao e definida na configuracao.
// Toda saida aciona um rele via transistor: HIGH = bobina energizada, com pull-down de
// 10k na entrada do transistor para o rele ficar solto durante o boot.
#pragma once
#include <WiFi.h>
#include <stdint.h>

constexpr int8_t PIN_PAIR = 9;  // botao BOOT da placa
constexpr int8_t PIN_LED  = 8;  // LED azul da placa
constexpr bool   LED_ACTIVE_LOW = true;

// Relatos de ESP-NOW instavel na potencia maxima desta placa. Se faltar alcance dentro
// da porta, suba um degrau por vez e observe as retentativas no terminal da central.
constexpr wifi_power_t RADIO_TX_POWER = WIFI_POWER_8_5dBm;

// Nao ligue reles em GPIO 2/8/9 (strapping). GPIO 21 transmite o log da ROM no boot:
// serve so para a seta, onde um pulso rapido ao ligar nao causa dano.
// --- Motores: {A, B}. A=HIGH -> sentido "+", B=HIGH -> sentido "-" ---
constexpr int8_t PIN_WINDOW[2] = {5, 6};   // + sobe   / - desce
constexpr int8_t PIN_LOCK[2]   = {7, 10};  // + trava  / - destrava

// Somente dianteiras (nas traseiras, estas saidas podem ficar sem ligacao):
constexpr int8_t PIN_MIR_COMMON = 3;
constexpr int8_t PIN_MIR_V      = 4;
constexpr int8_t PIN_MIR_H      = 20;
constexpr int8_t PIN_FOLD[2]    = {0, 1};  // + rebate / - abre
constexpr int8_t PIN_LAMP       = 21;      // seta, ativo em HIGH

// --- Sensores de corrente opcionais (-1 = desativado) ---
// Ex.: ACS712 com divisor. Ajuste o limiar (0..4095) na bancada.
constexpr int8_t PIN_WINDOW_SENSE = -1;     // sugestao: GPIO 2 (ADC1, ate cerca de 2,5 V)
constexpr int    WINDOW_STALL_ADC = 2500;
constexpr int8_t PIN_FOLD_SENSE   = -1;
constexpr int    FOLD_STALL_ADC   = 2500;

// --- Tempos ---
constexpr uint32_t WINDOW_MAX_MS  = 8000;   // tempo maximo continuo do motor do vidro
constexpr uint32_t MIRROR_MAX_MS  = 10000;
constexpr uint32_t LOCK_PULSE_MS  = 300;    // pulso do atuador de trava
constexpr uint32_t FOLD_MS        = 3000;   // tempo de rebatimento (ou ate travar por corrente)
constexpr uint32_t PAIR_WINDOW_MS = 60000;
constexpr uint32_t PAIR_HOLD_MS   = 3000;   // segurar PAIR 3 s  -> pareamento
constexpr uint32_t RESET_HOLD_MS  = 10000;  // segurar PAIR 10 s -> esquece a central
constexpr uint32_t LINK_LOST_MS   = 3500;   // sem mensagens da central -> LED pisca lento
constexpr uint32_t IDENTIFY_MS    = 3000;   // LED rapido apos o teste da configuracao
