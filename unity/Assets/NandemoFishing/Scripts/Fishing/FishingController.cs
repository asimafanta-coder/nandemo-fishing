// 釣りの流れ（Web版を移植）：力をためる → 投げる → 着水 → アタリ → 合わせ → やり取り → 取り込み。
// どの魚が何kgかは「サーバーが抽選」（Backend.RequestBite）。クライアントはやり取りを演出するだけ。
// 取り込みもサーバーが時間などを確認してから記録・お金に反映する（Backend.LandFish）。
using System;
using System.Threading.Tasks;
using NandemoFishing.Shared;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NandemoFishing
{
    public class FishingController : MonoBehaviour
    {
        public enum State { Idle, Charge, Fly, Wait, Fight, Landed }

        [Header("参照")] public Transform rodTip; public Transform bobber; public LineRenderer line; public Transform fishVisual;
        public LayerMask waterMask; public PlayerController player;
        [Header("いまの釣り場と装備")] public string locationId = "lake"; public int pointIndex; public int boatRank = -1;
        public string rodId = "r_", reelId = "c_", hookId = "h_", tackleId = "b_";
        [Range(1, 10)] public int drag = 6;

        public State St { get; private set; }
        public float Power { get; private set; }
        public float Tension { get; private set; }
        public float LineLength { get; private set; }
        public event Action<string> Toast;
        public event Action<BiteTicket> Landed;

        InputAction castReel, action, dragUp, dragDown;
        Vector3 flyFrom, flyTo; float flyT, flyDur; float waitT, biteWin; int nibbles; float mashRate;
        BiteTicket ticket; Task<BiteTicket> pending; float fightTime;
        // やり取りの状態（Web版の F）
        float pull, sta, runT, ang, angT, slack, over, rodK, reelV, spool, slackMax; bool running; Vector3 fishPos;
        float lureInterest;

        GearDef Gear(string id) => DataStore.Db.GearById.TryGetValue(id, out var g) ? g : new GearDef { id = id, rank = -1, kind = "" };
        LocationDef Loc => DataStore.Db.LocById[locationId];

        void Awake()
        {
            var m = Controls.Fishing; castReel = m["CastReel"]; action = m["Action"]; dragUp = m["DragUp"]; dragDown = m["DragDown"];
            if (line) line.positionCount = 2; if (bobber) bobber.gameObject.SetActive(false); if (fishVisual) fishVisual.gameObject.SetActive(false);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dragUp.WasPressedThisFrame()) drag = Mathf.Min(10, drag + 1);
            if (dragDown.WasPressedThisFrame()) drag = Mathf.Max(1, drag - 1);
            if (castReel.WasPressedThisFrame()) mashRate = Mathf.Min(10, mashRate + 1);   // 連打で速く巻ける
            mashRate = Mathf.Max(0, mashRate - dt * 3);
            bool reeling = castReel.IsPressed() || mashRate > .8f; float mm = 1 + Mathf.Min(mashRate, 10) * .2f;

            switch (St)
            {
                case State.Idle: if (castReel.WasPressedThisFrame()) { St = State.Charge; Power = 0; } break;
                case State.Charge:
                    Power = Mathf.Min(1, Power + dt * .9f);
                    if (castReel.WasReleasedThisFrame()) Cast(); break;
                case State.Fly: UpdateFly(dt); break;
                case State.Wait: UpdateWait(dt, reeling, mm); break;
                case State.Fight: UpdateFight(dt, reeling, mm); break;
            }
            UpdateLine();
        }

        // ---------- 投げる ----------
        void Cast()
        {
            var rod = Gear(rodId); var L = Loc; float p = Power;
            float dist = rod.hole ? 1.5f + p * 3.5f : rod.deep ? 8 + p * 18 : L.castMin + p * (29 + (rod.rank + 1) * 3.5f) * L.castMult;
            Vector3 fwd = transform.forward; fwd.y = 0; fwd.Normalize();
            flyFrom = rodTip ? rodTip.position : transform.position + Vector3.up * 1.6f;
            if (!FindWater(transform.position, fwd, dist, out flyTo))
            { flyTo = transform.position + fwd * dist; }
            flyDur = .7f + Power * .9f; flyT = 0; St = State.Fly; if (bobber) bobber.gameObject.SetActive(true);
        }

        /// <summary>着水点の近く（前後8m）に水面があればそこに落とす（Web版の castLand と同じ考え）。</summary>
        bool FindWater(Vector3 from, Vector3 dir, float dist, out Vector3 hit)
        {
            for (float k = 0; k <= 8; k += .5f)
                foreach (var d in new[] { dist - k, dist + k })
                {
                    if (d < 1.5f) continue; var p = from + dir * d + Vector3.up * 30;
                    if (Physics.Raycast(p, Vector3.down, out var h, 60, ~0, QueryTriggerInteraction.Collide) && ((1 << h.collider.gameObject.layer) & waterMask) != 0)
                    { hit = h.point; return true; }
                }
            hit = default; return false;
        }

        void UpdateFly(float dt)
        {
            flyT += dt; float f = Mathf.Min(1, flyT / flyDur);
            var p = Vector3.Lerp(flyFrom, flyTo, f); p.y += Mathf.Sin(Mathf.PI * f) * (2 + Vector3.Distance(flyFrom, flyTo) * .22f);
            if (bobber) bobber.position = p;
            if (f < 1) return;
            if (!IsWater(flyTo)) { Reset("岸に引っかかった…"); return; }
            St = State.Wait; LineLength = Vector3.Distance(Flat(transform.position), Flat(flyTo)); lureInterest = 0; nibbles = UnityEngine.Random.Range(0, 4); biteWin = 0;
            Toast?.Invoke("着水 " + LineLength.ToString("0.0") + " m");
            var ctx = new RollContext { locationId = locationId, pointIndex = pointIndex, castDistance = LineLength, tackleId = tackleId, hookId = hookId, boatRank = boatRank, vmode = VerticalMode.None };
            ticket = null; pending = Backend.I != null ? Backend.I.RequestBite(ctx) : null; waitT = 0;
        }
        bool IsWater(Vector3 p) => Physics.Raycast(p + Vector3.up * 5, Vector3.down, out var h, 10, ~0, QueryTriggerInteraction.Collide) && ((1 << h.collider.gameObject.layer) & waterMask) != 0;
        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        // ---------- 待つ・アタリ ----------
        void UpdateWait(float dt, bool reeling, float mm)
        {
            if (pending != null && pending.IsCompleted) { if (pending.Status == TaskStatus.RanToCompletion) ticket = pending.Result; pending = null; if (ticket == null) { Reset("サーバーにつながらない…"); return; } }
            var tk = Gear(tackleId); bool lure = tk.kind == "lure";
            if (reeling)  // 巻いて回収（ルアーは巻き方で魚をさそう）
            {
                var to = Flat(transform.position) - Flat(bobber.position); float rv = 1.4f * (1 + (Gear(reelId).rank + 1) * .08f) * mm;
                bobber.position += to.normalized * rv * dt; LineLength = to.magnitude;
                if (lure && ticket != null) { var sty = DataStore.Db.Gear.lureStyles[Mathf.Clamp(tk.rank, 0, 9)]; float sp = rv; lureInterest += (sp >= sty.low && sp <= sty.high ? 1 : -.4f) * dt * .35f; lureInterest = Mathf.Clamp01(lureInterest); }
                if (LineLength < 3) { Reset("仕掛けを回収した"); return; }
            }
            if (ticket == null) return;
            waitT += dt;
            bool ready = waitT >= ticket.biteDelay && (!lure || lureInterest >= 1);
            if (biteWin > 0)
            {
                biteWin -= dt;
                if (action.WasPressedThisFrame() || castReel.WasPressedThisFrame()) { StartFight(); return; }
                if (biteWin <= 0) { Toast?.Invoke("エサだけ取られた…"); _ = Backend.I?.LoseFish(ticket.ticketId); ticket = null; Reset(null); }
            }
            else if (ready)
            {
                if (nibbles > 0) { nibbles--; waitT = ticket.biteDelay - .7f - UnityEngine.Random.value * 1.5f; Toast?.Invoke("ピクッ…（まだ早い）"); }
                else { biteWin = 1.3f + (Gear(hookId).rank + 1) * .12f; Toast?.Invoke("アタリ！"); }
            }
        }

        // ---------- やり取り ----------
        void StartFight()
        {
            var f = DataStore.Db.FishById[ticket.fishId]; float wr = Mathf.InverseLerp(f.minKg, f.maxKg, ticket.kg);
            pull = f.strength * (.45f + .55f * wr); sta = 1; running = true; runT = 1.5f; ang = 0; angT = (UnityEngine.Random.value - .5f) * .8f; slack = over = 0; fightTime = 0;
            var rod = Gear(rodId); var reel = Gear(reelId); var hook = Gear(hookId);
            rodK = 1 + (rod.rank + 1) * .05f; reelV = 2.4f * (1 + (reel.rank + 1) * .1f); spool = (Loc.spool > 0 ? Loc.spool : 150) + (reel.rank + 1) * 25; slackMax = 2.6f + (hook.rank + 1) * .25f;
            fishPos = bobber.position; St = State.Fight; Toast?.Invoke(f.IsLegend ? "とてつもない重さだ…！ ドラグを緩めて耐えろ" : "かかった！");
        }

        void UpdateFight(float dt, bool reeling, float mm)
        {
            var f = DataStore.Db.FishById[ticket.fishId]; fightTime += dt;
            runT -= dt; if (!f.deadWeight && runT <= 0) { running = UnityEngine.Random.value < .45f + .4f * sta; runT = running ? 1 + UnityEngine.Random.value * 2.6f : 1.2f + UnityEngine.Random.value * 2.2f; if (running) angT = (UnityEngine.Random.value * 2 - 1) * .75f; }
            float pullNow = pull / rodK * (.3f + .7f * sta) * (running ? 1.25f : .45f);
            float raw = Mathf.Max(0, pullNow + (reeling ? .22f * (1 + (mm - 1) * .25f) : 0)), dl = drag / 10f * 1.05f, tt;
            if (raw > dl) { tt = dl; LineLength += Mathf.Min(5, (raw - dl) * 14 + (running ? .8f : 0)) * dt; }
            else { tt = raw; if (reeling) LineLength -= reelV * mm * Mathf.Max(.1f, 1 - raw * .7f) * dt; }
            LineLength += Loc.flow * .25f * dt;
            Tension += (tt - Tension) * Mathf.Min(1, dt * 7);
            if (!f.deadWeight) sta = Mathf.Max(0, sta - Tension * dt * .09f / (.4f + pull));
            ang += (angT - ang) * dt * .5f;
            Vector3 toFish = Flat(fishPos) - Flat(transform.position); if (toFish.sqrMagnitude < .01f) toFish = transform.forward;
            toFish = Quaternion.Euler(0, ang * Mathf.Rad2Deg * dt, 0) * toFish.normalized;
            fishPos = Flat(transform.position) + toFish * LineLength + Vector3.up * fishPos.y;
            if (bobber) bobber.position = fishPos;
            if (fishVisual) { fishVisual.gameObject.SetActive(LineLength < 12); fishVisual.position = fishPos + Vector3.down * .1f; fishVisual.rotation = Quaternion.LookRotation(-toFish); }

            if (Tension < .08f && !f.deadWeight) { slack += dt; if (slack > slackMax) { Lose("ラインが緩んでバレた…"); return; } } else slack = 0;
            if (Tension >= .985f) { over += dt; if (over > .3f) { Lose("ラインブレイク！ ドラグを緩めよう"); return; } } else over = Mathf.Max(0, over - dt);
            if (LineLength > spool) { Lose("糸を全部出された… ラインブレイク"); return; }
            if (LineLength < 3.2f) { St = State.Landed; Tension = 0; Landed?.Invoke(ticket); }
        }

        /// <summary>取り込んだ後、UIの「売る／逃がす」から呼ぶ。サーバーが確認して記録とお金を更新する。</summary>
        public async void Finish(bool keep)
        {
            var t = ticket; ticket = null;
            if (t != null && Backend.I != null)
            {
                try { var r = await Backend.I.LandFish(t.ticketId, keep); Toast?.Invoke(r.message); }
                catch { Toast?.Invoke("記録できなかった（通信エラー）"); }
            }
            Reset(null);
        }

        void Lose(string msg) { if (ticket != null) _ = Backend.I?.LoseFish(ticket.ticketId); ticket = null; Reset(msg); }
        void Reset(string msg)
        {
            St = State.Idle; Tension = 0; LineLength = 0; pending = null; if (bobber) bobber.gameObject.SetActive(false); if (fishVisual) fishVisual.gameObject.SetActive(false);
            if (!string.IsNullOrEmpty(msg)) Toast?.Invoke(msg);
        }

        void UpdateLine()
        {
            if (!line) return; bool on = St == State.Fly || St == State.Wait || St == State.Fight; line.enabled = on;
            if (on && rodTip && bobber) { line.SetPosition(0, rodTip.position); line.SetPosition(1, bobber.position); }
        }
    }
}
