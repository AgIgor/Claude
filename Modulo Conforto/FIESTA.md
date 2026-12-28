# Ligação no Ford Fiesta Street 2004

Fonte: manual de oficina Ford do **Fiesta europeu 08/1995 a 02/2002**, a mesma carroceria do Street
(https://workshop-manuals.com/ford/fiesta_1996_08.1995-02.2002/, seções 417-01 e 501-16, testes de
diagnóstico). Ele cita conector, pino e cor, mas não traz o desenho do circuito.

**O Street brasileiro pode ter cores e pinos diferentes.** Use as tabelas como ponto de partida e confirme
cada fio pelo teste da última coluna antes de cortar.

Cores: BK preto, BU azul, GN verde, OG laranja, RD vermelho, VT violeta, WH branco, YE amarelo.

## 1. Luzes e setas: conector C65a da chave multifunção

Corte o fio e separe os lados: a **chave** vai para a entrada do módulo; o **chicote**, para o relé.

| Pino | Fio | Lado da chave | Lado do chicote | Teste (ponta no fio, outra no GND) |
|---|---|---|---|---|
| 7 | OG/YE | entrada **lanterna** | saída de K1 | 12 V na posição lanterna e farol, mesmo sem ignição |
| 1 | VT/BU | entrada **farol baixo** | saída de K2 | 12 V no baixo, com ignição |
| 3 | VT/YE | entrada **farol alto** | saída de K3 | 12 V no alto e no lampejo |
| 5 | BU | entrada **seta esquerda** | saída de K5 | 12 V piscando na seta esquerda e no alerta |
| 11 | BU/RD | entrada **seta direita** | saída de K6 | 12 V piscando na seta direita e no alerta |
| 6 | OG/BK | não cortar: derivar | alimenta o contato de K1, K2 e K3 | 12 V sempre |
| 10 | OG/YE | não cortar: derivar | alimenta o contato de K5 e K6 | 12 V sempre |
| 8 | BK | não cortar | | GND |

Os pinos 7 e 10 podem ter a mesma cor: identifique pelo número e pelo teste.

**Antes de ligar K2 e K3, descubra se o seu carro tem relé de farol.** Ligue o farol e procure o clique na
caixa de fusíveis do cofre, ou meça a corrente no fio do pino 1: abaixo de 1 A, há relé.
- **Com relé original:** ligue como na tabela.
- **Sem relé:** o fio alimenta as lâmpadas direto (cerca de 9 A). Alimente os contatos de K2 e K3 com fios novos
  de 2,5 mm² vindos da bateria, com fusível de 15 A cada, e não pelo pino 6.

**Relé de pisca:** fica encaixado na chave multifunção. Retire e faça uma ponte entre **49 e 49a**; o 31 é GND,
não encoste nele. Com a ponte a alavanca manda 12 V contínuo e quem pisca é o módulo. O pisca-alerta não
precisa de fio próprio: ele liga as duas setas juntas, e o módulo reconhece.

## 2. Limpador: conector C65b da alavanca

O relé temporizador original **fica no lugar**. O módulo entra entre ele e a alavanca:

| Pino | Fio | Ligação | Teste |
|---|---|---|---|
| 7 | VT/OG | não cortar: derivar para K7 pino 87 e entrada **ignição** | 12 V só com ignição |
| 10 | VT/BK | cortar: lado da alavanca na entrada **limpador intermitente**; isole o outro lado | 12 V só no intermitente |
| 9 | BK/RD | cortar: lado da alavanca em K7 pino 30, lado do chicote em K7 pino 87a | limpador desligado e parado: GND |
| 3 | VT/BK | não mexer (velocidade baixa) | 12 V na baixa |
| 5 | VT/OG | não mexer (velocidade alta) | 12 V na alta |

- Há duas cores repetidas (3 e 10; 5 e 7): vá pelo número do pino.
- Pode existir uma ponte BK/RD do pino 9 ao 2. Corte **antes** dela, no fio que vem do relé.
- Com K7 solto, tudo volta ao circuito original: o braço vai ao repouso, e baixa e alta seguem pela alavanca.

### Limpador traseiro (mesmo conector C65b)

| Pino | Fio | Ligação | Teste |
|---|---|---|---|
| 8 | WH/RD | cortar: lado da alavanca na entrada **limpador traseiro**; lado do chicote em K8 pino 87 | 12 V com o traseiro ligado |
| 7 | VT/OG | derivar para K8 pino 30 | 12 V só com ignição |

O motor traseiro tem alimentação própria para voltar ao repouso, então K8 só liga e solta. De fábrica o módulo
mantém o funcionamento contínuo; na página dá para escolher um intervalo entre varridas.

### Esguicho: PC817 em paralelo com a bomba

A bomba inverte a polaridade: um sentido lava a frente, o outro o vidro traseiro. Ligue o LED **entre os dois
fios da bomba**, sem cortar nada. Assim ele só acende no esguicho dianteiro:

```
fio positivo no esguicho DIANTEIRO ──[1k5]──►|── outro fio da bomba
                         1N4148 em antiparalelo com o LED (obrigatório aqui)
```

- Fios da bomba: WH/BK e YE/BK. Descubra o positivo com o multímetro **entre os dois fios**, acionando o
  esguicho dianteiro: se marcar +12 V, a ponta vermelha está no positivo; se marcar -12 V, está no outro.
- No esguicho traseiro a tensão inverte, a corrente passa pelo 1N4148 e a entrada continua desligada.
- Parado, os dois fios ficam com a mesma tensão, e a entrada também fica desligada.

O relé original já costuma dar 2 varridas depois do esguicho dianteiro. Se isso bastar, não ligue esta entrada.

## 3. Milha (instalação nova)

```
bateria + ──[fusível 15 A, perto da bateria]── 30 K4 87 ──┬── milha esquerda ── GND
                                                          └── milha direita  ── GND

pino 7 do C65b (ignição) ──[fusível 1 A]── interruptor novo ── entrada "milha" (GPIO 15)
```

- K4 automotivo de 30/40 A; fio de 2,5 mm² até a derivação e 1,5 mm² para cada lâmpada (2 × 55 W).
- Farol de **neblina** (facho baixo e largo): deixe o ajuste padrão, acende com a lanterna.
- Farol de **longo alcance**: marque na página "Milha acende só com o farol alto", para não ofuscar.

## 4. Entradas com PC817

```
fio de 12 V ──[1k5 1/4W]──►|── GND        LED do PC817: pinos 1 (+) e 2 (-)
                  1N4148 em antiparalelo com o LED

GPIO ── pino 4 (coletor)     pino 3 (emissor) ── GND do ESP32
```

São 10 entradas: ignição, intermitente, limpador traseiro, esguicho dianteiro, seta esquerda, seta direita, lanterna, baixo, alto e milha.
Todas usam o pull-up interno: o lado do ESP32 é igual
em todas, e só o lado do LED muda conforme o sinal da chave.

## 5. Relés

Use relés automotivos de 12 V 30/40 A nos oito canais (K1 a K8). K7 precisa ter **5 pinos** (30, 87, 87a, 85, 86).

## Se o módulo falhar

Passe os fios cortados por um conector e monte um **plugue reserva** que una de novo os dois lados. Trocando
o plugue e recolocando o relé de pisca no lugar da ponte, o carro volta ao original. Ande com os dois no carro.
