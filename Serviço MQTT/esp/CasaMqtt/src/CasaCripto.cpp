#include "CasaCripto.h"
#include <string.h>

#if defined(ESP8266) || defined(CASA_BEARSSL)
// ------------------------------------------------------------------ BearSSL
#include <bearssl/bearssl.h>
#ifdef ESP8266
#include <Arduino.h>
#include <StackThunk.h>
void casa::aleatorio(uint8_t* b, size_t n) { ESP.random(b, n); }
#endif

void casa::sha256(const uint8_t* d, size_t n, uint8_t r[32]) {
  br_sha256_context c; br_sha256_init(&c); br_sha256_update(&c, d, n); br_sha256_out(&c, r);
}
void casa::hmac(const uint8_t* k, size_t nk, const uint8_t* d, size_t n, uint8_t r[32]) {
  br_hmac_key_context kc; br_hmac_key_init(&kc, &br_sha256_vtable, k, nk);
  br_hmac_context c; br_hmac_init(&c, &kc, 0); br_hmac_update(&c, d, n); br_hmac_out(&c, r);
}
struct Gcm {
  br_aes_small_ctr_keys aes; br_gcm_context g;
  Gcm(const uint8_t* k, const uint8_t* nonce, const char* t) {
    br_aes_small_ctr_init(&aes, k, 32);
    br_gcm_init(&g, &aes.vtable, br_ghash_ctmul32);
    br_gcm_reset(&g, nonce, 12); br_gcm_aad_inject(&g, t, strlen(t)); br_gcm_flip(&g);
  }
};
bool casa::gcmCifra(const uint8_t k[32], const uint8_t nonce[12], const char* t, uint8_t* d, size_t n, uint8_t selo[16]) {
  Gcm c(k, nonce, t); br_gcm_run(&c.g, 1, d, n); br_gcm_get_tag(&c.g, selo); return true;
}
bool casa::gcmDecifra(const uint8_t k[32], const uint8_t nonce[12], const char* t, uint8_t* d, size_t n, const uint8_t selo[16]) {
  Gcm c(k, nonce, t); br_gcm_run(&c.g, 0, d, n); return br_gcm_check_tag(&c.g, selo) == 1;
}

// A curva elíptica pede mais pilha do que os 4 KB do ESP8266; o trabalho roda na pilha extra que o TLS também usa.
struct CasaEc { uint8_t* sec; uint8_t* pub; uint8_t semente[32]; bool gera; uint32_t ok; };
extern "C" {
void casa_ec(CasaEc* t) {
  const br_ec_impl* ec = &br_ec_p256_m15;
  if (t->gera) {
    br_hmac_drbg_context r; br_hmac_drbg_init(&r, &br_sha256_vtable, t->semente, sizeof t->semente);
    br_ec_private_key sk;
    t->ok = br_ec_keygen(&r.vtable, ec, &sk, t->sec, BR_EC_secp256r1) == 32 && br_ec_compute_pub(ec, nullptr, t->pub, &sk) == 65;
  } else t->ok = ec->mul(t->pub, 65, t->sec, 32, BR_EC_secp256r1); // 0 se o ponto não é da curva
}
#ifdef ESP8266
make_stack_thunk(casa_ec);
void thunk_casa_ec(CasaEc* t);
#endif
}
static bool roda(CasaEc& t) {
#ifdef ESP8266
  if (!stack_thunk_get_refcnt() && ESP.getMaxFreeBlockSize() < 7168) return false; // sem memória, a pilha extra reiniciaria a placa
  stack_thunk_add_ref();
  thunk_casa_ec(&t); stack_thunk_del_ref();
#else
  casa_ec(&t);
#endif
  return t.ok == 1;
}
bool casa::ecPar(uint8_t sec[32], uint8_t pub[65]) {
  CasaEc t; t.sec = sec; t.pub = pub; t.gera = true; aleatorio(t.semente, sizeof t.semente); return roda(t);
}
bool casa::ecCombina(const uint8_t sec[32], const uint8_t dela[65], uint8_t z[32]) {
  uint8_t s[32], p[65]; memcpy(s, sec, 32); memcpy(p, dela, 65);
  CasaEc t; t.sec = s; t.pub = p; t.gera = false;
  bool ok = p[0] == 4 && roda(t); memcpy(z, p + 1, 32); memset(s, 0, 32); return ok;
}

#else
// ------------------------------------------------------------------ mbedTLS
#include <mbedtls/ecdh.h>
#include <mbedtls/gcm.h>
#include <mbedtls/md.h>
#ifdef ESP32
#include <esp_system.h>
#include <esp_random.h>
void casa::aleatorio(uint8_t* b, size_t n) { esp_fill_random(b, n); }
#endif

void casa::sha256(const uint8_t* d, size_t n, uint8_t r[32]) { mbedtls_md(mbedtls_md_info_from_type(MBEDTLS_MD_SHA256), d, n, r); }
void casa::hmac(const uint8_t* k, size_t nk, const uint8_t* d, size_t n, uint8_t r[32]) {
  mbedtls_md_hmac(mbedtls_md_info_from_type(MBEDTLS_MD_SHA256), k, nk, d, n, r);
}
struct Gcm {
  mbedtls_gcm_context g; bool ok;
  explicit Gcm(const uint8_t* k) { mbedtls_gcm_init(&g); ok = !mbedtls_gcm_setkey(&g, MBEDTLS_CIPHER_ID_AES, k, 256); }
  ~Gcm() { mbedtls_gcm_free(&g); }
};
bool casa::gcmCifra(const uint8_t k[32], const uint8_t nonce[12], const char* t, uint8_t* d, size_t n, uint8_t selo[16]) {
  Gcm c(k); return c.ok && !mbedtls_gcm_crypt_and_tag(&c.g, MBEDTLS_GCM_ENCRYPT, n, nonce, 12, (const uint8_t*)t, strlen(t), d, d, 16, selo);
}
bool casa::gcmDecifra(const uint8_t k[32], const uint8_t nonce[12], const char* t, uint8_t* d, size_t n, const uint8_t selo[16]) {
  Gcm c(k); return c.ok && !mbedtls_gcm_auth_decrypt(&c.g, n, nonce, 12, (const uint8_t*)t, strlen(t), selo, 16, d, d);
}
static int sorteia(void*, unsigned char* b, size_t n) { casa::aleatorio(b, n); return 0; }
struct Ec {
  mbedtls_ecp_group g; mbedtls_ecp_point p; mbedtls_mpi d, z; bool ok;
  Ec() { mbedtls_ecp_group_init(&g); mbedtls_ecp_point_init(&p); mbedtls_mpi_init(&d); mbedtls_mpi_init(&z); ok = !mbedtls_ecp_group_load(&g, MBEDTLS_ECP_DP_SECP256R1); }
  ~Ec() { mbedtls_mpi_free(&z); mbedtls_mpi_free(&d); mbedtls_ecp_point_free(&p); mbedtls_ecp_group_free(&g); }
};
bool casa::ecPar(uint8_t sec[32], uint8_t pub[65]) {
  Ec c; size_t n = 0;
  return c.ok && !mbedtls_ecdh_gen_public(&c.g, &c.d, &c.p, sorteia, nullptr) && !mbedtls_mpi_write_binary(&c.d, sec, 32) &&
         !mbedtls_ecp_point_write_binary(&c.g, &c.p, MBEDTLS_ECP_PF_UNCOMPRESSED, &n, pub, 65) && n == 65;
}
bool casa::ecCombina(const uint8_t sec[32], const uint8_t dela[65], uint8_t z[32]) {
  Ec c;
  return c.ok && !mbedtls_mpi_read_binary(&c.d, sec, 32) && !mbedtls_ecp_point_read_binary(&c.g, &c.p, dela, 65) && !mbedtls_ecp_check_pubkey(&c.g, &c.p) &&
         !mbedtls_ecdh_compute_shared(&c.g, &c.z, &c.p, &c.d, sorteia, nullptr) && !mbedtls_mpi_write_binary(&c.z, z, 32);
}
#endif
