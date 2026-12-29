package br.painelpc.app;

import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** Previsão que o PC mandou e os ícones do tempo, desenhados com formas simples. */
final class Clima {
    static final class Hora { String h; float t, chuva; int cod; boolean dia; }
    static final class Dia { String nome; float max, min, chuva; int cod; }

    String cidade, nasce, poe, em;
    float t, sens, umid, vento;
    int cod;
    boolean dia;
    long quando;
    Hora[] horas;
    Dia[] dias;

    static Clima ler(String s, long quando) throws JSONException {
        JSONObject j = new JSONObject(s);
        Clima c = new Clima();
        c.quando = quando;
        c.cidade = curto(j.getString("cidade")); c.nasce = curto(j.optString("nasce")); c.poe = curto(j.optString("poe")); c.em = curto(j.optString("em"));
        c.t = n(j.opt("t")); c.sens = n(j.opt("sens")); c.umid = n(j.opt("umid")); c.vento = n(j.opt("vento"));
        c.cod = j.optInt("cod", -1); c.dia = j.optInt("dia", 1) == 1;
        JSONArray h = j.getJSONArray("horas"), d = j.getJSONArray("dias");
        c.horas = new Hora[Math.min(8, h.length())];
        for (int i = 0; i < c.horas.length; i++) {
            JSONArray x = h.getJSONArray(i); Hora o = c.horas[i] = new Hora();
            o.h = curto(x.optString(0)); o.t = n(x.opt(1)); o.chuva = n(x.opt(2)); o.cod = x.optInt(3, -1); o.dia = x.optInt(4, 1) == 1;
        }
        c.dias = new Dia[Math.min(5, d.length())];
        for (int i = 0; i < c.dias.length; i++) {
            JSONArray x = d.getJSONArray(i); Dia o = c.dias[i] = new Dia();
            o.nome = curto(x.optString(0)); o.cod = x.optInt(1, -1); o.max = n(x.opt(2)); o.min = n(x.opt(3)); o.chuva = n(x.opt(4));
        }
        return c;
    }

    private static float n(Object o) { return o instanceof Number ? ((Number) o).floatValue() : Float.NaN; }
    private static String curto(String s) { return s.length() > 40 ? s.substring(0, 39) + "…" : s; }

    /** Códigos da OMM usados pelo Open-Meteo. */
    static String nome(int c) {
        switch (c) {
            case 0: return "Céu limpo";
            case 1: return "Poucas nuvens";
            case 2: return "Parcialmente nublado";
            case 3: return "Nublado";
            case 45: case 48: return "Neblina";
            case 51: case 53: case 55: return "Garoa";
            case 56: case 57: case 66: case 67: return "Chuva congelante";
            case 61: return "Chuva fraca";
            case 63: return "Chuva";
            case 65: return "Chuva forte";
            case 71: case 73: case 75: case 77: case 85: case 86: return "Neve";
            case 80: case 81: return "Pancadas de chuva";
            case 82: return "Pancadas fortes";
            case 95: return "Trovoada";
            case 96: case 99: return "Trovoada com granizo";
            default: return "";
        }
    }

    private static final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
    private static final RectF r = new RectF();
    private static final Path raio = new Path();
    static {
        raio.moveTo(6, 16); raio.lineTo(-12, 38); raio.lineTo(-1, 38); raio.lineTo(-7, 56); raio.lineTo(14, 31); raio.lineTo(3, 31); raio.lineTo(10, 16); raio.close();
    }

    /** Ícone de 100x100 centrado em x,y, na escala e. fundo é a cor de trás, para recortar a lua. */
    static void icone(Canvas k, int cod, boolean dia, float x, float y, float e, int fundo) {
        k.save();
        k.translate(x, y); k.scale(e, e);
        boolean nuvem = cod >= 2, sol = cod <= 2 || cod >= 80 && cod <= 82;
        if (sol) {
            float f = nuvem ? .72f : 1, sx = nuvem ? 20 : 0, sy = nuvem ? -20 : 0;
            if (dia) {
                p.setColor(0xFFFFC93D);
                k.drawCircle(sx, sy, 24 * f, p);
                p.setStrokeWidth(6 * f); p.setStrokeCap(Paint.Cap.ROUND);
                for (int i = 0; i < 8; i++) {
                    double a = Math.PI * i / 4;
                    float co = (float) Math.cos(a) * f, se = (float) Math.sin(a) * f;
                    k.drawLine(sx + co * 34, sy + se * 34, sx + co * 45, sy + se * 45, p);
                }
            } else {
                p.setColor(0xFFDCE6F2); k.drawCircle(sx, sy, 32 * f, p);
                p.setColor(fundo); k.drawCircle(sx + 15 * f, sy - 11 * f, 27 * f, p);
            }
        }
        if (nuvem) {
            boolean agua = cod >= 51;
            float cy = agua ? -8 : 6;
            p.setColor(cod == 2 || cod >= 80 && cod <= 82 ? 0xFFC9D4E0 : cod >= 95 ? 0xFF7E8C9C : 0xFFA3B1C0);
            k.drawCircle(-22, cy + 4, 17, p); k.drawCircle(0, cy - 9, 24, p); k.drawCircle(25, cy + 3, 18, p);
            r.set(-39, cy + 2, 43, cy + 21); k.drawRoundRect(r, 9, 9, p);
            p.setStrokeWidth(5); p.setStrokeCap(Paint.Cap.ROUND);
            if (cod == 45 || cod == 48) { p.setColor(0xFF7E8C9C); k.drawLine(-34, 36, 30, 36, p); k.drawLine(-22, 47, 40, 47, p); }
            else if (cod >= 71 && cod <= 77 || cod == 85 || cod == 86) { p.setColor(0xFFF1F5F8); for (int i = -1; i <= 1; i++) { k.drawCircle(i * 22, 26, 4, p); k.drawCircle(i * 22 + 9, 41, 4, p); } }
            else if (agua) {
                p.setColor(0xFF4FC3F7);
                float c = cod < 60 ? 6 : 15;   // garoa: traço curto
                for (int i = -1; i <= 1; i++) if (cod < 95 || i != 0) k.drawLine(i * 22 + 4, 24, i * 22 + 4 - c * .4f, 24 + c, p);
                if (cod == 65 || cod == 82 || cod == 81 || cod == 63) for (int i = -1; i <= 1; i++) k.drawLine(i * 22 - 7, 40, i * 22 - 11, 50, p);
                if (cod >= 95) { p.setColor(0xFFFFC93D); k.drawPath(raio, p); }
            }
        }
        k.restore();
    }
}
