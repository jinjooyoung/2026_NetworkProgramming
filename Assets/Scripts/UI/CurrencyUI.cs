using TMPro;
using UnityEngine;

/// <summary>
/// 코인 아이콘 옆 보유 코인 표시 ("1,250")
/// 코인이 바뀔 때마다 숫자가 굴러가며 갱신 + 아이콘 뽀잉. 로비 / 게임 선택 / 결과 화면 어디든 붙여서 사용
/// </summary>
public class CurrencyUI : MonoBehaviour
{
    public TMP_Text coinText;
    [Tooltip("숫자가 바뀔 때 튕길 대상. 보통 코인 아이콘 (선택)")]
    public Transform bounceTarget;

    private CurrencyManager subscribed;
    private int lastShown = int.MinValue;
    private Vector3 baseScale = Vector3.one;

    private void Awake()
    {
        if (bounceTarget != null) baseScale = bounceTarget.localScale;
    }

    private void OnEnable()
    {
        subscribed = CurrencyManager.Instance;
        if (subscribed != null) subscribed.OnCoinsChanged += Refresh;
        lastShown = int.MinValue;
        Refresh();
    }

    private void OnDisable()
    {
        if (subscribed != null) subscribed.OnCoinsChanged -= Refresh;
        subscribed = null;
    }

    private void Refresh()
    {
        if (coinText == null) return;
        CurrencyManager m = CurrencyManager.Instance;
        if (m == null || !m.IsLoaded) { coinText.text = "-"; return; }

        int shown = m.DisplayCoins;
        if (lastShown == int.MinValue || lastShown == shown)
        {
            coinText.text = shown.ToString("#,##0");
        }
        else
        {
            DOTweenManager.RollNumber(coinText, lastShown, shown, 0.5f);
            if (bounceTarget != null) DOTweenManager.PunchBounce(bounceTarget, baseScale, 0.8f, 1.25f, 0.3f);
        }
        lastShown = shown;
    }
}
