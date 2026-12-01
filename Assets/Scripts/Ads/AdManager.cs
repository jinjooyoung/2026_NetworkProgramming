using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;

/// <summary>
/// 광고 정책 담당 (수업의 ScoreManager 중 광고 부분 + AdStats 를 합친 역할)
/// - DummyAds : "광고를 띄우는 기계"   /   AdManager : "언제 띄울지 정하는 규칙"
///
/// 1. 게임오버 때 ShowGameOverAd(결과패널 표시 함수) 호출
///    → 광고 제거 구매자가 아니고, 광고 없이 gamesPerAd 판이 지났고, 광고가 준비됐으면 전면 광고 → 닫히면 결과패널
///    → 그 외에는 바로 결과패널 (광고가 없어도 게임은 멈추지 않음)
/// 2. 광고 제거 구매 (설정창 버튼) : 지금은 더미 결제창. 나중에 실제 결제(Unity IAP)로 교체할 자리
/// 3. 광고 횟수 / 광고 제거 여부를 Firebase adstats/{uid} 에 기록 (11강 AdStats)
///
/// MainLobby 씬의 "AdSystem" 오브젝트에 DummyAds 와 함께 붙이고 DontDestroyOnLoad.
/// DB 주소는 ScoreSaver 와 같은 값을 가져다 쓰므로 따로 입력하지 않음.
/// </summary>
public class AdManager : MonoBehaviour
{
    public static AdManager Instance;

    [Header("전면 광고 빈도")]
    [Tooltip("게임오버 몇 번마다 전면 광고를 띄울지 (테스트할 때는 1)")]
    public int gamesPerAd = 3;

    [Header("광고 제거 상품 (더미 결제)")]
    public string removeAdsName = "광고 제거";
    public string removeAdsPrice = "3,300원";
    [Tooltip("더미 결제가 처리되는 척 기다리는 시간 (초)")]
    public float purchaseDelay = 1f;

    public event Action OnNoAdsChanged;     // 광고 제거 상태가 바뀌면 (설정창 버튼 갱신용)

    private const string NO_ADS_KEY = "NoAds_";     // + uid : 계정마다 따로 저장
    private int gamesSinceAd;                       // 마지막 전면 광고 이후 끝난 판 수

    // 더미 결제창 상태
    private enum PayState { None, Confirm, Processing }
    private PayState payState = PayState.None;
    private Action<bool> payCallback;
    private EventSystem payEventSystem;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    // ===================== 1. 광고 제거 상태 =====================

    /// <summary>
    /// 현재 로그인한 계정이 광고 제거를 구매했는가
    /// </summary>
    public bool NoAds => AuthManager.IsLoggedIn && PlayerPrefs.GetInt(NO_ADS_KEY + AuthManager.Uid, 0) == 1;

    private void SetNoAds(bool value)
    {
        PlayerPrefs.SetInt(NO_ADS_KEY + AuthManager.Uid, value ? 1 : 0);
        PlayerPrefs.Save();
        OnNoAdsChanged?.Invoke();
    }

    // ===================== 2. 게임오버 전면 광고 =====================

    /// <summary>
    /// 게임오버 → (조건이 맞으면 전면 광고) → onFinished (결과 패널 표시)
    /// 광고는 끝까지 봐야 닫을 수 있으므로, 광고를 본 뒤에만 결과 확인·기록 저장이 가능함
    /// </summary>
    public void ShowGameOverAd(Action onFinished)
    {
        gamesSinceAd++;

        bool paid = NoAds;                                                     // 광고 제거 구매자인가
        bool enoughGames = gamesSinceAd >= gamesPerAd;                         // 빈도 제한
        bool ready = DummyAds.Instance != null && DummyAds.Instance.IsInterstitialReady();   // 광고 준비됐는가

        if (paid || !enoughGames || !ready)
        {
            Debug.Log($"[AdManager] 광고 없이 진행 (구매자:{paid}, 판 수:{gamesSinceAd}/{gamesPerAd}, 준비됨:{ready})");
            onFinished?.Invoke();
            return;
        }

        gamesSinceAd = 0;
        CountAd("interstitial");
        DummyAds.Instance.ShowInterstitial(() => onFinished?.Invoke());   // 닫히면 결과 패널
    }

    // ===================== [신규] 2-1. 보상형 광고 → 에너지 충전 =====================

    /// <summary>
    /// 보상형 광고가 준비됐는가 (에너지 팝업의 [광고 보기] 버튼 활성화용)
    /// </summary>
    public bool IsRewardedReady => DummyAds.Instance != null && DummyAds.Instance.IsRewardedReady();

    /// <summary>
    /// 보상형 광고를 보여 주고, 끝까지 보면 에너지 충전 (서버 저장). onDone(충전 성공 여부)
    /// 광고 제거 구매자도 보상형은 볼 수 있음 (11강 : 결제자에게는 전면만 끄는 것이 보통)
    /// </summary>
    public void ShowRewardedForEnergy(Action<bool> onDone)
    {
        EnergyManager energy = EnergyManager.Instance;
        if (!IsRewardedReady || energy == null || !energy.CanWatchAdForEnergy)
        {
            onDone?.Invoke(false);
            return;
        }

        bool handled = false;                       // 보상 콜백이 두 번 와도 한 번만 지급 (11강 2.9)
        DummyAds.Instance.ShowRewarded(earned =>
        {
            if (handled) return;
            handled = true;

            if (!earned)                            // 중간에 닫음 → 보상 없음
            {
                Debug.Log("[AdManager] 보상형 광고를 중간에 닫아 보상 없음");
                onDone?.Invoke(false);
                return;
            }

            CountAd("rewarded");                    // adstats/{uid}/rewarded 기록
            energy.AddReward(ok => onDone?.Invoke(ok));
        });
    }

    // ===================== 3. 광고 제거 구매 (더미 결제) =====================

    /// <summary>
    /// 설정창의 [광고 제거] 버튼에서 호출. 결과는 onDone(성공 여부)
    /// </summary>
    public void PurchaseRemoveAds(Action<bool> onDone = null)
    {
        if (NoAds) { onDone?.Invoke(true); return; }                           // 이미 구매함
        if (!AuthManager.IsLoggedIn || payState != PayState.None) { onDone?.Invoke(false); return; }

        payCallback = onDone;
        payState = PayState.Confirm;
        LockUI(true);
    }

    private IEnumerator ProcessPurchase()
    {
        payState = PayState.Processing;
        yield return new WaitForSecondsRealtime(purchaseDelay);   // 결제 처리 중인 척 (설정창이 게임을 멈춰도 동작)

        // ※ 실제 결제라면 여기서 영수증을 서버에서 검증해야 함 (2.9 서버 검증)
        SetNoAds(true);
        StartCoroutine(PutRoutine("noAds", "true"));              // 서버에도 기록 → 다른 기기에서 복원 가능
        FinishPurchase(true);
    }

    private void FinishPurchase(bool success)
    {
        payState = PayState.None;
        LockUI(false);
        Action<bool> cb = payCallback;
        payCallback = null;
        cb?.Invoke(success);
    }

    private void LockUI(bool on)
    {
        if (on) payEventSystem = EventSystem.current;             // 결제창 뒤의 버튼이 눌리지 않게
        if (payEventSystem != null) payEventSystem.enabled = !on;
    }

    /// <summary>
    /// 구매 복원 : 서버 기록을 읽어 광고 제거 상태를 되살림 (로그인 직후 / 설정창의 복원 버튼)
    /// </summary>
    public void RestorePurchases(Action<bool> onDone = null)
    {
        StartCoroutine(RestoreRoutine(onDone));
    }

    private IEnumerator RestoreRoutine(Action<bool> onDone)
    {
        if (!AuthManager.IsLoggedIn || DbUrl == "") { onDone?.Invoke(false); yield break; }

        string url = DbUrl + "/adstats/" + AuthManager.Uid + "/noAds.json";
        UnityWebRequest r = null;
        yield return SendWithAuth(t => UnityWebRequest.Get(url + "?auth=" + t), x => r = x);

        bool owned = r != null && r.result == UnityWebRequest.Result.Success && r.downloadHandler.text.Trim() == "true";
        r?.Dispose();

        if (owned && !NoAds) SetNoAds(true);
        onDone?.Invoke(owned);
    }

    // 더미 결제창 (코드로 직접 그림. DummyAds 의 광고 화면과 같은 방식)
    private void OnGUI()
    {
        if (payState == PayState.None) return;
        GUI.depth = -2000;
        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);

        int unit = Mathf.Max(Screen.height / 24, 14);
        float w = Mathf.Min(Screen.width * 0.9f, unit * 20f), h = unit * 9f;
        Rect box = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        GUI.color = new Color(0.12f, 0.16f, 0.24f, 1f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = Color.white;

        GUIStyle label = new GUIStyle(GUI.skin.label) { fontSize = unit, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        string msg = payState == PayState.Confirm
            ? "[더미 결제]\n" + removeAdsName + " - " + removeAdsPrice + "\n결제하시겠습니까?"
            : "결제 처리 중...";
        GUI.Label(new Rect(box.x, box.y, box.width, unit * 6f), msg, label);

        if (payState != PayState.Confirm) return;

        GUIStyle button = new GUIStyle(GUI.skin.button) { fontSize = unit };
        float bw = box.width / 2f - unit, bh = unit * 2f;
        float by = box.yMax - bh - unit * 0.5f;
        if (GUI.Button(new Rect(box.x + unit * 0.5f, by, bw, bh), "결제", button)) StartCoroutine(ProcessPurchase());
        if (GUI.Button(new Rect(box.xMax - bw - unit * 0.5f, by, bw, bh), "취소", button)) FinishPurchase(false);
    }

    // ===================== 4. 광고 횟수 기록 (11강 AdStats) =====================

    private void CountAd(string kind)
    {
        string key = "ad_" + kind + "_" + AuthManager.Uid;         // 계정마다 따로 누적
        int n = PlayerPrefs.GetInt(key, 0) + 1;
        PlayerPrefs.SetInt(key, n);
        PlayerPrefs.Save();
        if (AuthManager.IsLoggedIn) StartCoroutine(PutRoutine(kind, n.ToString()));
    }

    /// <summary>
    /// adstats/{uid}/{node} 에 값 하나를 PUT (본문은 숫자 또는 true)
    /// </summary>
    private IEnumerator PutRoutine(string node, string json)
    {
        if (DbUrl == "") yield break;
        string url = DbUrl + "/adstats/" + AuthManager.Uid + "/" + node + ".json";

        UnityWebRequest r = null;
        yield return SendWithAuth(t =>
        {
            UnityWebRequest req = UnityWebRequest.Put(url + "?auth=" + t, json);
            req.SetRequestHeader("Content-Type", "application/json");
            return req;
        }, x => r = x);

        bool ok = r != null && r.result == UnityWebRequest.Result.Success;
        Debug.Log(ok ? $"[AdManager] adstats {node} = {json}" : $"[AdManager] adstats {node} 저장 실패 {r?.error}\n{r?.downloadHandler.text}");
        r?.Dispose();
    }

    // ===================== 공통 =====================

    private string DbUrl => (ScoreSaver.Instance != null && !string.IsNullOrEmpty(ScoreSaver.Instance.dbUrl))
        ? ScoreSaver.Instance.dbUrl.TrimEnd('/') : "";

    /// <summary>
    /// ScoreSaver.SendWithAuth 와 같은 방식 : 401(토큰 만료)이면 토큰을 재발급해서 한 번 더 보냄
    /// 결과 UnityWebRequest 는 호출한 쪽에서 Dispose
    /// </summary>
    private IEnumerator SendWithAuth(Func<string, UnityWebRequest> make, Action<UnityWebRequest> done)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            UnityWebRequest req = make(AuthManager.IdToken);
            req.timeout = 15;
            yield return req.SendWebRequest();

            if (req.responseCode == 401 && attempt == 0)
            {
                req.Dispose();
                yield return AuthManager.RefreshIdToken();
                continue;
            }

            done?.Invoke(req);
            yield break;
        }
    }
}
