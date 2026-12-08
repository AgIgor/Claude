// Lê setas, faróis, luzes de aviso, velocidade, rotação, boia, temperatura e bateria
// e manda uma linha JSON pelo USB a cada 50 ms. Recebe comandos do app na mesma serial:
//   {"cmd":"zerar_trip"}   {"cmd":"odo","valor":128452.3}
#include <Arduino.h>
#include <Preferences.h>
#include "config.h"
#if MODO_WEB
#include <WiFi.h>
#include <WebServer.h>
#include <ESPmDNS.h>
#include "web_pagina.h"
#endif

struct Entrada { const char *chave; int pino; bool estado; bool bruto; uint32_t desde; };
static Entrada entradas[] = {
  {"seta_e", PINO_SETA_E}, {"seta_d", PINO_SETA_D}, {"lanterna", PINO_LANTERNA}, {"farol", PINO_FAROL},
  {"alto", PINO_ALTO}, {"neblina", PINO_NEBLINA}, {"freio", PINO_FREIO}, {"oleo", PINO_OLEO},
  {"bateria", PINO_BATERIA}, {"motor", PINO_MOTOR}, {"abs", PINO_ABS}, {"cinto", PINO_CINTO}, {"porta", PINO_PORTA},
};
static const int N_ENTRADAS = sizeof(entradas) / sizeof(entradas[0]);

// ---------- pulsos (velocidade e rotação) ----------
struct Pulso { volatile uint32_t total; volatile uint32_t ultimo; volatile uint32_t periodo; };
static Pulso pVel, pRpm;
static void IRAM_ATTR isrVel() { uint32_t t = micros(); pVel.periodo = t - pVel.ultimo; pVel.ultimo = t; pVel.total++; }
static void IRAM_ATTR isrRpm() { uint32_t t = micros(); pRpm.periodo = t - pRpm.ultimo; pRpm.ultimo = t; pRpm.total++; }

// frequência em Hz pela média dos pulsos na janela; zera se parou de pulsar
static float frequencia(Pulso &p, uint32_t &totalAnt, uint32_t &tAnt) {
  uint32_t agora = micros();
  noInterrupts(); uint32_t total = p.total, ultimo = p.ultimo, periodo = p.periodo; interrupts();
  float f = 0;
  if (agora - ultimo > 1000000UL) f = 0;                       // 1 s sem pulso = parado
  else if (total - totalAnt >= 3) f = (total - totalAnt) * 1e6f / (agora - tAnt);
  else if (periodo > 0) f = 1e6f / periodo;                    // pulsos lentos: usa o último período
  if (total - totalAnt >= 3 || f == 0) { totalAnt = total; tAnt = agora; }
  return f;
}

// ---------- odômetro guardado na flash ----------
static Preferences pref;
static double odo = 0, trip = 0;
static uint32_t pulsosOdo = 0;
static double odoGravado = 0;

static float lerMv(int pino) {
  if (pino < 0) return NAN;
  uint32_t s = 0;
  for (int i = 0; i < 8; i++) s += analogReadMilliVolts(pino);
  return s / 8.0f;
}
static float interpola(float x, float x0, float y0, float x1, float y1) { return y0 + (x - x0) * (y1 - y0) / (x1 - x0); }

static void tratarComando(const String &l) {
  if (l.indexOf("zerar_trip") >= 0) { trip = 0; pref.putDouble("trip", 0); }
  int i = l.indexOf("\"valor\"");
  if (l.indexOf("\"odo\"") >= 0 && i >= 0) {
    odo = l.substring(l.indexOf(':', i) + 1).toDouble(); pref.putDouble("odo", odo); odoGravado = odo;
  }
}

#if MODO_WEB
// ---------- modo WEB: valores escolhidos na página ----------
static WebServer servidor(80);
static float wVel = 0, wRpm = 850, wComb = 55, wTemp = 88, wTensao = 14.1f, wExt = 26;
static String wSeta = "nao";
static bool wAuto = false;
static bool wLuz[N_ENTRADAS];
static float vNow = 0, rpmNow = 0;

static void estadoJson() {
  String j = "{";
  j += "\"vel\":" + String(wAuto ? vNow : wVel, 0) + ",\"rpm\":" + String(wAuto ? rpmNow : wRpm, 0);
  j += ",\"comb\":" + String(wComb, 0) + ",\"temp\":" + String(wTemp, 0) + ",\"tensao\":" + String(wTensao, 1);
  j += ",\"ext\":" + String(wExt, 0) + ",\"seta\":\"" + wSeta + "\",\"auto\":" + (wAuto ? 1 : 0);
  j += ",\"odo\":" + String(odo, 1) + ",\"trip\":" + String(trip, 1);
  for (int i = 2; i < N_ENTRADAS; i++) j += String(",\"") + entradas[i].chave + "\":" + (wLuz[i] ? 1 : 0);
  j += "}";
  servidor.sendHeader("Cache-Control", "no-store");
  servidor.send(200, "application/json", j);
}

static void webIniciar() {
  WiFi.mode(strlen(WIFI_REDE) ? WIFI_AP_STA : WIFI_AP);
  WiFi.softAP(WEB_REDE, WEB_SENHA);
  if (strlen(WIFI_REDE)) WiFi.begin(WIFI_REDE, WIFI_SENHA);
  MDNS.begin("painel");
  wLuz[3] = true;  // farol baixo
  servidor.on("/", [] { servidor.send_P(200, "text/html; charset=utf-8", PAGINA); });
  servidor.on("/e", estadoJson);
  servidor.on("/s", [] {
    for (int a = 0; a < servidor.args(); a++) {
      String k = servidor.argName(a), v = servidor.arg(a);
      if (k == "vel") wVel = v.toFloat(); else if (k == "rpm") wRpm = v.toFloat();
      else if (k == "comb") wComb = v.toFloat(); else if (k == "temp") wTemp = v.toFloat();
      else if (k == "tensao") wTensao = v.toFloat(); else if (k == "ext") wExt = v.toFloat();
      else if (k == "seta") wSeta = v; else if (k == "auto") wAuto = v.toInt() != 0;
      else if (k == "zerar") trip = 0;
      else for (int i = 2; i < N_ENTRADAS; i++) if (k == entradas[i].chave) wLuz[i] = v.toInt() != 0;
    }
    estadoJson();
  });
  servidor.begin();
}
#endif

void setup() {
  Serial.begin(115200);
#if defined(PLACA_C3)
  Serial.setTxTimeoutMs(0);   // sem app conectado, não trava esperando o USB
#endif
#if MODO_WEB
  pref.begin("painel", true);
  odo = pref.getDouble("odo", 0); trip = pref.getDouble("trip", 0);
  pref.end();
  webIniciar();
  return;   // no modo WEB não lê entradas nem grava o odômetro na flash
#endif
  for (auto &e : entradas) if (e.pino >= 0) pinMode(e.pino, INPUT_PULLUP);
  if (PINO_VEL >= 0) { pinMode(PINO_VEL, INPUT_PULLUP); attachInterrupt(PINO_VEL, isrVel, FALLING); }
  if (PINO_RPM >= 0) { pinMode(PINO_RPM, INPUT_PULLUP); attachInterrupt(PINO_RPM, isrRpm, FALLING); }
  analogSetAttenuation(ADC_11db);
  pref.begin("painel", false);
  odo = odoGravado = pref.getDouble("odo", 0);
  trip = pref.getDouble("trip", 0);
}

static uint32_t velTot, velT, rpmTot, rpmT, proxEnvio;
static String cmd;

void loop() {
  uint32_t ms = millis();
#if MODO_WEB
  servidor.handleClient();
#endif

  // entradas digitais com filtro de 15 ms
  for (auto &e : entradas) {
    if (e.pino < 0) continue;
    bool b = digitalRead(e.pino) == LOW;
    if (b != e.bruto) { e.bruto = b; e.desde = ms; }
    else if (b != e.estado && ms - e.desde >= 15) e.estado = b;
  }

  // comandos vindos do app
  while (Serial.available()) {
    char c = Serial.read();
    if (c == '\n') { tratarComando(cmd); cmd = ""; }
    else if (cmd.length() < 200) cmd += c;
  }

  if ((int32_t)(ms - proxEnvio) < 0) return;
  proxEnvio = ms + INTERVALO_ENVIO_MS;

  float vel = PINO_VEL >= 0 ? frequencia(pVel, velTot, velT) * 3600.0f / PULSOS_POR_KM : NAN;
  float rpm = PINO_RPM >= 0 ? frequencia(pRpm, rpmTot, rpmT) * 60.0f / PULSOS_POR_VOLTA : NAN;

  // distância pelos pulsos do VSS; grava a cada 100 m
  noInterrupts(); uint32_t tot = pVel.total; interrupts();
  if (tot != pulsosOdo) {
    double km = (tot - pulsosOdo) / PULSOS_POR_KM;
    pulsosOdo = tot; odo += km; trip += km;
    if (odo - odoGravado >= 0.1) { pref.putDouble("odo", odo); pref.putDouble("trip", trip); odoGravado = odo; }
  }

  float comb = NAN, temp = NAN, tensao = NAN;
  float mv = lerMv(PINO_COMB);
  if (!isnan(mv)) comb = constrain(interpola(mv, COMB_VAZIO_MV, 0, COMB_CHEIO_MV, 100), 0, 100);
  mv = lerMv(PINO_TEMP);
  if (!isnan(mv)) temp = interpola(mv, TEMP_FRIO_MV, TEMP_FRIO_C, TEMP_QUENTE_MV, TEMP_QUENTE_C);
  mv = lerMv(PINO_TENSAO);
  if (!isnan(mv)) tensao = mv * TENSAO_FATOR / 1000.0f;

#if MODO_TESTE
  // sinais simulados: valida cabo, app e painel na bancada
  float t = ms / 1000.0f;
  vel = 60 + 50 * sinf(t / 6); rpm = 900 + vel * 35; comb = 55; temp = 88; tensao = 13.9f;
  bool pisca = (ms / 380) % 2 == 0;
  entradas[0].estado = pisca && fmodf(t, 20) < 6;            // seta esquerda
  entradas[1].estado = pisca && fmodf(t, 20) >= 10 && fmodf(t, 20) < 16;
  entradas[3].estado = true;                                  // farol baixo
  entradas[7].estado = fmodf(t, 30) < 3;                      // óleo pisca no começo do ciclo
  odo += vel / 3600.0f * INTERVALO_ENVIO_MS / 1000.0f; trip = odo - (int)odo + 12;
#endif

#if MODO_WEB
  {
    float t = ms / 1000.0f;
    if (wAuto) {  // passeio: acelera e freia sozinho
      vNow = fmaxf(0, 55 + 55 * sinf(t / 7)); rpmNow = vNow < 1 ? 850 : 1000 + vNow * 32;
    }
    vel = wAuto ? vNow : wVel; rpm = wAuto ? rpmNow : wRpm;
    comb = wComb; temp = wTemp; tensao = wTensao;
    bool pisca = (ms / 380) % 2 == 0;
    for (int i = 2; i < N_ENTRADAS; i++) entradas[i].estado = wLuz[i];
    entradas[0].estado = pisca && (wSeta == "e" || wSeta == "alerta");
    entradas[1].estado = pisca && (wSeta == "d" || wSeta == "alerta");
    double km = vel / 3600.0 * INTERVALO_ENVIO_MS / 1000.0;
    odo += km; trip += km;
  }
#endif

  char buf[512];
  int n = snprintf(buf, sizeof buf, "{");
  for (auto &e : entradas)
    if (e.pino >= 0 || MODO_TESTE || MODO_WEB) n += snprintf(buf + n, sizeof buf - n, "\"%s\":%d,", e.chave, e.estado ? 1 : 0);
  if (!isnan(vel)) n += snprintf(buf + n, sizeof buf - n, "\"vel\":%.0f,", vel);
  if (!isnan(rpm)) n += snprintf(buf + n, sizeof buf - n, "\"rpm\":%.0f,", rpm);
  if (!isnan(comb)) n += snprintf(buf + n, sizeof buf - n, "\"comb\":%.0f,", comb);
  if (!isnan(temp)) n += snprintf(buf + n, sizeof buf - n, "\"temp\":%.0f,", temp);
  if (!isnan(tensao)) n += snprintf(buf + n, sizeof buf - n, "\"tensao\":%.1f,", tensao);
#if MODO_WEB
  n += snprintf(buf + n, sizeof buf - n, "\"ext\":%.0f,", wExt);
#endif
  n += snprintf(buf + n, sizeof buf - n, "\"odo\":%.1f,\"trip\":%.1f}\n", odo, trip);
  Serial.write((const uint8_t *)buf, n);
}
