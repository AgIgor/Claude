# Conversor de G-code para Plotter Klipper

Ferramenta para converter desenhos (Inkscape) e modelos 3D (slicers) em G-code compatível com seu Klipper configurado como plotter.

## Conversores Disponíveis

### 1. **convert_ngc_to_klipper.ps1** - Inkscape NGC
Converte arquivos `.ngc` gerados pelo Inkscape.

**Uso:**
```powershell
./convert_ngc_to_klipper.ps1 -InputFile seu_desenho.ngc
```

**Parâmetros:**
- `-ArcSegmentLength 1.0` → Comprimento dos segmentos de arco (menor = mais suave)

---

### 2. **convert_slicer_to_plotter.ps1** - OrcaSlicer/Cura/Prusaslicer
Converte arquivos `.gcode` de slicers 3D, removendo comandos de impressora e mantendo apenas movimentos XY com controle de altura Z para caneta.

**Uso:**
```powershell
./convert_slicer_to_plotter.ps1 -InputFile seu_modelo.gcode
```

- `-ArcSegmentLength 1.0` → Comprimento dos segmentos de arco
- `-PenUpZ 3.0` → Altura Z para levantar caneta (Z > 3mm = PEN_UP)
- `-PenDownZ 1.0` → Altura Z para descer caneta (Z < 1mm = PEN_DOWN)

**Comandos removidos:**
- M73, M83, M82, M104, M109, M140, M190, M106, M107
- M203, M204, M205, M220, M221, M84
- G10, G29, G92
- START_PRINT, BED_TEMP, PRINT_END
- EXCLUDE_OBJECT_*, SET_VELOCITY_LIMIT
- Parâmetro E (extrussão) e comentários

---

### 3. **auto_convert_ngc.ps1** - Automação Integrada
Script unificado que detecta e converte automaticamente NGC ou G-code de slicer.

**Modos de uso:**

#### Converter um arquivo específico:
```powershell
./auto_convert_ngc.ps1 -Mode single -InputFile seu_arquivo.ngc -Type inkscape
```

#### Converter todos da pasta:
```powershell
./auto_convert_ngc.ps1 -Mode all -Filter *.ngc -Type inkscape
./auto_convert_ngc.ps1 -Mode all -Filter *.gcode -Type slicer
```

#### Monitorar e converter automaticamente:
```powershell
./auto_convert_ngc.ps1 -Mode watch -Filter *.ngc -Type inkscape
./auto_convert_ngc.ps1 -Mode watch -Filter *.gcode -Type slicer -PollSeconds 2
```

**Parâmetros:**
- `-Mode` → `single`, `all` ou `watch`
- `-Type` → `inkscape`, `slicer` ou `auto` (detecta pela extensão)
- `-InputFile` → arquivo para modo single
- `-Filter` → padrão de busca (*.ngc, *.gcode, etc)
- `-Folder` → pasta a processar (padrão: pasta atual)
- `-ArcSegmentLength` → qualidade de arcos (padrão: 1.0)
- `-Force` → reconverter mesmo se já existe

---

## Guia Rápido por Fonte

### Desenhos do Inkscape
1. Exporte como G-code (extensão `.ngc`)
2. Execute:
```powershell
./auto_convert_ngc.ps1 -Mode single -InputFile seu_desenho.ngc
```
3. Use arquivo `seu_desenho_klipper.gcode` no Klipper

### Modelos 3D no OrcaSlicer
1. Adapte seu modelo para desenho 2D (baixa altura, poucos layers)
2. Exporte o Gcode normal (`.gcode`)
3. Execute:
```powershell
./auto_convert_slicer_to_plotter.ps1 -InputFile seu_modelo.gcode -PenUpZ 5 -PenDownZ 0.1
```
4. Use arquivo `seu_modelo_plotter.gcode` no Klipper

---

## Resultado Esperado

Todos os conversores geram G-code com:
- ✓ Macros Klipper: `START_PLOT`, `PLOT_MODE`, `PEN_UP`, `PEN_DOWN`, `PRINT_MODE`
- ✓ Comandos normalizados: `G0`, `G1` (sem leading zeros)
- ✓ Arcos linearizados em segmentos G1
- ✓ Sem comentários em parênteses
- ✓ Sem comandos de impressora 3D
- ✓ Pronto para `GCODE_OFFSET` do seu macro.cfg

---

## Troubleshooting

| Erro | Causa | Solução |
|------|-------|--------|
| "Unknown command: G00" | Leading zero não removido | Atualize os conversores |
| "Unknown command: PEN_UP" | Macro não definida | Verifique suas macros em macro.cfg |
| Cursor não baixa | PenDownZ muito alto | Diminua `-PenDownZ` para slicer |
| Muitas linhas | Arc resolution alta | Aumente `-ArcSegmentLength` |

---

## Arquivos de Configuração

Certifique-se que seu `macro.cfg` inclui:
```
[gcode_macro PEN_UP]
gcode:
    G1 Z 9.6 F500

[gcode_macro PEN_DOWN]
gcode:
    G1 Z 7 F300

[gcode_macro START_PLOT]
gcode:
    M104 S0
    M140 S0
    M106 S0
    G28
    G90

[gcode_macro PLOT_MODE]
gcode:
    M104 S0
    M140 S0
    M106 S0
    SET_VELOCITY_LIMIT VELOCITY=200 ACCEL=1200 SQUARE_CORNER_VELOCITY=15
    G90
    SET_GCODE_OFFSET X=-50 Y=-50

[gcode_macro PRINT_MODE]
gcode:
    SET_GCODE_OFFSET X=0 Y=0
```
