# Painel LCD automotivo

Painel digital para carro, exibido em uma multimídia Android. Os sinais do
carro entram por um ESP32, que envia tudo para a tela pela serial USB.

## O que há neste pacote

```
painel/
  LEIAME.md                  este arquivo
  layouts/
    index.html               lista dos layouts
    01-classico.html         velocímetro e conta-giros em arco, luzes no topo
    02-carro-animado.html    carro com luzes, fumaça e porta
    03-esportivo-editavel.html   conta-giros central + modo de edição
    04-minimalista-noturno.html  velocidade gigante, fundo preto
    05-classico-moderno.html     (5 a 10: recriados da imagem de referência)
    06-visual-minimalista.html
    07-informacoes-rapidas.html
    08-estilo-esportivo.html
    09-carro-moderno.html
    10-telemetria.html
    painel-runtime.js        runtime local usado por todos os layouts
  firmware/
    painel_esp32/painel_esp32.ino   firmware do ESP32 (C3 e DevKit)
```

## Como abrir

Abra `layouts/index.html` em qualquer navegador (duplo clique funciona).
Cada layout foi desenhado em 1280×720 e se ajusta sozinho ao tamanho da
tela, mantendo a proporção.

Opções pela URL:

- `?simular=false` desliga a simulação de velocidade e rotação.
- `?ajustar=nao` mostra em tamanho fixo, sem escalar.
- Qualquer ajuste declarado no layout também pode ir na URL, por exemplo
  `01-classico.html?accent=%23F4F4F5`.

## Como os layouts funcionam

Cada arquivo tem duas partes:

1. O HTML dentro de `<x-dc>`, com marcações `{{valor}}`.
2. Um `<script type="text/x-dc" data-dc-script>` com a classe `Component`.
   O método `renderVals()` devolve os valores que preenchem o HTML.

O `painel-runtime.js` liga as duas partes. Sintaxe aceita:

| Marcação | Efeito |
|---|---|
| `{{a.b}}` | valor em texto ou atributo (só caminho, sem expressão) |
| `data-bind-d="{{x}}"` | preenche o atributo `d` (ou outro) de um SVG |
| `<sc-for list="{{lista}}" as="item">` | repete o conteúdo |
| `<sc-if value="{{cond}}">` | mostra o conteúdo só se verdadeiro |
| `onClick="{{funcao}}"` | evento (também `onPointerDown` etc.) |

Estado: `this.state`, `this.setState({...})`, `componentDidMount()`.
Ajustes do layout: atributo `data-props` do script (valores padrão em
`default`), lidos em `this.props`.

O runtime atualiza só o que mudou, sem recriar os elementos.

## Onde ligar os dados reais

Hoje cada layout simula velocidade e rotação dentro de `renderVals()`
(ou do método `live()` nos layouts 5 a 10), e as luzes são ligadas pelos
botões da tela. Para usar dados reais, troque essa simulação pela leitura
de um objeto global alimentado pelo app, por exemplo:

```js
// o app Android chama isto a cada mensagem recebida do ESP32
window.painelDados = { bits: 1028, velocidade: 62, rpm: 2450,
                       combustivel: 2540, temperatura: 1980, bateriaMv: 13800 };
window.painel.atualizar();
```

`window.painel.componente` é a instância do layout aberto.

## Protocolo serial (ESP32 -> tela)

115200 baud, uma linha de texto por mensagem, a cada 100 ms e também
quando uma luz muda:

```
$PNL,<bits>,<velocidade>,<rpm>,<combustivel>,<temperatura>,<bateria_mV>*<CS>
```

- `bits`: número decimal, um bit por luz (tabela abaixo).
- `velocidade` em km/h, `rpm` em rotações por minuto.
- `combustivel` e `temperatura`: leitura bruta 0 a 4095 (falta calibrar).
- `CS`: XOR dos caracteres entre `$` e `*`, 2 dígitos hexadecimais.
- Ao ligar, a placa envia `$HELLO,PNL,1`.

| Bit | Sinal | Bit | Sinal |
|---|---|---|---|
| 0 | seta esquerda | 6 | óleo |
| 1 | seta direita | 7 | bateria |
| 2 | farol baixo | 8 | injeção |
| 3 | farol alto | 9 | porta |
| 4 | lanterna | 10 | ignição |
| 5 | freio de mão | 11 | freio (pedal) |

Pisca-alerta não tem bit: as duas setas piscando juntas = alerta.

Pinos, calibração e avisos de hardware estão no topo do `.ino`.
O firmware ainda não foi compilado nem testado em placa.

## Decisões já tomadas

- Tela: multimídia Android chinesa (Android 13 personalizado), resolução
  provavelmente abaixo de 720p. IP na rede local: 192.168.15.83.
- Comunicação: USB serial (ESP32 DevKit ou ESP32-C3).
- Interface em HTML. O plano é um app Android pequeno que abre a página em
  tela cheia, lê a serial USB e repassa os valores para o HTML.
- Abrir sozinho ao ligar: app registrado para o dispositivo USB do ESP32 +
  receptor de boot; modo launcher como alternativa.
- Sistema original da multimídia mantido (sem trocar firmware).

## Pendências

- Fontes: os layouts carregam "Barlow Semi Condensed" e "Exo 2" do Google
  Fonts, que precisa de internet. No carro, baixe as fontes para uma pasta
  local e troque o `<link>` por `@font-face`. Sem elas o navegador usa uma
  fonte parecida do sistema e alguns textos podem ficar mais largos.
- Desempenho: os brilhos (`filter: drop-shadow`, `box-shadow`) são
  calculados ao vivo. Para multimídia fraca, trocar por imagens prontas e
  desenhar os arcos em `canvas`.
- Layouts 5 a 10 não têm luzes de sinalização (a imagem de referência não
  tinha) e mostram dados que o firmware atual não envia: MAP, lambda,
  consumo, pressão do óleo, temperatura externa e marcha.
- Editor do layout 3: as mudanças não são salvas ao fechar a página.
- App Android: ainda não existe.
