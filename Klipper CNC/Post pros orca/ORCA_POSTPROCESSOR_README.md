# Pós-processador do OrcaSlicer para caneta

`orca_plotter_postprocessor.py` converte a primeira camada do G-code do Orca em
desenho com caneta para o modo CNC do Klipper. A configuração e o uso estão em
[SETUP_ORCA.md](SETUP_ORCA.md).

## O que o script faz

- Desce a caneta só em movimentos com extrusão positiva, sem depender de Z-hop.
- Sobe a caneta em toda travessia, retração e wipe.
- Ignora saia, borda e torre de purga.
- Desenha só a primeira camada e avisa se o modelo tiver mais de uma.
- Move o desenho para começar em X0 Y0.
- Mantém arcos `G2` e `G3` com centro em `I` e `J`.
- Descarta todo o resto, incluindo `START_PRINT`, temperaturas e ventoinha.

Em caso de erro, o arquivo não é alterado e a saída é diferente de zero.

## Opções

| Opção | Padrão | Função |
|---|---|---|
| `--pen-up` | 1 | Altura da caneta levantada, em mm acima de Z0 |
| `--pen-down` | 0 | Altura de desenho, negativa para pressionar uma caneta com mola |
| `--draw-feed` | 1200 | Velocidade desenhando, em mm/min |
| `--travel-feed` | 3000 | Velocidade com a caneta no alto, em mm/min |
| `--z-feed` | 600 | Velocidade de subida e descida, em mm/min |

## Testes

```
python -m unittest test_orca_plotter_postprocessor
```
