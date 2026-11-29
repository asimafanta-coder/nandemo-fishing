using NandemoFishing.Shared;
using UnityEngine;

namespace NandemoFishing
{
    /// <summary>Resources/Data の JSON を読み込んで GameDb を作る。どこからでも DataStore.Db で使える。</summary>
    public static class DataStore
    {
        static GameDb db;
        public static GameDb Db => db ??= Load();

        static T Read<T>(string name)
        {
            var ta = Resources.Load<TextAsset>("Data/" + name);
            if (ta == null) { Debug.LogError("データがない: Resources/Data/" + name + ".json"); return default; }
            return JsonUtility.FromJson<T>(ta.text);
        }

        static GameDb Load() => GameDb.Build(Read<FishList>("fish"), Read<LocationList>("locations"), Read<GearData>("gear"),
                                             Read<CraftData>("craft"), Read<BattleData>("battle"), Read<AchievementList>("achievements"));
    }
}
