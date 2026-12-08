using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace FanControl;

/// <summary>
/// Inicia com o Windows via Agendador de Tarefas, com privilegio maximo:
/// assim o app sobe como administrador sem pedir UAC a cada logon
/// (necessario para ler a temperatura da CPU).
/// </summary>
public static class AutoStart
{
    private const string TaskName = "FanControlUSB";

    public static bool IsEnabled() => Run("/Query", "/TN", TaskName) == 0;

    public static bool Set(bool enable, out string error)
    {
        int code;
        if (enable)
        {
            // XML em vez de /SC ONLOGON: o padrao do schtasks mata a tarefa apos 72 h
            // e nao inicia no modo bateria.
            var xmlPath = Path.Combine(Path.GetTempPath(), "FanControlUSB_task.xml");
            File.WriteAllText(xmlPath, TaskXml(), Encoding.Unicode);
            code = Run("/Create", "/F", "/TN", TaskName, "/XML", xmlPath);
            try { File.Delete(xmlPath); } catch { }
        }
        else
        {
            code = Run("/Delete", "/F", "/TN", TaskName);
        }
        error = code == 0 ? "" : enable
            ? "Não foi possível criar a tarefa. Rode o app como administrador e tente de novo."
            : "Não foi possível remover a tarefa.";
        return code == 0;
    }

    private static string TaskXml()
    {
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
        string exe = SecurityElement.Escape(Environment.ProcessPath!);
        string dir = SecurityElement.Escape(AppContext.BaseDirectory.TrimEnd('\\'));
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Controle de Fans USB</Description></RegistrationInfo>
              <Triggers>
                <LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT10S</Delay></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec><Command>{exe}</Command><Arguments>--minimized</Arguments><WorkingDirectory>{dir}</WorkingDirectory></Exec>
              </Actions>
            </Task>
            """;
    }

    private static int Run(params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit(10000);
        return p.ExitCode;
    }
}
