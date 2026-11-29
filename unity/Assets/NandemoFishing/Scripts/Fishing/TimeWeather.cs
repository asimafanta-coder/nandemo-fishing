// 時間と天気。サーバーと同じ式（TideClock）で「本当の時刻」から決めるので、みんな同じ空になる。
using System;
using NandemoFishing.Shared;
using UnityEngine;

namespace NandemoFishing
{
    public class TimeWeather : MonoBehaviour
    {
        public Light sun; public Gradient sunColor; public AnimationCurve sunIntensity = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public ParticleSystem rain; public float fogClear = .0016f, fogFog = .008f;
        public static float ClockMinutes { get; private set; }
        public static int TimeOfDay { get; private set; }
        public static string Weather { get; private set; } = "clear";
        static readonly string[] TodName = { "朝", "昼", "夕方", "夜" };
        static readonly System.Collections.Generic.Dictionary<string, string> WxName = new() { { "clear", "晴れ" }, { "cloudy", "くもり" }, { "rain", "雨" }, { "windy", "強風" }, { "fog", "霧" } };
        public static string Label => $"{(int)(ClockMinutes / 60)}:{(int)(ClockMinutes % 60):00} {TodName[TimeOfDay]}・{WxName[Weather]}";

        void Update()
        {
            var now = DateTime.UtcNow; ClockMinutes = TideClock.GameClockMinutes(now); TimeOfDay = TideClock.TimeOfDay(ClockMinutes); Weather = TideClock.WeatherId(now);
            float dayT = ClockMinutes / 1440f;
            if (sun)
            {
                sun.transform.rotation = Quaternion.Euler(dayT * 360f - 90f, 170f, 0);
                float h = Mathf.Clamp01(Mathf.Sin((dayT - .25f) * Mathf.PI * 2) * .5f + .5f);
                sun.intensity = sunIntensity.Evaluate(h) * (Weather == "clear" ? 1.2f : .7f);
                if (sunColor != null) sun.color = sunColor.Evaluate(h);
            }
            RenderSettings.fogDensity = Weather == "fog" ? fogFog : fogClear;
            if (rain) { var em = rain.emission; em.enabled = Weather == "rain"; }
        }
    }
}
