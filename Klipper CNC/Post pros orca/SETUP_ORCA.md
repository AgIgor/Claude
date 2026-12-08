# Desenhar PCB com caneta pelo OrcaSlicer

O jeito mais simples agora é o programa [PCB Caneta](../plotter/README.md), que
dispensa o Orca. Este guia continua valendo para quem preferir o Orca.

Confira o perfil de processo: só o que aponta para
`D:\Claude\Klipper CNC\Post pros orca\` usa este script. Um perfil apontando
para `D:\3D\Klipper_gcode\` usa a versão antiga, que gera `PEN_UP`/`PEN_DOWN`
(comandos que não existem mais) e desenha todas as camadas.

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
2. `G28` com a caneta montada. A mola absorve o toque: após o home a ponta
   encosta na mesa por volta de Z2. Se houver placa embaixo do ponto de home
   (X139 Y127), a mola comprime mais; confira se ainda sobra curso.
3. Leve a ponta da caneta ao canto inferior esquerdo da placa.
4. `CNC_ZERO_XY`.
5. Desça até a ponta apenas encostar no cobre, sem comprimir a mola, e use
   `CNC_ZERO_Z`. Na mesa vazia isso dá cerca de Z2; com a placa, some a
   espessura dela.
6. Rode o arquivo gerado.
7. `PRINT_MODE` ao terminar. Tire a caneta antes de imprimir: a ponta fica
   cerca de 2 mm abaixo do bico e riscaria a peça. Depois faça `G28`.

O desenho começa em X0 Y0, no canto onde você zerou. O modo CNC já cuida de
pausa, retomada e cancelamento, sempre com a caneta no alto.

Para o primeiro teste, zere o Z com a ponta cerca de 5 mm acima da placa.

## Problemas

- **O script não executa no Orca:** rode manualmente em uma cópia do arquivo:
  `python orca_plotter_postprocessor.py copia.gcode`. Com `ERRO`, o arquivo
  original fica como estava.
- **Falhas no traço:** aumente a compressão da mola, por exemplo
  `--pen-down -1`. O padrão é -0,5 mm, ou seja, meio milímetro de mola.
- **Linhas riscadas onde não devia:** confira se saia e borda estão desligadas e
  se o modelo tem uma camada só.
