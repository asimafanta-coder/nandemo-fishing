// BattleSim の状態を 2D で表示する（スプライトは実行時に作るので素材なしで動く）。
// 見た目を良くしたいときは、魚ごとのスプライトやアニメーションに差しかえる。
using System.Collections.Generic;
using NandemoFishing.Shared;
using UnityEngine;

namespace NandemoFishing
{
    public class BattleView : MonoBehaviour
    {
        public float unit = 1f;   // BattleSim の 1 = ワールドの何メートルか
        public Font font;
        readonly SpriteRenderer[] body = new SpriteRenderer[2], tail = new SpriteRenderer[2];
        readonly List<SpriteRenderer> proj = new List<SpriteRenderer>();
        readonly List<(TextMesh t, float life)> texts = new List<(TextMesh, float)>();
        Sprite circle, tri; SpriteRenderer bg;

        static Sprite MakeCircle()
        {
            var t = new Texture2D(64, 64) { filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) { float d = Vector2.Distance(new Vector2(x, y), new Vector2(31.5f, 31.5f)); t.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(32 - d))); }
            t.Apply(); return Sprite.Create(t, new Rect(0, 0, 64, 64), new Vector2(.5f, .5f), 64);
        }
        static Sprite MakeTri()
        {
            var t = new Texture2D(64, 64);
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) t.SetPixel(x, y, new Color(1, 1, 1, Mathf.Abs(y - 31.5f) < x * .5f ? 1 : 0));
            t.Apply(); return Sprite.Create(t, new Rect(0, 0, 64, 64), new Vector2(1f, .5f), 64);
        }
        static Color Hex(string h) => ColorUtility.TryParseHtmlString(h, out var c) ? c : Color.gray;
        Vector3 P(float x, float y) => transform.position + new Vector3(x * unit, -y * unit, 0);

        public void Bind(BattleSim sim)
        {
            circle ??= MakeCircle(); tri ??= MakeTri();
            if (!bg) { bg = new GameObject("bg").AddComponent<SpriteRenderer>(); bg.transform.SetParent(transform, false); bg.sprite = circle; bg.sortingOrder = -10; }
            bg.color = Hex(sim.arena.bgBottom); bg.transform.position = P(BattleSim.W / 2, BattleSim.H / 2) + Vector3.forward; bg.transform.localScale = new Vector3(BattleSim.W * 1.6f, BattleSim.H * 1.6f, 1) * unit;
            for (int i = 0; i < 2; i++)
            {
                if (!body[i]) { body[i] = New("fish" + i, circle, 2); tail[i] = New("tail" + i, tri, 1); }
                body[i].color = Hex(sim.f[i].fish.color1); tail[i].color = Hex(sim.f[i].fish.color2);
            }
        }
        SpriteRenderer New(string n, Sprite s, int order) { var r = new GameObject(n).AddComponent<SpriteRenderer>(); r.transform.SetParent(transform, false); r.sprite = s; r.sortingOrder = order; return r; }

        /// <summary>1ステップごとの演出（ダメージの数字など）を受け取る。</summary>
        public void Consume(BattleSim sim)
        {
            foreach (var e in sim.fx)
                if (e.kind == FxKind.Damage) Text(P(e.x, e.y), "-" + e.value, Color.white);
                else if (e.kind == FxKind.Text) Text(P(e.x, e.y), e.value > 0 ? e.text + " -" + e.value : e.text, new Color(1, .85f, .4f));
                else if (e.kind == FxKind.Zap) Text(P(e.x2, e.y2), "はね返し -" + e.value, new Color(.5f, 1, .9f));
        }
        void Text(Vector3 at, string s, Color c)
        {
            var tm = new GameObject("fx").AddComponent<TextMesh>(); tm.transform.SetParent(transform, false); tm.transform.position = at + Vector3.back;
            tm.text = s; tm.color = c; tm.characterSize = .12f * unit; tm.fontSize = 48; tm.anchor = TextAnchor.MiddleCenter; if (font) { tm.font = font; tm.GetComponent<MeshRenderer>().sharedMaterial = font.material; }
            texts.Add((tm, 1f));
        }

        public void Render(BattleSim sim)
        {
            for (int i = 0; i < 2; i++)
            {
                var F = sim.f[i]; float L = F.T.radius * 2.7f * unit * (F.Has("puff") ? 1.5f : 1);
                body[i].transform.position = P(F.x, F.y); body[i].transform.localScale = new Vector3(L * .9f, L * .36f, 1);
                tail[i].transform.position = P(F.x - F.face * F.T.radius * 1.1f, F.y); tail[i].transform.localScale = new Vector3(F.face * L * .3f, L * .3f, 1);
                float a = F.Has("hide") ? (i == 0 ? .35f : .06f) : 1; var c = body[i].color; c.a = a; body[i].color = c; c = tail[i].color; c.a = a; tail[i].color = c;
            }
            while (proj.Count < sim.pr.Count) proj.Add(New("p", circle, 3));
            for (int i = 0; i < proj.Count; i++)
            {
                bool on = i < sim.pr.Count; proj[i].enabled = on; if (!on) continue; var p = sim.pr[i];
                proj[i].transform.position = P(p.x, p.y); proj[i].transform.localScale = Vector3.one * unit * (p.small ? .4f : Mathf.Max(.4f, p.s.radius * 1.2f));
                proj[i].color = p.s.kind == "ink" ? Color.black : p.s.kind == "bolt" ? new Color(.75f, .88f, 1) : Color.white;
            }
            for (int i = texts.Count - 1; i >= 0; i--)
            {
                var (t, life) = texts[i]; life -= Time.deltaTime; t.transform.position += Vector3.up * Time.deltaTime * .8f * unit;
                if (life <= 0) { Destroy(t.gameObject); texts.RemoveAt(i); } else texts[i] = (t, life);
            }
        }

        public Vector2 ScreenToArena(Camera cam, Vector2 screen)
        {
            var w = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, Mathf.Abs(cam.transform.position.z - transform.position.z)));
            var l = w - transform.position; return new Vector2(l.x / unit, -l.y / unit);
        }
    }
}
