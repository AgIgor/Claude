// Teste da lógica no PC: compila teste.cpp + ../lib/logica/src/logica.cpp
#include <stdio.h>
#include "../lib/logica/src/logica.h"

static int falhas = 0, total = 0;
#define OK(x) do { ++total; if (!(x)) { ++falhas; printf("FALHOU linha %d: %s\n", __LINE__, #x); } } while (0)

struct Banco {
    Logica l; Entradas e; Config c;
    uint32_t t;
    int nEsq = 0, nDir = 0, nLimp = 0; uint32_t msLimp = 0;
    explicit Banco(uint32_t inicio = 0) : t(inicio) { roda(20); }
    void roda(uint32_t ms) {
        for (uint32_t i = 0; i < ms; i += 10) {
            Saidas a = l.saidas();
            Saidas s = l.passo(t, e, c);
            nEsq += s.setaEsq && !a.setaEsq; nDir += s.setaDir && !a.setaDir;
            nLimp += s.limpador && !a.limpador; msLimp += s.limpador ? 10 : 0;
            t += 10;
        }
    }
    void zera() { nEsq = nDir = nLimp = 0; msLimp = 0; }
    const Saidas& s() { return l.saidas(); }
};

static void tudo(uint32_t ini) {
    { Banco b(ini); b.roda(1000); OK(b.l.ocioso()); OK(!b.s().lanterna && !b.s().limpador); }
    // setas
    { Banco b(ini); b.e.ignicao = true; b.roda(100);
      b.e.setaEsq = true; b.roda(200); b.e.setaEsq = false; b.roda(5000);
      OK(b.nEsq == 3); OK(b.nDir == 0); OK(!b.s().setaEsq);
      b.zera(); b.e.setaDir = true; b.roda(7000); OK(b.nDir == 10); b.e.setaDir = false; b.roda(20);
      b.zera(); b.roda(3000); OK(b.nDir == 0);
      // toque para um lado e depois para o outro
      b.zera(); b.e.setaEsq = true; b.roda(200); b.e.setaEsq = false; b.roda(300);
      b.e.setaDir = true; b.roda(200); b.e.setaDir = false; b.roda(5000);
      OK(b.nEsq == 1); OK(b.nDir == 3);
      // segundo toque no mesmo lado recomeça a contagem
      b.zera(); b.e.setaEsq = true; b.roda(200); b.e.setaEsq = false; b.roda(700);
      b.e.setaEsq = true; b.roda(200); b.e.setaEsq = false; b.roda(5000); OK(b.nEsq >= 4 && b.nEsq <= 5); }
    { Banco b(ini); b.e.setaEsq = true; b.roda(3000); OK(b.nEsq == 0);   // sem ignição
      b.e.setaDir = true; b.roda(1400); OK(b.nEsq == 2 && b.nDir == 2); OK(!b.l.ocioso());
      // sai do alerta com os contatos abrindo em instantes diferentes: não é toque
      b.e.ignicao = true; b.roda(1000); b.e.setaDir = false; b.roda(30); b.e.setaEsq = false; b.roda(20);
      b.zera(); b.roda(3000); OK(b.nEsq == 0 && b.nDir == 0); OK(!b.s().setaEsq);
      // entra no alerta com contatos defasados: pisca junto
      b.e.setaEsq = true; b.roda(20); b.e.setaDir = true; b.roda(20); b.zera(); b.roda(7000);
      OK(b.nEsq == 10 && b.nDir == 10); OK(b.s().setaEsq == b.s().setaDir); }
    // faróis, com o contato do baixo abrindo na posição alto
    { Banco b(ini); b.e.ignicao = b.e.lanterna = true; b.roda(50); OK(b.s().lanterna && !b.s().baixo);
      b.e.baixo = true; b.roda(50); OK(b.s().baixo && !b.s().alto);
      b.e.baixo = false; b.roda(50); OK(b.s().baixo);                  // passagem entre contatos
      b.e.alto = true; b.roda(1000); OK(b.s().alto && !b.s().baixo && b.s().lanterna);
      b.c.baixoComAlto = 1; b.roda(50); OK(b.s().alto && b.s().baixo); b.c.baixoComAlto = 0;
      b.c.milhaSoAlto = 1; b.e.milha = true; b.roda(50); OK(b.s().milha);
      b.e.alto = false; b.roda(50); OK(b.s().baixo); b.e.baixo = true; b.roda(50); OK(b.s().baixo && !b.s().milha);
      b.e.alto = true; b.roda(300); OK(b.s().alto && b.s().baixo && !b.s().milha); // lampejo com baixo
      b.e.alto = false; b.c.milhaSoAlto = 0; b.roda(50); OK(b.s().milha);
      b.e.baixo = false; b.roda(400); OK(!b.s().baixo && b.s().lanterna);
      b.e.alto = true; b.roda(500); OK(b.s().alto && !b.s().baixo); b.e.alto = false; b.roda(50); OK(!b.s().alto);
      b.e.ignicao = false; b.roda(50); OK(!b.s().milha); }
    // desligar a ignição com o alto ligado: baixo por 30 s e tudo apagado
    { Banco b(ini); b.e.ignicao = b.e.lanterna = b.e.baixo = true; b.roda(100);
      b.e.baixo = false; b.e.alto = true; b.roda(1000); b.e.ignicao = false; b.roda(50);
      OK(b.s().baixo && !b.s().alto); b.roda(31000);
      OK(!b.s().baixo && !b.s().alto && !b.s().lanterna); OK(b.l.ocioso()); }
    // lampejo sem ignição tem limite
    { Banco b(ini); b.roda(100); b.e.alto = true; b.roda(1000); OK(b.s().alto); b.roda(5000); OK(!b.s().alto); OK(b.l.ocioso()); }
    // follow me home com a chave ligada: apaga tudo no fim
    { Banco b(ini); b.e.ignicao = b.e.lanterna = b.e.baixo = true; b.roda(100);
      b.e.ignicao = false; b.roda(29000); OK(b.s().baixo && b.s().lanterna);
      b.roda(1500); OK(!b.s().baixo && !b.s().lanterna); OK(b.l.ocioso());
      b.roda(60000); OK(!b.s().lanterna);
      b.e.ignicao = true; b.roda(50); OK(b.s().baixo);
      b.e.ignicao = false; b.roda(5000); b.e.baixo = b.e.lanterna = false; b.roda(400); OK(!b.s().baixo && !b.s().lanterna); }
    // follow me home por lampejo, e fora da janela
    { Banco b(ini); b.e.ignicao = true; b.roda(100); b.e.ignicao = false; b.roda(3000);
      b.e.alto = true; b.roda(300); OK(b.s().alto); b.e.alto = false; b.roda(300); OK(b.s().baixo && !b.s().alto);
      b.roda(31000); OK(!b.s().baixo);
      b.e.alto = true; b.roda(300); b.e.alto = false; b.roda(50); OK(!b.s().baixo); }
    // Street: baixo/alto alimentados pela ignição, lanterna pela bateria
    for (int ordem = 0; ordem < 3; ++ordem) for (int alto = 0; alto < 2; ++alto) {
      Banco b(ini); b.e.ignicao = b.e.lanterna = b.e.baixo = true; b.roda(1000);
      if (alto) { b.e.baixo = false; b.e.alto = true; b.roda(1000); OK(b.s().alto && !b.s().baixo); }
      if (ordem == 1) { b.e.baixo = b.e.alto = false; b.roda(30); }  // sinal cai antes da ignição
      b.e.ignicao = false;
      if (ordem == 2) b.roda(30);                                    // ou depois
      b.e.baixo = b.e.alto = false;
      b.roda(28000); OK(b.s().baixo && b.s().lanterna && !b.s().alto);
      b.roda(3000); OK(!b.s().baixo && !b.s().lanterna); OK(b.l.ocioso());
      b.roda(60000); OK(!b.s().lanterna);
      b.e.ignicao = b.e.baixo = true; b.roda(100); OK(b.s().baixo);
      b.e.ignicao = b.e.baixo = false; b.roda(5000); OK(b.s().baixo);
      b.e.lanterna = false; b.roda(50); OK(!b.s().baixo && !b.s().lanterna); }
    // lanterna esquecida
    { Banco b(ini); b.e.lanterna = true; b.roda(9 * 60000); OK(b.s().lanterna);
      b.roda(61000); OK(!b.s().lanterna); OK(b.l.ocioso());
      b.e.lanterna = false; b.roda(50); b.e.lanterna = true; b.roda(50); OK(b.s().lanterna);
      b.c.esquecida = 0; b.roda(20 * 60000); OK(b.s().lanterna); }
    // limpador
    { Banco b(ini); b.e.limpBaixa = true; b.roda(500); OK(!b.s().limpador);
      b.e.ignicao = true; b.roda(50); OK(b.s().limpador && !b.s().limpRapido);
      b.e.limpAlta = true; b.roda(50); OK(b.s().limpador && b.s().limpRapido);
      b.e.limpAlta = b.e.limpBaixa = false; b.roda(50); OK(!b.s().limpador && !b.s().limpRapido);
      b.zera(); b.e.limpInt = true; b.roda(5500 * 3); OK(b.nLimp == 3); OK(b.msLimp == 1500);
      b.e.limpInt = false; b.roda(50);
      b.e.limpBaixa = true; b.roda(2000); b.e.limpBaixa = false; b.e.limpInt = true;
      b.zera(); b.roda(3000); OK(b.nLimp == 0); b.roda(2500); OK(b.nLimp == 1); }
    { Banco b(ini); b.e.ignicao = true; b.roda(100);
      b.e.esguicho = true; b.roda(100); b.e.esguicho = false; b.roda(3000); OK(b.nLimp == 0);
      b.e.esguicho = true; b.roda(1000); OK(b.s().limpador); b.e.esguicho = false;
      b.zera(); b.roda(10000); OK(b.msLimp == 3500); OK(!b.s().limpador);
      b.c.esgVarridas = 0; b.e.esguicho = true; b.roda(1000); OK(!b.s().limpador); }
    // limpador traseiro
    { Banco b(ini); b.e.limpTras = true; b.roda(500); OK(!b.s().limpTras);
      b.e.ignicao = true; b.roda(9000); OK(b.s().limpTras && !b.s().limpador);  // contínuo
      b.e.limpTras = false; b.roda(20); OK(!b.s().limpTras);
      b.c.trasIntervalo = 5000; b.e.limpTras = true; b.roda(300); OK(b.s().limpTras);
      b.roda(500); OK(!b.s().limpTras); b.roda(4000); OK(!b.s().limpTras); b.roda(400); OK(b.s().limpTras);
      b.e.limpTras = false; b.roda(20); b.c.trasIntervalo = 100; b.e.limpTras = true;
      b.roda(700); OK(!b.s().limpTras); b.roda(1200); OK(!b.s().limpTras); b.roda(300); OK(b.s().limpTras);
      b.e.ignicao = false; b.roda(20); OK(!b.s().limpTras); }
}

int main() {
    tudo(0);
    tudo(0xFFFFFFFFu - 25000);  // virada do millis() (49,7 dias)
    Config c; OK(ajustar(c, "limpPausa", 1) && c.limpPausa == 500); OK(!ajustar(c, "xx", 1));
    printf("%d verificacoes, %d falhas\n", total, falhas);
    return falhas != 0;
}
