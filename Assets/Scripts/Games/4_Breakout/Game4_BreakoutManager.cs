using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

// 4번 게임: 벽돌깨기 + 점점 내려오는 벽돌
// - 화면을 좌우로 드래그(스와이프)하면 패들이 손가락이 움직인 만큼 따라 움직임
// - 벽돌 1개 = +50점
// - dropInterval 초마다 모든 벽돌이 한 줄 내려오고 맨 위에 새 줄이 생김
// - 벽돌이 dangerY 아래까지 내려오면 남은 목숨과 상관없이 게임 오버
public class Game4_BreakoutManager : MonoBehaviour
{
    [Header("패들")]
    public Rigidbody2D paddle;           // Kinematic
    public float paddleHalfRange = 2.2f; // 패들 중심이 움직일 수 있는 최대 x

    [Header("벽 (화면 폭에 맞춰 자동 배치)")]
    public Transform leftWall;
    public Transform rightWall;

    [Header("공")]
    public Game4_Ball ball;

    [Header("벽돌")]
    public GameObject brickTemplate;     // 비활성 원본. 복제해서 사용
    public int columns = 7;
    public int startRows = 5;
    public Vector2 brickSize = new Vector2(0.56f, 0.28f);   // 가장 좁은 폰(9:20)에도 7칸이 들어가는 크기
    public float gap = 0.07f;
    public float topY = 3.6f;            // 맨 윗줄 중심 높이 (상단 UI 아래)
    public Color[] rowColors = { new Color(0.96f, 0.36f, 0.36f), new Color(1f, 0.72f, 0.3f), new Color(0.99f, 0.85f, 0.3f), new Color(0.45f, 0.8f, 0.45f), new Color(0.35f, 0.65f, 0.95f) };

    [Header("벽돌 내려오기")]
    public float dropInterval = 6f;
    public float dangerY = -3.5f;        // 벽돌이 이 높이까지 내려오면 게임 오버 (패들 바로 위)

    [Header("점수")]
    public int scorePerBrick = 50;

    private readonly List<GameObject> bricks = new List<GameObject>();
    private float dropTimer;
    private int rowCount;                // 지금까지 만든 줄 수 (색 순환용)
    private float targetX;
    private Vector2 lastPointer;
    private bool isDragging;

    private void Start()
    {
        FitToScreen();
        brickTemplate.SetActive(false);
        for (int r = 0; r < startRows; r++) SpawnRow(topY - r * (brickSize.y + gap));
        targetX = paddle.position.x;
        dropTimer = dropInterval;
    }

    // 폰마다 화면 폭이 다르므로 벽을 화면 가장자리에 붙이고 패들 이동 범위를 맞춤
    private void FitToScreen()
    {
        float halfW = Camera.main.orthographicSize * Camera.main.aspect;
        if (leftWall != null) leftWall.position = new Vector3(-halfW - leftWall.localScale.x * 0.5f, leftWall.position.y, 0f);
        if (rightWall != null) rightWall.position = new Vector3(halfW + rightWall.localScale.x * 0.5f, rightWall.position.y, 0f);
        float paddleHalf = paddle.GetComponent<Collider2D>().bounds.extents.x;
        paddleHalfRange = halfW - paddleHalf;
    }

    private void Update()
    {
        var gsm = GameStateManager.Instance;
        HandleDrag();
        if (gsm == null || !gsm.isGameStarted || gsm.isGameOver) return;

        // 벽돌 내려오기
        dropTimer -= Time.deltaTime;
        if (dropTimer <= 0f)
        {
            dropTimer = dropInterval;
            DropRows();
        }
    }

    private void FixedUpdate()
    {
        paddle.MovePosition(new Vector2(targetX, paddle.position.y));
    }

    // 손가락이 움직인 거리만큼 패들 이동 (손가락이 패들을 가리지 않음)
    private void HandleDrag()
    {
        if (GameStateManager.IsInputBlocked) { isDragging = false; return; }

        if (Input.GetMouseButtonDown(0))
        {
            isDragging = EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject();
            lastPointer = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        }
        if (Input.GetMouseButtonUp(0)) isDragging = false;

        if (isDragging && Input.GetMouseButton(0))
        {
            Vector2 now = Camera.main.ScreenToWorldPoint(Input.mousePosition);
            targetX = Mathf.Clamp(targetX + (now.x - lastPointer.x), -paddleHalfRange, paddleHalfRange);
            lastPointer = now;
        }
    }

    private void SpawnRow(float y)
    {
        Color color = rowColors.Length > 0 ? rowColors[rowCount % rowColors.Length] : Color.white;
        rowCount++;
        float startX = -(columns - 1) * (brickSize.x + gap) * 0.5f;

        for (int c = 0; c < columns; c++)
        {
            GameObject b = bricks.Find(x => !x.activeSelf);           // 깨진 벽돌 재사용
            if (b == null)
            {
                b = Instantiate(brickTemplate, brickTemplate.transform.parent);
                bricks.Add(b);
            }
            b.transform.position = new Vector3(startX + c * (brickSize.x + gap), y, 0f);
            b.transform.localScale = new Vector3(brickSize.x, brickSize.y, 1f);
            b.GetComponent<SpriteRenderer>().color = color;
            b.SetActive(true);
        }
    }

    private void DropRows()
    {
        float step = brickSize.y + gap;
        bool danger = false;
        foreach (var b in bricks)
        {
            if (!b.activeSelf) continue;
            b.transform.position += Vector3.down * step;
            if (b.transform.position.y - brickSize.y * 0.5f <= dangerY) danger = true;
        }
        SpawnRow(topY);
        DOTweenManager.ShakeCamera(null, 0.15f, 0.05f);

        if (danger) // 벽돌이 패들까지 내려옴 → 남은 목숨 모두 잃음
            GameStateManager.Instance.ReduceLife(GameStateManager.Instance.currentLife);
    }

    // Game4_Ball 이 부딪힌 대상을 알려 줌
    public bool TryBreakBrick(GameObject hit)
    {
        if (!bricks.Contains(hit) || !hit.activeSelf) return false;
        hit.SetActive(false);
        GameStateManager.Instance.AddScore(scorePerBrick);
        if (SoundManager.Instance != null) SoundManager.Instance.PlaySFX(SFXType.BrickBreak);
        return true;
    }

    public void OnBallFell()
    {
        GameStateManager.Instance.ReduceLife(1);
        ball.ResetBall();   // 시작 위치(패들 위)로. 목숨이 0이면 GameStateManager 가 게임 오버 처리
    }
}
