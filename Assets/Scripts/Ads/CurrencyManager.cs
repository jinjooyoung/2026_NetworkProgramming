using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 인게임 재화(코인) 관리 - Firebase Realtime Database coins/{uid} 에 저장 (EnergyManager 와 같은 구조)
///
/// 저장 형식 : coins / {uid} = { "value": 1250, "games": 37, "updatedAt": 서버시각(ms) }
///   - value     : 보유 코인
///   - games     : 코인을 받은 판 수 (한 판에 한 번만 받았는지 확인용 + 데이터 추적에도 사용 가능)
///   - updatedAt : 서버가 채워 넣는 시각 ({".sv":"timestamp"})
///
/// 서버(보안 규칙)가 허용하는 변화
///   1) 처음 생성 : value 0, games 0
///   2) 획득     : games +1, value 증가량 0 ~ 1000 (점수 최대 100000 / 100),
///                 그리고 마지막 획득 이후에 에너지가 쓰였을 때만 (= 한 판에 한 번만)
///   3) 사용     : value 감소, games 그대로 (상점용으로 미리 열어 둠)
///   ※ 결제로 산 코인은 결제 서버(Cloudflare Worker)가 직접 더함 (규칙을 거치지 않는 서비스 계정 권한)
///
/// MainLobby 씬의 AdSystem 오브젝트에 EnergyManager 와 함께 붙임. DB 주소는 ScoreSaver 의 값을 씀
/// </summary>
public class CurrencyManager : MonoBehaviour
{
    public static CurrencyManager Instance;

    // [변경] 점수 / 10 → 점수 / 100 (코인 1개의 가치를 높임)
    // 인스펙터 값이 코드 값을 덮어쓰지 않도록 상수로 둠. Firebase 규칙의 1000 과 맞춰야 함
    public const int SCORE_DIVISOR = 100;
    public const int MAX_REWARD_PER_GAME = 1000;   // 점수 최대 100000 / 100

    public int Coins { get; private set; }
    public int Games { get; private set; }
    public bool IsLoaded { get; private set; }

    /// <summary>
    /// 화면에 보여 줄 값 : 서버 응답을 기다리는 획득분을 미리 더한 값
    /// </summary>
    public int DisplayCoins => Coins + pendingEarn;

    public event Action OnCoinsChanged;

    private int pendingEarn;
    private readonly Queue<IEnumerator> jobs = new Queue<IEnumerator>();
    private bool running;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    #region 공개 함수

    /// <summary>
    /// 점수에 맞는 보상 계산 (점수 / 100, 최대 1000)
    /// </summary>
    public int CalcReward(int score) => Mathf.Clamp(score / SCORE_DIVISOR, 0, MAX_REWARD_PER_GAME);

    /// <summary>
    /// 서버에서 코인 읽기 (없으면 0으로 생성). 로비에서 로그인 후 호출
    /// </summary>
    public void Load(Action<bool> onDone = null) { Enqueue(LoadRoutine(onDone)); }

    /// <summary>
    /// 한 판 끝난 뒤 코인 획득. 반드시 에너지 소모가 서버에 저장된 뒤에 호출해야 규칙을 통과함
    /// </summary>
    public void Earn(int amount, Action<bool> onDone = null)
    {
        amount = Mathf.Clamp(amount, 0, MAX_REWARD_PER_GAME);
        pendingEarn += amount;
        OnCoinsChanged?.Invoke();
        Enqueue(WriteRoutine(amount, 1, ok =>
        {
            pendingEarn = Mathf.Max(0, pendingEarn - amount);
            OnCoinsChanged?.Invoke();
            onDone?.Invoke(ok);
        }));
    }

    /// <summary>
    /// 코인 사용 (상점 / 더미 결제용). 부족하면 false
    /// </summary>
    public void Spend(int amount, Action<bool> onDone = null)
    {
        if (amount <= 0 || amount > Coins) { onDone?.Invoke(false); return; }
        Enqueue(WriteRoutine(-amount, 0, onDone));
    }

    /// <summary>
    /// 로그아웃 시 이전 사용자의 값 비움
    /// </summary>
    public void Clear()
    {
        jobs.Clear();
        IsLoaded = false; Coins = 0; Games = 0; pendingEarn = 0;
        OnCoinsChanged?.Invoke();
    }

    #endregion

    #region 순서대로 처리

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

        UnityWebRequest r = null;
        yield return SendWithAuth(t => UnityWebRequest.Get(CoinUrl + "?auth=" + t), x => r = x);
        bool ok = r != null && r.result == UnityWebRequest.Result.Success;
        string text = ok ? r.downloadHandler.text : "";
        if (!ok) Debug.LogWarning($"[CurrencyManager] 코인 읽기 실패 {r?.error}\n{r?.downloadHandler.text}");
        r?.Dispose();
        if (!ok) { onDone?.Invoke(false); yield break; }

        CoinData data = text.TrimStart().StartsWith("{") ? JsonUtility.FromJson<CoinData>(text) : null;
        if (data == null) // 처음 : 0 으로 생성
        {
            bool created = false;
            yield return Put(0, 0, s => created = s);
            onDone?.Invoke(created);
            yield break;
        }

        Apply(data.value, data.games);
        onDone?.Invoke(true);
    }

    private IEnumerator WriteRoutine(int delta, int deltaGames, Action<bool> onDone)
    {
        if (!IsLoaded) yield return LoadRoutine(null);
        if (!IsLoaded) { onDone?.Invoke(false); yield break; }

        int value = Coins + delta;
        if (value < 0) { onDone?.Invoke(false); yield break; }

        bool success = false;
        yield return Put(value, Games + deltaGames, s => success = s);
        if (!success) yield return LoadRoutine(null); // 거절 → 서버 값으로 다시 맞춤
        onDone?.Invoke(success);
    }

    private IEnumerator Put(int value, int games, Action<bool> onDone)
    {
        string body = "{\"value\":" + value + ",\"games\":" + games + ",\"updatedAt\":{\".sv\":\"timestamp\"}}";

        UnityWebRequest r = null;
        yield return SendWithAuth(t =>
        {
            UnityWebRequest req = UnityWebRequest.Put(CoinUrl + "?auth=" + t, body);
            req.SetRequestHeader("Content-Type", "application/json");
            return req;
        }, x => r = x);

        bool ok = r != null && r.result == UnityWebRequest.Result.Success;
        if (ok)
        {
            Apply(value, games);
            Debug.Log($"[CurrencyManager] 코인 {value} (판 수 {games})");
        }
        else Debug.LogWarning($"[CurrencyManager] 코인 저장 거절 {r?.error}\n{r?.downloadHandler.text}");
        r?.Dispose();
        onDone?.Invoke(ok);
    }

    private void Apply(int value, int games)
    {
        Coins = value; Games = games; IsLoaded = true;
        OnCoinsChanged?.Invoke();
    }

    #endregion

    #region 공통

    private string DbUrl => (ScoreSaver.Instance != null && !string.IsNullOrEmpty(ScoreSaver.Instance.dbUrl))
        ? ScoreSaver.Instance.dbUrl.TrimEnd('/') : "";

    private string CoinUrl => DbUrl + "/coins/" + AuthManager.Uid + ".json";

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
public class CoinData
{
    public int value;
    public int games;
    public long updatedAt;
}
