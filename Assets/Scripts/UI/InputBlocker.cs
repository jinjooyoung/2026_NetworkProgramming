using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 결제 창 / 광고 화면처럼 코드(OnGUI)로 그리는 창이 떠 있는 동안 뒤의 UI 클릭을 막는 투명 패널
///
///   InputBlocker.Block();    창을 열 때
///   InputBlocker.Release();  창을 닫을 때 (손가락을 뗀 뒤 패널이 사라짐)
///
/// - 화면 전체를 덮는 투명 Image(Raycast Target 켬)를 가장 위(Sort Order 32000)에 깔아 둠
/// - 누르는 순간과 떼는 순간 모두 이 패널이 받기 때문에, 창의 버튼을 누른 클릭이 뒤의 버튼에 전달되지 않음
/// - OnGUI 버튼은 UGUI 와 별개라 패널이 있어도 그대로 눌림
/// - 처음 호출할 때 저절로 만들어지고 씬이 바뀌어도 유지됨 (씬에 따로 배치할 필요 없음)
/// - 여러 창이 겹쳐도 마지막 창이 닫힐 때까지 유지 (횟수로 관리)
/// </summary>
public class InputBlocker : MonoBehaviour
{
    private static InputBlocker instance;
    private static int count;

    private GameObject panel;
    private Coroutine hideRoutine;

    public static bool IsBlocking => instance != null && instance.panel.activeSelf;

    public static void Block()
    {
        InputBlocker b = Get();
        count++;
        if (b.hideRoutine != null) { b.StopCoroutine(b.hideRoutine); b.hideRoutine = null; }
        b.panel.SetActive(true);
    }

    public static void Release()
    {
        if (instance == null) return;
        count = Mathf.Max(0, count - 1);
        if (count > 0) return;
        if (instance.hideRoutine != null) instance.StopCoroutine(instance.hideRoutine);   // 항상 새로 시작
        instance.hideRoutine = instance.StartCoroutine(instance.HideAfterPointerUp());
    }

    // [수정] 손가락(마우스)이 떨어질 때까지 기다리되, 최대 maxWait 초만 기다림
    // OnGUI 버튼이 마우스 이벤트를 가져가 "떼는 순간"을 놓치는 경우 등에도 패널이 남지 않도록
    private const float MIN_WAIT = 0.12f;   // 누른 클릭이 뒤로 새지 않을 만큼만 최소 유지
    private const float MAX_WAIT = 0.5f;

    private IEnumerator HideAfterPointerUp()
    {
        float start = Time.realtimeSinceStartup;        // timeScale 0 이어도 흐르는 시간
        while (true)
        {
            float t = Time.realtimeSinceStartup - start;
            if (t >= MAX_WAIT) break;
            if (t >= MIN_WAIT && !IsPointerDown()) break;
            yield return null;
        }
        yield return null;                              // 떼는 프레임의 클릭이 처리될 때까지 한 프레임 더
        if (count == 0) panel.SetActive(false);
        hideRoutine = null;
    }

    private static bool IsPointerDown()
    {
        try { return Input.GetMouseButton(0); }
        catch { return false; }                         // 입력 설정에 따라 예외가 나도 막히지 않게
    }

    private static InputBlocker Get()
    {
        if (instance != null) return instance;

        GameObject root = new GameObject("InputBlocker");
        DontDestroyOnLoad(root);
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;                     // 모든 UI 보다 위
        root.AddComponent<GraphicRaycaster>();

        GameObject p = new GameObject("BlockPanel", typeof(RectTransform), typeof(Image));
        p.transform.SetParent(root.transform, false);
        RectTransform rt = (RectTransform)p.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        Image img = p.GetComponent<Image>();
        img.color = new Color(0f, 0f, 0f, 0f);         // 투명. 투명해도 클릭은 받음
        img.raycastTarget = true;
        p.SetActive(false);

        instance = root.AddComponent<InputBlocker>();
        instance.panel = p;
        return instance;
    }
}
