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
            try { return await CloudCodeService.Instance.CallModuleEndpointAsync<T>(Module, fn, args ?? new Dictionary<string, object>()); }
            catch (CloudCodeException e) { Debug.LogWarning(fn + ": " + e.Message); Error?.Invoke(ServerMessage(e.Message)); throw; }
        }
        static string ServerMessage(string raw)
        {
            // Cloud Code のエラー文の中から「msg:」以降（サーバーが作った日本語）を取り出す
            int i = raw.IndexOf("msg:", StringComparison.Ordinal); return i >= 0 ? raw.Substring(i + 4).Trim() : "うまくいかなかった";
        }
        void Set(PlayerProfile p) { if (p == null) return; Profile = p; ProfileChanged?.Invoke(p); }

        public async Task Refresh() => Set(await Call<PlayerProfile>("GetProfile"));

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
