using System;
using System.Security.Cryptography;
using System.Text;

namespace MonitorDesempenho
{
    // Combina uma chave com o tablet sem digitar nada: troca ECDH P-256 e os dois lados mostram o
    // mesmo código de 6 números. O PC se compromete com a chave dele (hash) antes de ver a do tablet,
    // então um intruso no meio da rede não consegue forçar códigos iguais.
    class Pareamento : IDisposable
    {
        readonly ECDiffieHellmanCng ec = new ECDiffieHellmanCng(256);
        readonly byte[] pk, nonce = Aleatorio(16);
        public byte[] Chave;
        public string Codigo;

        public Pareamento()
        {
            ec.KeyDerivationFunction = ECDiffieHellmanKeyDerivationFunction.Hash;
            ec.HashAlgorithm = CngAlgorithm.Sha256;
            pk = new byte[64];
            Array.Copy(ec.PublicKey.ToByteArray(), 8, pk, 0, 64);   // sem o cabeçalho do CNG: X e Y
        }

        public string Passo1() { return "{\"par\":1,\"c\":\"" + Hex(Sha(Junta(pk, nonce))) + "\"}"; }
        public string Passo2() { return "{\"par\":2,\"pk\":\"" + Hex(pk) + "\",\"n\":\"" + Hex(nonce) + "\"}"; }
        public string Passo3() { return "{\"par\":3,\"m\":\"" + Mac(Chave, "pareado") + "\"}"; }

        public void Recebe(byte[] pkT, byte[] nT)
        {
            if (pkT.Length != 64 || nT.Length != 16) throw new FormatException("pareamento");
            var blob = new byte[72];
            Array.Copy(new byte[] { 0x45, 0x43, 0x4B, 0x31, 32, 0, 0, 0 }, blob, 8);   // "ECK1", 32 bytes
            Array.Copy(pkT, 0, blob, 8, 64);
            using (var outro = ECDiffieHellmanCngPublicKey.FromByteArray(blob, CngKeyBlobFormat.EccPublicBlob))
                Chave = ec.DeriveKeyMaterial(outro);
            var h = Sha(Junta(pk, nonce, pkT, nT));
            Codigo = (((uint)h[0] << 24 | (uint)h[1] << 16 | (uint)h[2] << 8 | h[3]) % 1000000).ToString("000000");
        }

        public void Dispose() { ec.Dispose(); }

        public static byte[] Aleatorio(int n) { var b = new byte[n]; using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b); return b; }
        public static byte[] Sha(byte[] b) { using (var s = SHA256.Create()) return s.ComputeHash(b); }
        public static string Mac(byte[] k, string s) { using (var h = new HMACSHA256(k)) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
        public static string Id(byte[] k) { return Mac(k, "id").Substring(0, 12); }
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

        public static byte[] DeHex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        public static bool Igual(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        static byte[] Junta(params byte[][] p)
        {
            int n = 0; foreach (var b in p) n += b.Length;
            var r = new byte[n]; n = 0;
            foreach (var b in p) { b.CopyTo(r, n); n += b.Length; }
            return r;
        }

        // a chave fica no config.xml protegida pela conta do Windows
        public static string Guardar(byte[] k) { return k == null ? "" : Convert.ToBase64String(ProtectedData.Protect(k, null, DataProtectionScope.CurrentUser)); }
        public static byte[] Abrir(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            try { return ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser); }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }
    }
}
