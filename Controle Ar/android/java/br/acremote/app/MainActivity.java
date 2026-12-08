package br.acremote.app;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Typeface;
import android.net.Uri;
import android.net.nsd.NsdManager;
import android.net.nsd.NsdServiceInfo;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.PrintWriter;
import java.io.StringWriter;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.URL;
import java.util.ArrayDeque;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Abre a página da placa em tela cheia. O endereço não é digitado: tenta o último que funcionou e,
 * ao mesmo tempo, procura a placa na rede por mDNS.
 */
public class MainActivity extends Activity {
    private static final String SERVICE_TYPE = "_http._tcp.";
    private static final String BOARD_NAME = "acremote";
    private static final String BOARD_AP = "192.168.4.1";   // rede própria da placa
    private static final String STATE_PATH = "/api/ac/state";
    private static final String PREFS = "acremote";
    private static final String PREF_HOST = "host";
    private static final int PROBE_MS = 2500;
    private static final int FALLBACK_MS = 4000;            // espera a placa ligada ao ar antes de aceitar outra
    private static final int GIVE_UP_MS = 15000;
    private static final int PICK_FILE = 1;
    private static final String CRASH_FILE = "erro.txt";
    private static final Pattern RX_BYTES = Pattern.compile("\"rxb\":(\\d+)");

    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService pool = Executors.newCachedThreadPool();
    private final ArrayDeque<NsdServiceInfo> toResolve = new ArrayDeque<>();

    private FrameLayout root;
    private WebView web;
    private LinearLayout waiting;
    private TextView message;
    private Button retry;
    private NsdManager nsd;
    private NsdManager.DiscoveryListener discovery;
    private ValueCallback<Uri[]> filePicked;
    private boolean resolving;
    private String host;        // placa em uso; null enquanto procura
    private String fallback;    // respondeu, mas sem sinal de estar ligada ao ar
    private int searchId;

    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        keepCrashes();
        nsd = (NsdManager) getSystemService(NSD_SERVICE);

        root = new FrameLayout(this);
        newWebView();

        waiting = new LinearLayout(this);
        waiting.setOrientation(LinearLayout.VERTICAL);
        waiting.setGravity(Gravity.CENTER);
        message = new TextView(this);
        message.setTextColor(Color.parseColor("#98a2b3"));
        message.setTextSize(16);
        message.setTypeface(Typeface.DEFAULT);
        message.setGravity(Gravity.CENTER);
        retry = new Button(this);
        retry.setText("Tentar de novo");
        retry.setOnClickListener(v -> search());
        waiting.addView(message);
        waiting.addView(retry);
        root.addView(waiting, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        setContentView(root);
        search();
        showLastCrash();
    }

    private void newWebView() {
        web = new WebView(this);
        web.setBackgroundColor(Color.parseColor("#0b0e14"));
        web.setVisibility(View.INVISIBLE);
        WebSettings settings = web.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        web.setWebViewClient(new PageClient());
        web.setWebChromeClient(new FileClient());
        root.addView(web, 0, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
    }

    // ---------- Erros ----------

    // Sem cabo no PC não há como ler o log do Android: o erro fica salvo e aparece na próxima abertura.
    private void keepCrashes() {
        final Thread.UncaughtExceptionHandler previous = Thread.getDefaultUncaughtExceptionHandler();
        final File file = new File(getFilesDir(), CRASH_FILE);
        Thread.setDefaultUncaughtExceptionHandler((thread, error) -> {
            try (FileOutputStream out = new FileOutputStream(file)) {
                StringWriter trace = new StringWriter();
                error.printStackTrace(new PrintWriter(trace));
                String text = "Ar " + appVersion() + ", Android " + android.os.Build.VERSION.RELEASE
                        + " (" + android.os.Build.MODEL + "), linha " + thread.getName() + "\n" + trace;
                out.write(text.getBytes(StandardCharsets.UTF_8));
            } catch (Exception ignored) {
                // nada a fazer: o app já está fechando
            }
            if (previous != null) previous.uncaughtException(thread, error);
        });
    }

    private String appVersion() {
        try {
            return getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
        } catch (Exception e) {
            return "?";
        }
    }

    private void showLastCrash() {
        File file = new File(getFilesDir(), CRASH_FILE);
        if (!file.exists()) return;
        final String text;
        try {
            text = new String(Files.readAllBytes(file.toPath()), StandardCharsets.UTF_8);
        } catch (Exception e) {
            return;
        } finally {
            file.delete();
        }
        new AlertDialog.Builder(this)
                .setTitle("O app fechou da última vez")
                .setMessage(text)
                .setPositiveButton("Copiar", (d, w) -> {
                    ClipboardManager clip = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
                    clip.setPrimaryClip(ClipData.newPlainText("Erro do app Ar", text));
                })
                .setNegativeButton("Fechar", null)
                .show();
    }

    @Override
    protected void onResume() {
        super.onResume();
        web.onResume();
        web.resumeTimers();
        if (host == null) {         // sem placa: ou a busca está rodando, ou desistiu e vale tentar de novo
            if (retry.getVisibility() == View.VISIBLE) search();
            return;
        }
        final String current = host;
        final int run = searchId;
        if (pool.isShutdown()) return;
        pool.execute(() -> {
            final boolean alive = probe(current) != null;
            main.post(() -> {
                if (!alive && run == searchId && current.equals(host)) search();
            });
        });
    }

    @Override
    protected void onPause() {
        super.onPause();
        web.onPause();
        web.pauseTimers();          // a página para de consultar a placa em segundo plano
    }

    @Override
    protected void onDestroy() {
        stopDiscovery();
        searchId++;
        main.removeCallbacksAndMessages(null);
        pool.shutdownNow();
        web.destroy();
        super.onDestroy();
    }

    @Override
    public void onBackPressed() {
        if (web.getVisibility() == View.VISIBLE && web.canGoBack()) web.goBack();
        else super.onBackPressed();
    }

    @Override
    protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != PICK_FILE || filePicked == null) return;
        filePicked.onReceiveValue(WebChromeClient.FileChooserParams.parseResult(result, data));
        filePicked = null;
    }

    // ---------- Busca ----------

    private void search() {
        final int run = ++searchId;
        host = null;
        fallback = null;
        web.setVisibility(View.INVISIBLE);
        waiting.setVisibility(View.VISIBLE);
        retry.setVisibility(View.GONE);
        message.setText("Procurando o ar…");

        final String last = getSharedPreferences(PREFS, MODE_PRIVATE).getString(PREF_HOST, null);
        if (last != null) tryHost(last, run, true);
        tryHost(BOARD_AP, run, true);
        tryHost(BOARD_NAME + ".local", run, false);
        startDiscovery(run);

        main.postDelayed(() -> {
            if (run == searchId && host == null && fallback != null) found(fallback, false);
        }, FALLBACK_MS);
        main.postDelayed(() -> {
            if (run != searchId || host != null) return;
            stopDiscovery();
            message.setText("Não achei a placa.\nConfira se o celular está no Wi-Fi de casa.");
            retry.setVisibility(View.VISIBLE);
        }, GIVE_UP_MS);
    }

    // `sure`: aceita qualquer resposta. Sem ele, duas placas com o mesmo nome na rede poderiam
    // levar à que não está no ar, então espera por uma que já recebeu bytes dele.
    private void tryHost(final String candidate, final int run, final boolean sure) {
        if (pool.isShutdown()) return;
        pool.execute(() -> {
            final String body = probe(candidate);
            if (body == null) return;
            final boolean wired = sure || receivedFromAc(body);
            final String address = numeric(candidate);
            main.post(() -> {
                if (run != searchId || host != null) return;
                if (wired) found(address, true);
                else if (fallback == null) fallback = address;
            });
        });
    }

    private static boolean receivedFromAc(String body) {
        Matcher m = RX_BYTES.matcher(body);
        return m.find() && !m.group(1).equals("0");
    }

    // A WebView pode não resolver .local como a busca resolveu.
    private static String numeric(String candidate) {
        try {
            return InetAddress.getByName(candidate).getHostAddress();
        } catch (Exception e) {
            return candidate;
        }
    }

    private void found(String candidate, boolean remember) {
        stopDiscovery();
        host = candidate;
        if (remember) getSharedPreferences(PREFS, MODE_PRIVATE).edit().putString(PREF_HOST, candidate).apply();
        web.loadUrl("http://" + candidate + "/");
    }

    /** Conteúdo do estado, ou null se a placa não responder. */
    private static String probe(String candidate) {
        HttpURLConnection c = null;
        try {
            c = (HttpURLConnection) new URL("http://" + candidate + STATE_PATH).openConnection();
            c.setConnectTimeout(PROBE_MS);
            c.setReadTimeout(PROBE_MS);
            if (c.getResponseCode() != 200) return null;
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            try (InputStream in = c.getInputStream()) {
                byte[] b = new byte[512];
                for (int n; (n = in.read(b)) > 0; ) out.write(b, 0, n);
            }
            String body = out.toString("UTF-8");
            return body.contains("\"fw\"") ? body : null;
        } catch (Exception e) {
            return null;
        } finally {
            if (c != null) c.disconnect();
        }
    }

    // ---------- mDNS ----------

    private void startDiscovery(final int run) {
        stopDiscovery();
        toResolve.clear();
        resolving = false;
        discovery = new NsdManager.DiscoveryListener() {
            @Override public void onServiceFound(NsdServiceInfo info) {
                if (!info.getServiceName().toLowerCase().startsWith(BOARD_NAME)) return;
                main.post(() -> enqueue(info, run));
            }
            @Override public void onServiceLost(NsdServiceInfo info) { }
            @Override public void onDiscoveryStarted(String type) { }
            @Override public void onDiscoveryStopped(String type) { }
            @Override public void onStartDiscoveryFailed(String type, int error) {
                main.post(() -> discovery = null);
            }
            @Override public void onStopDiscoveryFailed(String type, int error) { }
        };
        try {
            nsd.discoverServices(SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, discovery);
        } catch (RuntimeException e) {
            discovery = null;       // sem mDNS, ainda restam o último endereço e .local
        }
    }

    private void stopDiscovery() {
        if (discovery == null) return;
        try {
            nsd.stopServiceDiscovery(discovery);
        } catch (RuntimeException ignored) {
            // a descoberta ainda não tinha começado de fato
        }
        discovery = null;
    }

    private void enqueue(NsdServiceInfo info, int run) {
        toResolve.add(info);
        resolveNext(run);
    }

    // O Android só resolve um serviço por vez.
    private void resolveNext(final int run) {
        if (resolving || run != searchId || toResolve.isEmpty()) return;
        resolving = true;
        try {
            nsd.resolveService(toResolve.poll(), resolver(run));
        } catch (RuntimeException e) {
            resolving = false;
        }
    }

    private NsdManager.ResolveListener resolver(final int run) {
        return new NsdManager.ResolveListener() {
            @Override public void onResolveFailed(NsdServiceInfo info, int error) {
                main.post(() -> {
                    resolving = false;
                    resolveNext(run);
                });
            }
            @Override public void onServiceResolved(NsdServiceInfo info) {
                final String address = info.getHost() == null ? null : info.getHost().getHostAddress();
                main.post(() -> {
                    resolving = false;
                    if (address != null) tryHost(address, run, false);
                    resolveNext(run);
                });
            }
        };
    }

    // ---------- Página ----------

    private class PageClient extends WebViewClient {
        @Override public void onPageFinished(WebView view, String url) {
            if (host == null) return;
            web.setVisibility(View.VISIBLE);
            waiting.setVisibility(View.GONE);
        }

        @Override public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
            if (request.isForMainFrame()) search();
        }

        // Sem isto, o Android fecha o app inteiro quando o processo da página morre, o que é comum
        // ao voltar depois de muito tempo em segundo plano.
        @Override public boolean onRenderProcessGone(WebView view, RenderProcessGoneDetail detail) {
            if (view != web) return true;
            root.removeView(web);
            web.destroy();
            newWebView();
            search();
            return true;
        }
    }

    // O envio de firmware em Ajustes precisa do seletor de arquivos.
    private class FileClient extends WebChromeClient {
        @Override public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback, FileChooserParams params) {
            if (filePicked != null) filePicked.onReceiveValue(null);
            filePicked = callback;
            Intent pick = new Intent(Intent.ACTION_GET_CONTENT);
            pick.addCategory(Intent.CATEGORY_OPENABLE);
            pick.setType("*/*");
            try {
                startActivityForResult(pick, PICK_FILE);
            } catch (RuntimeException e) {
                filePicked = null;
                return false;
            }
            return true;
        }
    }
}
