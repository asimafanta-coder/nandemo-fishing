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
        enum Page { Top, Online, Settings, Account }
        Page page; bool shown = true, busy; string code = "", msg = "", nick; Vector2 scroll;
        IList<ISessionInfo> rooms;
        // アカウント・二段階認証
        string user = "", pass = "", pass2 = "", code2fa = "", setupSecret, setupUri; List<string> backupCodes; bool need2fa;

        void Start()
        {
            nick = Settings.Cur.nickname; Show(true);
            if (SessionManager.I) SessionManager.I.Status += m => msg = m;
            if (Backend.I) Backend.I.Needs2fa += () => need2fa = true;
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
            if (need2fa) { Draw2faGate(); return; }   // コードを入れるまでほかの操作はできない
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
                if (GUILayout.Button("アカウント・二段階認証", GUILayout.Height(fs * 2.4f))) { page = Page.Account; msg = ""; }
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
            else if (page == Page.Account) DrawAccount(fs);
            else
            {
                GUILayout.BeginHorizontal(); GUILayout.Label("名前", GUILayout.Width(fs * 4)); nick = GUILayout.TextField(nick ?? "", 12); GUILayout.EndHorizontal();
                GUILayout.Label("見回しの速さ " + Settings.Cur.lookSensitivity.ToString("0.0"));
                Settings.Cur.lookSensitivity = GUILayout.HorizontalSlider(Settings.Cur.lookSensitivity, .3f, 3f);
                if (GUILayout.Button("保存してもどる")) { Settings.Cur.nickname = Settings.CleanName(nick); nick = Settings.Cur.nickname; Settings.Save(); page = Page.Top; }
            }
            GUILayout.EndArea();
        }

        // ---------- アカウント ----------
        void DrawAccount(float fs)
        {
            var b = Backend.I; var p = b ? b.Profile : null; GUI.enabled = !busy && b != null && b.Ready;
            GUILayout.Label(b != null && b.SignedInWithPassword ? "ログイン中：" + b.Username : "いまはゲスト（この端末だけ）。ユーザー名とパスワードをつけると、ほかの端末でも同じデータで遊べる。");
            if (b == null || !b.SignedInWithPassword)
            {
                GUILayout.BeginHorizontal(); GUILayout.Label("ユーザー名", GUILayout.Width(fs * 7)); user = GUILayout.TextField(user, 20); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Label("パスワード", GUILayout.Width(fs * 7)); pass = GUILayout.PasswordField(pass, '●', 30); GUILayout.EndHorizontal();
                GUILayout.Label("パスワードは8〜30文字で、大文字・小文字・数字・記号を1つずつ以上");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("いまのデータに付ける")) Do(() => b.LinkPassword(user, pass), "付けた！ ほかの端末でもこのユーザー名でログインできる");
                if (GUILayout.Button("ログイン")) Do(() => b.SignIn(user, pass), "ログインした");
                GUILayout.EndHorizontal();
            }
            else if (GUILayout.Button("ログアウト（ゲストにもどる）")) Do(() => b.SignOutToGuest(), "ログアウトした");

            GUILayout.Space(fs * .6f); GUILayout.Label("— 二段階認証（認証アプリの6けたのコード） —");
            if (p != null && p.has2fa)
            {
                GUILayout.Label("オン。新しい端末やログインのたびにコードを聞かれる（同じ端末は30日間聞かれない）。");
                if (GUILayout.Button("ほかの端末の確認をすべて取り消す")) Do(() => b.TotpForgetOtherDevices(), "ほかの端末は、次にコードを入れるまで遊べない");
                GUILayout.BeginHorizontal(); GUILayout.Label("コード", GUILayout.Width(fs * 4)); code2fa = GUILayout.TextField(code2fa, 9);
                if (GUILayout.Button("オフにする", GUILayout.Width(fs * 7))) Do(() => b.TotpDisable(code2fa), "二段階認証をオフにした"); GUILayout.EndHorizontal();
            }
            else if (setupSecret == null)
            {
                if (b != null && !b.SignedInWithPassword) GUILayout.Label("先にユーザー名とパスワードを付けるのがおすすめ（ゲストのままだと、端末をなくすとデータも消える）");
                if (GUILayout.Button("二段階認証を設定する")) Do(async () => { var r = await b.TotpBegin(); setupSecret = r.secret; setupUri = r.uri; }, "");
            }
            else
            {
                GUILayout.Label("① スマホの認証アプリ（Google Authenticator など）で「キーを入力」を選び、次の鍵を入れる");
                GUILayout.TextField(setupSecret.Length > 0 ? string.Join(" ", Split4(setupSecret)) : "");
                if (GUILayout.Button("鍵をコピー")) { GUIUtility.systemCopyBuffer = setupSecret; msg = "コピーした"; }
                if (GUILayout.Button("登録用リンク（otpauth://）をコピー")) { GUIUtility.systemCopyBuffer = setupUri; msg = "コピーした。QRコードにして読み取ってもいい"; }
                GUILayout.Label("② アプリに出た6けたのコードを入れる");
                GUILayout.BeginHorizontal(); code2fa = GUILayout.TextField(code2fa, 6);
                if (GUILayout.Button("オンにする", GUILayout.Width(fs * 7))) Do(async () => { backupCodes = await b.TotpConfirm(code2fa); setupSecret = null; code2fa = ""; }, "二段階認証をオンにした！");
                GUILayout.EndHorizontal();
            }
            if (backupCodes != null)
            {
                GUILayout.Label("バックアップコード（スマホをなくしたとき用。1回ずつ使える。紙に書いて大事にしまっておく。この画面でしか見られない）");
                GUILayout.TextArea(string.Join("\n", backupCodes));
                if (GUILayout.Button("コピーしてとじる")) { GUIUtility.systemCopyBuffer = string.Join("\n", backupCodes); backupCodes = null; }
            }
            GUI.enabled = true;
            if (!string.IsNullOrEmpty(msg)) GUILayout.Label(msg);
            if (GUILayout.Button("もどる")) { page = Page.Top; setupSecret = null; pass = ""; }
        }
        static IEnumerable<string> Split4(string s) { for (int i = 0; i < s.Length; i += 4) yield return s.Substring(i, Mathf.Min(4, s.Length - i)); }

        async void Do(System.Func<Task> job, string ok)
        {
            if (busy) return; busy = true; msg = "…";
            try { await job(); msg = ok; } catch (System.Exception e) { msg = AuthMessage(e); }
            busy = false;
        }
        static string AuthMessage(System.Exception e)
        {
            var m = e.Message ?? "";
            if (m.Contains("msg:")) return m.Substring(m.IndexOf("msg:") + 4).Trim();
            if (m.Contains("password", System.StringComparison.OrdinalIgnoreCase)) return "パスワードの形がちがう（8〜30文字・大文字・小文字・数字・記号）か、まちがっている";
            if (m.Contains("username", System.StringComparison.OrdinalIgnoreCase)) return "ユーザー名が使えない（3〜20文字、もう使われている、など）";
            return "うまくいかなかった：" + m;
        }

        /// <summary>二段階認証のコードを入れる画面。入れるまでゲームは進まない。</summary>
        void Draw2faGate()
        {
            int fs = Mathf.Max(18, Screen.height / 40); GUI.skin.label.fontSize = GUI.skin.button.fontSize = GUI.skin.textField.fontSize = fs;
            GUI.color = new Color(0, 0, 0, .85f); GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = Color.white;
            float w = Mathf.Min(520, Screen.width - 40); GUILayout.BeginArea(new Rect((Screen.width - w) / 2, Screen.height * .25f, w, Screen.height * .6f), GUI.skin.box);
            GUILayout.Label("二段階認証");
            GUILayout.Label("認証アプリの6けたのコード（またはバックアップコード）を入れてね");
            code2fa = GUILayout.TextField(code2fa, 9);
            GUI.enabled = !busy;
            if (GUILayout.Button("確認", GUILayout.Height(fs * 2))) Do(async () => { await Backend.I.TotpVerify(code2fa); code2fa = ""; need2fa = Backend.I.Profile.needs2fa; }, "確認できた");
            if (GUILayout.Button("ログアウトする")) Do(async () => { await Backend.I.SignOutToGuest(); need2fa = false; }, "");
            GUI.enabled = true;
            if (!string.IsNullOrEmpty(msg)) GUILayout.Label(msg);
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
