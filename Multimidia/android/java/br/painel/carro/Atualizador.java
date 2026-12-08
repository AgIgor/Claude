package br.painel.carro;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.os.Build;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

/**
 * Atualização pela rede. No endereço configurado ficam:
 *   versao.json  {"app": 2, "painel": 5}
 *   painel.html  página nova (vale na hora, sem reinstalar)
 *   Painel.apk   app novo (o Android pede um toque para confirmar)
 */
class Atualizador {
    interface Aviso { void estado(JSONObject e); }

    private static final String ACAO_INSTALOU = "br.painel.carro.INSTALOU";
    private final Activity act;
    private final SharedPreferences pref;
    private final Aviso aviso;
    private volatile boolean ocupado;
    private int appRemoto;

    Atualizador(Activity a, Aviso av) {
        act = a; aviso = av;
        pref = a.getSharedPreferences("ota", Context.MODE_PRIVATE);
    }

    String url() { return pref.getString("url", ""); }

    void definirUrl(String u) {
        u = u.trim();
        if (!u.isEmpty() && !u.endsWith("/")) u += "/";
        pref.edit().putString("url", u).apply();
    }

    int versaoApp() {
        try { return act.getPackageManager().getPackageInfo(act.getPackageName(), 0).versionCode; }
        catch (PackageManager.NameNotFoundException e) { return 0; }
    }

    private int versaoPainelEmbutida() {
        try { return Integer.parseInt(new String(ler(act.getAssets().open("painel.versao")), StandardCharsets.UTF_8).trim()); }
        catch (Exception e) { return 0; }
    }

    private File baixado() { return new File(act.getFilesDir(), "painel.html"); }

    int versaoPainel() {
        int baixada = baixado().exists() ? pref.getInt("painel", 0) : 0;
        return Math.max(baixada, versaoPainelEmbutida());
    }

    /** Página em uso: a baixada se for mais nova que a que veio no APK. */
    String paginaAtual() {
        try {
            File f = baixado();
            if (f.exists() && pref.getInt("painel", 0) > versaoPainelEmbutida())
                return new String(ler(new java.io.FileInputStream(f)), StandardCharsets.UTF_8);
            return new String(ler(act.getAssets().open("painel.html")), StandardCharsets.UTF_8);
        } catch (Exception e) {
            return "<body style='background:#000;color:#fff'>Falha ao abrir o painel: " + e + "</body>";
        }
    }

    /** Procura em segundo plano. aplicar=true recarrega o painel na hora se veio página nova. */
    void procurar(final Runnable recarregar) {
        final String base = url();
        if (base.isEmpty()) { avisar("sem_url", "Defina o endereço de atualização"); return; }
        if (ocupado) return;
        ocupado = true;
        new Thread(new Runnable() { @Override public void run() {
            try {
                avisar("procurando", "Procurando atualização…");
                JSONObject v = new JSONObject(new String(baixar(base + "versao.json"), StandardCharsets.UTF_8));
                int painelRemoto = v.optInt("painel", 0);
                appRemoto = v.optInt("app", 0);
                boolean mudouPainel = false;
                if (painelRemoto > versaoPainel()) {
                    avisar("baixando", "Baixando painel " + painelRemoto + "…");
                    byte[] html = baixar(base + "painel.html");
                    if (html.length < 1000) throw new Exception("painel.html veio vazio");
                    File tmp = new File(act.getFilesDir(), "painel.tmp");
                    OutputStream o = new FileOutputStream(tmp); o.write(html); o.close();
                    if (!tmp.renameTo(baixado())) { baixado().delete(); tmp.renameTo(baixado()); }
                    pref.edit().putInt("painel", painelRemoto).apply();
                    mudouPainel = true;
                }
                JSONObject e = base("ok", mudouPainel ? "Painel atualizado para a versão " + painelRemoto : "Painel em dia");
                e.put("appNovo", appRemoto > versaoApp());
                if (appRemoto > versaoApp()) e.put("texto", e.getString("texto") + ". App " + appRemoto + " disponível");
                aviso.estado(e);
                if (mudouPainel && recarregar != null) act.runOnUiThread(recarregar);
            } catch (Exception ex) {
                avisar("erro", "Sem atualização: " + ex.getMessage());
            } finally {
                ocupado = false;
            }
        } }, "ota").start();
    }

    /** Baixa o APK e entrega ao instalador do Android. */
    void instalarApp() {
        final String base = url();
        if (base.isEmpty() || ocupado) return;
        if (Build.VERSION.SDK_INT >= 26 && !act.getPackageManager().canRequestPackageInstalls()) {
            avisar("permissao", "Libere \"instalar apps desconhecidos\" para o Painel e toque de novo");
            try {
                act.startActivity(new Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        android.net.Uri.parse("package:" + act.getPackageName())));
            } catch (Exception ignored) { }
            return;
        }
        ocupado = true;
        new Thread(new Runnable() { @Override public void run() {
            try {
                avisar("baixando", "Baixando app…");
                byte[] apk = baixar(base + "Painel.apk");
                PackageInstaller pi = act.getPackageManager().getPackageInstaller();
                PackageInstaller.SessionParams p = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
                p.setAppPackageName(act.getPackageName());
                int id = pi.createSession(p);
                PackageInstaller.Session s = pi.openSession(id);
                OutputStream o = s.openWrite("Painel.apk", 0, apk.length);
                o.write(apk); s.fsync(o); o.close();

                act.getApplicationContext().registerReceiver(new BroadcastReceiver() {
                    @Override public void onReceive(Context c, Intent i) {
                        int st = i.getIntExtra(PackageInstaller.EXTRA_STATUS, -999);
                        if (st == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                            Intent confirmar = i.getParcelableExtra(Intent.EXTRA_INTENT);
                            if (confirmar != null) {
                                confirmar.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                                c.startActivity(confirmar);
                            }
                        } else {
                            if (st != PackageInstaller.STATUS_SUCCESS)
                                avisar("erro", "Instalação não concluída: " + i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE));
                            try { c.unregisterReceiver(this); } catch (Exception ignored) { }
                        }
                    }
                }, new IntentFilter(ACAO_INSTALOU), Build.VERSION.SDK_INT >= 33 ? Context.RECEIVER_EXPORTED : 0);

                Intent volta = new Intent(ACAO_INSTALOU).setPackage(act.getPackageName());
                int fl = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0);
                s.commit(PendingIntent.getBroadcast(act, id, volta, fl).getIntentSender());
                avisar("instalando", "Confirme a instalação na tela");
            } catch (Exception ex) {
                avisar("erro", "Falha ao baixar o app: " + ex.getMessage());
            } finally {
                ocupado = false;
            }
        } }, "ota-apk").start();
    }

    private JSONObject base(String est, String texto) {
        JSONObject e = new JSONObject();
        try {
            e.put("estado", est); e.put("texto", texto);
            e.put("app", versaoApp()); e.put("painel", versaoPainel()); e.put("url", url());
        } catch (Exception ignored) { }
        return e;
    }

    private void avisar(String est, String texto) { aviso.estado(base(est, texto)); }

    private static byte[] baixar(String endereco) throws Exception {
        HttpURLConnection c = (HttpURLConnection) new URL(endereco).openConnection();
        c.setConnectTimeout(5000); c.setReadTimeout(15000); c.setUseCaches(false);
        c.setRequestProperty("Cache-Control", "no-cache");
        try {
            if (c.getResponseCode() != 200) throw new Exception("HTTP " + c.getResponseCode() + " em " + endereco);
            return ler(c.getInputStream());
        } finally { c.disconnect(); }
    }

    private static byte[] ler(InputStream in) throws Exception {
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        byte[] buf = new byte[16384]; int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        in.close();
        return b.toByteArray();
    }
}
