# Desenhar PCB com caneta pelo OrcaSlicer

O Orca preenche a área do cobre com linhas, e o script transforma a primeira
camada em desenho: a caneta desce onde haveria extrusão e sobe no resto.

## Configurar o Orca

Crie um perfil de processo separado para a caneta:

| Ajuste | Valor |
|---|---|
| Altura da camada e da primeira camada | Altura do modelo, com uma camada só |
| Largura de linha | Um pouco menor que a ponta da caneta, para as linhas se sobreporem |
| Preenchimento e camadas sólidas | 100%, sem vãos no cobre |
| Saia e borda | Desligadas (o script ignora, mas elas mudariam o layout) |
| Espelhar | Só para a face inferior da placa |

Em **Processo > Outros > Scripts de pós-processamento**, informe, com as aspas:

```
"D:\Claude\Klipper CNC\Post pros orca\orca_plotter_postprocessor.bat"
```

Valores de caneta e velocidade podem vir depois do caminho, por exemplo
`--pen-up 2 --draw-feed 900`.

## Desenhar na placa

1. No Mainsail, `CNC_MODE`.
2. `G28` sem a caneta montada. O Z desce até o CR Touch acionar, com o bico a
   cerca de 2,3 mm da mesa, e uma caneta saliente bateria.
3. Monte a caneta e leve a ponta ao canto inferior esquerdo da placa.
4. `CNC_ZERO_XY`.
5. Desça até a ponta encostar no cobre e use `CNC_ZERO_Z`.
6. Rode o arquivo gerado.
7. `PRINT_MODE` ao terminar. Depois faça `G28` antes de imprimir.

O desenho começa em X0 Y0, no canto onde você zerou. O modo CNC já cuida de
pausa, retomada e cancelamento, sempre com a caneta no alto.

Para o primeiro teste, zere o Z com a ponta cerca de 5 mm acima da placa.

## Problemas

- **O script não executa no Orca:** rode manualmente em uma cópia do arquivo:
  `python orca_plotter_postprocessor.py copia.gcode`. Com `ERRO`, o arquivo
  original fica como estava.
- **Falhas no traço:** aumente a pressão zerando o Z mais baixo, ou use
  `--pen-down -0.2` se a caneta tiver mola.
- **Linhas riscadas onde não devia:** confira se saia e borda estão desligadas e
  se o modelo tem uma camada só.
