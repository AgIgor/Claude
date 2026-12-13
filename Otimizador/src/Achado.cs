using System;
using System.Collections.Generic;

namespace Otimizador
{
    enum Nivel { Ok = 0, Info = 1, Atencao = 2, Critico = 3 }

    class Acao
    {
        public string Nome;            // texto do botão / da lista
        public string Descricao;       // o que vai ser feito, mostrado antes de confirmar
        public bool Automatica = true; // aparece em "Otimizar automaticamente"
        public bool Padrao;            // já vem marcada na otimização automática
        public bool MudaConfig;        // altera configuração do Windows (cria ponto de restauração antes)
        public Func<Action<string>, string> Executar; // recebe um log, devolve o resultado
    }

    class Achado
    {
        public string Categoria;
        public Nivel Nivel;
        public string Titulo;
        public string Resultado;
        public string Detalhe = "";
        public List<string> Passos = new List<string>();
        public Acao Acao;

        public static string NomeNivel(Nivel n)
        {
            switch (n)
            {
                case Nivel.Critico: return "Crítico";
                case Nivel.Atencao: return "Atenção";
                case Nivel.Info: return "Sugestão";
                default: return "OK";
            }
        }
    }
}
