// Lógica do módulo, sem dependência de Arduino: roda igual no ESP32 e no PC (teste/).
#pragma once
#include <stddef.h>
#include <stdint.h>

// true = chave fechada
struct Entradas {
    bool ignicao = false;
    bool limpInt = false, limpBaixa = false, limpAlta = false, esguicho = false;
    bool limpTras = false;
    bool setaEsq = false, setaDir = false;  // os dois juntos = pisca-alerta
    // O contato do baixo pode ABRIR na posição "alto" e continua fechado no lampejo.
    // No Street, baixo e alto vêm da ignição: os sinais caem junto com ela.
    bool lanterna = false, baixo = false, alto = false, milha = false;
};

// true = relé acionado
struct Saidas {
    bool lanterna = false, baixo = false, alto = false, milha = false;
    bool setaEsq = false, setaDir = false;
    bool limpador = false;    // K7: liga o motor; solto, o motor volta sozinho ao repouso
    bool limpRapido = false;  // K8: troca para a escova de velocidade alta
    bool limpTras = false;    // limpador traseiro; solto, o motor volta sozinho ao repouso
};

struct Config {
    int32_t limpPausa = 4000;     // ms parado entre varridas no intermitente
    int32_t limpVarrida = 1500;   // ms de uma varrida completa na velocidade baixa
    int32_t limpPulso = 500;      // ms de relé para o braço sair do repouso
    int32_t esgVarridas = 3;      // varridas depois do esguicho (0 = desliga)
    int32_t trasIntervalo = 0;    // ms entre varridas do traseiro (0 = contínuo, como o original)
    int32_t setaPeriodo = 700;    // ms de uma piscada (acesa + apagada)
    int32_t setaPiscadas = 3;     // piscadas no toque rápido (0 = desliga)
    int32_t setaToque = 500;      // ms: abaixo disso é toque rápido
    int32_t fmhTempo = 30;        // s de farol após desligar a ignição (0 = desliga)
    int32_t esquecida = 10;       // min até apagar a lanterna esquecida (0 = nunca)
    int32_t baixoComAlto = 0;     // 1 = mantém o baixo aceso junto com o alto
    int32_t milhaSoAlto = 0;      // 0 = milha com lanterna; 1 = só com farol alto
};

struct CampoConfig {
    const char* chave;  // até 15 caracteres (limite da NVS)
    const char* nome;
    const char* unidade;  // "" = sim/não
    int32_t Config::*campo;
    int32_t min, max;
};
extern const CampoConfig CAMPOS[];
extern const size_t N_CAMPOS;
// Aplica limitando à faixa do campo. Devolve false se a chave não existir.
bool ajustar(Config& c, const char* chave, int32_t valor);

class Logica {
public:
    // Chamar a cada ~10 ms, com as entradas já filtradas (debounce).
    const Saidas& passo(uint32_t agora, const Entradas& e, const Config& c);
    const Saidas& saidas() const { return s_; }
    bool ocioso() const { return ocioso_; }

private:
    void luzes(uint32_t agora, const Entradas& e, const Config& c);
    void setas(uint32_t agora, const Entradas& e, const Config& c);
    void traseiro(uint32_t agora, const Entradas& e, const Config& c);
    void limpador(uint32_t agora, const Entradas& e, const Config& c);

    Saidas s_;
    Entradas ant_;
    bool ocioso_ = false;

    bool farol_ = false;  // chave na posição farol (baixo ou alto)
    uint32_t tBaixo_ = 0, tAlto_ = 0;
    bool fmh_ = false, fmhChave_ = false, janelaFmh_ = false, cortada_ = false;
    uint32_t tFmh_ = 0, tIgnOff_ = 0, tLanterna_ = 0;

    int lado_ = 0;  // seta em curso: -1 esquerda, 1 direita
    bool toque_ = false, posAlerta_ = false;
    uint32_t tSeta_ = 0, tAlerta_ = 0;
    int pisca_ = 0;  // bits acesos: 1 esquerda, 2 direita
    uint32_t tPisca_ = 0;

    bool intAnt_ = false, continuoAnt_ = false, lavando_ = false, posEsg_ = false;
    uint32_t tPulso_ = 0, tEsg_ = 0, fimEsg_ = 0;
    bool trasAnt_ = false;
    uint32_t tTras_ = 0;
};
