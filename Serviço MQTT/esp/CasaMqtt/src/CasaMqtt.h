// Casa MQTT para ESP8266 e ESP32. Exemplo completo em esp/exemplo/src/main.cpp.
#pragma once
#include <Arduino.h>
#include <Client.h>
#include <EEPROM.h>
#include <MQTT.h>
#include "CasaNucleo.h"
#ifdef ESP32
#include <Preferences.h>
/** Chaves na NVS do ESP32, separadas das do projeto. */
class CofreNvs : public casa::Cofre {
  bool le(void* d, size_t n) override { Preferences p; if (!p.begin("casamqtt", true)) return false; bool ok = p.getBytesLength("g") == n && p.getBytes("g", d, n) == n; p.end(); return ok; }
  bool grava(const void* d, size_t n) override { Preferences p; if (!p.begin("casamqtt", false)) return false; bool ok = p.putBytes("g", d, n) == n; p.end(); return ok; }
};
typedef CofreNvs CofrePadrao;
#else
/** Chaves na EEPROM do ESP8266, a partir de um endereço que o projeto não use.
 *  Se o projeto já chama EEPROM.begin(), chame antes de inicia() com espaço para CofreEeprom::fim(endereco). */
class CofreEeprom : public casa::Cofre {
  int em;
  bool abre(size_t n) { if (!EEPROM.length()) EEPROM.begin(em + n); return EEPROM.length() >= em + n; }
  bool le(void* d, size_t n) override { if (!abre(n)) return false; for (size_t i = 0; i < n; i++) ((uint8_t*)d)[i] = EEPROM.read(em + i); return true; }
  bool grava(const void* d, size_t n) override { if (!abre(n)) return false; for (size_t i = 0; i < n; i++) EEPROM.write(em + i, ((const uint8_t*)d)[i]); return EEPROM.commit(); }
 public:
  explicit CofreEeprom(int endereco = 0) : em(endereco) {}
  static constexpr size_t fim(int endereco) { return endereco + sizeof(casa::Guardado); }
};
typedef CofreEeprom CofrePadrao;
#endif

class CasaMqtt {
 public:
  /** rede: WiFiClient (porta 1883) ou WiFiClientSecure (8883). maximo: maior mensagem, em bytes. */
  CasaMqtt(Client& rede, casa::Cofre& cofre, int maximo = 1024);

  /** campos: JSON que descreve o estado para o painel montar a tela (ver PROTOCOLO.md). Os textos precisam existir para sempre (use literais). */
  bool inicia(const char* nome, const char* tipo, const char* campos, const char* servidor, int porta = 1883, const char* usuario = "", const char* senha = "");
  void roda(); // chame sempre no loop

  JsonDocument& estado() { return nucleo.estado; }
  void mudou() { nucleo.mudou(); }
  /** Quem trata um comando. Devolva false e preencha resposta["erro"] para recusar. */
  void aoComandar(std::function<bool(JsonObjectConst d, JsonObject resposta)> f) { nucleo.aoComandar = f; }
  /** Estado de um aparelho vinculado. Se online for false, os dados podem vir vazios. */
  void aoReceber(std::function<void(const char* apelido, JsonObjectConst d, bool online)> f) { nucleo.aoReceber = f; }
  void aoResponder(std::function<void(const char* apelido, bool ok, JsonObjectConst r)> f) { nucleo.aoResponder = f; }
  bool comanda(const char* apelido, const JsonDocument& d) { return nucleo.comanda(apelido, d.as<JsonObjectConst>(), millis()); }

  bool conectado() { return mqtt.connected(); }
  bool pareado() const { return nucleo.pareado(); }
  String codigo() const { return nucleo.codigo().c_str(); }
  /** Sai da casa e gera um código novo na próxima conexão. */
  void esquece() { nucleo.esquece(); }
  const char* erro() const { return nucleo.erro(); }
  void intervalo(uint32_t ms) { nucleo.intervalo = ms; }

 private:
  struct Msg { std::string t, d; };
  Client& rede; casa::Cofre& cofre; MQTTClient mqtt; casa::Nucleo nucleo;
  std::vector<Msg> caixa; std::string cliente; String usuario, senha, servidor;
  uint32_t proxima = 0, espera = 2000; bool estava = false;
};
