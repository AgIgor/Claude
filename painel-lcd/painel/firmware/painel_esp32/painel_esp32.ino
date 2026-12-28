/*
  Painel LCD automotivo - firmware do ESP32
  ------------------------------------------
  Lê os sinais do carro e envia para a multimídia Android pela serial USB.
  Funciona no ESP32 DevKit (ESP32 clássico) e no ESP32-C3. A placa é
  detectada na compilação e a tabela de pinos correta é usada.

  PROTOCOLO (texto, 115200 baud, uma linha por mensagem):

    $PNL,<bits>,<velocidade>,<rpm>,<combustivel>,<temperatura>,<bateria_mV>*<CS>\n

    bits         número decimal; cada bit é uma luz (ver enum abaixo)
    velocidade   km/h
    rpm          rotações por minuto
    combustivel  leitura bruta do sensor, 0 a 4095 (calibrar depois no app)
    temperatura  leitura bruta do sensor, 0 a 4095 (calibrar depois no app)
    bateria_mV   tensão da bateria em milivolts
    CS           checksum: XOR de todos os caracteres entre '$' e '*',
                 em hexadecimal com 2 dígitos (igual ao NMEA dos GPS)

    Exemplo: $PNL,1028,62,2450,2540,1980,13800*67

  A mensagem sai a cada 100 ms e também na hora em que qualquer luz muda.
  Ao ligar, a placa envia uma vez: $HELLO,PNL,1

  ATENÇÃO - HARDWARE:
  Os sinais do carro são de 12 V e o ESP32 trabalha em 3,3 V. NUNCA ligue
  um fio do carro direto no pino. Use optoacoplador (ex.: PC817) em cada
  entrada digital e divisor de tensão com proteção nas entradas analógicas.
  Com optoacoplador, o pino vai a GND quando o sinal está ligado, por isso
  o padrão aqui é ATIVO_EM_NIVEL_BAIXO = true.

  NO ESP32-C3 com USB nativa (ex.: C3 SuperMini): na Arduino IDE, ative
  Ferramentas > "USB CDC On Boot" > Enabled, senão a serial não sai na USB.
*/

#include <Arduino.h>

// ---------------------------------------------------------------- ajustes

const uint32_t BAUD = 115200;
const uint32_t INTERVALO_ENVIO_MS = 100;   // envio periódico
const uint32_t DEBOUNCE_MS = 20;           // filtro de ruído das entradas
const bool ATIVO_EM_NIVEL_BAIXO = true;    // true para optoacoplador puxando a GND

// Calibração dos sensores de pulso (ajuste para o seu carro)
const float PULSOS_POR_KM = 4000.0f;       // sensor de velocidade (VSS)
const float PULSOS_POR_VOLTA = 2.0f;       // sinal de rotação (4 cilindros = 2)

// Divisor de tensão da bateria: Vbat --[R1]--+--[R2]-- GND, pino no '+'
// Ex.: R1 = 100k e R2 = 22k  ->  fator = (100 + 22) / 22 = 5,545
const float FATOR_DIVISOR_BATERIA = 5.545f;

// ------------------------------------------------------ bits das luzes

enum Bit : uint8_t {
  BIT_SETA_ESQ = 0,
  BIT_SETA_DIR = 1,
  BIT_FAROL_BAIXO = 2,
  BIT_FAROL_ALTO = 3,
  BIT_LANTERNA = 4,
  BIT_FREIO_MAO = 5,
  BIT_OLEO = 6,
  BIT_BATERIA = 7,
  BIT_INJECAO = 8,
  BIT_PORTA = 9,
  BIT_IGNICAO = 10,
  BIT_FREIO_PEDAL = 11
};
// O pisca-alerta não tem bit próprio: quando as duas setas piscam juntas,
// o app entende como pisca-alerta. As setas são enviadas como estão
// (piscando), então o painel pisca no mesmo ritmo do carro.

const uint8_t SEM_PINO = 255;  // use para desativar uma entrada

struct Entrada {
  uint8_t pino;
  uint8_t bit;
};

// --------------------------------------------------------- tabela de pinos

#if CONFIG_IDF_TARGET_ESP32C3

// ESP32-C3: poucos pinos livres. Evitados: 2, 8 e 9 (usados no boot),
// 18 e 19 (USB) e 20/21 (serial em placas com conversor USB).
// Cabem 5 luzes, velocidade, rotação e bateria.
const Entrada ENTRADAS[] = {
  { 5, BIT_SETA_ESQ },
  { 6, BIT_SETA_DIR },
  { 7, BIT_FAROL_BAIXO },
  { 10, BIT_FAROL_ALTO },
  { 3, BIT_FREIO_MAO },
};
const uint8_t PINO_VELOCIDADE = 4;
const uint8_t PINO_RPM = 1;
const uint8_t PINO_BATERIA = 0;        // analógico
const uint8_t PINO_COMBUSTIVEL = SEM_PINO;
const uint8_t PINO_TEMPERATURA = SEM_PINO;

#else

// ESP32 DevKit (ESP32 clássico): cabe tudo.
const Entrada ENTRADAS[] = {
  { 13, BIT_SETA_ESQ },
  { 14, BIT_SETA_DIR },
  { 16, BIT_FAROL_BAIXO },
  { 17, BIT_FAROL_ALTO },
  { 18, BIT_LANTERNA },
  { 19, BIT_FREIO_MAO },
  { 21, BIT_OLEO },
  { 22, BIT_BATERIA },
  { 23, BIT_INJECAO },
  { 25, BIT_PORTA },
  { 26, BIT_IGNICAO },
  { 27, BIT_FREIO_PEDAL },
};
const uint8_t PINO_VELOCIDADE = 32;
const uint8_t PINO_RPM = 33;
const uint8_t PINO_BATERIA = 34;       // analógico (somente entrada)
const uint8_t PINO_COMBUSTIVEL = 35;   // analógico (somente entrada)
const uint8_t PINO_TEMPERATURA = 36;   // analógico (somente entrada, "VP")

#endif

const size_t NUM_ENTRADAS = sizeof(ENTRADAS) / sizeof(ENTRADAS[0]);

// ------------------------------------------------------- leitura de pulsos

// Mede o tempo entre dois pulsos (mais preciso que contar pulsos em
// rotações baixas). Pulsos com menos de 200 us de intervalo são ruído.
struct Pulso {
  volatile uint32_t ultimoUs;
  volatile uint32_t periodoUs;
};

Pulso pulsoVelocidade = { 0, 0 };
Pulso pulsoRpm = { 0, 0 };

void IRAM_ATTR isrVelocidade() {
  uint32_t agora = micros();
  uint32_t dt = agora - pulsoVelocidade.ultimoUs;
  if (dt > 200) {
    pulsoVelocidade.periodoUs = dt;
    pulsoVelocidade.ultimoUs = agora;
  }
}

void IRAM_ATTR isrRpm() {
  uint32_t agora = micros();
  uint32_t dt = agora - pulsoRpm.ultimoUs;
  if (dt > 200) {
    pulsoRpm.periodoUs = dt;
    pulsoRpm.ultimoUs = agora;
  }
}

// Frequência em Hz; zero se o último pulso foi há mais de 1 segundo.
float frequenciaHz(const Pulso &p) {
  noInterrupts();
  uint32_t periodo = p.periodoUs;
  uint32_t ultimo = p.ultimoUs;
  interrupts();
  if (periodo == 0) return 0.0f;
  if ((uint32_t)(micros() - ultimo) > 1000000UL) return 0.0f;
  return 1000000.0f / (float)periodo;
}

// ------------------------------------------------------------ estado

uint16_t bitsEstaveis = 0;                 // estado já filtrado
uint16_t bitsLidos = 0;                    // última leitura crua
uint32_t mudouEmMs[16] = { 0 };            // quando cada bit mudou
uint32_t ultimoEnvioMs = 0;
float velocidadeFiltrada = 0.0f;
float rpmFiltrado = 0.0f;

bool lerEntrada(uint8_t pino) {
  bool nivel = digitalRead(pino) == HIGH;
  return ATIVO_EM_NIVEL_BAIXO ? !nivel : nivel;
}

// Lê todas as entradas com debounce. Retorna true se alguma luz mudou.
bool atualizarEntradas() {
  bool mudou = false;
  uint32_t agora = millis();
  for (size_t i = 0; i < NUM_ENTRADAS; i++) {
    uint8_t pino = ENTRADAS[i].pino;
    uint8_t bit = ENTRADAS[i].bit;
    if (pino == SEM_PINO) continue;

    bool lido = lerEntrada(pino);
    bool anterior = bitRead(bitsLidos, bit);
    if (lido != anterior) {
      bitWrite(bitsLidos, bit, lido);
      mudouEmMs[bit] = agora;
    }
    bool estavel = bitRead(bitsEstaveis, bit);
    if (lido != estavel && (agora - mudouEmMs[bit]) >= DEBOUNCE_MS) {
      bitWrite(bitsEstaveis, bit, lido);
      mudou = true;
    }
  }
  return mudou;
}

int lerAnalogicoBruto(uint8_t pino) {
  if (pino == SEM_PINO) return 0;
  return analogRead(pino);  // 0 a 4095
}

long lerBateriaMv() {
  if (PINO_BATERIA == SEM_PINO) return 0;
  uint32_t mvNoPino = analogReadMilliVolts(PINO_BATERIA);
  return lroundf((float)mvNoPino * FATOR_DIVISOR_BATERIA);
}

void enviarEstado() {
  // Velocidade e rotação com um filtro leve para o ponteiro não tremer
  float kmh = frequenciaHz(pulsoVelocidade) * 3600.0f / PULSOS_POR_KM;
  float rpm = frequenciaHz(pulsoRpm) * 60.0f / PULSOS_POR_VOLTA;
  velocidadeFiltrada += (kmh - velocidadeFiltrada) * 0.3f;
  rpmFiltrado += (rpm - rpmFiltrado) * 0.3f;
  if (kmh == 0.0f && velocidadeFiltrada < 1.0f) velocidadeFiltrada = 0.0f;
  if (rpm == 0.0f && rpmFiltrado < 50.0f) rpmFiltrado = 0.0f;

  char corpo[80];
  snprintf(corpo, sizeof(corpo), "PNL,%u,%ld,%ld,%d,%d,%ld",
           (unsigned)bitsEstaveis,
           lroundf(velocidadeFiltrada),
           lroundf(rpmFiltrado),
           lerAnalogicoBruto(PINO_COMBUSTIVEL),
           lerAnalogicoBruto(PINO_TEMPERATURA),
           lerBateriaMv());

  uint8_t cs = 0;
  for (const char *c = corpo; *c != '\0'; c++) cs ^= (uint8_t)*c;

  Serial.printf("$%s*%02X\n", corpo, cs);
}

// ------------------------------------------------------------ setup / loop

void setup() {
  Serial.begin(BAUD);

  for (size_t i = 0; i < NUM_ENTRADAS; i++) {
    if (ENTRADAS[i].pino == SEM_PINO) continue;
    pinMode(ENTRADAS[i].pino, ATIVO_EM_NIVEL_BAIXO ? INPUT_PULLUP : INPUT_PULLDOWN);
  }

  if (PINO_VELOCIDADE != SEM_PINO) {
    pinMode(PINO_VELOCIDADE, INPUT_PULLUP);
    attachInterrupt(digitalPinToInterrupt(PINO_VELOCIDADE), isrVelocidade, FALLING);
  }
  if (PINO_RPM != SEM_PINO) {
    pinMode(PINO_RPM, INPUT_PULLUP);
    attachInterrupt(digitalPinToInterrupt(PINO_RPM), isrRpm, FALLING);
  }

  delay(200);
  Serial.println("$HELLO,PNL,1");
}

void loop() {
  bool mudou = atualizarEntradas();
  uint32_t agora = millis();

  if (mudou || (agora - ultimoEnvioMs) >= INTERVALO_ENVIO_MS) {
    ultimoEnvioMs = agora;
    enviarEstado();
  }

  delay(2);
}
