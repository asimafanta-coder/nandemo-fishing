// 画面の表示（時刻・天気・お金・ライン・テンション・メッセージ）。uGUI の Text / Image をつなぐだけ。
// 日本語を表示するには日本語フォント（例：Noto Sans JP）を Text に設定すること。
using UnityEngine;
using UnityEngine.UI;

namespace NandemoFishing
{
    public class Hud : MonoBehaviour
    {
        public FishingController fishing; public Text timeText, moneyText, lineText, dragText, toastText, onlineText; public Image tensionFill; public GameObject landedPanel; public Text landedText;
        float toastT;

        void Start()
        {
            if (fishing) { fishing.Toast += ShowToast; fishing.Landed += t => { if (landedPanel) landedPanel.SetActive(true); var f = DataStore.Db.FishById[t.fishId]; if (landedText) landedText.text = $"{f.name}\n{t.kg:0.00} kg　{t.cm} cm\n売値 {t.price:N0} 円"; }; }
            if (Backend.I != null) { Backend.I.Error += ShowToast; Backend.I.ProfileChanged += p => { if (moneyText) moneyText.text = p.money.ToString("N0") + " 円"; }; }
            if (landedPanel) landedPanel.SetActive(false);
        }
        public void ShowToast(string m) { if (!toastText || string.IsNullOrEmpty(m)) return; toastText.text = m; toastT = 2.4f; }
        public void Sell() { if (landedPanel) landedPanel.SetActive(false); fishing.Finish(true); }
        public void Release() { if (landedPanel) landedPanel.SetActive(false); fishing.Finish(false); }

        void Update()
        {
            if (timeText) timeText.text = TimeWeather.Label;
            if (fishing)
            {
                if (lineText) lineText.text = "ライン " + fishing.LineLength.ToString("0.0") + " m";
                if (dragText) dragText.text = "ドラグ " + fishing.drag + " / 10";
                if (tensionFill) { tensionFill.fillAmount = fishing.Tension; tensionFill.color = fishing.Tension > .85f ? Color.red : fishing.Tension > .6f ? Color.yellow : Color.green; }
            }
            if (toastText) { toastT -= Time.deltaTime; toastText.enabled = toastT > 0; }
        }
    }
}
