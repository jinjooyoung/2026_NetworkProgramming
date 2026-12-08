using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class SettingPopup : MonoBehaviour
{
    public GameObject popupPanel;
    public Slider volumeSlider;
    public Toggle muteToggle;
    public CanvasGroup canvasGroup;

    // [수정] 새 씬은 설정창이 닫힌 채로 시작하므로 시간도 정상으로 되돌림
    // (설정창을 연 상태(timeScale 0)에서 씬이 바뀌면 카운트다운이 멈추던 문제 방지)
    // Awake 는 모든 Start 보다 먼저 실행되므로, 튜토리얼이 Start 에서 0 으로 멈추는 것은 그대로 동작
    private void Awake()
    {
        Time.timeScale = 1f;
    }

    private void Start()
    {
        if (popupPanel != null) popupPanel.SetActive(false);
        if (volumeSlider != null)
        {
            volumeSlider.value = AudioListener.volume;
            volumeSlider.onValueChanged.AddListener(val => AudioListener.volume = val);
        }
        if (muteToggle != null)
        {
            muteToggle.onValueChanged.AddListener(isMuted => AudioListener.pause = isMuted);
        }
        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
            canvasGroup.alpha = 0;
        }
    }

    public void TogglePopup()
    {
        if (popupPanel != null) popupPanel.SetActive(!popupPanel.activeSelf);

        if (popupPanel.activeSelf) Time.timeScale = 0;
        if (!popupPanel.activeSelf) Time.timeScale = 1;

        if (popupPanel.activeSelf)
        {
            if (canvasGroup != null)
            {
                canvasGroup.blocksRaycasts = true;
                canvasGroup.interactable = true;
                canvasGroup.alpha = 1;
            }
        }
        else
        {
            if (canvasGroup != null)
            {
                canvasGroup.blocksRaycasts = false;
                canvasGroup.interactable = false;
                canvasGroup.alpha = 0;
            }
        }
    }

    public void OnClickMain()
    {
        Time.timeScale = 1;
        SceneManager.LoadScene(SceneNames.MainLobby); // [변경] 씬 이름 → SceneNames
    }
}