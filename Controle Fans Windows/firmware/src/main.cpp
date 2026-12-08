// Controle de Fans USB
//
// Protocolo serial (115200 8N1, linhas terminadas em \n):
//   PC -> placa
//     HELLO              -> HELLO FANCTRL <versao> <placa> <n_fans> <n_sensores>
//     P <d0> <d1> ...    duty de cada fan em % (0..100); tambem serve de heartbeat
//     F                  devolve o controle para a curva interna (failsafe)
//     SCAN               reprocura sensores DS18B20 -> SENS <n> <endereco>...
//   placa -> PC (a cada STATUS_INTERVAL_MS)
//     S <H|F>;T=<t0>,<t1>;R=<rpm0>,<rpm1>,...;P=<d0>,<d1>,...
//       H = controlado pelo PC, F = failsafe; temperatura ausente = nan
#include "config.h"
#include "fan_hw.h"
#include <OneWire.h>
#include <DallasTemperature.h>

static OneWire oneWire(ONEWIRE_PIN);
static DallasTemperature dallas(&oneWire);
static DeviceAddress sensorAddr[MAX_TEMP_SENSORS];
static uint8_t sensorCount = 0;
static float temps[MAX_TEMP_SENSORS];

static uint8_t duty[FAN_COUNT];
static uint16_t rpm[FAN_COUNT];
static bool hostMode = false;
static uint32_t lastHostMs = 0;

static char lineBuf[64];
static uint8_t lineLen = 0;

// ---------------------------------------------------------------------------
static void scanSensors() {
  dallas.begin();
  sensorCount = 0;
  uint8_t n = dallas.getDeviceCount();
  for (uint8_t i = 0; i < n && sensorCount < MAX_TEMP_SENSORS; i++) {
    if (dallas.getAddress(sensorAddr[sensorCount], i)) {
      dallas.setResolution(sensorAddr[sensorCount], 11);  // 0,125 C, ~375 ms
      temps[sensorCount] = NAN;
      sensorCount++;
    }
  }
  dallas.setWaitForConversion(false);
  dallas.requestTemperatures();
}

static void printSensors() {
  Serial.print(F("SENS "));
  Serial.print(sensorCount);
  for (uint8_t i = 0; i < sensorCount; i++) {
    Serial.print(' ');
    for (uint8_t b = 0; b < 8; b++) {
      if (sensorAddr[i][b] < 16) Serial.print('0');
      Serial.print(sensorAddr[i][b], HEX);
    }
  }
  Serial.println();
}

static void updateTemps() {
  static uint32_t requestedAt = 0;
  uint32_t now = millis();
  if (now - requestedAt < 400) return;
  for (uint8_t i = 0; i < sensorCount; i++) {
    float t = dallas.getTempC(sensorAddr[i]);
    temps[i] = (t == DEVICE_DISCONNECTED_C || t == 85.0f) ? NAN : t;  // 85 = valor de power-on
  }
  dallas.requestTemperatures();
  requestedAt = now;
}

// ---------------------------------------------------------------------------
static void setDuty(uint8_t ch, int value) {
  if (value < 0) value = 0;
  if (value > 100) value = 100;
  duty[ch] = (uint8_t)value;
  fanSetDuty(ch, duty[ch]);
}

static void applyFailsafe() {
  float tmax = NAN;
  for (uint8_t i = 0; i < sensorCount; i++)
    if (!isnan(temps[i]) && (isnan(tmax) || temps[i] > tmax)) tmax = temps[i];

  int d;
  if (isnan(tmax)) {
    d = FAILSAFE_NO_SENSOR_DUTY;
  } else if (tmax <= FAILSAFE_T_LOW) {
    d = FAILSAFE_MIN_DUTY;
  } else if (tmax >= FAILSAFE_T_HIGH) {
    d = 100;
  } else {
    d = FAILSAFE_MIN_DUTY +
        (int)((tmax - FAILSAFE_T_LOW) * (100 - FAILSAFE_MIN_DUTY) / (FAILSAFE_T_HIGH - FAILSAFE_T_LOW));
  }
  for (uint8_t i = 0; i < FAN_COUNT; i++) setDuty(i, d);
}

// ---------------------------------------------------------------------------
static void handleLine(char *line) {
  char *cmd = strtok(line, " ");
  if (!cmd) return;

  if (strcmp(cmd, "P") == 0) {
    for (uint8_t i = 0; i < FAN_COUNT; i++) {
      char *tok = strtok(nullptr, " ");
      if (!tok) break;
      setDuty(i, atoi(tok));
    }
    hostMode = true;
    lastHostMs = millis();
  } else if (strcmp(cmd, "HELLO") == 0) {
    Serial.print(F("HELLO " FW_NAME " "));
    Serial.print(FW_VERSION);
    Serial.print(F(" " BOARD_NAME " "));
    Serial.print(FAN_COUNT);
    Serial.print(' ');
    Serial.println(sensorCount);
  } else if (strcmp(cmd, "F") == 0) {
    hostMode = false;
    applyFailsafe();
  } else if (strcmp(cmd, "SCAN") == 0) {
    scanSensors();
    printSensors();
  } else {
    Serial.println(F("ERR"));
  }
}

static void readSerial() {
  while (Serial.available()) {
    char c = (char)Serial.read();
    if (c == '\r') continue;
    if (c == '\n') {
      lineBuf[lineLen] = 0;
      handleLine(lineBuf);
      lineLen = 0;
    } else if (lineLen < sizeof(lineBuf) - 1) {
      lineBuf[lineLen++] = c;
    }
  }
}

static void printStatus() {
  Serial.print(hostMode ? F("S H;T=") : F("S F;T="));
  for (uint8_t i = 0; i < sensorCount; i++) {
    if (i) Serial.print(',');
    if (isnan(temps[i])) Serial.print(F("nan"));
    else Serial.print(temps[i], 2);
  }
  Serial.print(F(";R="));
  for (uint8_t i = 0; i < FAN_COUNT; i++) {
    if (i) Serial.print(',');
    Serial.print(rpm[i]);
  }
  Serial.print(F(";P="));
  for (uint8_t i = 0; i < FAN_COUNT; i++) {
    if (i) Serial.print(',');
    Serial.print(duty[i]);
  }
  Serial.println();
}

// ---------------------------------------------------------------------------
void setup() {
  Serial.begin(SERIAL_BAUD);
  fanHwBegin();
  for (uint8_t i = 0; i < FAN_COUNT; i++) setDuty(i, FAILSAFE_NO_SENSOR_DUTY);
  scanSensors();
}

void loop() {
  readSerial();
  updateTemps();

  if (hostMode && millis() - lastHostMs > HOST_TIMEOUT_MS) hostMode = false;

  static uint32_t lastStatus = 0;
  uint32_t now = millis();
  uint32_t elapsed = now - lastStatus;
  if (elapsed >= STATUS_INTERVAL_MS) {
    lastStatus = now;
    for (uint8_t i = 0; i < FAN_COUNT; i++)
      rpm[i] = (uint32_t)fanTakePulses(i) * 60000UL / (elapsed * TACH_PULSES_PER_REV);
    if (!hostMode) applyFailsafe();
    printStatus();
  }
}
