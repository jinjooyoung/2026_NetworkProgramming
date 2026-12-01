using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 일일 에너지(플레이 횟수) 관리 - Firebase Realtime Database energy/{uid} 에 저장
///
/// 저장 형식 : energy / {uid} = { "value": 7, "day": 20417, "ads": 1, "updatedAt": 서버시각(ms) }
///   - value     : 남은 에너지
///   - day       : 한국 시간(KST) 기준 날짜 번호 (1970-01-01 = 0). 날짜가 바뀌면 maxEnergy 로 초기화
///   - ads       : 오늘 광고로 충전한 횟수 (하루 maxAdsPerDay 회까지)
///   - updatedAt : 서버가 채워 넣는 시각. {".sv":"timestamp"} 로 보내면 서버 시계로 바뀜
///
/// 서버(보안 규칙)가 허용하는 변화는 3가지뿐 → 클라이언트가 숫자를 마음대로 못 바꿈
///   1) 새 날짜 : value ≤ maxEnergy, ads = 0       (하루 한 번 초기화)
///   2) 소모    : value - 1, ads 그대로              (0 미만 불가)
///   3) 광고 보상: value + rewardAmount, ads + 1     (하루 maxAdsPerDay 회까지)
/// day 는 규칙이 서버 시계(now)와 비교하므로, 폰 시계를 바꿔도 충전되지 않음
///
/// MainLobby 씬의 AdSystem 오브젝트에 붙이고 DontDestroyOnLoad. DB 주소는 ScoreSaver 의 값을 씀
/// </summary>
public class EnergyManager : MonoBehaviour
{
    public static EnergyManager Instance;

    [Header("에너지 규칙 (Firebase 규칙의 숫자와 같아야 함)")]
    public int maxEnergy = 10;          // 하루 기본 에너지
    public int rewardAmount = 3;        // 광고 1회 보상
    public int maxAdsPerDay = 5;        // 하루 광고 충전 횟수 제한

    [Header("소모 시점")]
    [Tooltip("끄면 결과 화면이 뜰 때 소모 (기본). 켜면 카운트다운이 끝나고 게임이 시작될 때 소모")]
    public bool consumeAtGameStart = false;

    public int Energy { get; private set; }
    public int AdsToday { get; private set; }
    public bool IsLoaded { get; private set; }       // 서버 값을 한 번이라도 받았는가

    /// <summary>
    /// 플레이 가능 여부. 서버 값을 못 받았으면(통신 실패) 게임은 막지 않음 (10강 2.14 : 실패해도 게임은 계속)
    /// </summary>
    public bool CanPlay => !IsLoaded || DisplayEnergy > 0;

    /// <summary>
    /// 화면에 보여 줄 에너지 : 서버 응답을 기다리는 소모분을 미리 뺀 값 (결과 화면에서 바로 다시하기 방지)
    /// </summary>
    public int DisplayEnergy => Mathf.Max(0, Energy - pendingConsume);
    public bool CanWatchAdForEnergy => IsLoaded && AdsToday < maxAdsPerDay;

    public event Action OnEnergyChanged;

    private const long DAY_MS = 86400000L;
    private const long KST_OFFSET_MS = 9L * 3600000L;   // 규칙의 32400000 과 같은 값

    private int savedDay;                   // 서버에 저장된 day
    private long serverOffsetMs;            // 서버 시계 - 내 시계
    private readonly Queue<IEnumerator> jobs = new Queue<IEnumerator>();
    private bool running;
    private int pendingConsume;             // 서버에 보냈지만 아직 응답이 없는 소모 수

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    #region 공개 함수

    /// <summary>
    /// 서버에서 에너지를 읽음 (날짜가 바뀌었으면 초기화까지). 로비에서 로그인 후 호출
    /// </summary>
    public void Load(Action<bool> onDone = null) { Enqueue(LoadRoutine(onDone)); }

    /// <summary>
    /// 에너지 1 소모
    /// </summary>
    public void Consume(Action<bool> onDone = null)
    {
        pendingConsume++;
        OnEnergyChanged?.Invoke();
        Enqueue(WriteRoutine(-1, 0, ok =>
        {
            pendingConsume = Mathf.Max(0, pendingConsume - 1);
            OnEnergyChanged?.Invoke();
            onDone?.Invoke(ok);
        }));
    }

    /// <summary>
    /// 광고 보상 : 에너지 +rewardAmount, 오늘 광고 횟수 +1
    /// </summary>
    public void AddReward(Action<bool> onDone = null) { Enqueue(WriteRoutine(rewardAmount, 1, onDone)); }

    /// <summary>
    /// 로그아웃 시 이전 사용자의 값 비움
    /// </summary>
    public void Clear()
    {
        jobs.Clear();
        IsLoaded = false; Energy = 0; AdsToday = 0; savedDay = 0; pendingConsume = 0;
        OnEnergyChanged?.Invoke();
    }

    #endregion

    #region 순서대로 처리 (소모와 충전이 동시에 겹치지 않게)

    private void Enqueue(IEnumerator job)
    {
        jobs.Enqueue(job);
        if (!running) StartCoroutine(RunJobs());
    }

    private IEnumerator RunJobs()
    {
        running = true;
        while (jobs.Count > 0) yield return jobs.Dequeue();
        running = false;
    }

    #endregion

    #region 서버 통신

    private IEnumerator LoadRoutine(Action<bool> onDone)
    {
        if (!AuthManager.IsLoggedIn || DbUrl == "") { onDone?.Invoke(false); yield break; }

        // 1. 서버 시각 맞추기 (자정 초기화를 서버 시계 기준으로)
        yield return SyncServerTime();

        // 2. 내 에너지 읽기
        UnityWebRequest r = null;
        yield return SendWithAuth(t => UnityWebRequest.Get(EnergyUrl + "?auth=" + t), x => r = x);
        bool ok = r != null && r.result == UnityWebRequest.Result.Success;
        string text = ok ? r.downloadHandler.text : "";
        if (!ok) Debug.LogWarning($"[EnergyManager] 에너지 읽기 실패 {r?.error}\n{r?.downloadHandler.text}");
        r?.Dispose();
        if (!ok) { onDone?.Invoke(false); yield break; }

        int today = TodayKst();
        EnergyData data = text.TrimStart().StartsWith("{") ? JsonUtility.FromJson<EnergyData>(text) : null;

        // 3. 처음이거나 날짜가 바뀌었으면 초기화해서 저장
        if (data == null || data.day < today)
        {
            bool saved = false;
            yield return Put(maxEnergy, 0, today, s => saved = s);
            onDone?.Invoke(saved);
            yield break;
        }

        Apply(data.value, data.ads, data.day);
        onDone?.Invoke(true);
    }

    private IEnumerator WriteRoutine(int deltaValue, int deltaAds, Action<bool> onDone)
    {
        if (!IsLoaded) yield return LoadRoutine(null);
        if (!IsLoaded) { onDone?.Invoke(false); yield break; }

        int today = TodayKst();
        int value = Energy, ads = AdsToday;

        if (savedDay < today) // 플레이 중에 자정이 지났으면 오늘 값으로 초기화
        {
            value = maxEnergy; ads = 0;
            if (deltaAds > 0) // 새 날짜에는 이미 가득 찼으므로 광고 보상 대신 초기화만
            {
                bool reset = false;
                yield return Put(value, ads, today, s => reset = s);
                onDone?.Invoke(reset);
                yield break;
            }
        }

        if (deltaValue < 0 && value <= 0) { onDone?.Invoke(false); yield break; }        // 소모할 에너지 없음
        if (deltaAds > 0 && ads >= maxAdsPerDay) { onDone?.Invoke(false); yield break; } // 오늘 광고 충전 끝

        bool success = false;
        yield return Put(value + deltaValue, ads + deltaAds, today, s => success = s);

        // 규칙에 거절당함 (다른 탭에서 먼저 바꿨거나 시각이 어긋남) → 서버 값으로 다시 맞춤
        if (!success) yield return LoadRoutine(null);
        onDone?.Invoke(success);
    }

    /// <summary>
    /// energy/{uid} 를 통째로 교체. updatedAt 은 서버 시각으로 채워짐
    /// </summary>
    private IEnumerator Put(int value, int ads, int day, Action<bool> onDone)
    {
        // JsonUtility 로는 {".sv":"timestamp"} 를 만들 수 없어 직접 작성
        string body = "{\"value\":" + value + ",\"day\":" + day + ",\"ads\":" + ads + ",\"updatedAt\":{\".sv\":\"timestamp\"}}";

        UnityWebRequest r = null;
        yield return SendWithAuth(t =>
        {
            UnityWebRequest req = UnityWebRequest.Put(EnergyUrl + "?auth=" + t, body);
            req.SetRequestHeader("Content-Type", "application/json");
            return req;
        }, x => r = x);

        bool ok = r != null && r.result == UnityWebRequest.Result.Success;
        if (ok)
        {
            Apply(value, ads, day);
            Debug.Log($"[EnergyManager] 에너지 {value}/{maxEnergy} (오늘 광고 {ads}/{maxAdsPerDay})");
        }
        else Debug.LogWarning($"[EnergyManager] 에너지 저장 거절 {r?.error}\n{r?.downloadHandler.text}");
        r?.Dispose();
        onDone?.Invoke(ok);
    }

    /// <summary>
    /// 서버 시각 받아오기 : servertime/{uid} 에 {".sv":"timestamp"} 를 쓰면 응답으로 서버 시각(ms)이 옴
    /// 실패하면 내 기기 시계를 그대로 씀
    /// </summary>
    private IEnumerator SyncServerTime()
    {
        string url = DbUrl + "/servertime/" + AuthManager.Uid + ".json";
        UnityWebRequest r = null;
        yield return SendWithAuth(t =>
        {
            UnityWebRequest req = UnityWebRequest.Put(url + "?auth=" + t, "{\".sv\":\"timestamp\"}");
            req.SetRequestHeader("Content-Type", "application/json");
            return req;
        }, x => r = x);

        if (r != null && r.result == UnityWebRequest.Result.Success && long.TryParse(r.downloadHandler.text.Trim(), out long serverMs))
            serverOffsetMs = serverMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        else
            Debug.LogWarning("[EnergyManager] 서버 시각을 받지 못해 기기 시계를 사용합니다.");
        r?.Dispose();
    }

    private void Apply(int value, int ads, int day)
    {
        Energy = value; AdsToday = ads; savedDay = day; IsLoaded = true;
        OnEnergyChanged?.Invoke();
    }

    #endregion

    #region 공통

    private int TodayKst()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + serverOffsetMs;
        return (int)((now + KST_OFFSET_MS) / DAY_MS);
    }

    private string DbUrl => (ScoreSaver.Instance != null && !string.IsNullOrEmpty(ScoreSaver.Instance.dbUrl))
        ? ScoreSaver.Instance.dbUrl.TrimEnd('/') : "";

    private string EnergyUrl => DbUrl + "/energy/" + AuthManager.Uid + ".json";

    /// <summary>
    /// ScoreSaver / AdManager 와 같은 방식 : 401(토큰 만료)이면 토큰을 재발급해서 한 번 더 보냄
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

    #endregion
}

[Serializable]
public class EnergyData
{
    public int value;
    public int day;
    public int ads;
    public long updatedAt;
}
