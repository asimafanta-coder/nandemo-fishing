// コンピューターとの魚バトル。
// 1) サーバーに「この魚で戦う」と伝えると、相手と乱数の種が配られる（種を選び直すズルを防ぐ）
// 2) BattleSim を 1/60 秒ずつ進め、自分の入力を全部記録する
// 3) 終わったら入力の記録をサーバーへ。サーバーが同じ計算をやり直して、本当に勝っていたら賞金
using System.Collections.Generic;
using NandemoFishing.Shared;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NandemoFishing
{
    public class BattleController : MonoBehaviour
    {
        public BattleView view; public Camera battleCamera;
        public event System.Action<string, bool> Finished;   // メッセージ, 勝ったか
        BattleSim sim; BattleTicket ticket; readonly List<BattleInput> log = new List<BattleInput>(); float acc; bool running, submitting;
        InputAction move, sk1, sk2, dash, aim;
        public Vector2 TouchMove { get; set; }        // スマホのスティック（On-Screen を使わない場合）
        public bool TouchSk1, TouchSk2, TouchDash;

        void Awake() { var m = Controls.Battle; move = m["Move"]; sk1 = m["Skill1"]; sk2 = m["Skill2"]; dash = m["Dash"]; aim = m["Aim"]; }

        public async void Begin(string arena, string fishId, int level)
        {
            if (running || Backend.I == null) return;
            try { ticket = await Backend.I.StartAiBattle(arena, fishId, level); } catch { return; }
            var lv = DataStore.Db.Battle.levels[ticket.level];
            sim = new BattleSim(DataStore.Db, ticket.arena, fishId, ticket.foeId, lv.statMult, ticket.seed) { aiSkill = lv.aiSkill };
            sim.aiControlled[1] = true; log.Clear(); acc = 0; running = true; Controls.Battle.Enable(); Controls.Fishing.Disable();
            if (view) view.Bind(sim);
        }

        void Update()
        {
            if (!running) return;
            acc += Time.deltaTime; int steps = 0;
            while (acc >= BattleSim.DT && steps < 5 && !sim.ended) { acc -= BattleSim.DT; steps++; var inp = ReadInput(); log.Add(inp); sim.Step(inp, default); if (view) view.Consume(sim); }
            if (view) view.Render(sim);
            if (sim.ended && !submitting) Submit();
        }

        BattleInput ReadInput()
        {
            var mv = move.ReadValue<Vector2>() + TouchMove; mv = Vector2.ClampMagnitude(mv, 1);
            byte b = 0; if (sk1.IsPressed() || TouchSk1) b |= 1; if (sk2.IsPressed() || TouchSk2) b |= 2; if (dash.IsPressed() || TouchDash) b |= 4;
            var me = sim.f[0]; float a;
            if (battleCamera && Pointer.current != null && !TouchSk1)
            { var w = view ? view.ScreenToArena(battleCamera, aim.ReadValue<Vector2>()) : Vector2.zero; a = Mathf.Atan2(w.y - me.y, w.x - me.x); }
            else a = mv.sqrMagnitude > .04f ? Mathf.Atan2(-mv.y, mv.x) : (me.face > 0 ? 0 : Mathf.PI);
            // 画面の上方向は BattleSim では y が小さい方向（Web版と同じ座標）なので、上下を反転して渡す
            return new BattleInput { moveX = (sbyte)Mathf.RoundToInt(mv.x * 100), moveY = (sbyte)Mathf.RoundToInt(-mv.y * 100), buttons = b, aimDeg10 = (short)Mathf.RoundToInt(a * Mathf.Rad2Deg * 10) };
        }

        async void Submit()
        {
            submitting = true; running = false; Controls.Battle.Disable(); Controls.Fishing.Enable();
            bool win = sim.winner == 0; string msg;
            try { var r = await Backend.I.SubmitAiBattle(ticket.battleId, log); msg = r.message; }
            catch { msg = "結果を送れなかった（通信エラー）"; }
            submitting = false; Finished?.Invoke(msg, win);
        }
    }
}
