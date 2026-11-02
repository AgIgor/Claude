// Mapa de pinos e opcoes da CENTRAL (ESP32 DevKit / WROOM-32).
// Todas as entradas sao ativas em nivel BAIXO: o botao liga o pino ao GND.
#pragma once
#include <stdint.h>

// --- Portas instaladas neste carro, na ordem DE, DD, TE, TD ---
// Exemplos:  4 portas         -> {true,  true,  true, true}
//            so traseiras     -> {false, false, true, true}
// Os botoes de portas nao instaladas nao sao lidos (os pinos ficam livres) e essas
// posicoes nao aparecem na configuracao. Sem nenhuma dianteira, os botoes de
// seta, pisca-alerta, espelho e rebatimento tambem sao desativados.
constexpr bool DOOR_INSTALLED[4] = {true, true, true, true};
constexpr bool FRONT_INSTALLED = DOOR_INSTALLED[0] || DOOR_INSTALLED[1];

// --- Pareamento / status ---
constexpr int8_t PIN_PAIR = 0;   // botao BOOT da placa
constexpr int8_t PIN_LED  = 2;   // LED azul da placa

// --- Vidros: {subir, descer} por porta, na ordem DE, DD, TE, TD ---
constexpr int8_t PIN_WIN[4][2] = {
    {13, 14},  // dianteira esquerda
    {16, 17},  // dianteira direita
    {18, 19},  // traseira esquerda
    {21, 22},  // traseira direita
};

// --- Travas ---
constexpr int8_t PIN_LOCK   = 23;
constexpr int8_t PIN_UNLOCK = 25;

// --- Setas ---
// TURN_L / TURN_R: chave de alavanca (nivel: enquanto fechada, pisca).
// HAZARD: botao de pulso, alterna o pisca-alerta.
constexpr int8_t PIN_TURN_L = 26;
constexpr int8_t PIN_TURN_R = 27;
constexpr int8_t PIN_HAZARD = 32;
constexpr int8_t PIN_TURN_INDICATOR = 5;  // saida: LED/buzzer do "painel" acompanha o pisca

// --- Espelhos ---
// Seletor: aberto = espelho esquerdo, fechado ao GND = espelho direito.
constexpr int8_t PIN_MIR_SEL = 33;
// GPIO 34..39 sao somente entrada SEM pull-up interno -> resistor 10k para 3V3!
constexpr int8_t PIN_MIR_UP    = 34;
constexpr int8_t PIN_MIR_DOWN  = 35;
constexpr int8_t PIN_MIR_LEFT  = 36;  // VP
constexpr int8_t PIN_MIR_RIGHT = 39;  // VN
constexpr int8_t PIN_FOLD      = 4;   // pulso: alterna rebatido/aberto

// --- Alimentacao das portas / economia de energia ---
// Saida: HIGH fecha o rele do 12 V das portas (via MOSFET). GPIO 12 precisa estar em
// nivel baixo no boot: mantenha um pull-down de 10k no gate, que tambem abre o rele em reset.
constexpr int8_t PIN_DOOR_POWER = 12;
// Ignicao ligada = pino em GND (optoacoplador ou transistor). -1 = sem sinal de ignicao.
constexpr int8_t PIN_IGNITION   = 15;

constexpr uint32_t DOOR_OFF_IDLE_MS     = 5 * 60000UL;  // inatividade ate cortar as portas
constexpr uint32_t DOOR_BOOT_TIMEOUT_MS = 2000;  // espera maxima pela porta apos religar
constexpr uint32_t DOOR_BOOT_PING_MS    = 50;    // intervalo do ping durante essa espera
constexpr uint32_t RADIO_WAKE_DELAY_MS  = 50;    // ler o botao que acordou antes de ligar o radio

// --- Comportamento ---
constexpr bool     AUTO_FOLD_ON_LOCK = true;   // rebate espelhos ao travar, abre ao destravar
constexpr uint32_t BLINK_HALF_MS     = 350;    // ~85 piscadas/min
constexpr uint32_t PAIR_WINDOW_MS    = 10 * 60000UL;  // configuracao fecha apos 10 min sem alteracoes
constexpr uint32_t CANDIDATE_TTL_MS  = 5000;   // modulo sumiu da lista se parar de responder
constexpr uint32_t PAIR_HOLD_MS      = 3000;   // segurar PAIR 3 s  -> configuracao
constexpr uint32_t RESET_HOLD_MS     = 10000;  // segurar PAIR 10 s -> apaga todos os pareamentos
constexpr uint32_t PING_INTERVAL_MS  = 1000;
constexpr uint32_t OFFLINE_AFTER_MS  = 3500;
constexpr uint32_t RETRY_TIMEOUT_MS  = 80;
constexpr uint8_t  MAX_TRIES         = 4;
