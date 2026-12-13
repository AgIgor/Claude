package br.klipper.host;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Com a opção marcada, sobe o Klipper sozinho depois que o celular liga. */
public class BootReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context c, Intent i) {
        if (HostService.prefs(c).getBoolean("boot", false) && new Linux(c).instalado())
            HostService.enviar(c, HostService.INICIAR, null);
    }
}
