# Otimizador

Analisa o PC e mostra o que atrapalha o desempenho, com passo a passo para cada item. O que é seguro pode ser corrigido com um clique ou pela "Otimização automática".

## O que verifica

| Categoria | Verificações |
|---|---|
| Armazenamento | espaço livre, saúde/desgaste/temperatura dos discos, Windows em HD, TRIM, temporários, cache do Windows Update, relatórios de erro, cache dos navegadores, despejos de tela azul, Lixeira, hiberfil.sys |
| Processamento | processador, plano de energia, limite de "estado máximo do processador", uso da CPU (amostra de 2 s), tempo desde o último reinício |
| Memória | uso da RAM e quem usa, pentes/canais/velocidade (XMP, pente mais lento, limite do processador), arquivo de paginação |
| Inicialização | programas que abrem com o Windows, tempo de boot medido pelo Windows |
| Saúde do sistema | erros de disco por disco (30 dias), erros WHEA, telas azuis e desligamentos inesperados, antivírus duplicado, driver de vídeo, reinício pendente |

## O que ele muda (só quando você manda)

- **Marcadas por padrão na otimização automática:** limpar temporários, o cache do Windows Update e os relatórios de erro; ativar o TRIM; plano Alto desempenho (só em desktop, e só se estiver em Economia ou Equilibrado); estado máximo do processador em 100%; arquivo de paginação automático.
- **Desmarcadas (você decide):** cache dos navegadores, despejos de tela azul, esvaziar a Lixeira, desligar hibernação.
- **Só abrem a ferramenta certa:** chkdsk, DISM/SFC, aplicativos de inicialização, Gerenciador de Tarefas, Visualizador de Eventos.

Antes de mudar configurações ele cria um ponto de restauração.

## Compilar

`compilar.bat` usa o csc do .NET Framework 4, que já vem no Windows. Pede administrador ao abrir.

Teste só de leitura: `Otimizador.exe --relatorio saida.txt`.
