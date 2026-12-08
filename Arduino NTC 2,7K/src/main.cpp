// Teste de dois NTC 2,7 kΩ no Arduino (Uno/Nano).
//
// Ligação (para cada NTC). A0 desta placa está com defeito, por isso o NTC A usa A2:
//
//   D2 ──[ NTC A ]──┬── A2        D3 ──[ NTC B ]──┬── A1
//                   │                             │
//                [5,1 kΩ]                      [5,1 kΩ]
//                   │                             │
//                  GND                           GND
//
// O divisor é alimentado por D2/D3 só durante a leitura (alguns ms), para o
// NTC não esquentar com a própria corrente. Um capacitor de 100 nF de A2/A1
// para GND é opcional e ajuda a tirar ruído.
//
// Comandos pelo monitor serial (115200, fim de linha "Newline"):
//   b 3950     muda o Beta (B25/85) dos dois sensores
//   t 24.5     informa a temperatura real agora: ajusta R25 de cada NTC
//   r          volta à calibração de fábrica (R25 = 2700, Beta = 3950)
//   ?          mostra a configuração

#include <Arduino.h>
#include <EEPROM.h>
#include <math.h>

const float R_FIXO = 5100.0;    // resistor de baixo do divisor, 5k1 (meça com multímetro e ponha o valor real aqui)
const float R25_PADRAO = 2700.0;
const float BETA_PADRAO = 3950.0;
const float T25 = 298.15;       // 25 °C em kelvin

struct Sensor {
  const char *nome;
  uint8_t pinoAlim;
  uint8_t pinoAdc;
};
const Sensor SENSORES[2] = {{"A", 2, A2}, {"B", 3, A1}};

struct Config {
  uint16_t marca;
  float beta;
  float r25[2];
};
const uint16_t MARCA = 0x4E54;  // "NT"
Config cfg;

void configPadrao() {
  cfg.marca = MARCA;
  cfg.beta = BETA_PADRAO;
  cfg.r25[0] = cfg.r25[1] = R25_PADRAO;
}

// Média de 64 leituras com o divisor ligado. Devolve 0..1023 (fração em float).
float lerAdc(const Sensor &s) {
  digitalWrite(s.pinoAlim, HIGH);
  delayMicroseconds(500);
  analogRead(s.pinoAdc);        // descarta a primeira (troca de canal do mux)
  uint32_t soma = 0;
  for (uint8_t i = 0; i < 64; i++) soma += analogRead(s.pinoAdc);
  digitalWrite(s.pinoAlim, LOW);
  return soma / 64.0;
}

// Resistência do NTC em ohms; NAN se aberto ou em curto.
float resistencia(float adc) {
  if (adc < 2.0) return NAN;          // NTC aberto (ou sem fio)
  if (adc > 1021.0) return NAN;       // NTC em curto
  return R_FIXO * (1023.0 / adc - 1.0);
}

float temperatura(float r, float r25) {
  if (isnan(r)) return NAN;
  float invT = 1.0 / T25 + log(r / r25) / cfg.beta;
  return 1.0 / invT - 273.15;
}

void mostrarConfig() {
  Serial.print(F("# Beta=")); Serial.print(cfg.beta, 0);
  Serial.print(F("  R25 A=")); Serial.print(cfg.r25[0], 0);
  Serial.print(F("  R25 B=")); Serial.print(cfg.r25[1], 0);
  Serial.print(F("  R_fixo=")); Serial.println(R_FIXO, 0);
}

void comandos() {
  if (!Serial.available()) return;
  String linha = Serial.readStringUntil('\n');
  linha.trim();
  if (linha.length() == 0) return;
  char c = linha[0];
  float v = linha.substring(1).toFloat();

  if (c == 'b' && v > 1000 && v < 6000) {
    cfg.beta = v;
  } else if (c == 't') {
    // Com a temperatura real conhecida, acha o R25 que faz a conta bater.
    for (uint8_t i = 0; i < 2; i++) {
      float r = resistencia(lerAdc(SENSORES[i]));
      if (isnan(r)) { Serial.print(F("# sensor ")); Serial.print(SENSORES[i].nome); Serial.println(F(" sem leitura")); continue; }
      cfg.r25[i] = r / exp(cfg.beta * (1.0 / (v + 273.15) - 1.0 / T25));
    }
  } else if (c == 'r') {
    configPadrao();
  } else if (c != '?') {
    Serial.println(F("# comandos: b <beta> | t <temp real> | r | ?"));
    return;
  }
  EEPROM.put(0, cfg);
  mostrarConfig();
}

void setup() {
  Serial.begin(115200);
  for (auto &s : SENSORES) { pinMode(s.pinoAlim, OUTPUT); digitalWrite(s.pinoAlim, LOW); }
  EEPROM.get(0, cfg);
  if (cfg.marca != MARCA || isnan(cfg.beta)) configPadrao();
  Serial.println(F("# Teste NTC 2,7k - colunas: ADC, ohms, graus C"));
  mostrarConfig();
}

void loop() {
  comandos();

  static uint32_t ultimo = 0;
  if (millis() - ultimo < 1000) return;
  ultimo = millis();

  for (uint8_t i = 0; i < 2; i++) {
    float adc = lerAdc(SENSORES[i]);
    float r = resistencia(adc);
    float t = temperatura(r, cfg.r25[i]);
    Serial.print(SENSORES[i].nome); Serial.print(F(": "));
    Serial.print(adc, 1); Serial.print(F("  "));
    if (isnan(r)) {
      Serial.print(adc < 2 ? F("ABERTO") : F("CURTO"));
    } else {
      Serial.print(r, 0); Serial.print(F(" ohm  "));
      Serial.print(t, 2); Serial.print(F(" C"));
    }
    Serial.print(i == 0 ? F("   |   ") : F("\n"));
  }
}
