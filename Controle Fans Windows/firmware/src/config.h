#pragma once
#include <Arduino.h>

#define FW_NAME    "FANCTRL"
#define FW_VERSION 1

#define SERIAL_BAUD 115200

// ---------------------------------------------------------------------------
// Pinagem
// ---------------------------------------------------------------------------
#if defined(ARDUINO_ARCH_AVR)
  #define BOARD_NAME "nano"
  #define FAN_COUNT 3
  // PWM 25 kHz: D9 (Timer1 A), D10 (Timer1 B), D3 (Timer2 B)
  static const uint8_t FAN_PWM_PINS[FAN_COUNT]  = {9, 10, 3};
  // Tacometro: D4, D5, D6 (pin change interrupt, porta D)
  static const uint8_t FAN_TACH_PINS[FAN_COUNT] = {4, 5, 6};
  #define ONEWIRE_PIN 2
#elif defined(ARDUINO_ARCH_ESP32)
  #define BOARD_NAME "esp32"
  #define FAN_COUNT 4
  static const uint8_t FAN_PWM_PINS[FAN_COUNT]  = {25, 26, 27, 14};
  static const uint8_t FAN_TACH_PINS[FAN_COUNT] = {34, 35, 32, 33};  // 34/35 sem pull-up interno: use 10k externo
  #define ONEWIRE_PIN 4
#else
  #error "Placa nao suportada"
#endif

// Inverte o sinal PWM (use 1 se o PWM passar por um transistor NPN/MOSFET em open-drain)
#define PWM_INVERT 0

#define MAX_TEMP_SENSORS 4      // DS18B20 no mesmo barramento
#define TACH_PULSES_PER_REV 2   // padrao de fans de PC

// ---------------------------------------------------------------------------
// Modo de seguranca (sem comunicacao com o PC)
// ---------------------------------------------------------------------------
#define HOST_TIMEOUT_MS   5000  // sem comando do PC por este tempo -> failsafe
#define FAILSAFE_T_LOW    30.0f // abaixo disso: FAILSAFE_MIN_DUTY
#define FAILSAFE_T_HIGH   45.0f // acima disso: 100%
#define FAILSAFE_MIN_DUTY 40    // %
#define FAILSAFE_NO_SENSOR_DUTY 100  // sem sensor de gabinete: ventilacao maxima

#define STATUS_INTERVAL_MS 1000  // status + calculo de RPM
