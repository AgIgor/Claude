# Monitor de desempenho

Overlay de desempenho para Windows, no estilo MSI Afterburner + HWiNFO: uma janela
transparente que fica por cima de tudo, feita de **módulos** que você escolhe, cada um
como **número**, **gráfico** ou **número + mini gráfico**.

## Como usar

- Abra `MonitorDesempenho.exe`. Ele fica no canto da tela e com um ícone perto do relógio.
- **Ctrl+Shift+F9**: abre as configurações (ou dê dois cliques no ícone).
- **Ctrl+Shift+F10**: mostra ou esconde o overlay.
- **Ctrl+Shift+F11**: destrava o overlay para arrastar (borda amarela) e trava de novo.
  Travado, o mouse passa por cima dele.

Nas configurações:
- **Módulos**: à esquerda ficam todos os sensores com o valor ao vivo (dá para buscar).
  Dê dois cliques num sensor para adicioná-lo. À direita fica a lista do overlay: mude a
  ordem, o rótulo, a cor, o modo (número/gráfico/mini), as casas decimais, o alerta
  (o valor fica vermelho acima de X) e a escala do gráfico.
- **Geral**: fonte, tamanho, cor e opacidade do fundo, largura, disposição vertical ou
  horizontal, canto da tela, intervalo de atualização e iniciar com o Windows.

Tudo é salvo em `config.xml` ao lado do programa. Erros vão para `erro.log`.

## De onde vêm os dados

| Fonte | O que dá | Precisa de |
|---|---|---|
| Windows | uso da CPU (total e por thread), clock efetivo, RAM, disco, rede, hora | nada |
| NVIDIA (nvml.dll) | uso, temperatura, clocks, VRAM, potência, ventoinha da GPU | driver NVIDIA |
| HWiNFO | **todos** os sensores do HWiNFO (temperatura da CPU, tensões, ventoinhas...) | HWiNFO aberto com *Shared Memory Support* ligado |
| RivaTuner (RTSS) | FPS e frametime do jogo | RTSS aberto (vem com o Afterburner) |

A temperatura da CPU só vem pelo HWiNFO: o Windows não informa sem um driver.
Na versão grátis do HWiNFO, a memória compartilhada desliga sozinha após 12 horas
(basta religar nas configurações dele).

## Jogos em tela cheia

O overlay aparece por cima de jogos em **janela** ou **tela cheia sem bordas**. Em tela
cheia **exclusiva**, nenhuma janela comum consegue ficar por cima: ligue
*Mostrar dentro do jogo (RTSS)* (no menu do ícone ou na aba Geral). Os módulos são
desenhados pelo RivaTuner dentro do jogo, como no Afterburner. Ali eles aparecem só como
números.

## Tablet como segunda tela

Com **Enviar para o tablet** marcado (menu do ícone ou aba Geral), as leituras vão pela rede
local para o app Painel PC (`../Galaxy Tab`). Enquanto o tablet está conectado, a leitura é
feita pelo menos duas vezes por segundo.

Para usar os botões do tablet (volume, microfone, música), escolha **Parear os botões do
tablet…** no menu do ícone e confira se o código é igual nos dois. Sem isso o tablet só mostra.
Os limites do alerta de temperatura ficam em Configurações > Geral > Tablet.

**Cidade do clima…**, no mesmo menu, liga a tela de clima do tablet (previsão do Open-Meteo).

## Compilar

Rode `compilar.bat`. Ele usa o compilador do .NET Framework 4 que já vem no Windows e
não precisa de Visual Studio nem do .NET SDK.
