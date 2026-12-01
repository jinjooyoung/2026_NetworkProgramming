using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class GameSelectManager : MonoBehaviour
{
    public List<GameSelectButton> gameButtons;

    private void Start()
    {
        foreach (var btn in gameButtons)
        {
            if (btn != null) btn.InitButton();
        }
    }

    public void OnClickGameButton(int gameIndex)
    {
        // [신규] 에너지가 없으면 게임 대신 충전 팝업
        if (EnergyManager.Instance != null && !EnergyManager.Instance.CanPlay)
        {
            if (EnergyPopupUI.Instance != null) EnergyPopupUI.Instance.Show();
            else Debug.LogWarning("[GameSelectManager] 에너지가 없지만 EnergyPopupUI 가 씬에 없습니다.");
            return;
        }

        SceneManager.LoadScene(SceneNames.Game(gameIndex)); // [변경] 씬 이름 → SceneNames
    }

    public void OnClickMain() { SceneManager.LoadScene(SceneNames.MainLobby); } // [변경] 씬 이름 → SceneNames
}