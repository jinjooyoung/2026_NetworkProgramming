using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class GameSelectManager : MonoBehaviour
{
    public List<GameSelectButton> gameButtons;

    [Header("[신규] 안내 문구 (골드 부족, 해금 완료 등). 평소에는 투명")]
    public TMP_Text noticeText;

    private bool isUnlocking = false;

    private void Start()
    {
        foreach (var btn in gameButtons)
        {
            if (btn != null) btn.InitButton();
        }
    }

    public void OnClickGameButton(int gameIndex)
    {
        // [신규] 잠긴 게임 → 플레이 대신 300골드로 해금 시도
        CurrencyManager coin = CurrencyManager.Instance;
        if (coin != null && !coin.IsUnlocked(gameIndex))
        {
            TryUnlock(gameIndex);
            return;
        }

        // [신규] 에너지가 없으면 게임 대신 충전 팝업
        if (EnergyManager.Instance != null && !EnergyManager.Instance.CanPlay)
        {
            if (EnergyPopupUI.Instance != null) EnergyPopupUI.Instance.Show();
            else Debug.LogWarning("[GameSelectManager] 에너지가 없지만 EnergyPopupUI 가 씬에 없습니다.");
            return;
        }

        SceneManager.LoadScene(SceneNames.Game(gameIndex)); // [변경] 씬 이름 → SceneNames
    }

    // [신규] 해금 : 코인 차감 + 해금 기록을 서버에 함께 저장 → 성공하면 잠금 표시가 꺼지고, 다시 누르면 플레이
    private void TryUnlock(int gameIndex)
    {
        if (isUnlocking) return;   // 연타 방지
        isUnlocking = true;

        CurrencyManager.Instance.Unlock(gameIndex, (ok, message) =>
        {
            isUnlocking = false;
            if (this == null) return;

            GameSelectButton btn = gameButtons.Find(b => b != null && b.gameIndex == gameIndex);
            if (btn != null) btn.RefreshLock();

            if (ok)
            {
                DummyAnalytics.Log("coin_spend", "amount", CurrencyManager.UNLOCK_PRICE, "where", "unlock_game" + gameIndex);   // [신규] 14강
                ShowNotice("게임이 해금되었어요! 눌러서 플레이하세요");
                if (btn != null) DOTweenManager.PunchBounce(btn.transform, btn.transform.localScale, 0.8f, 1.2f, 0.35f);
                if (SoundManager.Instance != null) SoundManager.Instance.PlaySFX(SFXType.ScoreUp);
            }
            else
            {
                ShowNotice(message);
                if (SoundManager.Instance != null) SoundManager.Instance.PlaySFX(SFXType.ScoreDown);
            }
        });
    }

    // [신규] 안내 문구를 잠깐 보여 주고 사라지게
    private void ShowNotice(string message)
    {
        if (noticeText == null) { Debug.Log("[GameSelectManager] " + message); return; }
        noticeText.text = message;
        DOTweenManager.FadeInOut(noticeText, 1f, 0.15f, 1.8f, 0.4f);
    }

    public void OnClickMain() { SceneManager.LoadScene(SceneNames.MainLobby); } // [변경] 씬 이름 → SceneNames
}