// テストデータ（Web版のセーブ）を Unity 版に移すエディタ用の道具。アプリには入らない。
// 使い方：① メニュー「なんでも釣り → 管理者キーを設定」でサーバーと同じキーを入れる
//         ② ▶ 再生して、サーバーにつながったら「なんでも釣り → テストデータを読みこむ（スロット1）」
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace NandemoFishing.EditorTools
{
    public static class TestDataTools
    {
        const string KeyPref = "nandemo.adminKey";

        [MenuItem("なんでも釣り/テストデータを読みこむ（スロット1）")] static void Slot1() => Import("web-slot1.json");
        [MenuItem("なんでも釣り/テストデータを読みこむ（スロット2）")] static void Slot2() => Import("web-slot2.json");
        [MenuItem("なんでも釣り/管理者キーを設定")] static void SetKey() => AdminKeyWindow.Open();

        static async void Import(string file)
        {
            if (!Application.isPlaying || Backend.I == null || !Backend.I.Ready) { EditorUtility.DisplayDialog("テストデータ", "▶ 再生して、サーバーにつながってから押してね", "OK"); return; }
            var key = EditorPrefs.GetString(KeyPref, "");
            if (string.IsNullOrEmpty(key)) { AdminKeyWindow.Open(); return; }
            var path = Path.Combine(Application.dataPath, "NandemoFishing/Editor/TestSaves", file);
            if (!File.Exists(path)) { EditorUtility.DisplayDialog("テストデータ", "ファイルがない：" + path, "OK"); return; }
            var json = File.ReadAllText(path);
            try
            {
                await Backend.I.ImportWebSave(json, key);
                // 装備（竿・リール・針・仕掛け）もWeb版と同じにする
                var save = JsonUtility.FromJson<WebEquip>(json); var fc = Object.FindFirstObjectByType<FishingController>();
                if (fc && save != null) { fc.rodId = save.eqRod; fc.reelId = save.eqReel; fc.hookId = save.eqHook; fc.tackleId = save.eq; fc.locationId = save.loc; }
                var p = Backend.I.Profile;
                EditorUtility.DisplayDialog("テストデータ", $"読みこんだ！\nお金 {p.money:N0} 円・図鑑 {p.records.Count} 種・持ち物 {p.owned.Count} 個\n装備：{save?.eqRod} / {save?.eqReel} / {save?.eqHook} / {save?.eq}", "OK");
            }
            catch (System.Exception e) { EditorUtility.DisplayDialog("テストデータ", "読みこめなかった：" + e.Message, "OK"); }
        }

        [System.Serializable] class WebEquip { public string eqRod = "r_", eqReel = "c_", eqHook = "h_", eq = "b_", loc = "lake"; }

        class AdminKeyWindow : EditorWindow
        {
            string key;
            public static void Open() { var w = GetWindow<AdminKeyWindow>(true, "管理者キー"); w.key = EditorPrefs.GetString(KeyPref, ""); w.minSize = new Vector2(420, 110); }
            void OnGUI()
            {
                EditorGUILayout.LabelField("サーバー（FishingModule.cs の AdminKey）と同じ文字列を入れる");
                key = EditorGUILayout.PasswordField("キー", key);
                if (GUILayout.Button("保存")) { EditorPrefs.SetString(KeyPref, key ?? ""); Close(); }
            }
        }
    }
}
#endif
