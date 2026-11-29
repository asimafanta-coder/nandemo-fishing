// 動作確認用のかんたんなメニュー（IMGUI）。本番では uGUI のきれいな画面に作りかえる。
// ・オンライン：部屋を作る／招待コードで参加／招待をコピー／チャット
// ・バトル：コンピューター戦を始める
// ・ショップ：いくつかの商品を買う
using System.Collections.Generic;
using System.Linq;
using NandemoFishing.Online;
using UnityEngine;

namespace NandemoFishing
{
    public class DebugMenu : MonoBehaviour
    {
        public BattleController battle; public FishingController fishing;
        bool open, subscribed; string code = "", chat = "", arena = "lake"; int level = 1; Vector2 scroll; readonly List<string> log = new List<string>();

        void OnEnable()
        {
            if (subscribed) return; subscribed = true;
            NetPlayer.ChatReceived += (n, m) => Add(n + "：" + m); NetPlayer.Announce += Add;
            if (SessionManager.I) SessionManager.I.Status += Add;
            if (battle) battle.Finished += (m, w) => Add(m);
        }
        void Add(string s) { log.Add(s); if (log.Count > 30) log.RemoveAt(0); }

        void OnGUI()
        {
            GUI.skin.label.fontSize = GUI.skin.button.fontSize = GUI.skin.textField.fontSize = 18;
            if (GUI.Button(new Rect(10, 10, 140, 40), open ? "閉じる" : "メニュー")) { open = !open; Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked; }
            if (!open) return;
            GUILayout.BeginArea(new Rect(10, 60, 460, Screen.height - 80), GUI.skin.box);
            if (GUILayout.Button("タイトルへもどる")) { open = false; var t = FindFirstObjectByType<TitleScreen>(); if (t) t.BackToTitle(); }
            var p = Backend.I ? Backend.I.Profile : null;
            GUILayout.Label(p != null ? $"お金 {p.money:N0} 円　図鑑 {p.records.Count} 種　称号 {p.title}" : "サーバーにつないでいます…");

            GUILayout.Label("— オンライン —");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("部屋を作る")) _ = SessionManager.I.Host();
            code = GUILayout.TextField(code, 12, GUILayout.Width(140));
            if (GUILayout.Button("コードで参加")) _ = SessionManager.I.Join(code);
            GUILayout.EndHorizontal();
            if (SessionManager.I && SessionManager.I.InviteCode != null && GUILayout.Button("招待をコピー（コード " + SessionManager.I.InviteCode + "）")) Add("コピーした：" + SessionManager.I.CopyInvite());
            GUILayout.BeginHorizontal(); chat = GUILayout.TextField(chat, 80);
            if (GUILayout.Button("送信", GUILayout.Width(70)) && chat.Length > 0) { var me = FindObjectsByType<NetPlayer>(FindObjectsSortMode.None).FirstOrDefault(n => n.IsOwner); me?.SendChat(chat); chat = ""; }
            GUILayout.EndHorizontal();

            GUILayout.Label("— バトル（コンピューター） —");
            GUILayout.BeginHorizontal();
            foreach (var a in DataStore.Db.Battle.arenas) if (GUILayout.Toggle(arena == a.id, a.name, "Button")) arena = a.id;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            for (int i = 0; i < DataStore.Db.Battle.levels.Length; i++) if (GUILayout.Toggle(level == i, DataStore.Db.Battle.levels[i].name, "Button")) level = i;
            GUILayout.EndHorizontal();
            if (p != null)
            {
                var ar = DataStore.Db.ArenaById[arena];
                var mine = p.records.Select(r => r.fishId).Where(id => ar.fish.Contains(id) && !p.injured.Contains(id)).Take(8).ToList();
                if (mine.Count == 0) GUILayout.Label("この水域で釣った魚がいない");
                foreach (var id in mine) if (GUILayout.Button(DataStore.Db.FishById[id].name + " で戦う")) { open = false; battle.Begin(arena, id, level); }
            }

            GUILayout.Label("— ショップ（例） —");
            GUILayout.BeginHorizontal();
            foreach (var id in new[] { "b2", "l0", "r0", "stand" }) if (GUILayout.Button(id)) _ = Backend.I.Buy(id);
            GUILayout.EndHorizontal();

            scroll = GUILayout.BeginScrollView(scroll); foreach (var l in log) GUILayout.Label(l); GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
