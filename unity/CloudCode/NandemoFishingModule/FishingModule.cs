// サーバー側（Unity Cloud Code）。ここだけが「お金・釣果・持ち物」を書きかえられる。
// データは Cloud Save の「保護データ（Protected）」に入れる：プレイヤー本人のアプリからは読めても書けない。
// ※ Cloud Code / Cloud Save の API 名はバージョンで少し変わることがあります。動かないときは README の確認手順を見てください。
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NandemoFishing.Shared;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;
using Unity.Services.CloudSave.Model;

namespace NandemoFishing.Server
{
    public class ModuleConfig : ICloudCodeSetup
    {
        public void Setup(ICloudCodeConfig config) { config.Dependencies.AddSingleton(GameApiClient.Create()); }
    }

    // ---- 保存するデータ（クライアントの PlayerProfile と同じ形） ----
    public class RecordEntry { public string fishId; public int count; public float maxKg; }
    public class CountEntry { public string id; public int count; }
    public class PendingCatch { public string id, fishId; public float kg, biteDelay, minFight; public int cm, price; public long issued; }
    public class TrustedDevice { public string hash; public long until; }
    public class PendingBattle { public string id, arena, fishId, foeId; public int level; public ulong seed; public long issued; }
    public class PlayerProfile
    {
        public int money; public List<RecordEntry> records = new(); public List<string> owned = new(); public List<CountEntry> baits = new(); public List<CountEntry> materials = new();
        public List<string> achievements = new(); public List<string> injured = new(); public string title = ""; public int battleWins, pvpWins, junk; public float maxKg;
        public bool has2fa, needs2fa;   // クライアントに返す表示用
        public string totpSecret, totpPending; public long totpLastStep = -1; public List<string> backupCodes = new(); public List<TrustedDevice> trusted = new(); public int failCount; public long failUntil;
        public PendingCatch pending; public PendingBattle battle; public long lastBite, lastPickup; public int pickupsToday; public long pickupDay; public string lastPvpSeed = "";
    }
    public class BiteTicket { public string ticketId, fishId; public float kg, biteDelay, minFight; public int cm, price; }
    public class LandResult { public PlayerProfile profile; public string message; public List<string> newAchievements = new(); }
    public class BattleTicket { public string battleId, foeId; public ulong seed; public int level; public string arena; }

    public class FishingModule
    {
        const string Key = "profile";
        // 対人戦の署名用の秘密の鍵。必ず自分だけの長い文字列に変えること。専用サーバーの環境変数 NANDEMO_BATTLE_SECRET にも同じものを入れる。
        const string BattleSecret = "CHANGE-ME-to-a-long-random-secret";
        // テストデータの読みこみ（ImportWebSave）用の管理者キー。これも自分だけの文字列に変え、アプリには入れない（Unity エディタにだけ入れる）。
        const string AdminKey = "CHANGE-ME-admin-key";
        static readonly JsonSerializerOptions J = new() { IncludeFields = true, PropertyNameCaseInsensitive = true };
        static GameDb db;
        static GameDb Db => db ??= LoadDb();

        static T Res<T>(string name)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Data." + name + ".json");
            return JsonSerializer.Deserialize<T>(s, J);
        }
        static GameDb LoadDb() => GameDb.Build(Res<FishList>("fish"), Res<LocationList>("locations"), Res<GearData>("gear"), Res<CraftData>("craft"), Res<BattleData>("battle"), Res<AchievementList>("achievements"));

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        static Exception Fail(string msg) => new Exception("msg:" + msg);   // クライアントにはこの日本語が出る
        static ulong SecureSeed() { var b = RandomNumberGenerator.GetBytes(8); return BitConverter.ToUInt64(b, 0); }

        // ---- Cloud Save（保護データ）の読み書き ----
        static async Task<PlayerProfile> Load(IExecutionContext ctx, IGameApiClient api, string playerId = null)
        {
            var r = await api.CloudSaveData.GetProtectedItemsAsync(ctx, ctx.ServiceToken, ctx.ProjectId, playerId ?? ctx.PlayerId, new List<string> { Key });
            var item = r.Data.Results.FirstOrDefault();
            return item == null ? new PlayerProfile() : JsonSerializer.Deserialize<PlayerProfile>(item.Value.ToString(), J) ?? new PlayerProfile();
        }
        static Task Save(IExecutionContext ctx, IGameApiClient api, PlayerProfile p, string playerId = null)
            => api.CloudSaveData.SetProtectedItemAsync(ctx, ctx.ServiceToken, ctx.ProjectId, playerId ?? ctx.PlayerId, new SetItemBody(Key, JsonSerializer.Serialize(p, J)));
        // 当たり券の中身・二段階認証の秘密の鍵などは返さない（コピーを作ってから消す）
        static PlayerProfile Public(PlayerProfile p, string deviceId = null)
        {
            var c = JsonSerializer.Deserialize<PlayerProfile>(JsonSerializer.Serialize(p, J), J);
            c.has2fa = !string.IsNullOrEmpty(p.totpSecret); c.needs2fa = c.has2fa && !Trusted(p, deviceId);
            c.pending = null; c.battle = null; c.totpSecret = null; c.totpPending = null; c.backupCodes = null; c.trusted = null; return c;
        }

        // ---------- 二段階認証 ----------
        static bool Trusted(PlayerProfile p, string deviceId)
        {
            if (string.IsNullOrEmpty(p.totpSecret)) return true;
            if (string.IsNullOrEmpty(deviceId) || deviceId.Length < 16) return false;
            var h = Totp.Hash(deviceId); return p.trusted.Any(t => t.hash == h && t.until > Now);
        }
        /// <summary>二段階認証をオンにしている人は、確認ずみの端末からしか遊べない（乗っ取られても、お金や魚を動かせない）。</summary>
        static async Task<PlayerProfile> Guard(IExecutionContext ctx, IGameApiClient api, string deviceId)
        {
            var p = await Load(ctx, api);
            if (!Trusted(p, deviceId)) throw Fail("二段階認証のコードを入れてね");
            return p;
        }
        static bool CheckCode(PlayerProfile p, string secretB32, string code)
        {
            if (p.failUntil > Now) throw Fail("まちがいが多いので、10分たってからもう一度ためしてね");
            long st = Totp.Verify(Totp.FromBase32(secretB32), code, DateTime.UtcNow, p.totpLastStep);
            if (st >= 0) { p.totpLastStep = st; p.failCount = 0; return true; }
            var bh = Totp.Hash((code ?? "").Replace("-", "").Replace(" ", "").ToUpperInvariant());   // バックアップコード（1回だけ使える）
            if (p.backupCodes.Contains(bh)) { p.backupCodes.Remove(bh); p.failCount = 0; return true; }
            if (++p.failCount >= 5) { p.failCount = 0; p.failUntil = Now + 600000; }
            return false;
        }

        /// <summary>設定を始める：秘密の鍵を作り、認証アプリに登録するための文字列とURIを返す。</summary>
        [CloudCodeFunction("TotpBegin")]
        public async Task<Dictionary<string, string>> TotpBegin(IExecutionContext ctx, IGameApiClient api, string deviceId, string account)
        {
            var p = await Load(ctx, api);
            if (!string.IsNullOrEmpty(p.totpSecret) && !Trusted(p, deviceId)) throw Fail("二段階認証のコードを入れてね");
            var b32 = Totp.ToBase32(Totp.NewSecret()); p.totpPending = b32; await Save(ctx, api, p);
            var name = string.IsNullOrWhiteSpace(account) ? "player" : account.Trim();
            return new Dictionary<string, string> { { "secret", b32 }, { "uri", Totp.Uri(b32, name.Length > 20 ? name.Substring(0, 20) : name) } };
        }

        /// <summary>認証アプリのコードで確かめて、オンにする。バックアップコード8個を1回だけ返す。</summary>
        [CloudCodeFunction("TotpConfirm")]
        public async Task<List<string>> TotpConfirm(IExecutionContext ctx, IGameApiClient api, string deviceId, string code)
        {
            var p = await Load(ctx, api);
            if (string.IsNullOrEmpty(p.totpPending)) throw Fail("先に「設定を始める」を押してね");
            p.totpLastStep = -1;
            if (!CheckCode(p, p.totpPending, code)) { await Save(ctx, api, p); throw Fail("コードがちがう"); }
            p.totpSecret = p.totpPending; p.totpPending = null;
            var codes = new List<string>(); p.backupCodes.Clear(); var rng = new Rng(SecureSeed()); const string A = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            for (int i = 0; i < 8; i++) { var c = ""; for (int j = 0; j < 8; j++) c += A[rng.Next(A.Length)]; codes.Add(c.Substring(0, 4) + "-" + c.Substring(4)); p.backupCodes.Add(Totp.Hash(c)); }
            p.trusted.RemoveAll(t => t.until < Now); if (!string.IsNullOrEmpty(deviceId) && deviceId.Length >= 16) p.trusted.Add(new TrustedDevice { hash = Totp.Hash(deviceId), until = Now + 30L * 86400000 });
            await Save(ctx, api, p); return codes;
        }

        /// <summary>新しい端末やログインのたびに：コード（またはバックアップコード）を確かめて、この端末を30日間「確認ずみ」にする。</summary>
        [CloudCodeFunction("TotpVerify")]
        public async Task<PlayerProfile> TotpVerify(IExecutionContext ctx, IGameApiClient api, string deviceId, string code)
        {
            var p = await Load(ctx, api);
            if (string.IsNullOrEmpty(p.totpSecret)) return Public(p, deviceId);
            if (string.IsNullOrEmpty(deviceId) || deviceId.Length < 16) throw Fail("端末の情報がおかしい");
            if (!CheckCode(p, p.totpSecret, code)) { await Save(ctx, api, p); throw Fail("コードがちがう"); }
            var h = Totp.Hash(deviceId); p.trusted.RemoveAll(t => t.until < Now || t.hash == h);
            p.trusted.Add(new TrustedDevice { hash = h, until = Now + 30L * 86400000 }); if (p.trusted.Count > 10) p.trusted.RemoveAt(0);
            await Save(ctx, api, p); return Public(p, deviceId);
        }

        /// <summary>オフにする（コードが必要）。確認ずみの端末もすべて忘れる。</summary>
        [CloudCodeFunction("TotpDisable")]
        public async Task<PlayerProfile> TotpDisable(IExecutionContext ctx, IGameApiClient api, string deviceId, string code)
        {
            var p = await Load(ctx, api);
            if (string.IsNullOrEmpty(p.totpSecret)) return Public(p, deviceId);
            if (!CheckCode(p, p.totpSecret, code)) { await Save(ctx, api, p); throw Fail("コードがちがう"); }
            p.totpSecret = null; p.backupCodes.Clear(); p.trusted.Clear(); await Save(ctx, api, p); return Public(p, deviceId);
        }

        /// <summary>ほかの端末の「確認ずみ」をすべて取り消す（この端末だけ残す）。乗っ取りが心配なとき用。</summary>
        [CloudCodeFunction("TotpForgetOtherDevices")]
        public async Task<PlayerProfile> TotpForgetOtherDevices(IExecutionContext ctx, IGameApiClient api, string deviceId)
        {
            var p = await Guard(ctx, api, deviceId); var h = Totp.Hash(deviceId ?? "");
            p.trusted.RemoveAll(t => t.hash != h); await Save(ctx, api, p); return Public(p, deviceId);
        }


        static bool Owns(PlayerProfile p, string id) => string.IsNullOrEmpty(id) || id.EndsWith("_") || p.owned.Contains(id);
        static int Count(List<CountEntry> l, string id) => l.FirstOrDefault(e => e.id == id)?.count ?? 0;
        static void Add(List<CountEntry> l, string id, int n) { var e = l.FirstOrDefault(x => x.id == id); if (e == null) l.Add(new CountEntry { id = id, count = n }); else e.count += n; l.RemoveAll(x => x.count <= 0); }

        [CloudCodeFunction("GetProfile")]
        public async Task<PlayerProfile> GetProfile(IExecutionContext ctx, IGameApiClient api, string deviceId)
        {
            var p = await Load(ctx, api); var pub = Public(p, deviceId);
            if (pub.needs2fa) return new PlayerProfile { has2fa = true, needs2fa = true };   // コードを入れるまで中身は見せない
            return pub;
        }

        // ---------- 釣り ----------
        [CloudCodeFunction("RequestBite")]
        public async Task<BiteTicket> RequestBite(IExecutionContext ctx, IGameApiClient api, string deviceId, string locationId, int pointIndex, float castDistance, string tackleId, string hookId, int boatRank, int vmode)
        {
            var p = await Guard(ctx, api, deviceId);
            if (Now - p.lastBite < 2000) throw Fail("ちょっと待ってから投げよう");
            if (!Db.LocById.TryGetValue(locationId ?? "", out var loc) || locationId == "deep") throw Fail("その釣り場はない");
            if (pointIndex < 0 || pointIndex >= loc.points.Length) pointIndex = 0;
            castDistance = Math.Clamp(castDistance, 0, 120);
            if (!Db.GearById.TryGetValue(tackleId ?? "", out var tk)) throw Fail("仕掛けがおかしい");
            if (tk.kind == "bait" && tackleId != "b_") { if (Count(p.baits, tackleId) <= 0) throw Fail("エサがない"); Add(p.baits, tackleId, -1); }
            else if (tk.kind == "lure" && !Owns(p, tackleId)) throw Fail("そのルアーを持っていない");
            if (!Owns(p, hookId)) throw Fail("その針を持っていない");
            int bestBoat = -1; for (int i = 0; i < Db.Gear.boats.Length; i++) if (p.owned.Contains(Db.Gear.boats[i].id)) bestBoat = i;
            boatRank = Math.Min(boatRank, bestBoat);
            var vm = (VerticalMode)Math.Clamp(vmode, 0, 3);
            if (vm == VerticalMode.Deep && !(locationId == "sea" && boatRank >= 0 && p.owned.Contains("rd") && p.owned.Contains("cd"))) vm = VerticalMode.None;
            if ((vm == VerticalMode.Ice || vm == VerticalMode.Hole) && !p.owned.Contains("rhole")) vm = VerticalMode.None;
            if (vm == VerticalMode.Ice && locationId != "ice") vm = VerticalMode.None;
            if (vm == VerticalMode.Hole && locationId != "sea") vm = VerticalMode.None;
            if (locationId == "ice" && vm != VerticalMode.Ice) throw Fail("氷の上では穴釣り竿が必要");

            var now = DateTime.UtcNow; var rng = new Rng(SecureSeed());
            var ctxR = new RollContext { locationId = locationId, pointIndex = pointIndex, timeOfDay = TideClock.TimeOfDay(TideClock.GameClockMinutes(now)), castDistance = castDistance, tackleId = tackleId, hookId = hookId, boatRank = boatRank, vmode = vm };
            var roll = FishRoller.Roll(Db, ctxR, rng) ?? throw Fail("ここでは何も釣れない");
            int rk = Math.Max(0, tk.rank); double tide = locationId == "sea" ? TideClock.BiteRate(now) : 1;
            float biteDelay = (float)((3 + rng.Value * 8) * (1 - .07 * rk) / tide / TideClock.ActivityRate(now));
            var f = Db.FishById[roll.fishId];
            float minFight = Math.Clamp(1.5f + (float)Math.Pow(roll.kg, .35) * f.strength * 3f, 1.5f, 40f);   // 重い・強い魚ほど最低限のやり取り時間が長い
            p.pending = new PendingCatch { id = Guid.NewGuid().ToString("N"), fishId = roll.fishId, kg = roll.kg, cm = roll.cm, price = roll.price, issued = Now, biteDelay = biteDelay, minFight = minFight };
            p.lastBite = Now; await Save(ctx, api, p);
            return new BiteTicket { ticketId = p.pending.id, fishId = roll.fishId, kg = roll.kg, cm = roll.cm, price = roll.price, biteDelay = biteDelay, minFight = minFight };
        }

        [CloudCodeFunction("LandFish")]
        public async Task<LandResult> LandFish(IExecutionContext ctx, IGameApiClient api, string deviceId, string ticketId, bool keep)
        {
            var p = await Guard(ctx, api, deviceId); var c = p.pending;
            if (c == null || c.id != ticketId) throw Fail("その魚は記録できない");
            double sec = (Now - c.issued) / 1000.0;
            if (sec < c.biteDelay + c.minFight * .8) throw Fail("早すぎる取り込み（記録しませんでした）");   // 一瞬で釣り上げるズルを防ぐ
            if (sec > 900) { p.pending = null; await Save(ctx, api, p); throw Fail("時間がたちすぎた"); }
            var f = Db.FishById[c.fishId]; p.pending = null;
            var r = p.records.FirstOrDefault(x => x.fishId == f.id); if (r == null) p.records.Add(r = new RecordEntry { fishId = f.id });
            r.count++; r.maxKg = Math.Max(r.maxKg, c.kg);
            if (f.IsJunk) p.junk++; else if (!f.IsWeed) p.maxKg = Math.Max(p.maxKg, c.kg);
            p.injured.Remove(f.id);
            string msg = keep ? $"{f.name}を {c.price:N0} 円で売った" : $"{f.name}を逃がした";
            if (keep) p.money += c.price;
            var got = CheckAchievements(p); await Save(ctx, api, p);
            return new LandResult { profile = Public(p, deviceId), message = msg, newAchievements = got };
        }

        [CloudCodeFunction("LoseFish")]
        public async Task<string> LoseFish(IExecutionContext ctx, IGameApiClient api, string deviceId, string ticketId)
        { var p = await Guard(ctx, api, deviceId); if (p.pending?.id == ticketId) { p.pending = null; await Save(ctx, api, p); } return "ok"; }

        // ---------- 買い物・クラフト・材料 ----------
        [CloudCodeFunction("Buy")]
        public async Task<PlayerProfile> Buy(IExecutionContext ctx, IGameApiClient api, string deviceId, string itemId)
        {
            var p = await Guard(ctx, api, deviceId); int price; Action give;
            var g = Db.Gear; var all = g.rods.Concat(g.reels).Concat(g.hooks).Concat(g.lures).Concat(g.baits).FirstOrDefault(x => x.id == itemId);
            var boat = g.boats.FirstOrDefault(x => x.id == itemId); var tool = g.tools.FirstOrDefault(x => x.id == itemId);
            var mat = Db.Craft.materials.FirstOrDefault(x => x.id == itemId); var cr = Db.Craft.rods.FirstOrDefault(x => x.id == itemId);
            if (all != null && all.price > 0) { price = all.price; give = all.kind == "bait" ? () => Add(p.baits, itemId, g.baitPack) : () => p.owned.Add(itemId); if (all.kind != "bait" && p.owned.Contains(itemId)) throw Fail("もう持っている"); }
            else if (boat != null) { price = boat.price; give = () => p.owned.Add(itemId); if (p.owned.Contains(itemId)) throw Fail("もう持っている"); }
            else if (tool != null) { price = tool.price; give = () => p.owned.Add(itemId); if (p.owned.Contains(itemId)) throw Fail("もう持っている"); }
            else if (mat != null) { price = mat.price; give = () => Add(p.materials, itemId, 1); }
            else if (cr != null) { price = cr.price; give = () => p.owned.Add(itemId); if (p.owned.Contains(itemId)) throw Fail("もう持っている"); }
            else throw Fail("その商品はない");
            if (p.money < price) throw Fail("お金が足りない");
            p.money -= price; give(); CheckAchievements(p); await Save(ctx, api, p); return Public(p, deviceId);
        }

        [CloudCodeFunction("Craft")]
        public async Task<PlayerProfile> Craft(IExecutionContext ctx, IGameApiClient api, string deviceId, string rodId)
        {
            var p = await Guard(ctx, api, deviceId); var cr = Db.Craft.rods.FirstOrDefault(x => x.id == rodId) ?? throw Fail("そのレシピはない");
            if (p.owned.Contains(rodId)) throw Fail("もう作ってある");
            foreach (var n in cr.needs) if (Count(p.materials, n.materialId) < n.count) throw Fail("材料が足りない");
            foreach (var n in cr.needs) Add(p.materials, n.materialId, -n.count);
            p.owned.Add(rodId); CheckAchievements(p); await Save(ctx, api, p); return Public(p, deviceId);
        }

        [CloudCodeFunction("PickupMaterial")]
        public async Task<LandResult> PickupMaterial(IExecutionContext ctx, IGameApiClient api, string deviceId, string locationId)
        {
            var p = await Guard(ctx, api, deviceId); long day = Now / 86400000;
            if (p.pickupDay != day) { p.pickupDay = day; p.pickupsToday = 0; }
            if (Now - p.lastPickup < 15000) throw Fail("少し待ってから拾おう");
            if (p.pickupsToday >= 80) throw Fail("今日はもう拾えない（また明日）");
            var sp = Db.Craft.spawns.FirstOrDefault(x => x.location == locationId) ?? throw Fail("ここには材料がない");
            var id = sp.materials[new Rng(SecureSeed()).Next(sp.materials.Length)];
            Add(p.materials, id, 1); p.lastPickup = Now; p.pickupsToday++; await Save(ctx, api, p);
            var nm = Db.Craft.materials.First(m => m.id == id).name;
            return new LandResult { profile = Public(p, deviceId), message = nm + "を拾った" };
        }

        [CloudCodeFunction("SetTitle")]
        public async Task<PlayerProfile> SetTitle(IExecutionContext ctx, IGameApiClient api, string deviceId, string title)
        {
            var p = await Guard(ctx, api, deviceId);
            if (!string.IsNullOrEmpty(title) && !Db.Achievements.Any(a => a.title == title && p.achievements.Contains(a.id))) throw Fail("その称号は持っていない");
            p.title = title ?? ""; await Save(ctx, api, p); return Public(p, deviceId);
        }

        // ---------- 魚バトル（コンピューター戦） ----------
        [CloudCodeFunction("StartAiBattle")]
        public async Task<BattleTicket> StartAiBattle(IExecutionContext ctx, IGameApiClient api, string deviceId, string arena, string fishId, int level)
        {
            var p = await Guard(ctx, api, deviceId);
            if (!Db.ArenaById.TryGetValue(arena ?? "", out var a) || !a.fish.Contains(fishId)) throw Fail("その水域では戦えない");
            if (!p.records.Any(r => r.fishId == fishId)) throw Fail("まだ釣っていない魚は出せない");
            if (p.injured.Contains(fishId)) throw Fail("その魚はけがをしている（もう一度釣ると治る）");
            level = Math.Clamp(level, 0, Db.Battle.levels.Length - 1);
            var pool = a.fish.Select(id => Db.FishById[id]).Where(f => level == 2 || string.IsNullOrEmpty(f.tier)).ToList();
            var rng = new Rng(SecureSeed()); var foe = pool[rng.Next(pool.Count)];
            p.battle = new PendingBattle { id = Guid.NewGuid().ToString("N"), arena = arena, fishId = fishId, foeId = foe.id, level = level, seed = SecureSeed(), issued = Now };
            await Save(ctx, api, p);
            return new BattleTicket { battleId = p.battle.id, foeId = foe.id, seed = p.battle.seed, level = level, arena = arena };
        }

        [CloudCodeFunction("SubmitAiBattle")]
        public async Task<LandResult> SubmitAiBattle(IExecutionContext ctx, IGameApiClient api, string deviceId, string battleId, string inputs)
        {
            var p = await Guard(ctx, api, deviceId); var b = p.battle;
            if (b == null || b.id != battleId) throw Fail("そのバトルは記録できない");
            p.battle = null;
            var list = InputCodec.Decode(inputs ?? "");
            if (list.Count > BattleSim.MaxFrames) throw Fail("バトルが長すぎる");
            double realSec = (Now - b.issued) / 1000.0;
            if (realSec < list.Count / 60.0 * .85) { await Save(ctx, api, p); throw Fail("記録がおかしい（早送り）"); }   // 早送りのズルを防ぐ
            int winner = BattleSim.Replay(Db, b.arena, b.fishId, b.foeId, b.level, b.seed, list);   // サーバーで同じ計算をやり直す
            var lv = Db.Battle.levels[b.level]; string msg;
            if (winner == 0) { p.money += lv.reward; p.battleWins++; msg = $"勝利！ 賞金 {lv.reward:N0} 円"; }
            else { if (!p.injured.Contains(b.fishId)) p.injured.Add(b.fishId); msg = $"{Db.FishById[b.fishId].name}はけがをした（もう一度釣ると治る）"; }
            var got = CheckAchievements(p); await Save(ctx, api, p);
            return new LandResult { profile = Public(p, deviceId), message = msg, newAchievements = got };
        }

        // ---------- 対人戦 ----------
        static string Sign(string body) { using var h = new HMACSHA256(Encoding.UTF8.GetBytes(BattleSecret)); return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(body))); }

        /// <summary>「この人はこの魚を持っていて、けがもしていない」という10分間有効の許可証。</summary>
        [CloudCodeFunction("IssueBattlePass")]
        public async Task<string> IssueBattlePass(IExecutionContext ctx, IGameApiClient api, string deviceId, string fishId)
        {
            var p = await Guard(ctx, api, deviceId);
            if (!p.records.Any(r => r.fishId == fishId) || p.injured.Contains(fishId)) throw Fail("その魚は出せない");
            var body = $"{ctx.PlayerId}|{fishId}|{DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 600}";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(body)) + "." + Sign(body);
        }

        /// <summary>専用サーバーだけが呼ぶ（サービスアカウント＋署名）。サーバーでも計算をやり直してから賞金を渡す。</summary>
        [CloudCodeFunction("ReportPvpResult")]
        public async Task<string> ReportPvpResult(IExecutionContext ctx, IGameApiClient api, string body, string sig)
        {
            if (Sign(body ?? "") != sig) throw Fail("署名が正しくない");
            var f = body.Split('|'); if (f.Length != 9) throw Fail("形がおかしい");
            string arena = f[0], fa = f[1], fb = f[2], pa = f[7], pb = f[8]; ulong seed = ulong.Parse(f[3]); int claimed = int.Parse(f[4]);
            var sim = new BattleSim(Db, arena, fa, fb, 1f, seed); var ia = InputCodec.Decode(f[5]); var ib = InputCodec.Decode(f[6]);
            for (int i = 0; i < Math.Min(ia.Count, ib.Count) && !sim.ended; i++) sim.Step(ia[i], ib[i]);
            if (!sim.ended || sim.winner != claimed || claimed < 0) throw Fail("結果が合わない");
            string winId = claimed == 0 ? pa : pb, loseId = claimed == 0 ? pb : pa, loseFish = claimed == 0 ? fb : fa;
            var w = await Load(ctx, api, winId); if (w.lastPvpSeed == f[3]) return "already";
            w.lastPvpSeed = f[3]; w.money += Db.Battle.pvpReward; w.pvpWins++; w.battleWins++; CheckAchievements(w); await Save(ctx, api, w, winId);
            var l = await Load(ctx, api, loseId); if (!l.injured.Contains(loseFish)) l.injured.Add(loseFish); await Save(ctx, api, l, loseId);
            return "ok";
        }

        // ---------- テストデータの読みこみ（開発用） ----------
        /// <summary>Web版のセーブ（JSON）を、いま呼んでいるプレイヤーのデータに変換して保存する。管理者キーがないと使えない。</summary>
        [CloudCodeFunction("ImportWebSave")]
        public async Task<PlayerProfile> ImportWebSave(IExecutionContext ctx, IGameApiClient api, string deviceId, string json, string adminKey)
        {
            if (AdminKey.StartsWith("CHANGE-ME") || adminKey != AdminKey) throw Fail("管理者キーが正しくない");
            var old = await Load(ctx, api); if (!Trusted(old, deviceId)) throw Fail("二段階認証のコードを入れてね");
            using var d = JsonDocument.Parse(json ?? "{}"); var r = d.RootElement; var p = new PlayerProfile();
            int Int(JsonElement e) => e.ValueKind == JsonValueKind.Number ? (int)Math.Round(e.GetDouble()) : 0;
            if (r.TryGetProperty("money", out var m)) p.money = Math.Max(0, Int(m));
            if (r.TryGetProperty("rec", out var rec) && rec.ValueKind == JsonValueKind.Object)
                foreach (var e in rec.EnumerateObject())
                    if (Db.FishById.ContainsKey(e.Name) && e.Value.TryGetProperty("n", out var n) && e.Value.TryGetProperty("max", out var mx))
                        p.records.Add(new RecordEntry { fishId = e.Name, count = Math.Max(1, Int(n)), maxKg = (float)Math.Round(mx.GetDouble(), 2) });
            bool Known(string id) => Db.GearById.ContainsKey(id) || Db.Gear.boats.Any(b => b.id == id) || Db.Gear.tools.Any(t => t.id == id);
            if (r.TryGetProperty("own", out var own) && own.ValueKind == JsonValueKind.Object)
                foreach (var e in own.EnumerateObject()) if (e.Value.ValueKind == JsonValueKind.True && Known(e.Name) && !p.owned.Contains(e.Name)) p.owned.Add(e.Name);
            if (r.TryGetProperty("bait", out var bait) && bait.ValueKind == JsonValueKind.Object)
                foreach (var e in bait.EnumerateObject()) if (Db.GearById.ContainsKey(e.Name) && Int(e.Value) > 0) Add(p.baits, e.Name, Int(e.Value));
            if (r.TryGetProperty("mat", out var mat) && mat.ValueKind == JsonValueKind.Object)
                foreach (var e in mat.EnumerateObject()) if (Db.Craft.materials.Any(x => x.id == e.Name) && Int(e.Value) > 0) Add(p.materials, e.Name, Int(e.Value));
            if (r.TryGetProperty("ach", out var ach) && ach.ValueKind == JsonValueKind.Object)
                foreach (var e in ach.EnumerateObject()) if (Db.Achievements.Any(a => a.id == e.Name)) p.achievements.Add(e.Name);
            if (r.TryGetProperty("lost", out var lost) && lost.ValueKind == JsonValueKind.Object)
                foreach (var e in lost.EnumerateObject()) if (Db.FishById.ContainsKey(e.Name)) p.injured.Add(e.Name);
            if (r.TryGetProperty("title", out var tt) && tt.ValueKind == JsonValueKind.String) p.title = tt.GetString() ?? "";
            if (r.TryGetProperty("stats", out var st) && st.ValueKind == JsonValueKind.Object)
            {
                if (st.TryGetProperty("bwins", out var bw)) p.battleWins = Int(bw);
                if (st.TryGetProperty("pvpWins", out var pw)) p.pvpWins = Int(pw);
                if (st.TryGetProperty("junk", out var jk)) p.junk = Int(jk);
            }
            foreach (var rr in p.records) { var f = Db.FishById[rr.fishId]; if (!f.IsJunk && !f.IsWeed) p.maxKg = Math.Max(p.maxKg, rr.maxKg); }
            p.totpSecret = old.totpSecret; p.backupCodes = old.backupCodes; p.trusted = old.trusted; p.totpLastStep = old.totpLastStep;   // 二段階認証の設定は引きつぐ
            await Save(ctx, api, p); return Public(p, deviceId);
        }

        // ---------- 称号 ----------
        static List<string> CheckAchievements(PlayerProfile p)
        {
            var got = new List<string>(); int sp = p.records.Count; bool Has(Func<FishDef, bool> fn) => p.records.Any(r => Db.FishById.TryGetValue(r.fishId, out var f) && fn(f));
            int Cnt(Func<FishDef, bool> fn) => p.records.Count(r => Db.FishById.TryGetValue(r.fishId, out var f) && fn(f));
            bool All(Func<FishDef, bool> fn) { var l = Db.Fish.Where(fn).ToList(); return l.Count > 0 && l.All(f => p.records.Any(r => r.fishId == f.id)); }
            bool Complete(string loc) => All(f => f.locations.Contains(loc) && string.IsNullOrEmpty(f.tier) && !f.IsWeed);
            var cond = new Dictionary<string, Func<bool>>
            {
                ["first"] = () => sp >= 1, ["sp10"] = () => sp >= 10, ["sp50"] = () => sp >= 50, ["sp100"] = () => sp >= 100, ["sp200"] = () => sp >= 200,
                ["c_lake"] = () => Complete("lake"), ["c_sea"] = () => Complete("sea"), ["c_river"] = () => Complete("river"), ["c_up"] = () => Complete("upstream"),
                ["c_ice"] = () => Complete("ice"), ["c_amz"] = () => Complete("amazon"), ["c_hb"] = () => Complete("harbor"), ["c_deep"] = () => Complete("deep"),
                ["legend1"] = () => Has(f => f.IsLegend), ["myth"] = () => All(f => f.tier == "myth"), ["ancient"] = () => All(f => f.tier == "ancient"),
                ["whale"] = () => Has(f => f.kind == "whale"), ["shark5"] = () => Cnt(f => f.shark) >= 5, ["crust5"] = () => Cnt(f => f.kind == "crab" || f.kind == "shrimp" || f.kind == "lobster") >= 5,
                ["junk20"] = () => p.junk >= 20, ["kg10"] = () => p.maxKg >= 10, ["kg100"] = () => p.maxKg >= 100, ["t1"] = () => p.maxKg >= 1000,
                ["bat1"] = () => p.battleWins >= 1, ["bat20"] = () => p.battleWins >= 20,
                ["craft1"] = () => Db.Craft.rods.Any(r => p.owned.Contains(r.id)), ["craftall"] = () => Db.Craft.rods.All(r => p.owned.Contains(r.id)),
            };
            foreach (var a in Db.Achievements)
                if (!p.achievements.Contains(a.id) && cond.TryGetValue(a.id, out var c) && c()) { p.achievements.Add(a.id); p.money += a.reward; got.Add(a.name); }
            return got;
        }
    }
}
