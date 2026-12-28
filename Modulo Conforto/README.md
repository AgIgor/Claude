# Módulo Conforto

Módulo 12 V com ESP32 DevKit que comanda limpador, setas, lanterna, farol baixo, farol alto e milha
por relés. Carro: Ford Fiesta Street 2004. **As ligações no carro estão em [FIESTA.md](FIESTA.md)**; este arquivo
traz o funcionamento, os pinos do ESP32 e a bancada.

**Estado:** compila e a lógica passa nos testes no PC. Ainda não foi testado na placa nem no carro.

## O que faz

| Função | Comportamento |
|---|---|
| Setas | Pisca com a ignição ligada. Um toque rápido dá 3 piscadas; tocar para o outro lado troca na hora |
| Pisca-alerta | Funciona sempre, mesmo sem ignição, e tem prioridade sobre as setas |
| Limpador | Intermitente com pausa ajustável, velocidade baixa e alta. Só com ignição |
| Limpador traseiro | Contínuo, como o original, ou com intervalo ajustável. Só com ignição |
| Esguicho dianteiro | Varre enquanto a alavanca está acionada e dá mais 3 varridas ao soltar |
| Farol baixo | Com ignição; acende a lanterna junto |
| Farol alto | O baixo apaga (lâmpada H4); dá para manter os dois |
| Lampejo | Mesmo fio do alto. Sem ignição, acende por no máximo 5 s |
| Milha | Com ignição e lanterna, ou só com o alto (ajuste) |
| Farol ao sair | Desligou a ignição com o baixo ligado: baixo e lanterna por 30 s. Também com um lampejo até 10 s depois de desligar |
| Luz esquecida | Com a ignição desligada, a lanterna apaga após 10 min. Mexer na chave acende de novo |

## Ajustes pelo celular

Conecte no Wi-Fi `Modulo-Conforto`, senha `conforto12`, e abra **http://192.168.4.1**. A página mostra
entradas e relés ao vivo e grava os tempos na memória. O Wi-Fi fica ativo com a ignição ligada e por
2 min depois. Troque a senha em `src/config.h` antes de usar no carro.

Depois disso, se nada estiver aceso, o ESP32 dorme e acorda quando qualquer entrada muda.

## Ligações

### Entradas

| GPIO | Função | | GPIO | Função |
|---|---|---|---|---|
| 13 | Ignição | | 25 | Lanterna |
| 14 | Limpador intermitente | | 26 | Farol baixo |
| 4 | Esguicho | | 27 | Farol alto / lampejo |
| 32 | Seta esquerda | | 15 | Milha |
| 33 | Seta direita | | 5 | Limpador traseiro |

Todas usam o pull-up interno do ESP32 e são ativas em GND: não precisam de resistor externo.

As duas setas fechadas juntas = pisca-alerta. Na posição alto, o contato do baixo pode abrir.

Na bancada, basta ligar o GPIO ao GND. **No carro, nunca ligue um fio de 12 V direto no ESP32.** Use um
optoacoplador PC817 por entrada:

```
Chave que fecha para o GND:
 +12V protegido ──[1k5 1/4W]──►|── fio da chave ── chave ── GND
                               LED do PC817 (1N4148 em antiparalelo)

Sinal que fornece +12V (ignição, ou chave original que chaveia o positivo):
 sinal 12V ──[1k5 1/4W]──►|── GND

Lado do ESP32, igual nos dois casos:  GPIO ── coletor | emissor ── GND
```

No Street os sinais são de +12 V (segunda ligação). O PC817 do esguicho vai em paralelo com a bomba: veja o FIESTA.md.

O módulo só lê o esguicho. A bomba continua com o próprio comando.

### Saídas

GPIO → entrada do ULN2003A → bobina do relé → +12 V. Pino COM do ULN no +12 V das bobinas (proteção
contra o pico da bobina). Use **dois ULN2003A, 4 relés em cada**, por causa do aquecimento.

| GPIO | Relé | Carga típica | Relé e fusível sugeridos |
|---|---|---|---|
| 16 | K1 Lanterna | 3 a 5 A | 30 A, fusível 10 A |
| 17 | K2 Farol baixo | 9 A (2 × 55 W) | 30/40 A, fusível 15 A |
| 18 | K3 Farol alto | 10 A (2 × 60 W) | 30/40 A, fusível 15 A |
| 19 | K4 Milha | 9 A | 30/40 A, fusível 15 A |
| 21 | K5 Seta esquerda | 4 A | 30 A, fusível 10 A comum às setas |
| 22 | K6 Seta direita | 4 A | 30 A |
| 23 | K7 Limpador | motor | 5 pinos 30/40 A, fusível original do motor |
| 2 | K8 Limpador traseiro | motor | 30 A, mesmo fusível |

Módulos azuis de relé de 10 A servem só para a bancada (use `RELE_ATIVO_ALTO = false` em
`src/config.h`): faróis e motor passam do limite deles na partida.

Retire o relé de pisca original: quem pisca agora são K5 e K6.

### Limpador

A ligação está no FIESTA.md. K7 solto devolve o motor ao circuito original, que leva o braço ao repouso. Por
isso o módulo só dá um pulso para cada varrida.

Ajuste na página: "duração de uma varrida" com o tempo real do seu motor e, se o braço não sair do
repouso no intermitente, aumente o "pulso de partida".

### Alimentação

+12 V da bateria → fusível 2 A → diodo contra inversão (1N5822) → TVS SMBJ18A ao GND → 470 µF/35 V →
conversor buck 5 V (entrada de 36 V ou mais) → pino 5V do ESP32. Tire o 12 V das bobinas depois do mesmo diodo.

Meça o consumo com o módulo dormindo: na placa DevKit, o regulador e o chip USB gastam mais que o ESP32.

## Segurança

- Se o módulo falhar, os relés soltam e **o farol apaga**. Monte o plugue reserva descrito no FIESTA.md,
  que devolve as luzes à fiação original.
- Se a lógica travar por 2 s, o ESP32 reinicia sozinho.
- Teste tudo na bancada com lâmpadas pequenas antes de ligar ao carro.

## Compilar e testar

```
python -m platformio run              # compila
python -m platformio run -t upload    # grava pela USB
```

Se a gravação não começar, segure BOOT e desconecte o GPIO 2 (K8).

Teste da lógica no PC (g++ do pacote `toolchain-gccmingw32` do PlatformIO):

```
g++ -std=c++11 -static -o teste/teste.exe teste/teste.cpp lib/logica/src/logica.cpp
teste/teste.exe
```

`lib/logica` = regras e tempos · `src/config.h` = pinos, senha e tipo de relé · `src/main.cpp` = placa,
página e sono · `web/index.html` = página.
