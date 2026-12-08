#include "weather.h"
#include "settings.h"
#include "network.h"
#include <ESP8266WiFi.h>
#include <ESP8266HTTPClient.h>
#include <ArduinoJson.h>

// HTTP simples (sem TLS): bem mais leve para o ESP-01. Os dois serviços aceitam.
static const uint32_t UPDATE_MS = 15UL * 60 * 1000;  // a Open-Meteo atualiza a cada 15 min
static const uint32_t RETRY_MS  = 60UL * 1000;
static const uint32_t STALE_MS  = 2UL * 60 * 60 * 1000;

static float    outTemp = NAN;
static uint32_t lastOk = 0;
static uint32_t lastTry = 0;
static bool     have = false;
static bool     force = true;
static float    autoLat = NAN, autoLon = NAN;
static char     autoCity[32] = "";
static char     lastError[48] = "";

static bool getJson(const String& url, JsonDocument& doc, const JsonDocument& filter) {
  WiFiClient client;
  HTTPClient http;
  http.setTimeout(4000);
  if (!http.begin(client, url)) {
    strlcpy(lastError, "falha ao conectar", sizeof(lastError));
    return false;
  }
  int code = http.GET();
  if (code != HTTP_CODE_OK) {
    snprintf(lastError, sizeof(lastError), "HTTP %d", code);
    http.end();
    return false;
  }
  DeserializationError err = deserializeJson(doc, http.getStream(), DeserializationOption::Filter(filter));
  http.end();
  if (err) {
    snprintf(lastError, sizeof(lastError), "JSON: %s", err.c_str());
    return false;
  }
  return true;
}

static bool locate() {
  JsonDocument filter, doc;
  filter["status"] = true;
  filter["lat"] = true;
  filter["lon"] = true;
  filter["city"] = true;
  if (!getJson(F("http://ip-api.com/json/?fields=status,city,lat,lon"), doc, filter)) return false;
  if (strcmp(doc["status"] | "", "success") != 0) {
    strlcpy(lastError, "localização pelo IP falhou", sizeof(lastError));
    return false;
  }
  autoLat = doc["lat"];
  autoLon = doc["lon"];
  strlcpy(autoCity, doc["city"] | "", sizeof(autoCity));
  return true;
}

static bool fetch() {
  if (W.autoLoc && isnan(autoLat) && !locate()) return false;
  char url[160];
  snprintf(url, sizeof(url),
           "http://api.open-meteo.com/v1/forecast?latitude=%.4f&longitude=%.4f&current=temperature_2m",
           Weather::lat(), Weather::lon());
  JsonDocument filter, doc;
  filter["current"]["temperature_2m"] = true;
  if (!getJson(url, doc, filter)) return false;
  JsonVariant t = doc["current"]["temperature_2m"];
  if (t.isNull()) {
    strlcpy(lastError, "resposta sem temperatura", sizeof(lastError));
    return false;
  }
  outTemp = t.as<float>();
  lastError[0] = 0;
  return true;
}

void Weather::begin() {}

void Weather::loop() {
  if (!Net::connected()) return;
  if (!W.autoLoc && isnan(W.lat)) return;  // sem localização definida
  uint32_t now = millis();
  uint32_t wait = have ? UPDATE_MS : RETRY_MS;
  if (!force && now - lastTry < wait) return;
  if (force && lastTry && now - lastTry < 5000) return;  // evita rajadas
  force = false;
  lastTry = now;
  if (fetch()) {
    have = true;
    lastOk = now;
  } else if (have && now - lastOk > UPDATE_MS) {
    lastTry = now - UPDATE_MS + RETRY_MS;  // falhou: tenta de novo em 1 min
  }
}

void Weather::refresh() {
  autoLat = autoLon = NAN;
  autoCity[0] = 0;
  force = true;
}

bool Weather::valid() { return have && millis() - lastOk < STALE_MS; }
float Weather::temp() { return outTemp; }
float Weather::lat() { return W.autoLoc ? autoLat : W.lat; }
float Weather::lon() { return W.autoLoc ? autoLon : W.lon; }
const char* Weather::city() { return W.autoLoc ? autoCity : ""; }
uint32_t Weather::age() { return have ? (millis() - lastOk) / 1000 : 0; }
const char* Weather::error() { return lastError; }
