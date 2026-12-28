// Lado do aparelho, sem nada de rede nem de Arduino: por isso dá para testar no PC. Protocolo em PROTOCOLO.md.
#pragma once
#include <ArduinoJson.h>
#include <functional>
#include <string>
#include <vector>
#include <stdint.h>

namespace casa {

static const int MAX_VINCULOS = 4, MAX_CONTROLES = 12;

struct Vinculo { char id[17], ap[16]; uint8_t e[32], c[32], cmd; };
/** O que fica na memória permanente. */
struct Guardado {
  uint32_t marca, s;
  uint8_t pareado;
  char codigo[17], id[17], base[39], nome[31];
  uint8_t k[32];
  Vinculo v[MAX_VINCULOS];
  uint32_t crc;
};

/** Onde guardar as chaves. Prontos em CasaMqtt.h: CofreNvs (ESP32) e CofreEeprom (ESP8266). */
struct Cofre {
  virtual ~Cofre() {}
  virtual bool le(void* d, size_t n) = 0;
  virtual bool grava(const void* d, size_t n) = 0;
};

class Nucleo {
 public:
  // --- quem usa preenche antes de iniciar
  std::function<bool(const char* topico, const uint8_t* d, size_t n, bool retido)> publica;
  std::function<void(const char* topico)> assina;
  std::function<bool(JsonObjectConst d, JsonObject resposta)> aoComandar;
  std::function<void(const char* apelido, JsonObjectConst d, bool online)> aoReceber;
  std::function<void(const char* apelido, bool ok, JsonObjectConst resposta)> aoResponder;

  JsonDocument estado;
  uint32_t intervalo = 1000;

  bool inicia(Cofre* cofre, const char* nome, const char* tipo, const char* campos);
  bool pareado() const { return g.pareado; }
  /** Código para digitar no painel; vazio se já pareado ou antes da primeira conexão. */
  std::string codigo() const;
  void mudou() { sujo = true; }
  bool comanda(const char* apelido, JsonObjectConst d, uint32_t agora, uint32_t validade = 20000);
  void esquece();

  // --- chamados pela camada de rede
  /** Prepara uma conexão nova. Devolve true se há testamento; ele nunca contém um byte zero. */
  bool testamento(std::string& topico, std::string& d);
  void abriu(uint32_t agora);
  void caiu();
  void chegou(const char* topico, const uint8_t* d, size_t n, uint32_t agora);
  void roda(uint32_t agora);
  /** true uma vez quando a conexão precisa ser refeita (pareou, mudou vínculo...). */
  bool querReconectar(uint32_t agora);
  const char* erro() const { return falha; }

 private:
  struct Controle { char de[9]; uint32_t n; };
  struct Alvo {
    uint32_t q[3] = {0, 0, 0}, s = 0, n = 0, enviado = 0, ate = 0, enviadoS = 0;
    bool visto = false, online = false, pendente = false;
    std::string d;
  };
  Cofre* cofre = nullptr;
  Guardado g;
  const char *nome0 = "", *tipo = "", *campos = "[]", *falha = "";
  uint8_t kE[32], kC[32], kA[32];
  uint32_t c = 0, n = 0, ultimo = 0, avisou = 0, reconectaEm = 0;
  bool ligado = false, sujo = false, reconecta = false;
  std::vector<Controle> controles;
  std::string ultimaR; char ultimaDe[9]; uint32_t ultimaN = 0; bool temR = false;
  Alvo alvos[MAX_VINCULOS];
  char eu[9]; uint32_t nEu = 0;
  // pareamento
  uint8_t kCod[32], kOla[32], sec[32], pub[65]; std::string topOla; bool temPar = false; uint32_t olaEm = 0;

  void salva();
  void derivaChaves();
  void novoCodigo();
  std::string topico(const char* x) const;
  std::string doVinculo(int i, const char* x) const;
  bool envia(const uint8_t* k, const std::string& t, const JsonDocument& o, bool retido);
  void marca(JsonDocument& o);
  void apresenta();
  void publicaEstado(uint32_t agora);
  void recebeComando(bool ajuste, const std::string& t, const uint8_t* d, size_t n, uint32_t agora);
  bool ajusta(JsonObjectConst o, JsonObject r);
  void recebeVinculo(int i, char x, const std::string& t, const uint8_t* d, size_t n, uint32_t agora);
  void enviaAlvo(int i, uint32_t agora);
  void ola(const std::string& x);
  void recebeOla(const uint8_t* d, size_t n, uint32_t agora);
  void pedeReconexao(uint32_t quando) { reconecta = true; reconectaEm = quando; }
};
}
