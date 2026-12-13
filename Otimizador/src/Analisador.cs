using System;
using System.Collections.Generic;
using System.Linq;

namespace Otimizador
{
    // Cada verificação só lê o estado do PC; mudanças ficam nas Acao, que o usuário dispara.
    partial class Analisador
    {
        public const string Armazenamento = "Armazenamento";
        public const string Processamento = "Processamento";
        public const string Memoria = "Memória";
        public const string Inicializacao = "Inicialização";
        public const string Saude = "Saúde do sistema";
        public static readonly string[] Categorias = { Armazenamento, Processamento, Memoria, Inicializacao, Saude };

        readonly List<Achado> achados = new List<Achado>();
        string categoriaAtual;

        public List<Achado> Executar(Action<string> progresso)
        {
            achados.Clear();
            var etapas = new List<Tuple<string, string, Action>>
            {
                Etapa(Armazenamento, "espaço livre", EspacoLivre),
                Etapa(Armazenamento, "saúde dos discos", Discos),
                Etapa(Armazenamento, "TRIM", Trim),
                Etapa(Armazenamento, "arquivos temporários", Limpezas),
                Etapa(Armazenamento, "lixeira", Lixeira),
                Etapa(Armazenamento, "hibernação", Hibernacao),
                Etapa(Processamento, "processador", Processador),
                Etapa(Processamento, "plano de energia", PlanoEnergia),
                Etapa(Processamento, "uso da CPU", UsoCpu),
                Etapa(Processamento, "tempo ligado", TempoLigado),
                Etapa(Memoria, "uso da memória", UsoMemoria),
                Etapa(Memoria, "módulos de memória", ModulosMemoria),
                Etapa(Memoria, "arquivo de paginação", Paginacao),
                Etapa(Inicializacao, "programas na inicialização", ProgramasInicio),
                Etapa(Inicializacao, "tempo de inicialização", TempoBoot),
                Etapa(Saude, "erros de disco", ErrosDisco),
                Etapa(Saude, "erros de hardware (WHEA)", ErrosWhea),
                Etapa(Saude, "travamentos", Travamentos),
                Etapa(Saude, "antivírus", Antivirus),
                Etapa(Saude, "driver de vídeo", DriverVideo),
                Etapa(Saude, "reinício pendente", ReinicioPendente),
            };
            foreach (var e in etapas)
            {
                categoriaAtual = e.Item1;
                if (progresso != null) progresso("Verificando " + e.Item2 + "...");
                try { e.Item3(); }
                catch (Exception ex)
                {
                    var a = Novo(Nivel.Info, "Não foi possível verificar " + e.Item2, ex.Message);
                    a.Detalhe = ex.GetType().Name + ": " + ex.Message;
                }
            }
            return achados
                .OrderBy(a => Array.IndexOf(Categorias, a.Categoria))
                .ThenByDescending(a => a.Nivel)
                .ToList();
        }

        static Tuple<string, string, Action> Etapa(string cat, string nome, Action f)
        {
            return Tuple.Create(cat, nome, f);
        }

        Achado Novo(Nivel n, string titulo, string resultado)
        {
            var a = new Achado { Categoria = categoriaAtual, Nivel = n, Titulo = titulo, Resultado = resultado };
            achados.Add(a);
            return a;
        }

        static Nivel Pior(Nivel a, Nivel b) { return a > b ? a : b; }
    }
}
