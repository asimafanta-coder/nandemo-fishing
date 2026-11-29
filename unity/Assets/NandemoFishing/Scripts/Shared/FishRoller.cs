// どの魚が・何kgで釣れるかを決める処理（Web版の pick() と hook() を移植）。
// サーバー（Cloud Code）が同じコードで抽選するので、クライアントが「伝説が釣れた」と嘘をつけない。
using System;
using System.Collections.Generic;

namespace NandemoFishing.Shared
{
    public enum VerticalMode { None, Deep, Ice, Hole }

    [Serializable] public class RollContext
    {
        public string locationId;     // lake / sea / river / upstream / ice / amazon / harbor
        public int pointIndex;        // 釣り場の中のポイント番号
        public int timeOfDay;         // 0朝 1昼 2夕 3夜
        public float castDistance;    // 投げた距離（m）
        public string tackleId;       // 付けているルアー/エサのID
        public string hookId;
        public int boatRank = -1;     // 乗っている船（-1 = 乗っていない）
        public VerticalMode vmode;
    }

    [Serializable] public class CatchRoll
    {
        public string fishId; public float kg; public int cm; public float bigRatio; public int price;
    }

    public static class FishRoller
    {
        static readonly HashSet<string> HoleFish = new HashSet<string> { "kasago", "murasoi", "ginpo", "takenoko", "mebaru", "ainame", "kurosoi", "utsubo" };

        public static bool Available(FishDef f, int tod)
        {
            foreach (var t in f.times) if (t == tod) return true;
            if (tod == 3) { if (f.night) return true; foreach (var t in f.times) if (t == 2) return true; }
            return false;
        }

        static FishDef Weighted(List<FishDef> pool, Func<FishDef, float> w, Rng r)
        {
            float sum = 0; foreach (var f in pool) sum += Math.Max(0, w(f));
            if (pool.Count == 0) return null;
            float x = r.Value * sum;
            foreach (var f in pool) { x -= Math.Max(0, w(f)); if (x <= 0) return f; }
            return pool[0];
        }

        public static FishDef Pick(GameDb db, RollContext c, Rng r)
        {
            var loc = db.LocById[c.locationId];
            var fish = new List<FishDef>(); foreach (var id in loc.fish) if (db.FishById.TryGetValue(id, out var f)) fish.Add(f);
            var boost = new Dictionary<string, float>();
            if (c.pointIndex >= 0 && c.pointIndex < loc.points.Length) foreach (var b in loc.points[c.pointIndex].boosts) boost[b.fishId] = b.mult;
            float Bo(FishDef f) => boost.TryGetValue(f.id, out var m) ? m : 1f;

            if (c.vmode == VerticalMode.Hole)
            {
                var pool = fish.FindAll(f => Available(f, c.timeOfDay) && string.IsNullOrEmpty(f.tier) && !(f.depth > 0));
                return Weighted(pool, f => f.weight * (HoleFish.Contains(f.id) ? 8f : .08f), r);
            }
            if (c.vmode == VerticalMode.Ice) return Weighted(fish, f => f.weight * Bo(f), r);
            if (c.vmode == VerticalMode.Deep)
            {
                var deep = new List<FishDef>(); foreach (var id in db.LocById["deep"].fish) deep.Add(db.FishById[id]);
                return Weighted(deep, f => f.weight, r);
            }

            float dist = c.castDistance; if (c.boatRank >= 0) dist = Math.Max(dist, 45);
            db.GearById.TryGetValue(c.tackleId ?? "", out var tk);
            int tkRank = tk != null ? tk.rank : -1; bool isLure = tk != null && tk.kind == "lure";
            int bt = c.boatRank >= 0 ? c.boatRank + 1 : 0;

            if (c.tackleId == "l9")  // 海神のルアー：1% で伝説レア
            {
                var lp = fish.FindAll(f => f.IsLegend && Available(f, c.timeOfDay));
                if (lp.Count == 0) lp = fish.FindAll(f => f.IsLegend);
                if (lp.Count > 0 && r.Value < .01f) return lp[r.Next(lp.Count)];
            }
            float Lm(FishDef f)
            {
                float m = 1;
                if (c.tackleId == "bkyuuri") m *= f.id == "kappa" ? 300 : .6f;
                if (f.IsLegend) m *= c.tackleId == "l9" ? 0 : (1 + Math.Max(0, tkRank) * .5f) * (1 + bt * .4f);
                if (isLure) m *= f.predator ? 1.6f : .12f;
                return m;
            }
            var pool2 = fish.FindAll(f => f.depth <= dist && Available(f, c.timeOfDay));
            return Weighted(pool2, f => f.weight * Bo(f) * Lm(f), r);
        }

        public static CatchRoll Roll(GameDb db, RollContext c, Rng r)
        {
            var sp = Pick(db, c, r); if (sp == null) return null;
            db.GearById.TryGetValue(c.tackleId ?? "", out var tk); db.GearById.TryGetValue(c.hookId ?? "", out var hk);
            int tkRank = tk != null ? tk.rank : -1, hkRank = hk != null ? hk.rank : -1;
            float expo = 2.2f - .15f * tkRank - (hkRank + 1) * .03f - (c.boatRank >= 0 ? c.boatRank * .08f : 0);
            float wr = (float)Math.Pow(r.Value, Math.Max(.3f, expo));
            float kg = sp.minKg + wr * (sp.maxKg - sp.minKg);
            float shape = sp.heightScale < .7f ? 1.2f : sp.heightScale > 1.25f ? .85f : 1f;
            int cm = (int)Math.Round(Math.Pow(kg * 1000 / .0125, 1.0 / 3.0) * shape * (sp.lengthMult > 0 ? sp.lengthMult : 1));
            return new CatchRoll { fishId = sp.id, kg = (float)Math.Round(kg, 2), cm = cm, bigRatio = wr, price = Price(db, sp, kg) };
        }

        public static int Price(GameDb db, FishDef f, float kg)
            => f.IsLegend ? db.Gear.legendPrice : f.fixedPrice >= 0 ? (int)f.fixedPrice : (int)Math.Round(f.pricePerKg * kg);
    }

    /// <summary>潮と時刻（Web版と同じ式）。</summary>
    public static class TideClock
    {
        const double SYN = 29.530588853, TP = 12.4206;
        static readonly DateTime NM0 = new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc), TT0 = new DateTime(2000, 1, 6, 8, 0, 0, DateTimeKind.Utc);
        public static double MoonAge(DateTime utc) { double d = (utc - NM0).TotalDays % SYN; return d < 0 ? d + SYN : d; }
        public static double Amp(DateTime utc) => .75 + .25 * Math.Cos(MoonAge(utc) / SYN * 4 * Math.PI);
        /// <summary>-1（干潮）〜 +1（満潮）くらいの潮位。</summary>
        public static double Level(DateTime utc) => Amp(utc) * Math.Cos(2 * Math.PI * (utc - TT0).TotalHours / TP);
        public static int TimeOfDay(float clockMin)
        {
            float m = ((clockMin % 1440) + 1440) % 1440;
            return m >= 300 && m < 600 ? 0 : m >= 600 && m < 960 ? 1 : m >= 960 && m < 1140 ? 2 : 3;
        }
        /// <summary>
        /// ゲーム内の時刻（分）。みんな同じ時間が流れるように「本当の時刻」から計算する（2時間で1日）。
        /// サーバーもこれで朝・昼・夕・夜を決めるので、時計をいじっても釣れる魚は変わらない。
        /// </summary>
        public static float GameClockMinutes(DateTime utc) => (float)((utc - TT0).TotalMinutes * 12 % 1440 + 1440) % 1440;

        static readonly string[] WxIds = { "clear", "cloudy", "rain", "windy", "fog" };
        static readonly float[] WxWeight = { 40, 25, 15, 12, 8 }, WxBite = { 1f, 1.15f, 1.3f, 1.05f, 1.1f };
        /// <summary>天気も本当の時刻から決める（20分ごとに変わる）。</summary>
        public static int WeatherIndex(DateTime utc)
        {
            long slot = (long)((utc - TT0).TotalMinutes / 20); var r = new Rng((ulong)slot * 2654435761UL + 17);
            float x = r.Value * 100; for (int i = 0; i < WxWeight.Length; i++) { x -= WxWeight[i]; if (x <= 0) return i; }
            return 0;
        }
        public static string WeatherId(DateTime utc) => WxIds[WeatherIndex(utc)];
        public static float WeatherBite(DateTime utc) => WxBite[WeatherIndex(utc)];
        static readonly float[] TodBite = { 1.25f, .95f, 1.25f, 1.05f };
        public static float ActivityRate(DateTime utc) => WeatherBite(utc) * TodBite[TimeOfDay(GameClockMinutes(utc))];

        public static double BiteRate(DateTime utc)
        {
            double l = Level(utc), dl = Level(utc.AddMinutes(10)) - l;
            double moving = Math.Abs(dl) / (.0525 * Amp(utc) + 1e-6);
            return 1 + .38 * Math.Min(1, moving) + (Amp(utc) - .75) * .9;
        }
    }
}
