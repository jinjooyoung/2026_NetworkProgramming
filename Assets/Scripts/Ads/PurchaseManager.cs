using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 더미 결제 (13강 DummyIAP 흐름 + 2.9 영수증 서버 검증)
///
///  [구매 버튼] → Buy() → 결제 창 (OnGUI) → [결제하기]
///    → ① /api/pay    : 더미 결제 서버가 결제 승인 + 서명된 영수증 발급 + purchases 에 "paid" 기록
///    → ② /api/verify : 우리 서버가 영수증 서명·주인·거래 기록을 확인한 뒤 지급 + "granted" 기록
///    → 결과 창 → 게임 쪽 콜백
///
/// - 구매 기록과 지급은 서버(Cloudflare Worker)만 씀. 게임은 purchases 를 읽기만 함 (Firebase 규칙)
/// - PlayerPrefs 를 쓰지 않음 : 광고 제거 보유 여부도 서버의 구매 기록으로 판단 (구매 복원 2.8)
/// - 로그인 시 Init() : 구매 기록을 읽어 보유 상품 복원 + "paid" 인 채 남은 거래(지급 누락 2.3)를 다시 검증
///
/// MainLobby 씬의 AdSystem 오브젝트에 붙임 (DontDestroyOnLoad). DB 주소는 ScoreSaver 의 값을 씀
/// </summary>
public class PurchaseManager : MonoBehaviour
{
    public static PurchaseManager Instance;

    [Tooltip("결제 창(OnGUI) 글꼴. 웹 빌드에는 기본 글꼴에 한글이 없어서 한글 글꼴을 꼭 넣어야 함")]
    [SerializeField] private Font guiFont;   // [신규] 한글 깨짐 수정

    public const string COIN_PACK = "coin_300";
    public const string NO_ADS = "no_ads";

    [Serializable]
    public class ProductInfo                   // 화면 표시용. 실제 가격·지급량은 서버(worker)가 정함
    {
        public string id;
        public string title;
        public string price;
    }

    public enum TestMode { Normal, CardDeclined, ForgedReceipt }

    [Header("결제 서버 주소 (Cloudflare 배포 주소, 끝에 / 없이)")]
    [Tooltip("비워 두면 웹 빌드에서는 지금 접속한 주소를 사용. 에디터에서 테스트하려면 workers.dev 주소를 입력")]
    public string apiBaseUrl = "";

    [Header("상품 (표시용)")]
    public ProductInfo[] products =
    {
        new ProductInfo { id = COIN_PACK, title = "코인 300개", price = "1,300원" },
        new ProductInfo { id = NO_ADS, title = "광고 제거", price = "3,300원" },
    };

    [Header("테스트 (발표 시연용)")]
    [Tooltip("CardDeclined : 결제 서버가 거절 / ForgedReceipt : 영수증을 조작해서 보냄 → 우리 서버가 거절")]
    public TestMode testMode = TestMode.Normal;

    public bool IsReady { get; private set; }
    public event Action OnChanged;              // 보유 상품이 바뀌면 (설정창 버튼 갱신용)

    private readonly HashSet<string> owned = new HashSet<string>();

    // 결제 창 상태
    private enum Screen_ { None, Confirm, Processing, Result }
    private Screen_ screen = Screen_.None;
    private ProductInfo current;
    private string resultText = "";
    private string resultState = "";        // [신규] Success / Cancelled / Failed / VerifyFailed / AlreadyOwned
    private bool resultOk;
    private Action<bool, string> callback;
    private float prevScale = 1f;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    #region 공개 함수

    public bool IsOwned(string productId) => owned.Contains(productId);

    public ProductInfo GetProduct(string id) => Array.Find(products, p => p.id == id);

    /// <summary>
    /// 로그인 후 호출 : 서버 구매 기록 읽기 → 보유 상품 복원 + 지급 안 된 거래 다시 검증
    /// </summary>
    public void Init(Action<bool> onDone = null) { StartCoroutine(InitRoutine(onDone)); }

    /// <summary>
    /// 로그아웃 시 이전 사용자의 보유 상품 비움
    /// </summary>
    public void Clear()
    {
        owned.Clear();
        IsReady = false;
        OnChanged?.Invoke();
    }

    /// <summary>
    /// 결제 창을 띄움. 끝나면 onResult(성공 여부, 안내 문구)
    /// </summary>
    public void Buy(string productId, Action<bool, string> onResult)
    {
        if (screen != Screen_.None) return;                               // 결제 창이 이미 떠 있음
        if (!AuthManager.IsLoggedIn) { onResult?.Invoke(false, "로그인이 필요해요"); return; }
        current = GetProduct(productId);
        if (current == null) { onResult?.Invoke(false, "없는 상품"); return; }
        if (productId == NO_ADS && IsOwned(NO_ADS)) { onResult?.Invoke(false, "이미 보유한 상품이에요"); return; }

        callback = onResult;
        Pause(true);
        screen = Screen_.Confirm;
    }

    #endregion

    #region 구매 흐름

    private IEnumerator BuyRoutine()
    {
        screen = Screen_.Processing;

        // ① 결제 요청 → 영수증
        ApiResult pay = null;
        string testFlag = testMode == TestMode.CardDeclined ? ",\"test\":\"fail\"" : "";
        yield return Post("/api/pay", "{\"idToken\":\"" + AuthManager.IdToken + "\",\"product\":\"" + current.id + "\"" + testFlag + "}", r => pay = r);
        if (!pay.ok) { Finish(false, pay.alreadyOwned ? "이미 보유한 상품이에요" : "결제 실패 : " + pay.error, pay.alreadyOwned ? "AlreadyOwned" : "Failed"); if (pay.alreadyOwned) yield return InitRoutine(null); yield break; }

        string receipt = pay.receipt;
        if (testMode == TestMode.ForgedReceipt) receipt = ForgeReceipt(receipt);   // 시연 : 영수증 조작

        // ② 우리 서버에 영수증 검증 + 지급 요청
        ApiResult verify = null;
        yield return VerifyRoutine(receipt, r => verify = r);
        if (!verify.ok) { Finish(false, "검증 실패 : " + verify.error, "VerifyFailed"); yield break; }

        Finish(true, "결제 완료");
    }

    private IEnumerator VerifyRoutine(string receipt, Action<ApiResult> done)
    {
        ApiResult verify = null;
        yield return Post("/api/verify", "{\"idToken\":\"" + AuthManager.IdToken + "\",\"receipt\":\"" + receipt + "\"}", r => verify = r);

        if (verify.ok) Grant(verify.product);
        done?.Invoke(verify);
    }

    // 서버가 지급을 마친 뒤 게임 쪽 상태만 맞춤 (실제 지급은 이미 서버가 함)
    private void Grant(string productId)
    {
        if (productId == NO_ADS) owned.Add(NO_ADS);
        if (productId == COIN_PACK && CurrencyManager.Instance != null) CurrencyManager.Instance.Load(); // 서버 코인 다시 읽기
        OnChanged?.Invoke();
    }

    private void Finish(bool ok, string message, string state = null)
    {
        resultState = state ?? (ok ? "Success" : "Failed");   // [신규] 14강 purchase 이벤트의 state
        resultOk = ok;
        resultText = message;
        screen = Screen_.Result;
        Debug.Log($"[PurchaseManager] {current?.id} → {(ok ? "성공" : "실패")} {message}");
    }

    private void Close()
    {
        // [신규] 14강 : 성공뿐 아니라 취소·실패도 기록해야 결제 창에서 몇 명이 돌아서는지 알 수 있음
        if (current != null) DummyAnalytics.Log("purchase", "product", current.id, "state", resultState);

        screen = Screen_.None;
        Pause(false);
        Action<bool, string> cb = callback;
        callback = null;
        cb?.Invoke(resultOk, resultText);
    }

    // 시연용 : 영수증 내용(상품)을 바꿔치기. 서명은 그대로라 서버가 위조를 알아챔
    private static string ForgeReceipt(string receipt)
    {
        string[] parts = receipt.Split('.');
        string b64 = parts[0].Replace('-', '+').Replace('_', '/');
        b64 += new string('=', (4 - b64.Length % 4) % 4);
        string payload = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        payload = payload.Replace("\"coin_300\"", "\"no_ads\"").Replace("\"price\":1300", "\"price\":0").Replace("\"price\":3300", "\"price\":0");
        string forged = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return forged + "." + parts[1];
    }

    #endregion

    #region 구매 복원

    private IEnumerator InitRoutine(Action<bool> onDone)
    {
        IsReady = false;
        owned.Clear();
        if (!AuthManager.IsLoggedIn || DbUrl == "") { onDone?.Invoke(false); yield break; }

        string text = null;
        for (int attempt = 0; attempt < 2 && text == null; attempt++)   // 401(토큰 만료)이면 재발급 후 한 번 더
        {
            string url = DbUrl + "/purchases/" + AuthManager.Uid + ".json?auth=" + AuthManager.IdToken;
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.timeout = 15;
                yield return req.SendWebRequest();
                if (req.responseCode == 401 && attempt == 0) { yield return AuthManager.RefreshIdToken(); continue; }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("[PurchaseManager] 구매 기록 읽기 실패 (규칙에 purchases 가 있는지 확인) " + req.error);
                    onDone?.Invoke(false);
                    yield break;
                }
                text = req.downloadHandler.text;
            }
        }
        if (text == null) { onDone?.Invoke(false); yield break; }

        // { "T123": {"product":"no_ads","status":"granted",...}, ... } 를 한 건씩 읽음
        List<string> pendingReceipts = new List<string>();
        foreach (Match m in Regex.Matches(text ?? "", @"\{[^{}]*\}"))
        {
            PurchaseRecord r = JsonUtility.FromJson<PurchaseRecord>(m.Value);
            if (r == null || string.IsNullOrEmpty(r.product)) continue;
            if (r.status == "granted") { if (r.product == NO_ADS) owned.Add(NO_ADS); }
            else if (r.status == "paid" && !string.IsNullOrEmpty(r.receipt)) pendingReceipts.Add(r.receipt);
        }

        // 결제는 됐는데 지급 전에 꺼진 거래 → 다시 검증해서 지급 (2.3 지급 누락)
        foreach (string receipt in pendingReceipts)
        {
            Debug.Log("[PurchaseManager] 지급되지 않은 결제를 다시 처리합니다.");
            yield return VerifyRoutine(receipt, null);
        }

        IsReady = true;
        Debug.Log($"[PurchaseManager] 구매 기록 복원 완료. 광고 제거 : {IsOwned(NO_ADS)}");
        OnChanged?.Invoke();
        onDone?.Invoke(true);
    }

    #endregion

    #region 통신

    [Serializable]
    private class ApiResult
    {
        public bool ok;
        public string error;
        public string receipt;
        public string product;
        public bool alreadyOwned;
    }

    [Serializable]
    private class PurchaseRecord
    {
        public string product;
        public string status;
        public string receipt;
    }

    // [수정] 서버가 401(토큰 만료 등)이면 토큰을 재발급해서 한 번 더 보냄
    private IEnumerator Post(string path, string body, Action<ApiResult> done)
    {
        ApiResult first = null;
        long code = 0;
        yield return PostOnce(path, body, (r, c) => { first = r; code = c; });
        if (code != 401) { done(first); yield break; }

        string oldToken = AuthManager.IdToken;
        yield return AuthManager.RefreshIdToken();
        if (AuthManager.IdToken == oldToken) { done(first); yield break; }   // 재발급 실패 → 처음 결과 그대로
        yield return PostOnce(path, body.Replace(oldToken, AuthManager.IdToken), (r, c) => done(r));
    }

    private IEnumerator PostOnce(string path, string body, Action<ApiResult, long> done)
    {
        using (UnityWebRequest req = new UnityWebRequest(ApiBase + path, "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 20;
            yield return req.SendWebRequest();

            string text = req.downloadHandler.text;
            ApiResult r = null;
            try { r = JsonUtility.FromJson<ApiResult>(text); } catch { }
            if (r == null) r = new ApiResult { error = req.error ?? "응답 없음" };
            if (req.result == UnityWebRequest.Result.Success && string.IsNullOrEmpty(r.error))
                r.ok = true;                                    // /api/pay 응답에는 ok 필드가 없으므로 성공 코드로 판단
            else r.ok = false;
            if (!r.ok && string.IsNullOrEmpty(r.error)) r.error = req.error;
            done(r, req.responseCode);
        }
    }

    private string ApiBase
    {
        get
        {
            if (!string.IsNullOrEmpty(apiBaseUrl)) return apiBaseUrl.TrimEnd('/');
            // 웹 빌드 : 게임이 열린 주소 (예 https://xxx.workers.dev/index.html → https://xxx.workers.dev)
            if (string.IsNullOrEmpty(Application.absoluteURL))
            {
                Debug.LogError("[PurchaseManager] 에디터에서는 Api Base Url 에 workers.dev 주소를 입력해야 결제할 수 있어요.");
                return "";
            }
            return new Uri(Application.absoluteURL).GetLeftPart(UriPartial.Authority);
        }
    }

    private string DbUrl => (ScoreSaver.Instance != null && !string.IsNullOrEmpty(ScoreSaver.Instance.dbUrl))
        ? ScoreSaver.Instance.dbUrl.TrimEnd('/') : "";

    #endregion

    #region 결제 창 (DummyIAP 와 같은 방식으로 코드로 그림)

    // [수정] EventSystem 을 껐다 켜는 방식 → 투명 패널(InputBlocker)을 깔아 뒤의 UI 클릭을 막음
    // (껐다 켜는 순간 누르고 있던 클릭이 뒤의 버튼에 전달되던 문제 해결)
    private void Pause(bool on)
    {
        if (on)
        {
            prevScale = Time.timeScale; Time.timeScale = 0f;
            InputBlocker.Block();
        }
        else
        {
            Time.timeScale = prevScale;
            InputBlocker.Release();
        }
    }

    private void OnGUI()
    {
        if (screen == Screen_.None || current == null) return;
        GUI.depth = -2000;
        // [수정] 한글 글꼴: 비어 있으면 DummyAds 의 글꼴을 대신 사용
        Font font = guiFont != null ? guiFont : (DummyAds.Instance != null ? DummyAds.Instance.guiFont : null);
        if (font != null) GUI.skin.font = font;
        int unit = Mathf.Max(Screen.height / 22, 14);
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        float w = Mathf.Min(Screen.width * 0.86f, unit * 17f), h = unit * 10f;
        Rect card = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        GUI.color = Color.white;
        GUI.DrawTexture(card, Texture2D.whiteTexture);

        GUIStyle small = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(unit * 0.6f), alignment = TextAnchor.MiddleCenter, wordWrap = true };
        small.normal.textColor = new Color(0.42f, 0.48f, 0.55f);
        GUIStyle big = new GUIStyle(GUI.skin.label) { fontSize = unit, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        big.normal.textColor = new Color(0.1f, 0.16f, 0.24f);
        GUIStyle button = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(unit * 0.8f) };
        if (font != null) { small.font = font; big.font = font; button.font = font; }   // [수정] 스타일에도 직접 지정

        GUI.Label(new Rect(card.x, card.y + unit * 0.6f, w, unit * 1.2f),
            "테스트 결제 (실제 결제 아님)" + (testMode != TestMode.Normal ? " · " + testMode : ""), small);
        GUI.Label(new Rect(card.x, card.y + unit * 2.2f, w, unit * 1.6f), current.title, big);
        Rect line = new Rect(card.x + unit * 0.5f, card.y + unit * 4.0f, w - unit, unit * 2.4f);
        Rect left = new Rect(card.x + unit, card.yMax - unit * 3f, w / 2f - unit * 1.5f, unit * 2f);
        Rect right = new Rect(card.x + w / 2f + unit * 0.5f, card.yMax - unit * 3f, w / 2f - unit * 1.5f, unit * 2f);
        Rect center = new Rect(card.x + w / 4f, card.yMax - unit * 3f, w / 2f, unit * 2f);

        if (screen == Screen_.Confirm)
        {
            GUI.Label(line, current.price, big);
            if (GUI.Button(left, "취소", button)) { resultOk = false; resultText = "결제를 취소했어요"; resultState = "Cancelled"; Close(); }
            if (GUI.Button(right, "결제하기", button)) StartCoroutine(BuyRoutine());
        }
        else if (screen == Screen_.Processing)
        {
            GUI.Label(line, "결제 승인 → 영수증 검증 중...", small);
        }
        else
        {
            GUI.Label(line, resultText, resultOk ? big : small);
            if (GUI.Button(center, "확인", button)) Close();
        }
    }

    #endregion
}
