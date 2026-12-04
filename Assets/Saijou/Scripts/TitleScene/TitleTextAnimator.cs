using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// タイトルテキスト演出(TextMeshPro 用)
///   ・1文字ずつ、左から順にフェードイン
///   ・出るときは少し大きく&下にずれていて、ピントが合うように収まる
///   ・ライン(Image の Filled)が左から伸びる(任意)
/// TMP_Text と同じオブジェクトに付けるだけ。
[RequireComponent(typeof(TMP_Text))]
public class TitleTextAnimator : MonoBehaviour
{
    [Header("文字アニメ")]
    [SerializeField] float startDelay = 0.3f;      // 最初の文字が出るまで
    [SerializeField] float charInterval = 0.15f;   // 次の文字が出るまでの間隔
    [SerializeField] float charDuration = 0.45f;   // 1文字にかける秒数
    [SerializeField] float slideUp = 10f;          // 開始時の下方向のずれ(px)
    [SerializeField] float scaleFrom = 1.25f;      // 開始時の拡大率(ぼかしの代わり)

    [Header("ライン(任意)")]
    [Tooltip("Image Type = Filled / Fill Method = Horizontal / Origin = Left にしておく")]
    [SerializeField] Image[] lines;
    [SerializeField] float lineDelay = 0f;
    [SerializeField] float lineDuration = 0.6f;

    [Header("再生")]
    [SerializeField] bool playOnStart = true;
    public UnityEvent onFinished;

    TMP_Text tmp;
    Vector3[][] srcVerts;
    Color32[][] srcCols;

    void Awake()
    {
        tmp = GetComponent<TMP_Text>();
        tmp.alpha = 0f;                       // Play するまで見えないようにする
        foreach (var l in lines)
            if (l != null) l.fillAmount = 0f;
    }

    void Start()
    {
        if (playOnStart) Play();
    }

    public void Play()
    {
        StopAllCoroutines();
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        tmp.alpha = 1f;
        tmp.ForceMeshUpdate();
        CacheMesh();
        ApplyChars(0f);                       // 最初のフレームで見えてしまわないように

        var info = tmp.textInfo;
        float charsEnd = startDelay + charInterval * Mathf.Max(0, info.characterCount - 1) + charDuration;
        float linesEnd = lineDelay + lineDuration;
        float total = Mathf.Max(charsEnd, linesEnd);

        for (float t = 0f; t < total; t += Time.unscaledDeltaTime)
        {
            ApplyChars(t);
            ApplyLines(t);
            yield return null;
        }
        ApplyChars(total + 1f);
        ApplyLines(total + 1f);
        onFinished.Invoke();
    }

    // 元の頂点位置・頂点カラー(グラデーション含む)を保存
    void CacheMesh()
    {
        var info = tmp.textInfo;
        int n = info.meshInfo.Length;
        srcVerts = new Vector3[n][];
        srcCols = new Color32[n][];
        for (int i = 0; i < n; i++)
        {
            srcVerts[i] = (Vector3[])info.meshInfo[i].vertices.Clone();
            srcCols[i] = (Color32[])info.meshInfo[i].colors32.Clone();
        }
    }

    void ApplyChars(float t)
    {
        var info = tmp.textInfo;
        for (int i = 0; i < info.characterCount; i++)
        {
            var ci = info.characterInfo[i];
            if (!ci.isVisible) continue;

            float p = Mathf.Clamp01((t - startDelay - i * charInterval) / Mathf.Max(0.0001f, charDuration));
            float e = 1f - (1f - p) * (1f - p) * (1f - p);     // ease-out cubic

            int mi = ci.materialReferenceIndex;
            int vi = ci.vertexIndex;
            var src = srcVerts[mi];
            var dst = info.meshInfo[mi].vertices;
            var srcC = srcCols[mi];
            var dstC = info.meshInfo[mi].colors32;

            Vector3 center = (src[vi + 0] + src[vi + 2]) * 0.5f;
            float s = Mathf.Lerp(scaleFrom, 1f, e);
            Vector3 offset = new Vector3(0f, -slideUp * (1f - e), 0f);

            for (int j = 0; j < 4; j++)
            {
                dst[vi + j] = center + (src[vi + j] - center) * s + offset;

                Color32 c = srcC[vi + j];
                c.a = (byte)(c.a * e);
                dstC[vi + j] = c;
            }
        }
        tmp.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices | TMP_VertexDataUpdateFlags.Colors32);
    }

    void ApplyLines(float t)
    {
        float p = Mathf.Clamp01((t - lineDelay) / Mathf.Max(0.0001f, lineDuration));
        float e = 1f - (1f - p) * (1f - p) * (1f - p);
        foreach (var l in lines)
            if (l != null) l.fillAmount = e;
    }
}