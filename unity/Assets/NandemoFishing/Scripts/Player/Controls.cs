// 操作の定義（Input System）。キー設定の変更（リバインド）もここで保存・読込する。
// スマホは On-Screen Stick / On-Screen Button が同じ操作（<Gamepad>/leftStick など）を押す仕組み。
using UnityEngine;
using UnityEngine.InputSystem;

namespace NandemoFishing
{
    public static class Controls
    {
        static InputActionAsset asset;
        public static InputActionAsset Asset => asset ??= Build();
        public static InputActionMap Fishing => Asset.FindActionMap("Fishing");
        public static InputActionMap Battle => Asset.FindActionMap("Battle");

        static InputActionAsset Build()
        {
            var a = ScriptableObject.CreateInstance<InputActionAsset>();
            var m = a.AddActionMap("Fishing");
            var move = m.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            move.AddBinding("<Gamepad>/leftStick");
            var look = m.AddAction("Look", InputActionType.Value, expectedControlLayout: "Vector2");
            look.AddBinding("<Mouse>/delta"); look.AddBinding("<Gamepad>/rightStick").WithProcessor("scaleVector2(x=12,y=12)");
            m.AddAction("Run", binding: "<Keyboard>/leftShift");
            m.AddAction("Jump", binding: "<Keyboard>/space").AddBinding("<Gamepad>/buttonSouth");
            m.AddAction("CastReel", binding: "<Mouse>/leftButton").AddBinding("<Gamepad>/rightTrigger");   // 長押しで力をためる／巻く
            m.AddAction("Action", binding: "<Keyboard>/r").AddBinding("<Gamepad>/buttonWest");             // 合わせ・ルアーアクション
            m.AddAction("Boat", binding: "<Keyboard>/b").AddBinding("<Gamepad>/buttonNorth");
            m.AddAction("Stand", binding: "<Keyboard>/f");
            m.AddAction("Set1", binding: "<Keyboard>/1"); m.AddAction("Set2", binding: "<Keyboard>/2");
            m.AddAction("Zoom", binding: "<Keyboard>/z").AddBinding("<Mouse>/rightButton");
            m.AddAction("DragDown", binding: "<Keyboard>/q").AddBinding("<Gamepad>/leftShoulder");
            m.AddAction("DragUp", binding: "<Keyboard>/e").AddBinding("<Gamepad>/rightShoulder");
            m.AddAction("Menu", binding: "<Keyboard>/m").AddBinding("<Gamepad>/start");
            m.AddAction("Chat", binding: "<Keyboard>/enter");

            var b = a.AddActionMap("Battle");
            var bm = b.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            bm.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            bm.AddBinding("<Gamepad>/leftStick");
            b.AddAction("Skill1", binding: "<Keyboard>/j").AddBinding("<Mouse>/leftButton");
            b.AddAction("Skill2", binding: "<Keyboard>/k").AddBinding("<Mouse>/rightButton");
            b.AddAction("Dash", binding: "<Keyboard>/space").AddBinding("<Gamepad>/buttonSouth");
            b.AddAction("Aim", InputActionType.Value, binding: "<Pointer>/position", expectedControlLayout: "Vector2");

            if (!string.IsNullOrEmpty(Settings.Cur.bindingOverrides)) a.LoadBindingOverridesFromJson(Settings.Cur.bindingOverrides);
            return a;
        }

        public static void SaveOverrides() { Settings.Cur.bindingOverrides = Asset.SaveBindingOverridesAsJson(); Settings.Save(); }
        public static void ResetOverrides() { Asset.RemoveAllBindingOverrides(); SaveOverrides(); }

        /// <summary>キー設定の変更。次に押したキーを割り当てる（Esc でやめる）。</summary>
        public static void Rebind(InputAction action, int bindingIndex, System.Action done)
        {
            action.Disable();
            action.PerformInteractiveRebinding(bindingIndex)
                .WithControlsExcluding("<Mouse>/position").WithControlsExcluding("<Mouse>/delta")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnComplete(op => { op.Dispose(); action.Enable(); SaveOverrides(); done?.Invoke(); })
                .OnCancel(op => { op.Dispose(); action.Enable(); done?.Invoke(); })
                .Start();
        }
    }
}
