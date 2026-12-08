package br.painel.carro;

import android.content.Context;
import android.content.SharedPreferences;
import android.media.AudioAttributes;
import android.media.AudioFocusRequest;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;
import android.os.Handler;
import android.os.Looper;

import java.util.HashMap;
import java.util.Map;
import java.util.Random;

/**
 * Sons do painel tocados pelo Android, com pedido de foco de áudio.
 * Nas multimídias chinesas é o pedido de foco que faz a central abrir o canal do
 * Android no amplificador (e abaixar o rádio), como faz a voz do GPS.
 */
class Sons {
    private static final int TAXA = 44100;
    private final AudioManager am;
    private final SharedPreferences pref;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final Map<String, short[]> pcm = new HashMap<>();
    private AudioFocusRequest foco;
    private final Runnable soltar = new Runnable() { @Override public void run() { soltarFoco(); } };
    private AudioTrack portadora;          // sinal quase mudo que mantém o amplificador ligado
    private AudioFocusRequest focoMidia;


    Sons(Context c) {
        am = (AudioManager) c.getSystemService(Context.AUDIO_SERVICE);
        pref = c.getSharedPreferences("som", Context.MODE_PRIVATE);
        gerar();
    }

    String saida() { return pref.getString("saida", "nav"); }

    void definirSaida(String s) { soltarFoco(); pref.edit().putString("saida", s).apply(); }

    /** "nao", "silencio" (toca um sinal inaudível como mídia) ou "midia" (o mesmo, e pede o áudio como player de música). */
    String manter() { return pref.getString("manter", "nao"); }

    void definirManter(String m) { pref.edit().putString("manter", m).apply(); pararCanal(); iniciarCanal(); }

    /** Chamado quando o painel aparece na tela. */
    void iniciarCanal() {
        String m = manter();
        if ("nao".equals(m) || portadora != null) return;
        AudioAttributes at = new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
                .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build();
        if ("midia".equals(m)) {
            focoMidia = new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN).setAudioAttributes(at).build();
            am.requestAudioFocus(focoMidia);
        }
        // 1 s de ruído de ±2 em 32000 (cerca de -84 dB), em laço: não se ouve, mas não é zero,
        // então o amplificador não entra no corte automático por silêncio
        short[] quase = new short[TAXA];
        Random r = new Random(3);
        for (int i = 0; i < quase.length; i++) quase[i] = (short) (r.nextInt(5) - 2);
        try {
            portadora = new AudioTrack.Builder().setAudioAttributes(at)
                    .setAudioFormat(new AudioFormat.Builder().setSampleRate(TAXA)
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
                    .setTransferMode(AudioTrack.MODE_STATIC).setBufferSizeInBytes(quase.length * 2).build();
            portadora.write(quase, 0, quase.length);
            portadora.setLoopPoints(0, quase.length, -1);
            portadora.play();
        } catch (Exception e) { portadora = null; }
    }

    /** Chamado quando o painel sai da tela. */
    void pararCanal() {
        if (portadora != null) { try { portadora.stop(); } catch (Exception ignored) { } portadora.release(); portadora = null; }
        if (focoMidia != null) { am.abandonAudioFocusRequest(focoMidia); focoMidia = null; }
    }

    private int uso() {
        switch (saida()) {
            case "midia": return AudioAttributes.USAGE_MEDIA;
            case "alarme": return AudioAttributes.USAGE_ALARM;
            case "notif": return AudioAttributes.USAGE_NOTIFICATION;
            case "sistema": return AudioAttributes.USAGE_ASSISTANCE_SONIFICATION;
            case "chamada": return AudioAttributes.USAGE_VOICE_COMMUNICATION;
            default: return AudioAttributes.USAGE_ASSISTANCE_NAVIGATION_GUIDANCE;
        }
    }

    private AudioAttributes atributos() {
        return new AudioAttributes.Builder().setUsage(uso())
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build();
    }

    /** Toca um som pelo nome; o foco fica preso 2 s depois do último, para a seta não ficar abrindo e fechando o canal. */
    void tocar(String nome, float volume) {
        final short[] dados = pcm.get(nome);
        if (dados == null) return;
        pegarFoco();
        ui.removeCallbacks(soltar);
        ui.postDelayed(soltar, 2000 + dados.length * 1000L / TAXA);
        try {
            final AudioTrack t = new AudioTrack.Builder()
                    .setAudioAttributes(atributos())
                    .setAudioFormat(new AudioFormat.Builder().setSampleRate(TAXA)
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
                    .setTransferMode(AudioTrack.MODE_STATIC)
                    .setBufferSizeInBytes(dados.length * 2)
                    .build();
            t.write(dados, 0, dados.length);
            t.setVolume(Math.max(0f, Math.min(1f, volume)));
            t.play();
            ui.postDelayed(new Runnable() { @Override public void run() {
                try { t.stop(); } catch (Exception ignored) { }
                t.release();
            } }, dados.length * 1000L / TAXA + 300);
        } catch (Exception ignored) { }
    }

    private void pegarFoco() {
        if (foco != null) return;
        foco = new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
                .setAudioAttributes(atributos()).build();
        am.requestAudioFocus(foco);
    }

    private void soltarFoco() {
        if (foco == null) return;
        am.abandonAudioFocusRequest(foco);
        foco = null;
    }

    // ---------- síntese: mesmas receitas da página (RECEITAS em painel/index.html) ----------
    // nota = {Hz, início s, duração s, volume, subida s}
    private static final float[][][] RECEITAS = {
        {{1250, 0, 0.045f, 0.35f, 0.002f}, {625, 0, 0.06f, 0.25f, 0.002f}},
        {{950, 0, 0.045f, 0.30f, 0.002f}, {475, 0, 0.07f, 0.25f, 0.002f}},
        {{880, 0, 0.09f, 0.20f, 0.006f}},
        {{740, 0, 0.09f, 0.18f, 0.006f}},
        {{880, 0, 1.3f, 0.30f, 0.012f}, {659.3f, 0.32f, 1.6f, 0.30f, 0.012f}},
        {{1046.5f, 0, 0.55f, 0.28f, 0.008f}, {1046.5f, 0.3f, 0.55f, 0.28f, 0.008f}, {1046.5f, 0.6f, 0.7f, 0.28f, 0.008f}},
        {{1318.5f, 0, 0.35f, 0.22f, 0.006f}},
    };
    private static final String[] NOMES = {"seta1", "seta0", "suave1", "suave0", "aviso", "urgente", "lembrete"};
    private static final float[][] HARM = {{1, 1}, {2, 0.2f}, {3, 0.05f}};

    private void gerar() {
        for (int k = 0; k < NOMES.length; k++) {
            float fim = 0;
            for (float[] n : RECEITAS[k]) fim = Math.max(fim, n[1] + n[2]);
            float[] b = new float[(int) (TAXA * (fim + 0.05f))];
            for (float[] n : RECEITAS[k]) tom(b, n[0], n[1], n[2], n[3], n[4]);
            short[] s = new short[b.length];
            for (int i = 0; i < b.length; i++) s[i] = (short) (Math.max(-1f, Math.min(1f, b[i])) * 32000);
            pcm.put(NOMES[k], s);
        }
    }

    /** Subida linear curta, queda exponencial até -80 dB; seno com 2º e 3º harmônicos fracos. */
    private static void tom(float[] b, float freq, float ini, float dur, float vol, float sobe) {
        int i0 = (int) (ini * TAXA), n = (int) (dur * TAXA), a = Math.max(1, (int) (sobe * TAXA));
        double k = Math.log(0.0001 / vol) / Math.max(1, n - a);
        for (int i = 0; i < n && i0 + i < b.length; i++) {
            double g = i < a ? vol * i / (double) a : vol * Math.exp(k * (i - a)), s = 0;
            for (float[] h : HARM) s += h[1] * Math.sin(2 * Math.PI * freq * h[0] * i / TAXA);
            b[i0 + i] += (float) (s * g);
        }
    }
}
