using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// CSVを読み込み、ゲーム側から呼ばれたタイミングで情報ウィンドウを出す。
/// 各シーンに InfoWindowSystem プレハブを1つ置いて使う。
///
/// 使い方（置き忘れても例外にならない static 版を推奨）:
///   InfoWindowManager.TryTrigger("GameStart");
///   InfoWindowManager.TryShow("tutorial_basic");
/// </summary>
public class InfoWindowManager : MonoBehaviour
{
    public static InfoWindowManager Instance { get; private set; }

    [SerializeField] TextAsset csv;
    [SerializeField] InfoWindowUI window;
    [Tooltip("表示中はゲームを一時停止する")]
    [SerializeField] bool pauseWhileOpen = true;

    const string SeenKeyPrefix = "InfoSeen_";

    Dictionary<string, InfoEntry> entries = new Dictionary<string, InfoEntry>();
    readonly Queue<InfoEntry> queue = new Queue<InfoEntry>();
    float prevTimeScale = 1f;
    bool paused;

    // ---------- 安全な呼び出し口（プレハブ置き忘れ対策） ----------

    public static bool TryTrigger(string triggerName)
    {
        if (Instance == null)
        {
            Debug.LogWarning($"[Info] このシーンに InfoWindowSystem プレハブがありません (Trigger: {triggerName})");
            return false;
        }
        Instance.Trigger(triggerName);
        return true;
    }

    public static bool TryShow(string id)
    {
        if (Instance == null)
        {
            Debug.LogWarning($"[Info] このシーンに InfoWindowSystem プレハブがありません (Show: {id})");
            return false;
        }
        Instance.Show(id);
        return true;
    }

    // ---------- ライフサイクル ----------

    void Awake()
    {
        // 同じシーンに2つ置かれた場合は後から来た方を無効化
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[Info] InfoWindowSystem が複数あります。重複分を破棄します。");
            Destroy(gameObject);
            return;
        }
        Instance = this;
        entries = InfoDatabase.Load(csv);
    }

    void OnDestroy()
    {
        if (Instance != this) return;
        // 表示中にシーン遷移しても一時停止が残らないようにする
        Release();
        Instance = null;
    }

    // ---------- 表示 ----------

    /// <summary>タイミング名に一致する情報を表示（既読のonce項目はスキップ）</summary>
    public void Trigger(string triggerName)
    {
        foreach (var e in entries.Values)
        {
            if (e.trigger != triggerName) continue;
            if (e.once && HasSeen(e.id)) continue;
            Enqueue(e);
        }
    }

    /// <summary>IDを指定して表示（既読でも表示する）</summary>
    public void Show(string id)
    {
        if (entries.TryGetValue(id, out var e)) Enqueue(e);
        else Debug.LogWarning($"[Info] ID '{id}' はCSVにありません");
    }

    public bool HasSeen(string id) => PlayerPrefs.GetInt(SeenKeyPrefix + id, 0) == 1;

    /// <summary>既読状態をリセット（デバッグ用）</summary>
    public void ResetSeen()
    {
        foreach (var id in entries.Keys) PlayerPrefs.DeleteKey(SeenKeyPrefix + id);
    }

    void Enqueue(InfoEntry e)
    {
        queue.Enqueue(e);
        if (!window.IsOpen) ShowNext();
    }

    void ShowNext()
    {
        if (queue.Count == 0) { Release(); return; }

        Pause();
        var e = queue.Dequeue();
        PlayerPrefs.SetInt(SeenKeyPrefix + e.id, 1);
        PlayerPrefs.Save();
        window.Open(e, ShowNext); // 閉じたら次の待機分を表示
    }

    void Pause()
    {
        if (!pauseWhileOpen || paused) return;
        prevTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        paused = true;
    }

    void Release()
    {
        if (!paused) return;
        Time.timeScale = prevTimeScale;
        paused = false;
    }
}