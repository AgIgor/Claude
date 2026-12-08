# Klipper CNC

Desenho com caneta e fresagem de PCB na Ender 3 V3 SE com Klipper, mantendo a
função de impressora.

O desenho com caneta usa o mesmo modo CNC, sem spindle nem malha. O jeito
principal é o programa [PCB Caneta](plotter/README.md): abre PNG ou SVG, mostra a
prévia, controla a máquina e envia o trabalho. O caminho pelo OrcaSlicer continua
em [Post pros orca/SETUP_ORCA.md](Post%20pros%20orca/SETUP_ORCA.md).

A máquina sempre liga em modo impressora. `CNC_MODE` ativa a fresagem e
`PRINT_MODE` volta com `RESTART`, que recarrega tudo do `printer.cfg`.

## Arquivos

| Arquivo | Função |
|---|---|
| `config/cnc.cfg` | Macros do modo CNC e valores ajustáveis em `_CNC_VARS` |
| `config/macro.cfg` | Macros da impressora, com bloqueios para o modo CNC |
| `config/printer.cfg` | Inclui `cnc.cfg` e usa `resolution: 0.1` em `[gcode_arcs]` |
| `tools/pcb2klipper.py` | Converte o G-code de CAM para o Klipper |
| `tools/test_pcb2klipper.py` | Testes do conversor |
| `plotter/` | PCB Caneta: PNG/SVG para caneta, com controle da máquina |
| `Post pros orca/orca_plotter_postprocessor.py` | Converte o G-code do Orca para desenho com caneta |

O backup anterior ao modo CNC está na impressora, em `config/backup_pre_cnc/`.

## Antes da primeira fresagem

1. Monte o spindle e meça a distância da fresa até o bico. Preencha
   `tool_offset_x` e `tool_offset_y` em `_CNC_VARS`.
2. Ligue o spindle com fonte própria, por relé ou SSR acionado pela saída da
   ventoinha de peça (`PA0`). Não ligue o motor direto na placa.
3. Ajuste `spinup_ms` conforme o tempo de aceleração do spindle.
4. Rode `PROBE_ACCURACY` para medir a repetibilidade do CR Touch sobre o cobre.

Enquanto o spindle estiver ligado à saída da ventoinha, o controle de ventoinha
do Mainsail também liga o spindle.

## Gerar o arquivo

Exporte Gerber e Excellon no KiCad, gere o G-code no FlatCAM em milímetros e
coordenadas absolutas, e converta:

```
python tools/pcb2klipper.py placa.nc
```

O resultado é `placa_klipper.gcode`, que você envia pelo Mainsail. Comandos
desconhecidos, corte com spindle desligado, `G0` dentro do material e avanço
acima de 1000 mm/min interrompem a conversão. Use `--help` para ver as opções.

## Fresar uma placa

1. `CNC_MODE`
2. `G28` sem fresa no mandril. O Z desce até o CR Touch acionar, com o bico a
   cerca de 2,3 mm da superfície, e uma fresa saliente bateria. A caneta com
   mola pode ficar montada.
3. Leve a ponta do spindle ao canto inferior esquerdo da placa e use `CNC_ZERO_XY`.
4. `CNC_MESH W=<largura> H=<altura>`, com as medidas da placa em mm.
5. Coloque a fresa, encoste no cobre e use `CNC_ZERO_Z`.
6. Rode o arquivo pelo Mainsail.
7. `PRINT_MODE`, e depois `G28` antes de imprimir.

Para testar no ar, zere o Z alguns milímetros acima do cobre e rode o arquivo
com o spindle desligado da fonte.

O trabalho só começa com zero XY, zero Z feito depois da malha e malha `cnc`
carregada, e se couber no curso da máquina e na área da malha.

## Pausa, troca de fresa e cancelamento

- **Pausa:** sobe a fresa e desliga o spindle.
- **Retomada:** sobe até a altura segura, volta em XY, religa o spindle e desce
  devagar até a altura de corte.
- **Troca de fresa:** sobe 30 mm e abre um diálogo no Mainsail. A retomada só é
  aceita depois de um novo `CNC_ZERO_Z`.
- **Cancelamento:** sobe a fresa e só então desliga o spindle.

## Limitações conhecidas

- O nivelamento usa o CR Touch. Sonda condutiva exige `[probe]`, que não convive
  com `[bltouch]` na mesma configuração.
- Os drivers não aceitam spreadCycle pelo UART, então a fresagem roda em stealthChop.
- O pó de FR-4 faz mal à saúde e não deve chegar às guias e à eletrônica. Use
  aspiração. O fenolite (FR-1) é mais fácil para os primeiros testes.
