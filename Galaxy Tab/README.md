# Painel PC

Segunda tela para o Galaxy Tab 3 7.0 (SM-T210, Android 4.4.2): CPU, GPU, RAM, VRAM, FPS,
rede e threads do PC. O tablet só desenha; os dados vêm do **Monitor de desempenho**.

## Instalar pelo Wi-Fi

1. No tablet: Configurações > Segurança > ligue **Fontes desconhecidas**.
2. No PC: abra `Instalar.bat`. No navegador do tablet, abra o endereço mostrado e baixe o app.
3. Abra o app **Painel PC** uma vez. Depois disso ele abre sozinho quando o tablet liga.
4. No PC: abra o `MonitorDesempenho.exe` com **Enviar para o tablet** marcado no menu do ícone.

O PC acha o tablet sozinho. Se não achar, digite o IP que aparece no tablet em
Configurações > Geral > Endereço do tablet.

## Telas

Arraste para o lado para trocar.

1. **Painel**: CPU, GPU, RAM, VRAM, gráficos e FPS. O FPS precisa do RivaTuner (RTSS) aberto.
2. **Detalhes**: discos, temperaturas e ventoinhas (as duas últimas vêm do HWiNFO, com
   *Shared Memory Support* ligado).
3. **Controles**: música, microfone, mudo e volume do PC. Precisa parear uma vez.
4. **Relógio**.
5. **Ajustes**:
   - *Manter a tela ligada*: nunca apaga sozinha. Desligado, apaga cerca de um minuto depois que
     o PC some (mais o tempo de tela do Android) e acende quando ele volta.
   - *Escurecer à noite*: brilho mínimo das 23h às 7h; um toque clareia por 30 segundos.
   - *Alerta de temperatura*: a borda pisca. Os limites ficam no Monitor (85° CPU, 80° GPU).

Sem o PC, **Ver demonstração** mostra valores inventados. Toque longo mostra os quadros por segundo.

## Parear os botões

No PC, botão direito no ícone do Monitor > **Parear os botões do tablet…**. Os dois mostram um
código; se for igual, responda Sim. **Remover pareamento** bloqueia de novo.

## Como conversa

O tablet escuta em TCP 47850 e responde à busca em UDP 47851. O PC conecta e manda uma linha
JSON a cada 500 ms, sem criptografia; são só números de desempenho. Os comandos do tablet vão
assinados (HMAC-SHA256) com a chave do pareamento (ECDH P-256), um desafio por conexão e um
contador, e só valem os que estão em `Audio.Executar` no Monitor.

Pelo cabo USB (ainda não testado no tablet): `adb forward tcp:47850 tcp:47850` e endereço
`127.0.0.1` no Monitor.

## Compilar

`python app/build.py` gera `app/build/PainelPC.apk`. A chave fica em `~/.android/painelpc.jks`;
sem ela, para atualizar é preciso desinstalar o app antes. Ao mudar, aumente `VERSAO`.
