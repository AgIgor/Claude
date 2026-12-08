# PCB Caneta

Programa para desenhar a camada de cobre de uma PCB com a caneta da Ender 3 V3 SE,
sem Orca nem outros programas. Ele lê um PNG ou SVG, preenche o cobre com traços
da largura da ponta, otimiza o percurso e envia o trabalho direto para o Klipper.
A mesma tela alterna entre impressora e caneta.

Só precisa do Python, que já está instalado; nenhum pacote extra.

## Abrir

Dê dois cliques em `PCB Caneta.bat`. O navegador abre em `http://127.0.0.1:8765`.
Feche a janela preta para encerrar. Para outra impressora:
`python pcb_plotter.py --impressora http://ENDERECO`.

## Preparar o arquivo

- **SVG:** no KiCad, use *Plotar* com só a camada de cobre (`F.Cu` ou `B.Cu`),
  formato SVG, em preto e branco, com a página ajustada à placa. O tamanho em
  milímetros vem do próprio arquivo.
- **PNG:** cobre em preto sobre fundo branco ou transparente. Se o arquivo não
  informar a resolução, digite a largura real da placa.
- **Face de baixo:** marque *Espelhar*.

O canto inferior esquerdo da imagem é o zero do desenho.

## Desenhar

1. Abra o arquivo e confira a prévia: azul é a tinta e vermelho tracejado é o
   deslocamento com a caneta no alto.
2. **Modo caneta** e depois **Home (G28)**. A caneta com mola pode ficar montada.
3. Com as setas, leve a ponta ao canto inferior esquerdo da placa e use
   **Zerar XY aqui**.
4. Desça o Z de 0,1 em 0,1 mm até a ponta encostar no cobre, sem comprimir a
   mola, e use **Zerar Z aqui**.
5. **Enviar e desenhar**. O botão só libera quando a lista de verificação está
   completa.
6. Ao terminar, **Voltar a impressora**. Tire a caneta antes de imprimir.

Para o primeiro teste, marque **Ensaio no ar**: a caneta trabalha 5 mm acima da placa.

## Como o desenho é feito

- O cobre é preenchido com contornos concêntricos que mantêm a ponta dentro dele,
  então a tinta não invade o espaço entre trilhas.
- Trilhas mais finas que a ponta são desenhadas pelo meio, e a tela avisa que ali
  a tinta passa um pouco da borda. Use uma ponta mais fina ou trilhas mais largas.
- Os traços são ordenados pelo mais próximo, e ligações curtas que ficam dentro
  do cobre são feitas sem levantar a caneta.
- A pressão na mola e a altura de levantar ficam em *Caneta*, e a tela lembra
  os valores.

## Testes

```
node --test tests
```
