#include "CasaNucleo.h"
#include "CasaCripto.h"
#include <string.h>

namespace casa {
typedef std::string Str;
static const uint32_t MARCA = 0x43415331, ULTIMO = 0xffffffff;
static const char LETRAS[] = "abcdefghjkmnpqrstuvwxyz234567891"; // sem i, l, o e 0

// ------------------------------------------------------------------ miudezas

static Str hex(const uint8_t* b, size_t n) { static const char h[] = "0123456789abcdef"; Str s; s.reserve(n * 2); while (n--) { s += h[*b >> 4]; s += h[*b++ & 15]; } return s; }
static const char A64[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
static Str b64(const uint8_t* b, size_t n) {
  Str s; s.reserve((n + 2) / 3 * 4);
  for (size_t i = 0; i < n; i += 3) {
    uint32_t x = b[i] << 16 | (i + 1 < n ? b[i + 1] << 8 : 0) | (i + 2 < n ? b[i + 2] : 0);
    s += A64[x >> 18]; s += A64[x >> 12 & 63]; s += i + 1 < n ? A64[x >> 6 & 63] : '='; s += i + 2 < n ? A64[x & 63] : '=';
  }
  return s;
}
static Str de64(const char* s) {
  Str r; uint32_t x = 0; int bits = 0;
  for (; s && *s && *s != '='; s++) {
    const char* p = strchr(A64, *s); if (!p) return Str();
    x = x << 6 | (uint32_t)(p - A64); bits += 6; if (bits >= 8) { bits -= 8; r += (char)(x >> bits & 255); }
  }
  return r;
}
static bool chave64(const char* s, uint8_t* r, size_t n) { Str x = de64(s); if (x.size() != n) return false; memcpy(r, x.data(), n); return true; }
/** Copia só se couber: um texto cortado no meio seria um dado errado. */
static bool copia(char* r, size_t cabe, const char* s) { size_t n = s ? strlen(s) : 0; if (!n || n >= cabe) return false; memcpy(r, s, n + 1); return true; }
static void hmac(const uint8_t k[32], const char* s, uint8_t r[32]) { hmac(k, 32, (const uint8_t*)s, strlen(s), r); }
static uint32_t crc(const uint8_t* d, size_t n) { uint32_t c = ~0u; while (n--) { c ^= *d++; for (int i = 0; i < 8; i++) c = c >> 1 ^ (c & 1 ? 0xEDB88320u : 0); } return ~c; }
static const uint8_t* u8(const Str& s) { return (const uint8_t*)s.data(); }

/** nonce (12) + texto cifrado + selo (16). */
static Str fecha(const uint8_t k[32], const Str& t, const JsonDocument& o) {
  Str j; serializeJson(o, j);
  Str r(12, 0); r += j; r.append(16, 0);
  uint8_t* p = (uint8_t*)&r[0];
  aleatorio(p, 12);
  return gcmCifra(k, p, t.c_str(), p + 12, j.size(), p + 12 + j.size()) ? r : Str();
}
/** false: não veio de quem tem a chave. */
static bool abre(const uint8_t k[32], const Str& t, const uint8_t* d, size_t n, JsonDocument& o) {
  if (n < 28) return false;
  Str x((const char*)d + 12, n - 28);
  uint8_t vazio = 0;
  return gcmDecifra(k, d, t.c_str(), x.empty() ? &vazio : (uint8_t*)&x[0], x.size(), d + n - 16) && !deserializeJson(o, x) && o.is<JsonObject>();
}

// ------------------------------------------------------------------ memória e chaves

bool Nucleo::inicia(Cofre* cf, const char* nome, const char* tp, const char* cp) {
  cofre = cf; nome0 = nome; tipo = tp; campos = cp && *cp ? cp : "[]";
  bool ok = cofre->le(&g, sizeof g) && g.marca == MARCA && g.crc == crc((uint8_t*)&g, offsetof(Guardado, crc));
  if (!ok) { memset(&g, 0, sizeof g); g.marca = MARCA; }
  g.s++; salva(); // a sessão só cresce: comandos e estados gravados antes desta partida deixam de valer
  if (g.pareado) derivaChaves();
  estado.to<JsonObject>();
  return !*falha;
}
void Nucleo::salva() {
  g.crc = crc((uint8_t*)&g, offsetof(Guardado, crc));
  falha = cofre->grava(&g, sizeof g) ? "" : "a memória não gravou as chaves";
}
void Nucleo::derivaChaves() { hmac(g.k, "estado", kE); hmac(g.k, "comando", kC); hmac(g.k, "ajuste", kA); }
Str Nucleo::topico(const char* x) const { return Str(g.base) + "/" + g.id + "/" + x; }
Str Nucleo::doVinculo(int i, const char* x) const { return Str(g.base) + "/" + g.v[i].id + "/" + x; }
void Nucleo::novoCodigo() {
  uint8_t b[16]; aleatorio(b, 16); for (int i = 0; i < 16; i++) g.codigo[i] = LETRAS[b[i] & 31]; g.codigo[16] = 0; salva();
}
Str Nucleo::codigo() const { Str s; if (!g.pareado) for (int i = 0; g.codigo[i]; i++) { if (i && i % 4 == 0) s += '-'; s += g.codigo[i]; } return s; }

// ------------------------------------------------------------------ conexão

void Nucleo::marca(JsonDocument& o) { o["s"] = g.s; o["c"] = c; o["n"] = ++n; }

bool Nucleo::testamento(Str& t, Str& d) {
  reconecta = false;
  if (!g.pareado) return false;
  c++; n = 0;
  JsonDocument o; o["s"] = g.s; o["c"] = c; o["n"] = ULTIMO; o["on"] = 0;
  t = topico("e");
  // a biblioteca MQTT trata o testamento como texto e o cortaria num byte zero
  for (int i = 0; i < 300; i++) { d = fecha(kE, t, o); if (d.size() && d.find('\0') == Str::npos) return true; }
  return false;
}
void Nucleo::abriu(uint32_t agora) {
  ligado = true;
  if (!g.pareado) {
    if (!g.codigo[0]) novoCodigo(); // só agora: o sorteio do ESP só é bom com o rádio ligado
    hmac((const uint8_t*)"casa-mqtt-1", 11, (const uint8_t*)g.codigo, 16, kCod);
    uint8_t r[32]; hmac(kCod, "ola", kOla); hmac(kCod, "topico", r); topOla = "casa1/p/" + hex(r, 16);
    temPar = false; olaEm = agora; assina(topOla.c_str());
    return;
  }
  assina(topico("c").c_str()); assina(topico("a").c_str());
  for (int i = 0; i < MAX_VINCULOS; i++) if (g.v[i].id[0]) { assina(doVinculo(i, "e").c_str()); if (g.v[i].cmd) assina(doVinculo(i, "r").c_str()); }
  apresenta(); publicaEstado(agora);
}
void Nucleo::caiu() {
  ligado = false;
  for (int i = 0; i < MAX_VINCULOS; i++) if (alvos[i].online) { alvos[i].online = false; alvos[i].enviadoS = 0; JsonDocument v; v.to<JsonObject>(); if (aoReceber) aoReceber(g.v[i].ap, v.as<JsonObjectConst>(), false); }
}
bool Nucleo::querReconectar(uint32_t agora) { if (!reconecta || (int32_t)(agora - reconectaEm) < 0) return false; reconecta = false; return true; }

bool Nucleo::envia(const uint8_t* k, const Str& t, const JsonDocument& o, bool retido) {
  if (!ligado) return false;
  Str d = fecha(k, t, o);
  if (d.size() && publica(t.c_str(), u8(d), d.size(), retido)) return true;
  falha = "mensagem não enviada: sem conexão ou maior que o limite"; return false;
}
void Nucleo::apresenta() {
  JsonDocument o; marca(o); o["nome"] = g.nome[0] ? g.nome : nome0; o["tipo"] = tipo; o["campos"] = serialized(campos);
  JsonArray v = o["vinc"].to<JsonArray>();
  for (auto& x : g.v) if (x.id[0]) { JsonObject i = v.add<JsonObject>(); i["id"] = x.id; i["ap"] = x.ap; i["cmd"] = x.cmd; }
  envia(kE, topico("i"), o, true);
}
void Nucleo::publicaEstado(uint32_t agora) {
  JsonDocument o; marca(o); o["on"] = 1; o["d"] = estado;
  ultimo = agora; sujo = false; envia(kE, topico("e"), o, true);
}

void Nucleo::roda(uint32_t agora) {
  if (!ligado || reconecta) return;
  if (!g.pareado) {
    if ((int32_t)(agora - olaEm) < 0) return;
    if (!temPar) temPar = ecPar(sec, pub);
    olaEm = agora + 3000; if (temPar) ola(Str()); else falha = "sem memória para parear";
    return;
  }
  // de tempos em tempos publica mesmo sem mudança: se alguém sujar o tópico, volta ao certo
  if (agora - ultimo >= (sujo ? intervalo : 300000)) publicaEstado(agora);
  for (int i = 0; i < MAX_VINCULOS; i++) {
    Alvo& a = alvos[i]; if (!a.pendente) continue;
    if ((int32_t)(agora - a.ate) >= 0) {
      a.pendente = false; JsonDocument r; r["erro"] = "sem resposta"; if (aoResponder) aoResponder(g.v[i].ap, false, r.as<JsonObjectConst>());
    } else if (a.online && (a.enviadoS != a.s || agora - a.enviado >= 3000)) enviaAlvo(i, agora);
  }
}

// ------------------------------------------------------------------ recepção

void Nucleo::chegou(const char* tp, const uint8_t* d, size_t nd, uint32_t agora) {
  if (!ligado || reconecta || !nd) return;
  Str t(tp);
  if (!g.pareado) { if (t == topOla) recebeOla(d, nd, agora); return; }
  if (t == topico("c")) return recebeComando(false, t, d, nd, agora);
  if (t == topico("a")) return recebeComando(true, t, d, nd, agora);
  for (int i = 0; i < MAX_VINCULOS; i++) if (g.v[i].id[0]) for (char x : {'e', 'r'}) { char s[2] = {x, 0}; if (t == doVinculo(i, s)) return recebeVinculo(i, x, t, d, nd, agora); }
}

void Nucleo::recebeComando(bool aj, const Str& t, const uint8_t* d, size_t nd, uint32_t agora) {
  JsonDocument o; if (!abre(aj ? kA : kC, t, d, nd, o)) return;
  if (o["s"].as<uint32_t>() != g.s) { if (agora - avisou > 1000) { avisou = agora; publicaEstado(agora); } return; } // mostra a sessão certa
  const char* de = o["de"] | ""; if (strlen(de) != 8 || !o["n"].is<uint32_t>()) return;
  uint32_t nn = o["n"]; Controle* u = nullptr;
  for (auto& x : controles) if (!strcmp(x.de, de)) u = &x;
  if (u && nn <= u->n) { // repetido: responde de novo, sem executar
    if (temR && nn == ultimaN && !strcmp(de, ultimaDe)) publica(topico("r").c_str(), u8(ultimaR), ultimaR.size(), false);
    return;
  }
  if (!u) {
    if (controles.size() >= (size_t)MAX_CONTROLES) { controles.clear(); g.s++; c = 0; salva(); pedeReconexao(agora); return; } // sessão nova: nada antigo volta a valer
    Controle x; strcpy(x.de, de); x.n = nn; controles.push_back(x);
  } else u->n = nn;

  Str k = o["k"] | "";
  JsonDocument r; JsonObject v = r["r"].to<JsonObject>(); bool ok = false;
  if (aj) ok = ajusta(o.as<JsonObjectConst>(), v);
  else if (k == "cmd" && aoComandar) ok = aoComandar(o["d"].as<JsonObjectConst>(), v);
  else v["erro"] = "este aparelho não aceita comandos";
  r["de"] = de; r["n"] = nn; r["ok"] = ok ? 1 : 0;
  if (!ok) { if (v["erro"].is<const char*>()) r["erro"] = Str(v["erro"].as<const char*>()); r.remove("r"); }
  Str tr = topico("r"); ultimaR = fecha(kE, tr, r); strcpy(ultimaDe, de); ultimaN = nn; temR = true;
  if (!publica(tr.c_str(), u8(ultimaR), ultimaR.size(), false)) falha = "resposta não enviada";

  if (!aj) { publicaEstado(agora); return; }
  if (!ok) return;
  if (k == "esquece") { esquece(); pedeReconexao(agora + 300); }
  else if (k == "nome") apresenta();
  else { apresenta(); pedeReconexao(agora + 300); } // refaz as assinaturas
}

bool Nucleo::ajusta(JsonObjectConst o, JsonObject r) {
  Str k = o["k"] | ""; const char* id = o["id"] | "";
  if (k == "esquece") return true;
  if (k == "nome") { if (!copia(g.nome, sizeof g.nome, o["nome"] | "")) { r["erro"] = "nome vazio ou comprido demais"; return false; } }
  else if (k == "vinc") {
    Vinculo v; memset(&v, 0, sizeof v);
    const char* kc = o["c"] | "";
    if (!copia(v.id, sizeof v.id, id) || !copia(v.ap, sizeof v.ap, o["ap"] | "") || !chave64(o["e"] | "", v.e, 32) || (*kc && !chave64(kc, v.c, 32))) { r["erro"] = "vínculo inválido"; return false; }
    v.cmd = *kc ? 1 : 0;
    int livre = -1;
    for (int i = 0; i < MAX_VINCULOS; i++) if (!strcmp(g.v[i].id, v.id) || !strcmp(g.v[i].ap, v.ap)) { memset(&g.v[i], 0, sizeof v); alvos[i] = Alvo(); }
    for (int i = MAX_VINCULOS - 1; i >= 0; i--) if (!g.v[i].id[0]) livre = i;
    if (livre < 0) { r["erro"] = "este aparelho já tem 4 vínculos"; return false; }
    g.v[livre] = v; alvos[livre] = Alvo();
  } else if (k == "desv") { for (int i = 0; i < MAX_VINCULOS; i++) if (*id && !strcmp(g.v[i].id, id)) { memset(&g.v[i], 0, sizeof(Vinculo)); alvos[i] = Alvo(); } }
  else { r["erro"] = "ajuste desconhecido"; return false; }
  salva();
  if (*falha) { r["erro"] = falha; return false; }
  return true;
}

void Nucleo::esquece() {
  if (ligado && g.pareado) for (const char* x : {"e", "i"}) publica(topico(x).c_str(), (const uint8_t*)"", 0, true);
  uint32_t s = g.s; memset(&g, 0, sizeof g); g.marca = MARCA; g.s = s; salva();
  memset(kE, 0, 32); memset(kC, 0, 32); memset(kA, 0, 32); controles.clear(); temR = false;
  for (auto& a : alvos) a = Alvo();
  reconecta = true; reconectaEm = 0;
}

// ------------------------------------------------------------------ aparelhos vinculados

void Nucleo::recebeVinculo(int i, char x, const Str& t, const uint8_t* d, size_t nd, uint32_t agora) {
  JsonDocument o; if (!abre(g.v[i].e, t, d, nd, o)) return;
  Alvo& a = alvos[i];
  if (x == 'r') {
    if (!a.pendente || strcmp(o["de"] | "", eu) || o["n"].as<uint32_t>() != a.n) return;
    a.pendente = false; bool ok = o["ok"].as<int>() == 1;
    if (!ok) { o["r"].to<JsonObject>()["erro"] = Str(o["erro"] | "recusado"); }
    if (aoResponder) aoResponder(g.v[i].ap, ok, o["r"].as<JsonObjectConst>());
    return;
  }
  uint32_t q[3] = {o["s"], o["c"], o["n"]};
  if (a.visto) for (int j = 0; j < 3; j++) { if (q[j] < a.q[j]) return; if (q[j] > a.q[j]) break; } // antigo
  memcpy(a.q, q, sizeof q); a.visto = true; a.s = q[0]; a.online = o["on"].as<int>() == 1;
  if (!a.online) a.enviadoS = 0;
  if (!o["d"].is<JsonObject>()) o["d"].to<JsonObject>();
  if (aoReceber) aoReceber(g.v[i].ap, o["d"].as<JsonObjectConst>(), a.online);
  (void)agora;
}
bool Nucleo::comanda(const char* ap, JsonObjectConst d, uint32_t agora, uint32_t validade) {
  if (!g.pareado) return false;
  for (int i = 0; i < MAX_VINCULOS; i++) if (g.v[i].id[0] && g.v[i].cmd && !strcmp(g.v[i].ap, ap)) {
    Alvo& a = alvos[i]; if (a.pendente) return false; // um por vez
    if (!nEu) { uint8_t b[4]; aleatorio(b, 4); strcpy(eu, hex(b, 4).c_str()); }
    a.d.clear(); serializeJson(d, a.d); a.n = ++nEu; a.pendente = true; a.enviadoS = 0; a.ate = agora + validade; return true;
  }
  return false;
}
void Nucleo::enviaAlvo(int i, uint32_t agora) {
  Alvo& a = alvos[i]; JsonDocument o; o["s"] = a.s; o["de"] = eu; o["n"] = a.n; o["k"] = "cmd"; o["d"] = serialized(a.d);
  a.enviado = agora; a.enviadoS = a.s; envia(g.v[i].c, doVinculo(i, "c"), o, false);
}

// ------------------------------------------------------------------ pareamento

void Nucleo::ola(const Str& x) {
  JsonDocument o; o["r"] = "a"; o["q"] = "a"; o["pk"] = b64(pub, 65); if (x.size()) o["x"] = b64(u8(x), x.size());
  envia(kOla, topOla, o, false);
}
void Nucleo::recebeOla(const uint8_t* d, size_t nd, uint32_t agora) {
  JsonDocument o; if (!temPar || !abre(kOla, topOla, d, nd, o) || strcmp(o["r"] | "", "c")) return;
  uint8_t dele[65], z[32], h[32], raiz[32], kc[32], ka[32];
  if (!chave64(o["pk"] | "", dele, 65) || !ecCombina(sec, dele, z)) return;
  Str m((const char*)pub, 65); m.append((const char*)dele, 65); m.append((const char*)kCod, 32);
  sha256(u8(m), m.size(), h); hmac(h, 32, z, 32, raiz); hmac(raiz, "de c", kc); hmac(raiz, "de a", ka);
  Str x = de64(o["x"] | ""); JsonDocument cr; if (!abre(kc, topOla, u8(x), x.size(), cr)) return;
  Guardado novo = g; novo.nome[0] = 0; memset(novo.v, 0, sizeof novo.v);
  if (!copia(novo.id, sizeof novo.id, cr["id"] | "") || !copia(novo.base, sizeof novo.base, cr["b"] | "") || !chave64(cr["k"] | "", novo.k, 32)) return;
  JsonDocument sim; sim["ok"] = 1; ola(fecha(ka, topOla, sim)); // confirma antes de apagar o código
  novo.pareado = 1; memset(novo.codigo, 0, sizeof novo.codigo); g = novo; salva(); derivaChaves();
  memset(sec, 0, 32); memset(kCod, 0, 32); memset(kOla, 0, 32); temPar = false; c = 0;
  pedeReconexao(agora + 300);
}
}
