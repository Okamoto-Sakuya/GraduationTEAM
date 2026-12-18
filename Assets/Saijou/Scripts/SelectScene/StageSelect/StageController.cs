using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// 1つのパネル(Mother/Daughter)ぶんの「4ステージ」の解放状態を管理する。
/// パネルごとに1つ付け、saveKey を別々にすると進行が独立する。
/// パネルが表示されるたびにセーブ済みの進行を読み込み、ボタンの表示/操作可否に反映する。
/// </summary>
public class StageController : MonoBehaviour
{
    [Header("ステージボタン（Stage1?4の順）")]
    [SerializeField] Button[] stageButtons = new Button[4];

    [Header("進行の保存")]
    [SerializeField] string saveKey = "Mother";   // パネルごとに別の名前にする（例: Mother / Daughter）

    [Header("未解放ステージの見せ方")]
    [SerializeField] bool hideLocked = false;     // ON：非表示 / OFF：グレーアウト（押せないだけ）

    [Header("リセットボタン（任意。空欄なら使わない）")]
    [SerializeField] Button resetButton;

    [Header("リセット前に確認ダイアログを出す")]
    [SerializeField] bool confirmBeforeReset = true;

    [Header("リセットキー（None なら使わない。エディタ／Development Build のみ有効）")]
    [SerializeField] KeyCode resetKey = KeyCode.R;

    [Header("イベント")]
    public UnityEvent onAllStagesCleared;         // 全クリア済みでパネルを開いた時 / 今全クリアした時

    // 以前のセーブデータを引き継ぐため、キー名は元のまま
    const string KeyPrefix = "FogStage.Unlocked.";

    int unlockedCount = 1; // 1?4 = 解放済みステージ数 / 5 = 全クリア

    /// <summary>解放済みのステージ数（1?4。全クリアなら5）</summary>
    public int UnlockedCount => unlockedCount;

    /// <summary>ステージn（1?4）が遊べるか</summary>
    public bool IsUnlocked(int stage) => stage <= unlockedCount;

    // ---------- ゲームシーン側から呼べる（このコンポーネントが無いシーンでもOK） ----------
    /// <summary>ステージをクリアしたと保存する。例: StageController.MarkCleared("Mother", 2);</summary>
    public static void MarkCleared(string key, int stage)
    {
        int next = Mathf.Clamp(stage, 1, 4) + 1;
        if (next > PlayerPrefs.GetInt(KeyPrefix + key, 1))
        {
            PlayerPrefs.SetInt(KeyPrefix + key, next);
            PlayerPrefs.Save();
        }
    }
    // -----------------------------------------------------------------------------------

    void OnEnable()
    {
        if (resetButton != null) resetButton.onClick.AddListener(OnClickReset);

        // パネルが開くたびに、セーブを読み直して反映する
        LoadProgress();
        RefreshButtons();
        if (unlockedCount >= 5) onAllStagesCleared?.Invoke();
    }

    void OnDisable()
    {
        if (resetButton != null) resetButton.onClick.RemoveListener(OnClickReset);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // 確認用：リセットキーで進行をリセット（確認ダイアログなし）
    void Update()
    {
        if (resetKey != KeyCode.None && Input.GetKeyDown(resetKey))
            ResetProgress();

#if UNITY_EDITOR
        // エディタ確認用：1キー=Stage1クリア / 2キー=Stage2クリア / 3キー=Stage3クリア
        if (Input.GetKeyDown(KeyCode.Alpha1)) OnStageCleared(1);
        if (Input.GetKeyDown(KeyCode.Alpha2)) OnStageCleared(2);
        if (Input.GetKeyDown(KeyCode.Alpha3)) OnStageCleared(3);
#endif
    }
#endif

    /// <summary>このパネルでステージnをクリアしたときに呼ぶ（1?4）。</summary>
    public void OnStageCleared(int stage)
    {
        MarkCleared(saveKey, stage);
        LoadProgress();
        RefreshButtons();
        if (unlockedCount >= 5) onAllStagesCleared?.Invoke();
    }

    void LoadProgress()
    {
        unlockedCount = Mathf.Clamp(PlayerPrefs.GetInt(KeyPrefix + saveKey, 1), 1, 5);
    }

    void RefreshButtons()
    {
        for (int i = 0; i < stageButtons.Length; i++)
        {
            if (stageButtons[i] == null) continue;

            bool unlocked = i < unlockedCount;

            if (hideLocked)
            {
                stageButtons[i].gameObject.SetActive(unlocked);
            }
            else
            {
                stageButtons[i].gameObject.SetActive(true);
                stageButtons[i].interactable = unlocked;
            }
        }
    }

    // リセットボタンが押されたとき（確認ダイアログがあれば「はい」でリセット）
    void OnClickReset()
    {
        if (confirmBeforeReset && ConfirmDialog.Instance != null)
        {
            ConfirmDialog.Instance.Show(
                "確認",
                "ステージの進行をリセットしますか？",
                "はい", "いいえ",
                onYes: ResetProgress);
        }
        else
        {
            ResetProgress();
        }
    }

    [ContextMenu("Reset Progress")]
    public void ResetProgress()
    {
        PlayerPrefs.DeleteKey(KeyPrefix + saveKey);
        PlayerPrefs.Save();
        if (!isActiveAndEnabled) return;
        unlockedCount = 1;          // 表示中なら、その場で反映する
        RefreshButtons();
    }
}