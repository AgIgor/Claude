// O núcleo do ESP rodando no PC, comandado por linhas de texto (ver teste/casa.test.js).
#include "CasaNucleo.h"
#include "CasaCripto.h"
#include <windows.h>
#include <iostream>
#include <fstream>
#include <sstream>
extern "C" BOOLEAN NTAPI SystemFunction036(PVOID, ULONG);
void casa::aleatorio(uint8_t* b, size_t n) { SystemFunction036(b, (ULONG)n); }
using std::string;
static string hex(const uint8_t* d, size_t n) { string s; char h[3]; while (n--) { sprintf(h, "%02x", *d++); s += h; } return s.empty() ? "-" : s; }
struct Arquivo : casa::Cofre {
  string f;
  bool le(void* d, size_t n) override { std::ifstream i(f, std::ios::binary); return i.read((char*)d, n) && i.gcount() == (std::streamsize)n; }
  bool grava(const void* d, size_t n) override { std::ofstream o(f, std::ios::binary); o.write((const char*)d, n); return o.good(); }
};
static string js(JsonObjectConst d) { string s; serializeJson(d, s); return s; }
int main(int, char** a) {
  Arquivo cofre; cofre.f = a[1]; casa::Nucleo n; int executados = 0;
  auto diz = [](const string& s) { std::cout << s << std::endl; };
  n.intervalo = 50;
  n.publica = [&](const char* t, const uint8_t* d, size_t z, bool r) { diz(string("pub ") + (r ? "1 " : "0 ") + t + " " + hex(d, z)); return true; };
  n.assina = [&](const char* t) { diz(string("sub ") + t); };
  n.aoComandar = [&](JsonObjectConst d, JsonObject r) {
    if (d["luz"].is<bool>()) { n.estado["luz"] = d["luz"]; n.estado["vezes"] = ++executados; r["feito"] = executados; return true; }
    r["erro"] = "não entendi"; return false; };
  n.aoReceber = [&](const char* ap, JsonObjectConst d, bool on) { diz(string("recebe ") + ap + (on ? " 1 " : " 0 ") + js(d)); };
  n.aoResponder = [&](const char* ap, bool ok, JsonObjectConst d) { diz(string("resposta ") + ap + (ok ? " 1 " : " 0 ") + js(d)); };
  n.inicia(&cofre, "ESP de teste", "teste", R"([{"c":"luz","n":"Luz","t":"liga","rw":1}])");
  n.estado["luz"] = false; diz(n.pareado() ? "inicio pareado" : "inicio novo");
  string l;
  while (std::getline(std::cin, l)) {
    std::istringstream i(l); string c, x, y; i >> c; uint32_t t = GetTickCount();
    if (c == "testamento") { string p, d; if (n.testamento(p, d)) diz("fim " + p + " " + hex((const uint8_t*)d.data(), d.size())); else diz("fim"); }
    else if (c == "abriu") { n.abriu(t); diz("codigo " + n.codigo()); }
    else if (c == "caiu") n.caiu();
    else if (c == "msg") { i >> x >> y; string d; if (y != "-") for (size_t k = 0; k + 1 < y.size(); k += 2) d += (char)strtol(y.substr(k, 2).c_str(), 0, 16); n.chegou(x.c_str(), (const uint8_t*)d.data(), d.size(), t); }
    else if (c == "comanda") { i >> x; std::getline(i, y); JsonDocument d; deserializeJson(d, y); diz(n.comanda(x.c_str(), d.as<JsonObjectConst>(), t) ? "aceito" : "negado"); }
    n.roda(t); if (n.querReconectar(t)) diz("reconecta");
  }
}
