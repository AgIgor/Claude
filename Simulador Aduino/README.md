# Simulador Arduino (Uno / Nano)

Abra com `Iniciar.bat` (http://localhost:8095). O sketch é compilado pelo PlatformIO e o mesmo `.hex` que iria para a placa roda num ATmega328P emulado.

## O que é simulado
- **Chip:** instruções, timers/PWM, interrupções, ADC, serial, I2C, EEPROM (persistente), watchdog, sono, SRAM com lixo ao ligar e uso da pilha.
- **Elétrica:** tensão e corrente em cada nó. Saída do pino com ~25 Ω, pull-up de 35 kΩ, diodos de proteção, pino solto com ruído, impedância no ADC, repique de botão.
- **Avisos:** pino acima de 20/40 mA, LED sem resistor, curto, 12 V no pino, USB acima de 500 mA, motor sem diodo, I2C preso, falta de RAM.

## O que não é
- ESP32/ESP8266 (o QEMU da Espressif não emula GPIO de saída, ADC nem Wi-Fi).
- I2C por software, dispositivos SPI, serial nos pinos 0/1 com outros aparelhos, tempo de espera do bootloader.
- Valores são típicos de datasheet: ruído elétrico, aquecimento e tolerâncias reais variam.

## Estrutura
- `motor/`: `circuito.js` (solver), `placa.js` (chip + placa), `nucleo.js` (execução rápida), `componentes.js`
- `web/`: interface; depois de mudar algo em `motor/` ou `web/`, rode `npm run build`
- `compilar.mjs`, `servidor.mjs`: PlatformIO e servidor local (só aceita este PC)
- `circuitos/`: circuitos salvos; `.build/`: compilações (pode apagar)
- `npm test`: testes com sketches reais
