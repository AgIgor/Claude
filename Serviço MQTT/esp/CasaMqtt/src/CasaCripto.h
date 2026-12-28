// Criptografia do Casa MQTT: BearSSL no ESP8266, mbedTLS no ESP32. São as bibliotecas que já vêm nas placas.
#pragma once
#include <stddef.h>
#include <stdint.h>

namespace casa {
void aleatorio(uint8_t* b, size_t n);
void sha256(const uint8_t* d, size_t n, uint8_t r[32]);
void hmac(const uint8_t* k, size_t nk, const uint8_t* d, size_t n, uint8_t r[32]);
/** AES-256-GCM no próprio buffer. */
bool gcmCifra(const uint8_t k[32], const uint8_t nonce[12], const char* topico, uint8_t* d, size_t n, uint8_t selo[16]);
bool gcmDecifra(const uint8_t k[32], const uint8_t nonce[12], const char* topico, uint8_t* d, size_t n, const uint8_t selo[16]);
/** ECDH na P-256. A pública tem 65 bytes (04 + X + Y). */
bool ecPar(uint8_t secreta[32], uint8_t publica[65]);
bool ecCombina(const uint8_t secreta[32], const uint8_t dela[65], uint8_t z[32]);
}
