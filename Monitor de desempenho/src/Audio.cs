using System;
using System.Runtime.InteropServices;

namespace MonitorDesempenho
{
    // Volume, microfone e teclas de mídia, para os botões do tablet.
    static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerador { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerador
        {
            [PreserveSig] int EnumAudioEndpoints(int fluxo, int estados, out IntPtr lista);
            [PreserveSig] int GetDefaultAudioEndpoint(int fluxo, int papel, out IDispositivo d);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDispositivo
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        // a ordem dos métodos é a da interface do Windows: não mudar
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
            [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(uint c, float db, IntPtr ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint c, float v, IntPtr ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint c, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint c, out float v);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }

        const int SAIDA = 0, MIC = 1;

        // abre o dispositivo padrão a cada uso: assim acompanha a troca de fone/caixa
        static void Com(int fluxo, Action<IVolume> f)
        {
            object en = null, vol = null; IDispositivo d = null;
            try
            {
                en = new Enumerador();
                if (((IEnumerador)en).GetDefaultAudioEndpoint(fluxo, fluxo == MIC ? 2 : 0, out d) != 0 || d == null) return;
                var iid = typeof(IVolume).GUID;
                if (d.Activate(ref iid, 23, IntPtr.Zero, out vol) == 0) f((IVolume)vol);
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (d != null) Marshal.ReleaseComObject(d);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        // volume -1 = sem dispositivo; mic: 0 aberto, 1 mudo, -1 sem microfone
        public static void Estado(out int volume, out bool mudo, out int mic)
        {
            int v = -1, mc = -1; bool m = false;
            Com(SAIDA, x => { float f; if (x.GetMasterVolumeLevelScalar(out f) == 0) v = (int)Math.Round(f * 100); x.GetMute(out m); });
            Com(MIC, x => { bool b; if (x.GetMute(out b) == 0) mc = b ? 1 : 0; });
            volume = v; mudo = m; mic = mc;
        }

        public static void Volume(int pct) { Com(SAIDA, x => x.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, pct)) / 100f, IntPtr.Zero)); }
        static void Inverte(int fluxo) { Com(fluxo, x => { bool m; if (x.GetMute(out m) == 0) x.SetMute(!m, IntPtr.Zero); }); }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        static void Tecla(byte vk) { keybd_event(vk, 0, 1, UIntPtr.Zero); keybd_event(vk, 0, 3, UIntPtr.Zero); }

        // Lista fechada: o que não está aqui é ignorado.
        public static bool Executar(string acao)
        {
            int v;
            if (acao.StartsWith("vol:") && int.TryParse(acao.Substring(4), out v)) { Volume(v); return true; }
            switch (acao)
            {
                case "mudo": Inverte(SAIDA); return true;
                case "mic": Inverte(MIC); return true;
                case "play": Tecla(0xB3); return true;
                case "prox": Tecla(0xB0); return true;
                case "ant": Tecla(0xB1); return true;
            }
            return false;
        }
    }
}
