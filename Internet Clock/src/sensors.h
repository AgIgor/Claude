#pragma once
#include <Arduino.h>

namespace Sensors {
  void begin();
  void loop();

  bool  tempValid();
  bool  humiValid();
  float temp();       // °C, fonte escolhida (AHT10 ou NTC) + ajuste
  float humi();       // %, recalculada para a temperatura corrigida + ajuste
  float rawTemp();    // °C, fonte escolhida sem ajuste
  float rawHumi();    // %, AHT10 sem correção

  bool  ahtValid();
  float ahtTemp();    // °C, temperatura do próprio AHT10

  bool     ntcValid();
  float    ntcTemp(); // °C, NTC sem ajuste
  uint16_t ntcAdc();  // leitura média do ADC, 0..1023
  float    ntcOhms(); // resistência calculada do NTC

  bool  luxValid();
  float lux();
}
