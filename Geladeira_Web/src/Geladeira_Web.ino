/*
  ===========================================================================
   GELADEIRA WEB — controlador para Brastemp Ative Inverse BRE50 (frost free)
   ESP32-C3 Super Mini · Arduino (sem bibliotecas externas)
  ===========================================================================

   Substitui a placa original. Aproveita todos os componentes da geladeira:
   compressor (com o relé de partida/protetor originais), ventilador do
   evaporador, resistência de degelo (+ termofusível), damper motorizado,
   3 NTCs, interruptor das portas (lido por optoacoplador) e sensor de gelo.
   A lâmpada do refrigerador (127 V) continua em série com o interruptor,
   como de fábrica: o controlador não tem saída de luz.

  ---------------------------------------------------------------------------
   ESQUEMA DE LIGAÇÃO
  ---------------------------------------------------------------------------

   ALIMENTAÇÃO
     127 V fase ──F1 10 A (retardado)──┬── comum dos relés de carga
                                       └──F2 500 mA── HLK-10M12 (L)
     127 V neutro ─────────────────────┬── HLK-10M12 (N)
                                       └── neutro das cargas
     HLK-10M12  +12 V ──── MP1584 IN+ ──► 5 V ──┬── pino 5V do ESP32-C3
                                                └── JD-VCC dos módulos de relé
                                                    (tire o jumper VCC–JD-VCC)
     ESP32 3V3 ──► VCC dos módulos de relé (lado do optoacoplador)
     GND comum: HLK(−), MP1584(−), ESP32 GND, GND dos módulos, emissor do optoacoplador.

   NTCs (2,7 kΩ @ 25 °C, Beta 3950) — divisor com 5k1 ao GND:
        3V3 ──[NTC]──┬── GPIOx
                     ├──[5k1]── GND
                     └──[100 nF]── GND
     GPIO0 = NTC freezer (ar)   GPIO1 = NTC refrigerador   GPIO3 = NTC evaporador
     GPIO2 = NTC AMBIENTE (opcional; fora da geladeira, longe do compressor e do
             sol). Igual aos outros: 2,7 kΩ/β 3950 com 5k1 + 100 nF ao GND.
             GPIO2 é pino de strapping: com o divisor ele fica entre 1 e 2 V no
             boot, o que não atrapalha o boot normal nem a gravação pela USB/OTA.

   ENTRADAS (pull-up interno; LOW = ativo):
     GPIO20 = bandeja de gelo pronto (contato seco ao GND; 1 kΩ em série + 100 nF)
     GPIO21 = PORTA (uma entrada para as duas portas). Lida pelo sinal de 127 V
              da lâmpada, através de um optoacoplador:

        lâmpada do refrigerador (127 V), em série com o interruptor das portas:
          marrom (fase) ──[lâmpada]──┬── cinza ──[interruptor]── azul (neutro)
                                     │
        optoacoplador EM PARALELO COM A LÂMPADA (só tem tensão com a porta aberta):
          marrom ──[47k ½W]──[47k ½W]──┬──► ânodo LED PC817 (pino 1)
                                       │    1N4148 em antiparalelo com o LED
          cinza  ──────────────────────┴──► cátodo LED PC817 (pino 2)
          PC817 coletor (pino 4) ──► GPIO21 (10k ao 3V3 + 4,7 µF ao GND, opcionais)
          PC817 emissor (pino 3) ──► GND
        Porta aberta → interruptor fecha → lâmpada e LED recebem 127 V →
        GPIO21 em LOW. Os pulsos de 60 Hz são segurados por 40 ms no firmware.
        (Com PC814/LTV814, de entrada AC, dispensa o 1N4148.)

   SAÍDAS (módulos de relé — ATIVOS EM HIGH por padrão: pino em 0 V = desligado;
           mude "Relés acionam com" na página para módulos ativos em LOW;
           VCC = 3V3 do ESP, JD-VCC = 5 V, jumper VCC–JD-VCC removido):
     GPIO5  → IN módulo relé 30 A → COMPRESSOR
     GPIO6  → IN módulo relé 10 A → VENTILADOR do evaporador
     GPIO7  → IN módulo relé 10 A → RESISTÊNCIA de degelo (~60 Ω, ~270 W)
     GPIO10 → IN módulo relé 10 A → MOTOR do damper (fio preto ao neutro)
     Os pinos são postos no nível "desligado" antes de virarem saída.
     Se os relés ficarem SEMPRE LIGADOS: (1) confira se o VCC do módulo está
     no 3V3 (com VCC em 5 V, os 3,3 V do pino não apagam o LED do opto);
     (2) se o módulo for ativo em HIGH (jumper H/L), mude "Relés acionam com"
     para 1 na página.
     GPIO8: livre (sem saída de luz; a lâmpada fica no interruptor).

   DAMPER (motor 127 V + chave de posição no came) — ligação original:
     azul (FASE) ──┬──► motor ──► preto ──► placa (fecha ao neutro = motor gira)
                   └──► chave de posição ──► vermelho ──► placa (entrada de sinal)
     O motor gira enquanto o relé liga o preto ao neutro:
          neutro ──► COM do relé (GPIO10), NA ──► preto
     A chave muda de estado a cada meia volta do came (aberto ↔ fechado).
     Leitura do vermelho: outro PC817, igual ao da porta, entre vermelho e neutro:
          vermelho ──[47k ½W]──[47k ½W]──► PC817 pino 1   (1N4148 antiparalelo)
          neutro ──────────────────────► PC817 pino 2
          PC817 pino 4 ──► GPIO4 (10k ao 3V3 + 4,7 µF ao GND, opcionais)
          PC817 pino 3 ──► GND
     Chave fechada → GPIO4 em LOW. O firmware liga o motor e para quando a
     chave indica a posição pedida; se não chegar em "Damper: tempo máximo
     girando" (30 s), desliga, acusa FALHA e tenta de novo em 10 min.
     Não se sabe de fábrica se a chave fecha com o damper aberto ou fechado:
     com "Damper: descobrir o sentido..." = 1 o firmware descobre sozinho pela
     temperatura do refrigerador (ver dmpAprender) e corrige o ajuste.
     O azul é FASE mesmo com o motor parado: desligue a tomada antes de mexer.

   Não usar GPIO9 (strapping, botão BOOT) como entrada.

   AMBIENTE (com "Ambiente: ajuste automático" = 1 e o NTC lido):
     - degelo a cada (horas de compressor) × 1,2 com 20 °C ou menos, × 0,8 com
       30 °C ou mais (ar quente e úmido forma mais gelo), linear no meio;
     - mínimo desligado +0 a +2 min entre 28 e 32 °C (mais tempo para as
       pressões se igualarem com o condensador quente);
     - alerta acima de 43 °C (limite da classe climática T).
   API para outros aparelhos (sem senha se "API de temperaturas aberta" = 1):
     GET /api/temperaturas            → {"amb":24.3,"fz":-18.1,"rf":4.0,"ev":-21.5,...}
     GET /api/temperatura?s=amb       → 24.3   (texto; s = amb, fz, rf ou ev)

  ---------------------------------------------------------------------------
   LÓGICA
  ---------------------------------------------------------------------------
   Estados: RESFRIANDO → DEGELO → GOTEJAMENTO → AGUARDANDO VENTILADOR → RESFRIANDO
   - Resfriando: histerese no freezer e no refrigerador; compressor liga se
     qualquer um pedir; ventilador acompanha o compressor; damper abre só
     quando o refrigerador pede. Mínimo desligado 5 min; espera ao energizar 5 min (ajustável),
     mínimo ligado 3 min. Sem os dois sensores: emergência 20 min / 20 min.
   - Degelo: a cada 8 h de compressor, no máximo a cada 24 h, por botão, ou
     (opcional) por diferença freezer−evaporador por 20 min (≥ 4 h entre degelos).
     Resistência ligada, compressor e ventilador desligados, damper fechado.
     Fim: evaporador ≥ 10 °C + 3 min extras; máximo 40 min; segurança 25 °C;
     sem NTC do evaporador termina por tempo (25 min).
   - Gotejamento: tudo desligado 10 min.
   - Aguardando ventilador: compressor liga; ventilador volta com o evaporador
     abaixo de −5 °C ou após 5 min.

   Interface: http://geladeira.local  (usuário/senha padrão: admin / geladeira)
   REDE — dois modos (escolha na página, em Configurações):
     • Roteador: conecta como estação; se não conectar em 20 s (ou cair por
       2 min) liga também o ponto de acesso "Geladeira-Setup".
     • Só ponto de acesso: não usa roteador. Conecte o celular na rede
       "Geladeira-Setup" (senha padrão geladeira123) e abra http://192.168.4.1
   ATUALIZAÇÃO (OTA):
     • Pela página: Configurações → Atualização do firmware → envie o .bin
       (Sketch → Exportar binário compilado). Endpoint POST /update.
     • Pela IDE Arduino: porta de rede "geladeira" (senha = senha da página).
     Durante a atualização todas as cargas são desligadas.

   A página fica em web/index.html; rode "node tools/build.js" para gerar
   src/pagina.h (gzip) e o simulador. pagina.h já vem gerado.

   PlatformIO (pasta raiz do projeto, onde fica o platformio.ini):
     python -m platformio run                   compila
     python -m platformio run -t upload         grava pela USB
     python -m platformio run -e ota -t upload  grava pela rede
     python -m platformio device monitor        serial 115200
  ===========================================================================
*/

#include <WiFi.h>
#include <WebServer.h>
#include <ESPmDNS.h>
#include <Preferences.h>
#include <Update.h>
#include <ArduinoOTA.h>
#include <time.h>
#include <math.h>
#include "tipos.h"

// ---------------------------------------------------------------- pinos
#define PIN_NTC_FZ     0
#define PIN_NTC_RF     1
#define PIN_NTC_EV     3
#define PIN_NTC_AMB    2   // ambiente (opcional)
#define PIN_GELO      20
#define PIN_PORTA     21   // as duas portas (optoacoplador)
#define PIN_COMP       5
#define PIN_FAN        6
#define PIN_RES        7
#define PIN_DAMPER    10   // motor do damper (relé no fio preto)
#define PIN_DMP_POS    4   // chave de posição do damper (fio vermelho, optoacoplador)

// Polaridade dos relés: configurável na página ("Relés acionam com").
//   1 = HIGH (padrão: os módulos desta geladeira acionam com 3,3 V no IN)
//   0 = LOW  (módulo com optoacoplador ativo em LOW)
// Fica salva em Preferences e é lida ANTES de configurar os pinos no boot.

#define AP_SSID   "Geladeira-Setup"
#define AP_SENHA  "geladeira123"
#define HOSTNAME  "geladeira"
#define VERSAO    "1.4.0"
// Potência do Wi-Fi. O Super Mini não funciona em 19,5 dBm (padrão).
// Se a rede ainda não aparecer, tente WIFI_POWER_5dBm.
#define WIFI_TX   WIFI_POWER_8_5dBm

// Constantes fixas da especificação
static const uint32_t EMERG_CICLO_S      = 20UL * 60;   // 20 min liga / 20 min desliga
static const uint32_t RF_FALHA_JANELA_S  = 30UL * 60;   // sem NTC do refrigerador: damper aberto
static const uint32_t RF_FALHA_ABERTO_S  = 10UL * 60;   //   10 min a cada 30 min
static const uint32_t DELTA_TEMPO_S      = 20UL * 60;   // diferença mantida por 20 min
static const uint32_t DELTA_MIN_ENTRE_S  = 4UL * 3600;  // no mínimo 4 h entre degelos
static const uint32_t DMP_REPETE_MS      = 10UL * 60000;// damper em falha: nova tentativa a cada 10 min
static const uint32_t DMP_OBS_MS         = 20UL * 60000;// aprendizado: janela de observação com o damper "aberto"
static const float    DMP_OBS_BOM        = 0.5f;        //   refrigerador caiu ≥ 0,5 °C → sentido certo
static const float    DMP_OBS_RUIM       = 0.2f;        //   caiu < 0,2 °C → indício de sentido trocado
static const float    DMP_OBS_FECH       = 1.0f;        //   "fechado" e caiu ≥ 1 °C abaixo do alvo → trocado
static const uint32_t DEBOUNCE_MS        = 50;
static const int      LOG_N              = 25;

// ===================================================================
//  CONFIGURAÇÕES (editáveis na web, salvas em Preferences)
// ===================================================================

enum {
  P_FZ_SET, P_FZ_HIST, P_RF_SET, P_RF_HIST, P_MIN_OFF, P_MIN_ON,
  P_DG_HORAS, P_DG_MAXH, P_DG_FIM, P_DG_EXTRA, P_DG_MAX, P_DG_SEG, P_DG_SEMSENS, P_DG_DELTA,
  P_GOTEJ, P_FAN_EVAP, P_FAN_MAX,
  P_DMP_MAX, P_DMP_ESPERA, P_DMP_INV, P_DMP_AUTO,
  P_PORTA_FAN, P_PORTA_ALERTA,
  P_R25, P_BETA, P_RSERIE, P_VCC, P_OFF_FZ, P_OFF_RF, P_OFF_EV, P_FILTRO,
  P_PORTA_INV, P_GELO_INV, P_RELE_HIGH, P_ESP_LIGAR, P_PORTA_ON,
  P_AMB_ON, P_AMB_AUTO, P_AMB_R25, P_AMB_BETA, P_AMB_RS, P_OFF_AMB, P_API_ABERTA,
  P_N
};

Param P[P_N] = {
  {"fzSet",   "Freezer: temperatura alvo",                 "°C", -18,  -26, -12, 0.5},
  {"fzHist",  "Freezer: histerese (±)",                    "°C", 1.5,  0.5, 4,   0.1},
  {"rfSet",   "Refrigerador: temperatura alvo",            "°C", 4,    1,   10,  0.5},
  {"rfHist",  "Refrigerador: histerese (±)",               "°C", 1.5,  0.5, 4,   0.1},
  {"minOff",  "Compressor: mínimo desligado",              "min", 5,   3,   15,  1},
  {"minOn",   "Compressor: mínimo ligado",                 "min", 3,   1,   15,  1},
  {"dgHoras", "Degelo a cada (horas de compressor)",       "h",  8,    4,   16,  0.5},
  {"dgMaxH",  "Degelo no máximo a cada",                   "h",  24,   8,   48,  1},
  {"dgFim",   "Degelo termina com evaporador a",           "°C", 10,   3,   20,  0.5},
  {"dgExtra", "Degelo: tempo extra após a temperatura",    "min", 3,   0,   15,  1},
  {"dgMax",   "Degelo: duração máxima",                    "min", 40,  15,  60,  1},
  {"dgSeg",   "Degelo: segurança (evaporador)",            "°C", 25,   15,  35,  1},
  {"dgSemSen","Degelo sem NTC do evaporador",              "min", 25,  10,  45,  1},
  {"dgDelta", "Degelo por freezer−evaporador (0=desl.)",   "°C", 0,    0,   30,  0.5},
  {"gotej",   "Gotejamento",                               "min", 10,  2,   20,  1},
  {"fanEvap", "Ventilador volta com evaporador abaixo de", "°C", -5,   -15, 0,   0.5},
  {"fanMax",  "Ventilador volta no máximo após",           "min", 5,   1,   15,  1},
  {"dmpMax",  "Damper: tempo máximo girando",              "s",  30,   5,   120, 1},
  {"dmpEsp",  "Damper: espera entre movimentos",           "s",  20,   5,   120, 1},
  {"dmpInv",  "Damper: chave fechada = aberto (1) / fechado (0)","",1, 0,   1,   1},
  {"dmpAuto", "Damper: descobrir o sentido da chave pela temperatura (1=sim)","",1,0,1,1},
  {"portaFan","Ventilador parado c/ porta aberta","min", 2, 0,   5,   0.5},
  {"portaAl", "Alerta de porta aberta após",               "min", 2,   1,   10,  1},
  {"r25",     "NTC: resistência a 25 °C",                  "Ω",  2700, 1000,50000,10},
  {"beta",    "NTC: Beta",                                 "",   3950, 2500,5000,1},
  {"rSerie",  "Resistor do divisor (ao GND)",              "Ω",  5100, 1000,47000,10},
  {"vcc",     "Tensão real do 3V3",                        "mV", 3300, 3000,3600,1},
  {"offFz",   "Correção NTC freezer",                      "°C", 0,    -5,  5,   0.1},
  {"offRf",   "Correção NTC refrigerador",                 "°C", 0,    -5,  5,   0.1},
  {"offEv",   "Correção NTC evaporador",                   "°C", 0,    -5,  5,   0.1},
  {"filtro",  "Filtro dos NTCs (0,05 lento … 1 sem filtro)","",  0.2,  0.05,1,   0.05},
  {"portaInv","Porta aberta = contato fechado (1) / aberto (0)","",1,  0,   1,   1},
  {"geloInv", "Gelo pronto = contato fechado (1) / aberto (0)","", 1,  0,   1,   1},
  {"releHigh","Relés acionam com HIGH (1) / LOW (0)",      "",   1,    0,   1,   1},
  {"espLig",  "Compressor: espera ao energizar",           "min", 5,   0,   15,  0.5},
  {"portaOn", "Ler sensor de porta (1=sim, 0=desligado)",  "",   1,    0,   1,   1},
  {"ambOn",   "NTC ambiente instalado (1=sim)",            "",   1,    0,   1,   1},
  {"ambAuto", "Ambiente: ajuste automático (1=sim)",       "",   1,    0,   1,   1},
  {"ambR25",  "NTC ambiente: resistência a 25 °C",         "Ω",  2700, 1000,100000,10},
  {"ambBeta", "NTC ambiente: Beta",                        "",   3950, 2500,5000,1},
  {"ambRs",   "NTC ambiente: resistor do divisor",         "Ω",  5100, 1000,100000,10},
  {"offAmb",  "Correção NTC ambiente",                     "°C", 0,    -5,  5,   0.1},
  {"apiAb",   "API de temperaturas aberta, sem senha (1=sim)","", 1,   0,   1,   1},
};

#define CFG(i) (P[i].v)

String wifiSsid, wifiSenha, webUser = "admin", webSenha = "geladeira", apSenha = AP_SENHA;
uint8_t wifiModo = 0;   // 0 = roteador (AP se falhar), 1 = só ponto de acesso
bool otaAtivo = false;

Preferences prefs;
WebServer server(80);

// ===================================================================
//  LOG (anel com os últimos 25 eventos)
// ===================================================================
Evento logBuf[LOG_N];
int logIni = 0, logQtd = 0;

// ===================================================================
//  HISTÓRICO (24 h, um ponto a cada 5 min) para o gráfico da página
// ===================================================================
static const int HIST_N = 288;
static const uint32_t HIST_PASSO_S = 300;
Ponto hist[HIST_N];
int histIni = 0, histQtd = 0;
uint8_t histFlags = 0;  // bits acumulados no período: 1 comp, 2 fan, 4 resistência, 8 damper, 16 porta

bool horaValida() { return time(nullptr) > 1700000000; }

void logEvt(const char* fmt, ...) {
  char buf[96];
  va_list ap; va_start(ap, fmt); vsnprintf(buf, sizeof(buf), fmt, ap); va_end(ap);
  int idx = (logIni + logQtd) % LOG_N;
  if (logQtd == LOG_N) { logIni = (logIni + 1) % LOG_N; idx = (logIni + LOG_N - 1) % LOG_N; }
  else logQtd++;
  logBuf[idx].up = millis() / 1000;
  logBuf[idx].ep = horaValida() ? time(nullptr) : 0;
  strncpy(logBuf[idx].msg, buf, sizeof(logBuf[idx].msg) - 1);
  logBuf[idx].msg[sizeof(logBuf[idx].msg) - 1] = 0;
  Serial.printf("[%lu] %s\n", (unsigned long)(millis() / 1000), buf);
}

// ===================================================================
//  SENSORES NTC
// ===================================================================

Sensor sFz("freezer", PIN_NTC_FZ, P_OFF_FZ, P_RSERIE, P_R25, P_BETA);
Sensor sRf("refrigerador", PIN_NTC_RF, P_OFF_RF, P_RSERIE, P_R25, P_BETA);
Sensor sEv("evaporador", PIN_NTC_EV, P_OFF_EV, P_RSERIE, P_R25, P_BETA);
Sensor sAmb("ambiente", PIN_NTC_AMB, P_OFF_AMB, P_AMB_RS, P_AMB_R25, P_AMB_BETA);

// Converte a tensão do divisor em °C (equação Beta). NTC no 3V3, resistor ao GND:
//   V = Vcc · Rs / (Rntc + Rs)  →  Rntc = Rs · (Vcc − V) / V
float ntcParaC(const Sensor& s, float mv) {
  float r = CFG(s.rsIdx) * (CFG(P_VCC) - mv) / mv;
  float invT = 1.0f / 298.15f + logf(r / CFG(s.r25Idx)) / CFG(s.betaIdx);
  return 1.0f / invT - 273.15f;
}

void lerSensor(Sensor& s) {
  uint32_t soma = 0;
  for (int i = 0; i < 8; i++) soma += analogReadMilliVolts(s.pino);
  s.mv = soma / 8.0f;

  bool ruim = false;
  const char* motivo = "";
  float t = NAN;
  // Aberto: o 5k1 puxa o pino a 0 V. Curto: pino no 3V3 (o ADC do C3 satura
  // perto de 2,9 V — acima disso a leitura não é confiável).
  if (s.mv < 40)             { ruim = true; motivo = "aberto"; }
  else if (s.mv >= 2900)     { ruim = true; motivo = "em curto"; }
  else {
    t = ntcParaC(s, s.mv) + CFG(s.offIdx);
    if (t < -45)      { ruim = true; motivo = "aberto"; }
    else if (t > 60)  { ruim = true; motivo = "em curto"; }
  }

  if (ruim) {
    s.bons = 0;
    if (s.ruins < 255) s.ruins++;
    if (s.ruins >= 5) {
      // Loga só na transição (ou na primeira vez, se já começou com defeito).
      if (s.ok || !s.validou) logEvt("FALHA: NTC do %s %s (%.0f mV)", s.nome, motivo, s.mv);
      s.ok = false; s.validou = true; s.falha = motivo;
    }
  } else {
    s.ruins = 0;
    if (isnan(s.t)) s.t = t; else s.t += CFG(P_FILTRO) * (t - s.t);
    if (!s.ok) {
      if (++s.bons >= 5) {
        if (s.validou) logEvt("NTC do %s normalizado (%.1f °C)", s.nome, s.t);
        s.ok = true; s.validou = true; s.falha = "";
      }
    }
  }
}

// ===================================================================
//  ENTRADAS COM DEBOUNCE
// ===================================================================
Entrada eGelo(PIN_GELO), ePorta(PIN_PORTA), eDmp(PIN_DMP_POS);

// Detector de tensão AC (optoacoplador) na porta: muitos módulos dão pulsos de
// 60 Hz em vez de nível contínuo. Um LOW visto nos últimos 40 ms conta como
// "fechado"; depois vem o debounce normal de 50 ms. Para contato seco não muda nada.
static const uint32_t SEGURA_LOW_MS = 40;

void lerEntrada(Entrada& e, uint32_t agora) {
  bool low = digitalRead(e.pino) == LOW;
  if (low) { e.ultLow = agora; e.viuLow = true; }
  bool fechado = low || (e.viuLow && agora - e.ultLow < SEGURA_LOW_MS);
  if (fechado != e.ultimo) { e.ultimo = fechado; e.mudou = agora; }
  else if (fechado != e.estavel && agora - e.mudou >= DEBOUNCE_MS) e.estavel = fechado;
}

// ===================================================================
//  ESTADO DO CONTROLE
// ===================================================================
const char* NOME_ESTADO[] = {"Resfriando", "Degelo", "Gotejamento", "Aguardando ventilador"};

Estado estado = RESFRIANDO;
uint32_t estadoDesde = 0;

bool comp = false, fan = false, res = false, luz = false;
uint32_t compMudou = 0;          // millis da última troca do compressor (boot conta como desligado)
uint32_t compLigouEm = 0;
bool fzPede = false, rfPede = false;
bool emergencia = false;

// Contadores (segundos), salvos a cada 10 min
uint32_t compSegTotal = 0;       // horas de compressor (total)
uint32_t compSegDesdeDg = 0;     // compressor desde o último degelo
uint32_t segDesdeDg = 0;         // tempo desde o último degelo
uint32_t segUp = 0;              // segundos de controle desde o boot
uint32_t deltaSeg = 0;           // tempo com freezer−evaporador acima do limite

// Degelo
bool dgPendente = false;
char dgPendMotivo[40] = "";
uint8_t dgFase = 0;              // 0 = aquecendo, 1 = tempo extra
uint32_t dgAtingiuEm = 0;        // millis em que chegou à temperatura de fim
float dgTmax = -99;
char dgMotivoIni[40] = "";
// Resultado do último degelo
uint32_t ultDur = 0, ultAte = 0; // s
float ultTmax = NAN;
String ultMotivo = "—", ultInicio = "—";

// Damper
bool dmpAberto = false;          // posição lida na chave do came
bool dmpAlvo = false;            // posição pedida pelo controle
bool dmpGirando = false;         // relé do motor ligado
bool dmpMeta = false;            // posição buscada no movimento atual
uint32_t dmpIni = 0, dmpUltMov = 0;
bool dmpTeste = false;
bool dmpFalha = false;           // não chegou à posição no tempo máximo
// Aprendizado do sentido da chave (ver dmpAprender)
bool dmpObs = false;             // observando uma janela
bool dmpObsAberto = false;       // posição lida durante a janela
uint32_t dmpObsIni = 0;
float dmpObsRf = 0;
uint8_t dmpRuins = 0;            // janelas seguidas sem o refrigerador esfriar
bool dmpConfirmado = false;      // já viu o refrigerador esfriar com o damper "aberto"
bool dmpTrocou = false;          // já inverteu o sentido sozinho (só uma vez até confirmar)
bool dmpAlerta = false;          // não esfria em nenhum dos sentidos

// Portas / luz
bool porta = false, gelo = false;   // porta = qualquer uma das duas
uint32_t portaDesde = 0;
bool alertaPorta = false;
// "luz" só informa a página (animação): a lâmpada acende pelo interruptor,
// junto com a porta, sem passar pelo controlador.

// ===================================================================
//  SAÍDAS
// ===================================================================
// Nível do pino para o relé ligado/desligado, conforme a polaridade configurada.
uint8_t nivelRele(bool ligado) {
  bool alto = CFG(P_RELE_HIGH) > 0.5f;
  return (ligado == alto) ? HIGH : LOW;
}

void aplicarSaidas() {
  // Intertravamento: resistência e compressor/ventilador nunca juntos.
  if (res) { comp = false; fan = false; }
  if (otaAtivo) { comp = fan = res = dmpGirando = false; }
  digitalWrite(PIN_COMP, nivelRele(comp));
  digitalWrite(PIN_FAN,  nivelRele(fan));
  digitalWrite(PIN_RES,  nivelRele(res));
  digitalWrite(PIN_DAMPER, nivelRele(dmpGirando));
}

uint32_t compTempoNoEstado(uint32_t agora) { return agora - compMudou; }

// Espera ao energizar (separada do mínimo desligado): depois de uma queda de
// energia o compressor precisa de alguns minutos para as pressões se igualarem.
uint32_t bootEsperaAte = 0;   // millis até quando o compressor não pode ligar
bool esperandoBoot(uint32_t agora) { return (int32_t)(bootEsperaAte - agora) > 0; }

// ------------------------------------------------------------ ambiente
bool ambUsado() { return CFG(P_AMB_ON) > 0.5f && sAmb.ok; }
bool ambAjusta() { return CFG(P_AMB_AUTO) > 0.5f && ambUsado(); }
// Degelo: × 1,2 com ≤ 20 °C, × 0,8 com ≥ 30 °C, linear no meio.
float fatorDegelo() {
  if (!ambAjusta()) return 1;
  return constrain(1.2f - 0.04f * (sAmb.t - 20), 0.8f, 1.2f);
}
float dgHorasEf() { return CFG(P_DG_HORAS) * fatorDegelo(); }
// Mínimo desligado: +0 a +2 min entre 28 e 32 °C.
float minOffEf() {
  if (!ambAjusta()) return CFG(P_MIN_OFF);
  return CFG(P_MIN_OFF) + constrain((sAmb.t - 28) * 0.5f, 0.0f, 2.0f);
}
bool alertaAmb = false;

// Liga/desliga o compressor respeitando os tempos mínimos. Retorna o estado real.
bool pedirCompressor(bool quer, uint32_t agora) {
  if (quer == comp) return comp;
  uint32_t dt = compTempoNoEstado(agora);
  if (quer && dt < minOffEf() * 60000UL) return comp;
  if (quer && esperandoBoot(agora)) return comp;
  if (!quer && dt < CFG(P_MIN_ON) * 60000UL) return comp;
  comp = quer;
  compMudou = agora;
  if (comp) compLigouEm = agora;
  return comp;
}

void irPara(Estado e, uint32_t agora) {
  logEvt("Estado: %s → %s", NOME_ESTADO[estado], NOME_ESTADO[e]);
  estado = e;
  estadoDesde = agora;
}

// ------------------------------------------------------------ persistência
void salvarContadores() {
  prefs.putUInt("compS", compSegTotal);
  prefs.putUInt("compDg", compSegDesdeDg);
  prefs.putUInt("segDg", segDesdeDg);
}

String agoraTexto() {
  if (!horaValida()) {
    uint32_t s = millis() / 1000;
    char b[24]; snprintf(b, sizeof(b), "boot+%luh%02lum", (unsigned long)(s / 3600), (unsigned long)(s / 60 % 60));
    return b;
  }
  time_t t = time(nullptr); struct tm tm; localtime_r(&t, &tm);
  char b[24]; strftime(b, sizeof(b), "%d/%m %H:%M", &tm);
  return b;
}

// ===================================================================
//  DEGELO
// ===================================================================
void pedirDegelo(const char* motivo) {
  if (estado != RESFRIANDO || dgPendente) return;
  dgPendente = true;
  strncpy(dgPendMotivo, motivo, sizeof(dgPendMotivo) - 1);
  logEvt("Degelo solicitado (%s)", motivo);
}

void iniciarDegelo(uint32_t agora) {
  dgPendente = false;
  strncpy(dgMotivoIni, dgPendMotivo, sizeof(dgMotivoIni) - 1);
  dgFase = 0;
  dgTmax = sEv.ok ? sEv.t : -99;
  dgAtingiuEm = 0;
  comp = false; compMudou = agora;
  fan = false;
  res = true;
  ultInicio = agoraTexto();
  irPara(DEGELO, agora);
  logEvt("Degelo iniciado: %s, evaporador %s", dgMotivoIni,
         sEv.ok ? String(sEv.t, 1).c_str() : "sem sensor");
}

void terminarDegelo(const char* motivo, uint32_t agora) {
  res = false;
  ultDur = (agora - estadoDesde) / 1000;
  ultAte = dgAtingiuEm ? (dgAtingiuEm - estadoDesde) / 1000 : 0;
  ultTmax = dgTmax > -99 ? dgTmax : NAN;
  ultMotivo = motivo;
  prefs.putUInt("ldDur", ultDur);
  prefs.putUInt("ldAte", ultAte);
  prefs.putFloat("ldTmax", ultTmax);
  prefs.putString("ldMot", ultMotivo);
  prefs.putString("ldIni", ultInicio);
  compSegDesdeDg = 0; segDesdeDg = 0; deltaSeg = 0;
  salvarContadores();
  logEvt("Degelo terminado por %s em %lu min %02lu s", motivo,
         (unsigned long)(ultDur / 60), (unsigned long)(ultDur % 60));
  irPara(GOTEJAMENTO, agora);
}

void pararDegelo(uint32_t agora) {
  if (estado == DEGELO) terminarDegelo("manual", agora);
  else if (dgPendente) { dgPendente = false; logEvt("Degelo pendente cancelado"); }
}

// ===================================================================
//  CONTROLE (chamado 1×/s)
// ===================================================================
void controle(uint32_t agora) {
  segUp++;
  segDesdeDg++;
  if (comp) { compSegTotal++; compSegDesdeDg++; }
  if (segUp % 600 == 0) salvarContadores();

  // ---------- demanda com histerese
  if (sFz.ok) {
    if (sFz.t > CFG(P_FZ_SET) + CFG(P_FZ_HIST)) fzPede = true;
    else if (sFz.t < CFG(P_FZ_SET) - CFG(P_FZ_HIST)) fzPede = false;
  }
  if (sRf.ok) {
    if (sRf.t > CFG(P_RF_SET) + CFG(P_RF_HIST)) rfPede = true;
    else if (sRf.t < CFG(P_RF_SET) - CFG(P_RF_HIST)) rfPede = false;
  }
  bool cicloEmerg = (segUp / EMERG_CICLO_S) % 2 == 0;            // 20 min liga / 20 desliga
  bool cicloRf = (segUp % RF_FALHA_JANELA_S) < RF_FALHA_ABERTO_S; // 10 de cada 30 min
  bool fzPedeEf = sFz.ok ? fzPede : cicloEmerg;
  bool rfPedeEf = sRf.ok ? rfPede : cicloRf;
  bool novaEmerg = !sFz.ok && !sRf.ok && sFz.validou && sRf.validou;
  if (novaEmerg != emergencia) {
    emergencia = novaEmerg;
    logEvt(emergencia ? "EMERGÊNCIA: sem NTC do freezer e do refrigerador — ciclo 20/20 min"
                      : "Saindo do modo de emergência");
  }
  bool querComp = emergencia ? cicloEmerg : (fzPedeEf || rfPedeEf);

  // ---------- porta do freezer pausa o ventilador
  bool pausaFan = porta && (agora - portaDesde) < CFG(P_PORTA_FAN) * 60000UL;

  uint32_t noEstado = agora - estadoDesde;

  switch (estado) {
    case RESFRIANDO: {
      res = false;
      pedirCompressor(querComp, agora);
      fan = comp && !pausaFan;
      dmpAlvo = rfPedeEf;

      // ---- gatilhos de degelo
      if (compSegDesdeDg >= dgHorasEf() * 3600) pedirDegelo("horas de compressor");
      else if (segDesdeDg >= CFG(P_DG_MAXH) * 3600) pedirDegelo("limite de tempo");
      if (CFG(P_DG_DELTA) > 0 && sFz.ok && sEv.ok && comp && fan &&
          (sFz.t - sEv.t) > CFG(P_DG_DELTA)) deltaSeg++;
      else deltaSeg = 0;
      if (deltaSeg >= DELTA_TEMPO_S && segDesdeDg >= DELTA_MIN_ENTRE_S) {
        deltaSeg = 0;
        pedirDegelo("freezer−evaporador alta");
      }
      // Só desliga o compressor para o degelo depois do tempo mínimo ligado.
      if (dgPendente && (!comp || compTempoNoEstado(agora) >= CFG(P_MIN_ON) * 60000UL))
        iniciarDegelo(agora);
      break;
    }

    case DEGELO: {
      comp = false; fan = false; res = true;
      dmpAlvo = false;
      if (sEv.ok && sEv.t > dgTmax) dgTmax = sEv.t;
      if (sEv.ok && sEv.t >= CFG(P_DG_SEG)) { terminarDegelo("SEGURANÇA", agora); break; }
      if (noEstado >= CFG(P_DG_MAX) * 60000UL) { terminarDegelo("TEMPO MÁXIMO", agora); break; }
      if (sEv.ok) {
        if (dgFase == 0 && sEv.t >= CFG(P_DG_FIM)) {
          dgFase = 1; dgAtingiuEm = agora;
          logEvt("Degelo: evaporador a %.1f °C em %lu min, +%.0f min extras",
                 sEv.t, (unsigned long)(noEstado / 60000), CFG(P_DG_EXTRA));
        }
        if (dgFase == 1 && agora - dgAtingiuEm >= CFG(P_DG_EXTRA) * 60000UL) {
          terminarDegelo("temperatura", agora); break;
        }
      } else if (noEstado >= CFG(P_DG_SEMSENS) * 60000UL) {
        terminarDegelo("tempo (sem NTC do evaporador)", agora); break;
      }
      break;
    }

    case GOTEJAMENTO:
      comp = false; fan = false; res = false;
      dmpAlvo = false;
      if (noEstado >= CFG(P_GOTEJ) * 60000UL) irPara(AGUARDA_FAN, agora);
      break;

    case AGUARDA_FAN: {
      res = false;
      pedirCompressor(true, agora);  // respeita o mínimo desligado
      fan = false;
      dmpAlvo = rfPedeEf;
      if (comp) {
        bool frio = sEv.ok && sEv.t < CFG(P_FAN_EVAP);
        bool tempo = agora - compLigouEm >= CFG(P_FAN_MAX) * 60000UL;
        if (frio || tempo) {
          logEvt("Ventilador liberado (%s)", frio ? "evaporador frio" : "tempo");
          irPara(RESFRIANDO, agora);
          fan = !pausaFan;
        }
      }
      break;
    }
  }

  // Segurança extra: evaporador quente demais desliga a resistência em qualquer estado.
  if (res && sEv.ok && sEv.t >= CFG(P_DG_SEG) + 5) res = false;

  dmpAprender(agora);

  // ---------- ambiente acima do limite da classe climática
  bool quente = ambUsado() && sAmb.t > (alertaAmb ? 41.0f : 43.0f);
  if (quente != alertaAmb) {
    alertaAmb = quente;
    if (quente) logEvt("ALERTA: ambiente a %.1f °C (acima de 43 °C)", sAmb.t);
    else logEvt("Ambiente voltou a %.1f °C", sAmb.t);
  }
  aplicarSaidas();

  // ---------- histórico
  histFlags |= (comp ? 1 : 0) | (fan ? 2 : 0) | (res ? 4 : 0) | (dmpAberto ? 8 : 0) | (porta ? 16 : 0);
  if (segUp % HIST_PASSO_S == 0) {
    auto q = [](Sensor& s) -> int16_t { return s.ok ? (int16_t)lroundf(s.t * 10) : INT16_MIN; };
    int idx = (histIni + histQtd) % HIST_N;
    if (histQtd == HIST_N) histIni = (histIni + 1) % HIST_N; else histQtd++;
    hist[idx] = {q(sFz), q(sRf), q(sEv), histFlags};
    histFlags = 0;
  }
}

// ===================================================================
//  DAMPER: DESCOBRE O SENTIDO DA CHAVE PELA TEMPERATURA (1×/s)
// ===================================================================
// Com compressor e ventilador ligados e o damper lido como "aberto", o ar frio
// do evaporador entra no refrigerador e ele esfria. Dois indícios de chave lida
// ao contrário (duas janelas seguidas de 20 min): "aberto" e o refrigerador não
// cai nem 0,2 °C; ou "fechado", já abaixo do alvo, e ainda cai ≥ 1 °C. Então
// inverte "Damper: chave fechada = aberto" e salva. O damper então se move
// para a posição certa sozinho. Se cair ≥ 0,5 °C, o sentido está confirmado.
// Se depois de inverter também não esfriar, avisa (damper/duto com problema)
// e não troca de novo até ver o refrigerador esfriar.
void dmpAprender(uint32_t agora) {
  bool base = CFG(P_DMP_AUTO) > 0.5f && estado == RESFRIANDO && sRf.ok && !dmpGirando && !dmpFalha &&
              comp && fan && !porta && (!sEv.ok || sEv.t < -10) && agora - dmpUltMov > 60000UL;
  if (!base || (dmpObs && dmpAberto != dmpObsAberto)) {
    // O refrigerador chegou ao alvo antes dos 20 min: também prova que esfriou.
    if (dmpObs && dmpObsAberto && sRf.ok && dmpObsRf - sRf.t >= DMP_OBS_BOM) dmpResultado(true, dmpObsRf - sRf.t);
    dmpObs = false;
    if (!base) return;
  }
  if (!dmpObs) { dmpObs = true; dmpObsAberto = dmpAberto; dmpObsIni = agora; dmpObsRf = sRf.t; return; }
  float queda = dmpObsRf - sRf.t;
  if (dmpObsAberto) {
    if (queda >= DMP_OBS_BOM) { dmpResultado(true, queda); dmpObs = false; return; }
    if (agora - dmpObsIni < DMP_OBS_MS) return;
    dmpObs = false;
    if (queda < DMP_OBS_RUIM) dmpResultado(false, queda);
  } else {
    // "Fechado", refrigerador já abaixo do alvo e ainda caindo rápido: o ar
    // frio está entrando, então o damper está aberto de verdade.
    if (agora - dmpObsIni < DMP_OBS_MS) return;
    dmpObs = false;
    if (queda >= DMP_OBS_FECH && sRf.t < CFG(P_RF_SET) - CFG(P_RF_HIST)) dmpResultado(false, queda);
  }
}

void dmpResultado(bool esfriou, float queda) {
  if (esfriou) {
    dmpRuins = 0; dmpTrocou = false;
    if (dmpAlerta) logEvt("Damper: refrigerador voltou a esfriar");
    dmpAlerta = false;
    if (!dmpConfirmado) logEvt("Damper: sentido da chave confirmado (refrigerador caiu %.1f °C)", queda);
    dmpConfirmado = true;
    return;
  }
  if (dmpObsAberto) logEvt("Damper \"aberto\" há 20 min e o refrigerador caiu só %.2f °C", queda);
  else logEvt("Damper \"fechado\" e o refrigerador caiu %.1f °C em 20 min abaixo do alvo", queda);
  if (++dmpRuins < 2) return;
  dmpRuins = 0;
  if (!dmpTrocou) {
    P[P_DMP_INV].v = CFG(P_DMP_INV) > 0.5f ? 0 : 1;
    prefs.putFloat(P[P_DMP_INV].key, P[P_DMP_INV].v);
    dmpTrocou = true; dmpConfirmado = false;
    logEvt("Damper: sentido da chave invertido automaticamente (chave fechada = %s)",
           CFG(P_DMP_INV) > 0.5f ? "aberto" : "fechado");
  } else if (!dmpAlerta) {
    dmpAlerta = true;
    logEvt("ALERTA: refrigerador não esfria com o damper em nenhum sentido (damper travado ou duto com gelo?)");
  }
}

// ===================================================================
//  DAMPER (chamado a cada volta do loop)
// ===================================================================
void damperTick(uint32_t agora) {
  lerEntrada(eDmp, agora);
  // dmpInv = 1: chave fechada (GPIO4 em LOW) = damper aberto.
  dmpAberto = eDmp.estavel == (CFG(P_DMP_INV) > 0.5f);

  if (dmpGirando) {
    if (dmpAberto == dmpMeta) {
      dmpGirando = false; dmpFalha = false; aplicarSaidas();
      logEvt("Damper %s (%.1f s)", dmpAberto ? "aberto" : "fechado", (agora - dmpIni) / 1000.0f);
    } else if (agora - dmpIni >= CFG(P_DMP_MAX) * 1000UL) {
      dmpGirando = false; dmpFalha = true; aplicarSaidas();
      logEvt("FALHA: damper não chegou a %s em %.0f s (chave/fio vermelho?)",
             dmpMeta ? "aberto" : "fechado", CFG(P_DMP_MAX));
    }
    return;
  }
  if (agora - dmpUltMov < CFG(P_DMP_ESPERA) * 1000UL) return;
  if (dmpFalha && !dmpTeste && agora - dmpUltMov < DMP_REPETE_MS) return;
  if (!dmpTeste && dmpAberto == dmpAlvo) return;
  dmpMeta = dmpTeste ? !dmpAberto : dmpAlvo;
  dmpTeste = false;
  dmpGirando = true;
  dmpIni = dmpUltMov = agora;
  logEvt("Damper: motor ligado → %s", dmpMeta ? "abrir" : "fechar");
  aplicarSaidas();
}

// ===================================================================
//  PORTAS, LUZ E GELO
// ===================================================================
void portasTick(uint32_t agora) {
  lerEntrada(ePorta, agora);
  lerEntrada(eGelo, agora);
  // portaInv = 1: entrada em LOW (optoacoplador conduzindo) = porta aberta.
  bool p = CFG(P_PORTA_ON) > 0.5f && ePorta.estavel == (CFG(P_PORTA_INV) > 0.5f);
  bool g = eGelo.estavel == (CFG(P_GELO_INV) > 0.5f);

  if (p != porta) {
    porta = p;
    if (p) { portaDesde = agora; alertaPorta = false; }
    else if (alertaPorta) logEvt("Porta fechada após %lu min", (unsigned long)((agora - portaDesde) / 60000));
  }
  if (porta && !alertaPorta && agora - portaDesde >= CFG(P_PORTA_ALERTA) * 60000UL) {
    alertaPorta = true;
    logEvt("ALERTA: porta aberta há %.0f min", CFG(P_PORTA_ALERTA));
  }
  if (g != gelo) { gelo = g; if (g) logEvt("Gelo pronto"); }
  luz = porta;
}

// ===================================================================
//  CONFIGURAÇÃO: carregar / salvar
// ===================================================================
// O Preferences do core imprime "[E] ... NOT_FOUND" ao ler uma chave que
// nunca foi salva (primeiro boot). Só lemos as que existem.
float    lerFloat(const char* k, float d)        { return prefs.isKey(k) ? prefs.getFloat(k, d) : d; }
String   lerString(const char* k, const char* d) { return prefs.isKey(k) ? prefs.getString(k, d) : String(d); }
uint8_t  lerUChar(const char* k, uint8_t d)      { return prefs.isKey(k) ? prefs.getUChar(k, d) : d; }
bool     lerBool(const char* k, bool d)          { return prefs.isKey(k) ? prefs.getBool(k, d) : d; }
uint32_t lerUInt(const char* k, uint32_t d)      { return prefs.isKey(k) ? prefs.getUInt(k, d) : d; }

void carregarConfig() {
  for (int i = 0; i < P_N; i++) {
    float v = lerFloat(P[i].key, P[i].padrao);
    if (isnan(v) || v < P[i].minimo || v > P[i].maximo) v = P[i].padrao;
    P[i].v = v;
  }
  wifiSsid = lerString("ssid", "");
  wifiSenha = lerString("pass", "");
  webUser = lerString("wuser", "admin");
  webSenha = lerString("wpass", "geladeira");
  apSenha = lerString("apsenha", AP_SENHA);
  if (apSenha.length() < 8) apSenha = AP_SENHA;
  wifiModo = lerUChar("wmodo", 0);
  compSegTotal = lerUInt("compS", 0);
  compSegDesdeDg = lerUInt("compDg", 0);
  segDesdeDg = lerUInt("segDg", 0);
  ultDur = lerUInt("ldDur", 0);
  ultAte = lerUInt("ldAte", 0);
  ultTmax = lerFloat("ldTmax", NAN);
  ultMotivo = lerString("ldMot", "—");
  ultInicio = lerString("ldIni", "—");
}

// ===================================================================
//  WI-FI
// ===================================================================
bool apAtivo = false;
uint32_t wifiPerdidoEm = 0, staConectouEm = 0;

void ligarAP() {
  if (apAtivo) return;
  bool sta = wifiModo == 0 && wifiSsid.length();
  WiFi.mode(sta ? WIFI_AP_STA : WIFI_AP);
  bool ok = WiFi.softAP(AP_SSID, apSenha.c_str(), 6);   // canal 6
  // ESP32-C3 Super Mini: com potência máxima a antena/regulador da placa
  // falham e a rede não aparece. 8,5 dBm resolve e alcança a casa toda.
  WiFi.setTxPower(WIFI_TX);
  apAtivo = true;
  logEvt("Ponto de acesso %s %s (192.168.4.1, %.1f dBm)", AP_SSID,
         ok ? "ativo" : "FALHOU", WiFi.getTxPower() / 4.0f);
}

void wifiIniciar() {
  WiFi.setHostname(HOSTNAME);
  if (wifiModo == 1 || wifiSsid.length() == 0) { ligarAP(); return; }
  WiFi.mode(WIFI_STA);
  WiFi.setAutoReconnect(true);
  WiFi.begin(wifiSsid.c_str(), wifiSenha.c_str());
  WiFi.setTxPower(WIFI_TX);
  uint32_t t0 = millis();
  while (WiFi.status() != WL_CONNECTED && millis() - t0 < 20000) {
    delay(100);
    // Os relés já estão desligados; só esperamos.
  }
  if (WiFi.status() == WL_CONNECTED) {
    logEvt("Wi-Fi conectado: %s", WiFi.localIP().toString().c_str());
    staConectouEm = millis();
  } else {
    logEvt("Wi-Fi não conectou em 20 s");
    ligarAP();
  }
}

void wifiTick(uint32_t agora) {
  if (wifiModo == 1 || wifiSsid.length() == 0) return;
  bool con = WiFi.status() == WL_CONNECTED;
  if (con) {
    wifiPerdidoEm = 0;
    if (!staConectouEm) { staConectouEm = agora; logEvt("Wi-Fi conectado: %s", WiFi.localIP().toString().c_str()); }
    // Conectado há 5 min: desliga o ponto de acesso de configuração.
    if (apAtivo && agora - staConectouEm > 300000UL) {
      WiFi.softAPdisconnect(true); WiFi.mode(WIFI_STA); apAtivo = false;
      logEvt("Ponto de acesso desligado (Wi-Fi ok)");
    }
  } else {
    staConectouEm = 0;
    if (!wifiPerdidoEm) wifiPerdidoEm = agora;
    if (!apAtivo && agora - wifiPerdidoEm > 120000UL) ligarAP();
  }
}

// ===================================================================
//  WEB
// ===================================================================
// Página web: gerada de web/index.html por tools/build.js (gzip).
#include "pagina.h"

bool autenticar() {
  if (server.authenticate(webUser.c_str(), webSenha.c_str())) return true;
  server.requestAuthentication(BASIC_AUTH, "Geladeira");
  return false;
}

String jsonNum(float v, int casas) { return isnan(v) ? String("null") : String(v, casas); }
String jsonStr(const String& s) {
  String o = "\"";
  for (size_t i = 0; i < s.length(); i++) {
    char c = s[i];
    if (c == '"' || c == '\\') { o += '\\'; o += c; }
    else if ((uint8_t)c < 0x20) o += ' ';
    else o += c;
  }
  return o + "\"";
}

// ---------------------------------------------------------------- API pública
// Para outros aparelhos da rede (ESP, Home Assistant, Node-RED...). Só leitura.
// Sem senha se "API de temperaturas aberta" = 1; senão usa a mesma da página.
bool apiPermitida() {
  server.sendHeader("Access-Control-Allow-Origin", "*");
  server.sendHeader("Cache-Control", "no-store");
  if (CFG(P_API_ABERTA) > 0.5f) return true;
  return autenticar();
}
void handleTemperaturas() {
  if (!apiPermitida()) return;
  auto v = [](Sensor& s, bool usado) { return jsonNum(usado && s.ok ? s.t : NAN, 1); };
  String j = "{\"amb\":" + v(sAmb, CFG(P_AMB_ON) > 0.5f);
  j += ",\"fz\":" + v(sFz, true) + ",\"rf\":" + v(sRf, true) + ",\"ev\":" + v(sEv, true);
  j += ",\"unid\":\"C\",\"estado\":" + jsonStr(NOME_ESTADO[estado]);
  j += ",\"comp\":" + String(comp ? "true" : "false");
  j += ",\"porta\":" + String(porta ? "true" : "false");
  j += ",\"hora\":" + jsonStr(agoraTexto());
  j += ",\"up\":" + String(millis() / 1000) + "}";
  server.send(200, "application/json", j);
}
void handleTemperatura() {
  if (!apiPermitida()) return;
  String q = server.arg("s");
  Sensor* s = q == "amb" ? &sAmb : q == "fz" ? &sFz : q == "rf" ? &sRf : q == "ev" ? &sEv : nullptr;
  if (!s) { server.send(400, "text/plain", "use s=amb, fz, rf ou ev"); return; }
  bool usado = s != &sAmb || CFG(P_AMB_ON) > 0.5f;
  if (!usado || !s->ok) { server.send(503, "text/plain", usado ? s->falha : "desligado"); return; }
  server.send(200, "text/plain", String(s->t, 1));
}

void handleEstado() {
  if (!autenticar()) return;
  uint32_t agora = millis();
  String j; j.reserve(4096);
  j = "{";
  j += "\"fz\":" + jsonNum(sFz.ok ? sFz.t : NAN, 2);
  j += ",\"rf\":" + jsonNum(sRf.ok ? sRf.t : NAN, 2);
  j += ",\"ev\":" + jsonNum(sEv.ok ? sEv.t : NAN, 2);
  j += ",\"fzErr\":" + jsonStr(sFz.ok ? "" : sFz.falha);
  j += ",\"rfErr\":" + jsonStr(sRf.ok ? "" : sRf.falha);
  j += ",\"evErr\":" + jsonStr(sEv.ok ? "" : sEv.falha);
  j += ",\"mv\":[" + String(sFz.mv, 0) + "," + String(sRf.mv, 0) + "," + String(sEv.mv, 0) + "," + String(sAmb.mv, 0) + "]";
  j += ",\"amb\":" + jsonNum(ambUsado() ? sAmb.t : NAN, 2);
  j += ",\"ambErr\":" + jsonStr(CFG(P_AMB_ON) < 0.5f ? "desligado" : sAmb.ok ? "" : sAmb.falha);
  j += ",\"ambAuto\":" + String(ambAjusta() ? "true" : "false");
  j += ",\"fatorDg\":" + String(fatorDegelo(), 2);
  j += ",\"minOffAd\":" + String(minOffEf() - CFG(P_MIN_OFF), 1);
  j += ",\"alertaAmb\":" + String(alertaAmb ? "true" : "false");
  j += ",\"fzPede\":" + String(fzPede ? "true" : "false");
  j += ",\"rfPede\":" + String(rfPede ? "true" : "false");
  j += ",\"estado\":" + jsonStr(NOME_ESTADO[estado]);
  j += ",\"estadoSeg\":" + String((agora - estadoDesde) / 1000);
  j += ",\"emerg\":" + String(emergencia ? "true" : "false");
  j += ",\"dgPend\":" + String(dgPendente ? "true" : "false");
  // Quanto falta para o compressor poder ligar (mínimo desligado)
  int32_t espera = 0;
  if (!comp) {
    espera = (int32_t)(minOffEf() * 60) - (int32_t)((agora - compMudou) / 1000);
    int32_t eb = esperandoBoot(agora) ? (int32_t)((bootEsperaAte - agora) / 1000) : 0;
    if (eb > espera) espera = eb;
  }
  j += ",\"compEspera\":" + String(espera > 0 ? espera : 0);
  j += ",\"comp\":" + String(comp ? "true" : "false");
  j += ",\"fan\":" + String(fan ? "true" : "false");
  j += ",\"res\":" + String(res ? "true" : "false");
  j += ",\"dmp\":" + String(dmpAberto ? "true" : "false");
  j += ",\"dmpMov\":" + String(dmpGirando ? "true" : "false");
  j += ",\"dmpFalha\":" + String(dmpFalha ? "true" : "false");
  j += ",\"dmpAlerta\":" + String(dmpAlerta ? "true" : "false");
  j += ",\"dmpConf\":" + String(dmpConfirmado ? "true" : "false");
  j += ",\"luz\":" + String(luz ? "true" : "false");
  j += ",\"gelo\":" + String(gelo ? "true" : "false");
  j += ",\"porta\":" + String(porta ? "true" : "false");
  j += ",\"portaSeg\":" + String(porta ? (agora - portaDesde) / 1000 : 0);
  j += ",\"alertaPorta\":" + String(alertaPorta && porta ? "true" : "false");
  j += ",\"delta\":" + jsonNum(sFz.ok && sEv.ok ? sFz.t - sEv.t : NAN, 2);
  j += ",\"compSegTot\":" + String(compSegTotal);
  j += ",\"compSegDg\":" + String(compSegDesdeDg);
  j += ",\"segDg\":" + String(segDesdeDg);
  j += ",\"dgHoras\":" + String(dgHorasEf(), 1);
  j += ",\"fzSet\":" + String(CFG(P_FZ_SET), 1);
  j += ",\"rfSet\":" + String(CFG(P_RF_SET), 1);
  j += ",\"dgFim\":" + String(CFG(P_DG_FIM), 1);
  j += ",\"dgMax\":" + String(CFG(P_DG_MAX), 0);
  j += ",\"gotej\":" + String(CFG(P_GOTEJ), 0);
  j += ",\"ver\":\"" VERSAO "\"";
  j += ",\"dgMaxH\":" + String(CFG(P_DG_MAXH), 0);
  // Previsão: horas de compressor que faltam ÷ fração de tempo que ele roda.
  float faltaComp = dgHorasEf() * 3600 - compSegDesdeDg;
  float faltaTempo = CFG(P_DG_MAXH) * 3600 - segDesdeDg;
  float duty = segDesdeDg > 1800 ? (float)compSegDesdeDg / segDesdeDg : 0.5f;
  if (duty < 0.05f) duty = 0.05f;
  float estComp = faltaComp / duty;
  bool porComp = estComp < faltaTempo;
  float prox = porComp ? estComp : faltaTempo;
  j += ",\"proxSeg\":" + String(prox > 0 ? prox : 0, 0);
  j += ",\"proxMot\":" + jsonStr(porComp ? "por compressor" : "limite de tempo");
  j += ",\"ultDur\":" + String(ultDur);
  j += ",\"ultAte\":" + String(ultAte);
  j += ",\"ultTmax\":" + jsonNum(ultTmax, 1);
  j += ",\"ultMot\":" + jsonStr(ultMotivo);
  j += ",\"ultIni\":" + jsonStr(ultInicio);
  j += ",\"hora\":" + jsonStr(agoraTexto());
  j += ",\"up\":" + String(agora / 1000);
  j += ",\"ip\":" + jsonStr(WiFi.status() == WL_CONNECTED ? WiFi.localIP().toString() : String("192.168.4.1"));
  j += ",\"rssi\":" + String(WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : 0);
  j += ",\"log\":[";
  for (int i = 0; i < logQtd; i++) {
    Evento& e = logBuf[(logIni + i) % LOG_N];
    char t[24];
    if (e.ep) { struct tm tm; localtime_r(&e.ep, &tm); strftime(t, sizeof(t), "%d/%m %H:%M:%S", &tm); }
    else snprintf(t, sizeof(t), "+%luh%02lum%02lus", (unsigned long)(e.up / 3600), (unsigned long)(e.up / 60 % 60), (unsigned long)(e.up % 60));
    if (i) j += ",";
    j += "{\"t\":" + jsonStr(t) + ",\"m\":" + jsonStr(e.msg) + "}";
  }
  j += "]}";
  server.send(200, "application/json", j);
}

void handleCmd() {
  if (!autenticar()) return;
  String c = server.arg("c");
  uint32_t agora = millis();
  if (c == "degelo") {
    if (estado == RESFRIANDO) { pedirDegelo("manual"); server.send(200, "text/plain", "Degelo solicitado"); }
    else server.send(409, "text/plain", "Já em degelo/gotejamento");
  } else if (c == "parar") {
    pararDegelo(agora); server.send(200, "text/plain", "ok");
  } else if (c == "testarDamper") {
    dmpTeste = true; logEvt("Teste do damper solicitado"); server.send(200, "text/plain", "ok");
  } else if (c == "reiniciar") {
    salvarContadores(); server.send(200, "text/plain", "reiniciando"); delay(300); ESP.restart();
  } else server.send(400, "text/plain", "comando desconhecido");
}

void handleConfigGet() {
  if (!autenticar()) return;
  String j = "{\"p\":[";
  for (int i = 0; i < P_N; i++) {
    if (i) j += ",";
    j += "{\"k\":" + jsonStr(P[i].key) + ",\"l\":" + jsonStr(P[i].label) + ",\"u\":" + jsonStr(P[i].unid) +
         ",\"v\":" + String(P[i].v, 2) + ",\"min\":" + String(P[i].minimo, 2) +
         ",\"max\":" + String(P[i].maximo, 2) + ",\"st\":" + String(P[i].passo, 2) + "}";
  }
  j += "],\"ssid\":" + jsonStr(wifiSsid) + ",\"wuser\":" + jsonStr(webUser) + ",\"wmodo\":" + String(wifiModo) + "}";
  server.send(200, "application/json", j);
}

void handleConfigPost() {
  if (!autenticar()) return;
  int mudou = 0, fora = 0;
  for (int i = 0; i < P_N; i++) {
    if (!server.hasArg(P[i].key)) continue;
    float v = server.arg(P[i].key).toFloat();
    if (v < P[i].minimo) { v = P[i].minimo; fora++; }
    if (v > P[i].maximo) { v = P[i].maximo; fora++; }
    if (fabsf(v - P[i].v) > 1e-4f) {
      logEvt("Config: %s %.2f → %.2f", P[i].key, P[i].v, v);
      P[i].v = v; prefs.putFloat(P[i].key, v); mudou++;
      if (i == P_RELE_HIGH) aplicarSaidas();
    }
  }
  if (server.hasArg("ssid") && server.arg("ssid") != wifiSsid) {
    wifiSsid = server.arg("ssid"); prefs.putString("ssid", wifiSsid); mudou++;
  }
  if (server.hasArg("senha") && server.arg("senha").length()) {
    wifiSenha = server.arg("senha"); prefs.putString("pass", wifiSenha); mudou++;
  }
  if (server.hasArg("wmodo")) {
    uint8_t m = server.arg("wmodo").toInt() == 1 ? 1 : 0;
    if (m != wifiModo) { wifiModo = m; prefs.putUChar("wmodo", m); mudou++; logEvt("Modo de rede: %s (vale após reiniciar)", m ? "só ponto de acesso" : "roteador"); }
  }
  if (server.hasArg("apsenha") && server.arg("apsenha").length()) {
    if (server.arg("apsenha").length() < 8) fora++;
    else { apSenha = server.arg("apsenha"); prefs.putString("apsenha", apSenha); mudou++; }
  }
  if (server.hasArg("wuser") && server.arg("wuser").length() && server.arg("wuser") != webUser) {
    webUser = server.arg("wuser"); prefs.putString("wuser", webUser); mudou++;
  }
  if (server.hasArg("wpass") && server.arg("wpass").length()) {
    webSenha = server.arg("wpass"); prefs.putString("wpass", webSenha); mudou++;
  }
  String msg = String(mudou) + " alteração(ões) salva(s)";
  if (fora) msg += ", " + String(fora) + " valor(es) fora do limite (ajustado/ignorado)";
  server.send(200, "text/plain", msg);
}

void handleHist() {
  if (!autenticar()) return;
  String j; j.reserve(histQtd * 22 + 64);
  j = "{\"passo\":" + String(HIST_PASSO_S) + ",\"max\":" + String(HIST_N);
  const char* nomes[] = {"fz", "rf", "ev"};
  for (int k = 0; k < 3; k++) {
    j += ",\""; j += nomes[k]; j += "\":[";
    for (int i = 0; i < histQtd; i++) {
      Ponto& p = hist[(histIni + i) % HIST_N];
      int16_t v = k == 0 ? p.fz : k == 1 ? p.rf : p.ev;
      if (i) j += ",";
      j += v == INT16_MIN ? String("null") : String(v / 10.0f, 1);
    }
    j += "]";
  }
  j += ",\"f\":[";
  for (int i = 0; i < histQtd; i++) { if (i) j += ","; j += String(hist[(histIni + i) % HIST_N].f); }
  j += "]}";
  server.send(200, "application/json", j);
}

// ------------------------------------------------------------ OTA pela página
void otaInicio() {
  otaAtivo = true;
  aplicarSaidas();                 // desliga todas as cargas
  salvarContadores();
}

void handleUpdateFim() {
  if (!autenticar()) return;
  bool ok = !Update.hasError();
  server.sendHeader("Connection", "close");
  server.send(ok ? 200 : 500, "text/plain", ok ? String("OK") : String(Update.errorString()));
  if (ok) { delay(500); ESP.restart(); }
  otaAtivo = false;
}

void handleUpdateUpload() {
  // A autenticação é conferida no começo do envio.
  HTTPUpload& up = server.upload();
  static bool autorizado = false;
  if (up.status == UPLOAD_FILE_START) {
    autorizado = server.authenticate(webUser.c_str(), webSenha.c_str());
    if (!autorizado) return;
    logEvt("OTA: recebendo %s", up.filename.c_str());
    otaInicio();
    if (!Update.begin(UPDATE_SIZE_UNKNOWN)) Update.printError(Serial);
  } else if (!autorizado) {
    return;
  } else if (up.status == UPLOAD_FILE_WRITE) {
    if (Update.write(up.buf, up.currentSize) != up.currentSize) Update.printError(Serial);
  } else if (up.status == UPLOAD_FILE_END) {
    if (Update.end(true)) logEvt("OTA: %u bytes gravados, reiniciando", (unsigned)up.totalSize);
    else { Update.printError(Serial); otaAtivo = false; }
  } else if (up.status == UPLOAD_FILE_ABORTED) {
    Update.abort(); otaAtivo = false; logEvt("OTA: envio interrompido");
  }
}

// ------------------------------------------------------------ OTA pela IDE
void arduinoOtaIniciar() {
  ArduinoOTA.setHostname(HOSTNAME);
  ArduinoOTA.setPassword(webSenha.c_str());
  ArduinoOTA.onStart([]() { otaInicio(); });
  ArduinoOTA.onError([](ota_error_t e) { otaAtivo = false; logEvt("OTA (IDE) erro %u", (unsigned)e); });
  ArduinoOTA.setMdnsEnabled(false);  // o mDNS já é iniciado abaixo
  ArduinoOTA.begin();
  MDNS.enableArduino(3232, true);
}

// ===================================================================
//  SETUP / LOOP
// ===================================================================
void setup() {
  // A polaridade dos relés está nas configurações: carrega antes de mexer nos
  // pinos. Até aqui eles estão como entrada (alta impedância): relé desligado.
  prefs.begin("geladeira", false);
  carregarConfig();
  // Saídas desligadas ANTES de virar saída (evita pulso nos relés no boot).
  const uint8_t saidas[] = {PIN_COMP, PIN_FAN, PIN_RES, PIN_DAMPER};
  for (uint8_t p : saidas) { digitalWrite(p, nivelRele(false)); pinMode(p, OUTPUT); digitalWrite(p, nivelRele(false)); }

  pinMode(PIN_GELO, INPUT_PULLUP);
  pinMode(PIN_PORTA, INPUT_PULLUP);
  pinMode(PIN_DMP_POS, INPUT_PULLUP);
  analogReadResolution(12);

  Serial.begin(115200);
  // Espera até 1,5 s o PC abrir a USB, para o log do boot não se perder.
  for (uint32_t t0 = millis(); !Serial && millis() - t0 < 1500;) delay(10);
  delay(100);

  logEvt("Controlador iniciado (v" VERSAO ")");

  uint32_t agora = millis();
  // No boot o "mínimo desligado" não vale; vale a espera ao energizar.
  compMudou = agora - (uint32_t)(CFG(P_MIN_OFF) * 60000UL);
  bootEsperaAte = agora + (uint32_t)(CFG(P_ESP_LIGAR) * 60000UL);
  if (CFG(P_ESP_LIGAR) > 0) logEvt("Compressor liberado em %.1f min (espera ao energizar)", CFG(P_ESP_LIGAR));
  estadoDesde = agora;
  dmpUltMov = agora - (uint32_t)(CFG(P_DMP_ESPERA) * 1000) + 5000; // primeiro movimento após 5 s

  // Leituras iniciais (estado estável das entradas e sensores)
  for (int i = 0; i < 6; i++) { lerSensor(sFz); lerSensor(sRf); lerSensor(sEv); if (CFG(P_AMB_ON) > 0.5f) lerSensor(sAmb); delay(20); }
  for (Entrada* e : {&ePorta, &eGelo, &eDmp}) { e->ultimo = e->estavel = digitalRead(e->pino) == LOW; }
  dmpAberto = eDmp.estavel == (CFG(P_DMP_INV) > 0.5f);
  logEvt("Damper %s (chave de posição)", dmpAberto ? "aberto" : "fechado");

  wifiIniciar();
  configTzTime("<-03>3", "pool.ntp.org", "a.st1.ntp.br");
  if (MDNS.begin(HOSTNAME)) MDNS.addService("http", "tcp", 80);
  arduinoOtaIniciar();

  server.on("/", HTTP_GET, []() {
    if (!autenticar()) return;
    server.sendHeader("Content-Encoding", "gzip");
    server.send_P(200, "text/html; charset=utf-8", (const char*)PAGINA_GZ, PAGINA_GZ_LEN);
  });
  server.on("/api/hist", HTTP_GET, handleHist);
  server.on("/update", HTTP_POST, handleUpdateFim, handleUpdateUpload);
  server.on("/api/estado", HTTP_GET, handleEstado);
  server.on("/api/temperaturas", HTTP_GET, handleTemperaturas);
  server.on("/api/temperatura", HTTP_GET, handleTemperatura);
  server.on("/api/cmd", HTTP_POST, handleCmd);
  server.on("/api/config", HTTP_GET, handleConfigGet);
  server.on("/api/config", HTTP_POST, handleConfigPost);
  server.onNotFound([]() { server.send(404, "text/plain", "não encontrado"); });
  server.begin();
}

uint32_t proxCtrl = 0, proxSens = 0, proxWifi = 0;

void loop() {
  uint32_t agora = millis();

  portasTick(agora);
  damperTick(agora);

  if ((int32_t)(agora - proxSens) >= 0) {
    proxSens = agora + 500;
    lerSensor(sFz); lerSensor(sRf); lerSensor(sEv);
    if (CFG(P_AMB_ON) > 0.5f) lerSensor(sAmb);
  }
  if ((int32_t)(agora - proxCtrl) >= 0) {
    proxCtrl += 1000;
    if ((int32_t)(agora - proxCtrl) > 5000) proxCtrl = agora + 1000; // não acumula atraso
    controle(agora);
  }
  if ((int32_t)(agora - proxWifi) >= 0) {
    proxWifi = agora + 5000;
    wifiTick(agora);
  }
  // Linha de status na serial a cada 10 s (diagnóstico de bancada).
  static uint32_t proxStatus = 0;
  if ((int32_t)(agora - proxStatus) >= 0) {
    proxStatus = agora + 10000;
    Serial.printf("[status] %s | fz %s rf %s ev %s (mV %.0f/%.0f/%.0f) | comp %d fan %d res %d dmp %s | porta %d gelo %d | %s\n",
      NOME_ESTADO[estado],
      sFz.ok ? String(sFz.t, 1).c_str() : sFz.falha, sRf.ok ? String(sRf.t, 1).c_str() : sRf.falha,
      sEv.ok ? String(sEv.t, 1).c_str() : sEv.falha, sFz.mv, sRf.mv, sEv.mv,
      comp, fan, res, dmpGirando ? "girando" : dmpFalha ? "FALHA" : dmpAberto ? "aberto" : "fechado", porta, gelo,
      WiFi.status() == WL_CONNECTED ? WiFi.localIP().toString().c_str() : (apAtivo ? "AP 192.168.4.1" : "sem rede"));
  }

  server.handleClient();
  ArduinoOTA.handle();
  delay(2);
}
