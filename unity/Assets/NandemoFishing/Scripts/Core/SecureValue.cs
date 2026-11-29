using System;
using UnityEngine;

namespace NandemoFishing
{
    /// <summary>
    /// メモリ改造ツール（チートエンジンなど）で数字を探されにくくするための入れ物。
    /// 本当の守りはサーバー側（お金や持ち物はサーバーだけが書きかえる）。これは表示用の値の「おまけの守り」。
    /// </summary>
    [Serializable]
    public struct SecureInt
    {
        int key, enc, check;
        public static SecureInt From(int v) { var s = new SecureInt(); s.Set(v); return s; }
        public void Set(int v)
        {
            key = UnityEngine.Random.Range(int.MinValue, int.MaxValue) | 1;
            enc = v ^ key; check = (v * 31) ^ (key >> 3) ^ 0x5bd1e995;
        }
        public int Get()
        {
            int v = enc ^ key;
            if (((v * 31) ^ (key >> 3) ^ 0x5bd1e995) != check) { CheatDetected?.Invoke(); return 0; }
            return v;
        }
        public static event Action CheatDetected;
        public static implicit operator int(SecureInt s) => s.Get();
    }

    [Serializable]
    public struct SecureFloat
    {
        SecureInt bits;
        public void Set(float v) => bits.Set(BitConverter.ToInt32(BitConverter.GetBytes(v), 0));
        public float Get() => BitConverter.ToSingle(BitConverter.GetBytes(bits.Get()), 0);
        public static implicit operator float(SecureFloat s) => s.Get();
    }
}
