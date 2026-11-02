// Motor DC reversivel acionado por 2 reles de 5 pinos, um em cada terminal do motor
// (pino 30 no motor, 87 no +12 V, 87a no GND). Repouso: os dois terminais em GND.
// Dois modos:
//   - hold : so gira enquanto receber refresh (vidro, espelho). Para sozinho se
//            o refresh parar de chegar ou se atingir o tempo maximo.
//   - timed: pulso de duracao fixa (trava, rebatimento).
// Opcional: deteccao de travamento por corrente (pino ADC ligado ao IS do
// ACS712, shunt + amplificador...).
#pragma once
#include <Arduino.h>
#include "BcmProtocol.h"

class Motor {
 public:
  enum End : uint8_t { END_NONE, END_DONE, END_REFRESH_TIMEOUT, END_MAX_TIME, END_STALL };

  Motor(int8_t pinA, int8_t pinB, int8_t sensePin = -1, int stallThreshold = 0)
      : a_(pinA), b_(pinB), sense_(sensePin), stallThreshold_(stallThreshold) {}

  void begin() {
    pinMode(a_, OUTPUT);
    pinMode(b_, OUTPUT);
    drive(0);
    if (sense_ >= 0) pinMode(sense_, INPUT);
  }

  // dir: +1 ou -1. Retorna false se esse sentido esta bloqueado: o motor ja
  // parou por fim de curso/tempo maximo e o botao continua pressionado.
  bool runHold(int8_t dir, uint32_t maxMs, uint32_t refreshTimeoutMs) {
    uint32_t now = millis();
    if (dir == blockedDir_) return false;
    blockedDir_ = 0;
    if (!running_ || dir != dir_ || !hold_) start(dir, now);
    hold_ = true;
    maxMs_ = maxMs;
    refreshTimeout_ = refreshTimeoutMs;
    lastRefresh_ = now;
    return true;
  }

  void runTimed(int8_t dir, uint32_t durationMs) {
    blockedDir_ = 0;
    start(dir, millis());
    hold_ = false;
    maxMs_ = durationMs;
  }

  // Parada comandada: libera tambem o bloqueio de sentido.
  void stop() {
    blockedDir_ = 0;
    halt();
  }

  // Chamar no loop(). Retorna != END_NONE quando o motor parou sozinho.
  End update() {
    if (!running_) return END_NONE;
    uint32_t now = millis();
    if (hold_ && now - lastRefresh_ > refreshTimeout_) { halt(); return END_REFRESH_TIMEOUT; }
    if (now - startMs_ >= maxMs_) {
      if (!hold_) { halt(); return END_DONE; }
      blockedDir_ = dir_;
      halt();
      return END_MAX_TIME;
    }
    if (sense_ >= 0 && now - startMs_ > kInrushBlankMs && now - lastSample_ >= 10) {
      lastSample_ = now;
      stallCount_ = analogRead(sense_) > stallThreshold_ ? stallCount_ + 1 : 0;
      if (stallCount_ >= 3) {
        if (hold_) blockedDir_ = dir_;
        halt();
        return END_STALL;
      }
    }
    return END_NONE;
  }

  bool running() const { return running_; }
  int8_t dir() const { return running_ ? dir_ : 0; }

 protected:
  virtual void drive(int8_t dir) {
    digitalWrite(a_, dir > 0 ? HIGH : LOW);
    digitalWrite(b_, dir < 0 ? HIGH : LOW);
  }

  int8_t a_, b_;

 private:
  static constexpr uint32_t kInrushBlankMs = 250;  // ignora pico de partida

  void halt() {
    running_ = false;
    drive(0);
  }

  void start(int8_t dir, uint32_t now) {
    dir_ = dir;
    running_ = true;
    startMs_ = now;
    stallCount_ = 0;
    drive(dir);
  }

  int8_t sense_;
  int stallThreshold_;
  bool running_ = false, hold_ = false;
  int8_t dir_ = 0, blockedDir_ = 0;
  uint32_t startMs_ = 0, lastRefresh_ = 0, lastSample_ = 0;
  uint32_t maxMs_ = 0, refreshTimeout_ = 0;
  uint8_t stallCount_ = 0;
};

// Espelho de 3 fios: 3 reles (comum, vertical, horizontal). dir = bcm::MOVE_*.
// O eixo parado precisa ficar no mesmo nivel do comum, senao ele tambem gira.
class MirrorRelays : public Motor {
 public:
  MirrorRelays(int8_t pinCommon, int8_t pinV, int8_t pinH) : Motor(pinV, pinH), common_(pinCommon) {}

  void begin() {
    pinMode(common_, OUTPUT);
    Motor::begin();
  }

 protected:
  void drive(int8_t dir) override {
    bool common = dir == bcm::MOVE_DOWN || dir == bcm::MOVE_LEFT;
    bool v = dir == bcm::MOVE_UP || dir == bcm::MOVE_LEFT;
    bool h = dir == bcm::MOVE_RIGHT || dir == bcm::MOVE_DOWN;
    digitalWrite(common_, common);
    digitalWrite(a_, v);
    digitalWrite(b_, h);
  }

 private:
  int8_t common_;
};
