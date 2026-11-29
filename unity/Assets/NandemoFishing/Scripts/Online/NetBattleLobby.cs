// 対人戦の申しこみ・受け付け（サーバーが仲介する）。
// 申しこむとき、Cloud Code が出した「バトル許可証」を一緒に送る。専用サーバーは許可証の署名を確かめ、
// 本当にその魚を持っている人だけを戦わせる。
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace NandemoFishing.Online
{
    public class NetBattleLobby : NetworkBehaviour
    {
        public NetBattle battlePrefab;   // NetworkObject 付きのプレハブ（NetworkManager に登録しておく）
        public static event System.Action<ulong, string, string> Challenged;   // 相手のID, 相手の名前, 水域
        class Pending { public ulong from, to; public string arena, fishFrom, token, playerFrom; public float t; }
        readonly List<Pending> pend = new List<Pending>();

        public void Challenge(ulong target, string arena, string fishId, string passToken) => ChallengeRpc(target, arena, fishId, passToken ?? "");
        public void Accept(ulong from, string fishId, string passToken) => AcceptRpc(from, fishId, passToken ?? "");

        [Rpc(SendTo.Server)]
        void ChallengeRpc(ulong target, string arena, string fishId, string token, RpcParams p = default)
        {
            ulong from = p.Receive.SenderClientId;
            if (from == target || !DataStore.Db.ArenaById.ContainsKey(arena ?? "") || !FishOk(arena, fishId, token, out var pid)) return;
            pend.RemoveAll(x => x.from == from || Time.time - x.t > 60);
            pend.Add(new Pending { from = from, to = target, arena = arena, fishFrom = fishId, token = token, playerFrom = pid, t = Time.time });
            var nm = NetworkManager.ConnectedClients.TryGetValue(from, out var c) && c.PlayerObject ? c.PlayerObject.GetComponent<NetPlayer>().Nick.Value.ToString() : "だれか";
            NotifyRpc(from, nm, arena, RpcTarget.Single(target, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void NotifyRpc(ulong from, string nick, string arena, RpcParams p) => Challenged?.Invoke(from, nick, arena);

        [Rpc(SendTo.Server)]
        void AcceptRpc(ulong from, string fishId, string token, RpcParams p = default)
        {
            ulong me = p.Receive.SenderClientId; var q = pend.Find(x => x.from == from && x.to == me);
            if (q == null || !FishOk(q.arena, fishId, token, out var pidMe)) return;
            pend.Remove(q);
            var b = Instantiate(battlePrefab); b.NetworkObject.Spawn(true);
            b.ServerStart(q.arena, q.from, q.fishFrom, q.playerFrom, me, fishId, pidMe);
        }

        /// <summary>魚がその水域のものか、許可証が正しいか（専用サーバーのときだけ署名を確認）。</summary>
        bool FishOk(string arena, string fishId, string token, out string playerId)
        {
            playerId = ""; var a = DataStore.Db.ArenaById[arena]; if (System.Array.IndexOf(a.fish, fishId) < 0) return false;
#if UNITY_SERVER
            var secret = System.Environment.GetEnvironmentVariable("NANDEMO_BATTLE_SECRET");
            if (string.IsNullOrEmpty(secret) || !BattlePass.Verify(token, secret, out playerId, out var f) || f != fishId) return false;
#endif
            return true;
        }
    }
}
