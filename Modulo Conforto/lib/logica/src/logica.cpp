#include "logica.h"
#include <string.h>

const CampoConfig CAMPOS[] = {
    {"limpPausa", "Limpador: pausa do intermitente", "ms", &Config::limpPausa, 500, 60000},
    {"limpVarrida", "Limpador: duração de uma varrida", "ms", &Config::limpVarrida, 700, 5000},
    {"limpPulso", "Limpador: pulso de partida", "ms", &Config::limpPulso, 200, 650},
    {"esgVarridas", "Varridas depois do esguicho (0 = desliga)", "x", &Config::esgVarridas, 0, 10},
    {"trasIntervalo", "Traseiro: intervalo entre varridas (0 = contínuo)", "ms", &Config::trasIntervalo, 0, 60000},
    {"setaPeriodo", "Seta: duração de uma piscada", "ms", &Config::setaPeriodo, 500, 1000},
    {"setaPiscadas", "Seta: piscadas no toque rápido (0 = desliga)", "x", &Config::setaPiscadas, 0, 10},
    {"setaToque", "Seta: limite do toque rápido", "ms", &Config::setaToque, 200, 1500},
    {"fmhTempo", "Farol após desligar a ignição (0 = desliga)", "s", &Config::fmhTempo, 0, 300},
    {"esquecida", "Apagar lanterna esquecida (0 = nunca)", "min", &Config::esquecida, 0, 240},
    {"baixoComAlto", "Manter farol baixo junto com o alto", "", &Config::baixoComAlto, 0, 1},
    {"milhaSoAlto", "Milha acende só com o farol alto", "", &Config::milhaSoAlto, 0, 1},
};
const size_t N_CAMPOS = sizeof(CAMPOS) / sizeof(CAMPOS[0]);

bool ajustar(Config& c, const char* chave, int32_t v) {
    for (const CampoConfig& f : CAMPOS) {
        if (strcmp(f.chave, chave) != 0) continue;
        c.*f.campo = v < f.min ? f.min : v > f.max ? f.max : v;
        return true;
    }
    return false;
}

static const uint32_t JANELA_FMH = 10000;  // lampejo até 10 s após desligar também aciona
static const uint32_t TROCA_FAROL = 300;    // folga entre os contatos de baixo e alto
static const uint32_t MAX_LAMPEJO = 5000;   // sem ignição, o alto não fica aceso além disso
static const uint32_t SAIDA_ALERTA = 300;   // contatos do alerta podem abrir um após o outro
static const uint32_t QUEDA_IGNICAO = 500;  // sinais que caem junto com a ignição não contam como comando
static const uint32_t MIN_TRASEIRO = 2000;  // intervalo menor não daria tempo de completar a varrida
static const uint32_t MIN_ESGUICHO = 200;  // esguicho mais curto que isso não varre

const Saidas& Logica::passo(uint32_t agora, const Entradas& e, const Config& c) {
    luzes(agora, e, c);
    setas(agora, e, c);
    limpador(agora, e, c);
    traseiro(agora, e, c);
    ocioso_ = !e.ignicao && !fmh_ && !toque_ && pisca_ == 0 && !s_.alto && !s_.lanterna;
    ant_ = e;
    return s_;
}

void Logica::luzes(uint32_t agora, const Entradas& e, const Config& c) {
    // --- posição da chave: o alto só conta como "farol ligado" se veio do baixo
    const bool farolAnt = farol_;
    if (e.baixo) {
        farol_ = true;
        tBaixo_ = agora;
    } else if (farol_ && e.alto) {
        tBaixo_ = agora;
    } else if (agora - tBaixo_ >= TROCA_FAROL) {
        farol_ = false;
    }
    if (e.alto && !ant_.alto) tAlto_ = agora;

    // --- farol após desligar a ignição (follow me home)
    if (e.ignicao) {
        fmh_ = janelaFmh_ = false;
    } else if (ant_.ignicao) {
        tIgnOff_ = agora;
        janelaFmh_ = true;
        if (farol_ && c.fmhTempo > 0) {
            fmh_ = fmhChave_ = true;
            tFmh_ = agora;
        }
    }
    if (janelaFmh_ && agora - tIgnOff_ > JANELA_FMH) janelaFmh_ = false;
    if (janelaFmh_ && e.alto && !ant_.alto && c.fmhTempo > 0) {
        if (!fmh_) fmhChave_ = false;
        fmh_ = true;
        tFmh_ = agora;
    }
    // Desligou a chave de luz: apaga já. Só a lanterna serve de sinal, porque não depende da ignição.
    if (fmh_ && ant_.lanterna && !e.lanterna && agora - tIgnOff_ > QUEDA_IGNICAO) fmh_ = false;
    bool fmhAcabou = false;
    if (fmh_ && agora - tFmh_ >= (uint32_t)c.fmhTempo * 1000) {
        fmh_ = false;
        fmhAcabou = true;
    }

    // --- lanterna esquecida: conta com a ignição desligada; mexer na chave rearma
    const bool chaveLuz = e.lanterna || farol_;
    if (e.ignicao || fmh_ || e.lanterna != ant_.lanterna || farol_ != farolAnt) {
        tLanterna_ = agora;
        cortada_ = false;
    }
    if (c.esquecida > 0 && agora - tLanterna_ >= (uint32_t)c.esquecida * 60000) cortada_ = true;
    // Chave deixada em farol: o fim do follow me home apaga tudo.
    if (fmhAcabou && fmhChave_) cortada_ = true;

    const bool altoFixo = farol_ && e.alto && !e.baixo;
    s_.alto = e.alto && (e.ignicao || (!altoFixo && agora - tAlto_ < MAX_LAMPEJO));
    s_.baixo = fmh_ || (e.ignicao && farol_ && (!altoFixo || c.baixoComAlto));
    s_.lanterna = fmh_ || (e.ignicao && farol_) || (chaveLuz && !cortada_);
    s_.milha = e.ignicao && e.milha && (c.milhaSoAlto ? altoFixo : s_.lanterna);
}

void Logica::setas(uint32_t agora, const Entradas& e, const Config& c) {
    const uint32_t periodo = c.setaPeriodo;
    const bool alerta = e.setaEsq && e.setaDir;
    const int lado = !e.ignicao || e.setaEsq == e.setaDir ? 0 : e.setaEsq ? -1 : 1;

    if (alerta) {
        posAlerta_ = true;
        tAlerta_ = agora;
    } else if (agora - tAlerta_ >= SAIDA_ALERTA) {
        posAlerta_ = false;
    }
    if (!e.ignicao || alerta) {
        lado_ = lado;
        toque_ = false;
        tSeta_ = agora - c.setaToque;  // ao voltar, não conta como toque rápido
    } else if (lado != 0) {
        if (lado != lado_ || toque_) {
            tSeta_ = agora;
            if (posAlerta_) tSeta_ -= c.setaToque;  // sobra do alerta
        }
        lado_ = lado;
        toque_ = false;
    } else if (lado_ != 0) {
        // Alavanca solta: completa as piscadas se foi um toque rápido.
        if (!toque_) toque_ = c.setaPiscadas > 0 && agora - tSeta_ < (uint32_t)c.setaToque;
        // Termina no fim da última fase acesa.
        if (!toque_ || agora - tSeta_ >= c.setaPiscadas * periodo - periodo / 2) {
            toque_ = false;
            lado_ = 0;
        }
    }

    const int alvo = alerta ? 3 : lado_ < 0 ? 1 : lado_ > 0 ? 2 : 0;
    // Toda mudança recomeça pela fase acesa.
    if (alvo != pisca_ || (lado != 0 && tSeta_ == agora)) tPisca_ = agora;
    pisca_ = alvo;
    const bool acesa = (agora - tPisca_) % periodo < periodo / 2;
    s_.setaEsq = acesa && (alvo & 1);
    s_.setaDir = acesa && (alvo & 2);
}

void Logica::traseiro(uint32_t agora, const Entradas& e, const Config& c) {
    const bool pede = e.ignicao && e.limpTras;
    const uint32_t ciclo = (uint32_t)c.trasIntervalo < MIN_TRASEIRO ? MIN_TRASEIRO : c.trasIntervalo;
    if (pede && (!trasAnt_ || agora - tTras_ >= ciclo)) tTras_ = agora;
    trasAnt_ = pede;
    s_.limpTras = pede && (c.trasIntervalo == 0 || agora - tTras_ < (uint32_t)c.limpPulso);
}

void Logica::limpador(uint32_t agora, const Entradas& e, const Config& c) {
    // Relé solto = o próprio motor termina a varrida e para no repouso (ver README).
    if (!e.ignicao) {
        s_.limpador = s_.limpRapido = false;
        intAnt_ = continuoAnt_ = lavando_ = posEsg_ = false;
        return;
    }

    // --- esguicho: varre enquanto aciona e mais N varridas ao soltar
    if (e.esguicho) {
        if (!ant_.esguicho || !ant_.ignicao) tEsg_ = agora;
        lavando_ = c.esgVarridas > 0 && agora - tEsg_ >= MIN_ESGUICHO;
    } else if (lavando_) {
        lavando_ = false;
        posEsg_ = true;
        fimEsg_ = agora + (uint32_t)(c.esgVarridas - 1) * c.limpVarrida + c.limpPulso;
    }
    if (posEsg_ && (int32_t)(agora - fimEsg_) >= 0) posEsg_ = false;

    const bool continuo = e.limpBaixa || e.limpAlta || lavando_ || posEsg_;
    bool liga = continuo;
    if (continuo) {
        tPulso_ = agora - c.limpPulso;  // intermitente recomeça depois da pausa
    } else if (e.limpInt) {
        const uint32_t ciclo = c.limpVarrida + c.limpPausa;
        if ((!intAnt_ && !continuoAnt_) || agora - tPulso_ >= ciclo) tPulso_ = agora;
        liga = agora - tPulso_ < (uint32_t)c.limpPulso;
    }
    intAnt_ = e.limpInt;
    continuoAnt_ = continuo;
    s_.limpador = liga;
    s_.limpRapido = e.limpAlta;
}
