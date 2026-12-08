using UnityEngine;
using UnityEngine.EventSystems;

// 3번 게임: 플레이어 (점프 / 달리기 애니메이션 / 피격)
// - 화면을 탭하면 땅에 있을 때만 jumpHeight 만큼 점프 (항상 같은 높이)
// - 달리는 동안 runSprites 2장을 번갈아 보여 주고, 공중에서는 runSprites[0] 고정
// - 장애물에 닿으면 목숨 -1, 잠깐 무적 (깜빡임)
[RequireComponent(typeof(Rigidbody2D))]
public class Game3_Player : MonoBehaviour
{
    public Game3_RunnerManager manager;
    public SpriteRenderer spriteRenderer;

    [Header("점프")]
    public float jumpHeight = 2.2f;

    [Header("달리기 모션 (스프라이트 2장)")]
    public Sprite[] runSprites = new Sprite[2];
    public float frameInterval = 0.12f;      // 시작 속도에서의 프레임 간격. 빨라질수록 짧아짐

    [Header("피격")]
    public float invincibleTime = 1f;

    private Rigidbody2D rb;
    private bool isGrounded;
    private float animTimer;
    private int animFrame;
    private float invincibleTimer;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
    }

    private void Update()
    {
        // 1. 점프 입력 (UI 버튼 위를 누른 것은 무시)
        if (!GameStateManager.IsInputBlocked && Input.GetMouseButtonDown(0) && isGrounded
            && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
        {
            float g = -Physics2D.gravity.y * rb.gravityScale;
            rb.linearVelocity = new Vector2(0f, Mathf.Sqrt(2f * g * jumpHeight)); // 고정 높이 점프
            isGrounded = false;
            if (SoundManager.Instance != null) SoundManager.Instance.PlaySFX(SFXType.Jump);
        }

        UpdateAnimation();

        // 2. 무적 깜빡임
        if (invincibleTimer > 0f)
        {
            invincibleTimer -= Time.deltaTime;
            Color c = spriteRenderer.color;
            c.a = (invincibleTimer > 0f && Mathf.Repeat(invincibleTimer, 0.2f) < 0.1f) ? 0.3f : 1f;
            spriteRenderer.color = c;
        }
    }

    private void UpdateAnimation()
    {
        if (spriteRenderer == null || runSprites == null || runSprites.Length < 2) return;

        var gsm = GameStateManager.Instance;
        bool running = gsm != null && gsm.isGameStarted && !gsm.isGameOver;

        if (!isGrounded || !running)   // 공중 / 시작 전 / 게임오버 : 1번 스프라이트 고정
        {
            spriteRenderer.sprite = runSprites[0];
            return;
        }

        float speedRatio = manager != null ? manager.CurrentSpeed / manager.startSpeed : 1f;
        animTimer += Time.deltaTime;
        if (animTimer >= frameInterval / speedRatio)
        {
            animTimer = 0f;
            animFrame = 1 - animFrame;
            spriteRenderer.sprite = runSprites[animFrame];
        }
    }

    // 바닥 위에 서 있는지 (닿은 면이 위를 향할 때만)
    private void OnCollisionStay2D(Collision2D col)
    {
        if (rb.linearVelocity.y > 0.1f) return;   // 막 점프한 순간에는 아직 바닥에 닿아 있어도 무시
        foreach (var c in col.contacts)
            if (c.normal.y > 0.5f) { isGrounded = true; return; }
    }

    private void OnCollisionExit2D(Collision2D col) { isGrounded = false; }

    // 장애물(트리거)에 닿음
    private void OnTriggerEnter2D(Collider2D other)
    {
        if (manager == null || !manager.IsObstacle(other.transform)) return;
        if (invincibleTimer > 0f || GameStateManager.Instance.isGameOver) return;

        other.gameObject.SetActive(false);              // 같은 장애물에 두 번 맞지 않게
        invincibleTimer = invincibleTime;
        GameStateManager.Instance.ReduceLife(1);        // 흔들림 + 빨간 화면 + 삐- 는 GameStateManager 가 처리
    }
}
