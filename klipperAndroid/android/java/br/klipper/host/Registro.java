package br.klipper.host;

import java.io.File;
import java.io.FileWriter;
import java.text.SimpleDateFormat;
import java.util.ArrayDeque;
import java.util.Date;
import java.util.Locale;

/** Log do app: últimas linhas na memória para a tela, tudo em files/app.log. */
final class Registro {
    private static final int MAX = 400;
    private static final ArrayDeque<String> linhas = new ArrayDeque<>();
    private static File arquivo;
    private static long versao;
    private static final SimpleDateFormat hora = new SimpleDateFormat("HH:mm:ss", Locale.US);

    private Registro() { }

    static synchronized void arquivo(File f) {
        arquivo = f;
        if (f.length() > 4_000_000) f.delete();
    }

    static synchronized void add(String linha) {
        String l = hora.format(new Date()) + " " + linha;
        linhas.addLast(l);
        while (linhas.size() > MAX) linhas.removeFirst();
        versao++;
        if (arquivo != null) {
            try (FileWriter w = new FileWriter(arquivo, true)) {
                w.write(l);
                w.write('\n');
            } catch (Exception ignored) {
            }
        }
    }

    static synchronized long versao() {
        return versao;
    }

    static synchronized String texto() {
        StringBuilder sb = new StringBuilder();
        for (String l : linhas) sb.append(l).append('\n');
        return sb.toString();
    }
}
