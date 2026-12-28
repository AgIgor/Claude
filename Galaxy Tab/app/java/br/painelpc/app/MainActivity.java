package br.painelpc.app;

import android.app.Activity;
import android.content.Context;
import android.content.SharedPreferences;
import android.net.wifi.WifiManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.PowerManager;
import android.os.SystemClock;
import android.view.View;
import android.view.WindowManager;
import java.util.Calendar;

public class MainActivity extends Activity {
    /** Sem o PC por este tempo, a tela pode apagar (se "Manter a tela ligada" estiver desligado). */
    private static final long SEM_PC = 60000;

    private final Handler h = new Handler();
    private PainelView painel;
    private Controle controle;
    private Servidor servidor;
    private WifiManager.WifiLock trava;
    private WifiManager.MulticastLock busca;
    private PowerManager energia;
    private PowerManager.WakeLock acordado, acende;
    private float brilho = WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE;
    private boolean ligada = true, visivel;
    private long comPc, toque;

    private final Runnable vigia = new Runnable() {
        @Override public void run() {
            h.removeCallbacks(this);
            ajusta();
            h.postDelayed(this, 2000);
        }
    };

    private void ajusta() {
        long t = SystemClock.uptimeMillis();
        painel.ip = Servidor.ip();
        if (painel.temDados()) comPc = t;
        boolean l = painel.manterLigada || t - comPc < SEM_PC || t - toque < SEM_PC;
        if (l != ligada) {
            ligada = l;
            if (l) getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        }
        int hora = Calendar.getInstance().get(Calendar.HOUR_OF_DAY);
        boolean escuro = painel.noite && (hora >= 23 || hora < 7) && t - toque > 30000 && !painel.alertando();
        float b = escuro ? 0.05f : WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE;
        if (b != brilho) {
            brilho = b;
            WindowManager.LayoutParams p = getWindow().getAttributes();
            p.screenBrightness = b;
            getWindow().setAttributes(p);
        }
    }

    @SuppressWarnings("deprecation")
    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
            | WindowManager.LayoutParams.FLAG_DISMISS_KEYGUARD
            | WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED
            | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON);
        try { PainelView.VERSAO = getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (Exception e) { }
        SharedPreferences prefs = getSharedPreferences("painel", MODE_PRIVATE);
        controle = new Controle(prefs);
        painel = new PainelView(this, prefs, controle);
        painel.aoMudar = vigia;
        painel.envia = new PainelView.Envia() {
            @Override public void manda(String l) { if (servidor != null) servidor.manda(l); }
        };
        setContentView(painel);
        WifiManager w = (WifiManager) getApplicationContext().getSystemService(Context.WIFI_SERVICE);
        if (w != null) {
            trava = w.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "painelpc");
            busca = w.createMulticastLock("painelpc");
        }
        energia = (PowerManager) getSystemService(POWER_SERVICE);
        acordado = energia.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "painelpc");
        acende = energia.newWakeLock(PowerManager.SCREEN_BRIGHT_WAKE_LOCK | PowerManager.ACQUIRE_CAUSES_WAKEUP, "painelpc:acende");
    }

    @Override protected void onStart() {
        super.onStart();
        visivel = true;
        comPc = toque = SystemClock.uptimeMillis();
        painel.anima(true);
        liga();
    }

    @SuppressWarnings("deprecation")
    @Override protected void onStop() {
        visivel = false;
        painel.anima(false);
        // Tela apagada: continua escutando, para acender quando o PC voltar. Saiu do app: para tudo.
        if (energia.isScreenOn()) desliga();
        super.onStop();
    }

    @Override protected void onDestroy() { desliga(); super.onDestroy(); }

    private void liga() {
        if (servidor == null) {
            if (trava != null) { trava.acquire(); busca.acquire(); }
            acordado.acquire();
            servidor = new Servidor(new Servidor.Ouvinte() {
                @Override public void chegou(final Dados d) {
                    h.post(new Runnable() { @Override public void run() { recebe(d); } });
                }
            }, controle);
        }
        vigia.run();
    }

    private void desliga() {
        h.removeCallbacks(vigia);
        if (servidor == null) return;
        servidor.para();
        servidor = null;
        if (trava != null) { trava.release(); busca.release(); }
        acordado.release();
    }

    @SuppressWarnings("deprecation")
    private void recebe(Dados d) {
        // Só acende se o PC estava sumido: quem apagou no botão com o PC ligado quer a tela apagada.
        boolean voltou = SystemClock.uptimeMillis() - comPc > 15000;
        painel.recebe(d, false);
        comPc = SystemClock.uptimeMillis();
        if (voltou && !visivel && servidor != null && !energia.isScreenOn()) acende.acquire(5000);
    }

    @Override public void onUserInteraction() {
        toque = SystemClock.uptimeMillis();
        ajusta();
    }

    @Override public void onWindowFocusChanged(boolean foco) {
        super.onWindowFocusChanged(foco);
        if (foco) getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE
            | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
            | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_FULLSCREEN
            | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
    }
}
