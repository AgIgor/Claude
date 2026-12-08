package br.painel.carro;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.location.Location;
import android.location.LocationListener;
import android.location.LocationManager;
import android.os.BatteryManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileReader;

/** Dados que a própria multimídia tem: velocidade do GPS e, se a central expuser, a tensão de alimentação. */
class Sensores {
    interface Saida { void js(String codigo); }

    static final int PEDIDO_GPS = 71;
    private final Activity act;
    private final Saida saida;
    private final LocationManager lm;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private boolean gpsQuerido, gpsLigado;
    private String fonteTensao = "";

    private final LocationListener ouvinte = new LocationListener() {
        @Override public void onLocationChanged(Location l) {
            float kmh = l.hasSpeed() ? l.getSpeed() * 3.6f : 0f;
            if (kmh < 3) kmh = 0;                       // parado o GPS oscila uns km/h
            saida.js("window.Painel&&Painel.gps({vel:" + kmh + ",prec:" + (l.hasAccuracy() ? Math.round(l.getAccuracy()) : -1) + "})");
        }
        @Override public void onProviderEnabled(String p) { estadoGps("procurando satélites"); }
        @Override public void onProviderDisabled(String p) { estadoGps("GPS desligado na central"); }
        @Override public void onStatusChanged(String p, int s, Bundle b) { }
    };

    private final Runnable lerTensao = new Runnable() {
        @Override public void run() {
            if (fonteTensao.isEmpty()) return;
            double v = ler(fonteTensao);
            if (v > 0) saida.js("window.Painel&&Painel.tensaoMm(" + v + ")");
            ui.postDelayed(this, 2000);
        }
    };

    Sensores(Activity a, Saida s) {
        act = a; saida = s;
        lm = (LocationManager) a.getSystemService(Activity.LOCATION_SERVICE);
    }

    // ---------- GPS ----------
    void gps(boolean liga) {
        gpsQuerido = liga;
        if (!liga) { pararGps(); return; }
        if (act.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) != PackageManager.PERMISSION_GRANTED) {
            estadoGps("aguardando permissão de localização");
            act.requestPermissions(new String[]{Manifest.permission.ACCESS_FINE_LOCATION,
                    Manifest.permission.ACCESS_COARSE_LOCATION}, PEDIDO_GPS);
            return;
        }
        if (gpsLigado) return;
        try {
            lm.requestLocationUpdates(LocationManager.GPS_PROVIDER, 250, 0, ouvinte, Looper.getMainLooper());
            gpsLigado = true;
            estadoGps(lm.isProviderEnabled(LocationManager.GPS_PROVIDER) ? "procurando satélites" : "GPS desligado na central");
        } catch (Exception e) {
            estadoGps("sem GPS: " + e.getMessage());
        }
    }

    void permissaoRespondida() {
        if (!gpsQuerido) return;
        if (act.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED) gps(true);
        else estadoGps("permissão de localização negada");
    }

    private void pararGps() {
        if (!gpsLigado) return;
        try { lm.removeUpdates(ouvinte); } catch (Exception ignored) { }
        gpsLigado = false;
    }

    private void estadoGps(String t) {
        saida.js("window.Painel&&Painel.gpsEstado(" + JSONObject.quote(t) + ")");
    }

    // ---------- tensão ----------
    /** Lista o que a central expõe, com o valor lido agora, para o usuário escolher o que bate com a bateria. */
    String fontesTensao() {
        JSONArray lista = new JSONArray();
        try {
            double v = ler("android");
            if (v > 0) lista.put(new JSONObject().put("id", "android").put("nome", "Bateria do Android").put("v", v));
            File[] dirs = new File("/sys/class/power_supply").listFiles();
            if (dirs != null) for (File d : dirs) {
                for (String arq : new String[]{"voltage_now", "voltage_avg", "batt_vol", "input_voltage"}) {
                    String id = d.getPath() + "/" + arq;
                    double x = ler(id);
                    if (x > 0) lista.put(new JSONObject().put("id", id).put("nome", d.getName() + " " + arq).put("v", x));
                }
            }
        } catch (Exception ignored) { }
        return lista.toString();
    }

    void usarTensao(String id) {
        fonteTensao = id == null ? "" : id;
        ui.removeCallbacks(lerTensao);
        if (!fonteTensao.isEmpty()) ui.post(lerTensao);
    }

    /** Volta em volts, ou -1. Os arquivos do sistema vêm em µV ou mV, conforme a central. */
    private double ler(String id) {
        try {
            double bruto;
            if ("android".equals(id)) {
                Intent b = act.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
                bruto = b == null ? -1 : b.getIntExtra(BatteryManager.EXTRA_VOLTAGE, -1);
            } else {
                BufferedReader r = new BufferedReader(new FileReader(id));
                String l = r.readLine(); r.close();
                bruto = Double.parseDouble(l.trim());
            }
            if (bruto <= 0) return -1;
            double v = bruto > 100000 ? bruto / 1e6 : bruto > 100 ? bruto / 1000 : bruto;
            return Math.round(v * 100) / 100.0;
        } catch (Exception e) {
            return -1;
        }
    }

    void parar() { pararGps(); ui.removeCallbacks(lerTensao); }
}
