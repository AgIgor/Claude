package br.painelpc.app;

import android.os.Build;
import android.util.Log;
import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.NetworkInterface;
import java.net.ServerSocket;
import java.net.Socket;
import java.util.Collections;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.json.JSONObject;

/**
 * O tablet escuta e o PC conecta: assim o firewall do Windows não atrapalha e o mesmo caminho
 * serve para o cabo USB (adb forward). Os comandos vão assinados por Controle.
 */
final class Servidor {
    static final int PORTA = 47850, PORTA_BUSCA = 47851;
    private static final int MAX_LINHA = 64 * 1024;

    interface Ouvinte { void chegou(Dados d); }

    private final Ouvinte ouvinte;
    private final Controle controle;
    private final ExecutorService saida = Executors.newSingleThreadExecutor();
    private volatile boolean rodando = true;
    private volatile ServerSocket escuta;
    private volatile Socket pc;
    private volatile DatagramSocket busca;

    Servidor(Ouvinte o, Controle c) {
        ouvinte = o; controle = c;
        new Thread(new Runnable() { @Override public void run() { recebe(); } }, "dados").start();
        new Thread(new Runnable() { @Override public void run() { responde(); } }, "busca").start();
    }

    void para() {
        rodando = false;
        saida.shutdown();
        final ServerSocket e = escuta; final Socket p = pc; final DatagramSocket b = busca;
        new Thread(new Runnable() { @Override public void run() {   // rede fora da thread da tela
            try { if (p != null) p.close(); } catch (IOException x) { }
            try { if (e != null) e.close(); } catch (IOException x) { }
            if (b != null) b.close();
        } }).start();
    }

    /** Pode ser chamado da thread da tela. */
    void manda(final String linha) {
        final Socket s = pc;
        if (linha == null || s == null || saida.isShutdown()) return;
        saida.execute(new Runnable() { @Override public void run() {
            try { escreve(s, linha); } catch (IOException e) { Log.i("PainelPC", "comando não saiu: " + e); }
        } });
    }

    private static void escreve(Socket s, String linha) throws IOException {
        synchronized (s) { s.getOutputStream().write((linha + "\n").getBytes("UTF-8")); }
    }

    private void espera() { try { Thread.sleep(1500); } catch (InterruptedException e) { } }

    private void recebe() {
        while (rodando) {
            try {
                ServerSocket s = new ServerSocket();
                escuta = s;
                try {
                    s.setReuseAddress(true);
                    s.bind(new InetSocketAddress(PORTA), 2);
                    while (rodando) atende(s.accept());
                } finally { s.close(); }
            } catch (IOException e) {
                if (rodando) { Log.w("PainelPC", "servidor: " + e); espera(); }
            }
        }
    }

    private void atende(Socket s) {
        pc = s;
        try {
            s.setSoTimeout(6000);
            s.setTcpNoDelay(true);
            InputStream in = new BufferedInputStream(s.getInputStream(), 16384);
            escreve(s, "PCPAINEL 2");
            ByteArrayOutputStream linha = new ByteArrayOutputStream(4096);
            int c;
            while (rodando && (c = in.read()) >= 0) {
                if (c != '\n') {
                    if (linha.size() >= MAX_LINHA) throw new IOException("linha longa demais");
                    linha.write(c);
                    continue;
                }
                String l = linha.toString("UTF-8");
                linha.reset();
                if (l.startsWith("{\"par\"")) {
                    String r = controle.passo(new JSONObject(l));
                    if (r != null) escreve(s, r);
                    continue;
                }
                Dados d = Dados.ler(l);
                controle.sessao(d.kid, d.desafio);
                ouvinte.chegou(d);
                escreve(s, "ok");   // o PC percebe por aqui se o tablet sumiu
            }
        } catch (Exception e) {
            Log.i("PainelPC", "conexão encerrada: " + e);
        } finally {
            try { s.close(); } catch (IOException e) { }
            pc = null;
            controle.desconectou();
        }
    }

    /** O PC pergunta na rede "PCPAINEL?" e o tablet responde, para ninguém digitar o IP. */
    private void responde() {
        byte[] b = new byte[64];
        while (rodando) {
            try {
                DatagramSocket s = new DatagramSocket(null);
                busca = s;
                try {
                    s.setReuseAddress(true);
                    s.setBroadcast(true);
                    s.bind(new InetSocketAddress(PORTA_BUSCA));
                    while (rodando) {
                        DatagramPacket p = new DatagramPacket(b, b.length);
                        s.receive(p);
                        if (!new String(b, 0, p.getLength(), "UTF-8").trim().equals("PCPAINEL?")) continue;
                        byte[] r = ("PCPAINEL 1 " + PORTA + " " + Build.MODEL).getBytes("UTF-8");
                        s.send(new DatagramPacket(r, r.length, p.getSocketAddress()));
                    }
                } finally { s.close(); }
            } catch (IOException e) {
                if (rodando) { Log.w("PainelPC", "busca: " + e); espera(); }
            }
        }
    }

    static String ip() {
        try {
            for (NetworkInterface n : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!n.isUp() || n.isLoopback()) continue;
                for (InetAddress a : Collections.list(n.getInetAddresses()))
                    if (a instanceof Inet4Address) return a.getHostAddress();
            }
        } catch (Exception e) { }
        return null;
    }
}
