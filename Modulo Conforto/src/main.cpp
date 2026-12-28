// Módulo Conforto: limpador, setas e faróis por relé.
// A lógica fica em lib/logica; aqui só entradas, relés, página de ajustes e economia de energia.
#include <Arduino.h>
#include <Preferences.h>
#include <WebServer.h>
#include <WiFi.h>
#include <driver/gpio.h>
#include <esp_sleep.h>
#include <esp_task_wdt.h>
#include "config.h"
#include "pagina.h"

constexpr size_t N_ENT = sizeof(ENTRADAS) / sizeof(ENTRADAS[0]);
constexpr size_t N_REL = sizeof(RELES) / sizeof(RELES[0]);
constexpr uint8_t LEITURAS_IGUAIS = 3;  // debounce: 3 leituras de 10 ms

static Config cfg;         // protegida por trava
static Entradas entradas;  // publicadas pela tarefa da lógica
static Saidas saidas;
static bool ocioso = false;
static portMUX_TYPE trava = portMUX_INITIALIZER_UNLOCKED;

static Preferences prefs;
static WebServer servidor(80);
static bool wifiLigado = false;
static uint32_t ultimoUso = 0;

static void escreverRele(const Rele& r, bool ligado) {
    digitalWrite(r.pino, ligado == RELE_ATIVO_ALTO ? HIGH : LOW);
}

// ---------------------------------------------------------------- lógica (10 ms)
static void tarefaLogica(void*) {
    static Logica logica;
    static uint8_t contagem[N_ENT] = {};
    Entradas e;
    esp_task_wdt_add(nullptr);
    TickType_t ciclo = xTaskGetTickCount();
    for (;;) {
        for (size_t i = 0; i < N_ENT; ++i) {
            const bool fechado = digitalRead(ENTRADAS[i].pino) == LOW;
            bool& estado = e.*ENTRADAS[i].campo;
            if (fechado == estado) contagem[i] = 0;
            else if (++contagem[i] >= LEITURAS_IGUAIS) { estado = fechado; contagem[i] = 0; }
        }
        portENTER_CRITICAL(&trava);
        const Config c = cfg;
        portEXIT_CRITICAL(&trava);

        const Saidas s = logica.passo(millis(), e, c);
        for (const Rele& r : RELES) escreverRele(r, s.*r.campo);

        portENTER_CRITICAL(&trava);
        entradas = e;
        saidas = s;
        ocioso = logica.ocioso();
        portEXIT_CRITICAL(&trava);

        esp_task_wdt_reset();
        vTaskDelayUntil(&ciclo, pdMS_TO_TICKS(10));
    }
}

// ---------------------------------------------------------------- página
static void enviarEstado() {
    portENTER_CRITICAL(&trava);
    const Config c = cfg;
    const Entradas e = entradas;
    const Saidas s = saidas;
    portEXIT_CRITICAL(&trava);

    String j;
    j.reserve(2600);
    j = "{\"entradas\":[";
    for (size_t i = 0; i < N_ENT; ++i)
        j += String(i ? "," : "") + "[\"" + ENTRADAS[i].nome + "\"," + (e.*ENTRADAS[i].campo ? 1 : 0) + "]";
    j += "],\"reles\":[";
    for (size_t i = 0; i < N_REL; ++i)
        j += String(i ? "," : "") + "[\"" + RELES[i].nome + "\"," + (s.*RELES[i].campo ? 1 : 0) + "]";
    j += "],\"ajustes\":[";
    for (size_t i = 0; i < N_CAMPOS; ++i) {
        const CampoConfig& f = CAMPOS[i];
        j += String(i ? "," : "") + "{\"k\":\"" + f.chave + "\",\"nome\":\"" + f.nome + "\",\"un\":\"" +
             f.unidade + "\",\"min\":" + f.min + ",\"max\":" + f.max + ",\"v\":" + c.*f.campo + "}";
    }
    j += "]}";
    servidor.sendHeader("Cache-Control", "no-store");
    servidor.send(200, "application/json", j);
}

static void receberAjuste() {
    const String chave = servidor.arg("k");
    if (!servidor.hasArg("v")) return servidor.send(400, "text/plain", "falta v");
    portENTER_CRITICAL(&trava);
    const bool ok = ajustar(cfg, chave.c_str(), servidor.arg("v").toInt());
    const Config c = cfg;
    portEXIT_CRITICAL(&trava);
    if (!ok) return servidor.send(404, "text/plain", "ajuste desconhecido");
    for (size_t i = 0; i < N_CAMPOS; ++i)
        if (chave == CAMPOS[i].chave) prefs.putInt(CAMPOS[i].chave, c.*CAMPOS[i].campo);
    ultimoUso = millis();
    enviarEstado();
}

static void ligarWifi(bool ligar) {
    if (ligar == wifiLigado) return;
    wifiLigado = ligar;
    if (ligar) {
        WiFi.mode(WIFI_AP);
        WiFi.softAP(WIFI_REDE, WIFI_SENHA);
        servidor.begin();
        Serial.printf("Wi-Fi %s em http://%s\n", WIFI_REDE, WiFi.softAPIP().toString().c_str());
    } else {
        servidor.stop();
        WiFi.softAPdisconnect(true);
        WiFi.mode(WIFI_OFF);
        Serial.println("Wi-Fi desligado");
    }
}

// ---------------------------------------------------------------- economia de energia
// Sono leve até qualquer entrada mudar. Acorda pelo nível oposto ao atual, então
// uma chave esquecida fechada não impede o módulo de dormir.
static void dormir(const Entradas& e) {
    Serial.println("Dormindo");
    Serial.flush();
    for (const Entrada& en : ENTRADAS)
        gpio_wakeup_enable((gpio_num_t)en.pino, e.*en.campo ? GPIO_INTR_HIGH_LEVEL : GPIO_INTR_LOW_LEVEL);
    esp_sleep_enable_gpio_wakeup();
    esp_light_sleep_start();
    for (const Entrada& en : ENTRADAS) gpio_wakeup_disable((gpio_num_t)en.pino);
    delay(100);  // tempo para o debounce ver a entrada que acordou
}

void setup() {
    for (const Rele& r : RELES) {  // primeiro de tudo: relés soltos
        escreverRele(r, false);
        pinMode(r.pino, OUTPUT);
        escreverRele(r, false);
        gpio_sleep_sel_dis((gpio_num_t)r.pino);  // mantém o estado no sono leve
    }
    for (const Entrada& en : ENTRADAS) {
        pinMode(en.pino, INPUT_PULLUP);
        gpio_sleep_sel_dis((gpio_num_t)en.pino);
    }
    Serial.begin(115200);

    prefs.begin("conforto");
    for (size_t i = 0; i < N_CAMPOS; ++i)
        ajustar(cfg, CAMPOS[i].chave, prefs.getInt(CAMPOS[i].chave, cfg.*CAMPOS[i].campo));

    esp_task_wdt_init(2, true);  // lógica travada por 2 s: reinicia
    // A lógica começa antes do Wi-Fi e tem prioridade sobre a página.
    xTaskCreatePinnedToCore(tarefaLogica, "logica", 4096, nullptr, 5, nullptr, 1);

    servidor.on("/", HTTP_GET, [] { servidor.send_P(200, "text/html; charset=utf-8", PAGINA); });
    servidor.on("/estado", HTTP_GET, enviarEstado);
    servidor.on("/ajuste", HTTP_POST, receberAjuste);
    ultimoUso = millis();
}

void loop() {
    portENTER_CRITICAL(&trava);
    const Entradas e = entradas;
    const bool parado = ocioso;
    portEXIT_CRITICAL(&trava);

    if (e.ignicao) ultimoUso = millis();
    ligarWifi(millis() - ultimoUso < ESPERA_DORMIR);
    if (wifiLigado) servidor.handleClient();
    else if (parado) dormir(e);
    delay(5);
}
