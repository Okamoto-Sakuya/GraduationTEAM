using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// CSVの指定に合わせて、キャラ画像A・Bを表示するクラス。
/// 画像は Resources/Portraits/ から "A_1" "B_1" のような名前で自動に読み込む。
/// 暗くする／明るくする変化、出現・消失の透明度、位置の移動は、すべて少しずつ滑らかに変わる。
/// </summary>
public class PortraitView : MonoBehaviour
{
    [Header("表示するImage")]
    [SerializeField] private Image imageA;
    [SerializeField] private Image imageB;

    [Header("画像の場所と名前")]
    [Tooltip("Resourcesフォルダの中のフォルダ名")]
    [SerializeField] private string folder = "Portraits";
    [SerializeField] private string prefixA = "A";
    [SerializeField] private string prefixB = "B";

    [Header("位置")]
    [SerializeField] private float leftX = -350f;
    [SerializeField] private float rightX = 350f;

    [Header("暗く表示するときの色")]
    [SerializeField] private Color darkColor = new Color(0.4f, 0.4f, 0.4f, 1f);

    [Header("暗くなる／明るくなる時間（秒）。0なら一瞬")]
    [SerializeField, Min(0f)] private float darkenTime = 0.3f;

    [Header("出現・消失の透明度フェード時間（秒）。0なら一瞬")]
    [SerializeField, Min(0f)] private float fadeTime = 0.3f;

    [Header("位置の移動時間（秒）。0なら一瞬")]
    [SerializeField, Min(0f)] private float moveTime = 0.3f;

    // 1枚ぶんの「今の目標」
    private class Slot
    {
        public Image img;
        public Color target = Color.white;   // 目標の色（RGB = 明るさ / A = 透明度）
        public float targetX;                // 目標の位置
    }

    private Slot slotA;
    private Slot slotB;
    private Slot SlotA => slotA ??= new Slot { img = imageA };
    private Slot SlotB => slotB ??= new Slot { img = imageB };

    // 読み込み済みの画像（同じ画像を何度も読まないための入れ物）
    private readonly Dictionary<string, Sprite> cache = new();

    // テスト用：実行中にInspectorの歯車メニュー（?）から呼べる
    [ContextMenu("テスト：A=1 B=1b")]
    private void TestDark()
    {
        Debug.Log("[Portrait] テスト開始");
        Apply(SlotA, prefixA, CharaImageSpec.Parse("1"), leftX);
        Apply(SlotB, prefixB, CharaImageSpec.Parse("1b"), rightX);
    }

    private void Update()
    {
        Step(SlotA);
        Step(SlotB);
    }

    /// <summary>
    /// 1つのセリフに合わせて、AとBの表示を更新する。
    /// </summary>
    public void Show(ScenarioData data)
    {
        CharaImageSpec a = data.ImageA;
        CharaImageSpec b = data.ImageB;

        // 片方だけ表示されるときは、そちらを中央（x=0）に寄せる
        float xA = (a.Visible && !b.Visible) ? 0f : leftX;
        float xB = (b.Visible && !a.Visible) ? 0f : rightX;

        Apply(SlotA, prefixA, a, xA);
        Apply(SlotB, prefixB, b, xB);
    }

    // 目標を決める（実際の色・位置の変化は Update の Step で少しずつ行う）
    private void Apply(Slot s, string prefix, CharaImageSpec spec, float x)
    {
        Image img = s.img;
        if (img == null) return;

        Sprite sprite = spec.Visible ? LoadSprite($"{prefix}_{spec.Number}") : null;

        // 表示しない／画像が見つからない → 透明にしてから非表示（Stepで）
        if (sprite == null)
        {
            s.target.a = 0f;
            return;
        }

        bool wasHidden = !img.gameObject.activeSelf;
        img.gameObject.SetActive(true);
        img.sprite = sprite;

        Color goal = spec.Dark ? darkColor : Color.white;
        goal.a = 1f;
        s.target = goal;
        s.targetX = x;

        // 出てくるときは、その位置・色で透明な状態から始める
        if (wasHidden)
        {
            Color c = goal;
            c.a = 0f;
            img.color = c;

            Vector2 pos = img.rectTransform.anchoredPosition;
            img.rectTransform.anchoredPosition = new Vector2(x, pos.y);
        }
    }

    // 毎フレーム、色・透明度・位置を目標へ近づける
    private void Step(Slot s)
    {
        Image img = s.img;
        if (img == null || !img.gameObject.activeSelf) return;

        float dt = Time.unscaledDeltaTime;

        // 明るさ（暗くする／明るくする）
        Color c = img.color;
        float darkStep = darkenTime > 0f ? dt / darkenTime : 1f;
        c.r = Mathf.MoveTowards(c.r, s.target.r, darkStep);
        c.g = Mathf.MoveTowards(c.g, s.target.g, darkStep);
        c.b = Mathf.MoveTowards(c.b, s.target.b, darkStep);

        // 透明度（出現・消失）
        float fadeStep = fadeTime > 0f ? dt / fadeTime : 1f;
        c.a = Mathf.MoveTowards(c.a, s.target.a, fadeStep);
        img.color = c;

        // 位置（片方だけになったとき中央へ寄るなど）
        RectTransform rt = img.rectTransform;
        Vector2 pos = rt.anchoredPosition;
        float maxDist = Mathf.Max(1f, Mathf.Abs(rightX - leftX) * 0.5f);
        float moveStep = moveTime > 0f ? maxDist / moveTime * dt : float.MaxValue;
        pos.x = Mathf.MoveTowards(pos.x, s.targetX, moveStep);
        rt.anchoredPosition = pos;

        // 完全に透明になったら非表示にする
        if (s.target.a <= 0f && c.a <= 0f)
            img.gameObject.SetActive(false);
    }

    // 名前から画像を読み込む（一度読んだものは使い回す）
    private Sprite LoadSprite(string spriteName)
    {
        if (cache.TryGetValue(spriteName, out Sprite cached))
            return cached;

        string path = $"{folder}/{spriteName}";
        Sprite sprite = Resources.Load<Sprite>(path);

        if (sprite == null)
            Debug.LogWarning($"画像が見つかりません: Resources/{path}");

        cache[spriteName] = sprite;
        return sprite;
    }
}