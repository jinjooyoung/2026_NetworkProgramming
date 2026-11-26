using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 설정창의 [광고 제거] / [구매 복원] 버튼 담당
/// - 구매 전 : "광고 제거 (3,300원)" 버튼 활성
/// - 구매 후 : "광고 제거 적용됨" 으로 바뀌고 버튼 비활성
/// - AdManager 가 없으면 (게임 씬을 직접 실행한 경우) 버튼을 막아 둠
/// 설정 팝업 루트(또는 그 안의 오브젝트)에 붙이고, 아래 칸을 Inspector 에서 연결
/// </summary>
public class SettingsAdUI : MonoBehaviour
{
    [Header("광고 제거")]
    public Button removeAdsButton;
    public TMP_Text removeAdsLabel;

    [Header("구매 복원 (선택)")]
    public Button restoreButton;

    [Header("안내 문구 (선택)")]
    public TMP_Text messageText;

    private AdManager subscribed;

    private void OnEnable()
    {
        subscribed = AdManager.Instance;
        if (subscribed != null) subscribed.OnNoAdsChanged += Refresh;
        if (messageText != null) messageText.text = "";
        Refresh();
    }

    private void OnDisable()
    {
        if (subscribed != null) subscribed.OnNoAdsChanged -= Refresh;
        subscribed = null;
    }

    private void Refresh()
    {
        AdManager m = AdManager.Instance;
        bool hasManager = m != null;
        bool owned = hasManager && m.NoAds;

        if (removeAdsButton != null) removeAdsButton.interactable = hasManager && !owned;
        if (restoreButton != null) restoreButton.interactable = hasManager && !owned;
        if (removeAdsLabel != null)
        {
            if (!hasManager) removeAdsLabel.text = "광고 제거 (로비에서 이용 가능)";
            else removeAdsLabel.text = owned ? "광고 제거 적용됨" : $"광고 제거 ({m.removeAdsPrice})";
        }
    }

    /// <summary>
    /// [광고 제거] 버튼 OnClick
    /// </summary>
    public void OnClickRemoveAds()
    {
        if (AdManager.Instance == null) return;
        AdManager.Instance.PurchaseRemoveAds(success =>
        {
            Refresh();
            if (messageText != null) messageText.text = success ? "광고가 제거되었습니다." : "결제가 취소되었습니다.";
        });
    }

    /// <summary>
    /// [구매 복원] 버튼 OnClick
    /// </summary>
    public void OnClickRestore()
    {
        if (AdManager.Instance == null) return;
        if (messageText != null) messageText.text = "구매 내역 확인 중...";
        AdManager.Instance.RestorePurchases(owned =>
        {
            Refresh();
            if (messageText != null) messageText.text = owned ? "구매 내역을 복원했습니다." : "복원할 구매 내역이 없습니다.";
        });
    }
}
