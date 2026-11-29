namespace NandemoFishing.Shared
{
    /// <summary>決まった種（seed）から毎回同じ乱数列を出す乱数。サーバーでの再計算（リプレイ検証）に使う。</summary>
    public class Rng
    {
        ulong s0, s1;
        public Rng(ulong seed)
        {
            s0 = SplitMix(ref seed); s1 = SplitMix(ref seed);
            if (s0 == 0 && s1 == 0) s1 = 1;
        }
        static ulong SplitMix(ref ulong x)
        {
            unchecked { x += 0x9E3779B97F4A7C15UL; ulong z = x; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; return z ^ (z >> 31); }
        }
        public ulong NextU64()
        {
            unchecked { ulong a = s0, b = s1; s0 = b; a ^= a << 23; s1 = a ^ b ^ (a >> 17) ^ (b >> 26); return s1 + b; }
        }
        /// <summary>0以上1未満。</summary>
        public float Value => (NextU64() >> 40) * (1.0f / 16777216f);
        public float Range(float a, float b) => a + (b - a) * Value;
        public int Next(int n) => n <= 0 ? 0 : (int)((NextU64() >> 33) % (ulong)n);
    }
}
