// Controle da ventoinha do Xbox Series S + fita WS2811 — ESP-01 (ESP8266EX)
//
// Pinos do ESP-01:
//   GPIO0  -> PWM da ventoinha (via MOSFET 2N7002/AO3400 em dreno aberto, sinal invertido)
//   GPIO2  -> dados da fita WS2811 (UART1, via 74HCT125 ou similar para 5 V)
//   GPIO3  -> tacômetro da ventoinha (RX; pull-up 10k para 3,3 V)
//   GPIO1  -> TX, só log serial
//   TOUT   -> NTC 10k (divisor: 3,3 V — 47k — TOUT — NTC — GND). TOUT mede 0..1,0 V.
#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <ESP8266WebServer.h>
#include <ESP8266mDNS.h>
#include <DNSServer.h>
#include <ArduinoOTA.h>
#include <EEPROM.h>
#include <ArduinoJson.h>
#include <NeoPixelBus.h>
#include "web_index.h"

#define FW_VERSION "1.0.0"

static const uint8_t PIN_PWM = 0;
static const uint8_t PIN_TACH = 3;
static const char* AP_PASS = "ventoinha";

ADC_MODE(ADC_TOUT);

// ---------------------------------------------------------------- configuração
struct CurvePt { int16_t t10; uint8_t duty; uint8_t _r; };

struct LedCfg {
  uint8_t on, effect, bright, speed;
  uint16_t count;
  uint8_t order;     // 0 GRB 1 RGB 2 BRG 3 RBG 4 GBR 5 BGR
  uint8_t khz400;    // 1 = WS2811 antigo de 400 kHz
  uint8_t c1[3], c2[3];
  uint8_t alarm;     // pisca vermelho em alarme
  uint8_t reverse;
};

struct Config {
  uint32_t magic;
  uint16_t version;
  char ssid[33];
  char pass[65];
  char host[25];
  char admin[33];
  uint8_t mode;      // 0 automático, 1 manual
  uint8_t manual;
  uint8_t minDuty, maxDuty, failDuty;
  uint8_t invert;
  uint16_t pwmFreq;
  uint8_t pulses;    // pulsos por volta do tacômetro (0 = sem tacômetro)
  uint8_t hyst10;    // histerese em décimos de °C
  uint8_t rampDown;  // % por segundo ao reduzir
  uint8_t nPts;
  int16_t alarm10;
  CurvePt pts[6];
  uint32_t rFixed, r25;
  uint16_t beta, vcc_mv, adcRef_mv;
  int16_t offset10;
  uint8_t ntcTop, smooth;
  LedCfg led;
  char ui[320];      // preferências de aparência (JSON da página)
  uint32_t crc;
} cfg;

static const uint32_t CFG_MAGIC = 0x58424F46;
static const uint16_t CFG_VER = 2;
static bool cfgDirty = false;
static uint32_t cfgDirtyAt = 0;

static uint32_t crc32(const uint8_t* p, size_t n) {
  uint32_t c = 0xFFFFFFFF;
  while (n--) { c ^= *p++; for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320 & (0 - (c & 1))); }
  return ~c;
}
static uint32_t cfgCrc() { return crc32((const uint8_t*)&cfg, offsetof(Config, crc)); }

static void cfgDefaults() {
  memset(&cfg, 0, sizeof cfg);
  cfg.magic = CFG_MAGIC; cfg.version = CFG_VER;
  strcpy(cfg.host, "xboxfan");
  cfg.mode = 0; cfg.manual = 60;
  cfg.minDuty = 25; cfg.maxDuty = 100; cfg.failDuty = 100;
  cfg.invert = 1; cfg.pwmFreq = 25000; cfg.pulses = 2;
  cfg.hyst10 = 20; cfg.rampDown = 5; cfg.alarm10 = 750;
  const CurvePt def[] = {{300, 25, 0}, {400, 35, 0}, {500, 55, 0}, {600, 80, 0}, {700, 100, 0}};
  cfg.nPts = 5; memcpy(cfg.pts, def, sizeof def);
  cfg.rFixed = 47000; cfg.r25 = 10000; cfg.beta = 3950;
  cfg.vcc_mv = 3300; cfg.adcRef_mv = 1000; cfg.offset10 = 0; cfg.ntcTop = 0; cfg.smooth = 20;
  LedCfg l = {1, 8, 140, 50, 30, 0, 0, {61, 220, 92}, {20, 90, 255}, 1, 0};
  cfg.led = l;
  strcpy(cfg.ui, "{}");
}

static void cfgSave() {
  cfg.crc = cfgCrc();
  EEPROM.put(0, cfg);
  EEPROM.commit();
  cfgDirty = false;
}
static void cfgLater() { cfgDirty = true; cfgDirtyAt = millis(); }

static void cfgLoad() {
  EEPROM.begin(sizeof(Config) + 16);
  EEPROM.get(0, cfg);
  if (cfg.magic != CFG_MAGIC || cfg.version != CFG_VER || cfg.crc != cfgCrc()) {
    Serial.println(F("config: padrão"));
    cfgDefaults();
    cfgSave();
  }
  cfg.ssid[32] = cfg.pass[64] = cfg.host[24] = cfg.admin[32] = cfg.ui[319] = 0;
  if (cfg.nPts < 2 || cfg.nPts > 6) cfg.nPts = 2;
  if (cfg.led.count < 1 || cfg.led.count > 300) cfg.led.count = 30;
}

// ---------------------------------------------------------------- sensor NTC
static float adcAvg = 0, ntcOhm = 0, tempC = NAN, tMin = NAN, tMax = NAN;
static bool ntcFault = true;
static uint8_t faultCount = 3;

static void readSensor() {
  uint32_t s = 0;
  for (int i = 0; i < 8; i++) { s += analogRead(A0); delayMicroseconds(150); }
  float a = s / 8.0f;
  adcAvg = adcAvg == 0 ? a : adcAvg + (a - adcAvg) * 0.5f;
  float v = adcAvg / 1023.0f * cfg.adcRef_mv;
  float vcc = cfg.vcc_mv;
  bool bad = adcAvg < 3 || adcAvg > 1018 || v >= vcc;
  float t = NAN;
  if (!bad) {
    ntcOhm = cfg.ntcTop ? cfg.rFixed * (vcc - v) / v : cfg.rFixed * v / (vcc - v);
    float inv = 1.0f / 298.15f + logf(ntcOhm / cfg.r25) / cfg.beta;
    t = 1.0f / inv - 273.15f + cfg.offset10 / 10.0f;
    if (t < -30 || t > 150) bad = true;
  }
  if (bad) { if (faultCount < 3) faultCount++; }
  else faultCount = 0;
  ntcFault = faultCount >= 3;
  if (bad) return;
  float alpha = constrain(cfg.smooth, 1, 100) / 100.0f;
  tempC = isnan(tempC) ? t : tempC + (t - tempC) * alpha;
  if (isnan(tMin) || tempC < tMin) tMin = tempC;
  if (isnan(tMax) || tempC > tMax) tMax = tempC;
}

// ---------------------------------------------------------------- ventoinha
static float dutyNow = 100, target = 100, tEff = NAN;
static bool alarmHot = false, stall = false, otaBusy = false;
static volatile uint32_t tachCount = 0, tachLastUs = 0;
static uint16_t rpm = 0;
static uint8_t stallSecs = 0;

void IRAM_ATTR tachIsr() {
  uint32_t now = micros();
  if (now - tachLastUs > 1500) { tachCount++; tachLastUs = now; }
}

static float curveDuty(float t) {
  const CurvePt* p = cfg.pts;
  if (t <= p[0].t10 / 10.0f) return p[0].duty;
  for (int i = 1; i < cfg.nPts; i++) {
    float t0 = p[i - 1].t10 / 10.0f, t1 = p[i].t10 / 10.0f;
    if (t <= t1) return t1 <= t0 ? p[i].duty : p[i - 1].duty + (p[i].duty - p[i - 1].duty) * (t - t0) / (t1 - t0);
  }
  return p[cfg.nPts - 1].duty;
}

static void applyPwm() {
  int v = lroundf(constrain(dutyNow, 0, 100) * 10);
  if (cfg.invert) v = 1000 - v;
  analogWrite(PIN_PWM, v);
}

static void pwmSetup() {
  analogWriteRange(1000);
  analogWriteFreq(constrain(cfg.pwmFreq, 100, 40000));
  pinMode(PIN_PWM, OUTPUT);
  applyPwm();
}

static void control(float dt) {
  alarmHot = !ntcFault && tempC >= cfg.alarm10 / 10.0f;
  if (otaBusy) target = 100;
  else if (ntcFault) target = cfg.failDuty;
  else if (alarmHot) target = 100;
  else {
    float h = cfg.hyst10 / 10.0f;
    if (isnan(tEff) || tempC > tEff) tEff = tempC;
    else if (tempC < tEff - h) tEff = tempC + h;
    target = cfg.mode == 1 ? cfg.manual : curveDuty(tEff);
    target = constrain(target, cfg.minDuty, cfg.maxDuty);
  }
  if (target >= dutyNow) dutyNow = target;
  else dutyNow = max(target, dutyNow - cfg.rampDown * dt);
  applyPwm();
}

static void tachTick() {  // a cada 1 s
  noInterrupts(); uint32_t c = tachCount; tachCount = 0; interrupts();
  rpm = cfg.pulses ? c * 60 / cfg.pulses : 0;
  if (cfg.pulses && dutyNow >= 30 && rpm == 0) { if (stallSecs < 255) stallSecs++; }
  else stallSecs = 0;
  stall = stallSecs >= 5;
}

// ---------------------------------------------------------------- histórico
static const int HIST = 360;  // 30 min a cada 5 s
struct HistPt { int16_t t10; uint8_t duty; uint16_t rpm; };
static HistPt hist[HIST];
static int histHead = 0, histLen = 0;

static void histPush() {
  hist[histHead] = {(int16_t)(isnan(tempC) || ntcFault ? -32768 : lroundf(tempC * 10)), (uint8_t)lroundf(dutyNow), rpm};
  histHead = (histHead + 1) % HIST;
  if (histLen < HIST) histLen++;
}

// ---------------------------------------------------------------- fita WS2811
struct Strip {
  virtual ~Strip() {}
  virtual void begin() = 0;
  virtual void px(uint16_t i, uint8_t a, uint8_t b, uint8_t c) = 0;
  virtual bool ready() = 0;
  virtual void show() = 0;
};
template <class M> struct StripT : Strip {
  NeoPixelBus<NeoRgbFeature, M> bus;
  explicit StripT(uint16_t n) : bus(n) {}
  void begin() override { bus.Begin(); bus.Show(); }
  void px(uint16_t i, uint8_t a, uint8_t b, uint8_t c) override { bus.SetPixelColor(i, RgbColor(a, b, c)); }
  bool ready() override { return bus.CanShow(); }
  void show() override { bus.Show(); }
};

static Strip* strip = nullptr;
static uint16_t stripN = 0;
static uint8_t stripKhz = 0;
static float ledPhase = 0;
static uint8_t heat[300];
static uint8_t spark[300];
static const uint8_t ORDER[6][3] = {{1, 0, 2}, {0, 1, 2}, {2, 0, 1}, {0, 2, 1}, {1, 2, 0}, {2, 1, 0}};

static void stripSetup() {
  if (strip && stripN == cfg.led.count && stripKhz == cfg.led.khz400) return;
  delete strip;
  stripN = cfg.led.count; stripKhz = cfg.led.khz400;
  if (stripKhz) strip = new StripT<NeoEsp8266AsyncUart1400KbpsMethod>(stripN);
  else strip = new StripT<NeoEsp8266AsyncUart1Ws2812xMethod>(stripN);
  strip->begin();
  memset(heat, 0, sizeof heat);
}

struct C3 { float r, g, b; };
static C3 hsv(float h, float s, float v) {
  h = fmodf(h, 1.0f); if (h < 0) h += 1;
  float i = floorf(h * 6), f = h * 6 - i, p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
  switch ((int)i % 6) {
    case 0: return {v, t, p}; case 1: return {q, v, p}; case 2: return {p, v, t};
    case 3: return {p, q, v}; case 4: return {t, p, v}; default: return {v, p, q};
  }
}
static C3 mix(C3 a, C3 b, float k) { return {a.r + (b.r - a.r) * k, a.g + (b.g - a.g) * k, a.b + (b.b - a.b) * k}; }
static C3 scl(C3 a, float k) { return {a.r * k, a.g * k, a.b * k}; }
static C3 col(const uint8_t* c) { return {c[0] / 255.0f, c[1] / 255.0f, c[2] / 255.0f}; }

// Mesmos efeitos da prévia da página (web/index.html, função ledEffect)
static C3 ledEffect(int i, int n, float ph, float dt) {
  C3 c1 = col(cfg.led.c1), c2 = col(cfg.led.c2);
  float x = n > 1 ? (float)i / n : 0;
  switch (cfg.led.effect) {
    case 0: return c1;                                                     // Estático
    case 1: { float k = 0.08f + 0.92f * powf(0.5f + 0.5f * sinf(ph * 2.2f), 2.2f); return scl(c1, k); }  // Respiração
    case 2: return hsv(x - ph * 0.25f, 1, 1);                              // Arco-íris
    case 3: return hsv(ph * 0.08f, 1, 1);                                  // Ciclo de cores
    case 4: {                                                              // Cometa
      float head = fmodf(ph * 0.35f, 1.0f) * n, d = head - i;
      if (d < 0) d += n;
      return d < n * 0.3f ? scl(c1, powf(1 - d / (n * 0.3f), 2)) : scl(c2, 0.05f);
    }
    case 5: {                                                              // Scanner
      float pos = (0.5f - 0.5f * cosf(ph * 1.2f)) * (n - 1), d = fabsf(pos - i);
      return scl(c1, max(0.0f, 1 - d / max(2.0f, n * 0.08f)));
    }
    case 6: {                                                              // Fogo
      uint8_t h = heat[i];
      float k = h / 255.0f;
      return k < 0.5f ? C3{k * 2, k * 0.5f, 0} : C3{1, 0.25f + (k - 0.5f) * 1.5f, (k - 0.5f) * 0.6f};
    }
    case 7: { float k = spark[i] / 255.0f; return mix(scl(c2, 0.08f), c1, k); }  // Cintilar
    case 8: {                                                              // Térmico
      float t = isnan(tempC) ? 40 : tempC, a = cfg.alarm10 / 10.0f;
      float k = constrain((t - (a - 35)) / 35.0f, 0, 1);
      C3 base = k < 0.5f ? mix({0.05f, 0.45f, 1}, c1, k * 2) : mix(c1, {1, 0.1f, 0.05f}, (k - 0.5f) * 2);
      return scl(base, 0.75f + 0.25f * sinf(ph * 1.5f + x * 6.283f));
    }
    case 9: {                                                              // Ventoinha (gira com o PWM)
      float b = fmodf(x * 3 + ph, 1.0f);
      return mix(scl(c2, 0.06f), c1, powf(max(0.0f, 1 - b * 2.2f), 1.6f));
    }
    case 10: return mix(c1, c2, 0.5f + 0.5f * sinf((x - ph * 0.15f) * 6.283f));  // Gradiente
    default: return (((int)(ph * 2) + i) % 3 == 0) ? c1 : scl(c2, 0.15f);       // Teatro
  }
}

static void ledFrame(float dt) {
  if (!strip || !strip->ready()) return;
  const int n = stripN;
  float sp = 0.15f + cfg.led.speed / 100.0f * 2.2f;
  if (cfg.led.effect == 9) sp = 0.1f + dutyNow / 100.0f * 3.5f;
  ledPhase += dt * sp;
  if (ledPhase > 10000) ledPhase -= 10000;
  if (cfg.led.effect == 6) {  // fogo: resfria, sobe e acende fagulhas
    int cool = 55;
    for (int i = 0; i < n; i++) heat[i] = max(0, heat[i] - (int)random(0, cool * 10 / n + 2));
    for (int i = n - 1; i >= 2; i--) heat[i] = (heat[i - 1] + heat[i - 2] * 2) / 3;
    if (random(255) < 120) { int y = random(min(n, 7)); heat[y] = min(255, heat[y] + (int)random(160, 255)); }
  } else if (cfg.led.effect == 7) {
    for (int i = 0; i < n; i++) spark[i] = spark[i] > 12 ? spark[i] - 12 : 0;
    if (random(100) < 10 + cfg.led.speed / 2) spark[random(n)] = 255;
  }
  bool flash = cfg.led.alarm && (alarmHot || ntcFault || stall);
  bool flashOn = (millis() / 400) % 2;
  float bri = cfg.led.on ? cfg.led.bright / 255.0f : 0;
  const uint8_t* o = ORDER[cfg.led.order % 6];
  for (int i = 0; i < n; i++) {
    C3 c = flash ? (flashOn ? C3{1, 0, 0} : C3{0.1f, 0, 0}) : ledEffect(cfg.led.reverse ? n - 1 - i : i, n, ledPhase, dt);
    if (flash) bri = max(bri, 0.5f);
    uint8_t v[3] = {(uint8_t)constrain(c.r * bri * 255, 0, 255), (uint8_t)constrain(c.g * bri * 255, 0, 255),
                    (uint8_t)constrain(c.b * bri * 255, 0, 255)};
    strip->px(i, v[o[0]], v[o[1]], v[o[2]]);
  }
  strip->show();
}

// ---------------------------------------------------------------- rede
static ESP8266WebServer server(80);
static DNSServer dns;
static bool apOn = false, staTrying = false, mdnsOn = false;
static uint32_t staStart = 0, staOkAt = 0, lastRetry = 0, rebootAt = 0;
static char apName[20];

static void startAP() {
  WiFi.mode(WIFI_AP_STA);
  WiFi.softAPConfig(IPAddress(192, 168, 4, 1), IPAddress(192, 168, 4, 1), IPAddress(255, 255, 255, 0));
  WiFi.softAP(apName, AP_PASS);
  dns.start(53, "*", IPAddress(192, 168, 4, 1));
  apOn = true;
  Serial.printf("AP %s ligado\n", apName);
}
static void stopAP() {
  dns.stop();
  WiFi.softAPdisconnect(true);
  WiFi.mode(WIFI_STA);
  apOn = false;
  Serial.println(F("AP desligado"));
}
static void staBegin() {
  if (!cfg.ssid[0]) return;
  WiFi.begin(cfg.ssid, cfg.pass);
  staTrying = true; staStart = lastRetry = millis();
}

static void netLoop() {
  uint32_t now = millis();
  bool ok = WiFi.status() == WL_CONNECTED;
  if (ok) {
    if (!staOkAt) {
      staOkAt = now; staTrying = false;
      Serial.printf("Wi-Fi ok: %s\n", WiFi.localIP().toString().c_str());
      if (!mdnsOn) { mdnsOn = MDNS.begin(cfg.host); if (mdnsOn) MDNS.addService("http", "tcp", 80); }
    }
    if (apOn && now - staOkAt > 120000 && WiFi.softAPgetStationNum() == 0) stopAP();
  } else {
    staOkAt = 0;
    if (!apOn && (!cfg.ssid[0] || now - staStart > 15000)) startAP();
    if (apOn && cfg.ssid[0]) {
      int clients = WiFi.softAPgetStationNum();
      // tentar a rede de casa troca o canal e derruba quem está no AP: só tenta quando o AP está vazio
      if (staTrying && clients > 0 && now - lastRetry > 20000) { WiFi.disconnect(false); staTrying = false; }
      if (!staTrying && clients == 0 && now - lastRetry > 60000) staBegin();
    }
  }
  if (apOn) dns.processNextRequest();
  if (mdnsOn) MDNS.update();
}

static bool authOk() {
  if (!cfg.admin[0] || server.authenticate("admin", cfg.admin)) return true;
  server.requestAuthentication(BASIC_AUTH, "Xbox Fan");
  return false;
}
static void sendJson(JsonDocument& d, int code = 200) {
  String s; serializeJson(d, s);
  server.sendHeader("Cache-Control", "no-store");
  server.send(code, "application/json", s);
}
static void sendOk() { server.send(200, "application/json", "{\"ok\":true}"); }
static void sendErr(const char* e) { server.send(400, "application/json", String("{\"ok\":false,\"err\":\"") + e + "\"}"); }
static bool parseBody(JsonDocument& d) {
  if (deserializeJson(d, server.arg("plain"))) { sendErr("json"); return false; }
  return true;
}
template <typename T> static bool getv(JsonDocument& d, const char* k, T& out) {
  JsonVariantConst v = d[k];
  if (v.isNull()) return false;
  out = v.as<T>();
  return true;
}
static void putColor(JsonDocument& d, const char* k, const uint8_t* c) {
  char b[8]; snprintf(b, sizeof b, "#%02x%02x%02x", c[0], c[1], c[2]); d[k] = b;
}
static void getColor(JsonDocument& d, const char* k, uint8_t* c) {
  const char* s = d[k] | (const char*)nullptr;
  if (!s || s[0] != '#' || strlen(s) != 7) return;
  uint32_t v = strtoul(s + 1, nullptr, 16);
  c[0] = v >> 16; c[1] = v >> 8; c[2] = v;
}

static void handleState() {
  JsonDocument d;
  if (!isnan(tempC) && !ntcFault) d["t"] = roundf(tempC * 10) / 10;
  else d["t"] = nullptr;
  d["adc"] = roundf(adcAvg * 10) / 10;
  d["ohm"] = lroundf(ntcOhm);
  d["duty"] = roundf(dutyNow * 10) / 10;
  d["target"] = roundf(target * 10) / 10;
  d["teff"] = isnan(tEff) ? 0 : roundf(tEff * 10) / 10;
  d["rpm"] = rpm;
  d["mode"] = cfg.mode;
  d["manual"] = cfg.manual;
  d["alarm"] = alarmHot; d["fault"] = ntcFault; d["stall"] = stall;
  if (!isnan(tMin)) { d["tmin"] = roundf(tMin * 10) / 10; d["tmax"] = roundf(tMax * 10) / 10; }
  d["up"] = millis() / 1000;
  d["heap"] = ESP.getFreeHeap();
  d["sta"] = WiFi.status() == WL_CONNECTED;
  d["ip"] = WiFi.localIP().toString();
  d["rssi"] = WiFi.RSSI();
  d["ap"] = apOn;
  d["led"] = cfg.led.on;
  sendJson(d);
}

static void handleHistory() {
  String s; s.reserve(histLen * 14 + 40);
  s = F("{\"dt\":5,\"t\":[");
  int start = (histHead - histLen + HIST) % HIST;
  for (int k = 0; k < histLen; k++) { const HistPt& p = hist[(start + k) % HIST]; if (k) s += ','; if (p.t10 == -32768) s += F("null"); else s += p.t10; }
  s += F("],\"d\":[");
  for (int k = 0; k < histLen; k++) { if (k) s += ','; s += hist[(start + k) % HIST].duty; }
  s += F("],\"r\":[");
  for (int k = 0; k < histLen; k++) { if (k) s += ','; s += hist[(start + k) % HIST].rpm; }
  s += F("]}");
  server.sendHeader("Cache-Control", "no-store");
  server.send(200, "application/json", s);
}

static void ledToJson(JsonObject o) {
  o["on"] = cfg.led.on; o["effect"] = cfg.led.effect; o["bright"] = cfg.led.bright; o["speed"] = cfg.led.speed;
  o["count"] = cfg.led.count; o["order"] = cfg.led.order; o["khz400"] = cfg.led.khz400;
  o["alarm"] = cfg.led.alarm; o["reverse"] = cfg.led.reverse;
  char b[8];
  snprintf(b, sizeof b, "#%02x%02x%02x", cfg.led.c1[0], cfg.led.c1[1], cfg.led.c1[2]); o["c1"] = b;
  snprintf(b, sizeof b, "#%02x%02x%02x", cfg.led.c2[0], cfg.led.c2[1], cfg.led.c2[2]); o["c2"] = b;
}

static void handleConfigGet() {
  JsonDocument d;
  d["fw"] = FW_VERSION; d["chip"] = String(ESP.getChipId(), HEX);
  d["host"] = cfg.host; d["ssid"] = cfg.ssid; d["hasAdmin"] = cfg.admin[0] != 0; d["apName"] = apName;
  d["mode"] = cfg.mode; d["manual"] = cfg.manual;
  d["minDuty"] = cfg.minDuty; d["maxDuty"] = cfg.maxDuty; d["failDuty"] = cfg.failDuty;
  d["invert"] = cfg.invert; d["pwmFreq"] = cfg.pwmFreq; d["pulses"] = cfg.pulses;
  d["hyst"] = cfg.hyst10 / 10.0f; d["rampDown"] = cfg.rampDown; d["alarm"] = cfg.alarm10 / 10.0f;
  JsonArray cv = d["curve"].to<JsonArray>();
  for (int i = 0; i < cfg.nPts; i++) { JsonArray p = cv.add<JsonArray>(); p.add(cfg.pts[i].t10 / 10.0f); p.add(cfg.pts[i].duty); }
  d["rFixed"] = cfg.rFixed; d["r25"] = cfg.r25; d["beta"] = cfg.beta;
  d["vcc"] = cfg.vcc_mv; d["adcRef"] = cfg.adcRef_mv; d["offset"] = cfg.offset10 / 10.0f;
  d["ntcTop"] = cfg.ntcTop; d["smooth"] = cfg.smooth;
  ledToJson(d["led"].to<JsonObject>());
  d["ui"] = cfg.ui;
  sendJson(d);
}

static void handleConfigPost() {
  if (!authOk()) return;
  JsonDocument d;
  if (!parseBody(d)) return;
  int v; float f; const char* s;
  bool pwmChanged = false;
  if (getv(d, "mode", v)) cfg.mode = v ? 1 : 0;
  if (getv(d, "manual", v)) cfg.manual = constrain(v, 0, 100);
  if (getv(d, "minDuty", v)) cfg.minDuty = constrain(v, 0, 100);
  if (getv(d, "maxDuty", v)) cfg.maxDuty = constrain(v, cfg.minDuty, 100);
  if (getv(d, "failDuty", v)) cfg.failDuty = constrain(v, 30, 100);
  if (getv(d, "invert", v)) { cfg.invert = v ? 1 : 0; pwmChanged = true; }
  if (getv(d, "pwmFreq", v)) { cfg.pwmFreq = constrain(v, 100, 40000); pwmChanged = true; }
  if (getv(d, "pulses", v)) cfg.pulses = constrain(v, 0, 8);
  if (getv(d, "hyst", f)) cfg.hyst10 = constrain(lroundf(f * 10), 0, 100);
  if (getv(d, "rampDown", v)) cfg.rampDown = constrain(v, 1, 100);
  if (getv(d, "alarm", f)) cfg.alarm10 = constrain(lroundf(f * 10), 400, 1000);
  JsonArrayConst cv = d["curve"];
  if (!cv.isNull() && cv.size() >= 2 && cv.size() <= 6) {
    int n = 0; int16_t last = -10000;
    for (JsonArrayConst p : cv) {
      int16_t t = constrain(lroundf(p[0].as<float>() * 10), 0, 1200);
      if (t <= last) t = last + 1;
      cfg.pts[n++] = {t, (uint8_t)constrain(p[1].as<int>(), 0, 100), 0};
      last = t;
    }
    cfg.nPts = n;
  }
  if (getv(d, "rFixed", v)) cfg.rFixed = constrain(v, 100, 1000000);
  if (getv(d, "r25", v)) cfg.r25 = constrain(v, 100, 1000000);
  if (getv(d, "beta", v)) cfg.beta = constrain(v, 1000, 6000);
  if (getv(d, "vcc", v)) cfg.vcc_mv = constrain(v, 2500, 5500);
  if (getv(d, "adcRef", v)) cfg.adcRef_mv = constrain(v, 800, 1200);
  if (getv(d, "offset", f)) cfg.offset10 = constrain(lroundf(f * 10), -200, 200);
  if (getv(d, "ntcTop", v)) cfg.ntcTop = v ? 1 : 0;
  if (getv(d, "smooth", v)) cfg.smooth = constrain(v, 1, 100);
  if ((s = d["host"] | (const char*)nullptr) && *s) {
    String h(s); h.toLowerCase();
    String clean; for (char c : h) if (isalnum(c) || c == '-') clean += c;
    if (clean.length()) strlcpy(cfg.host, clean.c_str(), sizeof cfg.host);
  }
  if ((s = d["ui"] | (const char*)nullptr)) {
    if (strlen(s) >= sizeof cfg.ui) { sendErr("ui grande demais"); return; }
    strlcpy(cfg.ui, s, sizeof cfg.ui);
  }
  if ((s = d["admin"] | (const char*)nullptr)) strlcpy(cfg.admin, s, sizeof cfg.admin);
  if (pwmChanged) pwmSetup();
  // mudar só o modo/manual pelo controle deslizante não grava na hora (poupa a flash)
  bool onlyFan = d.size() <= 2 && (d["mode"].is<int>() || d["manual"].is<int>());
  if (onlyFan) cfgLater(); else cfgSave();
  sendOk();
}

static void handleLedPost() {
  if (!authOk()) return;
  JsonDocument d;
  if (!parseBody(d)) return;
  int v;
  if (getv(d, "on", v)) cfg.led.on = v ? 1 : 0;
  if (getv(d, "effect", v)) cfg.led.effect = constrain(v, 0, 11);
  if (getv(d, "bright", v)) cfg.led.bright = constrain(v, 0, 255);
  if (getv(d, "speed", v)) cfg.led.speed = constrain(v, 0, 100);
  if (getv(d, "count", v)) cfg.led.count = constrain(v, 1, 300);
  if (getv(d, "order", v)) cfg.led.order = constrain(v, 0, 5);
  if (getv(d, "khz400", v)) cfg.led.khz400 = v ? 1 : 0;
  if (getv(d, "alarm", v)) cfg.led.alarm = v ? 1 : 0;
  if (getv(d, "reverse", v)) cfg.led.reverse = v ? 1 : 0;
  getColor(d, "c1", cfg.led.c1);
  getColor(d, "c2", cfg.led.c2);
  stripSetup();
  cfgLater();
  sendOk();
}

static void handleScan() {
  int n = WiFi.scanComplete();
  if (n == WIFI_SCAN_FAILED) { WiFi.scanNetworks(true); n = WIFI_SCAN_RUNNING; }
  JsonDocument d;
  if (n == WIFI_SCAN_RUNNING) { d["busy"] = true; sendJson(d); return; }
  JsonArray a = d["list"].to<JsonArray>();
  for (int i = 0; i < n && i < 20; i++) {
    JsonObject o = a.add<JsonObject>();
    o["ssid"] = WiFi.SSID(i); o["rssi"] = WiFi.RSSI(i); o["lock"] = WiFi.encryptionType(i) != ENC_TYPE_NONE;
  }
  WiFi.scanDelete();
  sendJson(d);
}

static void handleWifi() {
  if (!authOk()) return;
  JsonDocument d;
  if (!parseBody(d)) return;
  const char* ss = d["ssid"] | "";
  const char* pw = d["pass"] | "";
  strlcpy(cfg.ssid, ss, sizeof cfg.ssid);
  strlcpy(cfg.pass, pw, sizeof cfg.pass);
  cfgSave();
  sendOk();
  delay(100);
  if (!apOn) startAP();  // mantém um caminho de volta enquanto troca de rede
  WiFi.disconnect(false);
  staOkAt = 0;
  staBegin();
}

static bool updAuth = false;
static String updErr;
static void handleUpdateDone() {
  if (!updAuth) { server.requestAuthentication(BASIC_AUTH, "Xbox Fan"); return; }
  bool ok = !Update.hasError() && updErr.isEmpty();
  if (ok) { sendOk(); rebootAt = millis() + 800; }
  else { server.send(500, "application/json", String("{\"ok\":false,\"err\":\"") + updErr + "\"}"); otaBusy = false; }
}
static void handleUpdateUpload() {
  HTTPUpload& up = server.upload();
  if (up.status == UPLOAD_FILE_START) {
    updAuth = !cfg.admin[0] || server.authenticate("admin", cfg.admin);
    updErr = "";
    if (!updAuth) return;
    otaBusy = true; dutyNow = 100; applyPwm();
    uint32_t space = (ESP.getFreeSketchSpace() - 0x1000) & 0xFFFFF000;
    if (!Update.begin(space)) updErr = Update.getErrorString();
  } else if (up.status == UPLOAD_FILE_WRITE) {
    if (updAuth && updErr.isEmpty() && Update.write(up.buf, up.currentSize) != up.currentSize) updErr = Update.getErrorString();
  } else if (up.status == UPLOAD_FILE_END) {
    if (updAuth && updErr.isEmpty() && !Update.end(true)) updErr = Update.getErrorString();
  } else if (up.status == UPLOAD_FILE_ABORTED) {
    Update.end(); updErr = "abortado"; otaBusy = false;
  }
  yield();
}

static void serveIndex() {
  server.sendHeader("Content-Encoding", "gzip");
  server.sendHeader("Cache-Control", "no-cache");
  server.send_P(200, "text/html; charset=utf-8", (PGM_P)INDEX_GZ, INDEX_GZ_LEN);
}

static void webSetup() {
  server.on("/", HTTP_GET, serveIndex);
  server.on("/api/state", HTTP_GET, handleState);
  server.on("/api/history", HTTP_GET, handleHistory);
  server.on("/api/config", HTTP_GET, handleConfigGet);
  server.on("/api/config", HTTP_POST, handleConfigPost);
  server.on("/api/led", HTTP_POST, handleLedPost);
  server.on("/api/scan", HTTP_GET, handleScan);
  server.on("/api/wifi", HTTP_POST, handleWifi);
  server.on("/api/reboot", HTTP_POST, []() { if (!authOk()) return; sendOk(); rebootAt = millis() + 500; });
  server.on("/api/factory", HTTP_POST, []() {
    if (!authOk()) return;
    cfgDefaults(); cfgSave(); sendOk(); rebootAt = millis() + 500;
  });
  server.on("/update", HTTP_POST, handleUpdateDone, handleUpdateUpload);
  server.onNotFound([]() {
    if (apOn && server.hostHeader() != WiFi.softAPIP().toString()) {  // portal cativo
      server.sendHeader("Location", "http://192.168.4.1/", true);
      server.send(302, "text/plain", "");
      return;
    }
    server.send(404, "text/plain", "404");
  });
  server.begin();
}

static void otaSetup() {
  ArduinoOTA.setHostname(cfg.host);
  if (cfg.admin[0]) ArduinoOTA.setPassword(cfg.admin);
  ArduinoOTA.onStart([]() { otaBusy = true; dutyNow = 100; applyPwm(); });
  ArduinoOTA.onError([](ota_error_t) { otaBusy = false; });
  ArduinoOTA.begin(false);  // mDNS já é cuidado em netLoop
}

// ---------------------------------------------------------------- setup/loop
void setup() {
  Serial.begin(115200, SERIAL_8N1, SERIAL_TX_ONLY);  // RX vira entrada do tacômetro
  Serial.println(F("\nXbox Fan " FW_VERSION));
  cfgLoad();
  pwmSetup();
  pinMode(PIN_TACH, INPUT_PULLUP);
  attachInterrupt(digitalPinToInterrupt(PIN_TACH), tachIsr, FALLING);
  stripSetup();

  snprintf(apName, sizeof apName, "XboxFan-%04X", (unsigned)(ESP.getChipId() & 0xFFFF));
  WiFi.persistent(false);
  WiFi.setSleepMode(WIFI_NONE_SLEEP);
  WiFi.hostname(cfg.host);
  WiFi.mode(WIFI_STA);
  WiFi.setAutoReconnect(true);
  staStart = millis();
  staBegin();
  webSetup();
  otaSetup();
}

void loop() {
  static uint32_t tSens = 0, tCtl = 0, tTach = 0, tHist = 0, tLed = 0;
  uint32_t now = millis();
  server.handleClient();
  ArduinoOTA.handle();
  netLoop();

  if (now - tSens >= 200) { tSens = now; readSensor(); }
  if (now - tCtl >= 250) { float dt = (now - tCtl) / 1000.0f; if (dt > 1) dt = 0.25f; tCtl = now; control(dt); }
  if (now - tTach >= 1000) { tTach = now; tachTick(); }
  if (now - tHist >= 5000) { tHist = now; histPush(); }
  if (now - tLed >= 25) { float dt = (now - tLed) / 1000.0f; if (dt > 0.2f) dt = 0.025f; tLed = now; ledFrame(dt); }

  if (cfgDirty && now - cfgDirtyAt > 4000) cfgSave();
  if (rebootAt && (int32_t)(now - rebootAt) > 0) { if (cfgDirty) cfgSave(); delay(50); ESP.restart(); }
}
