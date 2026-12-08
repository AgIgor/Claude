using System.Diagnostics;
using System.Security.Principal;
using FanControl.Logic;
using FanControl.UI;

namespace FanControl;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Uma instancia so (espera um pouco caso a anterior esteja fechando para reabrir como admin)
        using var mutex = new Mutex(false, @"Local\FanControlUSB");
        bool owned;
        try { owned = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned)
        {
            MessageBox.Show("O Controle de Fans já está aberto (veja o ícone na bandeja).", "Controle de Fans",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        var cfg = AppConfig.Load();
        bool minimized = cfg.StartMinimized || args.Contains("--minimized");
        Application.Run(new MainForm(cfg, minimized));
        mutex.ReleaseMutex();
    }

    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;  // usuario cancelou o UAC
        }
    }
}
