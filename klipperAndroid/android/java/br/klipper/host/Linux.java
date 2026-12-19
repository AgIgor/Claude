package br.klipper.host;

import android.content.Context;
import android.content.res.AssetManager;
import android.os.Build;
import android.system.Os;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.FileReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;

/**
 * O Linux do app: Alpine dentro do proot, em files/rootfs.
 * O proot (do Termux) vai no APK em assets/bin/<abi>; o app tem targetSdk 28,
 * então o Android ainda deixa executar binários da pasta de dados.
 */
class Linux {
    final File base, bin, rootfs, tmp, fakeProc;
    private final Context ctx;
    final String abi, archAlpine;

    Linux(Context c) {
        ctx = c.getApplicationContext();
        base = ctx.getFilesDir();
        bin = new File(base, "bin");
        rootfs = new File(base, "rootfs");
        tmp = new File(base, "tmp");
        fakeProc = new File(rootfs, "opt/kh/proc");
        boolean a64 = false;
        for (String a : Build.SUPPORTED_ABIS) if (a.equals("arm64-v8a")) a64 = true;
        abi = a64 ? "arm64-v8a" : "armeabi-v7a";
        archAlpine = a64 ? "aarch64" : "armv7";
    }

    boolean temRootfs() { return new File(rootfs, "bin/busybox").exists(); }

    boolean instalado() { return new File(rootfs, "opt/kh/instalado").exists(); }

    String klipperInstalado() {
        File f = new File(rootfs, "opt/kh/klipper.txt");
        if (!f.exists()) return null;
        try (BufferedReader r = new BufferedReader(new FileReader(f))) {
            return r.readLine();
        } catch (IOException e) {
            return null;
        }
    }

    /** Copia proot e libs do APK e os scripts para dentro do rootfs. Chamado a cada início (barato). */
    void prepararBinarios() throws IOException {
        bin.mkdirs();
        tmp.mkdirs();
        AssetManager am = ctx.getAssets();
        String pasta = "bin/" + abi;
        for (String n : am.list(pasta)) {
            File f = new File(bin, n);
            copiarAsset(am, pasta + "/" + n, f);
            chmod(f, 0700);
        }
    }

    void prepararRootfs() throws IOException {
        File kh = new File(rootfs, "opt/kh");
        kh.mkdirs();
        AssetManager am = ctx.getAssets();
        for (String n : am.list("linux")) {
            File f = new File(kh, n);
            copiarAsset(am, "linux/" + n, f);
            chmod(f, 0755);
        }
        escrever(new File(rootfs, "etc/resolv.conf"), "nameserver 8.8.8.8\nnameserver 1.1.1.1\n");
        escrever(new File(rootfs, "etc/hosts"), "127.0.0.1 localhost\n::1 localhost ip6-localhost\n");
        new File(rootfs, "tmp").mkdirs();
        chmod(new File(rootfs, "tmp"), 01777);
        new File(rootfs, "root").mkdirs();
        // Android 8+ esconde alguns arquivos de /proc dos apps; Python e Moonraker leem esses
        fakeProc.mkdirs();
        escrever(new File(fakeProc, "stat"),
                "cpu  1957 0 2877 93280 262 342 254 87 0 0\n"
                        + "cpu0 1957 0 2877 93280 262 342 254 87 0 0\n"
                        + "intr 0\nctxt 0\nbtime 0\nprocesses 0\nprocs_running 1\nprocs_blocked 0\nsoftirq 0\n");
        escrever(new File(fakeProc, "loadavg"), "0.00 0.00 0.00 1/1 1\n");
        escrever(new File(fakeProc, "uptime"), "124.08 932.80\n");
        escrever(new File(fakeProc, "version"), "Linux version " + System.getProperty("os.version")
                + " (android) #1 SMP PREEMPT\n");
        escrever(new File(fakeProc, "vmstat"), "nr_free_pages 0\npgpgin 0\npgpgout 0\npswpin 0\npswpout 0\n");
    }

    /**
     * Alpine fixo no 3.23: é o último com Python 3.12. Do 3.24 em diante vem o 3.14,
     * e as versões que o Klipper fixa (Jinja2 2.11, msgspec 0.19) são para até 3.12.
     */
    static final String ALPINE = "v3.23";

    /** Baixa e extrai o minirootfs do Alpine, conferindo o SHA-256. */
    void baixarRootfs() throws Exception {
        String dir = "dl-cdn.alpinelinux.org/alpine/" + ALPINE + "/releases/" + archAlpine + "/";
        String yaml = new String(baixarBytes(dir + "latest-releases.yaml"), StandardCharsets.UTF_8);
        String arquivo = null, sha = null;
        for (String bloco : yaml.split("\n-")) {
            if (!bloco.contains("flavor: alpine-minirootfs")) continue;
            for (String l : bloco.split("\n")) {
                l = l.trim();
                if (l.startsWith("file:")) arquivo = l.substring(5).trim();
                if (l.startsWith("sha256:")) sha = l.substring(7).trim();
            }
        }
        if (arquivo == null) throw new IOException("minirootfs não encontrado no índice do Alpine");
        Registro.add("Baixando " + arquivo);
        File tgz = new File(base, "rootfs.tar.gz");
        baixarArquivo(dir + arquivo, tgz);
        if (sha != null && !sha.equalsIgnoreCase(sha256(tgz))) {
            tgz.delete();
            throw new IOException("SHA-256 do Alpine não confere");
        }
        Registro.add("Extraindo o Alpine");
        apagar(rootfs);
        rootfs.mkdirs();
        try (InputStream in = new FileInputStream(tgz)) {
            Tar.extrair(in, rootfs);
        }
        tgz.delete();
    }

    /** proot com o Alpine como raiz; vars viram variáveis de ambiente do script. */
    ProcessBuilder comando(String script, Map<String, String> vars) {
        List<String> c = new ArrayList<>();
        c.add(new File(bin, "proot").getPath());
        c.add("--kill-on-exit");
        c.add("--link2symlink");
        c.add("-0");
        c.add("-r");
        c.add(rootfs.getPath());
        c.add("-b"); c.add("/dev");
        c.add("-b"); c.add("/proc");
        // /sys fica de fora: o Android nega parte dele e o Python 3.12 trata a negação
        // como erro fatal (o Moonraker caía lendo /sys/block/mmcblk0/device/cid no Android 9).
        // Sem o bind, esses caminhos só "não existem"; o Klipper não usa /sys.
        c.add("-b"); c.add("/dev/urandom:/dev/random");
        c.add("-b"); c.add("/proc/self/fd:/dev/fd");
        c.add("-b"); c.add(new File(rootfs, "tmp").getPath() + ":/dev/shm");
        for (String p : new String[] { "stat", "loadavg", "uptime", "version", "vmstat" }) {
            // loadavg sempre: o do Android é do sistema todo; o do app é gravado pela Carga
            if (p.equals("loadavg") || !legivel(new File("/proc/" + p))) {
                c.add("-b");
                c.add(new File(fakeProc, p).getPath() + ":/proc/" + p);
            }
        }
        c.add("-w"); c.add("/root");
        c.add("/usr/bin/env");
        c.add("-i");
        c.add("HOME=/root");
        c.add("USER=root");
        c.add("LANG=C.UTF-8");
        c.add("TERM=xterm");
        c.add("TMPDIR=/tmp");
        c.add("PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin");
        for (Map.Entry<String, String> e : vars.entrySet()) c.add(e.getKey() + "=" + e.getValue());
        c.add("/bin/sh");
        c.add("/opt/kh/" + script);

        ProcessBuilder pb = new ProcessBuilder(c);
        Map<String, String> env = pb.environment();
        env.put("LD_LIBRARY_PATH", bin.getPath());
        env.put("PROOT_LOADER", new File(bin, "loader").getPath());
        File l32 = new File(bin, "loader32");
        if (l32.exists()) env.put("PROOT_LOADER_32", l32.getPath());
        env.put("PROOT_TMP_DIR", tmp.getPath());
        env.put("HOME", base.getPath());
        pb.directory(base);
        pb.redirectErrorStream(true);
        return pb;
    }

    /** Liga o processo e manda a saída para o log; devolve o processo. */
    Process abrir(String script, Map<String, String> vars) throws IOException {
        Process p = comando(script, vars).start();
        Thread t = new Thread(() -> {
            try (BufferedReader r = new BufferedReader(new InputStreamReader(p.getInputStream(), StandardCharsets.UTF_8))) {
                String l;
                while ((l = r.readLine()) != null) Registro.add(l);
            } catch (IOException ignored) {
            }
        }, "saida-" + script);
        t.setDaemon(true);
        t.start();
        return p;
    }

    int rodar(String script, Map<String, String> vars) throws Exception {
        Process p = abrir(script, vars);
        int r = p.waitFor();
        Thread.sleep(200); // deixa a última saída chegar ao log
        return r;
    }

    void apagarTudo() {
        apagar(rootfs);
        apagar(tmp);
    }

    // ---- utilitários ----

    private static boolean legivel(File f) {
        try (FileInputStream in = new FileInputStream(f)) {
            return in.read() >= 0;
        } catch (Exception e) {
            return false;
        }
    }

    private HttpURLConnection conectar(String semProtocolo, String protocolo) throws IOException {
        URL u = new URL(protocolo + semProtocolo);
        for (int i = 0; i < 5; i++) {
            HttpURLConnection c = (HttpURLConnection) u.openConnection();
            c.setConnectTimeout(20000);
            c.setReadTimeout(60000);
            c.setInstanceFollowRedirects(false);
            int code = c.getResponseCode();
            if (code / 100 == 3) {
                u = new URL(u, c.getHeaderField("Location"));
                c.disconnect();
                continue;
            }
            if (code != 200) throw new IOException("HTTP " + code + " em " + u);
            return c;
        }
        throw new IOException("redirecionamentos demais em " + u);
    }

    /** Tenta https; Androids antigos podem não confiar no certificado, aí cai para http (o SHA-256 confere). */
    private HttpURLConnection conectar(String semProtocolo) throws IOException {
        try {
            return conectar(semProtocolo, "https://");
        } catch (javax.net.ssl.SSLException e) {
            Registro.add("HTTPS falhou (" + e.getMessage() + "), tentando HTTP");
            return conectar(semProtocolo, "http://");
        }
    }

    private byte[] baixarBytes(String semProtocolo) throws IOException {
        HttpURLConnection c = conectar(semProtocolo);
        try (InputStream in = c.getInputStream()) {
            java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream();
            byte[] b = new byte[16384];
            int n;
            while ((n = in.read(b)) > 0) out.write(b, 0, n);
            return out.toByteArray();
        } finally {
            c.disconnect();
        }
    }

    private void baixarArquivo(String semProtocolo, File destino) throws IOException {
        HttpURLConnection c = conectar(semProtocolo);
        try (InputStream in = c.getInputStream(); OutputStream out = new FileOutputStream(destino)) {
            byte[] b = new byte[65536];
            int n;
            while ((n = in.read(b)) > 0) out.write(b, 0, n);
        } finally {
            c.disconnect();
        }
    }

    private static String sha256(File f) throws Exception {
        MessageDigest md = MessageDigest.getInstance("SHA-256");
        try (InputStream in = new FileInputStream(f)) {
            byte[] b = new byte[65536];
            int n;
            while ((n = in.read(b)) > 0) md.update(b, 0, n);
        }
        StringBuilder sb = new StringBuilder();
        for (byte x : md.digest()) sb.append(String.format("%02x", x));
        return sb.toString();
    }

    private static void copiarAsset(AssetManager am, String nome, File destino) throws IOException {
        destino.getParentFile().mkdirs();
        File novo = new File(destino.getPath() + ".novo");
        try (InputStream in = am.open(nome); OutputStream out = new FileOutputStream(novo)) {
            byte[] b = new byte[65536];
            int n;
            while ((n = in.read(b)) > 0) out.write(b, 0, n);
        }
        if (!novo.renameTo(destino)) throw new IOException("não gravou " + destino);
    }

    private static void escrever(File f, String texto) throws IOException {
        f.getParentFile().mkdirs();
        try (OutputStream out = new FileOutputStream(f)) {
            out.write(texto.getBytes(StandardCharsets.UTF_8));
        }
    }

    private static void chmod(File f, int modo) {
        try { Os.chmod(f.getPath(), modo); } catch (Exception ignored) { }
    }

    /** Apaga sem seguir links simbólicos (o rootfs tem links para /proc, /dev etc.). */
    static void apagar(File f) {
        try {
            boolean link = android.system.OsConstants.S_ISLNK(Os.lstat(f.getPath()).st_mode);
            if (!link && f.isDirectory()) {
                chmod(f, 0700);
                File[] filhos = f.listFiles();
                if (filhos != null) for (File x : filhos) apagar(x);
            }
        } catch (Exception ignored) {
        }
        f.delete();
    }
}
