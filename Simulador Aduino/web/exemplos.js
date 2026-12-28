const P = 'placa:';
const fio = (de, para, cor) => ({ de, para, cor });
export const EXEMPLOS = {
  'Pisca LED': {
    placa: 'uno', libs: [],
    comps: [{ id: 'led1', tipo: 'led', x: 430, y: 40, props: { cor: 'red' } }, { id: 'r1', tipo: 'resistor', x: 330, y: 110, props: { ohms: 220 } }],
    fios: [fio(P + '13', 'r1:1', '#e5a50a'), fio('r1:2', 'led1:A', '#e5a50a'), fio('led1:C', P + 'GND.1', '#3d3846')],
    codigo: `void setup() {
  Serial.begin(115200);
  pinMode(13, OUTPUT);
}

void loop() {
  digitalWrite(13, HIGH);
  Serial.println("ligado");
  delay(500);
  digitalWrite(13, LOW);
  Serial.println("desligado");
  delay(500);
}
`,
  },
  'Botão, potenciômetro e servo': {
    placa: 'uno', libs: ['arduino-libraries/Servo'],
    comps: [{ id: 'bt1', tipo: 'botao', x: 40, y: 330, props: {} }, { id: 'pot1', tipo: 'pot', x: 200, y: 310, props: {} }, { id: 'servo1', tipo: 'servo', x: 420, y: 40, props: {} }, { id: 'bz1', tipo: 'buzzer', x: 420, y: 230, props: {} }],
    fios: [fio('bt1:1.r', P + '2', '#1c71d8'), fio('bt1:2.r', P + 'GND.2', '#3d3846'), fio('pot1:SIG', P + 'A0', '#2ec27e'), fio('pot1:VCC', P + '5V', '#e01b24'), fio('pot1:GND', P + 'GND.3', '#3d3846'),
      fio('servo1:PWM', P + '9', '#e5a50a'), fio('servo1:V+', P + '5V', '#e01b24'), fio('servo1:GND', P + 'GND.1', '#3d3846'), fio('bz1:2', P + '8', '#9141ac'), fio('bz1:1', P + 'GND.1', '#3d3846')],
    codigo: `#include <Servo.h>

Servo servo;
volatile unsigned int bordas = 0;   // mostra o repique do botão

void contar() { bordas++; }

void setup() {
  Serial.begin(115200);
  pinMode(2, INPUT_PULLUP);
  attachInterrupt(digitalPinToInterrupt(2), contar, FALLING);
  servo.attach(9);
}

void loop() {
  int pot = analogRead(A0);
  servo.write(map(pot, 0, 1023, 0, 180));
  if (digitalRead(2) == LOW) tone(8, 880, 60);

  static unsigned long t = 0;
  if (millis() - t >= 500) {
    t = millis();
    Serial.print("pot=");
    Serial.print(pot);
    Serial.print("  bordas do botao=");
    Serial.println(bordas);
  }
}
`,
  },
  'Termômetro NTC com LCD': {
    placa: 'nano', libs: ['marcoschwartz/LiquidCrystal_I2C'],
    comps: [{ id: 'lcd1', tipo: 'lcd1602', x: 40, y: 230, props: {} }, { id: 'ntc1', tipo: 'ntc', x: 330, y: 60, props: { r25: 2700 } }, { id: 'r1', tipo: 'resistor', x: 330, y: 140, props: { ohms: 5100 } }],
    fios: [fio('ntc1:1', P + '5V', '#e01b24'), fio('ntc1:2', P + 'A0', '#2ec27e'), fio('r1:1', P + 'A0', '#2ec27e'), fio('r1:2', P + 'GND.1', '#3d3846'),
      fio('lcd1:GND', P + 'GND.1', '#3d3846'), fio('lcd1:VCC', P + '5V', '#e01b24'), fio('lcd1:SDA', P + 'A4', '#1c71d8'), fio('lcd1:SCL', P + 'A5', '#e5a50a')],
    codigo: `#include <Wire.h>
#include <LiquidCrystal_I2C.h>

LiquidCrystal_I2C lcd(0x27, 16, 2);

void setup() {
  Serial.begin(115200);
  lcd.init();
  lcd.backlight();
  lcd.print("Temperatura");
}

void loop() {
  float adc = analogRead(A0);
  float r = 5100.0 * (1023.0 / adc - 1.0);          // NTC 2,7k em cima, 5k1 embaixo
  float t = 1.0 / (1.0 / 298.15 + log(r / 2700.0) / 3950.0) - 273.15;
  lcd.setCursor(0, 1);
  lcd.print(t, 1);
  lcd.print((char)223);
  lcd.print("C   ");
  Serial.println(t, 2);
  delay(500);
}
`,
  },
  'Ventoinha 12 V com MOSFET e PWM': {
    placa: 'uno', libs: [],
    comps: [{ id: 'q1', tipo: 'mosfet', x: 400, y: 60, props: {} }, { id: 'rg', tipo: 'resistor', x: 330, y: 20, props: { ohms: 150 } }, { id: 'rp', tipo: 'resistor', x: 330, y: 190, props: { ohms: 10000 } },
      { id: 'fan1', tipo: 'motor', x: 540, y: 30, props: {} }, { id: 'd1', tipo: 'diodo', x: 540, y: 170, props: {} }, { id: 'f1', tipo: 'fonte', x: 540, y: 250, props: {} }],
    fios: [fio(P + '9', 'rg:1', '#e5a50a'), fio('rg:2', 'q1:G', '#e5a50a'), fio('rp:1', 'q1:G', '#e5a50a'), fio('rp:2', P + 'GND.1', '#3d3846'), fio('q1:S', P + 'GND.1', '#3d3846'),
      fio('q1:D', 'fan1:-', '#1c71d8'), fio('d1:A', 'fan1:-', '#1c71d8'), fio('d1:K', 'fan1:+', '#e01b24'), fio('f1:+', 'fan1:+', '#e01b24'), fio('f1:-', P + 'GND.2', '#3d3846')],
    codigo: `void setup() {
  pinMode(9, OUTPUT);
  Serial.begin(115200);
}

void loop() {
  for (int v = 0; v <= 255; v += 51) {
    analogWrite(9, v);
    Serial.print("PWM ");
    Serial.println(v);
    delay(1500);
  }
}
`,
  },
};
