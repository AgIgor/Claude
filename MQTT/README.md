# MQTT Debug

Ferramenta para ver e testar tráfego MQTT. Roda no PC e abre no navegador. Tem dois modos:

- **Hospedar broker**: o próprio programa é o broker. Mostra quem conecta, de qual IP, o que assina e tudo o que publica.
- **Conectar em um**: entra como cliente em um broker que já existe (mqtt, mqtts, ws ou wss; MQTT 3.1.1 ou 5.0).

## Usar

Abra o `Iniciar.bat` (precisa do Node.js 22.19 ou mais novo). Na primeira vez ele instala as bibliotecas. O painel fica em http://localhost:8090.

Se o Windows perguntar sobre o firewall ao hospedar, permita em redes privadas; sem isso os ESPs não alcançam o broker.

Opções: `Iniciar.bat --porta 8095` muda a porta do painel. `Iniciar.bat --rede` libera o painel para outros aparelhos; ele não tem senha, então só use em rede confiável.

## O que dá para fazer

- Mensagens ao vivo, com filtro por tópico (`casa/+/temp`), texto ou client ID, pausa e exportação CSV/JSON.
- Árvore de tópicos com o último valor. O detalhe mostra JSON, texto ou hex, e o intervalo entre as mensagens.
- Publicar texto ou hex, com QoS e retenção, repetir em intervalo fixo e salvar mensagens prontas.
- No modo broker: usuário e senha, WebSocket opcional, derrubar cliente e avisos de login recusado, keepalive esgotado e client ID repetido.

## Limites

- O histórico guarda os últimos 5.000 itens (ou 50 MB) e some ao fechar o programa. As mensagens retidas do broker também.
- Mensagens acima de 64 KB aparecem cortadas no painel, mas são entregues inteiras.
- O broker não oferece TLS.
- Como cliente, só aparece o que as assinaturas cobrem. Quem publicou não aparece: o MQTT não informa isso.
- Senhas não são salvas.

## Desenvolvimento

`npm test` roda os testes. `node teste/simular.js 1883` liga dois aparelhos simulados.
