#include "CasaMqtt.h"
#include "CasaCripto.h"
#ifdef ESP32
#include <WiFi.h>
#else
#include <ESP8266WiFi.h>
#endif

CasaMqtt::CasaMqtt(Client& r, casa::Cofre& c, int maximo) : rede(r), cofre(c), mqtt(maximo) {}

bool CasaMqtt::inicia(const char* nome, const char* tipo, const char* campos, const char* srv, int porta, const char* us, const char* se) {
  servidor = srv; usuario = us; senha = se;
  mqtt.begin(servidor.c_str(), porta, rede);
  mqtt.setOptions(30, true, 3000);
  mqtt.dropOverflow(true); // uma mensagem grande demais, de quem quer que seja, não derruba a conexão
  // dentro do callback não se pode publicar: guarda e trata em roda()
  mqtt.onMessageAdvanced([this](MQTTClient*, char t[], char d[], int n) { if (caixa.size() < 4) caixa.push_back({std::string(t), std::string(d, n)}); });
  nucleo.publica = [this](const char* t, const uint8_t* d, size_t n, bool ret) { return mqtt.publish(t, (const char*)d, (int)n, ret, 1); };
  nucleo.assina = [this](const char* t) { mqtt.subscribe(t, 1); };
  return nucleo.inicia(&cofre, nome, tipo, campos);
}

void CasaMqtt::roda() {
  uint32_t agora = millis();
  if (estava && !mqtt.connected()) { estava = false; caixa.clear(); nucleo.caiu(); proxima = agora + espera; }
  if (!estava) {
    if (WiFi.status() != WL_CONNECTED || (int32_t)(agora - proxima) < 0) return;
    if (cliente.empty()) { uint8_t b[8]; casa::aleatorio(b, 8); cliente = "casa"; for (uint8_t x : b) { char h[3]; snprintf(h, 3, "%02x", x); cliente += h; } }
    std::string t, d;
    if (nucleo.testamento(t, d)) mqtt.setWill(t.c_str(), d.c_str(), true, 1); else mqtt.clearWill();
    bool ok = mqtt.connect(cliente.c_str(), usuario.length() ? usuario.c_str() : nullptr, senha.length() ? senha.c_str() : nullptr);
    agora = millis();
    if (!ok) { proxima = agora + espera; espera = espera < 60000 ? espera * 2 : 60000; return; }
    espera = 2000; estava = true; nucleo.abriu(agora);
  }
  mqtt.loop();
  while (!caixa.empty()) { Msg m = std::move(caixa.front()); caixa.erase(caixa.begin()); nucleo.chegou(m.t.c_str(), (const uint8_t*)m.d.data(), m.d.size(), agora); }
  nucleo.roda(agora);
  if (nucleo.querReconectar(agora)) { mqtt.disconnect(); estava = false; caixa.clear(); nucleo.caiu(); proxima = agora; }
}
