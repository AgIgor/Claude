package br.klipper.host;

import android.system.Os;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.zip.GZIPInputStream;

/** Extrai .tar.gz (o minirootfs do Alpine) com links simbólicos e permissões. */
final class Tar {
    private Tar() { }

    static void extrair(InputStream entrada, File destino) throws IOException {
        InputStream in = new GZIPInputStream(entrada, 65536);
        byte[] cab = new byte[512];
        byte[] buf = new byte[65536];
        String nomeLongo = null, linkLongo = null;
        while (lerTudo(in, cab, 512)) {
            if (vazio(cab)) break;
            String nome = texto(cab, 0, 100);
            String prefixo = texto(cab, 345, 155);
            if (!prefixo.isEmpty()) nome = prefixo + "/" + nome;
            int modo = (int) octal(cab, 100, 8);
            long tam = octal(cab, 124, 12);
            char tipo = (char) cab[156];
            String link = texto(cab, 157, 100);

            if (tipo == 'L' || tipo == 'K' || tipo == 'x' || tipo == 'g') {
                byte[] dados = new byte[(int) tam];
                lerTudo(in, dados, (int) tam);
                pular(in, (512 - tam % 512) % 512);
                if (tipo == 'L') nomeLongo = texto(dados, 0, dados.length);
                else if (tipo == 'K') linkLongo = texto(dados, 0, dados.length);
                else if (tipo == 'x') {
                    String pax = new String(dados, StandardCharsets.UTF_8);
                    for (String l : pax.split("\n")) {
                        int sp = l.indexOf(' '), eq = l.indexOf('=');
                        if (sp < 0 || eq < sp) continue;
                        String k = l.substring(sp + 1, eq), v = l.substring(eq + 1);
                        if (k.equals("path")) nomeLongo = v;
                        else if (k.equals("linkpath")) linkLongo = v;
                    }
                }
                continue;
            }
            if (nomeLongo != null) { nome = nomeLongo; nomeLongo = null; }
            if (linkLongo != null) { link = linkLongo; linkLongo = null; }
            while (nome.startsWith("./")) nome = nome.substring(2);

            if (("/" + nome + "/").contains("/../")) throw new IOException("caminho inválido no tar: " + nome);
            File f = new File(destino, nome);
            switch (tipo) {
                case '5':
                    f.mkdirs();
                    chmod(f, modo | 0700);
                    break;
                case '2':
                    f.getParentFile().mkdirs();
                    f.delete();
                    try { Os.symlink(link, f.getPath()); } catch (Exception e) { throw new IOException("symlink " + nome, e); }
                    break;
                case '1':
                    f.getParentFile().mkdirs();
                    f.delete();
                    File alvo = new File(destino, link.startsWith("./") ? link.substring(2) : link);
                    try {
                        Os.link(alvo.getPath(), f.getPath());
                    } catch (Exception e) {
                        copiar(alvo, f);
                        chmod(f, modo);
                    }
                    break;
                case '0':
                case 0:
                case '7':
                    f.getParentFile().mkdirs();
                    f.delete();
                    try (FileOutputStream out = new FileOutputStream(f)) {
                        long falta = tam;
                        while (falta > 0) {
                            int n = in.read(buf, 0, (int) Math.min(buf.length, falta));
                            if (n < 0) throw new IOException("tar truncado");
                            out.write(buf, 0, n);
                            falta -= n;
                        }
                    }
                    pular(in, (512 - tam % 512) % 512);
                    chmod(f, modo | 0600);
                    continue;
                default:
                    break; // dispositivos e fifos ficam de fora
            }
            pular(in, ((tam + 511) / 512) * 512);
        }
    }

    private static void copiar(File de, File para) throws IOException {
        try (InputStream i = new java.io.FileInputStream(de); FileOutputStream o = new FileOutputStream(para)) {
            byte[] b = new byte[65536];
            int n;
            while ((n = i.read(b)) > 0) o.write(b, 0, n);
        }
    }

    private static void chmod(File f, int modo) {
        try { Os.chmod(f.getPath(), modo & 0777); } catch (Exception ignored) { }
    }

    private static boolean lerTudo(InputStream in, byte[] b, int n) throws IOException {
        int pos = 0;
        while (pos < n) {
            int r = in.read(b, pos, n - pos);
            if (r < 0) return false;
            pos += r;
        }
        return true;
    }

    private static void pular(InputStream in, long n) throws IOException {
        byte[] lixo = new byte[512];
        while (n > 0) {
            int r = in.read(lixo, 0, (int) Math.min(512, n));
            if (r < 0) return;
            n -= r;
        }
    }

    private static boolean vazio(byte[] b) {
        for (byte x : b) if (x != 0) return false;
        return true;
    }

    private static String texto(byte[] b, int ini, int tam) {
        int fim = ini;
        while (fim < ini + tam && fim < b.length && b[fim] != 0) fim++;
        return new String(b, ini, fim - ini, StandardCharsets.UTF_8);
    }

    private static long octal(byte[] b, int ini, int tam) {
        long v = 0;
        for (int i = ini; i < ini + tam; i++) {
            byte c = b[i];
            if (c == 0 || c == ' ') { if (v > 0) break; else continue; }
            if (c < '0' || c > '7') break;
            v = v * 8 + (c - '0');
        }
        return v;
    }
}
