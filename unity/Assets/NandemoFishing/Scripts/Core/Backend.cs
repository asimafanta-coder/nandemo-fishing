// サーバーとのやりとり（Unity Gaming Services）。
// ・ログイン：匿名ログイン（あとで Apple / Google / Steam ログインに変えられる）
// ・お金・釣果・持ち物は「サーバーの Cloud Code」だけが書きかえる。クライアントは「お願い」を送るだけ。
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NandemoFishing.Shared;
using Unity.Services.Authentication;
using Unity.Services.CloudCode;
using Unity.Services.Core;
using UnityEngine;

namespace NandemoFishing
{
    [Serializable] public class RecordEntry { public string fishId; public int count; public float maxKg; }
    [Serializable] public class CountEntry { public string id; public int count; }

    /// <summary>サーバーが返すプレイヤーの全データ（読むだけ。ここを書きかえてもサーバーには反映されない）。</summary>
    [Serializable] public class PlayerProfile
    {
        public int money;
        public List<RecordEntry> records = new List<RecordEntry>();
        public List<string> owned = new List<string>();
        public List<CountEntry> baits = new List<CountEntry>();
        public List<CountEntry> materials = new List<CountEntry>();
        public List<string> achievements = new List<string>();
        public List<string> injured = new List<string>();
        public string title = "";
        public int battleWins, pvpWins, junk; public float maxKg;
        public bool has2fa, needs2fa;   // 二段階認証がオンか／この端末でコードを入れる必要があるか
        public bool Owns(string id) => id.EndsWith("_") || owned.Contains(id);
        public int Count(List<CountEntry> l, string id) { foreach (var e in l) if (e.id == id) return e.count; return 0; }
    }

    [Serializable] public class BiteTicket { public string ticketId, fishId; public float kg, biteDelay, minFight; public int cm, price; }
    [Serializable] public class LandResult { public PlayerProfile profile; public string message; public List<string> newAchievements = new List<string>(); }
    [Serializable] public class BattleTicket { public string battleId, foeId; public ulong seed; public int level; public string arena; }

    public class Backend : MonoBehaviour
    {
        public static Backend I { get; private set; }
        public const string Module = "NandemoFishingModule";
        public PlayerProfile Profile { get; private set; } = new PlayerProfile();
        public bool Ready { get; private set; }
        public event Action<PlayerProfile> ProfileChanged;
        public event Action<string> Error;
        public event Action Needs2fa;   // 二段階認証のコードが必要になったとき（画面でコード入力を出す）

        /// <summary>この端末の番号（ランダム）。二段階認証で「確認ずみの端末」を覚えるのに使う。</summary>
        public static string DeviceId
        {
            get
            {
                var id = PlayerPrefs.GetString("nandemo.device", "");
                if (id.Length < 16) { id = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); PlayerPrefs.SetString("nandemo.device", id); PlayerPrefs.Save(); }
                return id;
            }
        }
        public bool SignedInWithPassword => AuthenticationService.Instance.IsSignedIn && !string.IsNullOrEmpty(AuthenticationService.Instance.PlayerInfo?.Username);
        public string Username => AuthenticationService.Instance.PlayerInfo?.Username;

        async void Awake()
        {
            if (I != null) { Destroy(gameObject); return; }
            I = this; DontDestroyOnLoad(gameObject);
            try
            {
                await UnityServices.InitializeAsync();
                if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
                await Refresh(); Ready = true;
            }
            catch (Exception e) { Debug.LogException(e); Error?.Invoke("サーバーにつながらない。通信を確認してね"); }
        }

        async Task<T> Call<T>(string fn, Dictionary<string, object> args = null)
        {
            args ??= new Dictionary<string, object>(); args["deviceId"] = DeviceId;   // どの関数にも端末の番号をつける
            try { return await CloudCodeService.Instance.CallModuleEndpointAsync<T>(Module, fn, args); }
            catch (CloudCodeException e) { Debug.LogWarning(fn + ": " + e.Message); var m = ServerMessage(e.Message); if (m.Contains("二段階認証")) Needs2fa?.Invoke(); Error?.Invoke(m); throw; }
        }
        static string ServerMessage(string raw)
        {
            // Cloud Code のエラー文の中から「msg:」以降（サーバーが作った日本語）を取り出す
            int i = raw.IndexOf("msg:", StringComparison.Ordinal); return i >= 0 ? raw.Substring(i + 4).Trim() : "うまくいかなかった";
        }
        void Set(PlayerProfile p) { if (p == null) return; Profile = p; ProfileChanged?.Invoke(p); if (p.needs2fa) Needs2fa?.Invoke(); }

        public async Task Refresh() => Set(await Call<PlayerProfile>("GetProfile"));

        // ---------- アカウント（ユーザー名とパスワード） ----------
        // ユーザー名：3〜20文字（英数字と . - @ _）。パスワード：8〜30文字で、大文字・小文字・数字・記号をそれぞれ1つ以上。
        /// <summary>いまの（匿名の）データに、ユーザー名とパスワードをつける。ほかの端末からも同じデータで遊べるようになる。</summary>
        public async Task LinkPassword(string user, string pass) { await AuthenticationService.Instance.AddUsernamePasswordAsync(user, pass); await Refresh(); }
        public async Task SignUp(string user, string pass) { AuthenticationService.Instance.SignOut(true); await AuthenticationService.Instance.SignUpWithUsernamePasswordAsync(user, pass); await Refresh(); }
        public async Task SignIn(string user, string pass) { AuthenticationService.Instance.SignOut(true); await AuthenticationService.Instance.SignInWithUsernamePasswordAsync(user, pass); await Refresh(); }
        public async Task ChangePassword(string cur, string next) => await AuthenticationService.Instance.UpdatePasswordAsync(cur, next);
        public async Task SignOutToGuest() { AuthenticationService.Instance.SignOut(true); AuthenticationService.Instance.ClearSessionToken(); await AuthenticationService.Instance.SignInAnonymouslyAsync(); await Refresh(); }

        // ---------- 二段階認証 ----------
        [Serializable] public class TotpSetup { public string secret, uri; }
        /// <summary>設定を始める：認証アプリに入れる「鍵」と、QRコード用のURIが返る。</summary>
        public Task<TotpSetup> TotpBegin() => Call<TotpSetup>("TotpBegin", new Dictionary<string, object> { { "account", Username ?? Settings.Cur.nickname } });
        /// <summary>認証アプリのコードを入れてオンにする。バックアップコード（8個）が1回だけ返る。</summary>
        public async Task<List<string>> TotpConfirm(string code) { var r = await Call<List<string>>("TotpConfirm", new Dictionary<string, object> { { "code", code } }); await Refresh(); return r; }
        /// <summary>この端末で遊ぶためにコードを入れる（30日間は聞かれない）。</summary>
        public async Task TotpVerify(string code) => Set(await Call<PlayerProfile>("TotpVerify", new Dictionary<string, object> { { "code", code } }));
        public async Task TotpDisable(string code) => Set(await Call<PlayerProfile>("TotpDisable", new Dictionary<string, object> { { "code", code } }));
        public async Task TotpForgetOtherDevices() => Set(await Call<PlayerProfile>("TotpForgetOtherDevices"));

        /// <summary>投げて着水したら呼ぶ。サーバーが魚と重さを抽選して「当たり券」を返す。</summary>
        public Task<BiteTicket> RequestBite(RollContext c) => Call<BiteTicket>("RequestBite", new Dictionary<string, object> {
            { "locationId", c.locationId }, { "pointIndex", c.pointIndex }, { "castDistance", c.castDistance },
            { "tackleId", c.tackleId }, { "hookId", c.hookId }, { "boatRank", c.boatRank }, { "vmode", (int)c.vmode } });

        public async Task<LandResult> LandFish(string ticketId, bool keep)
        { var r = await Call<LandResult>("LandFish", new Dictionary<string, object> { { "ticketId", ticketId }, { "keep", keep } }); Set(r.profile); return r; }
        public Task LoseFish(string ticketId) => Call<string>("LoseFish", new Dictionary<string, object> { { "ticketId", ticketId } });

        public async Task Buy(string itemId) => Set(await Call<PlayerProfile>("Buy", new Dictionary<string, object> { { "itemId", itemId } }));
        public async Task Craft(string rodId) => Set(await Call<PlayerProfile>("Craft", new Dictionary<string, object> { { "rodId", rodId } }));
        public async Task<string> Pickup(string locationId)
        { var r = await Call<LandResult>("PickupMaterial", new Dictionary<string, object> { { "locationId", locationId } }); Set(r.profile); return r.message; }
        /// <summary>開発用：Web版のセーブを読みこむ（管理者キーが必要。エディタのメニューから呼ぶ）。</summary>
        public async Task ImportWebSave(string json, string adminKey) => Set(await Call<PlayerProfile>("ImportWebSave", new Dictionary<string, object> { { "json", json }, { "adminKey", adminKey } }));
        public async Task SetTitle(string title) => Set(await Call<PlayerProfile>("SetTitle", new Dictionary<string, object> { { "title", title } }));

        public Task<BattleTicket> StartAiBattle(string arena, string fishId, int level) => Call<BattleTicket>("StartAiBattle",
            new Dictionary<string, object> { { "arena", arena }, { "fishId", fishId }, { "level", level } });
        public async Task<LandResult> SubmitAiBattle(string battleId, List<BattleInput> inputs)
        {
            var r = await Call<LandResult>("SubmitAiBattle", new Dictionary<string, object> { { "battleId", battleId }, { "inputs", InputCodec.Encode(inputs) } });
            Set(r.profile); return r;
        }
    }
}
