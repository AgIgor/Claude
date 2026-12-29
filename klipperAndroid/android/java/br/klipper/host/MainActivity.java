package br.klipper.host;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.graphics.Typeface;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.view.View;
import android.view.ViewGroup;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.util.Collections;

public class MainActivity extends Activity {
    /** nome, URL git, branch */
    static final String[][] PRESETS = {
            { "Klipper oficial (Klipper3d)", "https://github.com/Klipper3d/klipper.git", "master" },
            { "Kalico (fork, ex-Danger Klipper)", "https://github.com/KalicoCrew/kalico.git", "main" },
            { "Ender 3 V3 SE com PRTouch (fork jpcurti)", "https://github.com/jpcurti/ender3-v3-se-klipper-with-display.git", "master" },
            { "Outro fork (digite a URL)", "", "" },
    };

    private final Handler handler = new Handler(Looper.getMainLooper());
    private TextView status, logView;
    private Button bateria;
    private boolean pediuBateria;
    private EditText repo, branch, baud, web;
    private Spinner preset;
    private ScrollView logScroll;
    private long logVersao = -1;
    private Linux linux;

    private final Runnable tique = new Runnable() {
        @Override public void run() {
            atualizar();
            handler.postDelayed(this, 1000);
        }
    };

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        linux = new Linux(this);
        java.io.File logs = new java.io.File(linux.rootfs, "root/printer_data/logs");
        Registro.arquivo(logs.isDirectory() ? new java.io.File(logs, "kh-app.log") : new java.io.File(getFilesDir(), "app.log"));
        setContentView(montar());
        tratarUsb(getIntent());
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        tratarUsb(intent);
    }

    /** Placa ligada no USB: o Android já deu a permissão ao abrir o app por ela. */
    private void tratarUsb(Intent i) {
        if (i != null && "android.hardware.usb.action.USB_DEVICE_ATTACHED".equals(i.getAction())
                && !"parado".equals(HostService.estado)) {
            HostService.enviar(this, HostService.USB, null);
        }
    }

    @Override protected void onResume() {
        super.onResume();
        handler.post(tique);
    }

    @Override protected void onPause() {
        super.onPause();
        handler.removeCallbacks(tique);
        salvar();
    }

    private View montar() {
        SharedPreferences p = HostService.prefs(this);
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(14);
        col.setPadding(pad, pad, pad, pad);

        TextView titulo = new TextView(this);
        titulo.setText("Klipper Host");
        titulo.setTextSize(24);
        titulo.setTypeface(Typeface.DEFAULT_BOLD);
        col.addView(titulo);

        status = new TextView(this);
        status.setTextSize(15);
        status.setPadding(0, dp(6), 0, dp(10));
        status.setTextIsSelectable(true);
        col.addView(status);

        LinearLayout linha1 = linha();
        linha1.addView(botao("Iniciar", v -> {
            salvar();
            if (!pediuBateria && !semOtimizacao()) pedirBateria();
            HostService.enviar(this, HostService.INICIAR, null);
        }), peso());
        linha1.addView(botao("Parar", v -> HostService.enviar(this, HostService.PARAR, null)), peso());
        linha1.addView(botao("Abrir Mainsail", v -> startActivity(new Intent(this, WebActivity.class))), peso());
        col.addView(linha1);

        col.addView(secao("Klipper"));
        preset = new Spinner(this);
        String[] nomes = new String[PRESETS.length];
        for (int i = 0; i < PRESETS.length; i++) nomes[i] = PRESETS[i][0];
        preset.setAdapter(new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, nomes));
        col.addView(preset);
        repo = campo("URL do repositório git", p.getString("repo", PRESETS[0][1]), InputType.TYPE_TEXT_VARIATION_URI);
        branch = campo("Branch (vazio = padrão)", p.getString("branch", PRESETS[0][2]), InputType.TYPE_CLASS_TEXT);
        col.addView(repo);
        col.addView(branch);
        preset.setSelection(presetAtual(p.getString("repo", PRESETS[0][1])), false);
        preset.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> a, View v, int pos, long id) {
                if (PRESETS[pos][1].isEmpty()) {
                    repo.requestFocus();
                    return;
                }
                repo.setText(PRESETS[pos][1]);
                branch.setText(PRESETS[pos][2]);
            }
            @Override public void onNothingSelected(AdapterView<?> a) { }
        });

        LinearLayout linha2 = linha();
        linha2.addView(botao("Instalar tudo", v -> confirmar(
                "Instalar Linux, Klipper, Moonraker e Mainsail?",
                "Baixa uns 400 MB e leva de 10 a 30 minutos. Deixe o celular na tomada e no Wi-Fi.",
                () -> instalar("tudo"))), peso());
        linha2.addView(botao("Trocar Klipper", v -> confirmar(
                "Reinstalar só o Klipper com este repositório?",
                "Apaga /root/klipper e clona " + repo.getText() + ". Suas configurações ficam.",
                () -> instalar("klipper"))), peso());
        linha2.addView(botao("Atualizar", v -> confirmar(
                "Atualizar Klipper, Moonraker e Mainsail?",
                "Faz git pull do branch atual de cada um.",
                () -> instalar("atualizar"))), peso());
        col.addView(linha2);

        col.addView(secao("Impressora e rede"));
        baud = campo("Baud da placa (Ender 3 V3 SE: 250000)", String.valueOf(p.getInt("baud", 250000)), InputType.TYPE_CLASS_NUMBER);
        web = campo("Porta da página web", String.valueOf(p.getInt("web", 8080)), InputType.TYPE_CLASS_NUMBER);
        col.addView(baud);
        col.addView(web);
        CheckBox boot = new CheckBox(this);
        boot.setText("Iniciar sozinho quando o celular ligar");
        boot.setChecked(p.getBoolean("boot", false));
        boot.setOnCheckedChangeListener((c, on) -> HostService.prefs(this).edit().putBoolean("boot", on).apply());
        col.addView(boot);
        CheckBox tela = new CheckBox(this);
        tela.setText("Manter a tela ligada (escurecida) enquanto o Klipper roda — evita que o Android adormeça o Klipper");
        tela.setChecked(p.getBoolean("tela", true));
        tela.setOnCheckedChangeListener((c, on) -> HostService.prefs(this).edit().putBoolean("tela", on).apply());
        col.addView(tela);
        bateria = botao("Liberar da otimização de bateria", v -> pedirBateria());
        col.addView(bateria);

        col.addView(secao("Registro"));
        logView = new TextView(this);
        logView.setTypeface(Typeface.MONOSPACE);
        logView.setTextSize(11);
        logView.setTextIsSelectable(true);
        logView.setBackgroundColor(Color.rgb(20, 20, 24));
        logView.setTextColor(Color.rgb(200, 220, 200));
        logView.setPadding(dp(8), dp(8), dp(8), dp(8));
        logScroll = new ScrollView(this);
        logScroll.addView(logView);
        col.addView(logScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(320)));

        Button apagar = botao("Apagar tudo", v -> confirmar(
                "Apagar o Linux, o Klipper e as configurações?",
                "Os arquivos printer.cfg e G-codes dentro do app também somem. Faça backup pelo Mainsail antes.",
                () -> HostService.enviar(this, HostService.APAGAR, null)));
        col.addView(apagar);

        ScrollView sv = new ScrollView(this);
        sv.addView(col);
        return sv;
    }

    private void instalar(String modo) {
        salvar();
        if (repo.getText().toString().trim().isEmpty()) {
            status.setText("Digite a URL do repositório do Klipper.");
            return;
        }
        HostService.enviar(this, HostService.INSTALAR, modo);
    }

    private void salvar() {
        SharedPreferences.Editor e = HostService.prefs(this).edit();
        e.putString("repo", repo.getText().toString().trim());
        e.putString("branch", branch.getText().toString().trim());
        e.putInt("baud", numero(baud, 250000));
        e.putInt("web", numero(web, 8080));
        e.apply();
    }

    private void atualizar() {
        StringBuilder s = new StringBuilder();
        s.append("Estado: ").append(HostService.estado).append('\n');
        s.append("USB: ").append(PonteUsb.status()).append('\n');
        String k = linux.klipperInstalado();
        s.append("Klipper: ").append(k != null ? k : linux.instalado() ? "?" : "não instalado").append('\n');
        String ip = ip();
        int porta = HostService.prefs(this).getInt("web", 8080);
        s.append("Mainsail: http://").append(ip != null ? ip : "IP-do-celular").append(':').append(porta);
        s.append("\nArquitetura: ").append(linux.archAlpine);
        boolean livre = semOtimizacao();
        if (!livre) s.append("\n⚠ Otimização de bateria LIGADA: o Android pode pausar o Klipper e dar \"Timer too close\".");
        bateria.setVisibility(livre ? View.GONE : View.VISIBLE);
        status.setText(s);

        long v = Registro.versao();
        if (v != logVersao) {
            logVersao = v;
            logView.setText(Registro.texto());
            logScroll.post(() -> logScroll.fullScroll(View.FOCUS_DOWN));
        }
    }

    private boolean semOtimizacao() {
        android.os.PowerManager pm = (android.os.PowerManager) getSystemService(POWER_SERVICE);
        return pm.isIgnoringBatteryOptimizations(getPackageName());
    }

    /** Abre o pedido do Android para o app ficar fora do Doze (o wake lock passa a valer). */
    private void pedirBateria() {
        pediuBateria = true;
        try {
            startActivity(new Intent(android.provider.Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                    android.net.Uri.parse("package:" + getPackageName())));
        } catch (Exception e) {
            startActivity(new Intent(android.provider.Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
        }
    }

    private static String ip() {
        try {
            for (NetworkInterface ni : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (InetAddress a : Collections.list(ni.getInetAddresses()))
                    if (a instanceof Inet4Address) return a.getHostAddress();
            }
        } catch (Exception ignored) {
        }
        return null;
    }

    private int presetAtual(String url) {
        for (int i = 0; i < PRESETS.length - 1; i++) if (PRESETS[i][1].equals(url)) return i;
        return PRESETS.length - 1;
    }

    private void confirmar(String titulo, String msg, Runnable sim) {
        new AlertDialog.Builder(this)
                .setTitle(titulo)
                .setMessage(msg)
                .setPositiveButton("Sim", (d, w) -> sim.run())
                .setNegativeButton("Cancelar", null)
                .show();
    }

    private static int numero(EditText e, int padrao) {
        try {
            return Integer.parseInt(e.getText().toString().trim());
        } catch (NumberFormatException x) {
            return padrao;
        }
    }

    private TextView secao(String t) {
        TextView v = new TextView(this);
        v.setText(t);
        v.setTextSize(17);
        v.setTypeface(Typeface.DEFAULT_BOLD);
        v.setPadding(0, dp(18), 0, dp(4));
        return v;
    }

    private EditText campo(String dica, String valor, int tipo) {
        EditText e = new EditText(this);
        e.setHint(dica);
        e.setText(valor);
        e.setSingleLine(true);
        e.setInputType(tipo == InputType.TYPE_CLASS_NUMBER ? tipo : InputType.TYPE_CLASS_TEXT | tipo);
        return e;
    }

    private LinearLayout linha() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.HORIZONTAL);
        return l;
    }

    private LinearLayout.LayoutParams peso() {
        return new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
    }

    private Button botao(String t, View.OnClickListener l) {
        Button b = new Button(this);
        b.setText(t);
        b.setAllCaps(false);
        b.setOnClickListener(l);
        return b;
    }

    private int dp(int v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }
}
