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
/// 2. 광고 제거 구매 (설정창 버튼) : [변경] PurchaseManager 의 결제 → 영수증 서버 검증 흐름으로 처리
///    보유 여부는 서버의 구매 기록(purchases)으로 판단. PlayerPrefs 를 쓰지 않음
/// 3. 광고 횟수를 Firebase adstats/{uid} 에 기록 (11강 AdStats) [변경] 횟수도 서버 값 기준으로 +1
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

    public event Action OnNoAdsChanged;     // 광고 제거 상태가 바뀌면 (설정창 버튼 갱신용)

    private int gamesSinceAd;                       // 마지막 전면 광고 이후 끝난 판 수

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        // PurchaseManager 의 보유 상품이 바뀌면 설정창 버튼도 갱신
        if (PurchaseManager.Instance != null) PurchaseManager.Instance.OnChanged += () => OnNoAdsChanged?.Invoke();
    }

    /// <summary>
    /// 설정창 버튼 표시용 가격
    /// </summary>
    public string removeAdsPrice
    {
        get
        {
            var p = PurchaseManager.Instance != null ? PurchaseManager.Instance.GetProduct(PurchaseManager.NO_ADS) : null;
            return p != null ? p.price : "";
        }
    }

    // ===================== 1. 광고 제거 상태 =====================

    /// <summary>
    /// 현재 로그인한 계정이 광고 제거를 구매했는가 ([변경] 서버 구매 기록 기준)
    /// </summary>
    public bool NoAds => AuthManager.IsLoggedIn && PurchaseManager.Instance != null && PurchaseManager.Instance.IsOwned(PurchaseManager.NO_ADS);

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
        DummyAnalytics.Log("ad_show", "kind", "interstitial");             // [신규] 14강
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
        DummyAnalytics.Log("ad_show", "kind", "rewarded");                 // [신규] 14강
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
            DummyAnalytics.Log("ad_reward", "reward", "energy_" + energy.rewardAmount);   // [신규] 14강 : 끝까지 봤을 때만
            energy.AddReward(ok => onDone?.Invoke(ok));
        });
    }

    // ===================== 3. 광고 제거 구매 =====================
    // [변경] PlayerPrefs + 클라이언트 혼자 판단하던 더미 결제 → PurchaseManager (결제 서버 → 영수증 → 우리 서버 검증)

    /// <summary>
    /// 설정창의 [광고 제거] 버튼에서 호출. 결과는 onDone(성공 여부)
    /// </summary>
    public void PurchaseRemoveAds(Action<bool> onDone = null)
    {
        if (NoAds) { onDone?.Invoke(true); return; }
        if (PurchaseManager.Instance == null) { onDone?.Invoke(false); return; }
        PurchaseManager.Instance.Buy(PurchaseManager.NO_ADS, (ok, message) =>
        {
            OnNoAdsChanged?.Invoke();
            onDone?.Invoke(ok);
        });
    }

    /// <summary>
    /// 구매 복원 : 서버의 구매 기록을 다시 읽음 (로그인 직후 / 설정창의 복원 버튼)
    /// </summary>
    public void RestorePurchases(Action<bool> onDone = null)
    {
        if (PurchaseManager.Instance == null) { onDone?.Invoke(false); return; }
        PurchaseManager.Instance.Init(_ =>
        {
            OnNoAdsChanged?.Invoke();
            onDone?.Invoke(NoAds);
        });
    }

    // ===================== 4. 광고 횟수 기록 (11강 AdStats) =====================

    // [변경] PlayerPrefs 대신 서버의 현재 값을 읽어 +1
    private void CountAd(string kind)
    {
        if (AuthManager.IsLoggedIn) StartCoroutine(CountRoutine(kind));
    }

    private IEnumerator CountRoutine(string kind)
    {
        if (DbUrl == "") yield break;
        string url = DbUrl + "/adstats/" + AuthManager.Uid + "/" + kind + ".json";
        UnityWebRequest r = null;
        yield return SendWithAuth(t => UnityWebRequest.Get(url + "?auth=" + t), x => r = x);
        int n = 0;
        if (r != null && r.result == UnityWebRequest.Result.Success) int.TryParse(r.downloadHandler.text.Trim(), out n);
        r?.Dispose();
        yield return PutRoutine(kind, (n + 1).ToString());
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
