// オンラインの釣り人（同じ釣り場にいる人が見える）。
// ・動きは本人が送るが、サーバーが「速すぎないか（スピードハック）」「ワープしていないか」を確認してから全員に配る
// ・名前とチャットはサーバーが変な文字・長すぎる文・連投をはじいてから配る
using NandemoFishing.Shared;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace NandemoFishing.Online
{
    public class NetPlayer : NetworkBehaviour
    {
        public static event System.Action<string, string> ChatReceived;     // 名前, 本文
        public static event System.Action<string> Announce;                 // 「○○がブリを釣った！」

        public readonly NetworkVariable<FixedString64Bytes> Nick = new NetworkVariable<FixedString64Bytes>("釣り人");   // 日本語12文字が入る大きさ
        public readonly NetworkVariable<byte> ColorIndex = new NetworkVariable<byte>();
        public readonly NetworkVariable<FixedString32Bytes> Location = new NetworkVariable<FixedString32Bytes>("lake");
        public readonly NetworkVariable<Vector3> Pos = new NetworkVariable<Vector3>();
        public readonly NetworkVariable<float> Yaw = new NetworkVariable<float>();
        public readonly NetworkVariable<byte> FishingState = new NetworkVariable<byte>();
        public readonly NetworkVariable<Vector3> Bobber = new NetworkVariable<Vector3>();

        public Transform localPlayer;   // 本人のとき：自分の PlayerController
        public FishingController localFishing;
        const float MaxSpeed = 9f;      // 走る速さ＋余裕（船は別に扱う）
        float sendT, lastChat, serverLastMove; Vector3 serverLast; int strikes;

        public override void OnNetworkSpawn()
        {
            if (IsOwner) SetProfileRpc(Settings.Cur.nickname, (byte)Settings.Cur.color);
            if (IsServer) { serverLast = Pos.Value; serverLastMove = Time.time; }
        }

        void Update()
        {
            if (IsOwner && localPlayer)
            {
                sendT -= Time.deltaTime;
                if (sendT <= 0) { sendT = .1f; MoveRpc(localPlayer.position, localPlayer.eulerAngles.y, (byte)(localFishing ? (int)localFishing.St : 0), localFishing && localFishing.bobber ? localFishing.bobber.position : Vector3.zero); }
            }
            else
            {   // 他の人：受け取った位置へなめらかに動かす
                transform.position = Vector3.Lerp(transform.position, Pos.Value, Time.deltaTime * 10);
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0, Yaw.Value, 0), Time.deltaTime * 10);
            }
        }

        [Rpc(SendTo.Server)]
        void SetProfileRpc(string nick, byte color) { Nick.Value = Settings.CleanName(nick); ColorIndex.Value = (byte)(color % 8); }

        [Rpc(SendTo.Server)]
        void MoveRpc(Vector3 p, float yaw, byte state, Vector3 bobber)
        {
            float dt = Mathf.Max(.05f, Time.time - serverLastMove); serverLastMove = Time.time;
            float allowed = MaxSpeed * dt + 1.5f;
            if (float.IsNaN(p.x + p.y + p.z) || (Vector3.Distance(p, serverLast) > allowed && serverLast != Vector3.zero))
            {   // 速すぎる → 受け付けず、元の位置に戻させる
                strikes++; CorrectRpc(serverLast);
                if (strikes > 20) NetworkManager.DisconnectClient(OwnerClientId, "動きがおかしいので切断しました");
                return;
            }
            strikes = Mathf.Max(0, strikes - 1); serverLast = p; Pos.Value = p; Yaw.Value = yaw; FishingState.Value = (byte)Mathf.Min(state, 5);
            if (Vector3.Distance(bobber, p) < 120) Bobber.Value = bobber;
        }

        [Rpc(SendTo.Owner)]
        void CorrectRpc(Vector3 p) { if (localPlayer) { var cc = localPlayer.GetComponent<CharacterController>(); if (cc) cc.enabled = false; localPlayer.position = p; if (cc) cc.enabled = true; } }

        /// <summary>釣り場を移動したとき（ワープ扱いにならないよう、サーバーが位置の確認をやり直す）。</summary>
        [Rpc(SendTo.Server)]
        public void ChangeLocationRpc(string loc, Vector3 spawn)
        {
            if (!DataStore.Db.LocById.ContainsKey(loc)) return;
            Location.Value = loc; serverLast = spawn; Pos.Value = spawn;
        }

        public void SendChat(string text) { if (IsOwner) ChatRpc(text); }

        [Rpc(SendTo.Server)]
        void ChatRpc(string text)
        {
            if (Time.time - lastChat < 1.5f) return; lastChat = Time.time;        // 連投しない
            text = ChatFilter.Clean(text); if (text.Length == 0) return;
            ChatToAllRpc(Nick.Value.ToString(), text);
        }
        [Rpc(SendTo.Everyone)]
        void ChatToAllRpc(string nick, string text) => ChatReceived?.Invoke(nick, text);

        /// <summary>釣れたことのお知らせ。魚の名前と重さがデータの範囲内かサーバーが確認する（ありえない重さは無視）。</summary>
        public void AnnounceCatch(string fishId, float kg) { if (IsOwner) CatchRpc(fishId, kg); }
        [Rpc(SendTo.Server)]
        void CatchRpc(string fishId, float kg)
        {
            if (!DataStore.Db.FishById.TryGetValue(fishId ?? "", out var f) || kg < f.minKg * .99f || kg > f.maxKg * 1.01f) return;
            AnnounceToAllRpc($"{Nick.Value}が{f.name}（{kg:0.00}kg）を釣った！");
        }
        [Rpc(SendTo.Everyone)]
        void AnnounceToAllRpc(string text) => Announce?.Invoke(text);
    }

    public static class ChatFilter
    {
        static readonly string[] Ng = { "死ね", "殺す" };   // 必要に応じて増やす
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder();
            foreach (var c in s) { if (char.IsControl(c) || (c >= '​' && c <= '‏') || (c >= '‪' && c <= '‮')) continue; sb.Append(c); if (sb.Length >= 80) break; }
            var r = sb.ToString().Trim();
            foreach (var w in Ng) r = r.Replace(w, new string('＊', w.Length));
            return r;
        }
    }
}
