# Casa MQTT

Base para os aparelhos (relógio, geladeira, luzes…) trocarem dados por MQTT com criptografia de ponta a ponta, a mesma do app Nós. O servidor só vê bytes cifrados.

- `Iniciar.bat`: painel em http://localhost:8100. Monta os controles sozinho, a partir do que cada aparelho informa.
- `esp/CasaMqtt`: biblioteca para ESP8266 e ESP32. `esp/exemplo`: projeto PlatformIO completo.
- `js/casa.js`: a mesma coisa para navegador e Node (`Controlador`, `Aparelho`). `exemplos/simulado.js`: aparelho no PC.
- `PROTOCOLO.md`: formato, chaves e limites.

## Experimentar sem placa

    node exemplos/simulado.js luz
    node exemplos/simulado.js geladeira

Abra o painel, crie a casa e digite em "Adicionar aparelho" o código que apareceu.

## Num projeto ESP

`platformio.ini`:

    lib_deps =
        file://D:/Claude/Serviço MQTT/esp/CasaMqtt

```cpp
#include <CasaMqtt.h>
WiFiClient rede;
CofrePadrao cofre;                 // ESP8266 que já usa EEPROM: CofreEeprom cofre(endereco)
CasaMqtt casaMqtt(rede, cofre);

casaMqtt.aoComandar([](JsonObjectConst d, JsonObject r) { /* aplica d e atualiza estado() */ return true; });
casaMqtt.inicia("Luz da sala", "luz", CAMPOS, "broker.hivemq.com");
casaMqtt.roda();                   // no loop, sempre
casaMqtt.estado()["temp"] = 21.5; casaMqtt.mudou();
casaMqtt.codigo();                 // mostre na serial ou na página enquanto !pareado()
```

- ESP8266: as chaves ocupam `sizeof(casa::Guardado)` bytes da EEPROM. Se o projeto chama `EEPROM.begin(n)`, use `n = CofreEeprom::fim(endereco)` ou mais.
- A conexão pode travar o loop por alguns segundos quando o servidor não responde. Controle crítico (compressor, degelo) não deve depender do loop girar sempre.
- Estado e campos precisam caber em 1024 bytes cada, já cifrados (mude no 3º parâmetro de `CasaMqtt`).
- Com servidor de usuário e senha, use `WiFiClientSecure` e a porta 8883; na 1883 a senha do servidor passa aberta (os dados continuam cifrados).

## Testes

    npm install
    sh teste/compilar.sh     # núcleo do ESP no PC; sem isto, esses testes são pulados
    npm test
