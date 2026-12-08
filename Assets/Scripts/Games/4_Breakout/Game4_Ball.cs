using UnityEngine;

// 4번 게임: 공
// - 패들 위에서 대기하다가 launchDelay 초 뒤 자동 발사
// - 항상 같은 속도 유지, 너무 수평으로 튀지 않게 보정
// - 패들의 어디에 맞았는지에 따라 튀는 각도가 바뀜 (가운데 = 위, 끝 = 비스듬히)
// - 아래 트리거(DeadZone)에 닿으면 매니저에 알림 → 목숨 -1, 시작 위치로
[RequireComponent(typeof(Rigidbody2D))]
public class Game4_Ball : MonoBehaviour
{
    public Game4_BreakoutManager manager;
    public Transform paddle;
    public Collider2D deadZone;

    public float speed = 6f;
    public float launchDelay = 0.8f;
    public float offsetAbovePaddle = 0.35f;
    public float maxBounceAngle = 60f;

    private Rigidbody2D rb;
    private bool launched;
    private float waitTimer;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        rb.gravityScale = 0f;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        // 마찰 0, 탄성 1 : 에셋 없이 코드로 생성
        GetComponent<Collider2D>().sharedMaterial = new PhysicsMaterial2D("Bouncy") { friction = 0f, bounciness = 1f };
        ResetBall();
    }

    public void ResetBall()
    {
        launched = false;
        waitTimer = launchDelay;
        rb.linearVelocity = Vector2.zero;
    }

    private void FixedUpdate()
    {
        var gsm = GameStateManager.Instance;
        if (gsm == null || gsm.isGameOver) { rb.linearVelocity = Vector2.zero; return; }

        if (!launched) // 패들 위에 붙어서 대기
        {
            rb.position = new Vector2(paddle.position.x, paddle.position.y + offsetAbovePaddle);
            if (!gsm.isGameStarted) return;
            waitTimer -= Time.fixedDeltaTime;
            if (waitTimer > 0f) return;

            launched = true;
            float angle = Random.Range(-30f, 30f) * Mathf.Deg2Rad;
            rb.linearVelocity = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * speed;
            return;
        }

        // 속도 일정 + 너무 수평이면 위아래 성분 보정
        Vector2 dir = rb.linearVelocity.normalized;
        if (dir == Vector2.zero) dir = Vector2.up;
        if (Mathf.Abs(dir.y) < 0.25f) dir = new Vector2(dir.x, dir.y >= 0f ? 0.25f : -0.25f).normalized;
        rb.linearVelocity = dir * speed;
    }

    private void OnCollisionEnter2D(Collision2D col)
    {
        if (col.transform == paddle)
        {
            // 패들 중심에서 얼마나 떨어져 맞았는지 → 튀는 각도
            float half = col.collider.bounds.extents.x;
            float t = Mathf.Clamp((transform.position.x - paddle.position.x) / half, -1f, 1f);
            float angle = t * maxBounceAngle * Mathf.Deg2Rad;
            rb.linearVelocity = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * speed;
            if (SoundManager.Instance != null) SoundManager.Instance.PlaySFX(SFXType.BallBounce);
            return;
        }

        if (!manager.TryBreakBrick(col.gameObject) && SoundManager.Instance != null)
            SoundManager.Instance.PlaySFX(SFXType.BallBounce);   // 벽
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (other == deadZone && launched) { launched = false; manager.OnBallFell(); }
    }
}
