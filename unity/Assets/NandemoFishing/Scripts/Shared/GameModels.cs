// Unity にも Cloud Code（サーバー）にも依存しない共通データ型。
// JSON は Assets/NandemoFishing/Resources/Data/*.json（今のWeb版から書き出したもの）。
using System;
using System.Collections.Generic;

namespace NandemoFishing.Shared
{
    [Serializable] public class FishDef
    {
        public string id, name, color1, color2, kind, tier, pattern, battleType;
        public float minKg, maxKg, strength, weight, depth, pricePerKg, heightScale, widthScale, fixedPrice;
        public int[] times;
        public bool shark, jump, predator, night, deadWeight;
        public float lengthMult;
        public string[] locations;
        public bool IsLegend => tier == "legend";
        public bool IsJunk => tier == "junk";
        public bool IsWeed => kind == "weed";
    }
    [Serializable] public class FishList { public FishDef[] items; }

    [Serializable] public class BoostDef { public string fishId; public float mult; }
    [Serializable] public class PointDef { public string name; public float x, z, yaw; public BoostDef[] boosts; }
    [Serializable] public class LaunchDef { public float x, z; }
    [Serializable] public class LocationDef
    {
        public string id, name, description;
        public float flow, spool, castMin, castMult;
        public bool noWater;
        public PointDef[] points;
        public string[] fish;
        public LaunchDef launch;
    }
    [Serializable] public class LocationList { public LocationDef[] items; }

    [Serializable] public class GearDef { public string id, name, kind; public int price, rank; public bool deep, hole, special; }
    [Serializable] public class BoatDef { public string id, name, color; public int price, rank; public float speed, range, length; }
    [Serializable] public class ToolDef { public string id, name, effect; public int price; }
    [Serializable] public class LureStyleDef { public string name, style; public float low, high; }
    [Serializable] public class GearData
    {
        public GearDef[] rods, reels, hooks, lures, baits;
        public BoatDef[] boats;
        public ToolDef[] tools;
        public LureStyleDef[] lureStyles;
        public int baitPack, legendPrice;
    }

    [Serializable] public class MaterialDef { public string id, name, color; public int price; }
    [Serializable] public class SpawnDef { public string location; public string[] materials; }
    [Serializable] public class NeedDef { public string materialId; public int count; }
    [Serializable] public class CraftRodDef { public string id, name, perk; public int rank, price; public float biteMult; public string[] strongAt; public NeedDef[] needs; }
    [Serializable] public class CraftData { public MaterialDef[] materials; public SpawnDef[] spawns; public CraftRodDef[] rods; }

    [Serializable] public class Circle { public float x, y, r; }
    [Serializable] public class ArenaDef { public string id, name, description, bgTop, bgBottom; public float current; public bool murky; public Circle[] rocks, weeds; public string[] fish; }
    [Serializable] public class BattleTypeDef { public string id, name, skill1, skill2, passive, shape; public float hp, atk, def, spd, radius; }
    [Serializable] public class SkillDef
    {
        public string id, name, type, buff, kind;
        public float cooldown, damage, range, speed, duration, life, radius, dps, knockback, stun, slow, blind, sleep;
        public int count;
        public bool poison, bleed, invincible, aim, breaksGuard;
    }
    [Serializable] public class PassiveDef { public string id, description; }
    [Serializable] public class LevelDef { public string name; public float statMult, aiSkill; public int reward; }
    [Serializable] public class BattleData { public ArenaDef[] arenas; public BattleTypeDef[] types; public SkillDef[] skills; public PassiveDef[] passives; public LevelDef[] levels; public int pvpReward; }

    [Serializable] public class AchievementDef { public string id, name, description, title; public int reward; }
    [Serializable] public class AchievementList { public AchievementDef[] items; }

    /// <summary>全データをまとめて引けるようにしたもの（クライアントとサーバーで共通）。</summary>
    public class GameDb
    {
        public FishDef[] Fish; public LocationDef[] Locations; public GearData Gear; public CraftData Craft; public BattleData Battle; public AchievementDef[] Achievements;
        public readonly Dictionary<string, FishDef> FishById = new Dictionary<string, FishDef>();
        public readonly Dictionary<string, LocationDef> LocById = new Dictionary<string, LocationDef>();
        public readonly Dictionary<string, GearDef> GearById = new Dictionary<string, GearDef>();
        public readonly Dictionary<string, BattleTypeDef> TypeById = new Dictionary<string, BattleTypeDef>();
        public readonly Dictionary<string, SkillDef> SkillById = new Dictionary<string, SkillDef>();
        public readonly Dictionary<string, ArenaDef> ArenaById = new Dictionary<string, ArenaDef>();

        public static GameDb Build(FishList f, LocationList l, GearData g, CraftData c, BattleData b, AchievementList a)
        {
            var db = new GameDb { Fish = f.items, Locations = l.items, Gear = g, Craft = c, Battle = b, Achievements = a.items };
            foreach (var x in db.Fish) db.FishById[x.id] = x;
            foreach (var x in db.Locations) db.LocById[x.id] = x;
            foreach (var arr in new[] { g.rods, g.reels, g.hooks, g.lures, g.baits }) foreach (var x in arr) db.GearById[x.id] = x;
            foreach (var x in c.rods) db.GearById[x.id] = new GearDef { id = x.id, name = x.name, kind = "rod", price = x.price, rank = x.rank };
            foreach (var x in b.types) db.TypeById[x.id] = x;
            foreach (var x in b.skills) db.SkillById[x.id] = x;
            foreach (var x in b.arenas) db.ArenaById[x.id] = x;
            return db;
        }
    }
}
