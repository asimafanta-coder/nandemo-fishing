// スマホのボタン配置を変える画面。ボタン（RectTransform）をドラッグで動かし、スライダーで大きさを変える。
// 左右反転・元に戻す・保存。釣り用とバトル用で別々に保存する。
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NandemoFishing
{
    public class MobileLayoutEditor : MonoBehaviour
    {
        [Serializable] public class Item { public string id; public RectTransform rect; [NonSerialized] public Vector2 defPos; [NonSerialized] public float defScale = 1; }
        [Serializable] class Saved { public List<Entry> items = new List<Entry>(); }
        [Serializable] class Entry { public string layout, id; public float x, y, s; }

        public string layoutName = "fishing";   // "fishing" か "battle"
        public List<Item> items = new List<Item>();
        public GameObject editPanel; public Slider sizeSlider; public Text selectedLabel;
        Item selected; bool editing;

        void Start() { foreach (var it in items) { it.defPos = it.rect.anchoredPosition; it.defScale = it.rect.localScale.x; } Load(); }

        public void BeginEdit() { editing = true; if (editPanel) editPanel.SetActive(true); foreach (var it in items) AddDrag(it); }
        public void EndEdit() { editing = false; if (editPanel) editPanel.SetActive(false); Save(); }

        void AddDrag(Item it)
        {
            var d = it.rect.GetComponent<LayoutDrag>() ?? it.rect.gameObject.AddComponent<LayoutDrag>();
            d.owner = this; d.item = it;
        }
        internal bool Editing => editing;
        internal void Select(Item it) { selected = it; if (sizeSlider) sizeSlider.SetValueWithoutNotify(it.rect.localScale.x); if (selectedLabel) selectedLabel.text = "選択中：" + it.id; }
        public void OnSizeChanged(float v) { if (selected != null) selected.rect.localScale = Vector3.one * Mathf.Clamp(v, .6f, 1.8f); }
        public void Flip()
        {
            foreach (var it in items)
            {
                var parent = (RectTransform)it.rect.parent; float cx = parent.rect.center.x;
                var lp = it.rect.localPosition; lp.x = 2 * cx - lp.x; it.rect.localPosition = lp;   // 親の中心で左右反転
            }
        }
        public void ResetLayout() { foreach (var it in items) { it.rect.anchoredPosition = it.defPos; it.rect.localScale = Vector3.one * it.defScale; } }

        void Save()
        {
            var s = string.IsNullOrEmpty(Settings.Cur.mobileLayout) ? new Saved() : JsonUtility.FromJson<Saved>(Settings.Cur.mobileLayout);
            s.items.RemoveAll(e => e.layout == layoutName);
            foreach (var it in items) s.items.Add(new Entry { layout = layoutName, id = it.id, x = it.rect.anchoredPosition.x, y = it.rect.anchoredPosition.y, s = it.rect.localScale.x });
            Settings.Cur.mobileLayout = JsonUtility.ToJson(s); Settings.Save();
        }
        void Load()
        {
            if (string.IsNullOrEmpty(Settings.Cur.mobileLayout)) return;
            var s = JsonUtility.FromJson<Saved>(Settings.Cur.mobileLayout);
            foreach (var e in s.items) if (e.layout == layoutName) { var it = items.Find(i => i.id == e.id); if (it != null) { it.rect.anchoredPosition = new Vector2(e.x, e.y); it.rect.localScale = Vector3.one * e.s; } }
        }
    }

    /// <summary>編集中だけボタンをドラッグできるようにする部品（自動で付く）。</summary>
    public class LayoutDrag : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        internal MobileLayoutEditor owner; internal MobileLayoutEditor.Item item;
        public void OnPointerDown(PointerEventData e) { if (owner && owner.Editing) owner.Select(item); }
        public void OnDrag(PointerEventData e)
        {
            if (!owner || !owner.Editing) return;
            var rt = item.rect; var canvas = rt.GetComponentInParent<Canvas>(); float k = canvas ? canvas.scaleFactor : 1;
            rt.anchoredPosition += e.delta / k;
        }
    }
}
