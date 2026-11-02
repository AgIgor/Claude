// ============================================================================
//  Esp_BCM - CENTRAL
//  Le os botoes do painel e envia comandos sem fio (ESP-NOW) para as portas.
//  Cada comando confiavel e reenviado ate a porta responder com ACK.
// ============================================================================
#include <Arduino.h>
#include <DNSServer.h>
#include <Preferences.h>
#include <WebServer.h>
#include <WiFi.h>
#include <driver/gpio.h>
#include <driver/uart.h>
#include <esp_sleep.h>
#if __has_include(<esp_random.h>)
#include <esp_random.h>
#else
#include <esp_system.h>
#endif

#include <BcmLink.h>
#include <Button.h>
#include "config.h"
#include "web_page.h"

using namespace bcm;

// ---------------------------------------------------------------------------
// Estado
// ---------------------------------------------------------------------------
struct DoorSlot {
  bool paired = false;
  uint8_t mac[6] = {};
  uint32_t lastSeen = 0;
  bool online = false;
  bool waiting = false;  // religada: comandos ficam guardados ate a porta responder
  uint8_t state = 0;
};

enum SendMode : uint8_t {
  FIRE_AND_FORGET,  // refresh de comandos "segurar": porta nao responde
  ACK_ONLY,         // ping: espera resposta, mas nao retransmite
  RELIABLE,         // retransmite ate receber ACK (ou MAX_TRIES)
};

struct Pending {
  bool used;
  bool retry;  // false = substituido por comando mais novo, so aguarda o ACK
  uint8_t door, cmd, arg;
  uint16_t reqId;
  uint8_t tries;
  uint32_t sentAt;
};

struct Deferred {  // comando aguardando a porta terminar o boot
  bool used;
  uint8_t door, cmd, arg;
};

struct Candidate {  // modulo disponivel; o numero (posicao + 1) e o que o LED pisca
  bool used;
  uint8_t mac[6];
  uint32_t lastSeen;
};

struct VirtualHold {  // "aperto de botao" simulado pelo terminal serial
  uint8_t dir = MOVE_STOP;
  uint32_t until = 0;
};

enum TurnMode : uint8_t { TURN_OFF, TURN_LEFT, TURN_RIGHT, TURN_HAZARD };

static Link radio;
static Preferences prefs;

static DoorSlot doors[ROLE_COUNT];
static uint32_t netId = 0;
static uint8_t netKey[kKeyLen];

static constexpr uint32_t kCounterBlock = 1000;
static uint32_t txCounter = 0, counterReserved = 0;
static uint16_t reqSeq = 0;
static Pending pend[16];
static Deferred deferred[12];

static bool radioUp = false, stopping = false;
static uint32_t powerOnAt = 0, lastActivity = 0, lastBootPing = 0;

static bool pairing = false;
static uint32_t pairingUntil = 0, lastBeacon = 0, lastPing = 0;
static Candidate cands[8];
static WebServer web(80);
static DNSServer dns;
static char apSsid[16], apPass[11];

static uint8_t winLast[ROLE_COUNT] = {};
static uint32_t winTx[ROLE_COUNT] = {};
static VirtualHold cliWin[ROLE_COUNT];

static uint8_t mirLast = MOVE_STOP, mirLastDoor = ROLE_FL, cliMirDoor = ROLE_FL;
static uint32_t mirTx = 0;
static VirtualHold cliMir;
static bool foldState = false;

static bool hazard = false;
static uint8_t cliTurn = TURN_OFF, turnMode = TURN_OFF;
static bool blinkOn = false;
static uint32_t blinkAt = 0;

// ---------------------------------------------------------------------------
// Entradas
// ---------------------------------------------------------------------------
// Pino -1 = entrada desativada (porta nao instalada): Button nunca reporta pressionado.
static constexpr int8_t pinIf(bool used, int8_t pin) { return used ? pin : -1; }
static constexpr int8_t winPin(uint8_t d, uint8_t i) { return pinIf(DOOR_INSTALLED[d], PIN_WIN[d][i]); }
static constexpr int8_t frontPin(int8_t pin) { return pinIf(FRONT_INSTALLED, pin); }

static Button btnPair(PIN_PAIR);
static Button btnWin[ROLE_COUNT * 2] = {
    Button(winPin(0, 0)), Button(winPin(0, 1)), Button(winPin(1, 0)), Button(winPin(1, 1)),
    Button(winPin(2, 0)), Button(winPin(2, 1)), Button(winPin(3, 0)), Button(winPin(3, 1)),
};
static Button btnLock(PIN_LOCK), btnUnlock(PIN_UNLOCK);
static Button btnTurnL(frontPin(PIN_TURN_L)), btnTurnR(frontPin(PIN_TURN_R));
static Button btnHazard(frontPin(PIN_HAZARD));
static Button btnMirSel(frontPin(PIN_MIR_SEL));
static Button btnMirUp(frontPin(PIN_MIR_UP), false), btnMirDown(frontPin(PIN_MIR_DOWN), false);
static Button btnMirLeft(frontPin(PIN_MIR_LEFT), false);
static Button btnMirRight(frontPin(PIN_MIR_RIGHT), false);
static Button btnFold(frontPin(PIN_FOLD));
static Button btnIgnition(PIN_IGNITION);

static Button* const allButtons[] = {
    &btnPair, &btnWin[0], &btnWin[1], &btnWin[2], &btnWin[3], &btnWin[4], &btnWin[5],
    &btnWin[6], &btnWin[7], &btnLock, &btnUnlock, &btnTurnL, &btnTurnR, &btnHazard,
    &btnMirSel, &btnMirUp, &btnMirDown, &btnMirLeft, &btnMirRight, &btnFold, &btnIgnition,
};

// ---------------------------------------------------------------------------
// Persistencia (NVS)
// ---------------------------------------------------------------------------
static void macKey(uint8_t door, char* out) { snprintf(out, 8, "mac%u", door); }

static void newNetwork() {
  do { netId = esp_random(); } while (netId == 0);
  esp_fill_random(netKey, kKeyLen);
  prefs.putUInt("netid", netId);
  prefs.putBytes("key", netKey, kKeyLen);
}

static void loadConfig() {
  prefs.begin("bcm", false);
  netId = prefs.getUInt("netid", 0);
  if (netId == 0 || !prefs.isKey("key") || prefs.getBytes("key", netKey, kKeyLen) != kKeyLen)
    newNetwork();

  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    char k[8];
    macKey(d, k);
    doors[d].paired = prefs.isKey(k) && prefs.getBytes(k, doors[d].mac, 6) == 6;
    if (doors[d].paired && !DOOR_INSTALLED[d]) {  // pareamento antigo de porta removida
      doors[d] = DoorSlot();
      prefs.remove(k);
    }
  }

  // Contador anti-replay: reserva blocos para nunca repetir valores apos reset.
  txCounter = prefs.getUInt("ctr", 1);
  counterReserved = txCounter + kCounterBlock;
  prefs.putUInt("ctr", counterReserved);

  // Senha propria desta central, sem caracteres faceis de confundir.
  if (prefs.isKey("appass")) prefs.getString("appass", apPass, sizeof(apPass));
  if (strlen(apPass) != 10) {
    static const char alphabet[] = "abcdefghjkmnpqrstuvwxyz23456789";
    for (uint8_t i = 0; i < 10; i++) apPass[i] = alphabet[esp_random() % (sizeof(alphabet) - 1)];
    apPass[10] = 0;
    prefs.putString("appass", apPass);
  }
}

static uint32_t nextCounter() {
  if (++txCounter >= counterReserved) {
    counterReserved += kCounterBlock;
    prefs.putUInt("ctr", counterReserved);
  }
  return txCounter;
}

static void forgetDoor(uint8_t d) {
  if (!doors[d].paired) return;
  radio.removePeer(doors[d].mac);
  doors[d] = DoorSlot();
  char k[8];
  macKey(d, k);
  prefs.remove(k);
}

// ---------------------------------------------------------------------------
// Envio de comandos
// ---------------------------------------------------------------------------
static const char* argName(uint8_t cmd, uint8_t arg) {
  static const char* const win[] = {"PARAR", "SUBIR", "DESCER"};
  static const char* const mir[] = {"PARAR", "CIMA", "BAIXO", "ESQUERDA", "DIREITA"};
  switch (cmd) {
    case CMD_WINDOW: return arg < 3 ? win[arg] : "?";
    case CMD_MIRROR: return arg < 5 ? mir[arg] : "?";
    case CMD_LOCK: return arg ? "TRAVAR" : "DESTRAVAR";
    case CMD_LAMP: return arg ? "ACESA" : "APAGADA";
    case CMD_FOLD: return arg ? "REBATER" : "ABRIR";
    default: return "";
  }
}

static void transmit(uint8_t door, uint8_t cmd, uint8_t arg, uint8_t flags, uint16_t reqId) {
  Packet p = {};
  p.type = MSG_COMMAND;
  p.flags = flags;
  p.netId = netId;
  p.counter = nextCounter();  // retransmissoes ganham contador novo; reqId continua o mesmo
  p.reqId = reqId;
  p.role = door;
  p.cmd = cmd;
  p.arg = arg;
  radio.send(doors[door].mac, p, netKey);
}

// O comando mais novo do mesmo tipo substitui o guardado (ex.: soltar o botao do vidro
// antes da porta terminar o boot troca SUBIR por PARAR).
static void deferCommand(uint8_t door, uint8_t cmd, uint8_t arg) {
  Deferred* slot = nullptr;
  for (auto& e : deferred) {
    if (e.used && e.door == door && e.cmd == cmd) { e.arg = arg; return; }
    if (!e.used && !slot) slot = &e;
  }
  if (slot) *slot = {true, door, cmd, arg};
  else Serial.println("! fila de comandos adiados cheia");
}

static void sendCommand(uint8_t door, uint8_t cmd, uint8_t arg, SendMode mode) {
  if (door >= ROLE_COUNT || !doors[door].paired) return;
  if (doors[door].waiting && cmd != CMD_PING) {
    if (mode == RELIABLE) deferCommand(door, cmd, arg);
    return;  // refresh/pisca perdidos aqui sao repostos pelo proximo ciclo
  }

  // Um comando mais novo do mesmo tipo cancela as retransmissoes do anterior
  // (evita, por exemplo, um "SUBIR" atrasado chegar depois do "PARAR").
  for (auto& e : pend)
    if (e.used && e.door == door && e.cmd == cmd) e.retry = false;

  uint16_t id = ++reqSeq;
  transmit(door, cmd, arg, mode == FIRE_AND_FORGET ? FLAG_NO_ACK : 0, id);
  if (mode != RELIABLE) return;

  for (auto& e : pend) {
    if (!e.used) {
      e = {true, true, door, cmd, arg, id, 1, millis()};
      return;
    }
  }
  Serial.println("! fila de comandos pendentes cheia");
}

static void doorReady(uint8_t d) {
  doors[d].waiting = false;
  for (auto& e : deferred) {
    if (e.used && e.door == d) {
      e.used = false;
      sendCommand(d, e.cmd, e.arg, RELIABLE);
    }
  }
}

static void processRetries() {
  uint32_t now = millis();
  for (auto& e : pend) {
    if (!e.used || now - e.sentAt < RETRY_TIMEOUT_MS) continue;
    if (!e.retry) { e.used = false; continue; }
    if (e.tries >= MAX_TRIES) {
      Serial.printf("[%s] %s %s -> SEM RESPOSTA (%u tentativas)\n", roleName(e.door),
                    cmdName(e.cmd), argName(e.cmd, e.arg), e.tries);
      e.used = false;
      if (e.cmd == CMD_UNPAIR) forgetDoor(e.door);
      continue;
    }
    e.tries++;
    e.sentAt = now;
    transmit(e.door, e.cmd, e.arg, 0, e.reqId);
  }
}

// ---------------------------------------------------------------------------
// Recepcao
// ---------------------------------------------------------------------------
static int doorByMac(const uint8_t mac[6]) {
  for (uint8_t d = 0; d < ROLE_COUNT; d++)
    if (doors[d].paired && macEqual(doors[d].mac, mac)) return d;
  return -1;
}

static void sendAccept(uint8_t d) {
  radio.addPeer(doors[d].mac);
  Packet a = {};
  a.type = MSG_PAIR_ACCEPT;
  a.netId = netId;
  a.counter = nextCounter();
  a.role = d;
  memcpy(a.payload, netKey, kKeyLen);
  radio.send(doors[d].mac, a, nullptr);
}

static Candidate* candidateFor(const uint8_t mac[6]) {
  Candidate* slot = nullptr;
  for (auto& c : cands) {
    if (c.used && macEqual(c.mac, mac)) return &c;
    if (!c.used && !slot) slot = &c;
  }
  if (!slot) return nullptr;
  slot->used = true;
  memcpy(slot->mac, mac, 6);
  Serial.printf("Modulo #%u disponivel  mac=%s\n", (unsigned)(slot - cands + 1),
                macToString(mac).c_str());
  return slot;
}

static void onPairRequest(const RxFrame& f) {
  if (!pairing) return;
  // Modulo ja definido que nao recebeu o ACCEPT (ou voltou a procurar a central).
  int d = doorByMac(f.mac);
  if (d >= 0) { sendAccept(d); return; }

  Candidate* c = candidateFor(f.mac);
  if (!c) return;
  c->lastSeen = millis();
  radio.addPeer(f.mac);
  Packet a = {};
  a.type = MSG_PAIR_INDEX;
  a.netId = netId;
  a.arg = c - cands + 1;
  radio.send(f.mac, a, nullptr);
}

static void onAck(uint8_t d, const Packet& p) {
  for (auto& e : pend) {
    if (e.used && e.door == d && e.reqId == p.reqId) {
      e.used = false;
      Serial.printf("[%s] %s %s -> %s", roleName(d), cmdName(e.cmd), argName(e.cmd, e.arg),
                    statusName(p.status));
      if (e.tries > 1) Serial.printf(" (tentativa %u)", e.tries);
      Serial.println();
      if (e.cmd == CMD_UNPAIR) forgetDoor(d);
      return;
    }
  }
}

static void handleFrame(const RxFrame& f) {
  const Packet& p = f.pkt;
  if (p.type == MSG_PAIR_REQUEST) { onPairRequest(f); return; }
  if (p.type != MSG_ACK && p.type != MSG_RESULT && p.type != MSG_PAIR_DONE) return;

  int d = doorByMac(f.mac);
  if (d < 0 || p.netId != netId || !Link::verify(p, netKey)) return;
  doors[d].lastSeen = millis();
  doors[d].state = p.state;
  if (doors[d].waiting) doorReady(d);

  if (p.type == MSG_ACK) onAck(d, p);
  else if (p.type == MSG_RESULT)
    Serial.printf("[%s] %s %s -> %s\n", roleName(d), cmdName(p.cmd), argName(p.cmd, p.arg),
                  statusName(p.status));
  else
    Serial.printf("[%s] pareamento confirmado pela porta\n", roleName(d));
}

// ---------------------------------------------------------------------------
// Status / pareamento
// ---------------------------------------------------------------------------
static void printStatus() {
  Serial.printf("\n--- Rede %08lX | configuracao: %s ---\n", (unsigned long)netId,
                pairing ? "ATIVA" : "inativa");
  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    const DoorSlot& s = doors[d];
    if (!DOOR_INSTALLED[d]) { Serial.printf("  %s: nao instalada\n", roleName(d)); continue; }
    if (!s.paired) { Serial.printf("  %s: nao pareada\n", roleName(d)); continue; }
    Serial.printf("  %s: %s  %-7s  %s%s%s%s\n", roleName(d), macToString(s.mac).c_str(),
                  s.online ? "ONLINE" : "offline", s.state & STATE_LOCKED ? "travada " : "destravada ",
                  isFront(d) ? (s.state & STATE_FOLDED ? "rebatido " : "espelho aberto ") : "",
                  s.state & STATE_WINDOW_MOVING ? "vidro-movendo " : "",
                  s.state & STATE_LAMP_ON ? "seta-acesa" : "");
  }
  for (auto& c : cands)
    if (c.used) Serial.printf("  #%u: %s  disponivel\n", (unsigned)(&c - cands + 1),
                              macToString(c.mac).c_str());
  Serial.println();
}

static void startPairing() {
  if (pairing) return;
  pairing = true;
  pairingUntil = millis() + PAIR_WINDOW_MS;
  snprintf(apSsid, sizeof(apSsid), "BCM-%04lX", (unsigned long)(netId & 0xFFFF));
  WiFi.softAP(apSsid, apPass, kChannel);  // mesmo canal do ESP-NOW
  dns.start(53, "*", WiFi.softAPIP());    // portal cativo: qualquer endereco abre a pagina
  web.begin();
  Serial.printf(">> CONFIGURACAO: conecte na rede %s, senha %s, e abra http://%s\n", apSsid,
                apPass, WiFi.softAPIP().toString().c_str());
}

static void stopPairing() {
  pairing = false;
  web.stop();
  dns.stop();
  WiFi.softAPdisconnect(true);
  for (auto& c : cands) {
    if (c.used && doorByMac(c.mac) < 0) radio.removePeer(c.mac);
    c.used = false;
  }
  Serial.println(">> Configuracao encerrada");
  printStatus();
}

// Devolve nullptr se deu certo, ou o motivo da recusa.
static const char* assignDoor(uint8_t number, uint8_t role) {
  if (!pairing) return "Configuracao inativa";
  if (number < 1 || number > 8 || !cands[number - 1].used) return "Modulo nao encontrado";
  if (role >= ROLE_COUNT || !DOOR_INSTALLED[role]) return "Posicao invalida";
  if (doors[role].paired) return "Posicao ja definida: remova o modulo atual antes";

  Candidate& c = cands[number - 1];
  memcpy(doors[role].mac, c.mac, 6);
  doors[role].paired = true;
  char k[8];
  macKey(role, k);
  prefs.putBytes(k, c.mac, 6);
  c.used = false;
  sendAccept(role);
  Serial.printf("[%s] DEFINIDA  mac=%s\n", roleName(role), macToString(doors[role].mac).c_str());
  pairingUntil = millis() + PAIR_WINDOW_MS;
  return nullptr;
}

static const char* testDoor(int role) {
  if (role < 0 || role >= ROLE_COUNT || !doors[role].paired) return "Porta nao definida";
  sendCommand(role, CMD_IDENTIFY, 0, RELIABLE);
  pairingUntil = millis() + PAIR_WINDOW_MS;
  return nullptr;
}

// A central so esquece a porta depois do ACK: se a porta estiver desligada, ela
// continua com a rede antiga ate alguem segurar o BOOT dela por 10 s.
static const char* removeDoor(int role) {
  if (!pairing) return "Configuracao inativa";
  if (role < 0 || role >= ROLE_COUNT || !doors[role].paired) return "Porta nao definida";
  sendCommand(role, CMD_UNPAIR, 0, RELIABLE);
  pairingUntil = millis() + PAIR_WINDOW_MS;
  return nullptr;
}

static String stateJson() {
  String j = "{\"left\":";
  j += (int32_t)(pairingUntil - millis()) / 1000;
  j += ",\"doors\":[";
  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    const DoorSlot& s = doors[d];
    if (d) j += ',';
    j += "{\"role\":" + String(d) + ",\"name\":\"" + roleName(d) + "\",\"installed\":";
    j += DOOR_INSTALLED[d] ? "true" : "false";
    j += ",\"paired\":";
    j += s.paired ? "true" : "false";
    j += ",\"online\":";
    j += s.online ? "true" : "false";
    j += ",\"mac\":\"" + macToString(s.mac) + "\"}";
  }
  j += "],\"cands\":[";
  bool first = true;
  for (auto& c : cands) {
    if (!c.used) continue;
    if (!first) j += ',';
    first = false;
    j += "{\"n\":" + String((unsigned)(&c - cands + 1)) + ",\"mac\":\"" + macToString(c.mac) + "\"}";
  }
  j += "]}";
  return j;
}

static void reply(const char* error) {
  if (error) web.send(400, "text/plain", error);
  else web.send(200, "text/plain", "ok");
}

static void setupWeb() {
  web.on("/", HTTP_GET, [] { web.send_P(200, "text/html", kConfigPage); });
  web.on("/api/state", HTTP_GET, [] { web.send(200, "application/json", stateJson()); });
  web.on("/api/assign", HTTP_POST, [] { reply(assignDoor(web.arg("n").toInt(), web.arg("role").toInt())); });
  web.on("/api/test", HTTP_POST, [] { reply(testDoor(web.arg("role").toInt())); });
  web.on("/api/remove", HTTP_POST, [] { reply(removeDoor(web.arg("role").toInt())); });
  web.on("/api/finish", HTTP_POST, [] {
    reply(nullptr);
    pairingUntil = millis();  // encerra no proximo loop, depois de a resposta sair
  });
  web.onNotFound([] {
    web.sendHeader("Location", "http://" + WiFi.softAPIP().toString() + "/");
    web.send(302, "text/plain", "");
  });
}

static void factoryReset() {
  // Avisa as portas com a chave antiga: elas voltam a ficar disponiveis sem abrir o forro.
  for (uint8_t i = 0; i < 3; i++) {
    for (uint8_t d = 0; d < ROLE_COUNT; d++) sendCommand(d, CMD_UNPAIR, 0, FIRE_AND_FORGET);
    delay(30);
  }
  for (uint8_t d = 0; d < ROLE_COUNT; d++) forgetDoor(d);
  newNetwork();
  Serial.printf(">> Pareamentos apagados. Nova rede %08lX - pareie as portas novamente.\n",
                (unsigned long)netId);
}

static void handlePairing() {
  uint32_t now = millis();
  if (btnPair.released()) {
    uint32_t h = btnPair.heldOnReleaseMs();
    if (h >= RESET_HOLD_MS) factoryReset();
    else if (h >= PAIR_HOLD_MS) pairing ? stopPairing() : startPairing();
    else printStatus();
  }
  if (!pairing) return;
  dns.processNextRequest();
  web.handleClient();
  if ((int32_t)(now - pairingUntil) >= 0) { stopPairing(); return; }
  for (auto& c : cands) {
    if (c.used && now - c.lastSeen > CANDIDATE_TTL_MS) {
      radio.removePeer(c.mac);
      c.used = false;
    }
  }
  if (now - lastBeacon >= 250) {
    lastBeacon = now;
    Packet b = {};
    b.type = MSG_PAIR_BEACON;
    b.netId = netId;
    b.role = ROLE_CENTRAL;
    radio.send(kBroadcast, b, nullptr);
  }
}

static uint8_t foldRefDoor() { return doors[ROLE_FL].paired ? ROLE_FL : ROLE_FR; }

static void updatePresence() {
  uint32_t now = millis();
  if (now - lastPing >= PING_INTERVAL_MS) {
    lastPing = now;
    for (uint8_t d = 0; d < ROLE_COUNT; d++) sendCommand(d, CMD_PING, 0, ACK_ONLY);
  }
  bool bootPing = now - lastBootPing >= DOOR_BOOT_PING_MS;
  if (bootPing) lastBootPing = now;
  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    DoorSlot& s = doors[d];
    if (!s.paired) continue;
    if (s.waiting) {
      if (now - powerOnAt >= DOOR_BOOT_TIMEOUT_MS) {
        Serial.printf("[%s] nao respondeu apos religar\n", roleName(d));
        doorReady(d);  // comandos guardados seguem e terminam em SEM RESPOSTA
      } else if (bootPing) {
        sendCommand(d, CMD_PING, 0, ACK_ONLY);
      }
    }
    bool on = s.lastSeen != 0 && now - s.lastSeen < OFFLINE_AFTER_MS;
    if (on == s.online) continue;
    s.online = on;
    Serial.printf("[%s] %s\n", roleName(d), on ? "ONLINE" : "OFFLINE (sem resposta)");
    if (on && d == foldRefDoor()) foldState = s.state & STATE_FOLDED;
  }
}

// ---------------------------------------------------------------------------
// Funcoes do carro
// ---------------------------------------------------------------------------
static uint8_t virt(const VirtualHold& v) {
  return (v.dir != MOVE_STOP && (int32_t)(millis() - v.until) < 0) ? v.dir : MOVE_STOP;
}

// Comandos "segurar para mover": borda -> confiavel; enquanto segura -> refresh a cada 100 ms.
static void serviceHold(uint8_t door, uint8_t cmd, uint8_t want, uint8_t& last, uint32_t& lastTx) {
  uint32_t now = millis();
  if (want != last) {
    if (want != MOVE_STOP && !doors[door].paired)
      Serial.printf("[%s] porta nao pareada - comando ignorado\n", roleName(door));
    sendCommand(door, cmd, want, RELIABLE);
    last = want;
    lastTx = now;
  } else if (want != MOVE_STOP && now - lastTx >= kHoldRefreshMs) {
    sendCommand(door, cmd, want, FIRE_AND_FORGET);
    lastTx = now;
  }
}

static void handleWindows() {
  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    bool up = btnWin[d * 2].isPressed(), down = btnWin[d * 2 + 1].isPressed();
    uint8_t want = (up == down) ? MOVE_STOP : up ? MOVE_UP : MOVE_DOWN;
    if (want == MOVE_STOP) want = virt(cliWin[d]);
    serviceHold(d, CMD_WINDOW, want, winLast[d], winTx[d]);
  }
}

static void setFold(bool fold) {
  if (!FRONT_INSTALLED) return;
  foldState = fold;
  Serial.printf(">> %s espelhos\n", fold ? "Rebatendo" : "Abrindo");
  sendCommand(ROLE_FL, CMD_FOLD, fold ? FOLD_FOLD : FOLD_UNFOLD, RELIABLE);
  sendCommand(ROLE_FR, CMD_FOLD, fold ? FOLD_FOLD : FOLD_UNFOLD, RELIABLE);
}

static void setLock(bool lock) {
  Serial.printf(">> %s portas\n", lock ? "Travando" : "Destravando");
  for (uint8_t d = 0; d < ROLE_COUNT; d++)
    sendCommand(d, CMD_LOCK, lock ? LOCK_LOCK : LOCK_UNLOCK, RELIABLE);
  if (AUTO_FOLD_ON_LOCK) setFold(lock);
}

static void handleLocks() {
  if (btnLock.pressed()) setLock(true);
  if (btnUnlock.pressed()) setLock(false);
}

static void handleMirrors() {
  uint8_t door = btnMirSel.isPressed() ? ROLE_FR : ROLE_FL;
  uint8_t want = btnMirUp.isPressed()      ? MOVE_UP
                 : btnMirDown.isPressed()  ? MOVE_DOWN
                 : btnMirLeft.isPressed()  ? MOVE_LEFT
                 : btnMirRight.isPressed() ? MOVE_RIGHT
                                           : MOVE_STOP;
  if (want == MOVE_STOP && virt(cliMir) != MOVE_STOP) {
    want = virt(cliMir);
    door = cliMirDoor;
  }
  if (door != mirLastDoor) {  // trocou o seletor com o espelho em movimento
    if (mirLast != MOVE_STOP) sendCommand(mirLastDoor, CMD_MIRROR, MOVE_STOP, RELIABLE);
    mirLast = MOVE_STOP;
    mirLastDoor = door;
  }
  serviceHold(door, CMD_MIRROR, want, mirLast, mirTx);

  if (btnFold.pressed()) setFold(!foldState);
}

static bool lampWanted(uint8_t door, uint8_t mode) {
  return mode == TURN_HAZARD || (mode == TURN_LEFT && door == ROLE_FL) ||
         (mode == TURN_RIGHT && door == ROLE_FR);
}

// A central dita o ritmo do pisca (as duas portas ficam sincronizadas no alerta).
static void handleTurnSignals() {
  if (btnHazard.pressed()) {
    hazard = !hazard;
    Serial.printf(">> Pisca-alerta %s\n", hazard ? "LIGADO" : "DESLIGADO");
  }
  bool l = btnTurnL.isPressed() || cliTurn == TURN_LEFT;
  bool r = btnTurnR.isPressed() || cliTurn == TURN_RIGHT;
  uint8_t mode = hazard ? TURN_HAZARD : (l && !r) ? TURN_LEFT : (r && !l) ? TURN_RIGHT : TURN_OFF;
  uint32_t now = millis();

  if (mode != turnMode) {
    turnMode = mode;
    blinkOn = mode != TURN_OFF;
    blinkAt = now;
    for (uint8_t d : {ROLE_FL, ROLE_FR})
      sendCommand(d, CMD_LAMP, blinkOn && lampWanted(d, mode), RELIABLE);
  } else if (mode != TURN_OFF && now - blinkAt >= BLINK_HALF_MS) {
    blinkOn = !blinkOn;
    blinkAt = now;
    for (uint8_t d : {ROLE_FL, ROLE_FR})
      if (lampWanted(d, mode)) sendCommand(d, CMD_LAMP, blinkOn, FIRE_AND_FORGET);
  }
  digitalWrite(PIN_TURN_INDICATOR, turnMode != TURN_OFF && blinkOn);
}

static void updateLed() {
  uint32_t now = millis();
  bool on;
  uint32_t held = btnPair.heldMs();
  if (held >= RESET_HOLD_MS) on = true;                    // solte para apagar tudo
  else if (held >= PAIR_HOLD_MS) on = (now / 50) % 2;      // solte para parear
  else if (pairing) on = (now / 100) % 2;                  // pareando
  else {
    uint8_t paired = 0, online = 0;
    for (auto& d : doors) { paired += d.paired; online += d.online; }
    if (paired == 0) on = (now % 2000) < 60;               // nada pareado
    else if (online == paired) on = true;                  // tudo ok
    else on = (now / 500) % 2;                             // alguma porta offline
  }
  digitalWrite(PIN_LED, on);
}

// ---------------------------------------------------------------------------
// Economia de energia: corta o 12 V das portas e dorme ate alguma entrada acordar
// ---------------------------------------------------------------------------
static void powerDoors() {
  digitalWrite(PIN_DOOR_POWER, HIGH);
  powerOnAt = lastActivity = millis();
  for (auto& d : doors) d.waiting = d.paired;
}

static void startRadio() {
  if (!radio.begin()) {
    Serial.println("Falha ao iniciar ESP-NOW");
    ESP.restart();
  }
  radio.addPeer(kBroadcast);
  for (auto& d : doors)
    if (d.paired) radio.addPeer(d.mac);
  radioUp = true;
}

// O seletor do espelho e uma chave de posicao: fechada, nao indica atividade.
static bool isActivityInput(const Button* b) { return b != &btnMirSel && b->pin() >= 0; }

static bool keepAwake() {
  if (pairing || hazard || turnMode != TURN_OFF || virt(cliMir) != MOVE_STOP) return true;
  for (Button* b : allButtons)
    if (isActivityInput(b) && b->isPressed()) return true;
  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    if (virt(cliWin[d]) != MOVE_STOP) return true;
    if (doors[d].online && (doors[d].state & (STATE_WINDOW_MOVING | STATE_MIRROR_MOVING)))
      return true;
  }
  return false;
}

static void sleepUntilInput() {
  Serial.println(">> Inativo: portas desligadas, central dormindo");
  digitalWrite(PIN_DOOR_POWER, LOW);
  digitalWrite(PIN_LED, LOW);
  for (auto& d : doors) {
    d.online = false;
    d.lastSeen = 0;
  }
  Serial.flush();
  radio.end();
  radioUp = false;

  for (Button* b : allButtons)
    if (isActivityInput(b)) gpio_wakeup_enable((gpio_num_t)b->pin(), GPIO_INTR_LOW_LEVEL);
  esp_sleep_enable_gpio_wakeup();
  uart_set_wakeup_threshold(UART_NUM_0, 3);  // terminal: os primeiros caracteres se perdem
  esp_sleep_enable_uart_wakeup(UART_NUM_0);

  esp_light_sleep_start();

  for (Button* b : allButtons)
    if (isActivityInput(b)) gpio_wakeup_disable((gpio_num_t)b->pin());
  stopping = false;
  powerDoors();
  Serial.println(">> Acordou: religando portas");
}

static void servicePower() {
  uint32_t now = millis();
  if (keepAwake()) {
    lastActivity = now;
    stopping = false;
    return;
  }
  if (!stopping) {
    if (now - lastActivity < DOOR_OFF_IDLE_MS) return;
    stopping = true;
    for (uint8_t d = 0; d < ROLE_COUNT; d++) sendCommand(d, CMD_SLEEP, 0, RELIABLE);
    return;
  }
  // Corta so depois do ACK (ou de esgotar as tentativas) de todas as portas.
  for (auto& e : pend)
    if (e.used && e.cmd == CMD_SLEEP) return;
  sleepUntilInput();
}

// ---------------------------------------------------------------------------
// Terminal serial (para testar sem montar todos os botoes)
// ---------------------------------------------------------------------------
static void printHelp() {
  Serial.println(
      "Comandos (Serial 115200, fim de linha LF):\n"
      "  parear | fim | reset | status\n"
      "  definir <numero do modulo> <de|dd|te|td>\n"
      "  testar <de|dd|te|td> | remover <de|dd|te|td>\n"
      "  travar | destravar\n"
      "  vidro <de|dd|te|td> <sobe|desce|para> [ms=2000]\n"
      "  seta <e|d|off>  |  alerta\n"
      "  espelho <e|d> <cima|baixo|esq|dir> [ms=500]\n"
      "  rebater | abrir\n"
      "  dormir  (corta as portas agora; Enter no terminal acorda)");
}

static int parseDoor(const char* s) {
  if (!s) return -1;
  for (uint8_t d = 0; d < ROLE_COUNT; d++) {
    String n = roleName(d);
    n.toLowerCase();
    if (n == s) return d;
  }
  return -1;
}

static uint32_t parseMs(const char* s, uint32_t def) { return s ? strtoul(s, nullptr, 10) : def; }

static void printResult(const char* error) { Serial.println(error ? error : "ok"); }

static void runCommand(char* line) {
  for (char* c = line; *c; c++) *c = tolower(*c);
  char* a0 = strtok(line, " ");
  char* a1 = strtok(nullptr, " ");
  char* a2 = strtok(nullptr, " ");
  char* a3 = strtok(nullptr, " ");
  if (!a0) return;
  String cmd = a0;

  if (cmd == "parear") startPairing();
  else if (cmd == "fim") { if (pairing) stopPairing(); }
  else if (cmd == "definir" && a1 && parseDoor(a2) >= 0) printResult(assignDoor(atoi(a1), parseDoor(a2)));
  else if (cmd == "testar") printResult(testDoor(parseDoor(a1)));
  else if (cmd == "remover") printResult(removeDoor(parseDoor(a1)));
  else if (cmd == "reset") factoryReset();
  else if (cmd == "status") printStatus();
  else if (cmd == "travar") setLock(true);
  else if (cmd == "destravar") setLock(false);
  else if (cmd == "rebater") setFold(true);
  else if (cmd == "abrir") setFold(false);
  else if (cmd == "dormir") lastActivity = millis() - DOOR_OFF_IDLE_MS;
  else if (cmd == "alerta") { hazard = !hazard; Serial.printf(">> Pisca-alerta %s\n", hazard ? "LIGADO" : "DESLIGADO"); }
  else if (cmd == "seta" && a1) {
    String s = a1;
    cliTurn = s == "e" ? TURN_LEFT : s == "d" ? TURN_RIGHT : TURN_OFF;
  } else if (cmd == "vidro" && parseDoor(a1) >= 0 && a2) {
    String s = a2;
    VirtualHold& v = cliWin[parseDoor(a1)];
    v.dir = s == "sobe" ? MOVE_UP : s == "desce" ? MOVE_DOWN : MOVE_STOP;
    v.until = millis() + parseMs(a3, 2000);
  } else if (cmd == "espelho" && a1 && a2) {
    String side = a1, s = a2;
    cliMirDoor = side == "d" ? ROLE_FR : ROLE_FL;
    cliMir.dir = s == "cima" ? MOVE_UP : s == "baixo" ? MOVE_DOWN : s == "esq" ? MOVE_LEFT
               : s == "dir" ? MOVE_RIGHT : MOVE_STOP;
    cliMir.until = millis() + parseMs(a3, 500);
  } else printHelp();
}

static void handleSerial() {
  static char buf[64];
  static uint8_t n = 0;
  while (Serial.available()) {
    char c = Serial.read();
    if (c == '\r') continue;
    if (c == '\n') {
      lastActivity = millis();
      stopping = false;
      buf[n] = 0;
      runCommand(buf);
      n = 0;
    } else if (n < sizeof(buf) - 1) buf[n++] = c;
  }
}

// ---------------------------------------------------------------------------
void setup() {
  Serial.begin(115200);
  pinMode(PIN_LED, OUTPUT);
  pinMode(PIN_TURN_INDICATOR, OUTPUT);
  pinMode(PIN_DOOR_POWER, OUTPUT);
  for (Button* b : allButtons) b->begin();

  if (!radio.begin()) {
    Serial.println("Falha ao iniciar ESP-NOW");
    while (true) delay(1000);
  }
  loadConfig();  // depois do Wi-Fi ligado: esp_random() usa o RF como fonte de entropia
  reqSeq = esp_random();
  radio.addPeer(kBroadcast);
  for (auto& d : doors)
    if (d.paired) radio.addPeer(d.mac);
  radioUp = true;
  powerDoors();
  setupWeb();

  Serial.println("\n=== Esp_BCM CENTRAL ===");
  printStatus();
  printHelp();
}

void loop() {
  if (!radioUp && millis() - powerOnAt >= RADIO_WAKE_DELAY_MS) startRadio();

  RxFrame f;
  while (radio.receive(f)) handleFrame(f);
  for (Button* b : allButtons) b->update();

  handlePairing();
  handleWindows();
  handleLocks();
  handleTurnSignals();
  handleMirrors();
  updatePresence();
  processRetries();
  updateLed();
  handleSerial();
  servicePower();
  delay(1);
}
