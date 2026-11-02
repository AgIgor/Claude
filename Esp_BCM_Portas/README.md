# Esp_BCM — módulo de carroceria sem fio (ESP32 + ESP-NOW)

Protótipo de BCM automotivo: um ESP32 DevKit **central** lê os botões do painel e manda
comandos sem fio para um ESP32-C3 Super Mini em **cada porta**. A porta executa a ação e
responde com **ACK**. Cada módulo recebe sua posição por uma página web da central, e todas
as saídas acionam relés automotivos de 5 pinos.

| Porta | Vidro | Trava | Seta | Espelho (ajuste) | Rebatimento |
|---|:-:|:-:|:-:|:-:|:-:|
| Dianteira esq. (DE) / dir. (DD) | ✔ | ✔ | ✔ | ✔ | ✔ |
| Traseira esq. (TE) / dir. (TD) | ✔ | ✔ | – | – | – |

## Estrutura

```
platformio.ini          2 ambientes: central e door
lib/BcmLink/            código compartilhado
  BcmProtocol.h         formato do pacote, comandos, status
  BcmLink.*             ESP-NOW + fila RX + HMAC
  Button.h              debounce / tempo pressionado
  Motor.h               motor por relés com modo "segurar" e "pulso", tempo máx. e corrente
src/central/            firmware da central  (config.h = pinos, web_page.h = configuração)
src/door/               firmware da porta, igual nas 4 portas (config.h = pinos)
```

Gravação (PlatformIO):

```
pio run -e central -t upload
pio run -e door    -t upload      # repita em cada ESP32-C3 de porta
pio device monitor                # 115200
```

Se o C3 não aparecer na USB, segure BOOT, aperte RESET e solte BOOT.

## Usar só algumas portas (ex.: só as traseiras)

Em `src/central/config.h`:

```cpp
constexpr bool DOOR_INSTALLED[4] = {false, false, true, true};  // DE, DD, TE, TD
```

Grave a central de novo. As portas usam o firmware de sempre. Com essa opção:

- os botões das portas desativadas não são lidos e os pinos ficam livres para outro uso;
- sem dianteiras, seta, pisca-alerta, espelho e rebatimento também ficam desligados,
  e os GPIO 34–39 dispensam os resistores de pull-up;
- as posições desativadas não aparecem na configuração;
- trava/destrava continua indo para todas as portas instaladas.

Para montar só as traseiras na central, ligue apenas PAIR, LED, vidros TE (18/19),
vidros TD (21/22), trava (23) e destrava (25).

## Configuração das portas

Os módulos de porta usam **o mesmo firmware** e guardam a posição na flash.

1. **Central**: segure o botão **BOOT (PAIR)** por 3 s e solte (ou envie `parear`). Ela abre
   a rede Wi-Fi `BCM-XXXX`, com a senha mostrada no terminal serial. Anote essa senha: ela
   é gerada uma vez por central e só aparece ali.
2. Conecte o celular nessa rede. A página abre sozinha ou em `http://192.168.4.1`.
3. Cada módulo novo aparece com um número, e o LED dele pisca essa mesma quantidade de vezes.
4. Escolha a posição de cada módulo e toque em **Definir**. A central envia posição, ID da
   rede e chave, e o LED da porta fica **aceso fixo**.
5. **Testar** pulsa a trava da porta, sem mudar o estado, e pisca o LED rápido. Use isso com o
   módulo já montado, quando o LED fica escondido.
6. Toque em **Concluir**. A configuração também fecha após 10 min sem alterações.

**Remover** faz a porta esquecer a central e voltar à lista, sem abrir o forro. Para trocar
a posição de um módulo, remova e defina de novo. Para trocar um módulo com defeito, remova
o antigo e defina o novo. Se a porta estiver desligada ao remover, ela mantém a rede antiga
até alguém segurar o BOOT dela por 10 s.

Pelo terminal, o mesmo processo usa `parear`, `status`, `definir 1 te`, `testar te`,
`remover te` e `fim`.

| Botão PAIR | Central | Porta |
|---|---|---|
| clique | imprime status | imprime status |
| 3 s | abre/fecha a configuração | procura a central por 60 s |
| 10 s (LED fica aceso fixo) | **apaga todas as portas** e cria rede/chave nova | esquece a central |

**LED da central:** fixo = todas as portas online · pisca lento = alguma offline ·
pisca rápido = configurando · piscada curta a cada 2 s = nada definido.
**LED da porta:** fixo = falando com a central · lento = sem sinal · rápido = aguardando a
central · N piscadas e pausa = módulo número N na lista.

## Ligações da central (entradas ativas em nível baixo: botão para o GND)

| Função | GPIO | | Função | GPIO |
|---|---|---|---|---|
| PAIR (BOOT) | 0 | | Trava | 23 |
| LED status | 2 | | Destrava | 25 |
| Vidro DE sobe/desce | 13 / 14 | | Seta esq. (chave) | 26 |
| Vidro DD sobe/desce | 16 / 17 | | Seta dir. (chave) | 27 |
| Vidro TE sobe/desce | 18 / 19 | | Pisca-alerta (pulso) | 32 |
| Vidro TD sobe/desce | 21 / 22 | | Saída indicador do painel | 5 |
| Seletor espelho (aberto=E, GND=D) | 33 | | Rebater/abrir (pulso) | 4 |
| Espelho cima/baixo | 34 / 35 ⚠ | | Espelho esq./dir. | 36 / 39 ⚠ |
| Relé do 12 V das portas (saída) | 12 ⚠ | | Ignição (ligada = GND) | 15 |

⚠ GPIO 34, 35, 36 e 39 são somente entrada e **não têm pull-up interno**: coloque um
resistor de 10 kΩ de cada um até o 3V3.

⚠ GPIO 12 precisa estar em nível baixo no boot: acione o relé por MOSFET, com diodo de roda
livre na bobina e pull-down de 10 kΩ no gate. Assim o relé também abre se a central resetar.

Ignição: isole o 12 V com optoacoplador ou transistor; ignição ligada coloca o GPIO 15 em GND.
Sem esse sinal, use `PIN_IGNITION = -1`, mas aí o desligamento depende só da inatividade.

## Ligações da porta (ESP32-C3 Super Mini)

| Função | GPIO | Relés |
|---|---|---|
| Vidro (A=sobe, B=desce) | 5 / 6 | 2 |
| Trava (A=trava, B=destrava) | 7 / 10 | 2 |
| Espelho: comum / vertical / horizontal (só dianteiras) | 3 / 4 / 20 | 3 |
| Rebatimento (A=rebate, B=abre) (só dianteiras) | 0 / 1 | 2 |
| Seta (só dianteiras) | 21 | 1 |
| Sensor de corrente do vidro (opcional) | 2 | ACS712 com divisor |
| PAIR (BOOT) / LED | 9 / 8 | na própria placa; LED ativo em nível baixo |

Não ligue relés nos GPIO 2, 8 ou 9 (strapping). O GPIO 21 transmite o log da ROM no boot, então
a seta pode dar um pulso rápido ao ligar. O ADC do C3 lê até cerca de 2,5 V: recalibre
`WINDOW_STALL_ADC` ao ligar o sensor. Com o sensor no GPIO 2, ele não pode puxar o pino para
baixo durante a gravação.

**Acionamento:** o C3 não aciona a bobina direto. Use transistor ou MOSFET por relé, com diodo
de roda livre e pull-down de 10 kΩ na entrada, para o relé ficar solto durante o boot.
GPIO em HIGH energiza a bobina.

**Motor de 2 fios (vidro, trava, rebatimento):** um relé em cada terminal do motor. Pino 30 no
motor, 87 no +12 V e 87a no GND. Em repouso, os dois terminais ficam em GND.

**Espelho de 3 fios:** um relé para cada fio (comum, vertical e horizontal), ligado do mesmo jeito.

| Movimento | Comum | Vertical | Horizontal |
|---|:-:|:-:|:-:|
| Parado | GND | GND | GND |
| Cima | GND | +12 V | GND |
| Baixo | +12 V | GND | +12 V |
| Direita | GND | GND | +12 V |
| Esquerda | +12 V | +12 V | GND |

O eixo parado sempre fica no mesmo nível do comum, senão ele gira junto.

## Comportamento

- **Vidros e ajuste do espelho: "segurar para mover".** Enquanto o botão está pressionado,
  a central reenvia o comando a cada 100 ms. Se a porta ficar **350 ms sem receber**
  (central desligou, rádio caiu), o motor para sozinho. Tem também tempo máximo
  (8 s no vidro) e, com o sensor ligado, parada por corrente (fim de curso/obstáculo).
  Depois de parar por limite, o motor só volta a girar quando o botão for solto.
- **Trava/destrava:** vai para todas as portas pareadas. Com `AUTO_FOLD_ON_LOCK`, travar
  rebate os espelhos e destravar abre.
- **Setas:** quem marca o ritmo do pisca é a central, então no pisca-alerta as duas portas
  piscam juntas. A porta apaga a seta se ficar 1 s sem notícias.
- **Respostas:** cada comando com confirmação é reenviado até 4 vezes (a cada 80 ms) até
  chegar o ACK. A central imprime, por exemplo:

```
>> Travando portas
[DE] TRAVA TRAVAR -> OK
[DD] TRAVA TRAVAR -> OK
[TE] TRAVA TRAVAR -> OK
[TD] TRAVA TRAVAR -> SEM RESPOSTA (4 tentativas)
[DE] TRAVA TRAVAR -> CONCLUIDO          <- RESULT: o pulso do atuador terminou
[TE] ESPELHO CIMA -> NAO SUPORTADO
```

`OK` = recebeu e executou (ou começou a executar). Ações com duração (trava, rebatimento) e
paradas automáticas do vidro também mandam um `RESULT` quando terminam.

## Economia de energia (carro parado)

A central fica ligada direto no 12 V e controla o 12 V das portas por um relé.

- **Desligar:** após `DOOR_OFF_IDLE_MS` (5 min) sem atividade, a central envia `CMD_SLEEP`.
  Cada porta grava o contador anti-replay e responde. Depois disso, ou ao esgotar as
  tentativas, a central abre o relé, desliga o rádio e entra em light sleep.
- **Fica acordada com:** ignição ligada, pisca-alerta, seta, configuração, qualquer botão
  pressionado ou vidro/espelho em movimento.
- **Acordar:** qualquer botão, a ignição ou o terminal serial. A central fecha o relé, envia
  ping a cada 50 ms e guarda os comandos até cada porta responder (até 2 s). O comando que
  acordou o carro não se perde, mas o primeiro comando sofre o atraso do boot das portas.
- O seletor do espelho não acorda a central, porque fica fechado na posição "direito".

Use um relé automotivo dimensionado pela soma medida dos motores e um fusível por porta.
O terminal aceita `dormir` para testar sem esperar os 5 min.

## Testar sem montar os botões

No monitor serial da central (115200, fim de linha LF):

```
status                     parear / fim / reset
definir 1 te               testar te               remover te
travar                     destravar
vidro dd sobe 3000         vidro te desce          vidro de para
seta e   seta d   seta off alerta
espelho e cima 500         espelho d esq
rebater                    abrir
dormir
```

## Protocolo e segurança

- ESP-NOW no canal Wi-Fi 1 (`bcm::kChannel`), sem roteador. Latência típica < 5 ms.
- Pacote de 44 bytes: ID da rede, contador, reqId, comando, argumento, status e estado da porta.
- Todo comando é autenticado com **HMAC-SHA256** (truncado a 8 bytes) usando uma chave de
  128 bits gerada pela central. Um ESP32 de outro carro ou um "clonador" não consegue destravar.
- **Anti-replay:** contador crescente salvo na flash. Gravar um "destravar" e retransmitir
  depois não funciona.

Limitações do protótipo (resolver antes de ir para um carro):

- A chave vai em texto puro quando uma posição é definida. Em produção, use troca de chaves
  ECDH (mbedTLS já vem no ESP32) ou pareamento por cabo/NFC.
- Não existe antiesmagamento de verdade: o vidro só para por corrente se o sensor estiver
  ligado e calibrado. Subida automática ("one-touch") **só** com antiesmagamento.
- Alimentação automotiva: use um conversor buck 12 V → 5 V com proteção contra
  *load dump*/transientes (ISO 7637), TVS e fusível por motor. O 3V3 do DevKit não
  aguenta ruído de motor; separe o GND de potência do GND de sinal.
- Portas de lata atenuam bastante o 2,4 GHz. Se o alcance for curto, use antena externa
  (ESP32-WROOM-32U) ou ative o modo Long Range (`WIFI_PROTOCOL_LR`) nos dois lados.
- Para funções críticas, um BCM real mantém fio/CAN de reserva. Aqui, a perda do rádio só
  garante parada segura (motores param, seta apaga).
