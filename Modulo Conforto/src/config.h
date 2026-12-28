// Pinos e opções de montagem (ESP32 DevKit WROOM-32).
#pragma once
#include <Arduino.h>
#include "logica.h"

// true  = nível alto aciona o relé (ULN2003A ou transistor NPN), recomendado
// false = módulo de relé pronto acionado em nível baixo (só para bancada)
constexpr bool RELE_ATIVO_ALTO = true;

constexpr char WIFI_REDE[] = "Modulo-Conforto";
constexpr char WIFI_SENHA[] = "conforto12";  // mínimo de 8 caracteres; troque antes de usar no carro

constexpr uint32_t ESPERA_DORMIR = 120000;  // ms com Wi-Fi ativo após ligar o módulo ou desligar a ignição

struct Entrada { uint8_t pino; bool Entradas::*campo; const char* nome; };
struct Rele    { uint8_t pino; bool Saidas::*campo;   const char* nome; };

// Todas com pull-up interno e ativas em nível baixo (PC817 conduzindo = GND).
// Não use 34 a 39 aqui: não têm pull-up interno. O 15 em nível baixo na partida só silencia o log de boot.
// As velocidades baixa e alta do limpador seguem direto pela alavanca (ver FIESTA.md).
constexpr Entrada ENTRADAS[] = {
    {13, &Entradas::ignicao,   "Ignição"},
    {14, &Entradas::limpInt,   "Limpador intermitente"},
    {4,  &Entradas::esguicho,  "Esguicho"},
    {32, &Entradas::setaEsq,   "Seta esquerda"},
    {33, &Entradas::setaDir,   "Seta direita"},
    {25, &Entradas::lanterna,  "Lanterna"},
    {26, &Entradas::baixo,     "Farol baixo"},
    {27, &Entradas::alto,      "Farol alto / lampejo"},
    {15, &Entradas::milha,     "Milha"},
    {5,  &Entradas::limpTras,  "Limpador traseiro"},
};

constexpr Rele RELES[] = {
    {16, &Saidas::lanterna,   "K1 Lanterna"},
    {17, &Saidas::baixo,      "K2 Farol baixo"},
    {18, &Saidas::alto,       "K3 Farol alto"},
    {19, &Saidas::milha,      "K4 Milha"},
    {21, &Saidas::setaEsq,    "K5 Seta esquerda"},
    {22, &Saidas::setaDir,    "K6 Seta direita"},
    {23, &Saidas::limpador,   "K7 Limpador"},
    {2,  &Saidas::limpTras,   "K8 Limpador traseiro"},  // o LED da placa acende junto
};
