// Refrigerador IOT — controle frost free (diagrama W10345908) com ESP32-C3 Super Mini.
// Substitui a placa F: compressor, resistência de degelo, ventilador do freezer e damper,
// com 3 NTCs (evaporador, freezer, refrigerador) e detector de porta.
#include <Arduino.h>
#include <WiFi.h>
#include <WebServer.h>
#include <DNSServer.h>
#include <ESPmDNS.h>
#include <Preferences.h>
#include <Update.h>
#include "pagina.h"

#define VERSAO "1.0.1"

// ---------------- pinos (ESP32-C3 Super Mini) ----------------
const int P_NTC[3] = {0, 1, 3};   // evaporador (H), freezer (I), refrigerador (J) — ADC1
const int P_COMP = 5;             // relé compressor
const int P_RES = 6;              // relé resistência de degelo
const int P_VENT = 7;             // relé ventilador do freezer
const int P_DAMPER = 10;          // relé do pulso do damper
const int P_PORTA = 20;           // entrada do detector de porta (optoacoplador)
const int P_LED = 8;              // LED da placa (acende em LOW)

// ---------------- parâmetros ----------------
// X(nome, padrão, mínimo, máximo). Tempos em minutos salvo indicação.
#define CAMPOS(X) \
  X(setF, -18, -30, -8)     X(difF, 3, 1, 8) \
  X(setR, 4, 0, 10)         X(difR, 2, 1, 6) \
  X(minDesl, 5, 2, 15)      X(minLig, 2, 1, 15)   X(espLig, 3, 0, 10) \
  X(emLig, 20, 5, 60)       X(emDesl, 20, 5, 60) \
  X(degInt, 8, 4, 24)       X(degFim, 12, 5, 25)  X(degExtra, 3, 0, 20) \
  X(degMax, 45, 15, 90)     X(gotej, 6, 0, 20) \
  X(ventEvap, -5, -20, 5)   X(ventAtr, 5, 0, 15)  X(ventPorta, 1, 0, 1) \
  X(portaUsa, 1, 0, 1)      X(portaLow, 1, 0, 1)  X(portaAlm, 2, 0, 30) \
  X(dmpPulso, 1.5, 0.2, 20) X(releHigh, 1, 0, 1) \
  X(r25, 2700, 500, 100000) X(beta, 3950, 2000, 6000) X(rFixo, 5100, 500, 100000) \
  X(ofsE, 0, -10, 10)       X(ofsF, 0, -10, 10)   X(ofsR, 0, -10, 10)

#define X(n, d, a, b) C_##n,
enum : uint8_t { CAMPOS(X) C_N };
#undef X
struct Campo { const char *id; float def, mn, mx; };
#define X(n, d, a, b) {#n, d, a, b},
const Campo CAMPO[C_N] = { CAMPOS(X) };
#undef X
float cfg[C_N];
#define CF(n) cfg[C_##n]

Preferences prefs;
WebServer srv(80);
DNSServer dns;

// ---------------- estado ----------------
enum Modo : uint8_t { INICIO, NORMAL, DEGELO, GOTEJ, TESTE };
const char *NOME_MODO[] = {"inicio", "normal", "degelo", "gotejamento", "teste"};
Modo modo = INICIO;
uint32_t tModo = 0;           // segundo em que entrou no modo

struct Sensor { float mv = 0; float t = NAN; bool ok = false; bool ini = false; };
Sensor sens[3];               // 0 evaporador, 1 freezer, 2 refrigerador

bool comp = false, res = false, vent = false;
uint32_t tComp = 0;           // segundo da última mudança do compressor
uint32_t compAcum = 0;        // segundos de compressor desde o último degelo
bool demF = false, demR = false;
bool posDeg = false;          // ventilador esperando o evaporador esfriar após degelo
uint32_t tPosDeg = 0;
bool pedirDegelo = false, pararDegelo = false;
uint32_t tDegAtingiu = 0;
float degTmax = NAN;

bool tsComp = false, tsRes = false, tsVent = false;   // saídas no modo teste

bool damperAberto = false, damperQuer = false, damperPulsando = false;
uint32_t damperAte = 0, damperFim = 0;

volatile uint32_t portaUlt = 0;
bool porta = false;
uint32_t tPortaAbriu = 0;
uint32_t tQuente = 0;

enum { A_PORTA = 1, A_SENS_E = 2, A_SENS_F = 4, A_SENS_R = 8, A_QUENTE = 16, A_DEG_MAX = 32 };
uint8_t alarmes = 0;

struct RegDegelo { uint32_t inicio; uint16_t dur; int16_t tmax; uint8_t motivo; };
// motivo: 0 temperatura, 1 tempo máximo, 2 interrompido, 3 sem sensor
const int N_DEG = 10;
RegDegelo degs[N_DEG];
int nDeg = 0;

struct Amostra { int16_t t[3]; uint8_t b; };
const int N_HIST = 1440;      // 24 h, uma por minuto
Amostra hist[N_HIST];
int histIni = 0, histN = 0;

bool apAtivo = false, apSo = false;
String wifiNome = "refrigerador";
uint32_t tStaCaiu = 0, tStaOk = 0;

static inline uint32_t seg() { return millis() / 1000; }

// ---------------- configuração ----------------
void carregarCfg() {
  prefs.begin("cfg", true);
  for (int i = 0; i < C_N; i++) cfg[i] = prefs.getFloat(CAMPO[i].id, CAMPO[i].def);
  prefs.end();
  prefs.begin("est", true);
  compAcum = prefs.getUInt("acum", 0);
  prefs.end();
}

void salvarAcum() {
  prefs.begin("est", false);
  prefs.putUInt("acum", compAcum);
  prefs.end();
}

// ---------------- entradas ----------------
void IRAM_ATTR isrPorta() {
  int ativo = CF(portaLow) > 0.5f ? LOW : HIGH;
  if (digitalRead(P_PORTA) == ativo) portaUlt = millis();
}

bool lerPorta() {
  if (CF(portaUsa) < 0.5f) return false;
  int ativo = CF(portaLow) > 0.5f ? LOW : HIGH;
  // o detector AC pulsa a 60 Hz: considera aberta se viu o nível ativo nos últimos 40 ms
  return digitalRead(P_PORTA) == ativo || millis() - portaUlt < 40;
}

void lerSensores() {
  for (int i = 0; i < 3; i++) {
    uint32_t s = 0;
    for (int k = 0; k < 16; k++) s += analogReadMilliVolts(P_NTC[i]);
    float mv = s / 16.0f;
    Sensor &se = sens[i];
    se.mv = se.ini ? se.mv * 0.7f + mv * 0.3f : mv;
    se.ini = true;
    // NTC entre 3,3 V e o pino; rFixo entre o pino e o GND
    float t = NAN;
    if (se.mv > 5 && se.mv < 3295) {
      float r = CF(rFixo) * (3300.0f - se.mv) / se.mv;
      t = 1.0f / (1.0f / 298.15f + logf(r / CF(r25)) / CF(beta)) - 273.15f + cfg[C_ofsE + i];
    }
    se.ok = !isnan(t) && t > -50 && t < 80;
    se.t = se.ok ? t : NAN;
  }
}

// ---------------- saídas ----------------
void saida(int p, bool on) {
  bool alto = CF(releHigh) > 0.5f;
  digitalWrite(p, on == alto ? HIGH : LOW);
}

void setComp(bool v) {
  if (v != comp) { comp = v; tComp = seg(); }
}

void aplicar() {
  if (res) setComp(false);            // nunca compressor e resistência juntos
  saida(P_COMP, comp);
  saida(P_RES, res);
  saida(P_VENT, vent);
  saida(P_DAMPER, damperPulsando);
}

void desligarTudo() {
  setComp(false); res = vent = false; damperPulsando = false;
  aplicar();
}

void damperTick() {
  uint32_t ms = millis();
  if (damperPulsando) {
    if ((int32_t)(ms - damperAte) >= 0) {
      damperPulsando = false;
      damperAberto = !damperAberto;   // cada pulso leva o came à próxima posição
      damperFim = ms;
      saida(P_DAMPER, false);
    }
    return;
  }
  // espera o motor terminar o curso antes de outro pulso
  if (damperQuer != damperAberto && ms - damperFim > 15000) {
    damperPulsando = true;
    damperAte = ms + (uint32_t)(CF(dmpPulso) * 1000);
    saida(P_DAMPER, true);
  }
}

// ---------------- controle ----------------
void mudarModo(Modo m) {
  modo = m;
  tModo = seg();
  Serial.printf("[%lu] modo %s\n", (unsigned long)tModo, NOME_MODO[m]);
}

void registrarDegelo(uint8_t motivo) {
  if (nDeg == N_DEG) { memmove(degs, degs + 1, sizeof(RegDegelo) * (N_DEG - 1)); nDeg--; }
  RegDegelo &r = degs[nDeg++];
  r.inicio = tModo;
  r.dur = seg() - tModo;
  r.tmax = isnan(degTmax) ? INT16_MIN : (int16_t)lroundf(degTmax * 10);
  r.motivo = motivo;
  if (motivo == 1) alarmes |= A_DEG_MAX; else if (motivo == 0) alarmes &= ~A_DEG_MAX;
}

void histerese(bool &dem, float t, float set, float dif) {
  if (t >= set + dif / 2) dem = true;
  else if (t <= set - dif / 2) dem = false;
}

void controle() {
  uint32_t s = seg();
  float te = sens[0].t, tf = sens[1].t, tr = sens[2].t;
  bool eOk = sens[0].ok, fOk = sens[1].ok, rOk = sens[2].ok;
  uint32_t noModo = s - tModo, naComp = s - tComp;

  bool p = lerPorta();
  if (p && !porta) tPortaAbriu = s;
  porta = p;

  if (comp) {
    compAcum++;
    if (compAcum % 900 == 0) salvarAcum();
  }

  switch (modo) {
    case INICIO:
      setComp(false); res = vent = false;
      if (noModo >= CF(espLig) * 60) mudarModo(NORMAL);
      break;

    case NORMAL: {
      res = false;
      if (fOk) histerese(demF, tf, CF(setF), CF(difF));
      if (rOk) histerese(demR, tr, CF(setR), CF(difR));
      damperQuer = rOk ? demR : true;    // sem sensor do refrigerador: damper aberto

      bool quer;
      if (fOk) quer = demF || (rOk && demR);
      else quer = comp ? naComp < CF(emLig) * 60 : naComp >= CF(emDesl) * 60;   // ciclo de emergência

      if (quer && !comp && naComp >= CF(minDesl) * 60) setComp(true);
      else if (!quer && comp && naComp >= CF(minLig) * 60) setComp(false);

      if ((compAcum >= CF(degInt) * 3600 || pedirDegelo) && (!comp || naComp >= CF(minLig) * 60)) {
        pedirDegelo = pararDegelo = false;
        setComp(false); vent = false;
        tDegAtingiu = 0; degTmax = te;
        mudarModo(DEGELO);
        break;
      }

      bool v = comp;
      if (posDeg) {
        if (comp && tPosDeg == 0) tPosDeg = s;
        if (tPosDeg && (!eOk || te <= CF(ventEvap) || s - tPosDeg >= CF(ventAtr) * 60)) posDeg = false;
        else v = false;
      }
      if (porta && CF(ventPorta) > 0.5f) v = false;
      vent = v;
      break;
    }

    case DEGELO: {
      setComp(false); vent = false; res = true;
      damperQuer = false;
      if (eOk && (isnan(degTmax) || te > degTmax)) degTmax = te;
      int motivo = -1;
      if (eOk && te >= CF(degFim)) {
        if (!tDegAtingiu) tDegAtingiu = s;
        if (s - tDegAtingiu >= CF(degExtra) * 60) motivo = 0;
      }
      if (noModo >= CF(degMax) * 60) motivo = eOk ? 1 : 3;
      if (pararDegelo) motivo = 2;
      if (motivo >= 0) {
        res = false;
        pararDegelo = false;
        registrarDegelo(motivo);
        compAcum = 0; salvarAcum();
        mudarModo(GOTEJ);
      }
      break;
    }

    case GOTEJ:
      setComp(false); res = vent = false;
      if (noModo >= CF(gotej) * 60 || pararDegelo) {
        pararDegelo = false;
        posDeg = true; tPosDeg = 0;
        mudarModo(NORMAL);
      }
      break;

    case TESTE:
      if (tsRes) tsComp = false;
      if (tsComp && !comp && naComp < CF(minDesl) * 60) tsComp = false;   // protege o compressor
      setComp(tsComp); res = tsRes; vent = tsVent;
      if (noModo >= 600) {                 // volta sozinho após 10 min
        tsComp = tsRes = tsVent = false;
        res = vent = false;
        mudarModo(NORMAL);
      }
      break;
  }
  aplicar();

  // alarmes
  uint8_t a = alarmes & A_DEG_MAX;
  if (porta && CF(portaAlm) > 0 && s - tPortaAbriu >= CF(portaAlm) * 60) a |= A_PORTA;
  if (!eOk) a |= A_SENS_E;
  if (!fOk) a |= A_SENS_F;
  if (!rOk) a |= A_SENS_R;
  if (fOk && tf > CF(setF) + 10 && modo == NORMAL) { if (!tQuente) tQuente = s; }
  else tQuente = 0;
  if (tQuente && s - tQuente >= 3600) a |= A_QUENTE;
  alarmes = a;
}

void gravarHist() {
  Amostra am;
  for (int i = 0; i < 3; i++) am.t[i] = sens[i].ok ? (int16_t)lroundf(sens[i].t * 10) : INT16_MIN;
  am.b = comp | res << 1 | vent << 2 | damperAberto << 3 | porta << 4 | (modo == DEGELO || modo == GOTEJ) << 5;
  int idx = (histIni + histN) % N_HIST;
  hist[idx] = am;
  if (histN < N_HIST) histN++; else histIni = (histIni + 1) % N_HIST;
}

// ---------------- Wi-Fi ----------------
void abrirAP() {
  if (apAtivo) return;
  WiFi.mode(apSo ? WIFI_AP : WIFI_AP_STA);
  WiFi.softAP("Refrigerador-Setup", "geladeira");
  WiFi.setTxPower(WIFI_POWER_8_5dBm);   // o C3 Super Mini só mostra o AP com potência baixa
  dns.start(53, "*", WiFi.softAPIP());
  apAtivo = true;
  Serial.printf("AP Refrigerador-Setup em %s\n", WiFi.softAPIP().toString().c_str());
}

void fecharAP() {
  if (!apAtivo) return;
  dns.stop();
  WiFi.softAPdisconnect(true);
  WiFi.mode(WIFI_STA);
  apAtivo = false;
}

void iniciarWifi() {
  WiFi.persistent(false);
  prefs.begin("wifi", true);
  String ssid = prefs.getString("ssid", "");
  String senha = prefs.getString("senha", "");
  apSo = prefs.getBool("apSo", false);
  wifiNome = prefs.getString("nome", "refrigerador");
  prefs.end();

  WiFi.setHostname(wifiNome.c_str());
  if (ssid.isEmpty() || apSo) { abrirAP(); return; }

  WiFi.mode(WIFI_STA);
  WiFi.setAutoReconnect(true);
  WiFi.begin(ssid.c_str(), senha.c_str());
  WiFi.setTxPower(WIFI_POWER_8_5dBm);
  for (int i = 0; i < 60 && WiFi.status() != WL_CONNECTED; i++) delay(250);
  if (WiFi.status() == WL_CONNECTED) {
    tStaOk = seg();
    Serial.printf("Wi-Fi %s, IP %s\n", ssid.c_str(), WiFi.localIP().toString().c_str());
  } else {
    abrirAP();
  }
}

void vigiarWifi() {
  if (apSo) return;
  uint32_t s = seg();
  bool ok = WiFi.status() == WL_CONNECTED;
  if (ok) {
    tStaCaiu = 0;
    if (!tStaOk) tStaOk = s;
    if (apAtivo && s - tStaOk > 60) fecharAP();   // rede voltou: fecha o AP de socorro
  } else {
    tStaOk = 0;
    if (!tStaCaiu) tStaCaiu = s;
    if (!apAtivo && s - tStaCaiu > 60) abrirAP();
  }
}

// ---------------- web ----------------
void addNum(String &j, const char *nome, float v, int dec = 1) {
  j += '"'; j += nome; j += "\":";
  if (isnan(v)) j += "null"; else j += String(v, dec);
  j += ',';
}

void addInt(String &j, const char *nome, long v) {
  j += '"'; j += nome; j += "\":"; j += v; j += ',';
}

String jsonEstado() {
  uint32_t s = seg();
  String j;
  j.reserve(1200);
  j = "{\"versao\":\"" VERSAO "\",";
  addInt(j, "up", s);
  j += "\"modo\":\""; j += NOME_MODO[modo]; j += "\",";
  addInt(j, "noModo", s - tModo);
  j += "\"t\":[";
  for (int i = 0; i < 3; i++) { j += isnan(sens[i].t) ? String("null") : String(sens[i].t, 1); if (i < 2) j += ','; }
  j += "],\"mv\":[";
  for (int i = 0; i < 3; i++) { j += String(sens[i].mv, 0); if (i < 2) j += ','; }
  j += "],";
  addInt(j, "comp", comp); addInt(j, "res", res); addInt(j, "vent", vent);
  addInt(j, "damper", damperAberto); addInt(j, "damperQuer", damperQuer); addInt(j, "damperPulso", damperPulsando);
  addInt(j, "porta", porta); addInt(j, "portaSeg", porta ? s - tPortaAbriu : 0);
  addInt(j, "naComp", s - tComp);
  addInt(j, "compAcum", compAcum);
  addInt(j, "posDeg", posDeg);
  addInt(j, "alarmes", alarmes);
  addInt(j, "rssi", WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : 0);
  j += "\"ip\":\""; j += WiFi.status() == WL_CONNECTED ? WiFi.localIP().toString() : String(""); j += "\",";
  j += "\"apIp\":\""; j += apAtivo ? WiFi.softAPIP().toString() : String(""); j += "\",";
  addInt(j, "heap", ESP.getFreeHeap());
  j += "\"degelos\":[";
  for (int i = 0; i < nDeg; i++) {
    const RegDegelo &r = degs[i];
    j += '['; j += r.inicio; j += ','; j += r.dur; j += ',';
    j += r.tmax == INT16_MIN ? String("null") : String(r.tmax / 10.0f, 1);
    j += ','; j += r.motivo; j += ']';
    if (i < nDeg - 1) j += ',';
  }
  j += "]}";
  return j;
}

String jsonCfg() {
  String j = "{";
  for (int i = 0; i < C_N; i++) addNum(j, CAMPO[i].id, cfg[i], 2);
  j.setCharAt(j.length() - 1, '}');
  return j;
}

void enviarHist() {
  srv.setContentLength(CONTENT_LENGTH_UNKNOWN);
  srv.send(200, "application/json", "");
  srv.sendContent("{\"intervalo\":60,\"d\":[");
  String bloco;
  bloco.reserve(1600);
  for (int k = 0; k < histN; k++) {
    const Amostra &a = hist[(histIni + k) % N_HIST];
    bloco += '[';
    for (int i = 0; i < 3; i++) { bloco += a.t[i] == INT16_MIN ? String("null") : String(a.t[i]); bloco += ','; }
    bloco += a.b; bloco += ']';
    if (k < histN - 1) bloco += ',';
    if (bloco.length() > 1400) { srv.sendContent(bloco); bloco = ""; }
  }
  bloco += "]}";
  srv.sendContent(bloco);
  srv.sendContent("");
}

void responder(bool ok, const String &msg) {
  srv.send(ok ? 200 : 400, "text/plain; charset=utf-8", msg);
}

void tratarCmd() {
  String a = srv.arg("a");
  if (a == "degelo") {
    if (modo != NORMAL) return responder(false, "O degelo só começa no modo normal");
    pedirDegelo = true;
    return responder(true, "Degelo pedido (começa quando o compressor cumprir o tempo mínimo ligado)");
  }
  if (a == "parar") {
    if (modo != DEGELO && modo != GOTEJ) return responder(false, "Não há degelo em andamento");
    pararDegelo = true;
    return responder(true, "Degelo interrompido");
  }
  if (a == "teste") {
    tsComp = comp; tsRes = false; tsVent = vent;
    res = false;
    mudarModo(TESTE);
    return responder(true, "Modo teste (volta ao normal em 10 min)");
  }
  if (a == "normal") {
    if (modo != TESTE) return responder(false, "Não está em teste");
    tsComp = tsRes = tsVent = false;
    res = vent = false;
    mudarModo(NORMAL);
    return responder(true, "Controle normal");
  }
  if (a == "saida") {
    if (modo != TESTE) return responder(false, "Entre no modo teste antes");
    String n = srv.arg("n");
    bool v = srv.arg("v") == "1";
    tModo = seg();   // cada comando renova os 10 min
    if (n == "comp") {
      if (v && tsRes) return responder(false, "Desligue a resistência antes");
      if (v && !comp && seg() - tComp < CF(minDesl) * 60)
        return responder(false, "Compressor desligado há pouco: aguarde " + String((uint32_t)(CF(minDesl) * 60) - (seg() - tComp)) + " s");
      tsComp = v;
    } else if (n == "res") {
      if (v && (tsComp || comp)) return responder(false, "Desligue o compressor antes");
      tsRes = v;
    } else if (n == "vent") {
      tsVent = v;
    } else if (n == "damper") {
      damperQuer = v;
    } else return responder(false, "Saída desconhecida");
    return responder(true, "ok");
  }
  if (a == "inverterDamper") {
    damperAberto = !damperAberto;
    damperQuer = damperAberto;
    return responder(true, "Posição registrada do damper invertida");
  }
  if (a == "zerarAcum") {
    compAcum = 0; salvarAcum();
    return responder(true, "Contador de degelo zerado");
  }
  if (a == "reiniciar") {
    responder(true, "Reiniciando");
    desligarTudo();
    delay(300);
    ESP.restart();
  }
  responder(false, "Comando desconhecido");
}

void tratarCfg() {
  prefs.begin("cfg", false);
  for (int i = 0; i < C_N; i++) {
    if (!srv.hasArg(CAMPO[i].id)) continue;
    String txt = srv.arg(CAMPO[i].id);
    txt.replace(',', '.');
    float v = constrain(txt.toFloat(), CAMPO[i].mn, CAMPO[i].mx);
    if (v != cfg[i]) { cfg[i] = v; prefs.putFloat(CAMPO[i].id, v); }
  }
  prefs.end();
  srv.send(200, "application/json", jsonCfg());
}

void tratarWifi() {
  if (srv.method() == HTTP_GET) {
    prefs.begin("wifi", true);
    String j = "{\"ssid\":\"" + prefs.getString("ssid", "") + "\",\"apSo\":" + (prefs.getBool("apSo", false) ? "1" : "0") +
               ",\"nome\":\"" + prefs.getString("nome", "refrigerador") + "\"}";
    prefs.end();
    srv.send(200, "application/json", j);
    return;
  }
  prefs.begin("wifi", false);
  prefs.putString("ssid", srv.arg("ssid"));
  if (srv.arg("senha").length()) prefs.putString("senha", srv.arg("senha"));
  prefs.putBool("apSo", srv.arg("apSo") == "1");
  String nome = srv.arg("nome");
  nome.trim();
  if (nome.length()) prefs.putString("nome", nome);
  prefs.end();
  responder(true, "Salvo. Reiniciando para conectar...");
  delay(500);
  desligarTudo();
  ESP.restart();
}

bool otaOk = false;
String otaErro;

void iniciarWeb() {
  srv.on("/", HTTP_GET, [] {
    srv.sendHeader("Content-Encoding", "gzip");
    srv.send_P(200, "text/html; charset=utf-8", (const char *)PAGINA, PAGINA_LEN);
  });
  srv.on("/estado", HTTP_GET, [] { srv.send(200, "application/json", jsonEstado()); });
  srv.on("/hist", HTTP_GET, enviarHist);
  srv.on("/cfg", HTTP_GET, [] { srv.send(200, "application/json", jsonCfg()); });
  srv.on("/cfg", HTTP_POST, tratarCfg);
  srv.on("/cmd", HTTP_POST, tratarCmd);
  srv.on("/wifi", tratarWifi);
  srv.on("/redes", HTTP_GET, [] {
    int n = WiFi.scanNetworks();
    String j = "[";
    for (int i = 0; i < n; i++) {
      if (i) j += ',';
      String ssid = WiFi.SSID(i);
      ssid.replace("\\", "\\\\");
      ssid.replace("\"", "\\\"");
      j += "[\"" + ssid + "\"," + WiFi.RSSI(i) + "]";
    }
    j += "]";
    WiFi.scanDelete();
    srv.send(200, "application/json", j);
  });
  // página reserva de atualização, independente da página principal
  srv.on("/update", HTTP_GET, [] {
    srv.send(200, "text/html; charset=utf-8", F(
      "<!DOCTYPE html><meta name=viewport content='width=device-width'><title>Atualizar</title>"
      "<body style='font:16px system-ui;background:#0f1419;color:#e6edf3;padding:20px'>"
      "<h2>Refrigerador " VERSAO " &mdash; atualizar firmware</h2>"
      "<input type=file id=f accept=.bin> <button onclick=env()>Enviar</button>"
      "<p><progress id=p max=100 value=0 style='width:100%'></progress></p><p id=m></p>"
      "<script>function env(){var a=f.files[0];if(!a)return;var d=new FormData();d.append('firmware',a);"
      "var x=new XMLHttpRequest();x.upload.onprogress=function(e){p.value=e.loaded*100/e.total};"
      "x.onload=function(){m.textContent=x.responseText;if(x.status==200)setTimeout(function(){location='/'},15000)};"
      "x.onerror=function(){m.textContent='Falha no envio'};x.open('POST','/update');x.send(d)}</script>"));
  });
  srv.on("/update", HTTP_POST,
    [] {
      bool ok = otaOk && !Update.hasError();
      responder(ok, ok ? "Firmware gravado. Reiniciando..." : "Falha: " + otaErro);
      if (ok) { delay(500); ESP.restart(); }
    },
    [] {
      HTTPUpload &u = srv.upload();
      if (u.status == UPLOAD_FILE_START) {
        otaOk = true; otaErro = "";
        desligarTudo();
        Serial.printf("OTA: %s\n", u.filename.c_str());
        if (!Update.begin(UPDATE_SIZE_UNKNOWN)) { otaOk = false; otaErro = Update.errorString(); }
      } else if (u.status == UPLOAD_FILE_WRITE && otaOk) {
        // todo firmware do ESP32 começa com o byte 0xE9
        if (u.totalSize == 0 && u.buf[0] != 0xE9) {
          otaOk = false; otaErro = "o arquivo não é um firmware (use .pio/build/usb/firmware.bin)";
          Update.abort();
        } else if (Update.write(u.buf, u.currentSize) != u.currentSize) {
          otaOk = false; otaErro = Update.errorString(); Update.abort();
        }
      } else if (u.status == UPLOAD_FILE_END && otaOk) {
        if (!Update.end(true)) { otaOk = false; otaErro = Update.errorString(); }
        Serial.printf("OTA: %u bytes, %s\n", u.totalSize, otaOk ? "ok" : otaErro.c_str());
      } else if (u.status == UPLOAD_FILE_ABORTED) {
        otaOk = false; otaErro = "envio interrompido"; Update.abort();
      }
    });
  srv.onNotFound([] {
    // no AP, qualquer endereço leva à página (portal cativo)
    srv.sendHeader("Location", "http://" + (apAtivo ? WiFi.softAPIP().toString() : WiFi.localIP().toString()) + "/");
    srv.send(302, "text/plain", "");
  });
  srv.begin();
  if (MDNS.begin(wifiNome.c_str())) MDNS.addService("http", "tcp", 80);
}

// ---------------- principal ----------------
void setup() {
  carregarCfg();
  // saídas desligadas antes de virar OUTPUT, para os relés não baterem no boot
  for (int p : {P_COMP, P_RES, P_VENT, P_DAMPER}) { saida(p, false); pinMode(p, OUTPUT); saida(p, false); }
  pinMode(P_LED, OUTPUT);
  digitalWrite(P_LED, HIGH);
  pinMode(P_PORTA, INPUT_PULLUP);
  attachInterrupt(P_PORTA, isrPorta, CHANGE);
  analogSetAttenuation(ADC_11db);

  Serial.begin(115200);
  Serial.println("\nRefrigerador IOT " VERSAO);
  for (int i = 0; i < 5; i++) lerSensores();
  mudarModo(INICIO);
  iniciarWifi();
  iniciarWeb();
}

void loop() {
  static uint32_t tSens = 0, tCtrl = 0, tHist = 0, tWifi = 0;
  uint32_t ms = millis();

  srv.handleClient();
  if (apAtivo) dns.processNextRequest();
  damperTick();

  if (ms - tSens >= 500) { tSens = ms; lerSensores(); }
  if (ms - tCtrl >= 1000) { tCtrl += 1000; if (ms - tCtrl > 5000) tCtrl = ms; controle(); }
  if (ms - tHist >= 60000 || tHist == 0) { tHist = ms ? ms : 1; gravarHist(); }
  if (ms - tWifi >= 5000) { tWifi = ms; vigiarWifi(); }

  // LED: piscada curta a cada 2 s; rápido com alarme
  uint32_t fase = alarmes ? ms % 400 : ms % 2000;
  digitalWrite(P_LED, fase < (alarmes ? 200u : 60u) ? LOW : HIGH);
  delay(2);
}
