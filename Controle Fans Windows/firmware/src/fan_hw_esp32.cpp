// ESP32: PWM 25 kHz via LEDC, tacometro por interrupcao de GPIO.
#include "config.h"
#include "fan_hw.h"

static const uint32_t PWM_FREQ = 25000;
static const uint8_t PWM_BITS = 10;   // 25 kHz * 1024 = 25.6 MHz < 80 MHz
static const uint32_t PWM_MAX = (1u << PWM_BITS) - 1;
static const uint32_t TACH_DEBOUNCE_US = 1500;

static volatile uint16_t tachCount[FAN_COUNT];
static volatile uint32_t tachLastUs[FAN_COUNT];
static portMUX_TYPE tachMux = portMUX_INITIALIZER_UNLOCKED;

static void IRAM_ATTR onTach(void *arg) {
  uint32_t i = (uint32_t)arg;
  uint32_t us = micros();
  portENTER_CRITICAL_ISR(&tachMux);
  if (us - tachLastUs[i] >= TACH_DEBOUNCE_US) {
    tachLastUs[i] = us;
    tachCount[i]++;
  }
  portEXIT_CRITICAL_ISR(&tachMux);
}

void fanHwBegin() {
  for (uint8_t i = 0; i < FAN_COUNT; i++) {
#if ESP_ARDUINO_VERSION_MAJOR >= 3
    ledcAttach(FAN_PWM_PINS[i], PWM_FREQ, PWM_BITS);
#else
    ledcSetup(i, PWM_FREQ, PWM_BITS);
    ledcAttachPin(FAN_PWM_PINS[i], i);
#endif
    pinMode(FAN_TACH_PINS[i], INPUT_PULLUP);
    attachInterruptArg(digitalPinToInterrupt(FAN_TACH_PINS[i]), onTach, (void *)(uint32_t)i, FALLING);
  }
}

void fanSetDuty(uint8_t ch, uint8_t percent) {
  if (ch >= FAN_COUNT) return;
  if (percent > 100) percent = 100;
  if (PWM_INVERT) percent = 100 - percent;
  uint32_t v = (uint32_t)percent * PWM_MAX / 100;
#if ESP_ARDUINO_VERSION_MAJOR >= 3
  ledcWrite(FAN_PWM_PINS[ch], v);
#else
  ledcWrite(ch, v);
#endif
}

uint16_t fanTakePulses(uint8_t ch) {
  if (ch >= FAN_COUNT) return 0;
  portENTER_CRITICAL(&tachMux);
  uint16_t n = tachCount[ch];
  tachCount[ch] = 0;
  portEXIT_CRITICAL(&tachMux);
  return n;
}
