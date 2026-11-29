// 魚バトルの中身（Web版を移植）。Unity にもサーバーにも依存しない純粋な C#。
// ・1/60 秒ずつ進める固定ステップ ＋ 種つき乱数 なので、同じ入力なら同じ結果になる
// ・対人戦はサーバー（ホスト/専用サーバー）だけがこれを動かし、クライアントは入力を送って結果を表示するだけ
// ・コンピューター戦は「種＋入力の記録」を Cloud Code に送り、サーバーで再計算して勝ちを確認してから賞金を渡す
using System;
using System.Collections.Generic;

namespace NandemoFishing.Shared
{
    [Serializable] public struct BattleInput
    {
        public sbyte moveX, moveY;   // -100〜100
        public byte buttons;         // 1=わざ1 2=わざ2 4=ダッシュ
        public short aimDeg10;       // ねらう角度（0.1度単位）。雷の矛などのエイム用
        public bool Skill1 => (buttons & 1) != 0;
        public bool Skill2 => (buttons & 2) != 0;
        public bool Dash => (buttons & 4) != 0;
        public float AimRad => aimDeg10 / 10f * (float)Math.PI / 180f;
    }

    public class Stats { public float hp, atk, def, spd; }

    public class Fighter
    {
        public FishDef fish; public BattleTypeDef T; public Stats S; public SkillDef[] sk = new SkillDef[2];
        public int side; public float hp, x, y, vx, vy; public int face;
        public float[] cd = new float[3];
        public float dash, dashVx, dashVy; public bool dashHit; public SkillDef dashSk;
        public readonly Dictionary<string, float> st = new Dictionary<string, float>();
        public Fighter grabTarget; public float grabT, grabDps; public Fighter grabbedBy;
        public float sucking, still, hitFx, swing, hiddenHit; public SkillDef swingSk;
        public bool guts; public float inX, inY;
        public bool Has(string k) => st.TryGetValue(k, out var v) && v > 0;
        public string Pas => T.passive ?? "";
    }

    public class Projectile { public Fighter owner; public float x, y, vx, vy, life; public SkillDef s; public bool small; }

    public enum FxKind { Damage, Text, Ring, Zap, Ink }
    public struct FxEvent { public FxKind kind; public float x, y, x2, y2, r; public int value; public string text, sub; }

    public class BattleSim
    {
        public const float W = 32, H = 18, DT = 1f / 60f;
        public readonly GameDb db; public readonly ArenaDef arena; public readonly Rng rng;
        public readonly Fighter[] f = new Fighter[2];
        public readonly List<Projectile> pr = new List<Projectile>();
        public readonly List<FxEvent> fx = new List<FxEvent>();   // そのフレームに起きた演出（表示側が読んで消す）
        public int frame; public bool ended; public int winner = -1;
        public bool[] aiControlled = new bool[2]; public float aiSkill = .75f;
        float aiT, aiWob, aiJx, aiJy;
        public const int MaxFrames = 60 * 180;

        public BattleSim(GameDb db, string arenaId, string fishA, string fishB, float mulB, ulong seed)
        {
            this.db = db; arena = db.ArenaById[arenaId]; rng = new Rng(seed);
            f[0] = Make(db.FishById[fishA], 1f, 7, 0); f[1] = Make(db.FishById[fishB], mulB, W - 7, 1);
        }

        public static Stats CalcStats(GameDb db, FishDef fish, float mul)
        {
            var T = db.TypeById[fish.battleType]; uint h = 7; foreach (char c in fish.id) h = unchecked(h * 31u + c);
            float V(int k) => 1 + (((h >> k) & 15) / 15f - .5f) * .12f;
            float str = Math.Min(1.15f, .92f + (fish.strength > 0 ? fish.strength : .4f) * .2f);
            return new Stats { hp = (float)Math.Round(T.hp * V(1) * mul), atk = T.atk * V(5) * str * mul, def = T.def / V(9), spd = T.spd * V(13) };
        }

        Fighter Make(FishDef fish, float mul, float x, int side)
        {
            var T = db.TypeById[fish.battleType]; var S = CalcStats(db, fish, mul);
            return new Fighter { fish = fish, T = T, S = S, hp = S.hp, x = x, y = H / 2, face = side == 0 ? 1 : -1, side = side, guts = T.passive == "guts",
                sk = new[] { db.SkillById[T.skill1], db.SkillById[T.skill2] } };
        }

        static float Dist(float ax, float ay, float bx, float by) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
        static float Dist(Fighter a, Fighter b) => Dist(a.x, a.y, b.x, b.y);
        Fighter Other(Fighter a) => a == f[0] ? f[1] : f[0];
        void Fx(FxKind k, float x, float y, int v = 0, string t = null) => fx.Add(new FxEvent { kind = k, x = x, y = y, value = v, text = t });

        // ---------- ダメージ ----------
        void Stun(Fighter o, float t)
        {
            if (t <= 0 || o.Pas == "seagod") return;
            o.st["stun"] = Math.Max(o.Has("stun") ? o.st["stun"] : 0, t); o.vx = o.vy = 0; o.dash = 0;
            if (o.grabTarget != null) { o.grabTarget.grabbedBy = null; o.grabTarget = null; }
            o.sucking = 0;
        }
        void Hurt(Fighter F, int r) { F.hitFx = .25f; F.hp -= r; if (F.hp <= 0 && F.guts) { F.hp = 1; F.guts = false; Fx(FxKind.Text, F.x, F.y - 1, 0, "根性！"); } }

        /// <returns>与えたダメージ。はね返されたら -1、無効なら 0。</returns>
        int Damage(Fighter src, Fighter dst, float baseDmg, bool melee = false, float kb = 0, bool brk = false)
        {
            if (ended || dst.hp <= 0) return 0;
            if (dst.dash > 0 && dst.dashSk != null && dst.dashSk.invincible) return 0;
            float a = src.S.atk * (src.Has("frenzy") ? 1.5f : 1) * (src.Pas == "blood" && dst.hp < dst.S.hp * .5f ? 1.3f : 1) * (src.Pas == "ambush" && src.hiddenHit > 0 ? 1.8f : 1);
            float raw = baseDmg * a;
            if (dst.Has("barrier"))
            {
                int r = Math.Max(1, (int)Math.Round(raw * 1.5f)); Hurt(src, r);
                fx.Add(new FxEvent { kind = FxKind.Zap, x = dst.x, y = dst.y, x2 = src.x, y2 = src.y, value = r }); return -1;
            }
            float d = dst.S.def * (dst.Has("guard") && !brk ? .2f : 1) * (dst.Pas == "wall" ? (melee ? .85f : .5f) : 1) * (dst.Has("puff") ? .55f : 1) * (dst.Pas == "bulk" || dst.Pas == "hard" ? .85f : 1);
            int dmg = Math.Max(1, (int)Math.Round(raw * d)); dst.hp -= dmg; dst.hitFx = .25f; src.hiddenHit = 0; src.st.Remove("hide");
            if (dst.hp <= 0 && dst.guts) { dst.hp = 1; dst.guts = false; Fx(FxKind.Text, dst.x, dst.y - 1, 0, "根性！"); }
            Fx(FxKind.Damage, dst.x, dst.y - .9f, dmg);
            if (melee)
            {
                if (dst.Pas == "spike" || dst.Has("puff"))
                {
                    int r = Math.Max(1, (int)Math.Round(dmg * .35f)); Hurt(src, r); Fx(FxKind.Text, src.x, src.y - .9f, r, "トゲ");
                    if (dst.Has("puff")) src.st["poison"] = Math.Max(src.Has("poison") ? src.st["poison"] : 0, 3);
                }
                if (dst.Pas == "toxic" && !dst.Has("puff") && rng.Value < .4f) src.st["poison"] = Math.Max(src.Has("poison") ? src.st["poison"] : 0, 3);
                if (src.Pas == "leech") src.hp = Math.Min(src.S.hp, src.hp + (float)Math.Ceiling(dmg * .5f));
            }
            if (dst.grabTarget != null && melee && dst.Pas == "slip") dst.grabTarget = null;
            if (kb > 0) { float dx = dst.x - src.x, dy = dst.y - src.y, l = Math.Max(1e-4f, (float)Math.Sqrt(dx * dx + dy * dy)); dst.vx += dx / l * kb; dst.vy += dy / l * kb; }
            return dmg;
        }

        // ---------- わざ ----------
        void Use(Fighter F, int i, float aimRad, bool hasAim)
        {
            var O = Other(F);
            if (F.cd[i] > 0 || F.hp <= 0 || F.Has("stun") || F.Has("sleep") || F.grabbedBy != null) return;
            var s = F.sk[i]; F.cd[i] = s.cooldown * (F.Pas == "smart" ? .8f : 1); F.swing = .22f; F.swingSk = s;
            float ang = (float)Math.Atan2(O.y - F.y, O.x - F.x); bool inFront = Math.Cos(ang) * F.face > -.2f;
            switch (s.type)
            {
                case "melee":
                    if (Dist(F, O) < s.range + O.T.radius * .6f && inFront && Damage(F, O, s.damage, true, s.knockback) > 0)
                    { if (s.poison) O.st["poison"] = 4; if (s.bleed) O.st["bleed"] = 3; }
                    break;
                case "dash":
                {
                    float dx = F.inX, dy = F.inY;
                    if (aiControlled[F.side]) { dx = (float)Math.Cos(ang); dy = (float)Math.Sin(ang); }
                    else if (Math.Abs(dx) < .05f && Math.Abs(dy) < .05f) dx = F.face;
                    float l = Math.Max(1e-4f, (float)Math.Sqrt(dx * dx + dy * dy));
                    F.dash = s.duration; F.dashVx = dx / l * s.speed; F.dashVy = dy / l * s.speed; F.dashHit = false; F.dashSk = s; break;
                }
                case "proj":
                {
                    float a2 = ang;
                    if (s.aim) a2 = aiControlled[F.side] ? ang + (rng.Value - .5f) * (1 - aiSkill * .7f) * .9f : (hasAim ? aimRad : (F.face > 0 ? 0 : (float)Math.PI));
                    pr.Add(new Projectile { owner = F, x = F.x + (float)Math.Cos(a2) * .6f, y = F.y + (float)Math.Sin(a2) * .6f, vx = (float)Math.Cos(a2) * s.speed, vy = (float)Math.Sin(a2) * s.speed, life = s.life, s = s });
                    break;
                }
                case "school":
                    for (int j = 0; j < s.count; j++) { float a2 = ang + (j - (s.count - 1) / 2f) * .22f; pr.Add(new Projectile { owner = F, x = F.x, y = F.y, vx = (float)Math.Cos(a2) * 12, vy = (float)Math.Sin(a2) * 12, life = 1.1f, s = s, small = true }); }
                    break;
                case "aura":
                    fx.Add(new FxEvent { kind = FxKind.Ring, x = F.x, y = F.y, r = s.radius, sub = s.kind });
                    if (Dist(F, O) < s.radius + O.T.radius && Damage(F, O, s.damage, false, 0, s.breaksGuard) > 0) { Stun(O, s.stun); if (s.slow > 0) O.st["slow"] = s.slow; }
                    break;
                case "grab":
                    if (Dist(F, O) < s.range + O.T.radius * .6f)
                    {
                        if (O.Has("barrier")) Damage(F, O, s.dps * s.duration, true);
                        else if (O.Pas == "slip") { Fx(FxKind.Text, O.x, O.y - 1, 0, "ぬるっ"); O.st["slow"] = .6f; }
                        else { F.grabTarget = O; F.grabT = s.duration; F.grabDps = s.dps; O.grabbedBy = F; }
                    }
                    break;
                case "suck":
                    if (Dist(F, O) < s.range) F.sucking = .45f; break;
                case "buff":
                    F.st[s.buff] = s.duration; if (s.buff == "hide") F.hiddenHit = s.duration + 1.5f; Fx(FxKind.Text, F.x, F.y - 1, 0, s.name); break;
            }
        }

        // ---------- コンピューター ----------
        void Ai(Fighter F)
        {
            var P = Other(F); float d = Dist(F, P), q = aiSkill; aiT -= DT;
            bool blind = F.Has("blind") && F.Pas != "dark", seeP = !(P.Has("hide") && F.Pas != "whisker") && !blind;
            float tx = P.x, ty = P.y;
            if (!seeP) { if (aiT <= 0) { aiJx = 3 + rng.Value * (W - 6); aiJy = 3 + rng.Value * (H - 6); aiT = 1; } tx = aiJx > 0 ? aiJx : W / 2; ty = aiJy > 0 ? aiJy : H / 2; }
            bool close = false; float auraMin = 99;
            foreach (var s in F.sk) { if (s.type == "melee" || s.type == "grab" || s.type == "suck" || (s.type == "dash" && s.damage > 0)) close = true; if (s.type == "aura") auraMin = Math.Min(auraMin, s.radius); }
            float prefer = close ? 1.1f : auraMin < 99 ? Math.Min(5, auraMin) * .55f : 4;
            float mx = tx - F.x, my = ty - F.y, l = Math.Max(1e-4f, (float)Math.Sqrt(mx * mx + my * my));
            if (seeP && d < prefer * .8f) { mx = -mx; my = -my; }
            if (seeP && aiT <= 0) { aiT = .25f + (1 - q) * .5f; aiWob = (rng.Value - .5f) * 2; }
            F.inX = mx / l + aiWob * .3f; F.inY = my / l;
            if (!seeP || rng.Value > q * DT * 6) return;
            for (int i = 0; i < 2; i++)
            {
                if (F.cd[i] > 0) continue; var s = F.sk[i];
                bool go = s.type switch
                {
                    "melee" => d < s.range + .6f,
                    "dash" => !s.invincible ? (d > 2 && d < s.speed * s.duration + 1) : ((P.dash > 0 || P.swing > 0) && d < 3),
                    "proj" => d < 9, "school" => d < 9,
                    "aura" => d < s.radius + .3f,
                    "grab" => d < s.range + .4f,
                    "suck" => d < s.range && d > 1.5f,
                    "buff" => s.buff == "guard" || s.buff == "puff" ? d < 2.4f : s.buff == "barrier" ? (d < 2.6f || pr.Exists(p => p.owner == P && Dist(p.x, p.y, F.x, F.y) < 4)) : d < 6,
                    _ => false
                };
                if (go) Use(F, i, 0, false);
            }
        }

        // ---------- 移動と状態 ----------
        void Move(Fighter F)
        {
            float dt = DT; var keys = new List<string>(F.st.Keys); foreach (var k in keys) F.st[k] -= dt;
            for (int i = 0; i < 3; i++) F.cd[i] = Math.Max(0, F.cd[i] - dt);
            F.swing = Math.Max(0, F.swing - dt); F.hitFx = Math.Max(0, F.hitFx - dt); if (F.hiddenHit > 0) F.hiddenHit -= dt;
            if (F.Pas == "seagod") { F.st.Remove("stun"); F.st.Remove("sleep"); }
            if (F.Has("poison")) F.hp -= 4 * dt;
            if (F.Pas == "seagod" && F.hp > 0) F.hp = Math.Min(F.S.hp, F.hp + 2.7f * dt);
            if (F.Has("bleed")) F.hp -= 3 * dt;
            if (F.grabTarget != null && F.grabTarget.Has("barrier")) { F.grabTarget.grabbedBy = null; F.grabTarget = null; }
            if (F.grabTarget != null)
            {
                var G = F.grabTarget; F.grabT -= dt; G.hp -= F.grabDps * dt * F.S.atk; float k = Math.Min(1, dt * 8);
                G.x += (F.x + F.face * .8f - G.x) * k; G.y += (F.y - G.y) * k;
                if (F.grabT <= 0 || F.hp <= 0) { G.grabbedBy = null; F.grabTarget = null; }
            }
            if (F.sucking > 0)
            {
                F.sucking -= dt; var O = Other(F); float dx = F.x - O.x, dy = F.y - O.y, l = Math.Max(1e-4f, (float)Math.Sqrt(dx * dx + dy * dy));
                O.vx += dx / l * 30 * dt; O.vy += dy / l * 30 * dt;
                if (l < 1.4f) { Damage(F, O, db.SkillById["suck"].damage, true); F.sucking = 0; }
            }
            float inx = F.inX, iny = F.inY;
            if (F.Has("stun") || F.Has("sleep") || F.grabbedBy != null) inx = iny = 0;
            if (F.Has("sleep") && F.hitFx > 0) F.st.Remove("sleep");
            float sp = F.S.spd * 7 * (F.Has("slow") ? .5f : 1);
            foreach (var w in arena.weeds) if (Dist(F.x, F.y, w.x, w.y) < w.r) sp *= .55f;
            float il = (float)Math.Sqrt(inx * inx + iny * iny); if (il > 1) { inx /= il; iny /= il; }
            if (il > .1f) F.still = 0; else F.still += dt;
            float kk = Math.Min(1, dt * 4); F.vx += (inx * sp - F.vx) * kk; F.vy += (iny * sp - F.vy) * kk;
            bool frz = F.Has("stun"); if (frz) { F.vx = F.vy = 0; F.dash = 0; }
            if (arena.current != 0 && F.Pas != "upstream" && !frz) F.vx += arena.current * dt * 1.6f;
            if (F.dash > 0)
            {
                F.dash -= dt; F.x += F.dashVx * dt; F.y += F.dashVy * dt; var O = Other(F); var s = F.dashSk;
                if (!F.dashHit && s.damage > 0 && Dist(F, O) < F.T.radius + O.T.radius + .2f)
                { F.dashHit = true; Damage(F, O, s.damage, true, s.knockback > 0 ? s.knockback : 4); F.dash = Math.Min(F.dash, .05f); }
            }
            F.x += F.vx * dt; F.y += F.vy * dt; if (Math.Abs(F.vx) > .4f && F.grabTarget == null) F.face = F.vx > 0 ? 1 : -1;
            F.x = Math.Max(.8f, Math.Min(W - .8f, F.x)); F.y = Math.Max(.8f, Math.Min(H - .8f, F.y));
            foreach (var r in arena.rocks)
            {
                float dx = F.x - r.x, dy = F.y - r.y, l = (float)Math.Sqrt(dx * dx + dy * dy), m = r.r + F.T.radius * .6f;
                if (l < m && l > 0) { F.x = r.x + dx / l * m; F.y = r.y + dy / l * m; }
            }
            if (F.Pas == "camo" && F.still > 1.2f && !F.Has("hide")) F.st["hide"] = .3f;
        }

        void ApplyInput(Fighter F, BattleInput inp)
        {
            F.inX = inp.moveX / 100f; F.inY = inp.moveY / 100f;
            if (inp.Skill1) Use(F, 0, inp.AimRad, true);
            if (inp.Skill2) Use(F, 1, inp.AimRad, true);
            if (inp.Dash && F.cd[2] <= 0 && F.dash <= 0 && !F.Has("stun") && F.grabbedBy == null)
            {
                F.cd[2] = 1.6f; float dx = F.inX, dy = F.inY; if (Math.Abs(dx) < .05f && Math.Abs(dy) < .05f) dx = F.face;
                float l = Math.Max(1e-4f, (float)Math.Sqrt(dx * dx + dy * dy));
                F.dash = .18f; F.dashVx = dx / l * 14; F.dashVy = dy / l * 14; F.dashSk = db.SkillById["wriggle"]; F.dashHit = true;
            }
        }

        /// <summary>1フレーム進める。AIが動かす側の入力は無視される。</summary>
        public void Step(BattleInput in0, BattleInput in1)
        {
            if (ended) return; fx.Clear(); frame++;
            for (int s = 0; s < 2; s++) { if (aiControlled[s]) Ai(f[s]); else ApplyInput(f[s], s == 0 ? in0 : in1); }
            Move(f[0]); Move(f[1]);
            for (int i = pr.Count - 1; i >= 0; i--)
            {
                var p = pr[i]; p.life -= DT; p.x += p.vx * DT; p.y += p.vy * DT; var O = Other(p.owner); var s = p.s;
                float rad = s.radius > 0 ? s.radius : .5f;
                if (p.life > 0 && Dist(p.x, p.y, O.x, O.y) < rad + O.T.radius * .6f)
                {
                    p.life = 0;
                    if (Damage(p.owner, O, s.damage) > 0)
                    {
                        Stun(O, s.stun); if (s.sleep > 0) O.st["sleep"] = s.sleep; if (s.slow > 0) O.st["slow"] = s.slow;
                        if (s.blind > 0 && O.Pas != "dark") { O.st["blind"] = s.blind; fx.Add(new FxEvent { kind = FxKind.Ink, x = O.x, y = O.y, value = O.side }); }
                    }
                }
                if (p.life <= 0) pr.RemoveAt(i);
            }
            if (f[0].hp <= 0 || f[1].hp <= 0 || frame >= MaxFrames)
            {
                ended = true;
                winner = f[0].hp <= 0 && f[1].hp <= 0 ? -1 : f[1].hp <= 0 ? 0 : f[0].hp <= 0 ? 1 : (f[0].hp / f[0].S.hp >= f[1].hp / f[1].S.hp ? 0 : 1);
            }
        }

        /// <summary>サーバー側の確認用：種と入力の記録から最後まで再生して勝者を返す。</summary>
        public static int Replay(GameDb db, string arenaId, string fishA, string fishB, int levelIndex, ulong seed, IList<BattleInput> inputs)
        {
            var lv = db.Battle.levels[Math.Max(0, Math.Min(db.Battle.levels.Length - 1, levelIndex))];
            var sim = new BattleSim(db, arenaId, fishA, fishB, lv.statMult, seed) { aiSkill = lv.aiSkill };
            sim.aiControlled[1] = true;
            for (int i = 0; i < inputs.Count && !sim.ended; i++) sim.Step(inputs[i], default);
            return sim.ended ? sim.winner : -1;
        }
    }

    /// <summary>バトルの入力記録を小さな文字列にする（1フレーム6バイト → Base64）。</summary>
    public static class InputCodec
    {
        public static string Encode(IList<BattleInput> l)
        {
            var b = new byte[l.Count * 6];
            for (int i = 0; i < l.Count; i++) { var x = l[i]; b[i * 6] = (byte)x.moveX; b[i * 6 + 1] = (byte)x.moveY; b[i * 6 + 2] = x.buttons; b[i * 6 + 3] = 0; b[i * 6 + 4] = (byte)(x.aimDeg10 & 255); b[i * 6 + 5] = (byte)(x.aimDeg10 >> 8); }
            return Convert.ToBase64String(b);
        }
        public static List<BattleInput> Decode(string s)
        {
            var b = Convert.FromBase64String(s); var l = new List<BattleInput>(b.Length / 6);
            for (int i = 0; i + 5 < b.Length; i += 6) l.Add(new BattleInput { moveX = (sbyte)b[i], moveY = (sbyte)b[i + 1], buttons = b[i + 2], aimDeg10 = (short)(b[i + 4] | (b[i + 5] << 8)) });
            return l;
        }
    }
}
