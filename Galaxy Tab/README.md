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

## Usar

- **Ver demonstração**: valores inventados, para testar sem o PC. Um toque sai.
- **Toque longo**: mostra ou esconde os quadros por segundo do painel.
- Com um jogo aberto e o RivaTuner (RTSS) rodando, o relógio dá lugar ao FPS.
- Temperatura e potência da CPU dependem do HWiNFO com *Shared Memory Support* ligado.
- Dois minutos sem o PC, o brilho cai. Volta com um toque ou quando o PC conectar.

## Como conversa

O tablet escuta em TCP 47850 e responde à busca em UDP 47851. O PC conecta e manda uma linha
JSON a cada 500 ms, sem criptografia; são só números de desempenho. O tablet não manda comandos.

Pelo cabo USB (ainda não testado no tablet): `adb forward tcp:47850 tcp:47850` e endereço
`127.0.0.1` no Monitor.

## Compilar

`python app/build.py` gera `app/build/PainelPC.apk`. A chave fica em `~/.android/painelpc.jks`;
sem ela, para atualizar é preciso desinstalar o app antes. Ao mudar, aumente `VERSAO`.
