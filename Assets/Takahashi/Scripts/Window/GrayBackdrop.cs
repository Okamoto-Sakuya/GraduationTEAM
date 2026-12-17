using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 時間が止まっている間（情報ウィンドウ・一時停止メニューなど）、後ろの画面を白黒にする。
/// その瞬間の画面を撮って白黒にした絵を、ウィンドウのすぐ後ろに全画面で敷く。シェーダー不要。
///
///   GrayBackdrop.Show(ウィンドウの sortingOrder - 1, 撮り終わったら呼ぶ処理);
///   GrayBackdrop.Hide();
///
/// ※ 画面を撮るのはそのフレームの描画が終わったあと。ウィンドウはそれまで透明にしておく
///   （InfoWindow は onReady を待ってから表示を始める）。
/// </summary>
public class GrayBackdrop : MonoBehaviour
{
    public static float FadeSeconds = 0.3f;

    static GrayBackdrop instance;
    Canvas canvas;
    RawImage image;
    Texture2D tex;
    Coroutine co;
    int users;   // Show を呼んだ数（入れ子で開いても最後の Hide まで消さない）

    static GrayBackdrop Instance
    {
        get
        {
            if (instance == null)
            {
                var go = new GameObject("GrayBackdrop");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<GrayBackdrop>();
            }
            return instance;
        }
    }

    public static bool IsShown => instance != null && instance.users > 0;

    public static void Show(int sortingOrder, System.Action onReady = null)
    {
        var b = Instance;
        b.users++;
        if (b.users > 1) { onReady?.Invoke(); return; }   // すでに白黒
        if (b.co != null) b.StopCoroutine(b.co);
        b.co = b.StartCoroutine(b.ShowCo(sortingOrder, onReady));
    }

    public static void Hide()
    {
        if (instance == null || instance.users <= 0) return;
        instance.users--;
        if (instance.users > 0) return;
        if (instance.co != null) instance.StopCoroutine(instance.co);
        instance.co = instance.StartCoroutine(instance.HideCo());
    }

    IEnumerator ShowCo(int order, System.Action onReady)
    {
        yield return new WaitForEndOfFrame();   // timeScale = 0 でも進む
        var shot = ScreenCapture.CaptureScreenshotAsTexture();
        var px = shot.GetPixels32();
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            byte g = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8);   // 明るさ（0.30R + 0.59G + 0.11B）
            px[i] = new Color32(g, g, g, 255);
        }
        shot.SetPixels32(px);
        shot.Apply(false);
        if (tex != null) Destroy(tex);
        tex = shot;

        EnsureUI();
        canvas.sortingOrder = order;
        image.texture = tex;
        canvas.gameObject.SetActive(true);
        onReady?.Invoke();

        // 色のある絵から白黒へ、ふわっと変わる（下に元の画面が見えている状態から重ねていく）
        for (float t = 0; t < 1f; t += Time.unscaledDeltaTime / Mathf.Max(0.01f, FadeSeconds))
        {
            image.color = new Color(1, 1, 1, t);
            yield return null;
        }
        image.color = Color.white;
        co = null;
    }

    IEnumerator HideCo()
    {
        if (image != null && canvas.gameObject.activeSelf)
        {
            for (float t = 1f; t > 0f; t -= Time.unscaledDeltaTime / Mathf.Max(0.01f, FadeSeconds))
            {
                image.color = new Color(1, 1, 1, t);
                yield return null;
            }
            canvas.gameObject.SetActive(false);
        }
        if (tex != null) { Destroy(tex); tex = null; }
        co = null;
    }

    void EnsureUI()
    {
        if (canvas != null) return;
        var go = new GameObject("GrayBackdropCanvas", typeof(RectTransform), typeof(Canvas), typeof(RawImage));
        go.transform.SetParent(transform, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        image = go.GetComponent<RawImage>();
        image.raycastTarget = false;   // クリックは手前のウィンドウ側で止める
        image.color = new Color(1, 1, 1, 0);
    }
}
