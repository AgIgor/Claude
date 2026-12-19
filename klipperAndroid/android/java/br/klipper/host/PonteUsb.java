package br.klipper.host;

import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.hardware.usb.UsbConstants;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;
import android.hardware.usb.UsbInterface;
import android.hardware.usb.UsbManager;
import android.os.Build;

import java.io.InputStream;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.util.HashSet;
import java.util.Set;

/**
 * Liga a placa da impressora (USB do Android) a um TCP local em 127.0.0.1:PORTA.
 * Dentro do Linux, o socat transforma esse TCP numa porta serial que o Klipper abre.
 * Sem root o Linux do app não enxerga /dev/ttyUSB*, por isso a ponte.
 * Chips: CDC-ACM (STM32/RP2040 com USB nativo do Klipper), CH340 (Creality), CP210x.
 */
class PonteUsb {
    static final int PORTA = 7130;
    static final int VID_WCH = 0x1A86, VID_SILABS = 0x10C4;
    private static final String ACAO_PERMISSAO = "br.klipper.host.USB_PERMISSAO";

    private final Context ctx;
    private final UsbManager um;
    private final int baud;
    private final Set<String> pedidos = new HashSet<>();
    private volatile boolean ativo;
    private volatile Serial serial;
    private volatile Socket cliente;
    private ServerSocket servidor;
    private static volatile String status_ = "parada";
    static String status() { return status_; }

    /** Muda o estado do USB e anota no registro só quando ele muda. */
    private static void estado(String s) {
        if (!s.equals(status_)) Registro.add("USB: " + s);
        status_ = s;
    }

    private final BroadcastReceiver receptor = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) {
            String a = i.getAction();
            if (UsbManager.ACTION_USB_DEVICE_DETACHED.equals(a)) {
                UsbDevice d = i.getParcelableExtra(UsbManager.EXTRA_DEVICE);
                Serial s = serial;
                if (s != null && d != null && d.getDeviceName().equals(s.nome)) perder(s, "cabo USB desconectado");
                if (d != null) pedidos.remove(d.getDeviceName());
            }
            procurar();
        }
    };

    PonteUsb(Context ctx, int baud) {
        this.ctx = ctx.getApplicationContext();
        this.um = (UsbManager) ctx.getSystemService(Context.USB_SERVICE);
        this.baud = baud;
    }

    static boolean suportado(UsbDevice d) {
        int v = d.getVendorId();
        return v == VID_WCH || v == VID_SILABS || acharInterface(d, UsbConstants.USB_CLASS_CDC_DATA) != null;
    }

    void iniciar() {
        ativo = true;
        IntentFilter f = new IntentFilter();
        f.addAction(UsbManager.ACTION_USB_DEVICE_ATTACHED);
        f.addAction(UsbManager.ACTION_USB_DEVICE_DETACHED);
        f.addAction(ACAO_PERMISSAO);
        ctx.registerReceiver(receptor, f);
        Thread t = new Thread(this::servir, "ponte-tcp");
        t.setDaemon(true);
        t.start();
        procurar();
    }

    synchronized void procurar() {
        if (!ativo || serial != null) return;
        for (UsbDevice d : um.getDeviceList().values()) {
            if (!suportado(d)) continue;
            if (um.hasPermission(d)) {
                abrir(d);
                return;
            }
            if (pedidos.add(d.getDeviceName())) {
                int flags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? 0x02000000 /* MUTABLE */ : 0);
                PendingIntent pi = PendingIntent.getBroadcast(ctx, 0,
                        new Intent(ACAO_PERMISSAO).setPackage(ctx.getPackageName()), flags);
                um.requestPermission(d, pi);
            }
            estado("aguardando permissão do USB (" + d.getDeviceName() + ")");
            return;
        }
        estado(um.getDeviceList().isEmpty() ? "nenhum dispositivo no USB (cabo OTG ligado?)" : "dispositivo no USB não é CH340/CP210x/CDC: " + listar());
    }

    private void abrir(UsbDevice d) {
        try {
            Serial s = new Serial(um, d, baud);
            serial = s;
            estado(String.format("%s %04x:%04x a %d baud", s.tipo, d.getVendorId(), d.getProductId(), baud));
            Thread t = new Thread(() -> lerUsb(s), "ponte-usb");
            t.setDaemon(true);
            t.start();
        } catch (Exception e) {
            estado("erro ao abrir USB: " + e.getMessage());
        }
    }

    /** USB -> Klipper. */
    private void lerUsb(Serial s) {
        byte[] buf = new byte[16384];
        int falhas = 0;
        while (ativo && serial == s) {
            int n = s.ler(buf);
            if (n > 0) {
                falhas = 0;
                Socket c = cliente;
                if (c != null) {
                    try {
                        c.getOutputStream().write(buf, 0, n);
                    } catch (Exception e) {
                        fecharCliente(c);
                    }
                }
            } else if (n < 0 && ++falhas > 20) {
                falhas = 0;
                if (!s.vivo()) {
                    perder(s, "placa não responde no USB");
                    return;
                }
            }
        }
    }

    /** Klipper -> USB. Aceita uma conexão por vez (o socat reconecta sozinho). */
    private void servir() {
        try {
            servidor = new ServerSocket(PORTA, 1, InetAddress.getByName("127.0.0.1"));
            servidor.setReuseAddress(true);
            while (ativo) {
                Socket c = servidor.accept();
                c.setTcpNoDelay(true);
                Socket velho = cliente;
                cliente = c;
                if (velho != null) fecharCliente(velho);
                Thread t = new Thread(() -> lerTcp(c), "ponte-klipper");
                t.setDaemon(true);
                t.start();
            }
        } catch (Exception e) {
            if (ativo) Registro.add("ponte TCP: " + e);
        }
    }

    private void lerTcp(Socket c) {
        byte[] buf = new byte[4096];
        try {
            InputStream in = c.getInputStream();
            int n;
            while (ativo && (n = in.read(buf)) > 0) {
                Serial s = serial;
                if (s != null) s.escrever(buf, n);
            }
        } catch (Exception ignored) {
        }
        fecharCliente(c);
    }

    private void fecharCliente(Socket c) {
        try { c.close(); } catch (Exception ignored) { }
        if (cliente == c) cliente = null;
    }

    private synchronized void perder(Serial s, String motivo) {
        if (serial != s) return;
        serial = null;
        s.fechar();
        estado(motivo);
        // derruba o lado do Klipper para ele perceber e reconectar depois
        Socket c = cliente;
        if (c != null) fecharCliente(c);
    }

    void parar() {
        ativo = false;
        try { ctx.unregisterReceiver(receptor); } catch (Exception ignored) { }
        try { if (servidor != null) servidor.close(); } catch (Exception ignored) { }
        Socket c = cliente;
        if (c != null) fecharCliente(c);
        Serial s = serial;
        serial = null;
        if (s != null) s.fechar();
        estado("parada");
    }

    private String listar() {
        StringBuilder b = new StringBuilder();
        for (UsbDevice d : um.getDeviceList().values())
            b.append(String.format("%04x:%04x ", d.getVendorId(), d.getProductId()));
        return b.toString().trim();
    }

    static UsbInterface acharInterface(UsbDevice d, int classe) {
        for (int i = 0; i < d.getInterfaceCount(); i++)
            if (d.getInterface(i).getInterfaceClass() == classe) return d.getInterface(i);
        return null;
    }

    /** Serial USB em bytes crus, sem biblioteca. */
    static class Serial {
        final String nome, tipo;
        private final UsbDeviceConnection con;
        private final UsbInterface dados;
        private final UsbEndpoint entrada, saida;
        private final int baud;
        private final Object travaEscrita = new Object();

        Serial(UsbManager m, UsbDevice d, int baud) throws Exception {
            this.baud = baud;
            nome = d.getDeviceName();
            con = m.openDevice(d);
            if (con == null) throw new Exception("o Android não abriu o dispositivo");
            int vid = d.getVendorId();
            UsbInterface cdc = acharInterface(d, UsbConstants.USB_CLASS_CDC_DATA);
            if (cdc != null) {
                dados = cdc;
                tipo = "CDC";
            } else {
                dados = d.getInterface(0);
                tipo = vid == VID_SILABS ? "CP210x" : "CH340";
            }
            if (!con.claimInterface(dados, true)) throw new Exception("interface USB ocupada");
            UsbEndpoint in = null, out = null;
            for (int i = 0; i < dados.getEndpointCount(); i++) {
                UsbEndpoint e = dados.getEndpoint(i);
                if (e.getType() != UsbConstants.USB_ENDPOINT_XFER_BULK) continue;
                if (e.getDirection() == UsbConstants.USB_DIR_IN) in = e; else out = e;
            }
            if (in == null || out == null) throw new Exception("endpoints USB não encontrados");
            entrada = in;
            saida = out;
            if (cdc != null) iniciarCdc(d);
            else if (vid == VID_SILABS) iniciarCp210x();
            else iniciarCh34x();
        }

        private void iniciarCdc(UsbDevice d) {
            UsbInterface ctl = acharInterface(d, UsbConstants.USB_CLASS_COMM);
            int idx = ctl != null ? ctl.getId() : 0;
            if (ctl != null) con.claimInterface(ctl, true);
            byte[] lc = { (byte) baud, (byte) (baud >> 8), (byte) (baud >> 16), (byte) (baud >> 24), 0, 0, 8 };
            con.controlTransfer(0x21, 0x20, 0, idx, lc, lc.length, 500);   // SET_LINE_CODING 8N1
            con.controlTransfer(0x21, 0x22, 0x03, idx, null, 0, 500);      // DTR e RTS ligados, como o Linux faz ao abrir
        }

        private void iniciarCp210x() {
            con.controlTransfer(0x41, 0x00, 0x0001, 0, null, 0, 500);      // IFC_ENABLE
            byte[] b = { (byte) baud, (byte) (baud >> 8), (byte) (baud >> 16), (byte) (baud >> 24) };
            con.controlTransfer(0x41, 0x1E, 0, 0, b, 4, 500);               // SET_BAUDRATE
            con.controlTransfer(0x41, 0x03, 0x0800, 0, null, 0, 500);      // 8N1
            con.controlTransfer(0x41, 0x07, 0x0303, 0, null, 0, 500);      // DTR e RTS ligados
        }

        private void iniciarCh34x() {
            byte[] buf = new byte[2];
            con.controlTransfer(0xC0, 0x5F, 0, 0, buf, 2, 500);
            con.controlTransfer(0x40, 0xA1, 0, 0, null, 0, 500);
            baudCh34x();
            con.controlTransfer(0xC0, 0x95, 0x2518, 0, buf, 2, 500);
            con.controlTransfer(0x40, 0x9A, 0x2518, 0x00C3, null, 0, 500); // RX, TX, 8N1
            con.controlTransfer(0xC0, 0x95, 0x0706, 0, buf, 2, 500);
            con.controlTransfer(0x40, 0xA1, 0x501F, 0xD90A, null, 0, 500);
            baudCh34x();
            con.controlTransfer(0x40, 0xA4, ~0x60 & 0xFFFF, 0, null, 0, 500); // DTR e RTS ligados (lógica invertida)
        }

        private void baudCh34x() {
            long fator = 1532620800L / baud, divisor = 3;
            while (fator > 0xFFF0 && divisor > 0) { fator >>= 3; divisor--; }
            fator = 0x10000 - fator;
            divisor |= 0x0080;
            con.controlTransfer(0x40, 0x9A, 0x1312, (int) ((fator & 0xFF00) | divisor), null, 0, 500);
            con.controlTransfer(0x40, 0x9A, 0x0F2C, (int) (fator & 0xFF), null, 0, 500);
        }

        /** Devolve bytes lidos, 0 se nada chegou, -1 em erro (tempo esgotado também volta -1 em alguns Androids). */
        int ler(byte[] buf) {
            int n = con.bulkTransfer(entrada, buf, buf.length, 100);
            return n;
        }

        void escrever(byte[] b, int n) {
            synchronized (travaEscrita) {
                int pos = 0, tentativas = 0;
                while (pos < n && tentativas < 20) {
                    int w = con.bulkTransfer(saida, b, pos, n - pos, 500);
                    if (w > 0) pos += w; else tentativas++;
                }
            }
        }

        boolean vivo() {
            byte[] b = new byte[2];
            return con.controlTransfer(0x80, 0x00, 0, 0, b, 2, 200) >= 0;    // GET_STATUS
        }

        void fechar() {
            try { con.releaseInterface(dados); } catch (Exception ignored) { }
            try { con.close(); } catch (Exception ignored) { }
        }
    }
}
