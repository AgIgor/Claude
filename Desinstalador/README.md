# Desinstalador

Desinstala programas do Windows e limpa o que eles deixam para trás.

## Como funciona

1. Lista os programas instalados (registro `Uninstall` de 64 bits, 32 bits e do usuário).
2. **Desinstalar**: roda o desinstalador do próprio programa (MSI sempre com `msiexec /x`). Espera ele terminar, inclusive desinstaladores que se copiam para a pasta temporária (NSIS, Inno Setup).
3. Procura restos:
   - pasta de instalação e pastas com o nome do programa ou do editor em Arquivos de Programas, ProgramData, AppData (Roaming/Local/LocalLow), Programs e Documentos;
   - atalhos no Menu Iniciar e na Área de Trabalho que apontam para a pasta do programa ou estão quebrados;
   - chaves em `HKCU\Software`, `HKLM\SOFTWARE` e `WOW6432Node`, além do próprio registro de desinstalação;
   - App Paths, inicialização (Run/RunOnce + StartupApproved), serviços, tarefas agendadas e regras do firewall.
4. Mostra a lista: **Seguro** (preto, já marcado) e **Verificar** (laranja, desmarcado). Você escolhe o que apagar.

**Só procurar restos / remover à força** pula o desinstalador. Serve para programas já desinstalados ou com o desinstalador quebrado.

## Segurança

- Nada é apagado sem você revisar a lista.
- Arquivos vão para a **Lixeira** (opção marcada por padrão). O que estiver em uso fica marcado para sumir ao reiniciar.
- Antes de alterar o registro, a chave é exportada para um `.reg` em `%LOCALAPPDATA%\Desinstalador\Backups\<data> <programa>\`, junto com um `log.txt`. Para desfazer, dê dois cliques no `.reg`.
- Nunca sugere pastas do sistema, raízes de disco, a pasta do usuário, Microsoft/WindowsApps/Packages nem pastas que contenham outro programa instalado.
- Nomes compartilhados com outro programa instalado (ex.: duas versões do mesmo software) caem para "Verificar".
- Junções e links dentro de pastas são removidos sem seguir o destino.

## Compilar

`compilar.bat` usa o `csc.exe` do .NET Framework 4, que já vem no Windows. O executável pede administrador (manifesto `requireAdministrator`).

Modo de teste, só leitura (lista o que seria sugerido para cada programa, sem apagar nada):

```
Desinstalador.exe --varrer "parte do nome" relatorio.txt
Desinstalador.exe --varrer * relatorio.txt
```

## Limitações

- Apps da Microsoft Store (UWP) não aparecem.
- Não remove arquivos espalhados fora das pastas conhecidas nem associações de arquivo em `Classes`.
