package br.painel.carro;

import android.hardware.usb.UsbConstants;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;
import android.hardware.usb.UsbInterface;
import android.hardware.usb.UsbManager;

import java.nio.charset.StandardCharsets;

/**
 * Serial USB mínima, sem biblioteca: CDC-ACM (ESP32-C3/S3 com USB nativo),
 * CP210x e CH340/CH9102 (placas DevKit). Lê linhas de texto e entrega uma a uma.
 * As linhas DTR/RTS das pontes CP210x/CH340 não são mexidas: nos DevKits elas
 * ligam no EN e no GPIO0 e poderiam reiniciar o ESP32.
 */
class SerialUsb {
    interface Ouvinte { void linha(String l); void caiu(); }

    static final int VID_ESPRESSIF = 0x303A, VID_SILABS = 0x10C4, VID_WCH = 0x1A86;
    static final int BAUD = 115200;

    private final UsbDeviceConnection con;
    private final UsbInterface dados;
    private final UsbEndpoint entrada, saida;
    private volatile boolean rodando = true;
    final String tipo;

    static boolean suportado(UsbDevice d) {
        int v = d.getVendorId();
        return v == VID_ESPRESSIF || v == VID_SILABS || v == VID_WCH || acharCdc(d, UsbConstants.USB_CLASS_CDC_DATA) != null;
    }

    SerialUsb(UsbManager m, UsbDevice d) throws Exception {
        con = m.openDevice(d);
        if (con == null) throw new Exception("não abriu o dispositivo");
        int vid = d.getVendorId();
        UsbInterface cdc = acharCdc(d, UsbConstants.USB_CLASS_CDC_DATA);
        if (cdc != null) {
            dados = cdc; tipo = "CDC";
        } else {
            dados = d.getInterface(0); tipo = vid == VID_SILABS ? "CP210x" : vid == VID_WCH ? "CH340" : "serial";
        }
        if (!con.claimInterface(dados, true)) throw new Exception("interface ocupada");
        UsbEndpoint in = null, out = null;
        for (int i = 0; i < dados.getEndpointCount(); i++) {
            UsbEndpoint e = dados.getEndpoint(i);
            if (e.getType() != UsbConstants.USB_ENDPOINT_XFER_BULK) continue;
            if (e.getDirection() == UsbConstants.USB_DIR_IN) in = e; else out = e;
        }
        if (in == null) throw new Exception("sem endpoint de leitura");
        entrada = in; saida = out;

        if (cdc != null) iniciarCdc(d);
        else if (vid == VID_SILABS) iniciarCp210x();
        else if (vid == VID_WCH) iniciarCh34x();
    }

    private static UsbInterface acharCdc(UsbDevice d, int classe) {
        for (int i = 0; i < d.getInterfaceCount(); i++)
            if (d.getInterface(i).getInterfaceClass() == classe) return d.getInterface(i);
        return null;
    }

    private void iniciarCdc(UsbDevice d) {
        UsbInterface ctl = acharCdc(d, UsbConstants.USB_CLASS_COMM);
        int idx = ctl != null ? ctl.getId() : 0;
        byte[] lc = { (byte) (BAUD & 0xff), (byte) ((BAUD >> 8) & 0xff), (byte) ((BAUD >> 16) & 0xff), 0, 0, 0, 8 };
        con.controlTransfer(0x21, 0x20, 0, idx, lc, lc.length, 500);      // SET_LINE_CODING 115200 8N1
        con.controlTransfer(0x21, 0x22, 0x01, idx, null, 0, 500);         // DTR ligado, RTS desligado: ESP32 segue rodando
    }

    private void iniciarCp210x() {
        con.controlTransfer(0x41, 0x00, 0x0001, 0, null, 0, 500);         // IFC_ENABLE
        byte[] b = { (byte) (BAUD & 0xff), (byte) ((BAUD >> 8) & 0xff), (byte) ((BAUD >> 16) & 0xff), 0 };
        con.controlTransfer(0x41, 0x1E, 0, 0, b, 4, 500);                  // SET_BAUDRATE
        con.controlTransfer(0x41, 0x03, 0x0800, 0, null, 0, 500);         // 8N1
    }

    private void iniciarCh34x() {
        byte[] buf = new byte[2];
        con.controlTransfer(0xC0, 0x5F, 0, 0, buf, 2, 500);
        con.controlTransfer(0x40, 0xA1, 0, 0, null, 0, 500);
        baudCh34x();
        con.controlTransfer(0xC0, 0x95, 0x2518, 0, buf, 2, 500);
        con.controlTransfer(0x40, 0x9A, 0x2518, 0x00C3, null, 0, 500);    // RX, TX, 8 bits
        con.controlTransfer(0xC0, 0x95, 0x0706, 0, buf, 2, 500);
        con.controlTransfer(0x40, 0xA1, 0x501F, 0xD90A, null, 0, 500);
        baudCh34x();
    }

    private void baudCh34x() {
        long fator = 1532620800L / BAUD, divisor = 3;
        while (fator > 0xFFF0 && divisor > 0) { fator >>= 3; divisor--; }
        fator = 0x10000 - fator;
        divisor |= 0x0080;
        con.controlTransfer(0x40, 0x9A, 0x1312, (int) ((fator & 0xFF00) | divisor), null, 0, 500);
        con.controlTransfer(0x40, 0x9A, 0x0F2C, (int) (fator & 0xFF), null, 0, 500);
    }

    void escrever(String s) {
        if (saida == null) return;
        byte[] b = s.getBytes(StandardCharsets.UTF_8);
        con.bulkTransfer(saida, b, b.length, 300);
    }

    /** Laço de leitura; roda na sua própria thread até fechar() ou o cabo sair. */
    void ler(Ouvinte o) {
        byte[] buf = new byte[Math.max(64, entrada.getMaxPacketSize())];
        StringBuilder linha = new StringBuilder();
        int falhas = 0;
        while (rodando) {
            int n = con.bulkTransfer(entrada, buf, buf.length, 250);
            if (n < 0) {
                // tempo esgotado também volta -1; só desiste se o dispositivo sumiu
                if (++falhas > 40 && !vivo()) break;
                continue;
            }
            falhas = 0;
            for (int i = 0; i < n; i++) {
                char c = (char) (buf[i] & 0xFF);
                if (c == '\n') {
                    String l = linha.toString().trim();
                    linha.setLength(0);
                    if (l.startsWith("{")) o.linha(l);
                } else if (c != '\r' && linha.length() < 2048) {
                    linha.append(c);
                }
            }
        }
        fechar();
        o.caiu();
    }

    private boolean vivo() {
        byte[] b = new byte[2];
        return con.controlTransfer(0x80, 0x00, 0, 0, b, 2, 200) >= 0;   // GET_STATUS
    }

    void fechar() {
        rodando = false;
        try { con.releaseInterface(dados); } catch (Exception ignored) { }
        try { con.close(); } catch (Exception ignored) { }
    }
}
