// Exemplo do Casa MQTT: uma luz que se liga pelo painel e uma temperatura inventada.
#include <CasaMqtt.h>
#ifdef ESP32
#include <WiFi.h>
#else
#include <ESP8266WiFi.h>
#endif

#define WIFI_REDE  "SUA_REDE"
#define WIFI_SENHA "SUA_SENHA"
#define SERVIDOR   "broker.hivemq.com" // o mesmo do painel
#ifndef LUZ
#define LUZ 2
#endif

WiFiClient rede;
CofrePadrao cofre; // no ESP8266 com EEPROM em uso, escolha o endereço: CofreEeprom cofre(1024)
CasaMqtt casaMqtt(rede, cofre);

// Descreve o estado para o painel montar os controles sozinho.
const char CAMPOS[] = R"([
  {"c":"luz","n":"Luz","t":"liga","rw":1},
  {"c":"brilho","n":"Brilho","t":"num","min":0,"max":100,"u":"%","rw":1},
  {"c":"temp","n":"Temperatura","t":"num","u":"°C"}
])";

void setup() {
  Serial.begin(115200);
  pinMode(LUZ, OUTPUT);
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_REDE, WIFI_SENHA);

  casaMqtt.aoComandar([](JsonObjectConst d, JsonObject resposta) {
    if (d["brilho"].is<int>() && (d["brilho"] < 0 || d["brilho"] > 100)) { resposta["erro"] = "brilho de 0 a 100"; return false; }
    for (JsonPairConst p : d) if (p.key() == "luz" || p.key() == "brilho") casaMqtt.estado()[p.key()] = p.value();
    digitalWrite(LUZ, casaMqtt.estado()["luz"].as<bool>());
    return true; // o estado novo é publicado em seguida
  });
  // Se no painel você vincular outro aparelho a este com o apelido "geladeira":
  casaMqtt.aoReceber([](const char* apelido, JsonObjectConst d, bool online) {
    Serial.printf("%s %s: ", apelido, online ? "ligado" : "desconectado"); serializeJson(d, Serial); Serial.println();
  });

  if (!casaMqtt.inicia("Luz de teste", "luz", CAMPOS, SERVIDOR)) Serial.println(casaMqtt.erro());
  casaMqtt.estado()["luz"] = false;
  casaMqtt.estado()["brilho"] = 100;
}

void loop() {
  casaMqtt.roda();
  static uint32_t t = 0, aviso = 0;
  if (millis() - t > 10000) { t = millis(); casaMqtt.estado()["temp"] = 20 + (millis() / 10000) % 5; casaMqtt.mudou(); }
  if (!casaMqtt.pareado() && casaMqtt.codigo().length() && millis() - aviso > 5000) { aviso = millis(); Serial.println("Codigo para o painel: " + casaMqtt.codigo()); }
}
