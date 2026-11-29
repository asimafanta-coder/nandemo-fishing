// 対人バトル（サーバーが計算する方式）。
// ・2人はそれぞれ「入力」（移動・わざボタン・ねらう向き）だけを送る
// ・サーバーだけが BattleSim を動かし、結果（位置・体力・飛び道具）を2人に配る
//   → クライアントを改造してダメージや体力を書きかえても、サーバーの計算には効かない
// ・専用サーバー（UNITY_SERVER ビルド）のときだけ、勝敗に署名して Cloud Code に報告し、賞金が出る
//   （ホストが参加者を兼ねるときは、ホストが改造できてしまうので賞金なしの「フレンド戦」）
using System;
using System.Collections.Generic;
using NandemoFishing.Shared;
using Unity.Netcode;
using UnityEngine;

namespace NandemoFishing.Online
{
    public struct FighterSnap : INetworkSerializable
    {
        public float x, y, hp, maxHp; public sbyte face; public ushort flags; public byte swing;
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        { s.SerializeValue(ref x); s.SerializeValue(ref y); s.SerializeValue(ref hp); s.SerializeValue(ref maxHp); s.SerializeValue(ref face); s.SerializeValue(ref flags); s.SerializeValue(ref swing); }
    }
    public struct ProjSnap : INetworkSerializable
    {
        public float x, y, vx, vy; public byte skill, owner;
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        { s.SerializeValue(ref x); s.SerializeValue(ref y); s.SerializeValue(ref vx); s.SerializeValue(ref vy); s.SerializeValue(ref skill); s.SerializeValue(ref owner); }
    }

    public class NetBattle : NetworkBehaviour
    {
        public static readonly string[] Flags = { "stun", "sleep", "slow", "poison", "bleed", "blind", "guard", "puff", "hide", "frenzy", "barrier" };
        public BattleView view;
        public event Action<int, bool> Ended;   // 勝者の側(0/1), 賞金が出る対戦か

        BattleSim sim; readonly BattleInput[] latest = new BattleInput[2]; readonly ulong[] clientOf = new ulong[2]; float acc, snapT;
        BattleSim mirror; int mySide = -1; string arenaId, fishA, fishB, playerA, playerB;
        readonly List<BattleInput>[] log = { new List<BattleInput>(), new List<BattleInput>() }; ulong seed;

        // ---------- サーバー ----------
        /// <summary>サーバーが呼ぶ：2人の対戦を始める。fish は各自の「バトル許可証」で確認済みのもの。</summary>
        public void ServerStart(string arena, ulong clientA, string fishIdA, string playerIdA, ulong clientB, string fishIdB, string playerIdB)
        {
            if (!IsServer) return;
            arenaId = arena; fishA = fishIdA; fishB = fishIdB; playerA = playerIdA; playerB = playerIdB; clientOf[0] = clientA; clientOf[1] = clientB;
            seed = (ulong)DateTime.UtcNow.Ticks ^ 0x9E3779B97F4A7C15UL;
            sim = new BattleSim(DataStore.Db, arena, fishIdA, fishIdB, 1f, seed);
            BeginClientRpc(arena, fishIdA, fishIdB, clientA, clientB);
        }

        [Rpc(SendTo.Server)]
        void InputRpc(sbyte mx, sbyte my, byte buttons, short aim, RpcParams p = default)
        {
            int side = p.Receive.SenderClientId == clientOf[0] ? 0 : p.Receive.SenderClientId == clientOf[1] ? 1 : -1;
            if (side < 0 || sim == null) return;                             // 対戦していない人の入力は無視
            latest[side] = new BattleInput { moveX = (sbyte)Mathf.Clamp(mx, -100, 100), moveY = (sbyte)Mathf.Clamp(my, -100, 100), buttons = (byte)(buttons & 7), aimDeg10 = aim };
        }

        void FixedServer(float dt)
        {
            acc += dt; int n = 0;
            while (acc >= BattleSim.DT && n++ < 5 && !sim.ended) { acc -= BattleSim.DT; log[0].Add(latest[0]); log[1].Add(latest[1]); sim.Step(latest[0], latest[1]); latest[0].buttons = latest[1].buttons = 0; }
            snapT -= dt;
            if (snapT <= 0 || sim.ended)
            {
                snapT = .05f;   // 1秒に20回
                var ps = new ProjSnap[Math.Min(16, sim.pr.Count)];
                for (int i = 0; i < ps.Length; i++) { var q = sim.pr[i]; ps[i] = new ProjSnap { x = q.x, y = q.y, vx = q.vx, vy = q.vy, skill = (byte)Array.IndexOf(DataStore.Db.Battle.skills, q.s), owner = (byte)q.owner.side }; }
                SnapRpc(Snap(sim.f[0]), Snap(sim.f[1]), ps, sim.ended, sim.winner);
            }
            if (sim.ended) { bool ranked = ReportResult(); EndRpc(sim.winner, ranked); enabled = false; }
        }
        static FighterSnap Snap(Fighter F)
        {
            ushort fl = 0; for (int i = 0; i < Flags.Length; i++) if (F.Has(Flags[i])) fl |= (ushort)(1 << i);
            return new FighterSnap { x = F.x, y = F.y, hp = F.hp, maxHp = F.S.hp, face = (sbyte)F.face, flags = fl, swing = (byte)(F.swing > 0 ? 1 : 0) };
        }

        /// <summary>専用サーバーのときだけ：勝敗に署名して Cloud Code に送る（賞金はサーバーが渡す）。</summary>
        bool ReportResult()
        {
#if UNITY_SERVER
            var secret = Environment.GetEnvironmentVariable("NANDEMO_BATTLE_SECRET");
            if (string.IsNullOrEmpty(secret)) return false;
            if (string.IsNullOrEmpty(playerA) || string.IsNullOrEmpty(playerB)) return false;
            var body = $"{arenaId}|{fishA}|{fishB}|{seed}|{sim.winner}|{InputCodec.Encode(log[0])}|{InputCodec.Encode(log[1])}|{playerA}|{playerB}";
            var sig = BattlePass.Sign(body, secret);
            PvpReporter.Send(body, sig);   // HTTP で Cloud Code の ReportPvpResult を呼ぶ（README 参照）
            return true;
#else
            return false;
#endif
        }

        // ---------- クライアント ----------
        [Rpc(SendTo.Everyone)]
        void BeginClientRpc(string arena, string a, string b, ulong ca, ulong cb)
        {
            ulong me = NetworkManager.LocalClientId; mySide = me == ca ? 0 : me == cb ? 1 : -1;
            mirror = new BattleSim(DataStore.Db, arena, a, b, 1f, 0); if (view) view.Bind(mirror);
            if (mySide >= 0) { Controls.Battle.Enable(); Controls.Fishing.Disable(); }
        }

        [Rpc(SendTo.Everyone)]
        void SnapRpc(FighterSnap a, FighterSnap b, ProjSnap[] ps, bool ended, int winner)
        {
            if (mirror == null) return;
            Apply(mirror.f[0], a); Apply(mirror.f[1], b); mirror.pr.Clear();
            foreach (var q in ps) { var sk = q.skill < DataStore.Db.Battle.skills.Length ? DataStore.Db.Battle.skills[q.skill] : null; if (sk != null) mirror.pr.Add(new Projectile { x = q.x, y = q.y, vx = q.vx, vy = q.vy, s = sk, owner = mirror.f[q.owner & 1], life = 1 }); }
        }
        static void Apply(Fighter F, FighterSnap s)
        {
            F.x = s.x; F.y = s.y; F.hp = s.hp; F.S.hp = s.maxHp; F.face = s.face; F.swing = s.swing > 0 ? .1f : 0; F.st.Clear();
            for (int i = 0; i < Flags.Length; i++) if ((s.flags & (1 << i)) != 0) F.st[Flags[i]] = .1f;
        }

        [Rpc(SendTo.Everyone)]
        void EndRpc(int winner, bool ranked) { Controls.Battle.Disable(); Controls.Fishing.Enable(); Ended?.Invoke(winner, ranked); }

        void Update()
        {
            if (IsServer && sim != null && enabled) FixedServer(Time.deltaTime);
            if (mirror != null && view) view.Render(mirror);
        }

        /// <summary>自分の入力を送る（BattleController と同じ形の入力を作って渡す）。</summary>
        public void SendInput(BattleInput inp) { if (mySide >= 0) InputRpc(inp.moveX, inp.moveY, inp.buttons, inp.aimDeg10); }
        public int MySide => mySide;
    }

    /// <summary>
    /// 「バトル許可証」：この人はこの魚を本当に持っていて、けがもしていない、という Cloud Code の署名つき証明。
    /// 専用サーバーは同じ秘密の鍵で署名を確かめる（鍵はクライアントには入れない）。
    /// </summary>
    public static class BattlePass
    {
        public static string Sign(string body, string secret)
        {
            using var h = new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(secret));
            return Convert.ToBase64String(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(body)));
        }
        /// <summary>token = 本文(base64) + "." + 署名。本文は "playerId|fishId|期限(unix秒)"。</summary>
        public static bool Verify(string token, string secret, out string playerId, out string fishId)
        {
            playerId = fishId = null; var parts = (token ?? "").Split('.'); if (parts.Length != 2) return false;
            string body; try { body = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[0])); } catch { return false; }
            if (Sign(body, secret) != parts[1]) return false;
            var f = body.Split('|'); if (f.Length != 3 || !long.TryParse(f[2], out var exp) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) return false;
            playerId = f[0]; fishId = f[1]; return true;
        }
    }

#if UNITY_SERVER
    /// <summary>専用サーバーから Cloud Code を呼ぶ部分。サービスアカウントで認証する（README の手順）。</summary>
    public static class PvpReporter
    {
        public static async void Send(string body, string sig)
        {
            var url = Environment.GetEnvironmentVariable("NANDEMO_REPORT_URL");   // Cloud Code のモジュール呼び出しURL
            var key = Environment.GetEnvironmentVariable("NANDEMO_SERVICE_AUTH"); // サービスアカウント（Basic 認証）
            if (string.IsNullOrEmpty(url)) return;
            using var c = new System.Net.Http.HttpClient();
            if (!string.IsNullOrEmpty(key)) c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", key);
            var json = "{\"params\":{\"body\":" + Newtonsoft.Json.JsonConvert.ToString(body) + ",\"sig\":" + Newtonsoft.Json.JsonConvert.ToString(sig) + "}}";
            try { await c.PostAsync(url, new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json")); } catch (Exception e) { Debug.LogException(e); }
        }
    }
#endif
}
