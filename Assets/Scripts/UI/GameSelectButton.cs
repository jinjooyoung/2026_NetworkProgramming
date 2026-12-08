using UnityEngine;
using TMPro;

public class GameSelectButton : MonoBehaviour
{
    public int gameIndex;
    public TextMeshProUGUI bestScoreText;

    [Header("[신규] 잠금 표시 (해금 전에만 켜짐)")]
    public GameObject lockOverlay;          // 버튼 위에 덮는 회색 이미지
    public TextMeshProUGUI lockText;        // "300골드로 해금"

    private CurrencyManager subscribed;

    private void OnEnable()
    {
        // 코인/해금 상태가 서버에서 바뀌면 자동으로 다시 그림
        subscribed = CurrencyManager.Instance;
        if (subscribed != null) subscribed.OnCoinsChanged += RefreshLock;
        RefreshLock();
    }

    private void OnDisable()
    {
        if (subscribed != null) subscribed.OnCoinsChanged -= RefreshLock;
        subscribed = null;
    }

    public void InitButton()
    {
        int best = PlayerPrefs.GetInt($"BestScore{gameIndex}", 0);
        if (bestScoreText != null) bestScoreText.text = $"{best}";
        RefreshLock();
    }

    public bool IsLocked => CurrencyManager.Instance != null && !CurrencyManager.Instance.IsUnlocked(gameIndex);

    // [신규] 잠금 오버레이 켜고 끄기
    public void RefreshLock()
    {
        if (lockOverlay != null) lockOverlay.SetActive(IsLocked);
        if (lockText != null) lockText.text = $"{CurrencyManager.UNLOCK_PRICE}골드로\n해금";
    }
}
