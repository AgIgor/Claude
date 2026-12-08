// Internet Clock v6 - ESP-01 + matriz WS2812 17x5 + AHT10/NTC + BH1750
// Configuração pela página web: http://relogio.local (ou portal "Relogio-XXXX")

#include <Arduino.h>
#include "settings.h"
#include "display.h"
#include "sensors.h"
#include "network.h"
#include "mqtt_client.h"
#include "web.h"
#include "weather.h"

static bool bootMarked = false;

void setup() {
  Cfg::load();
  bool recovered = Cfg::bootRecovery();
  Display::begin();
  if (recovered) Display::test(4000);  // arco-íris na tela inteira = senha apagada
  Sensors::begin();
  Net::begin();
  Web::begin();
  Mqtt::begin();
}

void loop() {
  // Ligado por 5 s: não faz parte de uma sequência de recuperação
  if (!bootMarked && millis() > 5000) {
    bootMarked = true;
    Cfg::bootStable();
  }
  Net::loop();
  Web::loop();
  Sensors::loop();
  Mqtt::loop();
  Weather::loop();
  Display::loop();
}
