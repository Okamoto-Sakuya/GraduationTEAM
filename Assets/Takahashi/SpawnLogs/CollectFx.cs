using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ノードが回収点に到着したときの演出（Web 試遊版と同じ見た目）。
///   良性 : 青白い円が広がって消える ＋ 冷たい光の粒が立ちのぼる
///   悪性 : 赤い円が広がる（最初は丸。消える直前に、ところどころ途切れ途切れになる。切れ方はランダム）
///          ＋ 彼岸花の花びらがぱっと散って、ひらひら揺れ・裏返りながら落ちる
///   欠損 : 花びらが大きく舞い散り、少し遅れて残りもこぼれる ＋ 途切れていく赤い円が 3 重に広がる
/// LogicModeScreen が「CollectFx」レイヤー（ノードの上・UI の下）に付けて使う。画像は要らない（コードで作る）。
/// 座標はゲーム画面の座標（1920×1080、中央が原点、右・上が正）。
/// </summary>
public class CollectFx : MonoBehaviour
{
    [System.Serializable]
    public class Settings
    {
        [Header("良性：広がる円 ＋ 立ちのぼる光")]
        public Color goodRingColor = new Color32(110, 175, 215, 255);
        public float goodRingRadius = 90f;        // 広がりきったときの半径（px）
        public float goodRingWidth = 3f;          // 線の太さ（出た瞬間。消えるにつれ細くなる）
        public int goodWispCount = 22;            // 光の粒の数
        public float goodWispSpeed = 120f;
        public Color wispColor = new Color32(150, 190, 215, 255);

        [Header("悪性：途切れていく円 ＋ 彼岸花の花びら")]
        public Color badRingColor = new Color32(120, 0, 8, 255);
        public float badRingRadius = 140f;
        public float badRingWidth = 6f;
        public int badPetalCount = 26;            // 花びらの数（＋ レベル × badPetalPerLevel）
        public int badPetalPerLevel = 5;
        public float badPetalSpeed = 460f;        // 散る勢い

        [Header("円")]
        public float ringSeconds = 0.7f;          // 広がって消えるまでの秒数
        [Range(0f, 1f)] public float breakStart = 0.5f;   // 悪性の円が途切れ始める所（0 = 出た瞬間 / 1 = 消える瞬間）

        [Header("欠損")]
        public int lostPetalCount = 120;
        public float lostPetalSpeed = 820f;
        public int lostPetalExtra = 35;           // 少し遅れてこぼれる花びら（2 回）
        public float lostPetalExtraSpeed = 420f;
        public float lostRingRadius = 240f;       // 1 つめの円の半径（2 つめ以降は ＋110 ずつ）

        [Header("花びら")]
        public Color[] petalColors =
        {
            new Color32(200, 16, 30, 255),
            new Color32(150, 6, 20, 255),
            new Color32(235, 50, 55, 255),
        };
        public Vector2 petalSize = new Vector2(9f, 15f);   // 大きさの範囲（花びらの長さ = これ × 3.4 px）
        public Vector2 petalLife = new Vector2(1.8f, 3f);  // 消えるまでの秒数の範囲
        public float petalGravity = 380f;                  // 落ちる強さ
        public float petalMaxFall = 170f;                  // 落ちる速さの上限（ゆっくり舞う）
        public float petalDrag = 2.2f;
    }

    public Settings settings = new Settings();

    // ---------------------------------------------------------------

    class Ring
    {
        public Vector2 c; public Color col; public float r, life, max, w; public bool broken;
        public readonly List<Image> segs = new List<Image>();
        public readonly List<Vector3> arcs = new List<Vector3>();   // (始まり, 終わり, 消えやすさ) ラジアン
        public int tick = -1;
    }

    class Petal
    {
        public Image img; public Vector2 p, v; public float life, max, size, rot, vr, ph, fr, sw, curl; public Color col;
    }

    class Wisp
    {
        public Image img; public Vector2 p, v; public float life, max, size; public Color col;
    }

    const int RingSegments = 96;

    readonly List<Ring> rings = new List<Ring>();
    readonly List<Petal> petals = new List<Petal>();
    readonly List<Wisp> wisps = new List<Wisp>();
    readonly Stack<Image> pool = new Stack<Image>();

    static Sprite whiteSprite, petalSprite, softSprite;

    // ======================= 呼び出し =======================

    /// <summary>ノードが回収点に到着した（pos = 回収点の位置、lv = 1〜4）</summary>
    public void Collect(Vector2 pos, bool bad, int lv)
    {
        var s = settings;
        if (bad)
        {
            Petals(pos, s.badPetalCount + Mathf.Max(0, lv) * s.badPetalPerLevel, s.badPetalSpeed);
            AddRing(pos, s.badRingColor, s.badRingRadius, s.ringSeconds, s.badRingWidth, true);
        }
        else
        {
            Wisps(pos, s.goodWispCount, s.goodWispSpeed);
            AddRing(pos, s.goodRingColor, s.goodRingRadius, s.ringSeconds, s.goodRingWidth, false);
        }
    }

    /// <summary>部位が欠損した</summary>
    public void LimbLost(Vector2 pos)
    {
        Petals(pos, settings.lostPetalCount, settings.lostPetalSpeed);
        StartCoroutine(LimbLostLater(pos));
    }

    IEnumerator LimbLostLater(Vector2 pos)
    {
        var s = settings;
        float t = 0f;
        bool[] petalDone = new bool[2], ringDone = new bool[3];
        while (t < 0.6f)
        {
            t += Time.deltaTime;
            for (int i = 0; i < 2; i++)
                if (!petalDone[i] && t >= 0.22f * (i + 1)) { petalDone[i] = true; Petals(pos, s.lostPetalExtra, s.lostPetalExtraSpeed); }
            for (int i = 0; i < 3; i++)
                if (!ringDone[i] && t >= 0.2f + 0.16f * i) { ringDone[i] = true; AddRing(pos, s.badRingColor, s.lostRingRadius + i * 110f, 1.1f, 8f - i * 2f, true); }
            yield return null;
        }
    }

    // ======================= 作る =======================

    void AddRing(Vector2 c, Color col, float r, float life, float w, bool broken)
    {
        var ring = new Ring { c = c, col = col, r = r, life = life, max = life, w = w, broken = broken };
        for (int i = 0; i < RingSegments; i++) ring.segs.Add(Take(WhiteSprite()));
        rings.Add(ring);
        DrawRing(ring);
    }

    void Petals(Vector2 c, int n, float speed)
    {
        var s = settings;
        for (int i = 0; i < n; i++)
        {
            float a = Random.value * Mathf.PI * 2f, v = speed * Random.Range(0.25f, 1f);
            var cols = s.petalColors != null && s.petalColors.Length > 0 ? s.petalColors : new[] { Color.red };
            var p = new Petal
            {
                img = Take(PetalSprite()),
                p = c + new Vector2(Random.Range(-14f, 14f), Random.Range(-14f, 14f)),
                v = new Vector2(Mathf.Cos(a) * v, Mathf.Sin(a) * v * 0.8f + 140f),
                life = Random.Range(s.petalLife.x, s.petalLife.y),
                size = Random.Range(s.petalSize.x, s.petalSize.y),
                rot = Random.Range(0f, Mathf.PI * 2f),
                vr = Random.Range(-5f, 5f),
                ph = Random.Range(0f, Mathf.PI * 2f),
                fr = Random.Range(3f, 6f),
                sw = Random.Range(40f, 110f),
                curl = Random.value < 0.5f ? 1f : -1f,
                col = cols[Random.Range(0, cols.Length)],
            };
            p.max = p.life;
            float L = p.size * 3.4f;
            p.img.rectTransform.sizeDelta = new Vector2(L, L / 3f);
            petals.Add(p);
        }
    }

    void Wisps(Vector2 c, int n, float speed)
    {
        for (int i = 0; i < n; i++)
        {
            float a = Random.value * Mathf.PI * 2f, v = speed * Random.Range(0.3f, 1f);
            var w = new Wisp
            {
                img = Take(SoftSprite()),
                p = c,
                v = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * v,
                life = Random.Range(0.6f, 1.4f),
                size = Random.Range(2.5f, 7f),
                col = settings.wispColor,
            };
            w.max = w.life;
            w.img.rectTransform.sizeDelta = Vector2.one * w.size * 6f;
            wisps.Add(w);
        }
    }

    // ======================= 動かす =======================

    void Update()
    {
        float dt = Time.deltaTime;   // 時間停止中（情報ウィンドウなど）は止まる
        if (dt <= 0f) return;

        for (int i = rings.Count - 1; i >= 0; i--)
        {
            var r = rings[i];
            r.life -= dt;
            if (r.life <= 0f) { foreach (var g in r.segs) Give(g); rings.RemoveAt(i); continue; }
            DrawRing(r);
        }

        var s = settings;
        for (int i = petals.Count - 1; i >= 0; i--)
        {
            var p = petals[i];
            p.life -= dt;
            if (p.life <= 0f) { Give(p.img); petals.RemoveAt(i); continue; }
            float k = Mathf.Exp(-s.petalDrag * dt);
            p.v *= k;
            p.v.y -= s.petalGravity * dt;
            p.ph += p.fr * dt;
            p.p += p.v * dt;
            p.p.x += Mathf.Sin(p.ph) * p.sw * dt;                       // 左右に揺れる
            p.v.y = Mathf.Max(p.v.y, -s.petalMaxFall);                  // ゆっくり落ちる
            p.vr += Mathf.Sin(p.ph * 0.7f) * dt * 3f;
            p.rot += p.vr * dt;

            float a = p.life / p.max;
            float flip = 0.25f + 0.75f * Mathf.Abs(Mathf.Cos(p.ph * 1.3f));   // くるくる裏返る
            var rt = p.img.rectTransform;
            rt.anchoredPosition = p.p;
            rt.localRotation = Quaternion.Euler(0f, 0f, p.rot * Mathf.Rad2Deg);
            rt.localScale = new Vector3(1f, flip * p.curl, 1f);
            var c = p.col; c.a = Mathf.Min(1f, a * 1.8f) * 0.95f;
            p.img.color = c;
        }

        for (int i = wisps.Count - 1; i >= 0; i--)
        {
            var w = wisps[i];
            w.life -= dt;
            if (w.life <= 0f) { Give(w.img); wisps.RemoveAt(i); continue; }
            w.v *= Mathf.Exp(-1.8f * dt);
            w.v.y += 90f * dt;                                          // ふわっと立ちのぼる
            w.p += w.v * dt;
            w.img.rectTransform.anchoredPosition = w.p;
            var c = w.col; c.a = (w.life / w.max) * 0.45f;
            w.img.color = c;
        }
    }

    void DrawRing(Ring r)
    {
        float u = 1f - Mathf.Clamp01(r.life / r.max);
        float rr = r.r * (1f - Mathf.Pow(1f - u, 3f)) + 8f;          // 速く広がって、ゆっくり止まる
        float width = r.w * (1f - u) + 1f;
        var col = r.col; col.a = Mathf.Pow(1f - u, 0.6f) * 0.9f;

        // 悪性：消える直前に、ところどころ途切れる（切れ目の位置・数・長さはランダム。ときどき切れ方が変わる）
        float br = r.broken ? Mathf.Clamp01((u - settings.breakStart) / 0.3f) : 0f;
        if (br > 0f)
        {
            int tick = Mathf.FloorToInt(Time.time * 12f);
            if (r.arcs.Count == 0 || (r.tick != tick && Random.value < 0.35f))
            {
                r.tick = tick;
                r.arcs.Clear();
                float a = Random.Range(0f, 0.5f);
                while (a < Mathf.PI * 2f)
                {
                    float len = Random.Range(0.15f, 0.6f);
                    r.arcs.Add(new Vector3(a, Mathf.Min(a + len, Mathf.PI * 2f), Random.value));
                    a += len;
                }
            }
        }

        float step = Mathf.PI * 2f / RingSegments;
        for (int i = 0; i < RingSegments; i++)
        {
            float a0 = i * step, a1 = a0 + step, mid = (a0 + a1) * 0.5f;
            var img = r.segs[i];
            bool on = br <= 0f || InArcs(r, mid, br);
            img.enabled = on;
            if (!on) continue;
            Vector2 p0 = r.c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * rr;
            Vector2 p1 = r.c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * rr;
            Vector2 d = p1 - p0;
            var rt = img.rectTransform;
            rt.anchoredPosition = (p0 + p1) * 0.5f;
            rt.sizeDelta = new Vector2(d.magnitude + 1f, width);       // +1 で継ぎ目の隙間を埋める
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            img.color = col;
        }
    }

    /// <summary>角度 a が、残っている区間（終わりに近いほど消える区間が増え、残る区間も短くなる）に入るか</summary>
    static bool InArcs(Ring r, float a, float br)
    {
        foreach (var arc in r.arcs)
        {
            if (arc.z < br * 0.4f) continue;
            float cut = (arc.y - arc.x) * br * 0.18f * arc.z;
            if (a >= arc.x + cut && a <= arc.y - cut * 0.6f) return true;
        }
        return false;
    }

    // ======================= Image の使い回し =======================

    Image Take(Sprite sprite)
    {
        Image img = null;
        while (pool.Count > 0 && img == null) img = pool.Pop();
        if (img == null)
        {
            var go = new GameObject("Fx", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            img = go.GetComponent<Image>();
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        }
        img.sprite = sprite;
        img.enabled = true;
        img.rectTransform.localScale = Vector3.one;
        img.rectTransform.localRotation = Quaternion.identity;
        img.gameObject.SetActive(true);
        img.transform.SetAsLastSibling();
        return img;
    }

    void Give(Image img)
    {
        if (img == null) return;
        img.gameObject.SetActive(false);
        pool.Push(img);
    }

    void OnDisable()
    {
        foreach (var r in rings) foreach (var g in r.segs) Give(g);
        foreach (var p in petals) Give(p.img);
        foreach (var w in wisps) Give(w.img);
        rings.Clear(); petals.Clear(); wisps.Clear();
    }

    // ======================= 画像（コードで作る） =======================

    static Sprite MakeSprite(Texture2D tex)
    {
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.hideFlags = HideFlags.DontSave;
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    static Sprite WhiteSprite()
    {
        if (whiteSprite != null) return whiteSprite;
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color32[16];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
        tex.SetPixels32(px);
        return whiteSprite = MakeSprite(tex);
    }

    /// <summary>ふわっとした光の粒（中心ほど濃い白い丸）</summary>
    static Sprite SoftSprite()
    {
        if (softSprite != null) return softSprite;
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float a = 1f - Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
            }
        tex.SetPixels32(px);
        return softSprite = MakeSprite(tex);
    }

    /// <summary>
    /// 彼岸花の花びら：細長く、先へ向かって反り返る形。付け根は暗く・先は明るく、真ん中に筋。
    /// 白で作って Image.color で赤く染める
    /// </summary>
    static Sprite PetalSprite()
    {
        if (petalSprite != null) return petalSprite;
        const int W = 120, H = 40;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W;                                  // 0 = 付け根 → 1 = 先
                float v = (y + 0.5f) / H;
                float cy = 0.42f + 0.10f * u + 0.30f * u * u * u;          // 先へ向かって反り返る中心線
                float hw = 0.26f * Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.75f)) * (1f - 0.4f * u);   // 太さ（両端が細い）
                float d = Mathf.Abs(v - cy);
                float a = Mathf.Clamp01((hw - d) * H * 0.9f);              // 縁をなめらかに
                float b = Mathf.Lerp(0.55f, 1f, u);                        // 付け根は暗く
                if (d < 0.035f) b *= 0.72f;                                // 真ん中の筋
                byte c = (byte)(Mathf.Clamp01(b) * 255f);
                px[y * W + x] = new Color32(c, c, c, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        return petalSprite = MakeSprite(tex);
    }
}
