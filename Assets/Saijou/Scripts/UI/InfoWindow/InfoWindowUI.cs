using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>情報ウィンドウ本体。ページ送り・画像・ボタン表示を担当</summary>
public class InfoWindowUI : MonoBehaviour
{
    [Header("ウィンドウ")]
    [SerializeField] GameObject root;          // ウィンドウ全体（表示/非表示を切り替える）

    [Header("表示要素")]
    [SerializeField] TMP_Text titleText;       // 情報名（見出し）
    [SerializeField] TMP_Text bodyText;        // 内容テキスト
    [SerializeField] Image image;              // 画像表示
    [SerializeField] TMP_Text pageCountText;   // 枚数表示（1 / 3）

    [Header("ボタン")]
    [SerializeField] Button prevButton;        // ←
    [SerializeField] Button nextButton;        // →
    [SerializeField] Button closeButton;       // 閉じる（ラストページのみ）

    [Header("画像の読み込み先 (Resources配下)")]
    [SerializeField] string imageFolder = "InfoImages";

    InfoEntry current;
    int index;
    Action onClosed;

    public bool IsOpen => root != null && root.activeSelf;

    void Awake()
    {
        prevButton.onClick.AddListener(() => Move(-1));
        nextButton.onClick.AddListener(() => Move(+1));
        closeButton.onClick.AddListener(Close);
        root.SetActive(false);
    }

    public void Open(InfoEntry entry, Action onClosedCallback = null)
    {
        if (entry == null || entry.pages.Count == 0) { onClosedCallback?.Invoke(); return; }

        current = entry;
        index = 0;
        onClosed = onClosedCallback;
        root.SetActive(true);
        Refresh();
    }

    public void Close()
    {
        root.SetActive(false);
        current = null;
        var cb = onClosed;
        onClosed = null;
        cb?.Invoke();
    }

    void Move(int dir)
    {
        if (current == null) return;
        index = Mathf.Clamp(index + dir, 0, current.pages.Count - 1);
        Refresh();
    }

    void Refresh()
    {
        var page = current.pages[index];
        int total = current.pages.Count;
        bool isFirst = index == 0;
        bool isLast = index == total - 1;

        titleText.text = page.title;
        bodyText.text = page.body;

        // 画像
        Sprite sprite = string.IsNullOrEmpty(page.imageName)
            ? null
            : Resources.Load<Sprite>($"{imageFolder}/{page.imageName}");
        if (!string.IsNullOrEmpty(page.imageName) && sprite == null)
            Debug.LogWarning($"[Info] 画像が見つかりません: Resources/{imageFolder}/{page.imageName}");
        image.sprite = sprite;
        image.preserveAspect = true;
        image.gameObject.SetActive(sprite != null);

        // 枚数表示（1ページだけなら非表示）
        pageCountText.gameObject.SetActive(total > 1);
        pageCountText.text = $"{index + 1} / {total}";

        // ボタン：←は最初以外、→は最後以外、閉じるは最後だけ
        prevButton.gameObject.SetActive(total > 1 && !isFirst);
        nextButton.gameObject.SetActive(!isLast);
        closeButton.gameObject.SetActive(isLast);
    }
}