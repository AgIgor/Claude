// ATmega328P (Nano/Uno): PWM 25 kHz em Timer1 (D9, D10) e Timer2 (D3).
// Timer0 fica intocado para millis()/micros().
#include "config.h"
#include "fan_hw.h"
#include <avr/interrupt.h>

// Timer1: phase-correct, TOP = ICR1 = 320 -> 16 MHz / (2 * 320) = 25 kHz (321 niveis)
static const uint16_t T1_TOP = 320;
// Timer2: phase-correct, TOP = OCR2A = 40, prescaler 8 -> 16 MHz / (8 * 2 * 40) = 25 kHz (41 niveis)
static const uint8_t T2_TOP = 40;

static volatile uint16_t tachCount[FAN_COUNT];
static volatile uint32_t tachLastUs[FAN_COUNT];
static volatile uint8_t lastPortD;

// Pulsos mais proximos que isso sao ruido (3000 RPM = 10 ms entre pulsos)
static const uint32_t TACH_DEBOUNCE_US = 1500;

ISR(PCINT2_vect) {
  uint8_t now = PIND;
  uint8_t fell = lastPortD & ~now;   // bordas de descida
  lastPortD = now;
  uint32_t us = micros();
  for (uint8_t i = 0; i < FAN_COUNT; i++) {
    uint8_t bit = _BV(FAN_TACH_PINS[i]);  // D0..D7 == PD0..PD7
    if ((fell & bit) && (us - tachLastUs[i] >= TACH_DEBOUNCE_US)) {
      tachLastUs[i] = us;
      tachCount[i]++;
    }
  }
}

void fanHwBegin() {
  for (uint8_t i = 0; i < FAN_COUNT; i++) {
    pinMode(FAN_PWM_PINS[i], OUTPUT);
    pinMode(FAN_TACH_PINS[i], INPUT_PULLUP);
  }

  // Timer1: modo 10 (PWM phase correct, TOP=ICR1), saidas A e B nao-invertidas, prescaler 1
  TCCR1A = _BV(COM1A1) | _BV(COM1B1) | _BV(WGM11);
  TCCR1B = _BV(WGM13) | _BV(CS10);
  ICR1 = T1_TOP;

  // Timer2: modo 5 (PWM phase correct, TOP=OCR2A), saida B nao-invertida, prescaler 8
  TCCR2A = _BV(COM2B1) | _BV(WGM20);
  TCCR2B = _BV(WGM22) | _BV(CS21);
  OCR2A = T2_TOP;

  lastPortD = PIND;
  for (uint8_t i = 0; i < FAN_COUNT; i++) PCMSK2 |= _BV(FAN_TACH_PINS[i]);
  PCICR |= _BV(PCIE2);
}

void fanSetDuty(uint8_t ch, uint8_t percent) {
  if (ch >= FAN_COUNT) return;
  if (percent > 100) percent = 100;
  if (PWM_INVERT) percent = 100 - percent;
  switch (ch) {
    case 0: OCR1A = (uint32_t)percent * T1_TOP / 100; break;
    case 1: OCR1B = (uint32_t)percent * T1_TOP / 100; break;
    case 2: OCR2B = (uint16_t)percent * T2_TOP / 100; break;
  }
}

uint16_t fanTakePulses(uint8_t ch) {
  if (ch >= FAN_COUNT) return 0;
  noInterrupts();
  uint16_t n = tachCount[ch];
  tachCount[ch] = 0;
  interrupts();
  return n;
}
