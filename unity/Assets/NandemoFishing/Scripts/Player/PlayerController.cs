// 一人称の移動（歩く・走る・ジャンプ・浅瀬を歩く・段差をのぼる）。CharacterController を使う。
using UnityEngine;
using UnityEngine.InputSystem;

namespace NandemoFishing
{
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour
    {
        public Transform cameraPivot;
        public float walkSpeed = 2.4f, runSpeed = 5f, jumpSpeed = 4.2f, gravity = 9.8f, maxWadeDepth = .65f;
        public LayerMask waterMask;
        public bool InputLocked { get; set; }
        CharacterController cc; float vy, pitch; InputAction move, look, run, jump;

        void Awake()
        {
            cc = GetComponent<CharacterController>(); cc.slopeLimit = 50; cc.stepOffset = .45f;
            var m = Controls.Fishing; move = m["Move"]; look = m["Look"]; run = m["Run"]; jump = m["Jump"]; m.Enable();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector2 mv = InputLocked ? Vector2.zero : move.ReadValue<Vector2>();
            Vector2 lk = InputLocked ? Vector2.zero : look.ReadValue<Vector2>() * (.08f * Settings.Cur.lookSensitivity);
            transform.Rotate(0, lk.x, 0); pitch = Mathf.Clamp(pitch - lk.y, -80, 80); if (cameraPivot) cameraPivot.localEulerAngles = new Vector3(pitch, 0, 0);

            bool inWater = WaterDepth(out float depth); bool running = run.IsPressed() || mv.magnitude > .93f;
            float speed = (running ? runSpeed : walkSpeed) * (inWater ? .55f : 1);
            Vector3 dir = transform.right * mv.x + transform.forward * mv.y; dir = Vector3.ClampMagnitude(dir, 1) * speed;

            // 深すぎる水には入れない（浅瀬までなら歩ける）
            if (dir.sqrMagnitude > 0 && TooDeepAhead(dir * dt * 8)) dir = Vector3.zero;

            if (cc.isGrounded) { vy = -1; if (!InputLocked && jump.WasPressedThisFrame()) vy = jumpSpeed; } else vy -= gravity * dt;
            cc.Move((dir + Vector3.up * vy) * dt);
        }

        bool WaterDepth(out float depth)
        {
            depth = 0;
            if (Physics.Raycast(transform.position + Vector3.up * 3, Vector3.down, out var w, 6, waterMask, QueryTriggerInteraction.Collide))
            { depth = w.point.y - transform.position.y; return depth > .05f; }
            return false;
        }
        bool TooDeepAhead(Vector3 offset)
        {
            var p = transform.position + offset + Vector3.up * 3;
            if (!Physics.Raycast(p, Vector3.down, out var w, 10, waterMask, QueryTriggerInteraction.Collide)) return false;
            if (!Physics.Raycast(p, Vector3.down, out var g, 30, ~waterMask, QueryTriggerInteraction.Ignore)) return true;
            return w.point.y - g.point.y > maxWadeDepth;
        }
    }
}
