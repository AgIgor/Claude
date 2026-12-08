#pragma once
#include <Arduino.h>

// Temperatura externa pela Open-Meteo (gratuita, sem chave), com localização
// automática pelo IP (ip-api.com) ou coordenadas informadas na página.
namespace Weather {
  void begin();
  void loop();
  void refresh();       // força nova consulta (após mudar a localização)

  bool  valid();        // tem leitura recente (< 2 h)
  float temp();         // °C
  float lat();
  float lon();
  const char* city();   // cidade detectada pelo IP (vazia se manual)
  uint32_t age();       // segundos desde a última leitura
  const char* error();  // último erro, vazio se ok
}
