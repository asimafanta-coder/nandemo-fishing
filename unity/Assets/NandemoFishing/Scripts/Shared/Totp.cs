// 二段階認証（認証アプリの6けたのコード）。RFC 6238（TOTP）どおりで、Google Authenticator・Microsoft Authenticator などで使える。
// サーバー（Cloud Code）だけがこれで確かめる。秘密の鍵はサーバーの保護データにだけ保存する。
using System;
using System.Security.Cryptography;
using System.Text;

namespace NandemoFishing.Shared
{
    public static class Totp
    {
        public const int Digits = 6, Period = 30;

        public static byte[] NewSecret() { var b = new byte[20]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }

        public static string Code(byte[] secret, long step)
        {
            var msg = new byte[8]; for (int i = 7; i >= 0; i--) { msg[i] = (byte)(step & 0xff); step >>= 8; }
            byte[] h; using (var hm = new HMACSHA1(secret)) h = hm.ComputeHash(msg);
            int o = h[h.Length - 1] & 0x0f;
            int bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
            return (bin % 1000000).ToString("D6");
        }
        public static long Step(DateTime utc) => (long)Math.Floor((utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / Period);

        /// <summary>前後30秒のずれまで許す。合っていたら使った時間の番号（step）を返す（同じコードの使い回しを防ぐため）。合わなければ -1。</summary>
        public static long Verify(byte[] secret, string code, DateTime utc, long lastUsedStep)
        {
            code = (code ?? "").Replace(" ", "").Trim(); if (code.Length != Digits) return -1;
            long s = Step(utc);
            for (long d = -1; d <= 1; d++) { long t = s + d; if (t > lastUsedStep && FixedEquals(Code(secret, t), code)) return t; }
            return -1;
        }
        static bool FixedEquals(string a, string b) { if (a.Length != b.Length) return false; int r = 0; for (int i = 0; i < a.Length; i++) r |= a[i] ^ b[i]; return r == 0; }

        const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        public static string ToBase32(byte[] data)
        {
            var sb = new StringBuilder(); int buf = 0, bits = 0;
            foreach (var b in data) { buf = (buf << 8) | b; bits += 8; while (bits >= 5) { sb.Append(B32[(buf >> (bits - 5)) & 31]); bits -= 5; } }
            if (bits > 0) sb.Append(B32[(buf << (5 - bits)) & 31]);
            return sb.ToString();
        }
        public static byte[] FromBase32(string s)
        {
            s = (s ?? "").TrimEnd('=').Replace(" ", "").ToUpperInvariant(); var o = new System.Collections.Generic.List<byte>(); int buf = 0, bits = 0;
            foreach (var c in s) { int v = B32.IndexOf(c); if (v < 0) continue; buf = (buf << 5) | v; bits += 5; if (bits >= 8) { o.Add((byte)((buf >> (bits - 8)) & 0xff)); bits -= 8; } }
            return o.ToArray();
        }
        /// <summary>認証アプリに登録するための URI（QRコードにすると読み取れる）。</summary>
        public static string Uri(string base32, string account)
            => "otpauth://totp/" + System.Uri.EscapeDataString("NandemoFishing:" + account) + "?secret=" + base32 + "&issuer=NandemoFishing&digits=6&period=30";

        public static string Hash(string s) { using (var h = SHA256.Create()) return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(s ?? ""))); }
    }
}
