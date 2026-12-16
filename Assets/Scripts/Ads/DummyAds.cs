using UnityEngine;
using UnityEngine.EventSystems;
using System;
using System.Collections;

// 11강 더미 광고 SDK (내 게임용 수정본)
// 실제 광고 SDK 와 같은 순서로 동작: 미리 로드 → 준비 확인 → 표시 → 닫힘 → 다시 로드
//
// [수업 코드와 다른 점]
// - MainLobby 씬에 한 번만 배치하고 DontDestroyOnLoad (모든 게임 씬에서 공유, 광고 미리 받아 둔 것도 유지)
// - 메디에이션 기본값이 비딩 (useBidding = true)
// - [변경] 보상형 광고 : 에너지 충전용으로 사용 (AdManager.ShowRewardedForEnergy)
//
// 사용법 (직접 부르지 말고 AdManager 를 통해 부르세요)
//   DummyAds.Instance.ShowInterstitial(닫힌 뒤 부를 함수);
[Serializable]
public class DummyNetwork
{
    public string name;                            // 네트워크 이름
    public float eCPM;                             // 평균 단가 ($, 노출 1000 번당)
    [Range(0f, 1f)] public float fillRate;         // 광고를 채워 줄 확률
}

public class DummyAds : MonoBehaviour
{
    public static DummyAds Instance;
    [Tooltip("광고 화면(OnGUI) 글꼴. 웹 빌드에는 기본 글꼴에 한글이 없음")]
    public Font guiFont;   // [신규] 한글 깨짐 수정
    public DummyNetwork[] networks = {             // 위에서부터 워터폴 순서 (비딩에서는 순서 무관)
        new DummyNetwork { name = "Network A", eCPM = 10f, fillRate = 0.5f },
        new DummyNetwork { name = "Network B", eCPM = 9f, fillRate = 0.6f },
        new DummyNetwork { name = "Network C", eCPM = 7f, fillRate = 0.8f },
    };
    public bool useBidding = true;                 // [변경] 기본값 비딩. 꺼짐: 워터폴 / 켜짐: 비딩
    public bool noFill;                            // 켜면 모든 네트워크가 광고 없음 (테스트용)
    public float askSeconds = 0.5f;                // 네트워크 한 곳에 물어보는 데 걸리는 시간
    public float interstitialSeconds = 3f;         // 전면 광고 길이
    public float rewardedSeconds = 5f;             // 보상형 광고 길이 (에너지 충전)

    public static int Impressions;                 // 누적 노출 수
    public static float Revenue;                   // 누적 예상 수익 ($)

    DummyNetwork interstitialAd, rewardedAd;       // 받아 둔 광고. 없으면 null
    float interstitialPrice, rewardedPrice;
    int asked; float pickedPrice;                  // 마지막 Pick 의 결과
    bool showing, canClose, closed;
    string label = "";
    float prevScale = 1f;

    void Awake()
    {
        // [변경] 로비에 다시 돌아왔을 때 생기는 중복 제거 (ScoreSaver 와 같은 방식)
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        if (Instance != this) return;              // [변경] 중복으로 지워질 오브젝트는 로드하지 않음
        LoadInterstitial();                        // 시작하자마자 미리 받아 둠
        LoadRewarded();                            // [변경] 에너지 충전용 보상형 광고도 미리 받아 둠
    }

    // ---------- 로드
    public void LoadInterstitial() { StartCoroutine(Load(false)); }
    public void LoadRewarded() { StartCoroutine(Load(true)); }
    public bool IsInterstitialReady() { return interstitialAd != null; }
    public bool IsRewardedReady() { return rewardedAd != null; }

    IEnumerator Load(bool rewarded)
    {
        Debug.Log((rewarded ? "Rewarded" : "Interstitial") + " 로드 요청 (" + (useBidding ? "비딩" : "워터폴") + ")");
        DummyNetwork ad = Pick(true); float price = pickedPrice;   // 가격은 고른 직후에 따로 보관 (기다리는 동안 다른 로드가 덮어씀)
        yield return new WaitForSecondsRealtime(askSeconds * (useBidding ? 1 : asked));   // 워터폴은 물어본 만큼 오래 걸림
        if (rewarded) { rewardedAd = ad; rewardedPrice = price; } else { interstitialAd = ad; interstitialPrice = price; }
        Debug.Log((rewarded ? "Rewarded " : "Interstitial ") + (ad != null ? "loaded: " + ad.name : "load failed (no fill)"));
        if (ad != null) yield break;
        yield return new WaitForSecondsRealtime(2f);          // 실패하면 잠시 뒤 다시 시도
        StartCoroutine(Load(rewarded));
    }

    // 메디에이션: 네트워크들에 물어보고 하나를 고름. 고른 가격은 pickedPrice 에
    DummyNetwork Pick(bool log)
    {
        DummyNetwork winner = null; asked = 0; pickedPrice = 0f;
        foreach (DummyNetwork n in networks)
        {
            asked++;
            bool filled = !noFill && UnityEngine.Random.value < n.fillRate;
            float price = n.eCPM * UnityEngine.Random.Range(0.5f, 1.5f);    // 같은 네트워크도 요청마다 값이 다름
            if (log) Debug.Log("    " + n.name + (filled ? " : $" + price.ToString("F1") : " : 광고 없음"));
            if (!filled) continue;
            if (price > pickedPrice || !useBidding) { winner = n; pickedPrice = price; }
            if (!useBidding) break;                                         // 워터폴: 처음 채운 곳에서 멈춤
        }                                                                   // 비딩: 끝까지 묻고 가장 비싼 곳
        return winner;
    }

    // ---------- 표시
    public void ShowInterstitial(Action onClosed)
    {
        if (interstitialAd == null) { onClosed(); return; }   // 광고가 없으면 기다리지 않고 진행
        DummyNetwork ad = interstitialAd; interstitialAd = null;
        StartCoroutine(Play(ad, interstitialPrice, interstitialSeconds, false, earned => onClosed()));
    }

    public void ShowRewarded(Action<bool> onClosed)            // onClosed(true) = 끝까지 봄
    {
        if (rewardedAd == null) { onClosed(false); return; }
        DummyNetwork ad = rewardedAd; rewardedAd = null;
        StartCoroutine(Play(ad, rewardedPrice, rewardedSeconds, true, onClosed));
    }

    IEnumerator Play(DummyNetwork ad, float price, float seconds, bool rewarded, Action<bool> onClosed)
    {
        Impressions++; Revenue += price / 1000f; Debug.Log("노출 " + Impressions + "회, 누적 예상 수익 $" + Revenue.ToString("F4"));
        Pause(true);                                           // 광고 중: 게임 정지, 소리 끔
        showing = true; closed = false; canClose = rewarded;   // 전면은 끝나기 전에는 닫을 수 없음
        while (seconds > 0f && !closed)
        {
            label = (rewarded ? "보상형 광고 " : "전면 광고 ") + Mathf.CeilToInt(seconds) + "\n" + ad.name;
            seconds -= Time.unscaledDeltaTime; yield return null;
        }
        bool earned = !closed; label = "광고 끝"; canClose = true;   // 끝까지 봤는가
        while (!closed) yield return null;                     // 닫기 버튼을 기다림
        showing = false; Pause(false);
        if (rewarded) LoadRewarded(); else LoadInterstitial(); // 다음 광고를 미리 받음
        onClosed(earned);                                      // 게임 쪽 함수를 부름
    }

    void Pause(bool on)
    {
        if (on) { prevScale = Time.timeScale; Time.timeScale = 0f; }
        else Time.timeScale = prevScale;
        AudioListener.pause = on;
        if (on) InputBlocker.Block(); else InputBlocker.Release();   // [변경] 광고 뒤의 게임 버튼이 눌리지 않게 (투명 패널)
    }

    // ---------- 설정 비교용. Inspector 에서 DummyAds 컴포넌트 이름을 우클릭 → 100회 시뮬레이션
    [ContextMenu("100회 시뮬레이션")]
    void Simulate()
    {
        int filled = 0, askedSum = 0; float sum = 0f;
        for (int i = 0; i < 100; i++)
        {
            DummyNetwork ad = Pick(false);
            askedSum += useBidding ? 1 : asked;
            if (ad != null) { filled++; sum += pickedPrice; }
        }
        Debug.Log((useBidding ? "비딩" : "워터폴") + " 100회: 채움 " + filled + "%, 평균 eCPM $" + (filled > 0 ? sum / filled : 0f).ToString("F1")
            + ", 예상 수익 $" + (sum / 1000f).ToString("F3") + ", 평균 대기 " + (askedSum / 100f * askSeconds).ToString("F2") + "초");
    }

    // ---------- 광고 화면 (코드로 직접 그림)
    void OnGUI()
    {
        if (!showing) return;
        GUI.depth = -1000;
        if (guiFont != null) GUI.skin.font = guiFont;   // [신규] 한글 글꼴
        GUI.color = new Color(0.07f, 0.1f, 0.15f, 1f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
        int unit = Mathf.Max(Screen.height / 18, 16);
        GUIStyle text = new GUIStyle(GUI.skin.label) { fontSize = unit, alignment = TextAnchor.MiddleCenter };
        if (guiFont != null) text.font = guiFont;   // [수정] 스타일에도 직접 지정
        GUI.Label(new Rect(0, 0, Screen.width, Screen.height), label, text);
        if (!canClose) return;
        GUIStyle button = new GUIStyle(GUI.skin.button) { fontSize = unit };
        if (guiFont != null) button.font = guiFont;
        if (GUI.Button(new Rect(Screen.width - unit * 2.4f, unit * 0.4f, unit * 2f, unit * 2f), "X", button)) closed = true;
    }
}
