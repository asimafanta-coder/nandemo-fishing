using System;
using UnityEngine;

namespace NandemoFishing
{
    /// <summary>
    /// 端末に保存してよい設定だけ（音量・名前・キー設定・ボタン配置）。
    /// お金や釣果などの「改造されたら困るもの」は端末に置かず、サーバー（Cloud Save の保護データ）に置く。
    /// </summary>
    [Serializable]
    public class Settings
    {
        public string nickname = "釣り人";
        public int color;
        public float master = 1, bgm = .6f, sfx = .8f, ambient = .7f, lookSensitivity = 1;
        public int timeSpeed = 1;           // 0止める 1ふつう 2速い
        public string bindingOverrides = ""; // Input System の上書き（キー設定）
        public string mobileLayout = "";     // スマホのボタン配置（MobileLayoutEditor）

        const string Key = "nandemo.settings";
        static Settings cur;
        public static Settings Cur => cur ??= Load();
        static Settings Load()
        {
            var s = PlayerPrefs.GetString(Key, "");
            var o = string.IsNullOrEmpty(s) ? new Settings() : JsonUtility.FromJson<Settings>(s);
            if (string.IsNullOrEmpty(s)) o.nickname = "釣り人" + UnityEngine.Random.Range(100, 1000);
            return o;
        }
        public static void Save() { PlayerPrefs.SetString(Key, JsonUtility.ToJson(Cur)); PlayerPrefs.Save(); }

        /// <summary>名前に変な文字（制御文字・見えない文字）を入れさせない。最大12文字。</summary>
        public static string CleanName(string v)
        {
            if (string.IsNullOrEmpty(v)) return "だれか";
            var sb = new System.Text.StringBuilder();
            foreach (var c in v)
            {
                if (char.IsControl(c) || (c >= '​' && c <= '‏') || (c >= '‪' && c <= '‮') || (c >= '⁠' && c <= '⁯') || c == '﻿') continue;
                sb.Append(c); if (sb.Length >= 12) break;
            }
            var r = sb.ToString().Trim(); return r.Length == 0 ? "だれか" : r;
        }
    }
}
