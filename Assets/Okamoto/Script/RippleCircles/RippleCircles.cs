using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Circle の上に、水の波紋が一定の間隔で広がる演出（別スクリプト）。
///
/// 使い方
///   1. 空の GameObject に、このスクリプトをアタッチする
///   2. その子に、波紋を出したい場所に 2D の Circle（SpriteRenderer）を置く（位置・大きさ・向きがそのまま波紋の範囲になる）
///   3. 再生すると、RushModeScreen の画面（Canvas）の「背景のすぐ上・人体図（Player）のすぐ下」に、波紋が出る
///      （RushModeScreen はシーンから自動で探す。見つからなければ Inspector の Screen に入れる）
///
/// 波紋は Circle の中心から外へ、Circle の縁まで広がりながら薄くなって消える。
/// Circle ごとに出るタイミングをずらすこともできる（Sync Circles）。
/// </summary>
[DisallowMultipleComponent]
public class RippleCircles : MonoBehaviour
{
    [Header("つなぐ先")]
    public RushModeScreen screen;                        // 空欄ならシーンから自動で探す
    public bool hideOriginals = true;                    // true = 再生中は元の Circle を隠す（Canvas の裏に出て邪魔になるため）

    [Header("波紋の出方")]
    [Min(0.1f)] public float intervalMin = 2.0f;         // 波紋が出る間隔の下限（秒）。次の波紋までの間隔は、毎回この下限?上限の間で決まる
    [Min(0.1f)] public float intervalMax = 3.0f;         // 波紋が出る間隔の上限（秒）。下限と同じ値にすると、ぴったり一定の間隔になる
    public bool syncCircles = false;                     // true = すべての Circle が同時に波紋を出す / false = Circle ごとに出るタイミングをずらす
    public int ringsPerPulse = 3;                        // 1 回の波紋で、輪が何重に広がるか
    public float ringDelay = 0.25f;                      // 輪と輪の出る時間差（秒）
    public float rippleSeconds = 2.2f;                   // 1 本の輪が広がって消えるまでの秒数

    [Header("波の強さ（1 回の波紋ごとに、下限?上限の間でランダムに決まる）")]
    [Range(0f, 2f)] public float strengthMin = 0.6f;     // 波の強さの下限（1 = 設定どおり。小さいほど弱く、薄い波紋）
    [Range(0f, 2f)] public float strengthMax = 1.0f;     // 波の強さの上限（1 を超えると、設定より濃く出る。濃さは最大でも不透明まで）
    [Range(0f, 1f)] public float strengthSizeEffect = 0.3f;   // 強さが、輪の広がる大きさにも影響する割合（0 = 濃さだけ変わる / 1 = 強いほど大きく広がる）

    [Header("波紋の見た目")]
    public Color color = new Color(0.75f, 0.9f, 1f, 0.5f);   // 波紋の色。α が一番濃いときの濃さ
    [Range(0f, 1f)] public float startScale = 0.05f;     // 輪が出始めの大きさ（Circle の大きさに対する割合）
    [Range(0.1f, 1.5f)] public float endScale = 1f;      // 輪が広がりきる大きさ（1 = Circle の縁）
    [Range(0.5f, 12f)] public float lineWidth = 2.5f;    // 輪の線の太さ（大きいほど太い。輪の画像 256px 基準）
    [Range(0f, 1f)] public float trail = 0.25f;          // 輪の内側に残る、淡い広がりの強さ（0 = 細い線だけ）
    [Range(0.5f, 4f)] public float fadePower = 1.6f;     // 外へいくほど薄くなる強さ（大きいほど早く薄くなる）
    [Range(0f, 0.95f)] public float fadeOutStart = 0.45f;    // 輪の寿命のうち、この割合を過ぎたら、最後に向けてなめらかにα（濃さ）を 0 まで下げて消す
    [Range(0.01f, 0.5f)] public float fadeInTime = 0.12f;    // 出た瞬間にふわっと濃くなる長さ（輪の寿命に対する割合）

    [System.Serializable]
    public class CircleStatus
    {
        public string circle;            // Circle の名前
        public float nextRippleIn;       // 次の波紋が出るまでの秒数（カウントダウン）
        public float lastInterval;       // 直前に決まった、次までの間隔（秒）
        public int pulseCount;           // これまでに出した波紋の回数
        public float lastStrength;       // 直前の波の強さ
    }

    [Header("確認用（再生中に自動で表示。変更しても反映されません）")]
    public float elapsedSeconds;                         // 再生してからの秒数
    public float lastPulseInterval;                      // どれかの Circle で直前に起きた波紋の間隔（秒）
    public float lastPulseStrength;                      // 直前に出た波の強さ
    public List<CircleStatus> circleStatus = new List<CircleStatus>();   // Circle ごとの、次の波紋までの秒数・周期・回数

    class Ripple { public Image img; public float age, life, strength = 1f; public bool active; public Source src; }
    class Source { public Transform t; public Vector2 pos, size; public float rot, timer; public CircleStatus status; }

    RectTransform root, holder;
    readonly List<Source> sources = new List<Source>();
    readonly List<Ripple> ripples = new List<Ripple>();
    readonly List<Ripple> pending = new List<Ripple>();   // 出番待ちの輪（遅れて出す）
    readonly List<float> pendingDelay = new List<float>();
    readonly List<int> pendingSrc = new List<int>();
    readonly List<float> pendingStrength = new List<float>();
    static Sprite ringSprite; static float ringWidthKey = -1f, ringTrailKey = -1f;

    void Start()
    {
        if (!Application.isPlaying) return;
        if (screen == null) screen = FindObjectOfType<RushModeScreen>();
    }

    void Update()
    {
        if (!Application.isPlaying) return;
        if (screen == null) { screen = FindObjectOfType<RushModeScreen>(); if (screen == null) return; }
        var r = screen.CanvasRoot;
        if (r == null) { holder = null; return; }
        // 画面が作られた（作り直された）ら、波紋の置き場所を作り直す
        if (r != root || holder == null) { root = r; Rebuild(); }
        if (holder == null) return;

        float dt = Time.unscaledDeltaTime;
        elapsedSeconds += dt;
        TickSources(dt);
        TickPending(dt);
        TickRipples(dt);
    }

    void OnDisable()
    {
        if (holder != null) { if (Application.isPlaying) Destroy(holder.gameObject); else DestroyImmediate(holder.gameObject); }
        holder = null; root = null; ripples.Clear(); pending.Clear(); pendingDelay.Clear(); pendingSrc.Clear(); pendingStrength.Clear(); sources.Clear();
    }

    /// <summary>Circle の位置・大きさ・向きを Canvas の座標で読み、波紋の置き場所を作る（背景のすぐ上 = 人体図の下）</summary>
    void Rebuild()
    {
        if (holder != null) Destroy(holder.gameObject);
        ripples.Clear(); pending.Clear(); pendingDelay.Clear(); pendingSrc.Clear(); pendingStrength.Clear(); sources.Clear();
        circleStatus.Clear(); elapsedSeconds = 0f;

        var go = new GameObject("RippleCircles", typeof(RectTransform));
        holder = (RectTransform)go.transform;
        holder.SetParent(root, false);
        holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.5f);
        holder.pivot = new Vector2(0.5f, 0.5f);
        holder.sizeDelta = new Vector2(1920, 1080);
        holder.anchoredPosition = Vector2.zero;
        holder.SetSiblingIndex(1);   // 0 = 背景 / 1 = ここ（人体図・線・ノードより下）

        float rootScale = Mathf.Max(0.0001f, root.lossyScale.x);
        foreach (var sr in GetComponentsInChildren<SpriteRenderer>(false))
        {
            if (sr.sprite == null) continue;
            var t = sr.transform;
            Vector3 ls = t.lossyScale;
            var src = new Source
            {
                t = t,
                pos = root.InverseTransformPoint(t.position),
                size = new Vector2(sr.sprite.bounds.size.x * Mathf.Abs(ls.x), sr.sprite.bounds.size.y * Mathf.Abs(ls.y)) / rootScale,
                rot = t.eulerAngles.z - root.eulerAngles.z,
            };
            float iv = Mathf.Max(0.1f, Mathf.Max(intervalMin, intervalMax));
            src.timer = syncCircles ? 0f : Random.Range(0f, iv);   // 同時に出すか、ずらすか
            src.status = new CircleStatus { circle = t.name, nextRippleIn = src.timer, lastInterval = 0f, pulseCount = 0, lastStrength = 0f };
            circleStatus.Add(src.status);
            sources.Add(src);
            if (hideOriginals) sr.enabled = false;
        }
        if (sources.Count == 0) Debug.LogWarning("[波紋] RippleCircles の子に SpriteRenderer（2D の Circle）がありません");
        else Debug.Log($"[波紋] Circle {sources.Count} 個に、{Mathf.Min(intervalMin, intervalMax):0.#}?{Mathf.Max(intervalMin, intervalMax):0.#} 秒ごとの波紋を出します");
    }

    void TickSources(float dt)
    {
        for (int i = 0; i < sources.Count; i++)
        {
            var s = sources[i];
            s.timer -= dt;
            s.status.nextRippleIn = Mathf.Max(0f, s.timer);
            if (s.timer > 0f) continue;
            float ivLo = Mathf.Max(0.1f, Mathf.Min(intervalMin, intervalMax)), ivHi = Mathf.Max(ivLo, Mathf.Max(intervalMin, intervalMax));
            float next = Random.Range(ivLo, ivHi);                 // 次の波紋までの間隔（下限?上限）
            s.timer += next;
            if (s.timer <= 0f) s.timer = next;
            float lo = Mathf.Min(strengthMin, strengthMax), hi = Mathf.Max(strengthMin, strengthMax);
            float st = Random.Range(lo, hi);                       // 今回の波の強さ
            s.status.lastInterval = s.timer; s.status.pulseCount++; s.status.lastStrength = st; s.status.nextRippleIn = s.timer;
            lastPulseInterval = s.timer; lastPulseStrength = st;
            Emit(i, st);
        }
    }

    /// <summary>1 回の波紋：輪を ringsPerPulse 本、ringDelay ずつ遅らせて出す</summary>
    void Emit(int srcIndex, float strength)
    {
        int n = Mathf.Clamp(ringsPerPulse, 1, 8);
        for (int k = 0; k < n; k++)
        {
            var rp = NewRipple();
            rp.active = false; rp.img.enabled = false;
            pending.Add(rp); pendingDelay.Add(k * Mathf.Max(0f, ringDelay)); pendingSrc.Add(srcIndex); pendingStrength.Add(strength);
        }
    }

    void TickPending(float dt)
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            pendingDelay[i] -= dt;
            if (pendingDelay[i] > 0f) continue;
            var rp = pending[i]; var s = sources[pendingSrc[i]];
            rp.age = 0f; rp.life = Mathf.Max(0.2f, rippleSeconds); rp.active = true; rp.strength = pendingStrength[i];
            rp.img.enabled = true;
            rp.img.sprite = GetRingSprite();
            var rt = rp.img.rectTransform;
            rt.anchoredPosition = s.pos;
            rt.localRotation = Quaternion.Euler(0f, 0f, s.rot);
            rt.sizeDelta = s.size * startScale;
            pending.RemoveAt(i); pendingDelay.RemoveAt(i); pendingSrc.RemoveAt(i); pendingStrength.RemoveAt(i);
            rp.img.color = new Color(color.r, color.g, color.b, 0f);
            rp.src = s;
        }
    }

    void TickRipples(float dt)
    {
        foreach (var rp in ripples)
        {
            if (!rp.active) continue;
            rp.age += dt;
            float k = rp.age / rp.life;
            if (k >= 1f) { rp.active = false; rp.img.enabled = false; continue; }
            float ease = 1f - Mathf.Pow(1f - k, 2f);                 // 最初は速く、だんだんゆっくり広がる（水面の波紋）
            float end = Mathf.Max(0.1f, endScale * (1f + (rp.strength - 1f) * strengthSizeEffect));   // 強いほど、少し大きく広がる
            float sc = Mathf.Lerp(startScale, end, ease);
            rp.img.rectTransform.sizeDelta = rp.src.size * sc;
            float fadeIn = Mathf.Clamp01(k / Mathf.Max(0.01f, fadeInTime));
            float tail = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Clamp(fadeOutStart, 0f, 0.95f), 1f, k));   // 最後は、なめらかに α が 0 へ
            float a = Mathf.Clamp01(color.a * rp.strength) * fadeIn * Mathf.Pow(1f - k, fadePower) * tail;   // 外へいくほど薄くなる
            rp.img.color = new Color(color.r, color.g, color.b, a);
        }
    }

    Ripple NewRipple()
    {
        foreach (var r in ripples) if (!r.active && !pending.Contains(r)) return r;
        var go = new GameObject("Ripple", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(holder, false);
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.enabled = false;
        var rp = new Ripple { img = img };
        ripples.Add(rp);
        return rp;
    }

    /// <summary>水の波紋の輪：外側がくっきりした細い線で、内側へ向かって淡く薄くなる</summary>
    Sprite GetRingSprite()
    {
        if (ringSprite != null && Mathf.Approximately(ringWidthKey, lineWidth) && Mathf.Approximately(ringTrailKey, trail)) return ringSprite;
        const int N = 256; float c = (N - 1) * 0.5f, R = N * 0.5f - 4f;
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                float edge = Mathf.Exp(-Mathf.Pow((d - R) / Mathf.Max(0.5f, lineWidth), 2f));
                float inner = d < R ? trail * Mathf.Pow(Mathf.Clamp01((d - R * 0.55f) / (R * 0.45f)), 2.2f) : 0f;
                float a = Mathf.Clamp01(edge + inner);
                px[y * N + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
        tex.SetPixels32(px); tex.Apply();
        ringSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        ringSprite.hideFlags = HideFlags.DontSave;
        ringWidthKey = lineWidth; ringTrailKey = trail;
        return ringSprite;
    }
}