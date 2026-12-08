#pragma once
#include <Arduino.h>

// Camada de hardware: PWM 25 kHz e contagem de pulsos do tacometro.
void fanHwBegin();
void fanSetDuty(uint8_t ch, uint8_t percent);           // 0..100
uint16_t fanTakePulses(uint8_t ch);                     // pulsos desde a ultima chamada
