// メニュー「なんでも釣り > テスト用シーンを作る」で、すぐ遊べる最低限のシーンを自動で作る。
// 地形・水・プレイヤー・竿・ウキ・画面表示・オンライン（NetworkManager）・バトル表示をまとめて置く。
#if UNITY_EDITOR
using NandemoFishing.Online;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace NandemoFishing.EditorTools
{
    public static class SceneBuilder
    {
        [MenuItem("なんでも釣り/テスト用シーンを作る")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            int water = LayerMask.NameToLayer("Water");
            var sun = Object.FindFirstObjectByType<Light>();

            // 地面（手前）と湖（奥）
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube); ground.name = "Ground"; ground.transform.position = new Vector3(0, -.5f, 40); ground.transform.localScale = new Vector3(200, 1, 80);
            Paint(ground, new Color(.35f, .45f, .25f));
            var bottom = GameObject.CreatePrimitive(PrimitiveType.Cube); bottom.name = "LakeBottom"; bottom.transform.position = new Vector3(0, -4, -60); bottom.transform.localScale = new Vector3(200, 1, 120);
            Paint(bottom, new Color(.25f, .22f, .15f));
            var w = GameObject.CreatePrimitive(PrimitiveType.Cube); w.name = "Water"; w.layer = water; w.transform.position = new Vector3(0, -.15f, -60); w.transform.localScale = new Vector3(200, .1f, 120);
            w.GetComponent<BoxCollider>().isTrigger = true; Paint(w, new Color(.1f, .3f, .35f, .8f));
            var pier = GameObject.CreatePrimitive(PrimitiveType.Cube); pier.name = "Pier"; pier.transform.position = new Vector3(0, .2f, -5); pier.transform.localScale = new Vector3(2.4f, .2f, 10); Paint(pier, new Color(.45f, .33f, .2f));

            // システム
            var sys = new GameObject("Systems"); sys.AddComponent<Backend>(); var tw = sys.AddComponent<TimeWeather>(); tw.sun = sun; sys.AddComponent<SessionManager>();
            var nmGo = new GameObject("NetworkManager"); var nm = nmGo.AddComponent<NetworkManager>(); var tr = nmGo.AddComponent<UnityTransport>();
            nm.NetworkConfig = new NetworkConfig { NetworkTransport = tr, PlayerPrefab = MakeNetPlayerPrefab() };

            // プレイヤー
            var player = new GameObject("Player"); player.transform.position = new Vector3(0, 1.2f, -8); player.transform.rotation = Quaternion.Euler(0, 180, 0);
            var cc = player.AddComponent<CharacterController>(); cc.height = 1.8f; cc.radius = .35f; cc.center = new Vector3(0, .9f, 0);
            var pivot = new GameObject("CameraPivot").transform; pivot.SetParent(player.transform, false); pivot.localPosition = new Vector3(0, 1.65f, 0);
            var cam = Camera.main; cam.transform.SetParent(pivot, false); cam.transform.localPosition = Vector3.zero; cam.transform.localRotation = Quaternion.identity; cam.nearClipPlane = .05f;
            var pc = player.AddComponent<PlayerController>(); pc.cameraPivot = pivot; pc.waterMask = 1 << water;
            var rod = GameObject.CreatePrimitive(PrimitiveType.Cylinder); rod.name = "Rod"; Object.DestroyImmediate(rod.GetComponent<Collider>()); rod.transform.SetParent(cam.transform, false);
            rod.transform.localPosition = new Vector3(.3f, -.35f, .9f); rod.transform.localRotation = Quaternion.Euler(60, 0, 0); rod.transform.localScale = new Vector3(.02f, 1f, .02f); Paint(rod, Color.black);
            var tip = new GameObject("RodTip").transform; tip.SetParent(rod.transform, false); tip.localPosition = new Vector3(0, 1, 0);
            var bob = GameObject.CreatePrimitive(PrimitiveType.Sphere); bob.name = "Bobber"; Object.DestroyImmediate(bob.GetComponent<Collider>()); bob.transform.localScale = Vector3.one * .12f; Paint(bob, Color.red);
            var lineGo = new GameObject("Line"); var lr = lineGo.AddComponent<LineRenderer>(); lr.widthMultiplier = .01f; lr.material = new Material(Shader.Find("Sprites/Default")); lr.startColor = lr.endColor = new Color(1, 1, 1, .7f);
            var fishVis = GameObject.CreatePrimitive(PrimitiveType.Capsule); fishVis.name = "FishVisual"; Object.DestroyImmediate(fishVis.GetComponent<Collider>()); fishVis.transform.localScale = new Vector3(.2f, .2f, .6f); Paint(fishVis, new Color(.6f, .65f, .7f));
            var fc = player.AddComponent<FishingController>(); fc.rodTip = tip; fc.bobber = bob.transform; fc.line = lr; fc.fishVisual = fishVis.transform; fc.waterMask = 1 << water; fc.player = pc;

            // 画面表示
            var canvasGo = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); var canvas = canvasGo.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1600, 900);
            new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            var hud = canvasGo.AddComponent<Hud>(); hud.fishing = fc;
            hud.timeText = Txt(canvas, "Time", new Vector2(20, -20), TextAnchor.UpperLeft); hud.moneyText = Txt(canvas, "Money", new Vector2(20, -50), TextAnchor.UpperLeft);
            hud.lineText = Txt(canvas, "Line", new Vector2(-20, 120), TextAnchor.LowerRight); hud.dragText = Txt(canvas, "Drag", new Vector2(-20, 90), TextAnchor.LowerRight);
            hud.toastText = Txt(canvas, "Toast", new Vector2(0, 160), TextAnchor.MiddleCenter);
            var bar = new GameObject("Tension", typeof(Image)); bar.transform.SetParent(canvas.transform, false); var img = bar.GetComponent<Image>(); img.type = Image.Type.Filled; img.fillMethod = Image.FillMethod.Horizontal; img.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            var brt = bar.GetComponent<RectTransform>(); brt.anchorMin = brt.anchorMax = new Vector2(1, 0); brt.pivot = new Vector2(1, 0); brt.anchoredPosition = new Vector2(-20, 60); brt.sizeDelta = new Vector2(260, 16); hud.tensionFill = img;

            // バトル表示（離れた場所に2Dの舞台）
            var bgo = new GameObject("Battle"); bgo.transform.position = new Vector3(-16, 109, 0); var view = bgo.AddComponent<BattleView>();
            var bcamGo = new GameObject("BattleCamera"); var bcam = bcamGo.AddComponent<Camera>(); bcam.orthographic = true; bcam.orthographicSize = 10; bcamGo.transform.position = new Vector3(0, 100, -10); bcam.depth = 5; bcam.enabled = false;
            var bc = bgo.AddComponent<BattleController>(); bc.view = view; bc.battleCamera = bcam;
            var dm = sys.AddComponent<DebugMenu>(); dm.battle = bc; dm.fishing = fc;
            var sw = sys.AddComponent<BattleCameraSwitch>(); sw.bc = bc; sw.cam = bcam;
            var title = sys.AddComponent<TitleScreen>(); title.player = pc; title.fishing = fc; title.debugMenu = dm;   // 最初の画面（オンラインもここから）

            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared; RenderSettings.fogColor = new Color(.8f, .74f, .66f);
            EditorSceneManager.SaveScene(scene, "Assets/NandemoFishing/TestScene.unity");
            Debug.Log("テスト用シーンを作りました：Assets/NandemoFishing/TestScene.unity");
        }

        static void Paint(GameObject g, Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")); m.color = c; g.GetComponent<Renderer>().sharedMaterial = m;
        }
        static Text Txt(Canvas c, string name, Vector2 pos, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(Text)); go.transform.SetParent(c.transform, false); var t = go.GetComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); t.fontSize = 26; t.alignment = anchor; t.color = Color.white;
            var rt = go.GetComponent<RectTransform>(); var a = anchor == TextAnchor.UpperLeft ? new Vector2(0, 1) : anchor == TextAnchor.LowerRight ? new Vector2(1, 0) : new Vector2(.5f, 0);
            rt.anchorMin = rt.anchorMax = rt.pivot = a; rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(700, 40); return t;
        }
        static GameObject MakeNetPlayerPrefab()
        {
            System.IO.Directory.CreateDirectory("Assets/NandemoFishing/Prefabs");
            var g = GameObject.CreatePrimitive(PrimitiveType.Capsule); g.name = "NetPlayer"; Object.DestroyImmediate(g.GetComponent<Collider>());
            g.AddComponent<NetworkObject>(); g.AddComponent<NetPlayer>();
            var prefab = PrefabUtility.SaveAsPrefabAsset(g, "Assets/NandemoFishing/Prefabs/NetPlayer.prefab"); Object.DestroyImmediate(g); return prefab;
        }
    }
}
#endif
