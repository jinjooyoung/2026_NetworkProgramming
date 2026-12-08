using System.Collections.Generic;
using UnityEngine;

// 3번 게임: 점프 러너 (구글 공룡 게임 방식)
// - 맵(장애물, 바닥 장식)이 왼쪽으로 흐르고 플레이어는 점프로 피함
// - 속도는 timeToMaxSpeed 초 동안 점점 빨라지고, 최대 속도에 도달하면 타이머도 멈춤
// - 점수는 1초에 scorePerSecond(20)씩
// - 장애물은 minSpawnTerm ~ maxSpawnTerm 초 간격으로 랜덤 크기로 등장
public class Game3_RunnerManager : MonoBehaviour
{
    [Header("속도")]
    public float startSpeed = 4f;
    public float maxSpeed = 7f;
    public float timeToMaxSpeed = 45f;     // 이 시간 동안 startSpeed → maxSpeed

    [Header("점수")]
    public int scorePerSecond = 20;

    [Header("장애물 (미리 만들어 둔 풀)")]
    public List<Transform> obstacles;       // 비활성 상태로 두고 재사용
    public float minSpawnTerm = 1.0f;       // 최소 간격 (점프 체공시간보다 길게)
    public float maxSpawnTerm = 2.2f;       // 최대 간격
    public Vector2 widthRange = new Vector2(0.4f, 0.8f);
    public Vector2 heightRange = new Vector2(0.5f, 1.1f);
    public float spawnX = 3.6f;             // 화면 오른쪽 밖 (Start 에서 화면 폭에 맞춰 다시 계산)
    public float despawnX = -3.6f;          // 화면 왼쪽 밖
    public float groundY = -2.5f;           // 바닥 윗면 높이

    [Header("바닥 장식 (선택) : 같이 흘러가며 오른쪽으로 되돌아감")]
    public List<Transform> scrollDecorations;
    public float decoWrapWidth = 7.2f;

    public float CurrentSpeed { get; private set; }

    private float speedTimer = 0f;
    private float spawnTimer = 0f;
    private float scoreTimer = 0f;

    private void Start()
    {
        CurrentSpeed = startSpeed;

        // 폰마다 세로 비율이 달라 화면 폭이 다름 → 화면 밖 위치를 카메라 기준으로
        float halfW = Camera.main.orthographicSize * Camera.main.aspect;
        spawnX = halfW + 0.8f;
        despawnX = -spawnX;

        foreach (var o in obstacles) o.gameObject.SetActive(false);
        spawnTimer = maxSpawnTerm;   // 시작 직후에는 여유 있게
    }

    private void Update()
    {
        var gsm = GameStateManager.Instance;
        if (gsm == null || !gsm.isGameStarted || gsm.isGameOver) return;

        float dt = Time.deltaTime;

        // 1. 속도 : 최대 속도에 도달하면 타이머도 그만 잼
        if (speedTimer < timeToMaxSpeed)
        {
            speedTimer = Mathf.Min(speedTimer + dt, timeToMaxSpeed);
            CurrentSpeed = Mathf.Lerp(startSpeed, maxSpeed, speedTimer / timeToMaxSpeed);
        }

        // 2. 점수 : 1초마다 +20 (매 초 띠링 소리는 내지 않음)
        scoreTimer += dt;
        if (scoreTimer >= 1f)
        {
            scoreTimer -= 1f;
            gsm.AddScore(scorePerSecond, false);
        }

        // 3. 장애물 생성
        spawnTimer -= dt;
        if (spawnTimer <= 0f)
        {
            SpawnObstacle();
            spawnTimer = Random.Range(minSpawnTerm, maxSpawnTerm);
        }

        // 4. 맵 이동
        float dx = CurrentSpeed * dt;
        foreach (var o in obstacles)
        {
            if (!o.gameObject.activeSelf) continue;
            o.position += Vector3.left * dx;
            if (o.position.x < despawnX) o.gameObject.SetActive(false);
        }
        foreach (var d in scrollDecorations)
        {
            d.position += Vector3.left * dx;
            if (d.position.x < despawnX) d.position += Vector3.right * decoWrapWidth;
        }
    }

    private void SpawnObstacle()
    {
        Transform o = obstacles.Find(x => !x.gameObject.activeSelf);
        if (o == null) return;

        float w = Random.Range(widthRange.x, widthRange.y);
        float h = Random.Range(heightRange.x, heightRange.y);
        o.localScale = new Vector3(w, h, 1f);
        o.position = new Vector3(spawnX, groundY + h * 0.5f, 0f);   // 바닥 위에 세움
        o.gameObject.SetActive(true);
    }

    // 플레이어가 부딪힌 것이 장애물인지 (Game3_Player 가 호출)
    public bool IsObstacle(Transform t) => obstacles.Contains(t);
}
