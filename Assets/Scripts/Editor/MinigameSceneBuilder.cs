using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 메뉴 [Tools > RE CORD > 미니게임 3·4 씬 만들기] 한 번으로
///  1. GameBase_New 를 복사해 Games/3_New, Games/4_New 씬 생성 (UI·튜토리얼·사운드·BGM 그대로)
///  2. GameStateManager(목숨 3), 튜토리얼 번호·설명 설정
///  3. 게임 오브젝트 배치 + 인스펙터 연결
///  4. Build Settings 에 씬 추가
///  5. GameSelectScene_New 에 버튼 2개 추가 (OnClick 번호, 제목, GameSelectManager 목록)
///  6. MainLobbyScene_New 의 ScoreSaver.gameCount = 5
/// Editor 폴더 안에 있으므로 빌드에는 포함되지 않음
/// </summary>
public static class MinigameSceneBuilder
{
    private const string BASE_SCENE = "Assets/Scenes/Games/GameBase_New.unity";
    private const string SCENE_DIR = "Assets/Scenes/Games/";
    private const string SELECT_SCENE = "Assets/Scenes/GameSelectScene_New.unity";
    private const string LOBBY_SCENE = "Assets/Scenes/MainLobbyScene_New.unity";
    private const string ART_DIR = "Assets/Arts/Games/Common";
    private const int GAME_COUNT = 5;

    private static readonly Dictionary<int, string> TITLES = new Dictionary<int, string>
    {
        { 3, "점프 러너" }, { 4, "벽돌 깨기" },
    };
    private static readonly Dictionary<int, string> DESCS = new Dictionary<int, string>
    {
        { 3, "화면을 탭해서 점프하세요!\n장애물에 부딪히면 목숨이 줄어들어요." },
        { 4, "화면을 좌우로 밀어서 패들을 움직이세요!\n벽돌이 바닥까지 내려오면 게임 오버!" },
    };

    // 게임 색 (UI 와 같은 계열)
    private static readonly Color NAVY = new Color32(0x2D, 0x32, 0x4D, 0xFF);
    private static readonly Color BLUE = new Color32(0x41, 0xA4, 0xF0, 0xFF);
    private static readonly Color YELLOW = new Color32(0xFE, 0xC9, 0x0D, 0xFF);
    private static readonly Color ORANGE = new Color32(0xFF, 0x8A, 0x4C, 0xFF);
    private static readonly Color GROUND = new Color32(0x5B, 0x62, 0x7E, 0xFF);

    [MenuItem("Tools/RE CORD/미니게임 3·4 씬 만들기")]
    public static void BuildAll()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!File.Exists(BASE_SCENE))
        {
            EditorUtility.DisplayDialog("씬 만들기", BASE_SCENE + " 를 찾을 수 없어요.", "확인");
            return;
        }

        Sprite square = GetOrCreateSprite("Square", false);
        Sprite circle = GetOrCreateSprite("Circle", true);
        List<string> log = new List<string>();

        if (PrepareGameScene(3)) { BuildRunner(square); SaveOpenScene(); log.Add("3_New 생성"); }
        if (PrepareGameScene(4)) { BuildBreakout(square, circle); SaveOpenScene(); log.Add("4_New 생성"); }

        log.Add(AddGameSelectButtons());
        log.Add(SetLobbyGameCount());

        EditorSceneManager.OpenScene(SELECT_SCENE);
        EditorUtility.DisplayDialog("씬 만들기 완료", string.Join("\n", log), "확인");
    }

    // ===================== 공통 =====================

    private static bool PrepareGameScene(int idx)
    {
        string path = SCENE_DIR + idx + "_New.unity";
        if (File.Exists(path))
        {
            if (!EditorUtility.DisplayDialog("씬 만들기", path + " 가 이미 있어요.\n지우고 새로 만들까요?", "새로 만들기", "건너뛰기"))
                return false;
            AssetDatabase.DeleteAsset(path);
        }

        AssetDatabase.CopyAsset(BASE_SCENE, path);
        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);

        GameStateManager gsm = Object.FindFirstObjectByType<GameStateManager>();
        gsm.gameIndex = idx;
        gsm.gameType = GameType.LifeLimit;
        gsm.maxLife = 3;
        EditorUtility.SetDirty(gsm);

        TutorialPanel tutorial = Object.FindFirstObjectByType<TutorialPanel>(FindObjectsInactive.Include);
        if (tutorial != null)
        {
            SerializedObject so = new SerializedObject(tutorial);
            so.FindProperty("gameIndex").intValue = idx;
            so.FindProperty("description").stringValue = DESCS[idx];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        AddToBuildSettings(path);
        return true;
    }

    private static void SaveOpenScene()
    {
        var scene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static void AddToBuildSettings(string path)
    {
        var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (list.Exists(s => s.path == path)) return;
        list.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = list.ToArray();
    }

    private static GameObject NewObject(string name, Transform parent, Vector3 pos, Vector3 scale)
    {
        GameObject go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.position = pos;
        go.transform.localScale = scale;
        return go;
    }

    private static GameObject NewSprite(string name, Transform parent, Sprite sprite, Color color, Vector3 pos, Vector3 scale, int order = 0)
    {
        GameObject go = NewObject(name, parent, pos, scale);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = color;
        sr.sortingOrder = order;
        return go;
    }

    // 흰색 네모 / 원 스프라이트를 코드로 만들어 둠 (1칸 = 1 유닛). 나중에 원하는 그림으로 바꾸면 됨
    private static Sprite GetOrCreateSprite(string name, bool circle)
    {
        string path = ART_DIR + "/" + name + ".png";
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(ART_DIR);
            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float a = 1f;
                    if (circle)
                    {
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                        a = Mathf.Clamp01(r - d);   // 가장자리 1픽셀 부드럽게
                    }
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.Refresh();

            TextureImporter ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = size;
            ti.mipmapEnabled = false;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    // ===================== 3번 : 점프 러너 =====================

    private static void BuildRunner(Sprite square)
    {
        const float groundY = -2.5f;
        Transform root = new GameObject("RunnerGame").transform;

        // 바닥 (윗면 = groundY)
        GameObject ground = NewSprite("Ground", root, square, GROUND, new Vector3(0f, groundY - 1.25f, 0f), new Vector3(10f, 2.5f, 1f));
        ground.AddComponent<BoxCollider2D>();

        // 바닥 무늬 (같이 흘러가서 움직이는 느낌)
        Transform decoRoot = NewObject("GroundDecos", root, Vector3.zero, Vector3.one).transform;
        List<Transform> decos = new List<Transform>();
        for (int i = 0; i < 6; i++)
        {
            GameObject d = NewSprite("Deco_" + i, decoRoot, square, NAVY, new Vector3(-3.6f + i * 1.2f, groundY - 0.35f, 0f), new Vector3(0.35f, 0.08f, 1f), 1);
            decos.Add(d.transform);
        }

        // 장애물 풀 (트리거)
        Transform obsRoot = NewObject("Obstacles", root, Vector3.zero, Vector3.one).transform;
        List<Transform> obstacles = new List<Transform>();
        for (int i = 0; i < 5; i++)
        {
            GameObject o = NewSprite("Obstacle_" + i, obsRoot, square, ORANGE, new Vector3(4f, groundY + 0.5f, 0f), Vector3.one, 2);
            o.AddComponent<BoxCollider2D>().isTrigger = true;
            o.SetActive(false);
            obstacles.Add(o.transform);
        }

        // 플레이어 : 충돌 판정은 부모, 그림은 자식 Visual (그림을 바꿔도 판정 크기 유지)
        GameObject player = NewObject("Player", root, new Vector3(-1.6f, groundY + 0.45f, 0f), Vector3.one);
        Rigidbody2D rb = player.AddComponent<Rigidbody2D>();
        rb.gravityScale = 3f;
        rb.constraints = RigidbodyConstraints2D.FreezePositionX | RigidbodyConstraints2D.FreezeRotation;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        player.AddComponent<BoxCollider2D>().size = new Vector2(0.5f, 0.8f);
        GameObject visual = NewSprite("Visual", player.transform, square, BLUE, player.transform.position, new Vector3(0.6f, 0.8f, 1f), 3);

        // 매니저
        Game3_RunnerManager mgr = new GameObject("RunnerManager").AddComponent<Game3_RunnerManager>();
        mgr.transform.SetParent(root);
        mgr.obstacles = obstacles;
        mgr.scrollDecorations = decos;
        mgr.groundY = groundY;

        Game3_Player p = player.AddComponent<Game3_Player>();
        p.manager = mgr;
        p.spriteRenderer = visual.GetComponent<SpriteRenderer>();
        p.runSprites = new[] { square, square };   // 달리기 그림 2장을 여기에 넣으세요
    }

    // ===================== 4번 : 벽돌 깨기 =====================

    private static void BuildBreakout(Sprite square, Sprite circle)
    {
        Transform root = new GameObject("BreakoutGame").transform;

        // 벽 (좌우는 실행 시 화면 폭에 맞춰 자동 이동)
        GameObject left = NewSprite("Wall_Left", root, square, NAVY, new Vector3(-2.5f, 0f, 0f), new Vector3(0.5f, 12f, 1f));
        GameObject right = NewSprite("Wall_Right", root, square, NAVY, new Vector3(2.5f, 0f, 0f), new Vector3(0.5f, 12f, 1f));
        GameObject top = NewSprite("Wall_Top", root, square, NAVY, new Vector3(0f, 4.2f, 0f), new Vector3(8f, 0.5f, 1f));
        left.AddComponent<BoxCollider2D>();
        right.AddComponent<BoxCollider2D>();
        top.AddComponent<BoxCollider2D>();

        // 패들 아래 투명 감지 영역
        GameObject dead = NewObject("DeadZone", root, new Vector3(0f, -5.3f, 0f), new Vector3(8f, 0.5f, 1f));
        BoxCollider2D deadCol = dead.AddComponent<BoxCollider2D>();
        deadCol.isTrigger = true;

        // 패들 (Kinematic : 코드로만 움직임)
        GameObject paddle = NewSprite("Paddle", root, square, BLUE, new Vector3(0f, -3.9f, 0f), new Vector3(1.2f, 0.2f, 1f), 2);
        paddle.AddComponent<BoxCollider2D>();
        Rigidbody2D prb = paddle.AddComponent<Rigidbody2D>();
        prb.bodyType = RigidbodyType2D.Kinematic;
        prb.interpolation = RigidbodyInterpolation2D.Interpolate;

        // 공
        GameObject ball = NewSprite("Ball", root, circle, YELLOW, new Vector3(0f, -3.55f, 0f), new Vector3(0.25f, 0.25f, 1f), 3);
        ball.AddComponent<CircleCollider2D>();
        Rigidbody2D brb = ball.AddComponent<Rigidbody2D>();
        brb.gravityScale = 0f;
        brb.constraints = RigidbodyConstraints2D.FreezeRotation;
        brb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        brb.interpolation = RigidbodyInterpolation2D.Interpolate;

        // 벽돌 원본 (비활성, 매니저가 복제)
        Transform brickRoot = NewObject("Bricks", root, Vector3.zero, Vector3.one).transform;
        GameObject brick = NewSprite("BrickTemplate", brickRoot, square, Color.white, new Vector3(0f, 6f, 0f), Vector3.one, 1);
        brick.AddComponent<BoxCollider2D>();
        brick.SetActive(false);

        // 매니저 + 공 연결
        Game4_BreakoutManager mgr = new GameObject("BreakoutManager").AddComponent<Game4_BreakoutManager>();
        mgr.transform.SetParent(root);
        mgr.paddle = prb;
        mgr.leftWall = left.transform;
        mgr.rightWall = right.transform;
        mgr.brickTemplate = brick;

        Game4_Ball b = ball.AddComponent<Game4_Ball>();
        b.manager = mgr;
        b.paddle = paddle.transform;
        b.deadZone = deadCol;
        mgr.ball = b;
    }

    // ===================== 게임 선택 버튼 / 로비 =====================

    private static string AddGameSelectButtons()
    {
        EditorSceneManager.OpenScene(SELECT_SCENE, OpenSceneMode.Single);
        GameSelectManager mgr = Object.FindFirstObjectByType<GameSelectManager>();
        var buttons = new List<GameSelectButton>(Object.FindObjectsByType<GameSelectButton>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        if (mgr == null || buttons.Count == 0) return "게임 선택 버튼을 찾지 못해 건너뜀";

        GameSelectButton template = buttons.Find(x => x.gameIndex == 2) ?? buttons[0];
        GameObject prefab = PrefabUtility.GetCorrespondingObjectFromSource(template.gameObject);
        int added = 0;

        foreach (int idx in new[] { 3, 4 })
        {
            if (buttons.Exists(x => x.gameIndex == idx)) continue;

            Transform parent = template.transform.parent;
            GameObject go = prefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent)
                : Object.Instantiate(template.gameObject, parent);
            go.name = "GameSelectButton (" + idx + ")";
            go.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + (idx - template.gameIndex));
            go.transform.localScale = template.transform.localScale;

            GameSelectButton gsb = go.GetComponent<GameSelectButton>();
            gsb.gameIndex = idx;
            PrefabUtility.RecordPrefabInstancePropertyModifications(gsb);

            // OnClick → GameSelectManager.OnClickGameButton(idx)
            Button btn = go.GetComponent<Button>();
            while (btn.onClick.GetPersistentEventCount() > 0) UnityEventTools.RemovePersistentListener(btn.onClick, 0);
            UnityEventTools.AddIntPersistentListener(btn.onClick, mgr.OnClickGameButton, idx);
            PrefabUtility.RecordPrefabInstancePropertyModifications(btn);

            // 제목 / 아이콘 (아이콘은 템플릿 그림을 임시로 사용)
            foreach (TMP_Text t in go.GetComponentsInChildren<TMP_Text>(true))
                if (t.name == "Text_Title") { t.text = TITLES[idx]; PrefabUtility.RecordPrefabInstancePropertyModifications(t); }
            Image srcIcon = FindChildImage(template.transform, "Icon");
            Image dstIcon = FindChildImage(go.transform, "Icon");
            if (srcIcon != null && dstIcon != null) { dstIcon.sprite = srcIcon.sprite; PrefabUtility.RecordPrefabInstancePropertyModifications(dstIcon); }

            mgr.gameButtons.Add(gsb);
            added++;
        }

        EditorUtility.SetDirty(mgr);
        SaveOpenScene();
        return added > 0 ? $"게임 선택 버튼 {added}개 추가" : "게임 선택 버튼은 이미 있음";
    }

    private static Image FindChildImage(Transform root, string name)
    {
        foreach (Image img in root.GetComponentsInChildren<Image>(true))
            if (img.name == name) return img;
        return null;
    }

    private static string SetLobbyGameCount()
    {
        EditorSceneManager.OpenScene(LOBBY_SCENE, OpenSceneMode.Single);
        ScoreSaver saver = Object.FindFirstObjectByType<ScoreSaver>();
        if (saver == null) return "로비에서 ScoreSaver 를 찾지 못함";
        saver.gameCount = GAME_COUNT;
        EditorUtility.SetDirty(saver);
        SaveOpenScene();
        return "ScoreSaver.gameCount = " + GAME_COUNT;
    }

    // ===================== [신규] 게임 잠금 UI =====================
    private const string BUTTON_PREFAB = "Assets/Prefabs/GameSelectButton.prefab";

    /// <summary>
    /// 1. GameSelectButton 프리팹에 LockOverlay(회색 덮개) + Text_Lock("300골드로 해금") 추가 (기본 꺼짐)
    /// 2. GameSelectScene_New 에 안내 문구 Text_Notice 추가 후 GameSelectManager 에 연결
    /// 잠금 여부는 실행 중에 서버 기록을 보고 켜고 끔 (게임 3, 4 만 잠김)
    /// </summary>
    [MenuItem("Tools/RE CORD/게임 잠금 UI 만들기")]
    public static void BuildLockUI()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        List<string> log = new List<string>();

        // ---------- 1. 버튼 프리팹 ----------
        GameObject root = PrefabUtility.LoadPrefabContents(BUTTON_PREFAB);
        GameSelectButton gsb = root.GetComponent<GameSelectButton>();
        if (root.transform.Find("LockOverlay") != null)
        {
            log.Add("버튼 프리팹 : 이미 LockOverlay 가 있어 건너뜀");
        }
        else
        {
            Image buttonImage = root.GetComponent<Image>();
            TMP_Text title = null;
            foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(true)) if (t.name == "Text_Title") title = t;

            // 회색 덮개 : 버튼과 같은 모양(스프라이트)으로 버튼 전체를 덮음. 클릭은 막지 않음
            GameObject overlay = new GameObject("LockOverlay", typeof(RectTransform), typeof(Image));
            overlay.transform.SetParent(root.transform, false);
            Stretch((RectTransform)overlay.transform);
            Image img = overlay.GetComponent<Image>();
            if (buttonImage != null)
            {
                img.sprite = buttonImage.sprite;
                img.type = buttonImage.type;
                img.pixelsPerUnitMultiplier = buttonImage.pixelsPerUnitMultiplier;
            }
            img.color = new Color(0.32f, 0.33f, 0.38f, 0.88f);
            img.raycastTarget = false;

            GameObject textGo = new GameObject("Text_Lock", typeof(RectTransform));
            textGo.transform.SetParent(overlay.transform, false);
            Stretch((RectTransform)textGo.transform);
            TextMeshProUGUI lockText = textGo.AddComponent<TextMeshProUGUI>();
            if (title != null) { lockText.font = title.font; lockText.fontSharedMaterial = title.fontSharedMaterial; }
            lockText.text = CurrencyManager.UNLOCK_PRICE + "골드로\n해금";
            lockText.fontSize = 26;
            lockText.color = Color.white;
            lockText.alignment = TextAlignmentOptions.Center;
            lockText.raycastTarget = false;

            overlay.SetActive(false);
            gsb.lockOverlay = overlay;
            gsb.lockText = lockText;
            PrefabUtility.SaveAsPrefabAsset(root, BUTTON_PREFAB);
            log.Add("버튼 프리팹 : LockOverlay 추가");
        }
        PrefabUtility.UnloadPrefabContents(root);

        // ---------- 2. 게임 선택 씬의 안내 문구 ----------
        EditorSceneManager.OpenScene(SELECT_SCENE, OpenSceneMode.Single);
        GameSelectManager mgr = Object.FindFirstObjectByType<GameSelectManager>();
        if (mgr != null && mgr.noticeText == null)
        {
            Canvas canvas = null;
            foreach (Canvas c in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)) if (c.isRootCanvas && c.name == "Canvas") canvas = c;
            TMP_Text sceneTitle = null;
            foreach (TMP_Text t in Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None)) if (t.name == "Text_Title" && t.transform.parent == canvas?.transform) sceneTitle = t;

            GameObject go = new GameObject("Text_Notice", typeof(RectTransform));
            go.transform.SetParent(canvas != null ? canvas.transform : null, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 90f);
            rt.sizeDelta = new Vector2(440f, 70f);
            TextMeshProUGUI notice = go.AddComponent<TextMeshProUGUI>();
            if (sceneTitle != null) { notice.font = sceneTitle.font; notice.fontSharedMaterial = sceneTitle.fontSharedMaterial; }
            notice.fontSize = 24;
            notice.color = new Color(0.1764706f, 0.19607845f, 0.3019608f, 0f);   // 남색, 처음엔 투명
            notice.alignment = TextAlignmentOptions.Center;
            notice.raycastTarget = false;
            notice.text = "";

            mgr.noticeText = notice;
            EditorUtility.SetDirty(mgr);
            SaveOpenScene();
            log.Add("게임 선택 씬 : Text_Notice 추가 + 연결");
        }
        else log.Add("게임 선택 씬 : 안내 문구가 이미 연결돼 있어 건너뜀");

        EditorUtility.DisplayDialog("게임 잠금 UI", string.Join("\n", log), "확인");
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
