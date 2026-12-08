package br.painel.carro;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.view.View;
import android.view.WindowManager;
import android.webkit.JavascriptInterface;
import android.webkit.WebSettings;
import android.webkit.WebView;

import org.json.JSONObject;

import java.util.HashSet;
import java.util.Set;

public class MainActivity extends Activity {
    private static final String ACAO_PERMISSAO = "br.painel.carro.USB_PERMISSAO";

    private WebView web;
    private Atualizador ota;
    private Sons sons;
    private Sensores sensores;
    private UsbManager usb;
    private volatile SerialUsb serial;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final Set<String> jaPediu = new HashSet<>();
    private String ultimoEstado = "";

    private final Runnable vigia = new Runnable() {
        @Override public void run() { procurar(); ui.postDelayed(this, 2000); }
    };

    private final BroadcastReceiver eventosUsb = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) {
            if (UsbManager.ACTION_USB_DEVICE_DETACHED.equals(i.getAction())) {
                SerialUsb s = serial;
                if (s != null) s.fechar();
            }
            procurar();
        }
    };

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
                | WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED
                | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON);
        usb = (UsbManager) getSystemService(Context.USB_SERVICE);
        sons = new Sons(this);
        sensores = new Sensores(this, new Sensores.Saida() { @Override public void js(String c) { MainActivity.this.js(c); } });
        setVolumeControlStream(android.media.AudioManager.STREAM_MUSIC);

        web = new WebView(this);
        web.setBackgroundColor(0xFF04060A);
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);          // guarda modelo, cores e layout editado
        s.setAllowFileAccess(true);
        s.setMediaPlaybackRequiresUserGesture(false);
        s.setTextZoom(100);                    // ignora o tamanho de fonte do sistema
        web.addJavascriptInterface(new Ponte(), "AndroidPainel");
        ota = new Atualizador(this, new Atualizador.Aviso() {
            @Override public void estado(final JSONObject e) {
                ui.post(new Runnable() { @Override public void run() { js("window.Painel&&Painel.atualizacao&&Painel.atualizacao(" + e + ")"); } });
            }
        });
        carregar();
        // procura sozinho depois que a rede subir; a página nova vale na próxima abertura
        ui.postDelayed(new Runnable() { @Override public void run() { if (!ota.url().isEmpty()) ota.procurar(null); } }, 30000);
        setContentView(web);
        telaCheia();

        IntentFilter f = new IntentFilter(ACAO_PERMISSAO);
        f.addAction(UsbManager.ACTION_USB_DEVICE_DETACHED);
        f.addAction(UsbManager.ACTION_USB_DEVICE_ATTACHED);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(eventosUsb, f, Context.RECEIVER_EXPORTED);
        else registerReceiver(eventosUsb, f);
        ui.post(vigia);
    }

    @Override protected void onNewIntent(Intent i) { super.onNewIntent(i); procurar(); }

    @Override protected void onResume() {
        super.onResume(); telaCheia();
        sons.iniciarCanal();
        js("window.Painel&&Painel.voltou&&Painel.voltou()");
    }

    @Override public void onWindowFocusChanged(boolean foco) { super.onWindowFocusChanged(foco); if (foco) telaCheia(); }

    @Override protected void onPause() { sons.pararCanal(); super.onPause(); }

    @Override public void onRequestPermissionsResult(int pedido, String[] p, int[] r) {
        if (pedido == Sensores.PEDIDO_GPS) sensores.permissaoRespondida();
    }

    @Override protected void onDestroy() {
        sensores.parar();
        ui.removeCallbacks(vigia);
        try { unregisterReceiver(eventosUsb); } catch (Exception ignored) { }
        SerialUsb s = serial; if (s != null) s.fechar();
        super.onDestroy();
    }

    @SuppressWarnings("deprecation")
    private void telaCheia() {
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
                | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                | View.SYSTEM_UI_FLAG_LAYOUT_STABLE);
    }

    private void carregar() {
        // base nos assets: as fontes continuam achadas e o armazenamento (layout salvo) é o mesmo
        web.loadDataWithBaseURL("file:///android_asset/painel.html", ota.paginaAtual(), "text/html", "utf-8", null);
        ultimoEstado = "";
    }

    private void js(String codigo) { if (web != null) web.evaluateJavascript(codigo, null); }

    private void estado(String t) {
        if (t.equals(ultimoEstado)) return;
        ultimoEstado = t;
        js("window.Painel&&Painel.usb(" + JSONObject.quote(t) + ")");
    }

    /** Procura um ESP32 no USB, pede permissão se preciso e abre a serial. */
    private void procurar() {
        if (serial != null) return;
        UsbDevice achado = null;
        for (UsbDevice d : usb.getDeviceList().values()) if (SerialUsb.suportado(d)) { achado = d; break; }
        if (achado == null) { estado("ESP32 não encontrado no USB"); return; }
        if (!usb.hasPermission(achado)) {
            estado("Aguardando permissão do USB");
            if (jaPediu.add(achado.getDeviceName())) {
                Intent i = new Intent(ACAO_PERMISSAO).setPackage(getPackageName());
                int fl = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0);
                usb.requestPermission(achado, PendingIntent.getBroadcast(this, 0, i, fl));
            }
            return;
        }
        try {
            final SerialUsb s = new SerialUsb(usb, achado);
            serial = s;
            estado("ESP32 " + s.tipo + " aberto, sem dados");
            Thread t = new Thread(new Runnable() {
                @Override public void run() {
                    s.ler(new SerialUsb.Ouvinte() {
                        @Override public void linha(final String l) {
                            ui.post(new Runnable() { @Override public void run() {
                                js("window.Painel&&Painel.receber(" + JSONObject.quote(l) + ")");
                            } });
                        }
                        @Override public void caiu() {
                            ui.post(new Runnable() { @Override public void run() {
                                if (serial == s) serial = null;
                                jaPediu.clear();
                                estado("ESP32 desconectado");
                            } });
                        }
                    });
                }
            }, "serial-usb");
            t.setDaemon(true);
            t.start();
        } catch (Exception e) {
            estado("Erro no USB: " + e.getMessage());
        }
    }

    /** Funções que a página chama como AndroidPainel.xxx() */
    private class Ponte {
        @JavascriptInterface public void gps(final boolean liga) {
            ui.post(new Runnable() { @Override public void run() { sensores.gps(liga); } });
        }
        @JavascriptInterface public String tensaoFontes() { return sensores.fontesTensao(); }
        @JavascriptInterface public void tensaoUsar(final String id) {
            ui.post(new Runnable() { @Override public void run() { sensores.usarTensao(id); } });
        }
        @JavascriptInterface public void som(final String nome, final float volume) {
            ui.post(new Runnable() { @Override public void run() { sons.tocar(nome, volume); } });
        }
        @JavascriptInterface public String saidaSom() { return sons.saida(); }
        @JavascriptInterface public String manterCanal() { return sons.manter(); }
        @JavascriptInterface public void definirManterCanal(final String m) {
            ui.post(new Runnable() { @Override public void run() { sons.definirManter(m); } });
        }
        @JavascriptInterface public void definirSaidaSom(String s) { sons.definirSaida(s); }
        @JavascriptInterface public String urlAtualizacao() { return ota.url(); }
        @JavascriptInterface public String versoes() { return "{\"app\":" + ota.versaoApp() + ",\"painel\":" + ota.versaoPainel() + "}"; }
        @JavascriptInterface public void procurarAtualizacao(String url) {
            ota.definirUrl(url);
            ota.procurar(new Runnable() { @Override public void run() { carregar(); } });
        }
        @JavascriptInterface public void instalarApp() { ota.instalarApp(); }
        @JavascriptInterface public void enviar(String linha) {
            SerialUsb s = serial; if (s != null) s.escrever(linha + "\n");
        }
        @JavascriptInterface public boolean podeAbrirSozinho() {
            return Settings.canDrawOverlays(MainActivity.this);
        }
        @JavascriptInterface public void pedirAbrirSozinho() {
            ui.post(new Runnable() { @Override public void run() {
                Uri pacote = Uri.parse("package:" + getPackageName());
                try {
                    startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, pacote));
                } catch (Exception e) {
                    // ROMs chinesas às vezes escondem essa tela; cai nos detalhes do app
                    try { startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, pacote)); } catch (Exception ignored) { }
                }
            } });
        }
    }
}
