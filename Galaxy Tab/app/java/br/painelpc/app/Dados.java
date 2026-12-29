package br.painelpc.app;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** Uma amostra enviada pelo PC. Valor que o PC não tem vira NaN e aparece como traço. */
final class Dados {
    static final int MAX_THREADS = 128;
    float cpu, cpuT, cpuC, cpuW, gpu, gpuT, gpuC, gpuW, ram, ramMax, vram, vramMax, down, up, fps, ft, leit, escr, cpuA, gpuA;
    int vol = -1, mic = -1;
    boolean mudo;
    /** Só vem quando a previsão muda. */
    String climaJson;
    Clima clima;
    String kid = "", desafio = "";
    /** Nome e valor; em discos, nome, usado e total em GB. */
    Item[] temps = {}, fans = {}, discos = {};

    static final class Item { String nome; float v, max; }
    String cpuNome = "CPU", gpuNome = "GPU", app = "", hora = "", data = "";
    float[] th = new float[0];
    int dt = 500;
    /** Só na primeira mensagem de cada conexão: o passado, do mais antigo para o mais novo. */
    float[][] hist;

    static final String[] SERIES = {"cpu", "gpu", "cpuT", "gpuT", "down", "up", "fps"};

    float serie(int i) {
        switch (i) {
            case 0: return cpu;
            case 1: return gpu;
            case 2: return cpuT;
            case 3: return gpuT;
            case 4: return down;
            case 5: return up;
            default: return fps;
        }
    }

    static Dados ler(String linha) throws JSONException {
        JSONObject j = new JSONObject(linha);
        if (j.getInt("v") != 1) throw new JSONException("versão");
        Dados d = new Dados();
        d.cpu = n(j, "cpu"); d.cpuT = n(j, "cpuT"); d.cpuC = n(j, "cpuC"); d.cpuW = n(j, "cpuW");
        d.gpu = n(j, "gpu"); d.gpuT = n(j, "gpuT"); d.gpuC = n(j, "gpuC"); d.gpuW = n(j, "gpuW");
        d.ram = n(j, "ram"); d.ramMax = n(j, "ramMax"); d.vram = n(j, "vram"); d.vramMax = n(j, "vramMax");
        d.down = n(j, "down"); d.up = n(j, "up"); d.fps = n(j, "fps"); d.ft = n(j, "ft");
        d.leit = n(j, "leit"); d.escr = n(j, "escr"); d.cpuA = n(j, "cpuA"); d.gpuA = n(j, "gpuA");
        d.vol = Math.min(100, j.optInt("vol", -1)); d.mic = j.optInt("mic", -1); d.mudo = j.optInt("mudo") == 1;
        d.kid = t(j, "kid", ""); d.desafio = t(j, "desafio", "");
        JSONObject c = j.optJSONObject("clima");
        if (c != null) try { d.climaJson = c.toString(); d.clima = Clima.ler(d.climaJson, System.currentTimeMillis()); } catch (JSONException e) { d.climaJson = null; }
        d.temps = itens(j.optJSONArray("temps")); d.fans = itens(j.optJSONArray("fans")); d.discos = itens(j.optJSONArray("discos"));
        d.cpuNome = t(j, "cpuNome", "CPU"); d.gpuNome = t(j, "gpuNome", "GPU");
        d.app = t(j, "app", ""); d.hora = t(j, "hora", ""); d.data = t(j, "data", "");
        d.dt = Math.max(100, Math.min(10000, j.optInt("dt", 500)));
        d.th = lista(j.optJSONArray("th"), MAX_THREADS);
        JSONObject h = j.optJSONObject("hist");
        if (h != null) {
            d.hist = new float[SERIES.length][];
            for (int i = 0; i < SERIES.length; i++) d.hist[i] = lista(h.optJSONArray(SERIES[i]), PainelView.HIST);
        }
        return d;
    }

    private static Item[] itens(JSONArray a) {
        Item[] r = new Item[a == null ? 0 : Math.min(9, a.length())];
        for (int i = 0; i < r.length; i++) {
            JSONArray x = a.optJSONArray(i);
            r[i] = new Item();
            r[i].nome = x == null ? "" : x.optString(0, "");
            if (r[i].nome.length() > 40) r[i].nome = r[i].nome.substring(0, 40);
            r[i].v = x == null ? Float.NaN : (float) x.optDouble(1, Double.NaN);
            r[i].max = x == null ? Float.NaN : (float) x.optDouble(2, Double.NaN);
        }
        return r;
    }

    private static float n(JSONObject j, String k) {
        double v = j.optDouble(k, Double.NaN);
        return Double.isInfinite(v) ? Float.NaN : (float) v;
    }

    private static String t(JSONObject j, String k, String padrao) {
        String s = j.optString(k, padrao);
        return s.length() > 40 ? s.substring(0, 39) + "…" : s;
    }

    private static float[] lista(JSONArray a, int max) {
        float[] r = new float[a == null ? 0 : Math.min(max, a.length())];
        for (int i = 0; i < r.length; i++) r[i] = (float) a.optDouble(i, Double.NaN);
        return r;
    }
}
