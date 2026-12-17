using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 背景に水面の波紋を重ねる UI 演出。
/// RawImage に付けると、波の「光の反射」と「陰影」だけを半透明で描く（背景は歪まない）。
/// 色・頻度・強さは Inspector（実行中も可）か、下の Set◯◯ 関数から変更できる。
/// </summary>
[RequireComponent(typeof(RawImage))]
public class WaterRipple : MonoBehaviour
{
    [Header("光の色（Aで全体の濃さ）")]
    [SerializeField] private Color rippleColor = new Color(1f, 0.27f, 0.31f);

    [Header("水滴が落ちる頻度（回/秒）")]
    [SerializeField, Range(0f, 5f)] private float frequency = 1f;

    [Header("波の強さ")]
    [SerializeField, Range(0f, 10f)] private float strength = 5f;

    [Header("水滴のON/OFF")]
    [SerializeField] private bool dropEnabled = true;

    [Header("波の解像度（横）。大きいほど細かく重い")]
    [SerializeField, Range(64, 512)] private int gridWidth = 256;

    [Header("波の減衰（1に近いほど長く残る）")]
    [SerializeField, Range(0.95f, 0.999f)] private float damping = 0.988f;

    [Header("波の影の濃さ")]
    [SerializeField, Range(0f, 1f)] private float shadow = 1f;

    [Header("クリックした場所にも水滴を落とす")]
    [SerializeField] private bool clickDrop = true;

    private const float StepTime = 1f / 60f;
    private const float AmpUnit = 55f;   // 強さ1あたりの水滴の大きさ

    private RawImage image;
    private RectTransform rect;
    private Texture2D tex;
    private Color32[] pixels;
    private float[] cur, prev;
    private int w, h;
    private float dropTimer, ambientTimer, stepAcc;

    //==================================================
    // 外部から変更する用（オプション画面のスライダー等から呼ぶ）
    //==================================================

    public void SetColor(Color c) { rippleColor = c; }
    public void SetFrequency(float value) { frequency = Mathf.Max(0f, value); }
    public void SetStrength(float value) { strength = Mathf.Max(0f, value); }
    public void SetDropEnabled(bool value) { dropEnabled = value; }

    //==================================================
    // 初期化
    //==================================================

    private void Start()
    {
        image = GetComponent<RawImage>();
        rect = (RectTransform)transform;
        image.raycastTarget = false;   // ボタン操作の邪魔をしない

        Canvas.ForceUpdateCanvases();
        float aspect = rect.rect.width > 1f ? rect.rect.height / rect.rect.width : 9f / 16f;

        w = gridWidth;
        h = Mathf.Max(8, Mathf.RoundToInt(w * aspect));

        cur = new float[w * h];
        prev = new float[w * h];
        pixels = new Color32[w * h];

        tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        image.texture = tex;
        image.color = Color.white;
    }

    private void OnDestroy()
    {
        if (tex != null) Destroy(tex);
    }

    //==================================================
    // 更新
    //==================================================

    private void Update()
    {
        if (tex == null) return;

        float dt = Time.unscaledDeltaTime;

        // ランダムな位置に水滴
        if (dropEnabled && frequency > 0f)
        {
            dropTimer -= dt;
            if (dropTimer <= 0f)
            {
                Drop(Random.Range(1, w - 1), Random.Range(1, h - 1),
                     strength * AmpUnit * Random.Range(0.6f, 1.3f),
                     Random.Range(2.5f, 4.5f));
                dropTimer = Random.Range(0.5f, 1.5f) / frequency;
            }
        }

        // 水面が止まらないように、小さなゆらぎを常に起こす
        ambientTimer -= dt;
        if (ambientTimer <= 0f)
        {
            Drop(Random.Range(1, w - 1), Random.Range(1, h - 1),
                 strength * AmpUnit * 0.08f, 1.6f);
            ambientTimer = 0.12f;
        }

        if (clickDrop && Input.GetMouseButtonDown(0))
            DropAtMouse();

        // 60Hz固定で波を進める
        stepAcc += Mathf.Min(dt, 0.05f);
        int count = 0;
        while (stepAcc >= StepTime && count < 3)
        {
            Simulate();
            stepAcc -= StepTime;
            count++;
        }

        Render();
    }

    //==================================================
    // 波のシミュレーション
    //==================================================

    private void Simulate()
    {
        for (int y = 1; y < h - 1; y++)
        {
            int i = y * w + 1;
            for (int x = 1; x < w - 1; x++, i++)
            {
                prev[i] = ((cur[i - 1] + cur[i + 1] + cur[i - w] + cur[i + w]) * 0.5f - prev[i]) * damping;
            }
        }

        float[] t = cur;
        cur = prev;
        prev = t;
    }

    private void Drop(int cx, int cy, float amp, float radius)
    {
        int r = Mathf.CeilToInt(radius * 2.5f);
        float r2 = radius * radius;

        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx;
                int y = cy + dy;
                if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1) continue;

                cur[y * w + x] -= amp * Mathf.Exp(-(dx * dx + dy * dy) / r2);
            }
        }
    }

    private void DropAtMouse()
    {
        Canvas canvas = image.canvas;
        Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rect, Input.mousePosition, cam, out Vector2 local))
            return;

        Rect r = rect.rect;
        float u = (local.x - r.x) / r.width;
        float v = (local.y - r.y) / r.height;
        if (u < 0f || u > 1f || v < 0f || v > 1f) return;

        Drop((int)(u * w), (int)(v * h), strength * AmpUnit * 1.4f, 3.2f);
    }

    //==================================================
    // 描画（光の反射と陰影だけを半透明で出す）
    //==================================================

    private void Render()
    {
        // 光の色（白を少し混ぜて自然に）
        byte cr = (byte)((0.25f + 0.75f * rippleColor.r) * 255f);
        byte cg = (byte)((0.25f + 0.75f * rippleColor.g) * 255f);
        byte cb = (byte)((0.25f + 0.75f * rippleColor.b) * 255f);

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;

                if (x == 0 || y == 0 || x == w - 1 || y == h - 1)
                {
                    pixels[i] = default;
                    continue;
                }

                float dx = cur[i + 1] - cur[i - 1];
                float dy = cur[i + w] - cur[i - w];
                float s = -(dx + dy);   // 左上から光が当たる想定

                if (s > 0f)
                {
                    // 光の反射
                    float a = Mathf.Clamp01(s * s * 0.011f / 255f) * rippleColor.a;
                    pixels[i] = new Color32(cr, cg, cb, (byte)(a * 255f));
                }
                else
                {
                    // 陰影（黒を重ねる）
                    float a = Mathf.Min(0.45f, -s * 0.004f) * shadow;
                    pixels[i] = new Color32(0, 0, 0, (byte)(a * 255f));
                }
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false);
    }
}