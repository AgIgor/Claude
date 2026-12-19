# Geladeira Web

Controlador com ESP32-C3 Super Mini para substituir a placa da Brastemp Ative Inverse BRE50 (frost free, 127 V).

| Pasta | O que é |
|---|---|
| `src/` | Firmware Arduino (`Geladeira_Web.ino` + `tipos.h` + `pagina.h` gerado). Sem bibliotecas externas. |
| `web/index.html` | Página de controle (a mesma no ESP e no simulador). |
| `sim/` | Física + lógica de controle portada para JS (`sim.js`), painel do simulador, `teste.js` para o Node. |
| `simulador/index.html` | Simulador pronto (gerado). Abra direto no navegador; `?avancar=20` avança 20 h ao abrir. |
| `esquema/index.html` | Esquema elétrico em SVG, tabela de ligações, materiais e segurança. |
| `platformio.ini` | Projeto PlatformIO (abra a pasta no VS Code + PlatformIO, ou use o CLI). |
| `tools/build.js` | Gera `src/pagina.h` (gzip) e o simulador a partir de `web/` e `sim/`. |

## Compilar (PlatformIO)

Na pasta raiz (ferramentas em `D:\Dev\.platformio`):

```
python -m platformio run                    # compila
python -m platformio run -t upload          # grava pela USB (COM7; ajuste upload_port)
python -m platformio run -e ota -t upload   # grava pela rede, depois do primeiro upload
python -m platformio device monitor         # serial 115200
```

Partição `min_spiffs.csv` (1,9 MB por programa, com OTA): mantenha a mesma em todas as versões.
Depois de mudar `web/index.html` ou `sim/`, rode `node tools/build.js` na raiz.
Primeira gravação pela USB (sem 127 V ligado). Se a porta não aparecer, segure BOOT ao conectar.

## Primeiro uso

1. Sem Wi-Fi configurado, conecte na rede **Geladeira-Setup** (senha `geladeira123`) e abra http://192.168.4.1 (usuário `admin`, senha `geladeira`).
2. Em Configurações escolha **Roteador** (informe a rede) ou **Só ponto de acesso** (sem roteador), troque as senhas e reinicie.
3. Confira as temperaturas contra um termômetro e ajuste as correções; meça o 3V3 real e informe em “Tensão real do 3V3”.
4. Use **Testar damper** e confirme que ele alterna; se a página mostrar o contrário do real, use **Corrigir damper**.
5. Force um degelo e acompanhe: o resultado (duração e motivo do fim) fica no card de degelo.

## Lógica

Ao mudar a lógica de controle no `.ino`, mude também em `sim/sim.js` (mesmos nomes de funções) e rode `node sim/teste.js` e `node sim/teste.js original`.

## Hardware desta versão

- NTCs 2,7 kΩ com divisor de **5k1** ao GND + 100 nF (ajustável em “Resistor do divisor”).
- Saídas para **módulos de relé com optoacoplador, ativos em LOW** (`RELE_ON LOW` no `.ino`): VCC no 3V3, JD-VCC no 5 V, jumper VCC–JD-VCC retirado.
