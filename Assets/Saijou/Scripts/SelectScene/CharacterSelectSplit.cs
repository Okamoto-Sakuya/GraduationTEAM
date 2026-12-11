using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 左右2分割のキャラ選択。
/// Root の大きさは変えず、RectMask2D の Padding だけで「見える範囲」を動かす。
/// 選ぶと、選んだ側のマスクが画面全体まで開き、反対側は大きさを変えずに横へ移動して消える。
/// 開いている間は、画面端の「切り替えボタン」で反対側へ直接移れる(止まらずスライドで入れ替わる)。
/// </summary>
public class CharacterSelectSplit : MonoBehaviour
{
    [System.Serializable]
    private class Side
    {
        public RectTransform root;     // 半分サイズでも全画面でもOK(大きさは変えない)
        public CanvasGroup detail;
        [HideInInspector] public RectMask2D mask;
        [HideInInspector] public CanvasGroup whole;
        [HideInInspector] public Graphic[] texts;
        [HideInInspector] public float[] textAlphas;
        [HideInInspector] public Vector2 restPos;   // 元の位置

        public RectTransform characterImage;        // 空なら、Root直下の「CharacterImage」を自動で探す
        [HideInInspector] public Vector2 imageRestPos;

        // この側が開いているときだけ表示する「反対側へ切り替える」ボタン
        // (Canvas直下に置き、開いた側の反対側の画面端に配置する)
        public Button switchButton;

        [HideInInspector] public Image dim;   // ホバー時に暗くするための黒い膜(自動生成)
    }

    [SerializeField] private Side left;
    [SerializeField] private Side right;
    [SerializeField] private Button backButton;
    [SerializeField] private Button titleBackButton;   // 待機中だけ表示するタイトルへ戻るボタン

    [Header("Timing")]
    [SerializeField] private float expandDuration = 0.6f;
    [SerializeField] private float detailFadeDuration = 0.3f;
    [SerializeField] private AnimationCurve ease = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Switch (反対側への切り替え)")]
    [SerializeField] private float switchDuration = 0.8f;   // 止まらず1回で入れ替える時間

    [Header("Expanded Offset")]
    [SerializeField] private float leftExpandedShiftX = 0f;     // 左が広がったときの横ずれ(プラスで右)
    [SerializeField] private float rightExpandedShiftX = 0f;    // 右が広がったときの横ずれ(マイナスで左)

    [Header("Character Image Shift (Rootとは別に、絵だけ動かす量)")]
    [SerializeField] private float leftImageShiftX = 0f;     // 左を選んだとき、左の絵をずらす量(プラスで右)
    [SerializeField] private float rightImageShiftX = 80f;   // 右を選んだとき、右の絵をずらす量(プラスで右)

    [Header("Other Side Exit")]
    [SerializeField] private float exitSlideDistance = 600f;    // 消える側が外へ動く距離

    [Header("Hover Dim (待機中、カーソルがない側を暗くする)")]
    [SerializeField, Range(0f, 1f)] private float hoverDimAlpha = 0.6f;          // 暗さ(0=変化なし 1=真っ黒)
    [SerializeField] private float hoverFadeDuration = 0.2f;                     // 暗くなる/戻る時間
    [SerializeField, Range(0f, 1f)] private float hoverCenterIgnoreRatio = 0.2f; // 画面中央の無視する幅(画面幅に対する割合)

    private Side current;
    private bool busy;
    private RectTransform canvasRect;
    private readonly Vector3[] corners = new Vector3[4];

    private static readonly List<RaycastResult> raycastResults = new List<RaycastResult>();

    private void Awake()
    {
        // マスクの基準にする画面(Canvas)
        canvasRect = (RectTransform)left.root.GetComponentInParent<Canvas>().rootCanvas.transform;

        Setup(left);
        Setup(right);

        if (backButton != null) backButton.onClick.AddListener(Back);
        if (left.switchButton != null) left.switchButton.onClick.AddListener(SwitchSide);
        if (right.switchButton != null) right.switchButton.onClick.AddListener(SwitchSide);
    }

    private void Setup(Side side)
    {
        side.restPos = side.root.anchoredPosition;

        if (side.characterImage == null)
            side.characterImage = side.root.Find("CharacterImage") as RectTransform;
        if (side.characterImage != null)
            side.imageRestPos = side.characterImage.anchoredPosition;
        side.whole = GetOrAdd<CanvasGroup>(side.root.gameObject);
        side.mask = GetOrAdd<RectMask2D>(side.root.gameObject);
        CreateDim(side);
        CollectTexts(side);
    }

    private void OnEnable()
    {
        ResetImmediate();
    }

    private void OnDestroy()
    {
        if (backButton != null) backButton.onClick.RemoveListener(Back);
        if (left.switchButton != null) left.switchButton.onClick.RemoveListener(SwitchSide);
        if (right.switchButton != null) right.switchButton.onClick.RemoveListener(SwitchSide);
    }

    private void Update()
    {
        UpdateHoverDim();

        if (busy) return;

        if (current == null)
        {
            // 待機中は毎フレーム「半分だけ見せる」状態を保つ(画面サイズが変わっても追従)
            SetMask(left, 0f);
            SetMask(right, 0f);

            if (TryGetPress(out Vector2 pos))
            {
                // 確認ダイアログが開いている間の押下は、すべて無視
                if (ConfirmDialog.Instance != null && ConfirmDialog.Instance.IsOpen) return;

                if (IsPointerOverIgnoredButton(pos)) return;   // TitleBackButton 上の押下も無視
                Select(pos.x < Screen.width * 0.5f ? left : right);
            }
        }
    }

    // ---------- 入力 ----------

    private static bool TryGetPress(out Vector2 pos)
    {
#if ENABLE_INPUT_SYSTEM
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            pos = mouse.position.ReadValue();
            return true;
        }

        var touch = Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.wasPressedThisFrame)
        {
            pos = touch.primaryTouch.position.ReadValue();
            return true;
        }
#else
        if (Input.GetMouseButtonDown(0))
        {
            pos = Input.mousePosition;
            return true;
        }
#endif
        pos = default;
        return false;
    }

    // 押した位置に「選択として扱わないボタン」があるか
    // （TitleBackButton と ConfirmDialog の Yes/No が対象）
    private bool IsPointerOverIgnoredButton(Vector2 pos)
    {
        if (EventSystem.current == null) return false;

        var data = new PointerEventData(EventSystem.current) { position = pos };
        raycastResults.Clear();
        EventSystem.current.RaycastAll(data, raycastResults);

        var dialog = ConfirmDialog.Instance;

        foreach (var r in raycastResults)
        {
            Transform t = r.gameObject.transform;

            if (IsUnder(titleBackButton, t)) return true;

            if (dialog != null &&
                (IsUnder(dialog.YesButton, t) || IsUnder(dialog.NoButton, t)))
                return true;
        }
        return false;
    }

    // そのボタン（表示中）の子孫かどうか
    private static bool IsUnder(Button button, Transform t)
    {
        return button != null && button.gameObject.activeInHierarchy && t.IsChildOf(button.transform);
    }

    private void SetTitleButton(bool visible)
    {
        if (titleBackButton != null) titleBackButton.gameObject.SetActive(visible);
    }

    // visibleSide の切り替えボタンだけ表示する。null なら両方隠す
    private void ShowSwitchButton(Side visibleSide)
    {
        if (left.switchButton != null) left.switchButton.gameObject.SetActive(visibleSide == left);
        if (right.switchButton != null) right.switchButton.gameObject.SetActive(visibleSide == right);
    }

    // ---------- ホバー演出 ----------

    // 左半分にカーソル → 右を暗く / 右半分にカーソル → 左を暗く
    // 真ん中(hoverCenterIgnoreRatio の範囲)は無視して、どちらも暗くしない
    private void UpdateHoverDim()
    {
        float leftTarget = 0f, rightTarget = 0f;

        bool dialogOpen = ConfirmDialog.Instance != null && ConfirmDialog.Instance.IsOpen;
        if (!busy && current == null && !dialogOpen &&
            TryGetPointer(out Vector2 pos) &&
            pos.x >= 0f && pos.x <= Screen.width && pos.y >= 0f && pos.y <= Screen.height &&
            !IsPointerOverIgnoredButton(pos))
        {
            float nx = pos.x / Screen.width;
            float half = hoverCenterIgnoreRatio * 0.5f;

            if (nx < 0.5f - half) rightTarget = hoverDimAlpha;        // 左にカーソル → 右(青)を暗く
            else if (nx > 0.5f + half) leftTarget = hoverDimAlpha;    // 右にカーソル → 左(赤)を暗く
        }

        FadeDim(left, leftTarget);
        FadeDim(right, rightTarget);
    }

    private void FadeDim(Side side, float target)
    {
        if (side.dim == null) return;
        var c = side.dim.color;
        float step = hoverDimAlpha / Mathf.Max(0.01f, hoverFadeDuration) * Time.unscaledDeltaTime;
        c.a = Mathf.MoveTowards(c.a, target, step);
        side.dim.color = c;
    }

    private static void SetDim(Side side, float alpha)
    {
        if (side.dim == null) return;
        var c = side.dim.color;
        c.a = alpha;
        side.dim.color = c;
    }

    // Root いっぱいに広がる黒い膜を子として作る(クリックは邪魔しない)
    private static void CreateDim(Side side)
    {
        if (side.dim != null) return;

        var go = new GameObject("HoverDim", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(side.root, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.SetAsLastSibling();

        var img = go.GetComponent<Image>();
        img.color = new Color(0f, 0f, 0f, 0f);
        img.raycastTarget = false;
        side.dim = img;
    }

    private static bool TryGetPointer(out Vector2 pos)
    {
#if ENABLE_INPUT_SYSTEM
        var mouse = Mouse.current;
        if (mouse != null)
        {
            pos = mouse.position.ReadValue();
            return true;
        }
        pos = default;
        return false;
#else
        pos = Input.mousePosition;
        return true;
#endif
    }

    // ---------- 操作 ----------

    private void Select(Side chosen)
    {
        if (busy || current != null) return;
        StartCoroutine(OpenRoutine(chosen));
    }

    private void Back()
    {
        if (busy || current == null) return;
        StartCoroutine(CloseRoutine());
    }

    // 開いている側から、反対側の詳細へ直接切り替える
    private void SwitchSide()
    {
        if (busy || current == null) return;
        StartCoroutine(SwitchRoutine());
    }

    // ---------- 演出 ----------

    // 2分割には戻らず、1本の動きで「今の側が外へ出ながら、反対側が入ってくる」
    private IEnumerator SwitchRoutine()
    {
        busy = true;
        Side from = current;
        Side to = from == left ? right : left;

        float fromDir = from == left ? -1f : 1f;   // 出ていく向き(Applyの「反対側」と同じ規則)
        float toDir = to == left ? -1f : 1f;       // 入ってくる側が待機していた向き
        float fromShift = from == right ? rightExpandedShiftX : leftExpandedShiftX;
        float toShift = to == right ? rightExpandedShiftX : leftExpandedShiftX;
        float fromImgShift = from == right ? rightImageShiftX : leftImageShiftX;
        float toImgShift = to == right ? rightImageShiftX : leftImageShiftX;

        Vector2 fromStart = from.restPos + new Vector2(fromShift, 0f);
        Vector2 fromEnd = from.restPos + new Vector2(fromDir * exitSlideDistance, 0f);
        Vector2 toStart = to.restPos + new Vector2(toDir * exitSlideDistance, 0f);
        Vector2 toEnd = to.restPos + new Vector2(toShift, 0f);

        ShowSwitchButton(null);
        from.detail.interactable = false;
        from.detail.blocksRaycasts = false;

        // 入ってくる側：マスクを全開にして、ラベル文字は消した状態から始める
        to.mask.enabled = true;
        SetTextAlpha(to, 0f);

        void Step(float u)
        {
            // 位置：出る側は外へ、入る側は定位置へ(同時に動かす)
            from.root.anchoredPosition = Vector2.LerpUnclamped(fromStart, fromEnd, u);
            to.root.anchoredPosition = Vector2.LerpUnclamped(toStart, toEnd, u);

            // 動いたあとにマスクを画面全体へ合わせ直す(動いても見える範囲が画面からずれない)
            SetMask(from, 1f);
            SetMask(to, 1f);

            // 全体のフェード
            from.whole.alpha = 1f - u;
            to.whole.alpha = u;

            // 説明部分：出る側は前半で消え、入る側は後半で現れる(動きは止めない)
            from.detail.alpha = 1f - Mathf.Clamp01(u / 0.4f);
            to.detail.alpha = Mathf.Clamp01((u - 0.6f) / 0.4f);

            // 絵のずらし量
            if (from.characterImage != null)
                from.characterImage.anchoredPosition = from.imageRestPos + new Vector2(fromImgShift * (1f - u), 0f);
            if (to.characterImage != null)
                to.characterImage.anchoredPosition = to.imageRestPos + new Vector2(toImgShift * u, 0f);
        }

        for (float t = 0f; t < switchDuration; t += Time.unscaledDeltaTime)
        {
            Step(ease.Evaluate(t / switchDuration));
            yield return null;
        }
        Step(1f);

        // 後始末：出ていった側は「選ばれていない側」の待機状態に戻す
        SetMask(from, 0f);
        from.mask.enabled = false;
        SetTextAlpha(from, 1f);
        from.detail.alpha = 0f;

        to.detail.interactable = true;
        to.detail.blocksRaycasts = true;

        current = to;
        ShowSwitchButton(to);
        busy = false;
    }

    private IEnumerator OpenRoutine(Side chosen)
    {
        busy = true;
        current = chosen;
        SetTitleButton(false);

        Side other = chosen == left ? right : left;
        float otherDir = other == left ? -1f : 1f;
        float chosenShift = chosen == right ? rightExpandedShiftX : leftExpandedShiftX;

        for (float t = 0f; t < expandDuration; t += Time.unscaledDeltaTime)
        {
            float k = ease.Evaluate(t / expandDuration);
            Apply(chosen, other, k, otherDir, chosenShift);
            yield return null;
        }
        Apply(chosen, other, 1f, otherDir, chosenShift);

        // フェードアウトが終わってから、選ばれなかった側のRectMask2Dを外す(戻るときに復活させる)
        other.mask.enabled = false;

        yield return Fade(chosen.detail, 1f, detailFadeDuration);
        chosen.detail.interactable = true;
        chosen.detail.blocksRaycasts = true;

        if (backButton != null) backButton.gameObject.SetActive(true);
        ShowSwitchButton(chosen);
        busy = false;
    }

    private IEnumerator CloseRoutine()
    {
        busy = true;
        Side chosen = current;
        Side other = chosen == left ? right : left;
        float otherDir = other == left ? -1f : 1f;
        float chosenShift = chosen == right ? rightExpandedShiftX : leftExpandedShiftX;

        chosen.detail.interactable = false;
        chosen.detail.blocksRaycasts = false;
        if (backButton != null) backButton.gameObject.SetActive(false);
        ShowSwitchButton(null);

        yield return Fade(chosen.detail, 0f, detailFadeDuration);

        // 反対側はまだ透明なので、ここでマスクを戻しても見た目は変わらない
        other.mask.enabled = true;

        for (float t = 0f; t < expandDuration; t += Time.unscaledDeltaTime)
        {
            float k = 1f - ease.Evaluate(t / expandDuration);   // 逆再生
            Apply(chosen, other, k, otherDir, chosenShift);
            yield return null;
        }
        Apply(chosen, other, 0f, otherDir, chosenShift);

        SetTitleButton(true);
        current = null;
        busy = false;
    }

    // k: 0 = 初期状態(半分表示) / 1 = 選んだ側が全表示
    private void Apply(Side chosen, Side other, float k, float otherDir, float chosenShift)
    {
        // 選んだ側：マスクを開く＋(必要なら)横ずれ。Rootの大きさは変えない
        SetMask(chosen, k);
        chosen.root.anchoredPosition = chosen.restPos + new Vector2(chosenShift * k, 0f);
        SetTextAlpha(chosen, 1f - k);

        // 絵だけ、Rootとは別にもう少し横へずらす
        if (chosen.characterImage != null)
        {
            float imageShift = chosen == right ? rightImageShiftX : leftImageShiftX;
            chosen.characterImage.anchoredPosition = chosen.imageRestPos + new Vector2(imageShift * k, 0f);
        }

        // 反対側：大きさはそのまま、位置だけ外へ動かして消す
        other.root.anchoredPosition = other.restPos + new Vector2(otherDir * exitSlideDistance * k, 0f);
        other.whole.alpha = 1f - k;
    }

    // open: 0 = 半分だけ見せる / 1 = 全部見せる
    // Rootの大きさには依存せず、「画面の左半分 / 右半分」を基準に見える範囲を決める。
    // Paddingはマイナスにすると外側へ広がるので、半分サイズのRootでもそのまま全画面まで開ける。
    private void SetMask(Side side, float open)
    {
        // 画面の左端・右端を、このRootのローカル座標に変換
        canvasRect.GetWorldCorners(corners);   // 0:左下 2:右上
        float canvasL = side.root.InverseTransformPoint(corners[0]).x;
        float canvasR = side.root.InverseTransformPoint(corners[2]).x;
        float mid = (canvasL + canvasR) * 0.5f;
        Rect r = side.root.rect;

        // Vector4(left, bottom, right, top)
        if (side == left)
        {
            // 左：左端?中央 → 左端?右端
            float visibleRight = Mathf.Lerp(mid, canvasR, open);
            side.mask.padding = new Vector4(0f, 0f, r.xMax - visibleRight, 0f);
        }
        else
        {
            // 右：中央?右端 → 左端?右端
            float visibleLeft = Mathf.Lerp(mid, canvasL, open);
            side.mask.padding = new Vector4(visibleLeft - r.xMin, 0f, 0f, 0f);
        }
    }

    private IEnumerator Fade(CanvasGroup group, float to, float time)
    {
        float from = group.alpha;
        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            group.alpha = Mathf.Lerp(from, to, t / time);
            yield return null;
        }
        group.alpha = to;
    }

    // ---------- 内部処理 ----------

    private void ResetImmediate()
    {
        StopAllCoroutines();
        busy = false;
        current = null;

        foreach (var side in new[] { left, right })
        {
            if (side.whole == null) Setup(side);   // Awake前に呼ばれた場合の保険

            side.root.anchoredPosition = side.restPos;
            if (side.characterImage != null)
                side.characterImage.anchoredPosition = side.imageRestPos;
            side.whole.alpha = 1f;
            side.mask.enabled = true;
            side.detail.alpha = 0f;
            side.detail.interactable = false;
            side.detail.blocksRaycasts = false;
            SetMask(side, 0f);
            SetTextAlpha(side, 1f);
            SetDim(side, 0f);
        }
        if (backButton != null) backButton.gameObject.SetActive(false);
        ShowSwitchButton(null);
        SetTitleButton(true);
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        if (c == null) c = go.AddComponent<T>();
        return c;
    }

    // Root 直下のテキストを集める(detail の中身は別でフェードするので除外)
    private static void CollectTexts(Side side)
    {
        var list = new List<Graphic>();
        foreach (var g in side.root.GetComponentsInChildren<Graphic>(true))
        {
            bool isText = g is Text || g is TMPro.TMP_Text;
            if (!isText) continue;
            if (side.detail != null && g.transform.IsChildOf(side.detail.transform)) continue;
            list.Add(g);
        }
        side.texts = list.ToArray();
        side.textAlphas = new float[side.texts.Length];
        for (int i = 0; i < side.texts.Length; i++)
            side.textAlphas[i] = side.texts[i].color.a;
    }

    private static void SetTextAlpha(Side side, float rate)
    {
        for (int i = 0; i < side.texts.Length; i++)
        {
            var c = side.texts[i].color;
            c.a = side.textAlphas[i] * rate;
            side.texts[i].color = c;
        }
    }
}