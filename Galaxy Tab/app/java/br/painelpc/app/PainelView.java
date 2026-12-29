package br.painelpc.app;

import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import java.text.SimpleDateFormat;
import java.util.Arrays;
import java.util.Date;
import java.util.Locale;

/**
 * Desenha o painel num espaço de 1024x600 (a tela do SM-T210), ajustado a outras telas.
 * Para ser leve: o que não muda fica num bitmap de fundo, os gráficos são desenhados fora da
 * thread da tela a cada amostra e, entre amostras, só deslizam. Os mostradores são linhas simples.
 */
final class PainelView extends View {
    static final int HIST = 120;
    private static final int L = 1024, A = 600;

    // As mesmas cores do overlay do Monitor de desempenho.
    private static final int FUNDO = 0xFF0A0D12, CARTAO = 0xFF12171F, APAGADO = 0xFF222A35, GRADE = 0xFF1E2630;
    private static final int TEXTO = 0xFFF1F5F8, FRACO = 0xFF8D9AA8;
    private static final int CPU = 0xFF4FC3F7, GPU = 0xFF8BE83A, RAM = 0xFFFFB74D, REDE = 0xFFCE93D8, REDE2 = 0xFF8F9BFF, FPS = 0xFFFFEB3B;

    private static final int SEG = 54;
    private static final float R = 156, CX1 = 178, CX2 = L - 178, CY = 180;
    private static final float GY = 392, GH = 192, GW = 236, GT = 40, GB = 14;   // painéis de baixo
    private static final float[] GX = {16, 268, 520, 772};
    private static final RectF BOTAO = new RectF(392, 262, 632, 316);

    String ip;

    private final Handler h = new Handler();
    private final Handler oficina;
    private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG), linha = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF ret = new RectF();
    private final Typeface fina = Typeface.create("sans-serif-light", Typeface.NORMAL), cond = Typeface.create("sans-serif-condensed", Typeface.NORMAL);
    private final SharedPreferences prefs;
    private final Controle controle;

    interface Envia { void manda(String linha); }
    Envia envia;
    Runnable aoMudar;
    boolean manterLigada, noite, alertas;

    private static final int PAGINAS = 6;
    private static final RectF VOLUME = new RectF(268, 312, 1008, 552);
    private static final RectF[] BOTOES = {new RectF(16, 56, 252, 296), new RectF(268, 56, 504, 296), new RectF(520, 56, 756, 296), new RectF(772, 56, 1008, 296), new RectF(16, 312, 252, 552)};
    private static final String[] ACOES = {"ant", "play", "prox", "mic", "mudo"};
    private int pagina, piscou = -1, lVol = 40, lMic, quente;
    private float pos, tx, ty;
    private long tt, localAte, volEm, piscouEm;
    private Clima clima;
    private boolean rodizio;
    private int tempo, telas, troca = -1;   // troca: tela que o rodízio vai mostrar
    private long paginaEm, toqueEm, trocaEm;
    private static final long FUSAO = 260;
    private boolean arrasta, tocando, noVolume, lMudo;
    private final Path play = new Path(), prox = new Path(), som = new Path();

    private Bitmap fundo, brilhoCpu, brilhoGpu;
    private float escala = 1, ox, oy;

    private Dados d;
    private boolean demo, mostraTaxa, anima;
    private long ultimo, quadroAnt, taxaT;
    private int taxaN, taxa;
    private float vCpu, vGpu, vCpuT, vGpuT, vRam, vVram, vJogo;
    private float[] vTh = new float[0];

    private final float[][] hist = new float[Dados.SERIES.length][HIST + 1];
    private final Grafico[] graficos = {new Grafico(), new Grafico(), new Grafico()};

    /** Dois bitmaps por gráfico: um na tela, o outro sendo desenhado. */
    private static final class Grafico {
        Bitmap frente, tras;
        float topo;
        boolean ocupado;
        long desde;
    }

    PainelView(Context c, SharedPreferences pr, Controle ct) {
        super(c);
        HandlerThread t = new HandlerThread("graficos", android.os.Process.THREAD_PRIORITY_BACKGROUND);
        t.start();
        oficina = new Handler(t.getLooper());
        for (float[] s : hist) Arrays.fill(s, Float.NaN);
        prefs = pr; controle = ct;
        manterLigada = pr.getBoolean("manterLigada", true);
        noite = pr.getBoolean("noite", true);
        alertas = pr.getBoolean("alertas", true);
        rodizio = pr.getBoolean("rodizio", false);
        tempo = pr.getInt("tempo", 30);
        telas = pr.getInt("telas", 1 | 2 | 8 | 16);
        try { clima = Clima.ler(pr.getString("clima", ""), pr.getLong("climaEm", 0)); } catch (org.json.JSONException e) { }
        // ícones centrados em 0,0
        play.moveTo(-30, -26); play.lineTo(-4, 0); play.lineTo(-30, 26); play.close();
        play.addRect(8, -26, 16, 26, Path.Direction.CW); play.addRect(24, -26, 32, 26, Path.Direction.CW);
        prox.moveTo(-28, -26); prox.lineTo(0, 0); prox.lineTo(-28, 26); prox.close();
        prox.moveTo(0, -26); prox.lineTo(26, 0); prox.lineTo(0, 26); prox.close();
        prox.addRect(26, -26, 33, 26, Path.Direction.CW);
        som.moveTo(-34, -11); som.lineTo(-20, -11); som.lineTo(0, -28); som.lineTo(0, 28); som.lineTo(-20, 11); som.lineTo(-34, 11); som.close();
    }

    // ------------------------------------------------------------------ toque
    /** Arrastar de lado troca de tela; na barra de volume, muda o volume. */
    @Override public boolean onTouchEvent(MotionEvent e) {
        float x = (e.getX() - ox) / escala, y = (e.getY() - oy) / escala;
        long t = SystemClock.uptimeMillis();
        toqueEm = t; troca = -1;
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                tx = x; ty = y; tt = t; arrasta = false; tocando = true;
                noVolume = pagina == 2 && podeControlar() && temVolume() && VOLUME.contains(x, y);
                if (noVolume) volume(x, false);
                break;
            case MotionEvent.ACTION_MOVE:
                if (noVolume) { volume(x, false); break; }
                if (!arrasta && Math.abs(x - tx) > 24) arrasta = true;
                if (arrasta) pos = Math.max(-.15f, Math.min(PAGINAS - .85f, pagina - (x - tx) / L));
                break;
            case MotionEvent.ACTION_UP:
                tocando = false;
                if (noVolume) volume(x, true);
                else if (arrasta) {
                    float dx = x - tx;
                    if (Math.abs(dx) > (t - tt < 300 ? 60 : 260)) pagina = Math.max(0, Math.min(PAGINAS - 1, pagina + (dx < 0 ? 1 : -1)));
                    paginaEm = t;
                } else if (t - tt > 600) mostraTaxa = !mostraTaxa;
                else toque(x, y);
                noVolume = arrasta = false;
                break;
            case MotionEvent.ACTION_CANCEL:
                tocando = noVolume = arrasta = false;
                break;
        }
        acorda();
        return true;
    }

    private void toque(float x, float y) {
        if (pagina == 0) {
            if (demo) { demo = false; esquece(); }
            else if (!temDados() && BOTAO.contains(x, y)) { esquece(); demo = true; h.post(simula); }
        } else if (pagina == 2 && podeControlar()) {
            for (int i = 0; i < BOTOES.length; i++) if (BOTOES[i].contains(x, y)) {
                if (i == 3 && mic() < 0 || i == 4 && !temVolume()) return;
                if (i == 3) { lMic = 1 - mic(); localAte = SystemClock.uptimeMillis() + 1500; }
                if (i == 4) { lMudo = !mudo(); localAte = SystemClock.uptimeMillis() + 1500; }
                comanda(ACOES[i]);
                piscou = i; piscouEm = SystemClock.uptimeMillis();
            }
        } else if (pagina == 5) toqueAjustes(x, y);
    }

    private boolean podeControlar() { return temDados() && (demo || controle.pareado()); }
    private void comanda(String a) { if (!demo && envia != null) envia.manda(controle.comando(a)); }

    // Depois de um toque vale o valor local por um instante, até o PC confirmar.
    private boolean local() { return SystemClock.uptimeMillis() < localAte; }
    private boolean temVolume() { return d != null && d.vol >= 0; }
    private int vol() { return local() && lVol >= 0 || demo ? Math.max(0, lVol) : d.vol; }
    private boolean mudo() { return local() || demo ? lMudo : d.mudo; }
    private int mic() { return local() || demo ? lMic : d.mic; }

    private void volume(float x, boolean fim) {
        long t = SystemClock.uptimeMillis();
        if (!local() && !demo) { lMudo = d.mudo; lMic = d.mic; }
        int v = Math.round(100 * Math.max(0, Math.min(1, (x - VOLUME.left - 20) / (VOLUME.width() - 40))));
        boolean mudou = v != lVol;
        lVol = v; localAte = t + 1500;
        if (fim || mudou && t - volEm > 80) { volEm = t; comanda("vol:" + v); }
    }

    boolean emDemo() { return demo; }
    /** Duas leituras seguidas acima do limite, para um pico isolado não disparar. */
    boolean alertando() { return alertas && quente >= 2 && temDados(); }

    boolean temDados() { return d != null && SystemClock.uptimeMillis() - ultimo < Math.max(4000, d.dt * 4); }

    private void esquece() {
        d = null;
        for (float[] s : hist) Arrays.fill(s, Float.NaN);
    }

    // ------------------------------------------------------------------ dados
    void recebe(Dados n, boolean simulado) {
        if (!simulado && demo) { demo = false; esquece(); }
        boolean novo = !temDados();
        d = n;
        ultimo = SystemClock.uptimeMillis();
        if (n.clima != null) { clima = n.clima; if (!simulado) prefs.edit().putString("clima", n.climaJson).putLong("climaEm", n.clima.quando).apply(); }
        if (n.hist != null) {
            for (int i = 0; i < hist.length; i++) {
                Arrays.fill(hist[i], Float.NaN);
                int q = Math.min(n.hist[i].length, HIST);
                System.arraycopy(n.hist[i], n.hist[i].length - q, hist[i], HIST + 1 - q, q);
            }
        }
        for (int i = 0; i < hist.length; i++) {
            System.arraycopy(hist[i], 1, hist[i], 0, HIST);
            hist[i][HIST] = n.serie(i);
        }
        quente = n.cpuA > 0 && n.cpuT >= n.cpuA || n.gpuA > 0 && n.gpuT >= n.gpuA ? quente + 1 : 0;
        if (vTh.length != n.th.length) vTh = new float[n.th.length];
        if (novo) vJogo = jogando() ? 1 : 0;
        pede(0, 100, CPU, 0, GPU, 1);
        pede(1, 100, CPU, 2, GPU, 3);
        if (jogando()) pede(2, 0, FPS, 6, 0, -1); else pede(2, 0, REDE, 4, REDE2, 5);
    }

    private boolean jogando() { return d != null && !Float.isNaN(d.fps); }

    private void pede(int i, final float max, final int c1, int s1, final int c2, int s2) {
        final Grafico g = graficos[i];
        if (g.ocupado || g.tras == null) return;
        g.ocupado = true;
        final float[] a = hist[s1].clone(), b = s2 < 0 ? null : hist[s2].clone();
        final float topo = max > 0 ? max : redondo(a, b);
        oficina.post(new Runnable() { @Override public void run() {
            Bitmap t = g.tras;
            t.eraseColor(0);
            Canvas k = new Canvas(t);
            if (b != null) curva(k, b, topo, c2);
            curva(k, a, topo, c1);
            h.post(new Runnable() { @Override public void run() {
                Bitmap f = g.frente; g.frente = g.tras; g.tras = f;
                g.topo = topo; g.desde = SystemClock.uptimeMillis(); g.ocupado = false;
            } });
        } });
    }

    private static float redondo(float[] a, float[] b) {
        float m = 1;
        for (float v : a) if (v > m) m = v;
        if (b != null) for (float v : b) if (v > m) m = v;
        float e = (float) Math.pow(10, Math.floor(Math.log10(m)));
        for (float f : new float[]{1, 2, 3, 5, 10}) if (f * e >= m) return f * e;
        return m;
    }

    /** Linha com brilho e área em degradê. O bitmap tem uma amostra a mais, que entra deslizando. */
    private void curva(Canvas k, float[] s, float topo, int cor) {
        float w = k.getWidth(), a = k.getHeight(), passo = w / HIST, m = 4 * escala;
        Path traco = new Path(), area = new Path();
        Paint q = new Paint(Paint.ANTI_ALIAS_FLAG);
        boolean aberto = false;
        float x = 0;
        for (int i = 0; i <= HIST; i++) {
            float v = s[i];
            if (Float.isNaN(v)) {
                if (aberto) { area.lineTo(x, a); area.close(); aberto = false; }
                continue;
            }
            x = i * passo;
            float y = m + (a - 2 * m) * (1 - Math.max(0, Math.min(1, v / topo)));
            if (!aberto) { traco.moveTo(x, y); area.moveTo(x, a); aberto = true; } else traco.lineTo(x, y);
            area.lineTo(x, y);
        }
        if (aberto) { area.lineTo(x, a); area.close(); }
        q.setShader(new LinearGradient(0, 0, 0, a, cor & 0x00FFFFFF | 0x66000000, cor & 0x00FFFFFF | 0x06000000, Shader.TileMode.CLAMP));
        k.drawPath(area, q);
        q.setShader(null);
        q.setStyle(Paint.Style.STROKE);
        q.setStrokeJoin(Paint.Join.ROUND);
        q.setColor(cor & 0x00FFFFFF | 0x38000000); q.setStrokeWidth(6 * escala); k.drawPath(traco, q);
        q.setColor(cor); q.setStrokeWidth(2 * escala); k.drawPath(traco, q);
    }

    // ------------------------------------------------------------------ demonstração
    private final Runnable simula = new Runnable() {
        private float carga = 40;
        @Override public void run() {
            if (!demo || !anima) return;
            double t = SystemClock.uptimeMillis() / 1000.0;
            carga += (float) ((Math.random() - .5) * 22);
            carga = Math.max(12, Math.min(88, carga));
            Dados n = new Dados();
            n.cpuNome = "Demonstração"; n.gpuNome = "Demonstração";
            n.cpu = carga; n.cpuT = 52 + carga * .25f + (float) Math.sin(t / 7) * 3; n.cpuC = 2900 + carga * 4; n.cpuW = 40 + carga;
            n.gpu = (float) (78 + 18 * Math.sin(t / 5) + Math.random() * 4); n.gpuT = (float) (64 + 6 * Math.sin(t / 11)); n.gpuC = 2745; n.gpuW = 70 + n.gpu * .4f;
            n.ram = (float) (17 + 2 * Math.sin(t / 20)); n.ramMax = 32; n.vram = (float) (5.4 + Math.sin(t / 15)); n.vramMax = 8;
            n.down = (float) (Math.random() * 12); n.up = (float) (Math.random() * 3);
            if (t % 40 < 26) { n.fps = (float) (118 + 22 * Math.sin(t / 3) + Math.random() * 8); n.ft = 1000 / n.fps; n.app = "Jogo de exemplo"; } else { n.fps = Float.NaN; n.ft = Float.NaN; }
            n.th = new float[28];
            for (int i = 0; i < 28; i++) n.th[i] = (float) Math.max(2, Math.min(100, carga + 30 * Math.sin(t / 2 + i * 1.7) + Math.random() * 14));
            n.leit = (float) (Math.random() * 90); n.escr = (float) (Math.random() * 40);
            n.cpuA = 85; n.gpuA = 80; n.vol = lVol; n.mudo = lMudo; n.mic = lMic;
            n.discos = new Dados.Item[]{item("C:", 142, 222), item("D:", 296, 931)};
            n.temps = new Dados.Item[]{item("Disco C:", 41, 0), item("Disco D:", 35, 0), item("Memória B1", 46, 0), item("GPU ponto quente", n.gpuT + 9, 0)};
            n.fans = new Dados.Item[]{item("CPU", 1180 + carga * 6, 0), item("Gabinete", 1262, 0), item("GPU 1", 1500 + n.gpu * 4, 0)};
            Date a = new Date(); n.hora = hora.format(a); n.data = dia.format(a);
            recebe(n, true);
            h.postDelayed(this, 500);
        }
    };
    private static Dados.Item item(String nome, float v, float max) { Dados.Item i = new Dados.Item(); i.nome = nome; i.v = v; i.max = max; return i; }
    private static final Locale BR = new Locale("pt", "BR");
    private final SimpleDateFormat hora = new SimpleDateFormat("HH:mm", BR), dia = new SimpleDateFormat("EEEE, d 'de' MMMM", BR);

    // ------------------------------------------------------------------ desenho
    /** 30 quadros por segundo quando algo se move; nas telas paradas, 4 bastam. */
    private final Runnable quadro = new Runnable() {
        @Override public void run() {
            if (!anima) return;
            rodizio(SystemClock.uptimeMillis());
            invalidate();
            boolean move = pagina == 0 || tocando || pos != pagina || troca >= 0 || SystemClock.uptimeMillis() - trocaEm < 2 * FUSAO + 50 || alertando() || mostraTaxa || SystemClock.uptimeMillis() - piscouEm < 400;
            h.postDelayed(this, move ? 33 : 250);
        }
    };

    private void acorda() { if (anima) { h.removeCallbacks(quadro); h.post(quadro); } }

    void anima(boolean s) {
        h.removeCallbacks(quadro); h.removeCallbacks(simula);
        anima = s;
        if (s) { h.post(quadro); if (demo) h.post(simula); }
    }

    @Override protected void onSizeChanged(int w, int a, int w0, int a0) {
        if (w == 0 || a == 0) return;
        escala = Math.min(w / (float) L, a / (float) A);
        ox = (w - L * escala) / 2; oy = (a - A * escala) / 2;
        fundo = Bitmap.createBitmap(w, a, Bitmap.Config.ARGB_8888);
        Canvas k = new Canvas(fundo);
        k.drawColor(FUNDO);
        k.translate(ox, oy); k.scale(escala, escala);
        p.setColor(CARTAO);
        for (float x : GX) { ret.set(x, GY, x + GW, GY + GH); k.drawRoundRect(ret, 12, 12, p); }
        p.setColor(GRADE);
        for (int i = 0; i < 3; i++) for (int j = 0; j <= 2; j++) {
            float y = GY + GT + 4 + (GH - GT - GB - 8) * j / 2f;
            k.drawRect(GX[i] + 12, y, GX[i] + GW - 12, y + 1, p);
        }
        segmentos(k, CX1, 1, 0, true); segmentos(k, CX2, 1, 0, true);
        brilhoCpu = halo(CPU); brilhoGpu = halo(GPU);
        for (Grafico g : graficos) {
            int bw = Math.round((GW - 24) * escala * HIST / (HIST - 1f)), bh = Math.round((GH - GT - GB) * escala);
            g.frente = Bitmap.createBitmap(bw, bh, Bitmap.Config.ARGB_8888);
            g.tras = Bitmap.createBitmap(bw, bh, Bitmap.Config.ARGB_8888);
            g.ocupado = false;
        }
    }

    private Bitmap halo(int cor) {
        Bitmap b = Bitmap.createBitmap(200, 200, Bitmap.Config.ARGB_8888);
        Paint q = new Paint();
        q.setShader(new RadialGradient(100, 100, 100, cor & 0x00FFFFFF | 0x70000000, cor & 0x00FFFFFF, Shader.TileMode.CLAMP));
        new Canvas(b).drawCircle(100, 100, 100, q);
        return b;
    }

    /** Anel de fora: uso. Anel de dentro: temperatura. v e t vão de 0 a 1. */
    private void segmentos(Canvas k, float cx, float v, float t, boolean apagado) { anel(k, cx, R - 26, R, 7, v, apagado ? APAGADO : 0, cx < L / 2 ? CPU : GPU); if (apagado) anel(k, cx, R - 40, R - 33, 5, 1, APAGADO, 0); else anel(k, cx, R - 40, R - 33, 5, t, 0, 0); }

    private void anel(Canvas k, float cx, float r1, float r2, float larg, float v, int fixa, int cor) {
        linha.setStrokeWidth(larg);
        float aceso = Math.max(0, Math.min(1, v)) * SEG;
        for (int i = 0; i < SEG && i < aceso; i++) {
            float f = i / (SEG - 1f);
            int c = fixa != 0 ? fixa : cor != 0 ? mistura(mistura(cor, 0xFF000000, .5f), mistura(cor, 0xFFFFFFFF, .35f), f) : calor(20 + 80 * f);
            float parte = Math.min(1, aceso - i);   // o último segmento acende aos poucos
            linha.setColor(c & 0x00FFFFFF | Math.round(255 * parte) << 24);
            double ang = Math.toRadians(135 + 270 * f);
            float co = (float) Math.cos(ang), se = (float) Math.sin(ang);
            k.drawLine(cx + co * r1, CY + se * r1, cx + co * r2, CY + se * r2, linha);
        }
    }

    private static int mistura(int a, int b, float f) {
        return Color.rgb(Math.round(Color.red(a) + (Color.red(b) - Color.red(a)) * f),
            Math.round(Color.green(a) + (Color.green(b) - Color.green(a)) * f),
            Math.round(Color.blue(a) + (Color.blue(b) - Color.blue(a)) * f));
    }

    private static int calor(float g) {
        if (g < 60) return 0xFF5CE1B9;
        if (g < 75) return mistura(0xFF5CE1B9, 0xFFFFC04D, (g - 60) / 15);
        return mistura(0xFFFFC04D, 0xFFFF5A4F, Math.min(1, (g - 75) / 12));
    }

    private void texto(Canvas k, String s, float x, float y, float tam, int cor, Typeface f, Paint.Align al) {
        p.setTypeface(f); p.setTextSize(tam); p.setColor(cor); p.setTextAlign(al);
        k.drawText(s, x, y, p);
    }

    /** Diminui a letra até o texto caber na largura. */
    private void textoAte(Canvas k, String s, float x, float y, float tam, int cor, float larg) {
        p.setTypeface(cond); p.setTextSize(tam);
        float w = p.measureText(s);
        texto(k, s, x, y, w > larg ? tam * larg / w : tam, cor, cond, Paint.Align.CENTER);
    }

    private static String num(float v, int casas) { return Float.isNaN(v) ? "–" : String.format(BR, "%." + casas + "f", v); }
    private static float ou0(float v) { return Float.isNaN(v) ? 0 : v; }
    private static int alfa(int cor, float a) { return cor & 0x00FFFFFF | Math.round((cor >>> 24) * a) << 24; }

    @Override protected void onDraw(Canvas k) {
        if (fundo == null) return;
        long t = SystemClock.uptimeMillis();
        float s = Math.min(200, t - quadroAnt);
        quadroAnt = t;
        taxaN++;
        if (t - taxaT >= 1000) { taxa = Math.round(taxaN * 1000f / (t - taxaT)); taxaN = 0; taxaT = t; }

        boolean vivo = temDados();
        Dados x = vivo ? d : null;
        float e = 1 - (float) Math.exp(-s / 170);
        vCpu += ((vivo ? ou0(x.cpu) : 0) - vCpu) * e; vGpu += ((vivo ? ou0(x.gpu) : 0) - vGpu) * e;
        vCpuT += ((vivo ? ou0(x.cpuT) : 0) - vCpuT) * e; vGpuT += ((vivo ? ou0(x.gpuT) : 0) - vGpuT) * e;
        vRam += ((vivo && x.ramMax > 0 ? ou0(x.ram / x.ramMax) : 0) - vRam) * e;
        vVram += ((vivo && x.vramMax > 0 ? ou0(x.vram / x.vramMax) : 0) - vVram) * e;
        vJogo += ((vivo && jogando() ? 1 : 0) - vJogo) * e;
        for (int i = 0; i < vTh.length; i++) vTh[i] += ((vivo ? ou0(x.th[i]) : 0) - vTh[i]) * e;

        if (troca >= 0 && t - trocaEm >= FUSAO) { pagina = troca; pos = troca; troca = -1; paginaEm = t; }
        if (!arrasta) { pos += (pagina - pos) * (1 - (float) Math.exp(-s / 90)); if (Math.abs(pagina - pos) < .002f) pos = pagina; }
        k.drawColor(FUNDO);
        for (int i = 0; i < PAGINAS; i++) {
            float de = (i - pos) * L;
            if (Math.abs(de) >= L) continue;
            if (i == 0) k.drawBitmap(fundo, de * escala, 0, null);
            k.save();
            k.translate(ox + de * escala, oy); k.scale(escala, escala);
            if (i == 0) principal(k, x, t); else if (i == 1) detalhes(k, x); else if (i == 2) controles(k, t); else if (i == 3) relogio(k, x); else if (i == 4) clima(k); else ajustes(k);
            k.restore();
        }
        float fusao = 1 - Math.abs(t - trocaEm - FUSAO) / (float) FUSAO;   // apaga, troca e acende
        if (trocaEm > 0 && fusao > 0) k.drawColor(alfa(FUNDO, fusao));
        k.save();
        k.translate(ox, oy); k.scale(escala, escala);
        for (int i = 0; i < PAGINAS; i++) {
            float f = Math.max(0, 1 - Math.abs(i - pos)), w = 4 + 8 * f, cx = L / 2f + (i - (PAGINAS - 1) / 2f) * 26;
            p.setColor(mistura(0xFF3A4553, TEXTO, f)); ret.set(cx - w, 589, cx + w, 595); k.drawRoundRect(ret, 3, 3, p);
        }
        if (alertando()) alerta(k, x, t);
        if (mostraTaxa) texto(k, taxa + " quadros/s", L - 16, 597, 14, FRACO, cond, Paint.Align.RIGHT);
        String cod = controle.codigo();
        if (cod != null) codigo(k, cod);
        k.restore();
    }

    private void principal(Canvas k, Dados x, long t) {
        boolean vivo = x != null;
        mostrador(k, CX1, vCpu, vCpuT, vivo && !Float.isNaN(x.cpu), vivo ? x.cpuT : Float.NaN, vivo ? x.cpuC : Float.NaN, vivo ? x.cpuW : Float.NaN, vivo ? x.cpuNome : "", brilhoCpu, "CPU", CPU);
        mostrador(k, CX2, vGpu, vGpuT, vivo && !Float.isNaN(x.gpu), vivo ? x.gpuT : Float.NaN, vivo ? x.gpuC : Float.NaN, vivo ? x.gpuW : Float.NaN, vivo ? x.gpuNome : "", brilhoGpu, "GPU", GPU);
        centro(k, x);
        baixo(k, x, t);
    }

    private void alerta(Canvas k, Dados x, long t) {
        float f = .5f + .5f * (float) Math.sin(t / 160.0);
        p.setColor(mistura(0xFF5A1512, 0xFFFF4A3D, f));
        k.drawRect(0, 0, L, 8, p); k.drawRect(0, A - 8, L, A, p); k.drawRect(0, 0, 8, A, p); k.drawRect(L - 8, 0, L, A, p);
        String s = x.cpuA > 0 && x.cpuT >= x.cpuA ? "CPU muito quente: " + num(x.cpuT, 0) + "°" : "GPU muito quente: " + num(x.gpuT, 0) + "°";
        float y = pagina == 0 ? 344 : 544;   // fora da tela principal, embaixo dos cartões
        p.setColor(0xFFC62B20); ret.set(352, y, 672, y + 40); k.drawRoundRect(ret, 10, 10, p);
        texto(k, s, L / 2f, y + 28, 23, 0xFFFFFFFF, cond, Paint.Align.CENTER);
    }

    private void codigo(Canvas k, String c) {
        p.setColor(0xE6000000); k.drawRect(0, 0, L, A, p);
        texto(k, "Parear com o PC", L / 2f, 170, 30, TEXTO, cond, Paint.Align.CENTER);
        texto(k, c.substring(0, 3) + " " + c.substring(3), L / 2f, 330, 150, CPU, fina, Paint.Align.CENTER);
        texto(k, "Se o PC mostrar este mesmo código, responda Sim nele.", L / 2f, 410, 24, TEXTO, cond, Paint.Align.CENTER);
    }

    private void cartao(Canvas k, float x1, float y1, float x2, float y2, String titulo) {
        p.setColor(CARTAO); ret.set(x1, y1, x2, y2); k.drawRoundRect(ret, 12, 12, p);
        if (titulo != null) texto(k, titulo, x1 + 18, y1 + 34, 22, FRACO, cond, Paint.Align.LEFT);
    }

    // ------------------------------------------------------------------ tela 2: discos, temperaturas e ventoinhas
    private void detalhes(Canvas k, Dados x) {
        cartao(k, 16, 16, 336, 576, "Discos"); cartao(k, 352, 16, 672, 576, "Temperaturas"); cartao(k, 688, 16, 1008, 576, "Ventoinhas");
        if (x == null) { texto(k, "Esperando o PC", L / 2f, 310, 24, TEXTO, cond, Paint.Align.CENTER); return; }
        texto(k, "Lendo", 34, 92, 20, FRACO, cond, Paint.Align.LEFT); texto(k, num(x.leit, 1) + " MB/s", 318, 92, 26, REDE, cond, Paint.Align.RIGHT);
        texto(k, "Gravando", 34, 130, 20, FRACO, cond, Paint.Align.LEFT); texto(k, num(x.escr, 1) + " MB/s", 318, 130, 26, REDE2, cond, Paint.Align.RIGHT);
        for (int i = 0; i < x.discos.length && i < 5; i++) {
            Dados.Item d = x.discos[i];
            float y = 192 + i * 76, f = d.max > 0 ? Math.max(0, Math.min(1, d.v / d.max)) : 0;
            texto(k, d.nome, 34, y, 24, TEXTO, cond, Paint.Align.LEFT);
            texto(k, num(d.max - d.v, 0) + " GB livres", 318, y, 20, FRACO, cond, Paint.Align.RIGHT);
            p.setColor(APAGADO); ret.set(34, y + 12, 318, y + 24); k.drawRoundRect(ret, 6, 6, p);
            if (f > .01f) { p.setColor(f > .9f ? 0xFFFF5A4F : CPU); ret.set(34, y + 12, 34 + Math.max(12, 284 * f), y + 24); k.drawRoundRect(ret, 6, 6, p); }
        }
        String falta = "Abra o HWiNFO no PC";
        if (x.temps.length == 0) texto(k, falta, 512, 100, 20, FRACO, cond, Paint.Align.CENTER);
        if (x.fans.length == 0) texto(k, falta, 848, 100, 20, FRACO, cond, Paint.Align.CENTER);
        for (int i = 0; i < x.temps.length; i++) {
            float y = 98 + i * 54, v = x.temps[i].v;
            texto(k, x.temps[i].nome, 370, y, 21, TEXTO, cond, Paint.Align.LEFT);
            texto(k, num(v, 0) + "°", 654, y, 30, calor(ou0(v)), cond, Paint.Align.RIGHT);
        }
        for (int i = 0; i < x.fans.length; i++) {
            float y = 98 + i * 54, v = x.fans[i].v;
            texto(k, x.fans[i].nome, 706, y, 21, TEXTO, cond, Paint.Align.LEFT);
            texto(k, v < 1 ? "parada" : num(v, 0) + " rpm", 990, y, v < 1 ? 21 : 26, v < 1 ? FRACO : TEXTO, cond, Paint.Align.RIGHT);
        }
    }

    // ------------------------------------------------------------------ tela 3: controles
    private void controles(Canvas k, long t) {
        texto(k, "Controles do PC", 18, 38, 22, FRACO, cond, Paint.Align.LEFT);
        if (!podeControlar()) {
            boolean con = temDados();
            texto(k, con ? "Falta parear com o PC" : "Esperando o PC", L / 2f, 250, 38, TEXTO, cond, Paint.Align.CENTER);
            if (con) {
                texto(k, "No PC, clique com o botão direito no ícone do Monitor de desempenho", L / 2f, 308, 24, FRACO, cond, Paint.Align.CENTER);
                texto(k, "e escolha “Parear os botões do tablet…”.", L / 2f, 342, 24, FRACO, cond, Paint.Align.CENTER);
            }
            return;
        }
        String[] nomes = {"Anterior", "Tocar / pausar", "Próxima", mic() < 0 ? "Sem microfone" : mic() == 1 ? "Microfone mudo" : "Microfone aberto", !temVolume() ? "Sem som" : mudo() ? "Som mudo" : "Som ligado"};
        for (int i = 0; i < 5; i++) {
            RectF b = BOTOES[i];
            boolean ruim = i == 3 && mic() == 1 || i == 4 && mudo();
            float f = i == piscou ? Math.max(0, 1 - (t - piscouEm) / 350f) : 0;
            if (tocando && !arrasta && pagina == 2 && b.contains(tx, ty)) f = 1;
            p.setColor(mistura(ruim ? 0xFF4A1A1A : CARTAO, 0xFF35506A, f)); k.drawRoundRect(b, 14, 14, p);
            int cor = ruim ? 0xFFFF7A70 : i == 3 && mic() < 0 || i == 4 && !temVolume() ? FRACO : TEXTO;
            k.save();
            k.translate(b.centerX(), b.centerY() - 22); k.scale(i == 0 ? -1.5f : 1.5f, 1.5f);
            p.setColor(cor); linha.setColor(cor); linha.setStrokeWidth(6);
            if (i == 0 || i == 2) k.drawPath(prox, p);
            else if (i == 1) k.drawPath(play, p);
            else if (i == 3) {
                ret.set(-11, -34, 11, 8); k.drawRoundRect(ret, 11, 11, p);
                linha.setStyle(Paint.Style.STROKE); ret.set(-22, -22, 22, 20); k.drawArc(ret, 10, 160, false, linha); linha.setStyle(Paint.Style.FILL);
                k.drawLine(0, 20, 0, 34, linha);
            } else {
                k.drawPath(som, p);
                if (!ruim) { linha.setStyle(Paint.Style.STROKE); ret.set(-14, -18, 18, 18); k.drawArc(ret, -45, 90, false, linha); ret.set(-20, -32, 34, 32); k.drawArc(ret, -45, 90, false, linha); linha.setStyle(Paint.Style.FILL); }
            }
            if (ruim) k.drawLine(-34, -34, 34, 34, linha);
            k.restore();
            texto(k, nomes[i], b.centerX(), b.bottom - 28, 23, cor, cond, Paint.Align.CENTER);
        }
        p.setColor(CARTAO); k.drawRoundRect(VOLUME, 14, 14, p);
        int v = temVolume() ? vol() : 0;
        texto(k, "Volume", VOLUME.left + 22, VOLUME.top + 44, 24, FRACO, cond, Paint.Align.LEFT);
        texto(k, temVolume() ? v + "%" : "–", VOLUME.right - 22, VOLUME.top + 62, 52, mudo() ? FRACO : TEXTO, fina, Paint.Align.RIGHT);
        float a = VOLUME.left + 20, b = VOLUME.right - 20, y = VOLUME.top + 100;
        p.setColor(APAGADO); ret.set(a, y, b, y + 100); k.drawRoundRect(ret, 14, 14, p);
        if (v > 0) { p.setColor(mudo() ? 0xFF4A5563 : CPU); ret.set(a, y, a + Math.max(28, (b - a) * v / 100f), y + 100); k.drawRoundRect(ret, 14, 14, p); }
    }

    // ------------------------------------------------------------------ tela 4: relógio
    private void relogio(Canvas k, Dados x) {
        Date a = new Date();
        texto(k, x != null ? x.hora : hora.format(a), L / 2f, 330, 340, TEXTO, fina, Paint.Align.CENTER);
        texto(k, x != null ? x.data : dia.format(a), L / 2f, 410, 36, FRACO, cond, Paint.Align.CENTER);
        if (clima != null && Math.abs(System.currentTimeMillis() - clima.quando) < 5400000L) {
            String c = num(clima.t, 0) + "°  " + Clima.nome(clima.cod);
            texto(k, c, L / 2f + 24, 460, 32, TEXTO, cond, Paint.Align.CENTER);
            Clima.icone(k, clima.cod, clima.dia, L / 2f - p.measureText(c) / 2 - 10, 450, .42f, FUNDO);
        }
        if (x == null) return;
        texto(k, "CPU " + num(x.cpuT, 0) + "°", L / 2f - 24, 528, 34, CPU, cond, Paint.Align.RIGHT);
        texto(k, "GPU " + num(x.gpuT, 0) + "°", L / 2f + 24, 528, 34, GPU, cond, Paint.Align.LEFT);
    }

    // ------------------------------------------------------------------ tela 5: clima
    private void clima(Canvas k) {
        Clima c = clima;
        if (c == null) {
            texto(k, "Sem previsão ainda", L / 2f, 250, 38, TEXTO, cond, Paint.Align.CENTER);
            texto(k, "No PC, clique com o botão direito no ícone do Monitor de desempenho", L / 2f, 308, 24, FRACO, cond, Paint.Align.CENTER);
            texto(k, "e escolha “Cidade do clima…”.", L / 2f, 342, 24, FRACO, cond, Paint.Align.CENTER);
            return;
        }
        cartao(k, 16, 16, 420, 576, null);
        textoAte(k, c.cidade, 218, 58, 28, TEXTO, 370);
        Clima.icone(k, c.cod, c.dia, 112, 172, 1.55f, CARTAO);
        texto(k, num(c.t, 0) + "°", 296, 210, 118, TEXTO, fina, Paint.Align.CENTER);
        textoAte(k, Clima.nome(c.cod), 218, 290, 30, TEXTO, 370);
        String[] n = {"Sensação", "Umidade", "Vento", "Sol"};
        String[] v = {num(c.sens, 0) + "°", num(c.umid, 0) + "%", num(c.vento, 0) + " km/h", c.nasce + " às " + c.poe};
        for (int i = 0; i < 4; i++) {
            float y = 350 + i * 44;
            texto(k, n[i], 40, y, 23, FRACO, cond, Paint.Align.LEFT);
            texto(k, v[i], 396, y, 27, TEXTO, cond, Paint.Align.RIGHT);
        }
        long min = (System.currentTimeMillis() - c.quando) / 60000;
        boolean velho = min > 90 || min < -90;
        texto(k, (velho ? "Desatualizado, de " : "Atualizado às ") + c.em + " · Open-Meteo", 218, 552, 18, velho ? 0xFFFFB74D : FRACO, cond, Paint.Align.CENTER);

        cartao(k, 436, 16, 1008, 288, "Próximas horas");
        for (int i = 0; i < c.horas.length; i++) {
            Clima.Hora o = c.horas[i];
            float x = 474 + i * 71;
            texto(k, o.h, x, 92, 21, FRACO, cond, Paint.Align.CENTER);
            Clima.icone(k, o.cod, o.dia, x, 138, .52f, CARTAO);
            texto(k, num(o.t, 0) + "°", x + 3, 212, 30, TEXTO, cond, Paint.Align.CENTER);
            chuva(k, o.chuva, x, 256);
        }
        cartao(k, 436, 304, 1008, 576, null);
        for (int i = 0; i < c.dias.length; i++) {
            Clima.Dia o = c.dias[i];
            float x = 494 + i * 114;
            texto(k, o.nome, x, 344, 24, i == 0 ? TEXTO : FRACO, cond, Paint.Align.CENTER);
            Clima.icone(k, o.cod, true, x, 400, .72f, CARTAO);
            texto(k, num(o.max, 0) + "°", x + 4, 484, 34, TEXTO, cond, Paint.Align.CENTER);
            texto(k, num(o.min, 0) + "°", x + 4, 518, 25, FRACO, cond, Paint.Align.CENTER);
            chuva(k, o.chuva, x, 554);
        }
    }

    private void chuva(Canvas k, float v, float x, float y) {
        texto(k, num(v, 0) + "%", x, y, 20, v >= 30 ? CPU : 0xFF667382, cond, Paint.Align.CENTER);
    }

    // ------------------------------------------------------------------ tela 6: ajustes
    private static final String[] TELAS = {"Painel", "Detalhes", "Controles", "Relógio", "Clima"};
    private static final int[] TEMPOS = {10, 15, 30, 60, 120, 300, 600};
    private static final RectF MENOS = new RectF(660, 392, 740, 452), MAIS = new RectF(910, 392, 990, 452);
    private static RectF chip(int i) { float x = 34 + i * 194; return new RectF(x, 464, x + 180, 524); }

    private void ajustes(Canvas k) {
        opcao(k, 0, "Manter a tela ligada", manterLigada ? "A tela nunca apaga sozinha, mesmo com o PC desligado." : "Apaga quando o PC desliga e acende quando ele volta.", manterLigada);
        opcao(k, 1, "Escurecer à noite", "Das 23h às 7h. Um toque clareia por 30 segundos.", noite);
        opcao(k, 2, "Alerta de temperatura", "A borda pisca em vermelho. Os limites ficam no Monitor, no PC.", alertas);
        cartao(k, 16, 298, 1008, 538, null);
        linhaOpcao(k, 298, "Trocar de tela sozinho", "Toque nas telas que devem entrar no rodízio.", rodizio);
        int cor = rodizio ? TEXTO : FRACO;
        texto(k, "Tempo em cada tela", 34, 430, 23, cor, cond, Paint.Align.LEFT);
        p.setColor(APAGADO); k.drawRoundRect(MENOS, 10, 10, p); k.drawRoundRect(MAIS, 10, 10, p);
        texto(k, "–", MENOS.centerX(), 433, 34, cor, cond, Paint.Align.CENTER); texto(k, "+", MAIS.centerX(), 433, 34, cor, cond, Paint.Align.CENTER);
        texto(k, tempo < 60 ? tempo + " segundos" : tempo == 60 ? "1 minuto" : tempo / 60 + " minutos", (MENOS.right + MAIS.left) / 2, 430, 25, cor, cond, Paint.Align.CENTER);
        for (int i = 0; i < TELAS.length; i++) {
            RectF b = chip(i);
            boolean on = (telas >> i & 1) == 1;
            p.setColor(on ? rodizio ? 0xFF2F8FC4 : 0xFF35506A : APAGADO); k.drawRoundRect(b, 10, 10, p);
            texto(k, TELAS[i], b.centerX(), b.centerY() + 8, 23, on ? 0xFFFFFFFF : FRACO, cond, Paint.Align.CENTER);
        }
        boolean con = temDados() && !demo;
        texto(k, (ip == null ? "Sem rede" : "Este tablet: " + ip) + "  ·  " + (demo ? "demonstração" : con ? "PC conectado" : "sem o PC") + "  ·  "
            + (controle.temChave() ? "botões pareados" : "botões não pareados") + "  ·  versão " + VERSAO, L / 2f, 569, 19, FRACO, cond, Paint.Align.CENTER);
    }
    static String VERSAO = "";

    private void toqueAjustes(float x, float y) {
        int i = (int) ((y - 16) / 94);
        if (y >= 16 && y < 298) { if (i == 0) manterLigada = !manterLigada; else if (i == 1) noite = !noite; else alertas = !alertas; }
        else if (y >= 298 && y < 384) rodizio = !rodizio;
        else if (y >= 384 && y < 458) {
            int q = 0;
            while (q < TEMPOS.length - 1 && TEMPOS[q] < tempo) q++;
            if (x >= 640 && x < 780) q--; else if (x >= 870) q++; else return;
            tempo = TEMPOS[Math.max(0, Math.min(TEMPOS.length - 1, q))];
        } else if (y >= 458 && y < 532) {
            for (int c = 0; c < TELAS.length; c++) if (chip(c).contains(x, y)) telas ^= 1 << c;
        } else return;
        prefs.edit().putBoolean("manterLigada", manterLigada).putBoolean("noite", noite).putBoolean("alertas", alertas)
            .putBoolean("rodizio", rodizio).putInt("tempo", tempo).putInt("telas", telas).apply();
        if (aoMudar != null) aoMudar.run();
    }

    private void opcao(Canvas k, int i, String nome, String sobre, boolean on) {
        float y = 16 + i * 94;
        cartao(k, 16, y, 1008, y + 84, null);
        linhaOpcao(k, y, nome, sobre, on);
    }

    private void linhaOpcao(Canvas k, float y, String nome, String sobre, boolean on) {
        texto(k, nome, 34, y + 37, 26, TEXTO, cond, Paint.Align.LEFT);
        texto(k, sobre, 34, y + 67, 20, FRACO, cond, Paint.Align.LEFT);
        p.setColor(on ? 0xFF2F8FC4 : 0xFF3A4553); ret.set(904, y + 20, 986, y + 64); k.drawRoundRect(ret, 22, 22, p);
        p.setColor(0xFFFFFFFF); k.drawCircle(on ? 964 : 926, y + 42, 17, p);
    }

    // ------------------------------------------------------------------ rodízio
    /** Tela sem nada para mostrar fica fora: sem o PC, sem pareamento ou sem previsão. */
    private boolean util(int i) {
        if ((telas >> i & 1) == 0) return false;
        return i == 1 ? temDados() : i == 2 ? podeControlar() : i != 4 || clima != null;
    }

    private void rodizio(long t) {
        if (!rodizio || tocando || troca >= 0 || alertando() || controle.codigo() != null) { if (troca < 0) paginaEm = Math.max(paginaEm, t - tempo * 1000L + 3000); return; }
        // depois de um toque espera pelo menos 30 s, para não tirar a tela de quem está usando
        if (t - paginaEm < tempo * 1000L || t - toqueEm < Math.max(30, tempo) * 1000L) return;
        for (int q = 1; q <= TELAS.length; q++) {
            int i = pagina >= TELAS.length ? q - 1 : (pagina + q) % TELAS.length;
            if (i < TELAS.length && util(i)) { if (i != pagina) { troca = i; trocaEm = t; } else paginaEm = t; return; }
        }
        paginaEm = t;
    }

    private void mostrador(Canvas k, float cx, float uso, float temp, boolean tem, float grau, float clock, float watt, String nome, Bitmap halo, String rotulo, int cor) {
        p.setColor(Color.argb(Math.round(40 + 1.9f * uso), 0, 0, 0));
        ret.set(cx - 135, CY - 135, cx + 135, CY + 135);
        k.drawBitmap(halo, null, ret, p);
        segmentos(k, cx, uso / 100, (temp - 20) / 80, false);
        texto(k, tem ? String.valueOf(Math.round(uso)) : "–", cx, CY + 22, 92, TEXTO, fina, Paint.Align.CENTER);
        texto(k, rotulo + " %", cx, CY - 62, 20, cor, cond, Paint.Align.CENTER);
        texto(k, Float.isNaN(grau) ? "–" : Math.round(grau) + "°", cx + 4, CY + 72, 40, Float.isNaN(grau) ? FRACO : calor(grau), cond, Paint.Align.CENTER);
        String l = (Float.isNaN(clock) ? "" : num(clock / 1000, 2) + " GHz") + (Float.isNaN(watt) ? "" : (Float.isNaN(clock) ? "" : "    ") + Math.round(watt) + " W");
        texto(k, l, cx, CY + 142, 24, TEXTO, cond, Paint.Align.CENTER);
        textoAte(k, nome, cx, CY + 176, 18, FRACO, 300);
    }

    private void centro(Canvas k, Dados x) {
        float cx = L / 2f;
        if (x == null) {
            Date a = new Date();
            texto(k, hora.format(a), cx, 128, 104, TEXTO, fina, Paint.Align.CENTER);
            texto(k, dia.format(a), cx, 164, 20, FRACO, cond, Paint.Align.CENTER);
            texto(k, "Esperando o PC", cx, 212, 24, TEXTO, cond, Paint.Align.CENTER);
            texto(k, ip == null ? "Tablet sem rede. Ligue o Wi-Fi." : "Este tablet: " + ip, cx, 242, 20, FRACO, cond, Paint.Align.CENTER);
            p.setColor(APAGADO); k.drawRoundRect(BOTAO, 10, 10, p);
            texto(k, "Ver demonstração", cx, BOTAO.centerY() + 7, 21, TEXTO, cond, Paint.Align.CENTER);
            return;
        }
        if (vJogo < .98f) {
            float a = 1 - vJogo;
            texto(k, x.hora, cx, 142, 112, alfa(TEXTO, a), fina, Paint.Align.CENTER);
            texto(k, x.data, cx, 184, 21, alfa(FRACO, a), cond, Paint.Align.CENTER);
        }
        if (vJogo > .02f) {
            texto(k, num(x.fps, 0), cx, 142, 132, alfa(FPS, vJogo), fina, Paint.Align.CENTER);
            texto(k, "FPS" + (Float.isNaN(x.ft) ? "" : "    " + num(x.ft, 1) + " ms"), cx, 178, 24, alfa(TEXTO, vJogo), cond, Paint.Align.CENTER);
            textoAte(k, x.app + (x.app.length() > 0 ? "  ·  " : "") + x.hora, cx, 210, 19, alfa(FRACO, vJogo), 290);
        }
        barra(k, 258, "RAM", x.ram, x.ramMax, vRam, RAM);
        barra(k, 316, "VRAM", x.vram, x.vramMax, vVram, GPU);
    }

    private void barra(Canvas k, float y, String rotulo, float v, float max, float f, int cor) {
        float x1 = 378, x2 = 646;
        texto(k, rotulo, x1, y, 20, cor, cond, Paint.Align.LEFT);
        texto(k, num(v, 1) + (max > 0 ? " / " + num(max, 0) : "") + " GB", x2, y, 20, TEXTO, cond, Paint.Align.RIGHT);
        p.setColor(APAGADO); ret.set(x1, y + 10, x2, y + 20); k.drawRoundRect(ret, 5, 5, p);
        if (f > .01f) { p.setColor(cor); ret.set(x1, y + 10, x1 + Math.max(10, (x2 - x1) * Math.min(1, f)), y + 20); k.drawRoundRect(ret, 5, 5, p); }
    }

    private void baixo(Canvas k, Dados x, long t) {
        boolean jogo = x != null && jogando();
        titulo(k, 0, "Uso", x == null ? null : num(x.cpu, 0) + "%", CPU, x == null ? null : num(x.gpu, 0) + "%", GPU);
        titulo(k, 1, "Temperatura", x == null ? null : num(x.cpuT, 0) + "°", CPU, x == null ? null : num(x.gpuT, 0) + "°", GPU);
        if (jogo) titulo(k, 2, "FPS, até " + num(graficos[2].topo, 0), num(x.fps, 0), FPS, null, 0);
        else titulo(k, 2, "Rede MB/s", x == null ? null : "↓" + num(x.down, 1), REDE, x == null ? null : "↑" + num(x.up, 1), REDE2);
        if (x != null) for (int i = 0; i < 3; i++) {
            Grafico g = graficos[i];
            float l = GX[i] + 12, c = GY + GT, w = GW - 24, a = GH - GT - GB, total = w * HIST / (HIST - 1f);
            float f = Math.min(1, (t - g.desde) / (float) x.dt);
            k.save();
            k.clipRect(l, c, l + w, c + a);
            ret.set(l - f * (total - w), c, l - f * (total - w) + total, c + a);
            k.drawBitmap(g.frente, null, ret, p2);
            k.restore();
        }
        titulo(k, 3, vTh.length > 0 ? vTh.length + " threads" : "Threads", null, 0, null, 0);
        if (vTh.length == 0) return;
        float l = GX[3] + 12, w = GW - 24, c = GY + GT + 4, a = GH - GT - GB - 4, passo = w / vTh.length, vao = passo > 5 ? 2 : passo * .25f;
        for (int i = 0; i < vTh.length; i++) {
            float f = Math.max(0, Math.min(1, vTh[i] / 100)), b = l + i * passo;
            p.setColor(APAGADO); k.drawRect(b, c, b + passo - vao, c + a, p);
            p.setColor(mistura(0xFF2477A6, 0xFFA5E4FF, f)); k.drawRect(b, c + a * (1 - f), b + passo - vao, c + a, p);
        }
    }
    private final Paint p2 = new Paint(Paint.FILTER_BITMAP_FLAG);

    private void titulo(Canvas k, int i, String s, String v1, int c1, String v2, int c2) {
        float y = GY + 27, dir = GX[i] + GW - 14;
        texto(k, s, GX[i] + 14, y, 18, FRACO, cond, Paint.Align.LEFT);
        if (v2 != null) { texto(k, v2, dir, y, 20, c2, cond, Paint.Align.RIGHT); dir -= p.measureText(v2) + 12; }
        if (v1 != null) texto(k, v1, dir, y, 20, c1, cond, Paint.Align.RIGHT);
    }
}
