// 最初の画面（タイトル）。「はじめる」「オンライン」「設定」「やめる」。
// オンラインでは、タイトルのまま「部屋を作る（招待コードが出る）」「コードで参加」「公開の部屋に入る」ができ、
// つながったらそのまま釣り場に入る。動作確認用の IMGUI なので、本番は uGUI のきれいな画面に作りかえる。
using System.Collections.Generic;
using System.Threading.Tasks;
using NandemoFishing.Online;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace NandemoFishing
{
    public class TitleScreen : MonoBehaviour
    {
        public PlayerController player; public FishingController fishing; public DebugMenu debugMenu;
        enum Page { Top, Online, Settings }
        Page page; bool shown = true, busy; string code = "", msg = "", nick; Vector2 scroll;
        IList<ISessionInfo> rooms;

        void Start()
        {
            nick = Settings.Cur.nickname; Show(true);
            if (SessionManager.I) SessionManager.I.Status += m => msg = m;
        }

        void Show(bool on)
        {
            shown = on; if (player) player.InputLocked = on; if (fishing) fishing.enabled = !on; if (debugMenu) debugMenu.enabled = !on;
            Cursor.lockState = on ? CursorLockMode.None : CursorLockMode.Locked; Cursor.visible = on;
        }

        async void Run(System.Func<Task> job, bool enterGame)
        {
            if (busy) return; busy = true; msg = "つないでいます…";
            try { await job(); if (enterGame && SessionManager.I.Session != null) Show(false); }
            catch (System.Exception e) { msg = "うまくいかなかった：" + e.Message; }
            busy = false;
        }

        void OnGUI()
        {
            if (!shown) return;
            int fs = Mathf.Max(18, Screen.height / 40); GUI.skin.label.fontSize = GUI.skin.button.fontSize = GUI.skin.textField.fontSize = fs;
            float w = Mathf.Min(560, Screen.width - 40), x = (Screen.width - w) / 2;
            GUI.color = new Color(0, 0, 0, .55f); GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = Color.white;
            var big = new GUIStyle(GUI.skin.label) { fontSize = fs * 2, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(0, Screen.height * .08f, Screen.width, fs * 3), "なんでも釣りゲーム", big);
            GUILayout.BeginArea(new Rect(x, Screen.height * .08f + fs * 3.5f, w, Screen.height * .8f));
            var p = Backend.I ? Backend.I.Profile : null;
            GUILayout.Label(Backend.I == null ? "" : !Backend.I.Ready ? "サーバーにつないでいます…" : $"お金 {p.money:N0} 円　図鑑 {p.records.Count} 種　バトル {p.battleWins} 勝");

            if (page == Page.Top)
            {
                if (GUILayout.Button("はじめる（ひとりで）", GUILayout.Height(fs * 2.4f))) Show(false);
                if (GUILayout.Button("オンライン", GUILayout.Height(fs * 2.4f))) { page = Page.Online; msg = ""; RefreshRooms(); }
                if (GUILayout.Button("設定", GUILayout.Height(fs * 2.4f))) page = Page.Settings;
                if (GUILayout.Button("ゲームをやめる", GUILayout.Height(fs * 2.4f))) { Application.Quit(); }
            }
            else if (page == Page.Online)
            {
                GUILayout.Label("名前：" + Settings.Cur.nickname + "（設定で変えられる）");
                GUI.enabled = !busy && Backend.I != null && Backend.I.Ready;
                if (GUILayout.Button("部屋を作る（友だちを招待）", GUILayout.Height(fs * 2.2f))) Run(() => SessionManager.I.Host(true), true);
                if (GUILayout.Button("みんなが入れる部屋を作る", GUILayout.Height(fs * 2.2f))) Run(() => SessionManager.I.Host(false), true);
                GUILayout.BeginHorizontal();
                GUILayout.Label("招待コード", GUILayout.Width(fs * 6)); code = GUILayout.TextField(code, 12);
                if (GUILayout.Button("参加", GUILayout.Width(fs * 4))) Run(() => SessionManager.I.Join(code), true);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Label("公開されている部屋"); if (GUILayout.Button("更新", GUILayout.Width(fs * 4))) RefreshRooms(); GUILayout.EndHorizontal();
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(fs * 8));
                if (rooms == null || rooms.Count == 0) GUILayout.Label("いまは公開の部屋がない");
                else foreach (var r in rooms)
                    {
                        GUILayout.BeginHorizontal(); GUILayout.Label($"{r.Name}（あと {r.AvailableSlots} 人）");
                        if (GUILayout.Button("入る", GUILayout.Width(fs * 4))) { var id = r.Id; Run(() => SessionManager.I.JoinById(id), true); }
                        GUILayout.EndHorizontal();
                    }
                GUILayout.EndScrollView();
                GUI.enabled = true;
                if (!string.IsNullOrEmpty(msg)) GUILayout.Label(msg);
                if (GUILayout.Button("もどる")) page = Page.Top;
            }
            else
            {
                GUILayout.BeginHorizontal(); GUILayout.Label("名前", GUILayout.Width(fs * 4)); nick = GUILayout.TextField(nick ?? "", 12); GUILayout.EndHorizontal();
                GUILayout.Label("見回しの速さ " + Settings.Cur.lookSensitivity.ToString("0.0"));
                Settings.Cur.lookSensitivity = GUILayout.HorizontalSlider(Settings.Cur.lookSensitivity, .3f, 3f);
                if (GUILayout.Button("保存してもどる")) { Settings.Cur.nickname = Settings.CleanName(nick); nick = Settings.Cur.nickname; Settings.Save(); page = Page.Top; }
            }
            GUILayout.EndArea();
        }

        async void RefreshRooms()
        {
            if (SessionManager.I == null || Backend.I == null || !Backend.I.Ready) return;
            try { rooms = await SessionManager.I.List(); } catch { rooms = null; }
        }

        /// <summary>ゲーム中にタイトルへもどる（メニューから呼ぶ）。</summary>
        public void BackToTitle() { page = Page.Top; Show(true); }
    }
}
