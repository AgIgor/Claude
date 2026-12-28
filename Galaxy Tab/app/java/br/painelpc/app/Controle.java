package br.painelpc.app;

import android.content.SharedPreferences;
import java.io.IOException;
import java.math.BigInteger;
import java.security.KeyFactory;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.security.interfaces.ECPublicKey;
import java.security.spec.ECGenParameterSpec;
import java.security.spec.ECPoint;
import java.security.spec.ECPublicKeySpec;
import java.util.Arrays;
import javax.crypto.KeyAgreement;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;
import org.json.JSONObject;

/**
 * Chave combinada com o PC e comandos assinados com ela. O par é o de Pareamento.cs: ECDH P-256,
 * com o PC se comprometendo antes, e um código de 6 números que a pessoa compara.
 */
final class Controle {
    private final SharedPreferences prefs;
    private byte[] chave, pendente, compromisso, meuPk, meuNonce;
    private KeyPair par;
    private String kid = "", kidPc = "", desafio = "";
    private int n;
    private volatile String codigo;

    Controle(SharedPreferences p) {
        prefs = p;
        String k = p.getString("chave", "");
        if (k.length() == 64) try { usa(deHex(k)); } catch (Exception e) { chave = null; }
    }

    private void usa(byte[] k) throws Exception { chave = k; kid = mac(k, "id").substring(0, 12); }

    String codigo() { return codigo; }
    /** Já foi pareado alguma vez; com outro PC conectado, os botões continuam bloqueados. */
    synchronized boolean temChave() { return chave != null && (kidPc.length() == 0 || kid.equals(kidPc)); }
    synchronized boolean pareado() { return chave != null && kid.equals(kidPc) && desafio.length() > 0; }

    synchronized void sessao(String kidDoPc, String novoDesafio) {
        kidPc = kidDoPc;
        if (!novoDesafio.equals(desafio)) { desafio = novoDesafio; n = 0; }
    }

    synchronized void desconectou() { codigo = null; par = null; pendente = null; compromisso = null; kidPc = ""; }

    /** Linha assinada para o PC, ou null se não estiver pareado. */
    synchronized String comando(String acao) {
        if (!pareado()) return null;
        try { n++; return "cmd " + n + " " + acao + " " + mac(chave, desafio + " " + n + " " + acao); }
        catch (Exception e) { return null; }
    }

    /** Passos do pareamento, sempre iniciados pelo PC. Devolve a resposta, se houver. */
    synchronized String passo(JSONObject j) throws Exception {
        switch (j.getInt("par")) {
            case 1: {
                KeyPairGenerator g = KeyPairGenerator.getInstance("EC");
                g.initialize(new ECGenParameterSpec("secp256r1"));
                par = g.generateKeyPair();
                ECPoint w = ((ECPublicKey) par.getPublic()).getW();
                meuPk = junta(b32(w.getAffineX()), b32(w.getAffineY()));
                meuNonce = new byte[16]; new SecureRandom().nextBytes(meuNonce);
                compromisso = deHex(j.getString("c")); pendente = null; codigo = null;
                return "par1 " + hex(meuPk) + " " + hex(meuNonce);
            }
            case 2: {
                if (par == null || compromisso == null) return null;
                byte[] pk = deHex(j.getString("pk")), nc = deHex(j.getString("n"));
                if (pk.length != 64 || !Arrays.equals(compromisso, sha(junta(pk, nc)))) throw new IOException("pareamento adulterado");
                ECPublicKey meu = (ECPublicKey) par.getPublic();
                ECPoint w = new ECPoint(new BigInteger(1, Arrays.copyOf(pk, 32)), new BigInteger(1, Arrays.copyOfRange(pk, 32, 64)));
                KeyAgreement ka = KeyAgreement.getInstance("ECDH");
                ka.init(par.getPrivate());
                ka.doPhase(KeyFactory.getInstance("EC").generatePublic(new ECPublicKeySpec(w, meu.getParams())), true);
                pendente = sha(b32(new BigInteger(1, ka.generateSecret())));
                byte[] h = sha(junta(junta(pk, nc), junta(meuPk, meuNonce)));
                long v = ((h[0] & 255L) << 24 | (h[1] & 255L) << 16 | (h[2] & 255L) << 8 | h[3] & 255L) % 1000000;
                codigo = String.format("%06d", v);
                par = null; compromisso = null;
                return null;
            }
            case 3:
                if (pendente != null && mac(pendente, "pareado").equals(j.getString("m"))) {
                    usa(pendente);
                    prefs.edit().putString("chave", hex(chave)).commit();
                }
                pendente = null; codigo = null;
                return null;
            default:
                pendente = null; codigo = null; par = null;
                return null;
        }
    }

    private static byte[] b32(BigInteger v) {
        byte[] b = v.toByteArray(), r = new byte[32];
        int q = Math.min(32, b.length);
        System.arraycopy(b, b.length - q, r, 32 - q, q);
        return r;
    }

    private static byte[] junta(byte[] a, byte[] b) {
        byte[] r = Arrays.copyOf(a, a.length + b.length);
        System.arraycopy(b, 0, r, a.length, b.length);
        return r;
    }

    private static byte[] sha(byte[] b) throws Exception { return MessageDigest.getInstance("SHA-256").digest(b); }

    private static String mac(byte[] k, String s) throws Exception {
        Mac m = Mac.getInstance("HmacSHA256");
        m.init(new SecretKeySpec(k, "HmacSHA256"));
        return hex(m.doFinal(s.getBytes("UTF-8")));
    }

    private static String hex(byte[] b) {
        StringBuilder s = new StringBuilder();
        for (byte x : b) s.append(Character.forDigit(x >> 4 & 15, 16)).append(Character.forDigit(x & 15, 16));
        return s.toString();
    }

    private static byte[] deHex(String s) {
        byte[] b = new byte[s.length() / 2];
        for (int i = 0; i < b.length; i++) b[i] = (byte) Integer.parseInt(s.substring(2 * i, 2 * i + 2), 16);
        return b;
    }
}
