using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 画面遷移のフェード演出（暗転→切り替え→明転）。
/// プレハブを Resources/SceneFader に置くと、どのシーンから再生しても自動で生成される。
///
/// 使い方:
///   シーン移動:        SceneFader.LoadScene("CharacterSelect");
///   パネル切り替え等:  SceneFader.Transition(() => { /* 暗転中にやりたい処理 */ });
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class SceneFader : MonoBehaviour
{
    public static SceneFader Instance { get; private set; }

    /// <summary>フェード中かどうか（連打防止などに使える）</summary>
    public static bool IsFading => Instance != null && Instance.isFading;

    [Header("暗転にかける秒数")]
    [SerializeField] private float fadeOutTime = 0.5f;

    [Header("明転にかける秒数")]
    [SerializeField] private float fadeInTime = 0.5f;

    [Header("真っ暗な状態で待つ秒数")]
    [SerializeField] private float holdTime = 0.1f;

    private CanvasGroup group;
    private bool isFading;

    //==================================================
    // 自動生成（どのシーンから再生しても使えるようにする）
    //==================================================

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoCreate()
    {
        if (Instance != null) return;

        SceneFader prefab = Resources.Load<SceneFader>("SceneFader");
        if (prefab == null)
        {
            Debug.LogWarning(
                "SceneFader : Resources/SceneFader.prefab が見つかりません。" +
                "フェードなしで遷移します。"
            );
            return;
        }

        Instantiate(prefab);
    }

    private void Awake()
    {
        // 1個だけ残す
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        group = GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    //==================================================
    // 外から呼ぶ関数
    //==================================================

    /// <summary>フェードしながらシーンを移動する</summary>
    public static void LoadScene(string sceneName)
    {
        // プレハブが無い場合は普通に移動
        if (Instance == null)
        {
            SceneManager.LoadScene(sceneName);
            return;
        }

        if (Instance.isFading) return;
        Instance.StartCoroutine(Instance.LoadRoutine(sceneName));
    }

    /// <summary>暗転中に処理を実行する（同じシーン内のパネル切り替えなど）</summary>
    public static void Transition(Action onDark)
    {
        if (Instance == null)
        {
            onDark?.Invoke();
            return;
        }

        if (Instance.isFading) return;
        Instance.StartCoroutine(Instance.TransitionRoutine(onDark));
    }

    //==================================================
    // 演出の中身
    //==================================================

    private IEnumerator LoadRoutine(string sceneName)
    {
        isFading = true;
        group.blocksRaycasts = true;   // フェード中はボタンを押せなくする

        yield return FadeTo(1f, fadeOutTime);

        AsyncOperation op = SceneManager.LoadSceneAsync(sceneName);
        if (op != null)
            yield return op;

        yield return new WaitForSecondsRealtime(holdTime);

        yield return FadeTo(0f, fadeInTime);

        group.blocksRaycasts = false;
        isFading = false;
    }

    private IEnumerator TransitionRoutine(Action onDark)
    {
        isFading = true;
        group.blocksRaycasts = true;

        yield return FadeTo(1f, fadeOutTime);

        onDark?.Invoke();

        yield return new WaitForSecondsRealtime(holdTime);

        yield return FadeTo(0f, fadeInTime);

        group.blocksRaycasts = false;
        isFading = false;
    }

    private IEnumerator FadeTo(float target, float time)
    {
        float start = group.alpha;

        if (time <= 0f)
        {
            group.alpha = target;
            yield break;
        }

        float t = 0f;
        while (t < time)
        {
            t += Time.unscaledDeltaTime;   // timeScale=0 でも動く
            group.alpha = Mathf.Lerp(start, target, t / time);
            yield return null;
        }

        group.alpha = target;
    }
}