using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 에너지가 0일 때 뜨는 팝업 : "에너지가 부족해요! 광고를 시청하면 에너지를 3 얻을 수 있어요!"
/// [광고 보기] → 보상형 광고 → 끝까지 보면 에너지 +3 (서버 저장) / [닫기]
/// GameSelect 씬에 배치. 게임 씬에서 에너지 0으로 [다시하기]를 누르면 게임 선택으로 돌아와 이 팝업이 뜸
/// </summary>
public class EnergyPopupUI : MonoBehaviour
{
    public static EnergyPopupUI Instance;

    /// <summary>
    /// 다음에 열리는 GameSelect 씬에서 팝업을 자동으로 띄울지 (게임 씬의 다시하기 버튼용)
    /// </summary>
    public static bool showOnNextScene = false;

    [Header("UI 연결")]
    public GameObject popupRoot;        // 팝업 전체 (반투명 배경 포함). 평소에는 꺼 둠. ※ 이 스크립트가 붙은 오브젝트와 달라야 함
    public Transform box;               // 선택 : 등장 연출(뽀잉)을 줄 박스
    public TMP_Text messageText;
    public Button watchAdButton;
    public TMP_Text watchAdLabel;       // 선택
    public Button closeButton;          // 선택 (OnClick 은 OnClickClose 연결)

    private bool isWatching = false;
    private float refreshTimer = 0f;

    private bool isMessageLocked = false;   // true면 안내 문구를 덮어쓰지 않음 (광고 중간 종료 안내 고정)

    private void Awake()
    {
        Instance = this;
        if (popupRoot != null) popupRoot.SetActive(false);
    }

    private void Start()
    {
        if (showOnNextScene)
        {
            showOnNextScene = false;
            Show();
        }
    }

    private void Update()
    {
        // 열려 있는 동안 광고 준비 상태를 0.5초마다 다시 확인 (광고 로드가 끝나면 버튼이 켜짐)
        if (popupRoot == null || !popupRoot.activeSelf || isWatching) return;
        refreshTimer -= Time.unscaledDeltaTime;
        if (refreshTimer > 0f) return;
        refreshTimer = 0.5f;
        Refresh();
    }

    public void Show()
    {
        if (popupRoot == null) return;
        DummyAnalytics.Log("energy_empty");   // [신규] 14강 : 에너지가 바닥나 막힌 순간 (보상형 광고·결제로 이어지는가)
        popupRoot.SetActive(true);
        isWatching = false;
        isMessageLocked = false;
        refreshTimer = 0f;
        Refresh();
        if (box != null) DOTweenManager.PopIn(box, Vector3.one, 0.8f, 0.25f);
    }

    private void Refresh()
    {
        EnergyManager energy = EnergyManager.Instance;
        AdManager ads = AdManager.Instance;
        int reward = energy != null ? energy.rewardAmount : 3;

        string msg;
        bool canWatch = false;

        if (energy == null || ads == null)
            msg = "에너지가 부족해요!\n(로비부터 실행해야 광고를 볼 수 있어요)";
        else if (!energy.CanWatchAdForEnergy)
            msg = "에너지가 부족해요!\n오늘 받을 수 있는 광고 보상을 모두 받았어요.\n내일 0시에 에너지가 다시 채워져요!";
        else if (!ads.IsRewardedReady)
            msg = "에너지가 부족해요!\n광고를 불러오는 중이에요. 잠시만 기다려 주세요.";
        else
        {
            msg = $"에너지가 부족해요!\n광고를 시청하면 에너지를 {reward} 얻을 수 있어요!";
            canWatch = true;
        }

        if (messageText != null && !isMessageLocked) messageText.text = msg;
        if (watchAdButton != null) watchAdButton.interactable = canWatch && !isWatching;
        if (watchAdLabel != null) watchAdLabel.text = $"광고 보기 (+{reward})";
    }

    /// <summary>
    /// [광고 보기] 버튼 OnClick
    /// </summary>
    public void OnClickWatchAd()
    {
        if (isWatching || AdManager.Instance == null) return;
        isWatching = true;
        isMessageLocked = false;
        if (watchAdButton != null) watchAdButton.interactable = false;

        AdManager.Instance.ShowRewardedForEnergy(success =>
        {
            isWatching = false;
            if (this == null) return;

            if (success)
            {
                OnClickClose(); // 충전 완료 → 팝업 닫기. 에너지 숫자는 EnergyUI 가 자동 갱신
            }
            else
            {
                isMessageLocked = true;
                if (messageText != null) messageText.text = "광고를 끝까지 봐야 에너지를 받을 수 있어요.\n다시 시도해 주세요.";
                Refresh();
            }
        });
    }

    /// <summary>
    /// [닫기] 버튼 OnClick
    /// </summary>
    public void OnClickClose()
    {
        if (isWatching) return;
        if (popupRoot != null) popupRoot.SetActive(false);
    }
}
