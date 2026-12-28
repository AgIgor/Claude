# Protocolo Casa MQTT 1

Usa as mesmas primitivas do app Nós: ECDH na P-256, HMAC-SHA256 e AES-256-GCM. O pacote é `nonce (12) + cifrado + selo (16)`, e o tópico entra na autenticação. O conteúdo é JSON.

## Chaves

- **raiz**: 32 bytes sorteados pelo controlador ao criar a casa. Só controladores a têm.
- **chave do aparelho** = HMAC(raiz, `"aparelho " + id`). O aparelho recebe só a dele.
- Dela saem três: HMAC(chave, `estado` | `comando` | `ajuste`).

| Tópico | Chave | Conteúdo |
|---|---|---|
| `casa1/<casa>/<id>/e` | estado | `{s,c,n,on,d}` retido; o testamento é o mesmo com `on:0` e `n:4294967295` |
| `…/i` | estado | `{s,c,n,nome,tipo,campos,vinc}` retido |
| `…/r` | estado | resposta: `{de,n,ok,r}` ou `{de,n,ok:0,erro}` |
| `…/c` | comando | `{s,de,n,k:"cmd",d}` |
| `…/a` | ajuste | `{s,de,n,k}` com `nome`, `vinc`, `desv` ou `esquece`; só controladores |

`<casa>` = 32 primeiros caracteres hex de HMAC(raiz, `topico`). `<id>` = 16 caracteres hex sorteados.

## Contra repetição

- `s` é um contador gravado na memória que sobe a cada partida; `c` conta as conexões e `n` as mensagens. Um leitor ignora um `(s,c,n)` menor que o último visto.
- Um comando só vale para a sessão `s` atual. Cada remetente (`de`, sorteado) tem um `n` crescente; `n` repetido recebe a mesma resposta e não executa de novo.
- O aparelho lembra 12 remetentes. O 13º faz `s` subir e a lista recomeçar.
- O remetente reenvia a cada 3 s até a resposta ou o fim da validade (20 s). Se o aparelho reiniciar entre executar e responder, o comando pode ser executado de novo. Por isso, prefira comandos como "ligar" a "inverter".

## Pareamento

O aparelho mostra um código de 16 símbolos (80 bits), que vale para uma entrada só.

1. `kc` = HMAC(`casa-mqtt-1`, código). Tópico: `casa1/p/` + 32 hex de HMAC(kc, `topico`). Chave: HMAC(kc, `ola`).
2. O aparelho manda a cada 3 s `{r:"a", q, pk}`, com `q` = `a` (aparelho) ou `c` (quer ser controlador).
3. raiz do par = HMAC(SHA256(pkA ‖ pkC ‖ kc), ECDH). Chaves: HMAC(raiz do par, `de c` | `de a`).
4. O controlador responde `{r:"c", pk, x}`; `x` leva, cifrado, `{id,b,k}` (ou `{raiz}` para um controlador).
5. O aparelho confirma com `x` = cifrado de `{ok:1}` e apaga o código.

## Campos (`campos`)

`[{"c":"luz","n":"Luz","t":"liga","rw":1}]`: `c` chave no estado, `n` nome na tela, `rw` pode ser comandado, `u` unidade.
Tipos: `liga` (true/false), `num` (`min`, `max`, `passo`), `texto`, `opcao` (`op`: lista), `botao` (manda `true`).

## Vínculos

Um aparelho pode acompanhar até 4 outros. O controlador lhe entrega a chave de estado do alvo e, se permitido, a de comando. As chaves são simétricas: quem pode ler o estado de um aparelho também conseguiria forjá-lo. Vincule só aparelhos seus.

## O que não é protegido

- O servidor vê IP, horários, tamanhos e a frequência das mensagens, e pode descartá-las ou apagar as retidas. Não lê nem forja.
- Quem abrir a placa e ler a flash obtém as chaves daquele aparelho e as dos vínculos dele, não as da casa.
- Tirar um aparelho perdido da lista não cancela as chaves que ele tem. Se ele comandava outros, remova e pareie esses outros de novo.
