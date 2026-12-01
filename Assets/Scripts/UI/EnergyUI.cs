using TMPro;
using UnityEngine;

/// <summary>
/// 번개 아이콘 옆 에너지 숫자 표시 ("7/10")
/// 에너지가 바뀔 때마다 자동 갱신 + 뽀잉 연출. 로비 / 게임 선택 / 결과 화면 어디든 붙여서 사용
/// </summary>
public class EnergyUI : MonoBehaviour
{
    [Header("표시")]
    public TMP_Text energyText;
    [Tooltip("{0} = 현재 에너지, {1} = 최대 에너지")]
    public string format = "{0}/{1}";

    [Header("연출 (선택) : 숫자가 바뀔 때 튕길 대상. 보통 번개 아이콘")]
    public Transform bounceTarget;

    private EnergyManager subscribed;
    private int lastShown = int.MinValue;
    private Vector3 baseScale = Vector3.one;

    private void Awake()
    {
        if (bounceTarget != null) baseScale = bounceTarget.localScale;
    }

    private void OnEnable()
    {
        subscribed = EnergyManager.Instance;
        if (subscribed != null) subscribed.OnEnergyChanged += Refresh;
        lastShown = int.MinValue;
        Refresh();
    }

    private void OnDisable()
    {
        if (subscribed != null) subscribed.OnEnergyChanged -= Refresh;
        subscribed = null;
    }

    private void Refresh()
    {
        if (energyText == null) return;
        EnergyManager m = EnergyManager.Instance;

        if (m == null || !m.IsLoaded)
        {
            energyText.text = string.Format(format, "-", m != null ? m.maxEnergy : 10);
            return;
        }

        int shown = m.DisplayEnergy;
        energyText.text = string.Format(format, shown, m.maxEnergy);

        // 처음 표시할 때는 튕기지 않고, 값이 바뀔 때만 튕김
        if (lastShown != int.MinValue && lastShown != shown && bounceTarget != null)
            DOTweenManager.PunchBounce(bounceTarget, baseScale, 0.8f, 1.25f, 0.3f);
        lastShown = shown;
    }
}
