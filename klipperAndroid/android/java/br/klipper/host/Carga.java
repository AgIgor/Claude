package br.klipper.host;

import android.system.Os;
import android.system.OsConstants;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.nio.charset.StandardCharsets;

/**
 * Carga do host que o Mainsail mostra. O /proc/loadavg do Android conta o sistema
 * inteiro (fica em ~16 num celular de 8 núcleos, e o Mainsail mostra 100%).
 * Aqui a carga é só a do app: soma o tempo de CPU dos processos do app (o Android
 * só deixa o app ver os próprios em /proc) e grava num loadavg que o proot põe no lugar.
 */
final class Carga {
    private final File destino;
    private final long tick;
    private long ultimoTicks = -1, ultimoMs;
    private double m1, m5, m15;

    Carga(File destino) {
        this.destino = destino;
        long t = 100;
        try { t = Os.sysconf(OsConstants._SC_CLK_TCK); } catch (Exception ignored) { }
        tick = t > 0 ? t : 100;
    }

    /** Chamar a cada poucos segundos. */
    void medir() {
        long ticks = 0;
        int procs = 0;
        File[] lista = new File("/proc").listFiles();
        if (lista == null) return;
        for (File d : lista) {
            String n = d.getName();
            if (n.isEmpty() || !Character.isDigit(n.charAt(0))) continue;
            try {
                String s = ler(new File(d, "stat"));
                String[] f = s.substring(s.lastIndexOf(')') + 2).split(" ");
                ticks += Long.parseLong(f[11]) + Long.parseLong(f[12]);   // utime + stime
                procs++;
            } catch (Exception ignored) {
                // processo terminou no meio da leitura
            }
        }
        long agora = System.currentTimeMillis();
        if (ultimoTicks >= 0 && agora > ultimoMs) {
            double dt = (agora - ultimoMs) / 1000.0;
            // processos que terminaram somem da soma; nunca deixa a carga ficar negativa
            double nucleos = Math.max(0, (ticks - ultimoTicks) / (double) tick / dt);
            m1 = media(m1, nucleos, dt, 60);
            m5 = media(m5, nucleos, dt, 300);
            m15 = media(m15, nucleos, dt, 900);
            gravar(String.format(java.util.Locale.US, "%.2f %.2f %.2f 1/%d %d\n", m1, m5, m15, procs, 1));
        }
        ultimoTicks = ticks;
        ultimoMs = agora;
    }

    private static String ler(File f) throws java.io.IOException {
        byte[] b = new byte[1024];
        int n;
        try (FileInputStream in = new FileInputStream(f)) {
            n = in.read(b);
        }
        return new String(b, 0, Math.max(n, 0), StandardCharsets.US_ASCII);
    }

    private static double media(double anterior, double valor, double dt, double janela) {
        double a = Math.exp(-dt / janela);
        return anterior * a + valor * (1 - a);
    }

    private void gravar(String texto) {
        try {
            destino.getParentFile().mkdirs();
            try (FileOutputStream o = new FileOutputStream(destino)) {
                o.write(texto.getBytes(StandardCharsets.US_ASCII));
            }
        } catch (Exception ignored) {
        }
    }
}
