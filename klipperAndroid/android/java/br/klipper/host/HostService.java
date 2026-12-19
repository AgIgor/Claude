package br.klipper.host;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;

import java.util.HashMap;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Serviço em primeiro plano: mantém o Linux, o Klipper e a ponte USB vivos
 * com a tela apagada. Todas as ações passam por uma fila de uma tarefa por vez.
 */
public class HostService extends Service {
    static final String INICIAR = "iniciar", PARAR = "parar", INSTALAR = "instalar", USB = "usb", APAGAR = "apagar";
    static final String EXTRA_MODO = "modo";
    private static final String CANAL = "host";

    /** parado | instalando | iniciando | rodando | erro */
    static volatile String estado = "parado";

    private final ExecutorService fila = Executors.newSingleThreadExecutor();
    private final Handler handler = new Handler(Looper.getMainLooper());
    private Linux linux;
    private Process processo;
    private PonteUsb ponte;
    private PowerManager.WakeLock wake, tela;
    private Carga carga;
    private WifiManager.WifiLock wifi;

    private final Runnable vigia = new Runnable() {
        @Override public void run() {
            if (ponte != null) ponte.procurar();
            if (carga != null) carga.medir();
            ajustarTela();
            atualizarNotificacao();
            handler.postDelayed(this, 5000);
        }
    };

    static void enviar(Context c, String acao, String modo) {
        Intent i = new Intent(c, HostService.class).setAction(acao);
        if (modo != null) i.putExtra(EXTRA_MODO, modo);
        if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i); else c.startService(i);
    }

    static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("host", MODE_PRIVATE);
    }

    @Override public void onCreate() {
        super.onCreate();
        linux = new Linux(this);
        // dentro do rootfs o log do app também sai pela web (/kh-logs/kh-app.log)
        java.io.File logs = new java.io.File(linux.rootfs, "root/printer_data/logs");
        Registro.arquivo(logs.isDirectory() ? new java.io.File(logs, "kh-app.log") : new java.io.File(getFilesDir(), "app.log"));
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(CANAL, "Klipper", NotificationManager.IMPORTANCE_LOW);
            getSystemService(NotificationManager.class).createNotificationChannel(ch);
        }
        startForeground(1, notificacao("Klipper Host"));
        PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
        wake = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "klipperhost:servico");
        wake.acquire();
        WifiManager wm = (WifiManager) getApplicationContext().getSystemService(WIFI_SERVICE);
        wifi = wm.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "klipperhost:wifi");
        wifi.acquire();
        carga = new Carga(new java.io.File(linux.fakeProc, "loadavg"));
        ajustarTela();
        handler.postDelayed(vigia, 5000);
    }

    /**
     * Com a tela apagada o Android pode entrar em Doze e ignorar o wake lock parcial;
     * se o Klipper fica ~30 s sem rodar, perde o relógio da placa ("Timer too close").
     * Tela ligada (escurecida) impede o Doze. Opção na tela principal.
     */
    @SuppressWarnings("deprecation")
    private void ajustarTela() {
        boolean quer = prefs(this).getBoolean("tela", true) && "rodando".equals(estado);
        if (quer && tela == null) {
            PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
            tela = pm.newWakeLock(PowerManager.SCREEN_DIM_WAKE_LOCK, "klipperhost:tela");
            tela.acquire();
        } else if (!quer && tela != null) {
            if (tela.isHeld()) tela.release();
            tela = null;
        }
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        String acao = intent != null && intent.getAction() != null ? intent.getAction() : INICIAR;
        switch (acao) {
            case INICIAR:
                fila.submit(this::iniciar);
                break;
            case INSTALAR:
                String modo = intent.getStringExtra(EXTRA_MODO);
                fila.submit(() -> {
                    pararServicos();
                    if (instalar(modo == null ? "tudo" : modo)) iniciar();
                });
                break;
            case PARAR:
                fila.submit(() -> {
                    pararServicos();
                    estado = "parado";
                    handler.post(this::stopSelf);
                });
                break;
            case USB:
                if (ponte != null) ponte.procurar();
                break;
            case APAGAR:
                fila.submit(() -> {
                    pararServicos();
                    Registro.add("Apagando o Linux, o Klipper e as configurações");
                    linux.apagarTudo();
                    Registro.add("Apagado");
                    estado = "parado";
                    handler.post(this::stopSelf);
                });
                break;
        }
        return START_STICKY;
    }

    private Map<String, String> varsInstalacao(String modo) {
        SharedPreferences p = prefs(this);
        Map<String, String> v = new HashMap<>();
        v.put("MODO", modo);
        v.put("KLIPPER_REPO", p.getString("repo", MainActivity.PRESETS[0][1]));
        v.put("KLIPPER_BRANCH", p.getString("branch", ""));
        return v;
    }

    private boolean instalar(String modo) {
        estado = "instalando";
        atualizarNotificacao();
        try {
            linux.prepararBinarios();
            if (!linux.temRootfs()) {
                Registro.add("== Baixando o Linux (Alpine " + linux.archAlpine + ")");
                linux.baixarRootfs();
            }
            linux.prepararRootfs();
            if (!linux.instalado() && !modo.equals("tudo")) modo = "tudo";
            Registro.add("== Instalação: " + modo);
            int r = linux.rodar("install.sh", varsInstalacao(modo));
            if (r != 0) {
                Registro.add("!! A instalação falhou (código " + r + "). Veja as linhas acima.");
                estado = "erro";
                return false;
            }
            Registro.add("== Instalação concluída");
            return true;
        } catch (Exception e) {
            Registro.add("!! Erro: " + e);
            estado = "erro";
            return false;
        } finally {
            atualizarNotificacao();
        }
    }

    private void iniciar() {
        if (vivo(processo)) return;
        if (!linux.instalado()) {
            Registro.add("Ainda não instalado: toque em Instalar.");
            estado = "parado";
            return;
        }
        estado = "iniciando";
        try {
            linux.prepararBinarios();
            linux.prepararRootfs();
            SharedPreferences p = prefs(this);
            int baud = p.getInt("baud", 250000);
            if (ponte == null) {
                ponte = new PonteUsb(this, baud);
                handler.post(ponte::iniciar);
            }
            Map<String, String> v = new HashMap<>();
            v.put("PONTE_PORTA", String.valueOf(PonteUsb.PORTA));
            v.put("WEB_PORTA", String.valueOf(p.getInt("web", 8080)));
            processo = linux.abrir("start.sh", v);
            estado = "rodando";
            handler.post(this::ajustarTela);
            Process meu = processo;
            new Thread(() -> {
                try {
                    int r = meu.waitFor();
                    if (processo == meu) {
                        Registro.add("O Linux parou (código " + r + ")");
                        estado = "parado";
                        processo = null;
                    }
                } catch (InterruptedException ignored) {
                }
            }, "espera-linux").start();
        } catch (Exception e) {
            Registro.add("!! Não iniciou: " + e);
            estado = "erro";
        }
        atualizarNotificacao();
    }

    /** Process.isAlive() só existe no Android 8+. */
    private static boolean vivo(Process p) {
        if (p == null) return false;
        try {
            p.exitValue();
            return false;
        } catch (IllegalThreadStateException e) {
            return true;
        }
    }

    private void pararServicos() {
        Process p = processo;
        processo = null;
        if (p != null) {
            Registro.add("Parando os serviços");
            try {
                linux.rodar("stop.sh", new HashMap<>());
            } catch (Exception ignored) {
            }
            p.destroy();
            try { p.waitFor(); } catch (InterruptedException ignored) { }
        }
        if (ponte != null) {
            PonteUsb pt = ponte;
            ponte = null;
            handler.post(pt::parar);
        }
    }

    private Notification notificacao(String texto) {
        PendingIntent abrir = PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class),
                PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0));
        Notification.Builder b = Build.VERSION.SDK_INT >= 26 ? new Notification.Builder(this, CANAL) : new Notification.Builder(this);
        return b.setContentTitle("Klipper Host")
                .setContentText(texto)
                .setSmallIcon(R.drawable.ic_notif)
                .setContentIntent(abrir)
                .setOngoing(true)
                .build();
    }

    private void atualizarNotificacao() {
        String t = estado + " · USB: " + PonteUsb.status();
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        nm.notify(1, notificacao(t));
    }

    @Override public void onDestroy() {
        handler.removeCallbacks(vigia);
        fila.shutdownNow();
        if (processo != null) processo.destroy();
        if (ponte != null) ponte.parar();
        if (wake.isHeld()) wake.release();
        if (tela != null && tela.isHeld()) tela.release();
        if (wifi.isHeld()) wifi.release();
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) {
        return null;
    }
}
