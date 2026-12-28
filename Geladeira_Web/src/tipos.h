// Tipos do firmware. Ficam num .h para que os protótipos que a IDE Arduino
// gera automaticamente já encontrem estas definições.
#pragma once
#include <Arduino.h>
#include <math.h>
#include <time.h>

// Parâmetro configurável pela web (salvo em Preferences)
struct Param {
  const char* key;    // chave no Preferences (≤ 15 caracteres)
  const char* label;
  const char* unid;
  float padrao, minimo, maximo, passo;
  float v;
};

// Evento do log
struct Evento { uint32_t up; time_t ep; char msg[96]; };

// Ponto do histórico: °C×10 (INT16_MIN = sem leitura) e bits de saídas
struct Ponto { int16_t fz, rf, ev; uint8_t f; };

// Sensor NTC
struct Sensor {
  const char* nome;
  uint8_t pino;
  int offIdx;          // índice da correção em P[]
  int rsIdx, r25Idx, betaIdx;  // índices do divisor e do NTC em P[]
  float t;             // temperatura filtrada
  float mv;            // última leitura em mV
  bool ok;             // válido (depois de 5 leituras boas)
  bool validou;        // já foi válido alguma vez (evita log de falha no boot)
  uint8_t ruins, bons;
  const char* falha;
  Sensor(const char* n, uint8_t p, int off, int rs, int r25, int beta)
    : nome(n), pino(p), offIdx(off), rsIdx(rs), r25Idx(r25), betaIdx(beta), t(NAN), mv(0),
      ok(false), validou(false), ruins(0), bons(0), falha("iniciando") {}
};

// Entrada digital com debounce
struct Entrada {
  uint8_t pino;
  bool estavel, ultimo;  // true = contato fechado (LOW)
  uint32_t mudou;
  uint32_t ultLow;       // millis da última leitura em LOW (segura pulsos de 60 Hz)
  bool viuLow;
  explicit Entrada(uint8_t p) : pino(p), estavel(false), ultimo(false), mudou(0), ultLow(0), viuLow(false) {}
};

enum Estado { RESFRIANDO, DEGELO, GOTEJAMENTO, AGUARDA_FAN };
