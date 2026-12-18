#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
#define NEW_INPUT_ONLY
#endif
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
#if NEW_INPUT_ONLY
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// 情報表示ウィンドウ（チュートリアル・初めて出たノードの説明など）。
/// 空の GameObject にアタッチするか、シーンに無ければ InfoWindow.Instance で自動生成されます。
///
/// 構成：ウィンドウ ／ 見出し ／ 内容テキスト ／ 画像 ／ 枚数（1 / 3）／ ← → ボタン ／ 最後のページだけ「閉じる」ボタン
/// 内容は CSV（infowindow_master.csv）で指定：
///   id       : ウィンドウの番号。同じ id の行が 1 つのウィンドウのページになる
///   page     : ページ番号（1, 2, 3 …）
///   trigger  : 出すタイミング（1 ページ目の行に書く。2 ページ目以降は空欄で可）
///                stage_start   … ステージ開始時（問題準備の前）
///                first_node    … その nodetype のノードが初めて出たとき（value = nodetype）
///                phase_preview / phase_route / phase_execute … 各フェーズの始め
///                limb_lost     … 部位が初めて欠損したとき
///                stage_clear / game_over … リザルトの前
///                manual        … コードから InfoWindow.Show(id) で出す
///   mode     : logic = ロジックモードだけ ／ rush = ラッシュモードだけ ／ 空欄 = どちらでも
///              （コードからは InfoWindow.Trigger(trigger, stage, value, "rush") のようにモードを渡す）
///   stage    : どのステージで出すか（空欄 = どのステージでも）
///   value    : trigger ごとの値（first_node なら nodetype。空欄 = 何でも）
///   once     : 1 = 一度見たら二度と出さない（PlayerPrefs に記録）／ 0 = 毎回
///   title    : 見出し
///   text     : 内容テキスト（改行は \n。カンマを含むときは "" で囲む）
///   image    : 画像（Resources 以下のパス。拡張子なし。空欄なら画像なし＝テキストを広く表示）
///
/// 開いている間は Time.timeScale = 0（ゲームを止める）。InfoWindow.IsOpen で判定できる。
/// </summary>
public class InfoWindow : MonoBehaviour
{
    // ======================= Inspector =======================

    [Header("CSV（Resources → TextAsset の順に探す）")]
    public string csvResourcePath = "MasterData/Main/Common/infowindow_master";   // Resources 以下（拡張子なし）
    public TextAsset csv;                                                         // Resources に無いときに使う
    public bool useDebugCsv = false;
    [Tooltip("ウィンドウに出す画像（Resources の外に置くときはここにドラッグ）。CSV の image 列のファイル名で探す")]
    public Sprite[] images;                                              // true = {名前}_debug があればそちら

    [Header("見た目（空欄なら仮の図形）")]
    public Font font;                                     // 日本語が化けるときは日本語フォントを入れる
    public Sprite windowSprite;                           // ウィンドウの枠（9 スライス推奨）
    public Sprite titleBarSprite;                         // 見出しの下地
    public Sprite arrowLeftSprite, arrowRightSprite;      // ← → ボタン
    public Sprite closeSprite;                            // 閉じるボタン
    public Vector2 windowSize = new Vector2(1580, 920);   // ウィンドウの大きさ（画面は 1920×1080 基準）
    public Vector2 imageSize = new Vector2(860, 540);     // 画像の表示枠（縦横比は保つ）
    public int titleFontSize = 56;
    public int textFontSize = 36;
    public Color dimColor = new Color(0f, 0f, 0f, 0.6f);  // 後ろを暗くする色
    public Color windowColor = new Color(0.07f, 0.03f, 0.04f, 0.96f);
    public Color frameColor = new Color(0.62f, 0.12f, 0.16f, 1f);
    public Color titleColor = new Color(0.96f, 0.92f, 0.88f);
    public Color textColor = new Color(0.88f, 0.84f, 0.80f);
    public int sortingOrder = 500;                        // ほかの UI より手前に

    [Header("動き")]
    public bool grayBackground = true;                    // true = 開いている間、後ろの画面を白黒にする（GrayBackdrop.cs）
    public bool pauseGame = true;                         // true = 開いている間 Time.timeScale = 0
    public float openSeconds = 0.18f;                     // 開く・閉じるアニメーションの秒数
    public bool keyboard = true;                          // true = ← → / Enter / Esc でも操作

    [Header("デバッグ")]
    public bool ignoreSeen = false;                       // true = once の記録を無視して毎回出す

    // ======================= 公開 =======================

    /// <summary>ウィンドウが開いているか（ゲーム側で入力や進行を止める判定に使う）</summary>
    public static bool IsOpen => instance != null && instance.open;

    public static InfoWindow Instance
    {
        get
        {
            if (instance == null) instance = FindObjectOfType<InfoWindow>();
            if (instance == null) instance = new GameObject("InfoWindow").AddComponent<InfoWindow>();
            return instance;
        }
    }

    /// <summary>id のウィンドウを出す（開いていれば後ろに並ぶ）。once の記録も見る</summary>
    public static bool Show(int id, bool force = false) => Instance.Enqueue(id, force);

    /// <summary>
    /// タイミングに合うウィンドウを出す。出したら true（そのとき IsOpen が true になる）。
    /// 例：InfoWindow.Trigger("first_node", stageNumber, nodetype)
    /// </summary>
    /// <param name="mode">"logic" / "rush"。CSV の mode 列が空欄の行はどのモードでも出る</param>
    public static bool Trigger(string trigger, int stage = 0, int value = 0, string mode = "")
    {
        var w = Instance;
        bool any = false;
        foreach (var e in w.Entries())
        {
            if (!string.Equals(e.trigger, trigger, System.StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(e.mode) && !string.Equals(e.mode, mode, System.StringComparison.OrdinalIgnoreCase)) continue;
            if (e.stage > 0 && e.stage != stage) continue;
            if (e.value != 0 && e.value != value) continue;
            any |= w.Enqueue(e.id, false);
        }
        return any;
    }

    /// <summary>once の記録をすべて消す（もう一度チュートリアルを見たいとき）</summary>
    public static void ResetSeen()
    {
        foreach (var e in Instance.Entries()) PlayerPrefs.DeleteKey(SeenKey(e.id));
        PlayerPrefs.Save();
    }

    // ======================= データ =======================

    public class Page { public string title, text, image; }

    public class Entry
    {
        public int id;
        public string trigger = "manual";
        public string mode = "";          // logic / rush / 空欄＝どちらでも
        public int stage, value;
        public bool once = true;
        public readonly SortedDictionary<int, Page> pages = new SortedDictionary<int, Page>();
    }

    static InfoWindow instance;
    Dictionary<int, Entry> entries;
    readonly Queue<int> queue = new Queue<int>();
    Entry current;
    List<Page> pages;
    int pageIndex;
    bool open;
    float savedTimeScale = 1f;

    // UI
    Canvas canvas;
    CanvasGroup group;
    bool grayOn, waitGray;
    RectTransform windowRect;
    Text titleText, bodyText, bodyWideText, pageText;
    Image picture;
    Button leftBtn, rightBtn, closeBtn;
    float anim;      // 0 = 閉 / 1 = 開
    bool closing;

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
    }

    void OnDestroy()
    {
        if (instance == this)
        {
            if (open && pauseGame) Time.timeScale = savedTimeScale;
            instance = null;
        }
    }

    IEnumerable<Entry> Entries()
    {
        if (entries == null) Load();
        return entries.Values;
    }

    static string SeenKey(int id) => "InfoWindowSeen_" + id;

    bool Enqueue(int id, bool force)
    {
        if (entries == null) Load();
        if (!entries.TryGetValue(id, out var e) || e.pages.Count == 0)
        {
            Debug.LogWarning($"[InfoWindow] id {id} の内容が CSV にありません");
            return false;
        }
        if (!force && !ignoreSeen && e.once && PlayerPrefs.GetInt(SeenKey(id), 0) == 1) return false;
        if ((current != null && current.id == id) || queue.Contains(id)) return true;
        queue.Enqueue(id);
        if (!open) OpenNext();
        return true;
    }

    // ======================= CSV =======================

    void Load()
    {
        entries = new Dictionary<int, Entry>();
        string text = null;
        if (useDebugCsv)
        {
            var dbg = Resources.Load<TextAsset>(csvResourcePath + "_debug");
            if (dbg != null) text = dbg.text;
        }
        if (text == null)
        {
            var ta = Resources.Load<TextAsset>(csvResourcePath);
            if (ta != null) text = ta.text;
        }
        if (text == null && csv != null) text = csv.text;
        if (text == null) { Debug.LogWarning($"[InfoWindow] CSV が見つかりません（Resources/{csvResourcePath}）"); return; }

        var rows = ParseCsv(text);
        if (rows.Count == 0) return;
        var h = rows[0];
        int Col(string name) { for (int i = 0; i < h.Count; i++) if (string.Equals(h[i].Trim(), name, System.StringComparison.OrdinalIgnoreCase)) return i; return -1; }
        int cId = Col("id"), cPage = Col("page"), cTrig = Col("trigger"), cStage = Col("stage"), cVal = Col("value"),
            cOnce = Col("once"), cMode = Col("mode"), cTitle = Col("title"), cText = Col("text"), cImg = Col("image");
        if (cId < 0) { Debug.LogError("[InfoWindow] CSV に id 列がありません"); return; }

        string Get(List<string> r, int c) => c >= 0 && c < r.Count ? r[c].Trim() : "";
        int lastId = 0;
        for (int i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Count == 0 || r.TrueForAll(string.IsNullOrWhiteSpace)) continue;
            // id が空欄なら直前の id の続き（ページの追加）
            int id = int.TryParse(Get(r, cId), out var v) ? v : lastId;
            if (id <= 0) continue;
            lastId = id;
            if (!entries.TryGetValue(id, out var e)) { e = new Entry { id = id }; entries[id] = e; }

            string trig = Get(r, cTrig);
            if (trig.Length > 0) e.trigger = trig;
            string md = Get(r, cMode);
            if (md.Length > 0) e.mode = md;
            if (int.TryParse(Get(r, cStage), out var st)) e.stage = st;
            if (int.TryParse(Get(r, cVal), out var val)) e.value = val;
            string once = Get(r, cOnce);
            if (once.Length > 0) e.once = once != "0";

            int page = int.TryParse(Get(r, cPage), out var pg) ? pg : e.pages.Count + 1;
            e.pages[page] = new Page
            {
                title = Get(r, cTitle),
                text = Get(r, cText).Replace("\\n", "\n"),
                image = Get(r, cImg),
            };
        }
        Debug.Log($"[InfoWindow] {entries.Count} 件のウィンドウを読み込みました");
    }

    /// <summary>"" 囲み・カンマ・改行を含むセルに対応した CSV 読み込み</summary>
    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool q = false;
        if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; }
                else cell.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Length = 0; }
            else if (c == '\r') { }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Length = 0; rows.Add(row); row = new List<string>(); }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    // ======================= 表示 =======================

    void OpenNext()
    {
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            if (!entries.TryGetValue(id, out var e)) continue;
            current = e;
            pages = new List<Page>(e.pages.Values);
            pageIndex = 0;
            if (canvas == null) Build();
            canvas.gameObject.SetActive(true);
            if (!open && pauseGame) { savedTimeScale = Time.timeScale; Time.timeScale = 0f; }
            if (!open && grayBackground && !grayOn)   // 後ろを白黒に。画面を撮り終わるまでウィンドウは透明のまま待つ
            {
                grayOn = true; waitGray = true; group.alpha = 0f;
                GrayBackdrop.Show(sortingOrder - 1, () => waitGray = false);
            }
            open = true;
            closing = false;
            anim = 0f;
            ShowPage();
            return;
        }
    }

    void Close()
    {
        if (current != null && current.once)
        {
            PlayerPrefs.SetInt(SeenKey(current.id), 1);
            PlayerPrefs.Save();
        }
        current = null;
        if (queue.Count > 0) { OpenNext(); return; }   // 続けて出すものがあればそのまま次へ
        closing = true;
        if (grayOn) { grayOn = false; GrayBackdrop.Hide(); }   // ウィンドウと一緒に色を戻す
    }

    void FinishClose()
    {
        open = false;
        closing = false;
        if (canvas != null) canvas.gameObject.SetActive(false);
        if (pauseGame) Time.timeScale = savedTimeScale;
    }

    /// <summary>
    /// CSV の image 列の画像を読む。書き方の揺れを吸収する：
    ///   InfoImages/tutorial_overview ／ InfoImages/tutorial_overview.jpg ／ Assets/Resources/InfoImages/tutorial_overview.jpg ／ \ 区切り
    /// 画像の Texture Type は Sprite (2D and UI) でも Default でもよい（Sprite Mode が Multiple なら 1 枚目）
    /// </summary>
    Sprite LoadImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string p = path.Trim().Trim('"').Replace('\\', '/');

        // ① Inspector の images（ファイル名が同じもの。フォルダは見ない）
        string file = p.Substring(p.LastIndexOf('/') + 1);
        int fdot = file.LastIndexOf('.');
        if (fdot > 0) file = file.Substring(0, fdot);
        if (images != null)
            foreach (var im in images)
                if (im != null && (string.Equals(im.name, file, System.StringComparison.OrdinalIgnoreCase) ||
                                   (im.texture != null && string.Equals(im.texture.name, file, System.StringComparison.OrdinalIgnoreCase))))
                    return im;

        // ② Resources
        int ri = p.IndexOf("Resources/", System.StringComparison.OrdinalIgnoreCase);
        if (ri >= 0) p = p.Substring(ri + "Resources/".Length);                 // Assets/Resources/ などを外す
        int dot = p.LastIndexOf('.');
        if (dot > p.LastIndexOf('/')) p = p.Substring(0, dot);                   // 拡張子を外す

        var sp = Resources.Load<Sprite>(p);
        if (sp != null) return sp;
        var all = Resources.LoadAll<Sprite>(p);                                  // Sprite Mode = Multiple
        if (all != null && all.Length > 0) return all[0];
        var tex = Resources.Load<Texture2D>(p);                                  // Texture Type = Default
        if (tex != null) return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));

        Debug.LogWarning($"[InfoWindow] 画像が見つかりません：「{path}」→ Resources/{p}\n" +
                         $"InfoWindow の Images に「{file}」を入れるか、Resources フォルダの中（…/Resources/{p}.jpg など）に置いてください");
        return null;
    }

    void ShowPage()
    {
        var p = pages[pageIndex];
        titleText.text = p.title;
        Sprite sp = LoadImage(p.image);
        picture.gameObject.SetActive(sp != null);
        picture.sprite = sp;
        // 画像があれば 左に画像・右にテキスト ／ 無ければテキストを広く
        bodyText.gameObject.SetActive(sp != null);
        bodyWideText.gameObject.SetActive(sp == null);
        bodyText.text = p.text;
        bodyWideText.text = p.text;

        int n = pages.Count;
        pageText.text = n > 1 ? $"{pageIndex + 1} / {n}" : "";
        leftBtn.gameObject.SetActive(n > 1);
        rightBtn.gameObject.SetActive(n > 1);
        leftBtn.interactable = pageIndex > 0;
        rightBtn.interactable = pageIndex < n - 1;
        SetAlpha(leftBtn, pageIndex > 0 ? 1f : 0.25f);
        SetAlpha(rightBtn, pageIndex < n - 1 ? 1f : 0.25f);
        closeBtn.gameObject.SetActive(pageIndex == n - 1);   // 最後のページだけ「閉じる」
    }

    static void SetAlpha(Button b, float a)
    {
        var g = b.GetComponent<CanvasGroup>();
        if (g != null) g.alpha = a;
    }

    void Prev() { if (!open || closing || pageIndex <= 0) return; pageIndex--; ShowPage(); }
    void Next() { if (!open || closing || pageIndex >= pages.Count - 1) return; pageIndex++; ShowPage(); }
    void CloseClicked() { if (!open || closing || pageIndex != pages.Count - 1) return; Close(); }

    void Update()
    {
        if (!open) return;
        if (waitGray) { group.alpha = 0f; return; }
        float dt = Time.unscaledDeltaTime, d = Mathf.Max(0.01f, openSeconds);
        anim = Mathf.Clamp01(anim + (closing ? -dt : dt) / d);
        float e = 1f - Mathf.Pow(1f - anim, 3f);
        group.alpha = e;
        windowRect.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, e);
        if (closing && anim <= 0f) { FinishClose(); return; }
        if (keyboard && !closing && anim >= 1f)
        {
            if (KeyLeft()) Prev();
            else if (KeyRight()) Next();
            else if (KeyConfirm()) { if (pageIndex < pages.Count - 1) Next(); else CloseClicked(); }
        }
    }

#if NEW_INPUT_ONLY
    static bool KeyLeft() => Keyboard.current != null && (Keyboard.current.leftArrowKey.wasPressedThisFrame || Keyboard.current.aKey.wasPressedThisFrame);
    static bool KeyRight() => Keyboard.current != null && (Keyboard.current.rightArrowKey.wasPressedThisFrame || Keyboard.current.dKey.wasPressedThisFrame);
    static bool KeyConfirm() => Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.escapeKey.wasPressedThisFrame);
#else
    static bool KeyLeft() => Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A);
    static bool KeyRight() => Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
    static bool KeyConfirm() => Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape);
#endif

    // ======================= 画面の組み立て =======================

    void Build()
    {
        if (font == null)
        {
            try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (font == null) { try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { } }
        }
        EnsureEventSystem();

        var cgo = new GameObject("InfoWindowCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
        cgo.transform.SetParent(transform, false);
        canvas = cgo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        var scaler = cgo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        group = cgo.GetComponent<CanvasGroup>();
        var root = (RectTransform)cgo.transform;

        // 後ろを暗く（クリックを奥へ通さない）
        var dim = Img(root, "Dim", Vector2.zero, Vector2.zero, null, dimColor);
        Stretch(dim.rectTransform);

        // ウィンドウ（枠 → 本体）
        windowRect = Rect(root, "Window", Vector2.zero, windowSize);
        if (windowSprite != null)
        {
            var w = Img(windowRect, "Frame", Vector2.zero, windowSize, windowSprite, Color.white);
            w.type = Image.Type.Sliced;
        }
        else
        {
            Img(windowRect, "Frame", Vector2.zero, windowSize + new Vector2(6, 6), null, frameColor);
            Img(windowRect, "Body", Vector2.zero, windowSize, null, windowColor);
            Img(windowRect, "InnerLine", Vector2.zero, windowSize - new Vector2(24, 24), null, new Color(frameColor.r, frameColor.g, frameColor.b, 0.25f));
            Img(windowRect, "Inner", Vector2.zero, windowSize - new Vector2(26, 26), null, windowColor);
        }

        float W = windowSize.x, H = windowSize.y;
        // 見出し
        float ty = H * 0.5f - 72f;
        if (titleBarSprite != null) Img(windowRect, "TitleBar", new Vector2(0, ty), new Vector2(W - 120, 92), titleBarSprite, Color.white);
        else Img(windowRect, "TitleLine", new Vector2(0, ty - 46), new Vector2(W - 120, 2), null, new Color(frameColor.r, frameColor.g, frameColor.b, 0.8f));
        titleText = Txt(windowRect, "Title", new Vector2(0, ty), new Vector2(W - 140, 86), titleFontSize, titleColor, TextAnchor.MiddleCenter);
        titleText.fontStyle = FontStyle.Bold;

        // 中身：画像（左）＋ テキスト（右）／ 画像なしはテキストを広く
        float cy = -10f, cw = W - 140f, ch = H - 290f;
        float ix = -cw * 0.5f + imageSize.x * 0.5f;
        picture = Img(windowRect, "Image", new Vector2(ix, cy), imageSize, null, Color.white);
        picture.preserveAspect = true;
        float tx0 = -cw * 0.5f + imageSize.x + 40f, tw = cw - imageSize.x - 40f;
        bodyText = Txt(windowRect, "Text", new Vector2(tx0 + tw * 0.5f, cy), new Vector2(tw, ch), textFontSize, textColor, TextAnchor.UpperLeft);
        bodyWideText = Txt(windowRect, "TextWide", new Vector2(0, cy), new Vector2(cw, ch), textFontSize, textColor, TextAnchor.UpperLeft);
        bodyText.lineSpacing = bodyWideText.lineSpacing = 1.25f;

        // 下：← 枚数 → ／ 閉じる（右下）
        float by = -H * 0.5f + 72f;
        leftBtn = Btn(windowRect, "Left", new Vector2(-180, by), new Vector2(100, 72), arrowLeftSprite, "←", Prev);
        pageText = Txt(windowRect, "Pages", new Vector2(0, by), new Vector2(240, 72), 36, titleColor, TextAnchor.MiddleCenter);
        rightBtn = Btn(windowRect, "Right", new Vector2(180, by), new Vector2(100, 72), arrowRightSprite, "→", Next);
        closeBtn = Btn(windowRect, "Close", new Vector2(W * 0.5f - 180f, by), new Vector2(240, 72), closeSprite, "閉じる", CloseClicked);

        canvas.gameObject.SetActive(false);
    }

    Button Btn(RectTransform parent, string name, Vector2 pos, Vector2 size, Sprite sprite, string label, UnityEngine.Events.UnityAction onClick)
    {
        Image img;
        if (sprite != null) { img = Img(parent, name, pos, size, sprite, Color.white); img.preserveAspect = true; }
        else
        {
            Img(parent, name + "Rim", pos, size + new Vector2(4, 4), null, frameColor);
            img = Img(parent, name, pos, size, null, new Color(0.16f, 0.05f, 0.07f, 1f));
            Txt(img.rectTransform, "Label", Vector2.zero, size, 36, titleColor, TextAnchor.MiddleCenter).text = label;
        }
        img.raycastTarget = true;
        img.gameObject.AddComponent<CanvasGroup>();
        var b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        var cb = b.colors;
        cb.highlightedColor = new Color(1f, 0.82f, 0.82f, 1f);
        cb.pressedColor = new Color(0.8f, 0.7f, 0.7f, 1f);
        cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 1f);
        b.colors = cb;
        b.onClick.AddListener(onClick);
        return b;
    }

    static RectTransform Rect(Transform parent, string name, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    static Image Img(Transform parent, string name, Vector2 pos, Vector2 size, Sprite sprite, Color color)
    {
        var rt = Rect(parent, name, pos, size);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = name == "Dim";
        return img;
    }

    Text Txt(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, Color color, TextAnchor anchor)
    {
        var rt = Rect(parent, name, pos, size);
        var t = rt.gameObject.AddComponent<Text>();
        t.font = font;
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = anchor;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.resizeTextForBestFit = true;                     // 長い文は枠に収まるよう自動で小さく
        t.resizeTextMinSize = Mathf.Max(12, fontSize * 2 / 3);
        t.resizeTextMaxSize = fontSize;
        t.raycastTarget = false;
        t.supportRichText = true;
        return t;
    }

    static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem", typeof(EventSystem));
#if NEW_INPUT_ONLY
        go.AddComponent<InputSystemUIInputModule>();
#else
        go.AddComponent<StandaloneInputModule>();
#endif
    }
}
