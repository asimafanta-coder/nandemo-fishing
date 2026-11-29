using UnityEngine;

namespace NandemoFishing
{
    /// <summary>バトル中だけバトル用カメラに切りかえる。</summary>
    public class BattleCameraSwitch : MonoBehaviour
    {
        public BattleController bc; public Camera cam;
        void Update() { if (bc && cam) cam.enabled = Controls.Battle.enabled; }
    }
}
