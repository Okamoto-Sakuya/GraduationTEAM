#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
#define NEW_INPUT_ONLY
#endif
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.Playables;
using UnityEngine.Animations;
#if NEW_INPUT_ONLY
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// 「ラッシュ」モード。
/// 空の GameObject にアタッチして再生するだけで、Canvas 以下の画面一式をコードで構築します。
/// 非再生中もプレビュー画面を構築するので、ゲームビューで確認できます（シーンには保存されません）。
/// シーンビューでは円の中心・半径・回収点をハンドルでドラッグ編集できます（RushModeScreenInspector）。
///
/// ラッシュの流れ
///   制限時間（rushSeconds）のカウントダウンの間、造線を引きながら、基本線の端から次々にノードが流れてくる。
///   出現はステージ表のレベルごとに「間隔・速度倍率・使うグループ」が決まり、グループの中からランダムにノードを選ぶ（RushSpawner）。
///   レベルは経過時間で上がる。時間が 0 になったら新しいノードは出さず、流れているノードが回収されたらクリア。
///   全部位が欠損したらゲームオーバー。
///
/// 画面構成（1920×1080 基準）
///   中央   : 人体図（UI Image。centerSprite に画像を設定）
///   円     : 人体を囲む円。回収点 4 つはこの円の上
///   四肢   : 回収点（三角）＋体力ゲージ
///   線     : 基本線 6 本 ＋ プレイヤーが描く造線
///   上中央 : 造線の硬さ 1/2/3（ノードが通れる回数）
///   左上   : 残り時間＋状態表示
///   右上   : スコア
///   下     : 造線ゲージ
///
/// ノードは円の上では常に時計回りに進む
///   左中間 → 180° → 左腕 ／ 右中間 → 0° → 右足
///   左下の円弧（左足 → 180°）は左中間に合流、右上の円弧（右腕 → 0°）は右中間に合流
/// 欠損時
///   左腕欠損 → 上の円弧が完成し、左腕に届いたノードは頭上を回って右腕へ
///   右足欠損 → 下の円弧が完成し、右足に届いたノードは股下を回って左足へ
///   右腕欠損 → 右腕に届いたノードは円の右側を下って右足へ
///   左足欠損 → 左足に届いたノードは円の左側を上って左腕へ
///   流れ先も欠損していれば、さらに時計回りに次の部位へ
///   左足欠損 → 左中間の直線（②）が消える ／ 右足欠損 → 右中間の直線（⑤）が消える（中央の円の線 ⑦⑧ は残る）
/// ノードの種類（nodetype。RushNodeTypes）… 良性・悪性は base 列（1 良性 / 2 悪性）
///   1 通常 / 2 同時出現 / 3 迅速 / 4 重圧 / 5 停滞 / 6?9 帰属（左腕・右腕・左足・右足）/ 10 交錯 / 11 造線
/// ノードのステータス（ゲージ・レベル・スコア・ダメージ・SAN）は nodestatus_master（nodetype ごと。無い種類は id 1 の行）
/// プレイヤーのステータス（部位ごとの HP・SAN・造線ゲージ）は playerstatus_master
/// 出現ログ : 出たノードの種類・順番・位置・結果を Console と CSV（Excel 用）に出す（LogicSpawnLog）。「問題」列にはレベルが入る
/// リザルト : 取得スコア / スコアランク(S?D) / 取得ノード（良性・悪性 × Lv1?4）
/// 危険演出 : SAN が減るほど・部位が欠損するほど、画面の外周から内側へ赤くなる
///
/// 造線の操作（プレイ中いつでも）… 操作タイプは GameSettings.Operation
///   ドラッグ&ドロップ : 基本線の上で左ボタンを押す → ドラッグ → 別の基本線の上で離す
///   クリック          : 基本線の上でクリック → カーソルを動かす → 別の基本線の上でクリック（基本線以外をクリックで解除）
///   禁止ルール 1 基本線を跨ぐ / 2 中央の円の中を通る / 3 画面の端から始める / 4 造線を跨ぐ / 5 造線の端の禁止範囲から始める / 6 ゲージ不足
///   右クリック : 描画キャンセル / 造線の削除（ゲージ返却）
/// </summary>
[ExecuteAlways]
public class RushModeScreen : MonoBehaviour
{
    // ======================= Inspector =======================

    [Header("中央の人体図（UI Image）")]
    public Sprite centerSprite;                          // 中央に表示する人体図の画像。未設定なら仮の板＋文字を表示
    public Vector2 centerSize = new Vector2(820, 820);   // 人体図の表示サイズ（px。画面は 1920×1080 基準）
    public Vector2 centerOffset = new Vector2(0, 20);    // 画面中央からのずらし量（px。右・上が正）
    public bool preserveAspect = true;                   // true = 画像の縦横比を保って centerSize 内に収める

    [Header("人体を囲む円（シーンビューでドラッグ編集可）")]
    public Vector2 circleCenter = new Vector2(0, 20);    // 円の中心（centerOffset と揃えるのが基本）
    public float circleRadius = 285f;                    // 円の半径（px）。回収点（四肢の三角）はこの円の上に並ぶ
    [Range(0.1f, 89.9f)] public float armAngle = 36f;    // 右腕の角度（度。右=0、上が正）。左腕は左右反転した位置
    [Range(-89.9f, -0.1f)] public float legAngle = -67f; // 右足の角度（度。下がマイナス）。左足は左右反転した位置
    public int arcSegments = 96;                         // 円1周あたりの分割数（多いほど滑らか。円弧の当たり判定もこの細かさ）

    [Header("画像差し替え（空欄なら仮の図形のまま。画像は Texture Type を Sprite (2D and UI) に）")]
    public Sprite backgroundSprite;                      // 背景（画面全体 1920×1080 に引き伸ばし）
    public Color backgroundColor = Color.white;          // 背景画像にかける色（暗くしたいときは (0.5,0.5,0.5) など。白 = そのまま）
    public Sprite armSprite;                             // 腕の回収点（今は ▼）
    public Sprite legSprite;                             // 足の回収点（今は ▲）
    public Vector2 limbIconSize = new Vector2(78, 78);   // 回収点の画像サイズ（px）
    public Sprite limbGaugeSprite;                       // 回収点の白い枠＝体力（ダメージで上から減る）。空欄なら八角形の枠
    public Sprite limbSwirlSprite;                       // 回収点の真ん中の渦（回転する）。空欄なら仮の渦
    public float swirlSpeed = 40f;                       // 渦の回転速度（度/秒。マイナスで逆回転）
    public string[] limbLabelTexts = { "右腕", "左腕", "右脚", "左脚" };   // 縦書きの部位名（画面の 左上・右上・左下・右下 の順）
    public Vector2 limbLabelOffset = new Vector2(73f, 100f);               // 部位名の位置（回収点から x = 内側へ / y = 円の中心の高さへ）
    public Sprite hpBarFrameSprite;                      // 部位の体力ゲージの枠
    public Sprite hpBarFillSprite;                       // 部位の体力ゲージの中身（入れると緑→赤の色変化はしない）
    public Sprite nodeGoodSprite;                        // 良性ノード本体（今は青い丸）
    public Sprite nodeBadSprite;                         // 悪性ノード本体（今は赤い丸）
    public Sprite nodeRingSprite;                        // ノードの周りのゲージリング（良性/悪性の色が乗る）
    public float nodeSize = 60f;                         // ノードの大きさ（px）
    public Sprite[] hardnessSprites = new Sprite[3];     // 硬さ 1/2/3 ボタン（入れるとその丸の表示は消える。選択中以外は暗く表示）
    public Sprite executeSprite;                         // （ラッシュでは実行ボタンを出さないので未使用）
    public Sprite lineGaugeFrameSprite;                  // 造線ゲージの枠
    public Sprite lineGaugeFillSprite;                   // 造線ゲージの中身
    public Sprite dangerSprite;                          // 危険演出の赤枠（中心が透明・外周が不透明な白い画像。色は damageFlashColor・lostLimbColor が乗る）

    [Header("重なり順")]
    public bool nodesAboveLimbs = true;                  // true = ノードを四肢の絵より上に出す（欠損の暗がりは、ノードにはかからなくなる）。false = 従来（四肢が上で、暗がりがノードを隠す）

    [Header("四肢欠損の彼岸花演出（素材が無ければ従来どおり）")]
    public bool useBaseNoLimbs = false;                  // false = 「四肢なしの人体図（Base No Limbs Sprite）」と、手足の切り抜き・彼岸花を使わない（いったん外す。Live2D だけを出したいとき）。true = 従来どおり
    public bool useLimbBloom = true;                     // true = 欠損した部位の手足を消して彼岸花を咲かせる
    public string limbBloomResources = "Higanbana";      // 素材を置いた Resources 以下のフォルダ（Assets/Resources/Higanbana）
    public HiganbanaLimbs.Direction bloomDirection = HiganbanaLimbs.Direction.FromTip;   // FromTip = 指先・つま先から / FromRoot = 付け根から
    public Sprite baseNoLimbsSprite;                     // 四肢を消した人体図。空欄なら Resources の base_no_limbs
    public Sprite[] limbSprites = new Sprite[4];         // 手足の切り抜き（左腕・右腕・左足・右足 の順。画面上の左右）。空欄なら Resources の limb_*
    public Vector2[] bloomOffsets = new Vector2[4];      // 彼岸花（花・脈・火の粉）の出る位置のずらし量（px。左腕・右腕・左足・右足 の順。右・上が正）。手足の画像は動かさない
    public Vector2[] bloomScales = { Vector2.one, Vector2.one, Vector2.one, Vector2.one };   // 彼岸花の出る範囲の大きさ（倍率 x=横 y=縦。左腕・右腕・左足・右足 の順）。手足の絵の中心を基準に広がる。花・脈・火の粉の大きさも一緒に変わる
    public Vector2[] bloomScalePivots = { new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f) };   // 広げるときの基準点（手足の絵がある範囲の中での位置 0?1。(0.5,0.5)=手足の中心 / 付け根側にすると指先・つま先の方向へ伸びる）
    public float[] bloomRotations = new float[4];        // 彼岸花の出る範囲の向き（度。左腕・右腕・左足・右足 の順。プラス = 反時計回り）。基準点を中心に回る
    public Sprite flowerSheet;                           // 花の画像（flower_bloom_sheet.png をドラッグ）。空欄なら Resources の flower_bloom_sheet
    public HiganbanaLimbs.Settings bloomSettings = new HiganbanaLimbs.Settings();   // 咲く速さ・花の大きさ・密度・脈・火の粉

    /// <summary>ヒエラルキー上で変更した Image・表示状態の記録（1オブジェクト1件）</summary>
    [System.Serializable]
    public class HierarchyOverride
    {
        public string path;              // Canvas からのパス（同名が並ぶ場合は 名前#番号）
        public bool overrideSprite;
        public Sprite sprite;
        public bool overrideColor;
        public Color color = Color.white;
        public bool overrideActive;
        public bool active = true;
    }

    [Header("ヒエラルキーで変更した内容（非再生中の変更を自動記録。要素を消すと元に戻る）")]
    public List<HierarchyOverride> hierarchyOverrides = new List<HierarchyOverride>();

    [Header("ステージ")]
    [FormerlySerializedAs("clearStageNumber")]
    public int stageNumber = 1;                          // 何ステージ目か。ステージ表（rush_stage）の stage 列とクリア記録の両方に使う

    [Header("クリア記録（キャラセレクトに反映）")]
    public bool markClearedOnClear = true;               // true = ステージクリア時に FogStageController.MarkCleared を呼ぶ
    public string clearCharacter = "Daughter";           // どのキャラのステージか（FogStageController と同じ名前）

    [Header("デバッグ")]
    public bool debugKeys = true;                        // true = P キーで即ゲームオーバー / O キーで即クリア / M キーで全部位の HP を 1 に（リリース前に外す）

    [Header("出現ログ（出たノードの種類・順番・結果）")]
    public bool writeSpawnLog = true;                    // true = CSV（Excel 用）に書き出す。エディタはプロジェクト直下、ビルドは persistentDataPath の下
    public bool spawnLogToConsole = true;                // true = Unity の Console にも 1 体ずつ出す
    public string spawnLogFolder = "SpawnLogs";          // CSV を置くフォルダ名

    [Header("リザルト画面（クリア / ゲームオーバー）")]
    public ResultScreen resultScreen;                    // 空欄ならシーンから探し、無ければ自動で追加（イラスト等は ResultScreen 側で設定）

    [Header("フォント（未設定ならビルトインフォント）")]
    public Font uiFont;                                  // UI の文字に使うフォント。日本語が化ける場合はここに日本語フォントを設定

    [Header("ラッシュ（出現・レベル）")]
    public float rushSeconds = 140f;                     // 制限時間（秒）。左上の「残り」がこの値から減っていき、0 になると新しいノードは出さず、流れているノードが回収されたらクリア。ステージ 1 の全ノードを出し切るのに約 130 秒かかる
    public bool clearWhenNodesExhausted = true;          // true = CSV のノードを最後のレベルまで全部出し終えたら、新しいノードは出さず、流れているノードが回収されたらクリア。（時間切れ＝Rush Seconds が先に 0 になったときも、同じようにクリア）（false = 従来どおり、袋を詰め直して時間切れまで出し続ける）
    public float firstSpawnDelay = 1f;                   // 最初のノードが出るまでの秒数
    [Range(0f, 0.5f)] public float spawnJitter = 0.15f;  // 出現間隔のばらつき（±割合）
    public bool logGroupChange = true;                   // true = レベル（ノードグループ）が切り替わったとき・ノードが出るたびに Console へログを出す
    [Header("四肢が欠損したときのズーム演出（ゲームを止めて欠損した部位へ寄る）")]
    public bool limbLostZoom = true;                     // true = 部位が欠損したら、ゲームを一時停止してその場所にカメラが寄る
    public float limbLostZoomScale = 2.2f;               // 寄る倍率
    public float limbLostZoomInSeconds = 0.6f;           // ズームイン（寄る）にかける秒数
    public float limbLostHoldSeconds = 2f;               // 寄ったまま映しておく秒数（この間も彼岸花の演出は動く）
    public float limbLostZoomOutSeconds = 0.6f;          // ズームアウト（戻る）にかける秒数
    public float limbLostLastHoldSeconds = 2f;           // 最後の部位が欠損したとき、寄ったまま映しておく秒数（そのあとリザルトへ）

    public Color spawnLogColor = new Color(0.43f, 0.91f, 1f);   // [出現] ログの文字色（Console のリッチテキスト）
    public float levelTransitionSeconds = 3f;            // レベルが変わるとき、速度・出現間隔を一気に変えず、この秒数かけて変える（ステージ表に transition 列があればそちらを優先）
    public float defaultLevelSeconds = 12f;              // ステージ表に starttime が無いときの 1 レベルの長さ（秒）

    [Header("CSV（Resources → StreamingAssets → TextAsset → どれも無ければInspectorの値）")]
    public string commonCsvFolder = "MasterData/Main/Common";   // メイン共通の CSV（Resources 以下）。nodestatus / playerstatus / miscparams
    public string logicCsvFolder = "MasterData/Main/Rush";     // 旧形式の参照数値 CSV の置き場所（Resources 以下）
    public string rushCsvFolder = "MasterData/Main/Rush";       // ラッシュの CSV（Resources 以下）
    public bool useDebugCsv = false;                     // true = {名前}_debug があればそちらを優先（デバッグ用データ）
    public bool useStreamingAssets = true;               // true = Resources に無ければ StreamingAssets の CSV を読む（旧置き場所）
    public string paramsCsvName = "logic_params.csv";    // 参照数値の CSV ファイル名。読めた値は下の Inspector 値を上書き
    public string nodeTableCsvName = "node_table.csv";   // ノード表（スコア・ダメージ等の Lv 別テーブル）の CSV ファイル名
    public TextAsset paramsCsv;                          // 見つからないときに使う参照数値 CSV
    public TextAsset nodeTableCsv;                       // 見つからないときに使うノード表 CSV

    [Header("メイン共通のマスター CSV（commonCsvFolder）")]
    public string nodeStatusCsvName = "nodestatus_master_1114.csv";       // ノードの種類ごとのステータス（id = nodetype）
    public string playerStatusCsvName = "playerstatus_master_1114.csv";   // 部位ごとの HP・最大 SAN・造線ゲージ・1m の消費量
    public string miscParamsCsvName = "rush_miscparams_master_1114.csv";       // その他の数値（key, value）
    public TextAsset nodeStatusCsv;
    public TextAsset playerStatusCsv;
    public TextAsset miscParamsCsv;

    [Header("ラッシュのマスター CSV（rushCsvFolder。ファイル名は実際のものに合わせる）")]
    public string rushStageCsvName = "rush_stage_master_1127.csv";           // レベルごとの設定（stage, level, starttime, interval, speed, nodegroup）
    public string rushNodeGroupCsvName = "rush_nodegroup_{stage}_master_1127.csv";   // グループの中身（ステージごとのファイル。{stage} は stageNumber に置き換わる）
    public string rushSideCsvName = "rush_sidespawn_master_1114.csv";        // 左右の確率（count, same, opposite）
    public string rushLineCsvName = "rush_linespwan_master_1114.csv";        // 基本線の確率（count, sameline, differentline）
    public TextAsset rushStageCsv;
    public TextAsset rushNodeGroupCsv;
    public TextAsset rushSideCsv;
    public TextAsset rushLineCsv;

    [Header("参照数値：体力・SAN")]
    public float hpLeftArm = 25f;                        // 左腕の最大体力（playerstatus id1）。0 になるとその部位は欠損
    public float hpLeftLeg = 25f;                        // 左足の最大体力（playerstatus id2）
    public float hpRightArm = 25f;                       // 右腕の最大体力（playerstatus id3）
    public float hpRightLeg = 25f;                       // 右足の最大体力（playerstatus id4）
    public bool showHpGauge = false;                     // true = 回収点に体力ゲージを出す（確認用）
    public bool killMiddleOnLegLost = true;              // true = 足が欠損したら同じ側の中間の直線（左足 → ② / 右足 → ⑤）を消す
    public float maxSan = 40f;                           // 正気度の最大値。悪性ノード回収で減る（現状、0 になっても効果なし）

    [Header("参照数値：造線")]
    public float maxLineGauge = 1000f;                   // 造線ゲージの最大値（playerstatus id6。造線を引くと消費、消すと返却）
    public float armLostGaugePenalty = 500f;             // 腕が1本欠損するごとに造線ゲージの上限が減る量
    public float costPerMeter = 100f;                    // 造線 1m あたりのゲージ消費量（playerstatus id7）
    public float pixelsPerMeter = 100f;                  // 1m を何 px とみなすか（仮）。コスト = 長さ(px) ÷ これ × costPerMeter
    public enum VanishMode { Count, Seconds }            // 造線の消え方：Count = ノード通過回数 / Seconds = 経過秒数
    public VanishMode vanishMode = VanishMode.Seconds;   // ラッシュは秒数で消える（動画では 7 秒）
    public float vanishSeconds = 7f;                     // Seconds 時の造線の寿命（秒）
    public float warnBeforeSeconds = 2f;                 // Seconds 時、残りこの秒数以下で点滅（消滅準備）
    public int warnBeforeCount = 1;                      // Count 時、残り通過回数がこれ以下で点滅（消滅準備）
    public float blinkSpeed = 1.5f;                      // 消滅準備の点滅速度（往復/秒）
    [Range(0f, 1f)] public float vanishAlpha = 0.3f;     // 点滅の最低不透明度。消滅待ち（ノードが乗ったまま寿命切れ）の造線もこの濃さ

    [Header("参照数値：ノード・スコア")]
    // ↓ nodestatus_master が読めないときの値（読めたときは nodetype ごとの行を使う）
    public float nodeStartGauge = 100f;                  // ノード出現時のゲージの大きさ（良性 +100 / 悪性 ?100 で出る）
    public float gaugePerSecond = 10f;                   // ノードのゲージが 1 秒あたりに増減する量
    public int[] goodScore = { 1000, 1500, 2000, 3000 }; // 良性ノード回収時のスコア（Lv1?4）
    public int[] badScore = { 50, 200, 350, 500 };       // 悪性ノード回収時のスコア（Lv-1?-4）
    public float[] goodDamage = { 0, 0, 0, 0 };          // 良性ノード回収時のダメージ（Lv1?4）
    public float[] badDamage = { 5, 7, 10, 15 };         // 悪性ノード回収時に、その部位が受けるダメージ（Lv-1?-4）
    public float[] goodSan = { 0, 0, 0, 0 };             // 良性ノード回収時の SAN 減少量（Lv1?4）
    public float[] badSan = { 3, 5, 8, 10 };             // 悪性ノード回収時の SAN 減少量（Lv-1?-4）
    public int scoreDigits = 8;                          // スコアの表示桁数（ゼロ埋め）。この桁の最大値で頭打ち

    [Header("参照数値：特殊ノード（miscparams_master が届くまでの仮の値）")]
    public float fastSpeedRate = 2f;                     // type3 迅速：通常ノードに対する移動速度の倍率
    public int heavyMinHardness = 2;                     // type4 重圧：通れる造線の硬さ（残り通過回数）の下限
    public float heavyLifeDrainRate = 2f;                // type4 重圧（秒間消滅）：重圧ノードが乗っている造線の残り時間が減る速さの倍率（2 = 通常の 2 倍）
    public int heavyHardnessCost = 2;                    // type4 重圧：通ったときに減る硬さ
    public float stopAfterSeconds = 2f;                  // type5 停滞：移動開始から止まるまでの秒数
    public float stopSeconds = 2f;                       // type5 停滞：止まっている秒数（その間もゲージは進む）
    public Color stopTint = new Color(0.55f, 0.55f, 0.55f);   // type5 停滞：止まっている間のノードの色（灰色）
    public float limbMatchScoreRate = 1.5f;              // type6?9 帰属：良性を対応する部位に運んだときのスコア倍率
    public float limbMismatchSan = 5f;                   // type6?9 帰属：良性を違う部位に運んだときの SAN 減少量
    public float crossGauge = 100f;                      // type10 交錯：固定するゲージの大きさ（100 = Lv4 / Lv-4）
    public float crossHitRate = 0.8f;                    // type10 交錯：中心間の距離が nodeSize × これ以下で「交錯」とみなす
    public enum AngleBase { Line, Screen }
    public AngleBase addLineAngleBase = AngleBase.Line;  // type11 造線：角度の基準（Line = 基本線の向きから / Screen = 画面の右=0°・反時計回り）
    public float addLineAngleMin = 30f;                  // type11 造線：生成角度の下限（度）
    public float addLineAngleMax = 150f;                 // type11 造線：生成角度の上限（度）。Line のとき 90 = 基本線に直角
    public int addLineHardness = 1;                      // type11 造線：追加する造線の硬さ（通れる回数）
    public float addLineMaxLength = 600f;                // type11 造線：造線の最大長さ（px）。0 = 制限なし
    public float addLineEndMargin = 40f;                 // type11 造線：基本線の端からこの距離（px）以内には始点を置かない
    public int addLineTries = 50;                        // type11 造線：条件を満たす線が見つかるまでの抽選回数

    [Header("参照数値：スコアランク（リザルト。この点以上でそのランク、どれも満たさなければ D）")]
    public int rankScoreS = 60000;
    public int rankScoreA = 45000;
    public int rankScoreB = 30000;
    public int rankScoreC = 15000;

    [Header("ノード回収時の背景演出（成功 = 背景が明るくなる / 失敗 = 背景が赤くなる。今ある演出はそのまま）")]
    public bool collectBgEffect = true;                  // false = 背景演出を出さない
    public Color successBgColor = new Color(1f, 1f, 1f, 0.35f);   // 成功（良性ノードの回収）：背景に重ねる明るい色。α が最大の濃さ
    public Color[] failBgColors =                         // 失敗（悪性ノードの回収）：どの部位に当たったかで色分け（左腕・右腕・左足・右足 の順）。α が最大の濃さ
    {
        new Color(0.95f, 0.05f, 0.10f, 0.55f),   // 左腕：赤
        new Color(0.90f, 0.10f, 0.50f, 0.55f),   // 右腕：赤紫
        new Color(1.00f, 0.35f, 0.05f, 0.55f),   // 左足：橙
        new Color(0.55f, 0.05f, 0.35f, 0.60f),   // 右足：暗い紫
    };
    public CollectColorCircles circleGroup;             // 色を変える場所（空オブジェクトに CollectColorCircles をつけ、子に 2D の Circle を置く）。空欄ならシーンから自動で探す
    public bool collectBgOverlay = false;                // true = 画面全体に色の板を重ねて光らせる（旧方式。通常は false）
    public float collectFlashSeconds = 0.9f;             // 光り始めてから消えるまでの秒数
    [Range(0f, 0.9f)] public float collectFlashHold = 0.3f;   // 光り始めてから、この割合の間は一番濃いまま保つ（残りでなめらかに消える）
    public float collectFlashBoost = 1.8f;               // 色の濃さの倍率（上の色の A に掛かる。1 を超えても最大は不透明。光が弱く見えるときに上げる）
    [Range(0.05f, 1f)] public float circleSoftness = 0.7f;   // Circle の縁のぼかし幅（Circle の半径に対する割合。大きいほど縁がなくなり、丸く見えない）
    public float circleGlowGain = 2f;                    // 光るときの明るさ（背景の絵の色にこの倍率を掛ける。大きいほど強く光る）
    [Range(0f, 1f)] public float circleBrightLow = 0.08f;    // 背景の明るさがこれ以下の所（暗い所）は光らない
    [Range(0f, 1f)] public float circleBrightHigh = 0.45f;   // 背景の明るさがこれ以上の所（花など）は、しっかり光る（間はなめらか）
    public bool circleAlwaysShow = false;                // 確認用：true = Circle の範囲を、光っていないときも薄い赤で出しておく（位置・大きさの確認に）

    [Header("四肢がノードを受けたときの演出（良性 = 青白い光と波紋 / 悪性 = 暗い赤の波紋・ダメージの文字・血の花びら・画面のノイズ）")]
    public bool limbHitEffect = true;                    // false = 四肢での演出を出さない
    public Color goodHitColor = new Color(0.72f, 0.9f, 1f, 1f);        // 良性：光と波紋の色
    public float goodGlowSeconds = 0.5f;                 // 良性：光が消えるまでの秒数
    public float goodRingSeconds = 0.9f;                 // 良性：波紋が広がって消えるまでの秒数
    [Range(0.5f, 20f)] public float goodRingThickness = 2.4f;   // 良性：輪の線の太さ（大きいほど太い。輪の画像 512px 基準）
    public int goodRingLines = 2;                      // 良性：輪の数（動画は 1 本。2 以上で少しずつ遅れて重なる）
    public float goodRingScale = 2.6f;                   // 良性：波紋が広がる大きさ（回収点の大きさの倍率）
    public Color badHitColor = new Color(0.62f, 0.03f, 0.07f, 1f);     // 悪性：波紋・文字・花びらの色（暗い赤）
    public float badRingSeconds = 1.1f;                  // 悪性：波紋が広がって消えるまでの秒数
    public float badRingScale = 3.2f;                    // 悪性：波紋が広がる大きさ（回収点の大きさの倍率）
    public float badGlowSeconds = 0.5f;                  // 悪性：中心の光が消えるまでの秒数（良性と同じ動き）
    public int badRingLines = 2;                         // 悪性：輪の数（良性と同じ。少しずつ遅れて重なって広がる）
    public bool badRingEnabled = true;                   // 悪性：輪（円）を出す（オフにすると、輪なし）
    public bool badRingPlain = true;                     // 悪性：輪を動画のような細い普通の円にする（オフにすると、下の点線／心電図／ギザギザの輪）
    [Range(0.5f, 12f)] public float badRingLineWidth = 1.6f;   // 悪性：普通の輪の線の太さ（大きいほど太い。輪の画像 512px 基準）
    public int badRingCount = 1;                         // 悪性：普通の輪の数（動画は 1 本）
    public bool showDamageText = true;                   // 悪性：「左腕 -7」のようなダメージの文字を出す
    public int damageTextSize = 34;                      // 悪性：ダメージの文字の大きさ
    public float damageTextSeconds = 1.5f;               // 悪性：ダメージの文字が出ている秒数（最後の 4 割でなめらかに消える）
    public Color petalColor = new Color(0.85f, 0.04f, 0.10f, 1f);   // 悪性：花びらの色（明るい赤。ばらつきがつく）
    [Range(0f, 1f)] public float petalColorJitter = 0.35f;          // 悪性：花びらの色のばらつき（明るさ）                   // 悪性：暗い赤の波紋（円）を出す（false = 花びらだけ）
    [Range(1f, 30f)] public float badRingThickness = 5f;   // 悪性：ギザギザの輪の線の太さ（大きいほど太い。輪の画像 256px 基準）
    public bool badRingNoise = true;                     // 悪性：波紋をギザギザにする（トゲトゲの縁が、細かくチラついて、ミスしたことが分かる）
    [Range(0f, 1f)] public float badRingIrregularity = 0.85f;   // 悪性：ギザギザの不規則さ（0 = 同じ形の山が均等に並ぶ / 1 = 山の幅・高さ・向きがバラバラで、ところどころ長いトゲや平らな所が出る）
    public bool badRingDots = true;                      // 悪性：輪を「小さな赤い点がまばらに並んだ線」にする（点の大きさ・間隔はバラバラ）。オフにすると、下の心電図／ギザギザ
    [Range(0.5f, 12f)] public float badDotSize = 2.6f;   // 悪性：点の大きさ（小さいほど細い線に見える。輪の画像 256px 基準）
    [Range(0f, 1f)] public float badDotSizeJitter = 0.6f;    // 悪性：点の大きさのばらつき（0 = 全部同じ大きさ）
    public int badDotCount = 70;                         // 悪性：点の数（輪 1 周あたり）
    [Range(0f, 1f)] public float badDotGap = 0.35f;      // 悪性：点が抜ける割合（大きいほど、まばらで途切れる）
    [Range(0f, 0.2f)] public float badDotScatter = 0.035f;   // 悪性：点が輪からはみ出してばらける大きさ（輪の半径に対する割合）
    public bool badRingEcg = true;                       // 悪性：輪を心電図のようにする（ふだんは平らな円で、ところどころ鋭い波が出る。false = ギザギザ）
    public int badRingEcgBeats = 4;                      // 悪性：心電図の波が出る数（輪 1 周あたり）
    [Header("　心電図の細かい設定（Bad Ring Ecg がオンのとき）")]
    public float badEcgR = 1f;                           // R 波（一番高い鋭い山）の高さ。マイナスで内向き。Bad Ring Teeth Height が 1 のときの高さ
    public float badEcgS = -0.5f;                        // S 波（R の直後の深い谷）。マイナスで内向き
    public float badEcgQ = -0.22f;                       // Q 波（R の直前の小さな谷）
    public float badEcgP = 0.14f;                        // P 波（R の前のゆるい小山）
    public float badEcgT = 0.26f;                        // T 波（R の後のゆるい山）
    [Range(0.1f, 1f)] public float badEcgBeatWidth = 0.8f;   // 1 拍の幅（小さいほど鋭く細い。大きいほど、波が広がってゆるやか）
    [Range(0.3f, 0.95f)] public float badEcgBaseline = 0.74f;   // 平らな部分の円の大きさ（大きいと、外向きの山が輪の外にはみ出しやすい）
    [Range(0f, 1f)] public float badEcgPosJitter = 0.7f;      // 波の位置のばらつき（0 = 等間隔）
    [Range(0f, 1f)] public float badEcgHeightJitter = 0.7f;   // 波の高さのばらつき（0 = 全部同じ高さ）
    [Range(0f, 1f)] public float badEcgFineNoise = 0f;        // 平らな部分の細かいゆれ（0 = 完全に平ら）
    public int badRingTeeth = 40;                        // 悪性：ギザギザの山の数（多いほど細かい）
    [Range(0.01f, 0.3f)] public float badRingTeethHeight = 0.12f;   // 悪性：ギザギザの高さ（輪の半径に対する割合。大きいほど、トゲが長い）
    public float badRingNoiseInterval = 0.06f;           // 悪性：ギザギザの形が切り替わる間隔（秒。小さいほど激しくチラつく）
    public int petalCount = 16;                          // 悪性：飛び散る血の花びらの数（0 で出さない）
    public float petalSize = 1f;                         // 悪性：花びらの大きさの倍率（1 = 標準。2 で 2 倍）
    public float petalSeconds = 1.3f;                    // 悪性：花びらが飛んで消えるまでの秒数
    [Range(0f, 0.95f)] public float petalFadeStart = 0.35f;   // 悪性：花びらが飛び始めてから、この割合を過ぎたら、なめらかに薄くなり始める
    public bool petalFall = true;                        // 悪性：花びらを消さずに、ひらひら画面の下まで落とす（false = 従来どおり、その場で薄くなって消える）
    public float petalGravity = 420f;                    // 悪性：落ちる強さ（px/秒?）
    public float petalFallSpeed = 380f;                  // 悪性：落ちる速さの上限（px/秒。小さいほど、ゆっくりひらひら落ちる）
    public float petalSway = 160f;                       // 悪性：左右にゆれる強さ（0 = まっすぐ落ちる）
    public float petalFallMaxSeconds = 8f;               // 悪性：落ちきらなくても、この秒数で片づける
    public float petalSpeed = 260f;                      // 悪性：花びらが飛び出す速さ（px/秒）
    public bool hitGlitch = true;                        // 悪性：回収した瞬間、画面の文字が化け、四肢の近くにノイズが走る
    public float hitGlitchSeconds = 0.35f;               // 上のノイズが続く秒数
    [Range(0f, 1f)] public float hitGlitchStrength = 0.6f;   // 上のノイズの強さ（文字の化け方・ノイズの本数）

    [Header("SAN 値のノイズ（SAN が減るほど、文字化け・顔のノイズが多く強くなる）")]
    public bool sanNoise = true;                         // false = ノイズなし
    [Range(0f, 1f)] public float sanNoiseStartRatio = 0.7f;   // SAN がこの割合を下回るとノイズが出始める（1 = 最大 SAN から。0 = ノイズなし）
    public float sanNoiseMinPerSecond = 0.3f;            // ノイズが出始めたとき、1 秒あたりに起きる回数
    public float sanNoiseMaxPerSecond = 4f;              // SAN が 0 のときの、1 秒あたりに起きる回数
    public float sanNoiseMinSeconds = 0.06f;             // 1 回のノイズの長さ（最短・SAN が高いとき）
    public float sanNoiseMaxSeconds = 0.30f;             // 1 回のノイズの長さ（最長・SAN が低いとき）
    [Range(0f, 1f)] public float garbleMinRate = 0.15f;  // 文字化けする文字の割合（ノイズが弱いとき）
    [Range(0f, 1f)] public float garbleMaxRate = 0.75f;  // 文字化けする文字の割合（ノイズが強いとき）
    public string garbleChars = "縺繧繝ｮ蜿荳蛻譁蟄怜喧縺ｾ繧ｹ■□▲▽◆◇＃＠※￥％＆";   // 化けた文字に使う文字
    public Vector2 faceNoiseOffset = new Vector2(0f, 200f);   // 顔のノイズの位置（人体図の中心から px。右・上が正）
    public Vector2 faceNoiseSize = new Vector2(200f, 150f);   // 顔のノイズの範囲の大きさ（px）
    public int faceNoiseMaxBars = 10;                    // 顔に出るノイズの帯の最大数（SAN が低いほど増える）
    [Range(0f, 1f)] public float faceNoiseAlpha = 0.6f;  // 顔のノイズの濃さ

    [Header("危険演出（ダメージで一瞬赤く／欠損すると外周から中心へ徐々に赤くなる）")]
    public Color damageFlashColor = new Color(0.85f, 0f, 0f, 0.85f);   // ダメージを受けたときの一瞬の色。α が最大時の濃さ
    public Color lostLimbColor = new Color(0.02f, 0f, 0.01f, 0.95f);   // 欠損で中心へ向かって暗くなる色（黒に近い色）。α が最大時の濃さ
    [Range(0f, 1f)] public float lostLimbDanger = 0.25f;       // 部位が1か所欠損するごとに加算される赤さ（徐々に増えて残る。最大1）
    [Range(0f, 1f)] public float damageFlash = 0.35f;          // ダメージを受けた瞬間だけ強まる赤さ（すぐ引く。欠損時はこの2倍）
    public bool lostLimbRed = true;                            // false = 欠損しても画面は赤くならない（ダメージの一瞬の赤だけ）
    public bool damageFlashRed = true;                         // false = ダメージを受けても画面は赤くならない
    public float lostRedSeconds = 10f;                         // 欠損 1 か所ぶんの暗がりが広がりきるまでの秒数（大きいほど徐々に）
    public bool syncFlashWithCollect = true;                   // true = ダメージの赤を、ノード回収時の背景演出と同じタイミング・同じ長さ・同じ消え方にする（長さは Collect Flash Seconds / Hold）
    public float flashSeconds = 0.5f;                          // 上が false のときだけ：ダメージの赤さが引くまでの秒数
    [Range(0f, 1f)] public float lostCenterDarkness = 0.6f;    // 欠損がすべて進んだとき、暗がりがどこまで中心に迫るか（0 = 画面の端のあたりまで / 1 = 中心のごく手前まで）
    [Range(0.05f, 2f)] public float lostEdgeSoftness = 1f;      // 暗がりの縁の「薄く透ける部分」の幅（大きいほど、暗い所から透明な所まで長くなだらかに変わる）
    [Range(1f, 4f)] public float dangerStartScale = 2.2f;      // 赤さ0のときの赤枠の大きさ（画面比）
    [Range(0f, 1f)] public float previewDanger = 0f;           // 非再生中のプレビュー用。見た目の確認・調整に使う

    // 設定の版。古い版のまま保存されていたら、新仕様で変わった値を一度だけ直す
    [SerializeField, HideInInspector] int settingsVersion = 0;
    const int CurrentSettingsVersion = 1;

    /// <summary>11/12 仕様：造線ゲージ 2000→1000、悪性スコアの向き、足欠損で中間線を消す</summary>
    void MigrateSettings()
    {
        if (settingsVersion >= CurrentSettingsVersion) return;
        if (Mathf.Approximately(maxLineGauge, 2000f)) maxLineGauge = 1000f;
        if (badScore != null && badScore.Length == 4 && badScore[0] == 500 && badScore[3] == 50) badScore = new[] { 50, 200, 350, 500 };
        if (goodDamage == null || goodDamage.Length < 4) goodDamage = new float[4];
        if (goodSan == null || goodSan.Length < 4) goodSan = new float[4];
        killMiddleOnLegLost = true;
        settingsVersion = CurrentSettingsVersion;
        Debug.Log("[RushMode] 設定を 11/12 仕様に更新しました（造線ゲージ最大 1000 / 悪性スコア lv-1→-4 = 50→500 / 足欠損で中間線を消す）");
#if UNITY_EDITOR
        if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    [Header("造線の操作")]
    [Header("Live2D（真ん中の女の子の代わりに表示。Live2D 側の設定は何も変えない）")]
    public GameObject live2dModel;                       // ヒエラルキーの Live2D をドラッグ。専用カメラで写した映像を、女の子の絵の位置に貼る
    public float live2dPadding = 1.05f;                  // 写す範囲の余白（1 = モデルぴったり。大きいほど小さく写る）
    public float live2dViewZoom = 1f;                    // 写す大きさ（大きいほど大きく写る）
    public Vector2 live2dViewOffset = Vector2.zero;      // 写す位置のずれ（Live2D 側の座標。右・上が正。顔や足が切れるときに）
    public bool live2dInFront = true;                    // true = Live2D を、人体図（とその子の切り抜き・彼岸花）より前に出す。顔のノイズ・線・ノードは、Live2D より前のまま
    public float live2dWaitSeconds = 3f;                 // 再生してから、Live2D が写るのを待つ秒数。この間に写らなければ、元の女の子の絵のままにする（ビルドで Live2D の形が組み上がるのが遅いときのため）
    public float live2dTextureScale = 1.5f;              // 画質（表示サイズに対する倍率。上げるほどきれい・重い）
    [Header("Live2D のダメージアニメーション（ダメージを受けたら、この Animation Clip を重ねて再生する）")]
    public AnimationClip live2dDamageClip;               // ダメージを受けたときに再生する Animation Clip（共通。下の部位ごとのクリップが空欄の部位は、これを使う。全部空欄なら何も起きない）。Live2D の Animator が動かしているものと同じ Cubism のパラメータを動かすクリップ
    public AnimationClip live2dDamageClipLeftArm;        // 左腕がダメージを受けたときのクリップ（空欄なら共通のクリップ）
    public AnimationClip live2dDamageClipRightArm;       // 右腕がダメージを受けたときのクリップ
    public AnimationClip live2dDamageClipLeftLeg;        // 左足がダメージを受けたときのクリップ
    public AnimationClip live2dDamageClipRightLeg;       // 右足がダメージを受けたときのクリップ
    public float live2dDamageSpeed = 1f;                 // 再生速度（1 = そのまま。2 で 2 倍速）
    public float live2dDamageFadeIn = 0.05f;             // 通常の動きからクリップの動きへ切り替える秒数（短いほど、すぐ反応する）
    public float live2dDamageFadeOut = 0.2f;             // クリップの最後で、通常の動きへ戻る秒数


    public float gaugeDrainSeconds = 0.6f;               // 造線を確定してゲージが減るとき・線を消してゲージが戻るとき、ぐいーんと動ききるまでの秒数（0 = 即座に変わる）
    public float gaugePreviewBlinkSpeed = 2f;            // 造線ゲージの「これから減る分」が白?黒に変わる速さ（往復/秒）
    public float snapRadiusScale = 2f;                   // 基本線をクリックできる距離・終点判定の距離に掛ける倍率（大きいほど線にぴったり合わせなくても引ける）
    public float snapRadius = 22f;                       // 基本線をクリックできる距離（px）。終点判定の伸ばし分にも使用
    public float forbiddenRadius = 45f;                  // 既存の造線の両端からこの距離（px）以内では新しい造線を始められない
    public float minLineLength = 30f;                    // 造線の最短長（px）。これより短いと確定できない
    public enum EndPointMode { OnCursor, Extend }
    public EndPointMode endPointMode = EndPointMode.OnCursor;   // 終点：OnCursor = カーソルの下の基本線 / Extend = 始点から伸ばして最初に触れた基本線
    public bool forbidCenter = true;                     // ルール2：中央の円の中を通る造線は置けない
    [Range(0.5f, 1f)] public float centerForbiddenRate = 0.98f;   // ルール2：禁止範囲の半径（円の半径 × これ）
    public Color unplaceableColor = new Color(0.55f, 0.55f, 0.55f);   // 置けないときの点線の色（灰色）
    public Color violationColor = new Color(1f, 0.2f, 0.2f);          // 禁止ルールに触れた所を点滅させる色
    public float violationBlinkSpeed = 4f;               // 禁止ルールの点滅の速さ（往復/秒）
    [Range(0f, 1f)] public float centerZoneAlpha = 0.42f; // ルール2：女の子の後ろに出す赤い丸の濃さ
    public Color centerZoneColor = new Color(0.59f, 0.03f, 0.06f);   // ルール2：赤い丸の色
    public float centerBlinkSpeed = 2.5f;                // ルール2：赤い丸の点滅の速さ（回/秒）
    public float startEdgeMargin = 60f;                  // ルール3：画面の端からこの幅（px）は始点を置けない（赤枠）
    public float edgeFrameSeconds = 0.8f;                // ルール3：赤枠を出しておく秒数
    public float crossMarkSize = 40f;                    // 置けないときにカーソルに出す ? の大きさ（px）

    [Header("ノード移動")]
    public float nodeSpeed = 160f;                       // ノードの基本移動速度（px/秒）。レベルごとの倍率（ステージ表の speed）が掛かる

    // ======================= 公開状態 =======================

    public enum Phase { Preview, Route, Execute, Clear, GameOver }   // ラッシュでは Route = プレイ中、Execute = 時間切れ後の回収待ち
    public Phase CurrentPhase { get; private set; }
    public int SelectedHardness { get; private set; } = 1;
    public int Score { get; private set; }

    /// <summary>画面のルート（エディタのハンドルが座標変換に使用）</summary>
    public RectTransform CanvasRoot => root;

    // ======================= 内部データ =======================

    class Limb
    {
        public string name;
        public string label;         // 表示名（左腕など）
        public Vector2 pos;
        public bool isArm;
        public float hp;
        public bool lost;
        public float maxHp;          // この部位の最大体力（playerstatus）
        public RectTransform root;
        public Image hpFill;
        public Image gauge;          // 回収点の白い枠（体力で欠ける）
        public RectTransform swirl;  // 回収点の真ん中の渦（回転）
        public BasicLine overflow;   // 欠損後、ここに届いたノードが流れる先（円弧）
        public Image limbImage;      // 彼岸花演出：人体図に重ねた手足の切り抜き
        public RectTransform bloomLayer;   // 彼岸花演出：花・脈・火の粉の入れ物
    }

    class BasicLine
    {
        public string name;
        public Limb target;
        public bool alive = true;
        public bool fading;             // 消える基本線だが、造線を渡っているノードがここへ向かっているので、薄く残している状態
        public bool spawnable = true;   // false = ノードの出現元にしない（円弧用）
        public BasicLine next;          // 終点まで来たら合流する線（null なら回収点）
        public float nextDist;          // 合流先の線上の位置
        public readonly List<Vector2> pts = new List<Vector2>();
        public readonly List<float> cum = new List<float>();
        public readonly List<Graphic> visuals = new List<Graphic>();
        public float length;

        public void Bake()
        {
            cum.Clear(); cum.Add(0f); length = 0f;
            for (int i = 1; i < pts.Count; i++) { length += Vector2.Distance(pts[i - 1], pts[i]); cum.Add(length); }
        }

        public Vector2 Sample(float d)
        {
            d = Mathf.Clamp(d, 0f, length);
            for (int i = 1; i < pts.Count; i++)
            {
                if (d <= cum[i])
                {
                    float seg = cum[i] - cum[i - 1];
                    return Vector2.Lerp(pts[i - 1], pts[i], seg > 0.0001f ? (d - cum[i - 1]) / seg : 0f);
                }
            }
            return pts[pts.Count - 1];
        }

        /// <summary>点 p に最も近い線上の点と、その点の始点からの距離</summary>
        public float Closest(Vector2 p, out Vector2 point, out float along)
        {
            float best = float.MaxValue; point = pts[0]; along = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                Vector2 a = pts[i - 1], b = pts[i], ab = b - a;
                float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                Vector2 q = a + ab * t;
                float d = Vector2.Distance(p, q);
                if (d < best) { best = d; point = q; along = cum[i - 1] + ab.magnitude * t; }
            }
            return best;
        }
    }

    enum DrawnState { Solid, Warning, VanishPending }

    class DrawnLine
    {
        public Vector2 a, b;
        public BasicLine lineA, lineB;
        public float distA, distB, length, cost;
        public int remaining;
        public float lifeLeft;
        public DrawnState state;
        public int occupants;
        public int heavyOccupants;   // 上に乗っている重圧ノードの数（秒間消滅では、乗っている間は消滅が速くなる）
        public RectTransform root;
        public Image body;
        public Text label;
        public GameObject forbiddenGroup;
        public bool auto;     // true = 造線ノードが引いた造線（右クリックで消せない・色が違う）
        public readonly List<Image> forbiddenImages = new List<Image>();   // 開始禁止範囲の円（ルール5の点滅用）
        public readonly List<Color> forbiddenColors = new List<Color>();
    }

    struct ProblemNode
    {
        public int line; public RushModeNode.Kind kind; public float gauge; public float time; public int order;
        public int type;      // nodetype（1?11。RushNodeTypes）
        public string limb;   // 帰属ノードの対応部位（Limb.name）
    }

    // nodetype
    const int TypeFast = RushNodeTypes.Fast, TypeHeavy = RushNodeTypes.Heavy, TypeStop = RushNodeTypes.Stop,
              TypeCross = RushNodeTypes.Cross, TypeAddLine = RushNodeTypes.AddLine;
    static bool IsLimbType(int t) => RushNodeTypes.IsLimb(t);

    Dictionary<int, RushNodeStatus> nodeStatus;   // nodestatus_master（id = nodetype）
    RushNodeStatus fallbackStatus;                // nodestatus_master が無いとき（Inspector の値）

    bool freeze;                              // true = ゲーム進行を止めている（欠損ズーム演出中）
    bool zoomRunning;
    readonly List<Limb> zoomQueue = new List<Limb>();   // ズーム待ちの部位（同じタイミングで欠損したら右側から）
    bool gameOverPending;                     // 最後の部位が欠損：ズーム演出のあとでゲームオーバーにする
    RushSpawner rushSpawner;                  // ラッシュの出現抽選（CSV のグループから）
    RushSpawner.LevelDef currentLevel;        // 今のレベル
    float transFromSpeed = 1f, transFromInterval = 6f, transStart = -999f, transLength;   // レベル遷移中の補間用
    float EffectiveInterval => currentLevel == null ? 6f : Mathf.Lerp(transFromInterval, currentLevel.interval, TransitionT());
    float TransitionT()
    {
        if (transLength <= 0f) return 1f;
        float k = Mathf.Clamp01((rushElapsed - transStart) / transLength);
        return k * k * (3f - 2f * k);   // なめらかに（smoothstep）
    }
    int levelIndex = -1;                      // 今のレベルの番号（0 始まり）
    int spawnCount;                           // 出したノードの数（出現ログの「順番」）
    float speedRate = 1f;                     // 今のレベルの移動速度倍率
    float rushElapsed;                        // ラッシュ開始からの経過秒
    float nextSpawn;                          // 次の出現までの秒数

    int problemCount;     // レベル数（出現ログ・状態表示用）

    class MovingNode
    {
        public RushModeNode node;
        public BasicLine line;
        public float dist;
        public DrawnLine onDrawn;
        public bool fromA;
        public float drawnPos;
        public int type;          // nodetype（1?11）
        public RushNodeStatus status; // このノードのステータス（nodestatus_master）
        public Limb targetLimb;   // 帰属ノードの対応部位
        public float elapsed;     // 移動開始からの秒数（停滞用）
        public bool stopped;      // 停滞：停止中
        public readonly HashSet<MovingNode> touching = new HashSet<MovingNode>();   // 交錯：いま重なっているノード
        public LogicSpawnLog.Record record;   // 出現ログの行
    }

    struct DrawEval
    {
        public bool valid;
        public Vector2 end;
        public BasicLine endLine;
        public float endDist, length, cost;
        public string reason;
        public bool onLine;             // 終点が基本線の上
        public BasicLine crossedLine;   // ルール1：跨いだ基本線
        public DrawnLine crossedDrawn;  // ルール4：跨いだ造線
        public bool hitCenter;          // ルール2：中央の円の中を通る
        public bool hitGauge;           // ルール6：造線ゲージが足りない
        public bool hitEdge;            // ルール3：画面の端の設置禁止範囲（赤枠）に入る
        public bool Forbidden => crossedLine != null || crossedDrawn != null || hitCenter || hitGauge || hitEdge;
    }

    // 色
    static readonly Color LineColor = Color.white;
    static readonly Color DrawnColor = new Color(0.75f, 0.92f, 1f);
    static readonly Color AutoDrawnColor = new Color(0.85f, 0.65f, 1f);   // 造線ノードが引いた造線
    static readonly Color InvalidCol = new Color(1f, 0.35f, 0.3f);
    static readonly Color LimbFill = new Color(0.94f, 0.66f, 0.55f);
    static readonly Color LimbOutline = new Color(0.10f, 0.16f, 0.22f);
    static readonly Color BtnOff = new Color(0.12f, 0.33f, 0.45f);
    static readonly Color BtnOn = new Color(0.25f, 0.62f, 0.85f);
    const float LineThickness = 4f;
    const float DrawnThickness = 6f;

    const string RuntimeCanvasName = "LogicModeCanvas";
    const string PreviewCanvasName = "LogicModePreview";

    Font font;
    RawImage live2dView;                 // Live2D の映像（女の子の絵の位置）
    Camera live2dCamera;                 // Live2D を写す専用カメラ
    RenderTexture live2dTexture;
    RectTransform root, lineLayer, drawnLayer, limbLayer, nodeLayer, uiLayer;
    Image centerImage;
    Text scoreText, timerText, statusText, gaugeText, hintText;
    Image gaugeFill, gaugePreviewFill, gaugeLostFill;
    Image gaugeBorder; Color gaugeBorderColor;   // ルール6 の点滅用
    Image centerZone;                            // ルール2 の赤い丸（女の子の後ろ。普段は透明）
    readonly List<Button> hardnessButtons = new List<Button>();
    Button executeButton;

    Limb leftArm, rightArm, leftLeg, rightLeg;
    readonly List<Limb> limbs = new List<Limb>();
    readonly List<BasicLine> lines = new List<BasicLine>();
    readonly List<DrawnLine> drawnLines = new List<DrawnLine>();
    readonly List<MovingNode> moving = new List<MovingNode>();

    // 描画中
    bool drawing;
    BasicLine drawStartLine;
    float drawStartDist;
    Vector2 drawStart;
    readonly List<Image> dashPool = new List<Image>();
    Image startMarker;
    bool hasEval;            // lastEval が今の描画のものか
    DrawEval lastEval;       // 直近の判定（禁止ルールの点滅に使う）
    BasicLine hlLine;        // ルール1 で点滅中の基本線
    readonly List<Color> hlSaved = new List<Color>();
    readonly List<DrawnLine> flashForbidden = new List<DrawnLine>();   // ルール5 で点滅中の造線
    float flashForbiddenTime;
    readonly List<Image> edgeFrame = new List<Image>();   // ルール3 の赤枠（上下左右の 4 本）
    float edgeFrameTime;
    RectTransform crossMark;                               // 置けないときの ?
    Image[] crossBars;
    float crossTime; Vector2 crossPos;                     // 一瞬だけ出す ?（ルール3・5）

    // ノード回収時の背景演出
    Image collectBg;
    class FlashCircle { public Image img; public float maxAlpha; }
    readonly List<FlashCircle> flashCircles = new List<FlashCircle>();
    float circleStrength = 1f;
    int debugFlashIndex;
    Color collectBgColor;
    float collectBgTime = 999f;

    // SAN ノイズ
    class GarbleState { public string orig, shown; public float nextRoll; }
    readonly List<Text> garbleTexts = new List<Text>();
    readonly HashSet<Text> glitchActive = new HashSet<Text>();
    readonly Dictionary<Text, GarbleState> garbled = new Dictionary<Text, GarbleState>();
    float glitchLeft, glitchLevel, hitGlitchUntil;
    RectTransform faceRoot;
    readonly List<Image> faceBars = new List<Image>();

    // 危険演出
    Image dangerVignette;   // 欠損でじわじわ広がる赤
    Image flashVignette;    // ダメージの一瞬の赤
    Texture2D lostTex; Sprite lostSprite; float lostTexV = -1f;   // 欠損の暗がり（円形）。進み具合が変わるたびに描き直す
    float dangerLevel, dangerFlash;
    float dangerFlashPeak, dangerFlashTime = 999f;

    static Sprite vignetteSprite;

    LogicSpawnLog spawnLog;   // 出現ログ（再生中のみ）
    float san, currentMaxLineGauge, lineGauge, timeLeft;
    float gaugeTrail = -1f, gaugeTrailVel, gaugePreviewCostNow, gaugeShown = -1f, gaugeShownVel;   // ゲージの「減っていく途中の分」（ぐいーん演出用）
    readonly int[] goodCollected = new int[4];   // 取得した良性ノードの数（Lv1?4）… リザルト用
    readonly int[] badCollected = new int[4];    // 取得した悪性ノードの数（Lv1?4）
    int problemIndex;                            // 出現ログの「問題」列。ラッシュではレベルの番号を入れる

    // ======================= ライフサイクル =======================

    void Start()
    {
        if (!Application.isPlaying) return;

        MigrateSettings();
        DestroyPreview();
        ClearBuiltState();

        // 設定（操作タイプ）：シーンに GameSettingsInspector が無ければ自動で追加（保存済みの設定を使う）
        if (FindObjectOfType<GameSettingsInspector>() == null)
        {
            GameSettingsInspector.adoptSavedOnNextAwake = true;
            gameObject.AddComponent<GameSettingsInspector>();
        }

        Time.timeScale = 1f;
        freeze = false; zoomRunning = false; gameOverPending = false; zoomQueue.Clear();
        font = ResolveFont();
        LoadCsv();
        san = maxSan;
        currentMaxLineGauge = maxLineGauge;
        lineGauge = maxLineGauge;

        EnsureEventSystem();
        BuildScreen(RuntimeCanvasName);

        // ヘルプ：シーンに HelpWindow が無ければ自動で追加（「？」ボタンが出る）
        if (FindObjectOfType<HelpWindow>() == null) gameObject.AddComponent<HelpWindow>();

        if (rushSpawner == null || problemCount <= 0) return;

        spawnLog = new LogicSpawnLog(stageNumber, "ラッシュ", spawnLogFolder, spawnLogToConsole);
        if (writeSpawnLog) Debug.Log($"[出現ログ] CSV の保存先：{spawnLog.FilePath}");

        StartCoroutine(RushLoop());
    }

    void OnDestroy()
    {
        // 途中で再生を止めたときも、そこまでのログを残す
        if (Application.isPlaying) SaveSpawnLog();
        ReleaseLive2DView();
    }

    void SaveSpawnLog()
    {
        if (spawnLog != null && writeSpawnLog) spawnLog.Save();
    }

    void FinishSpawnLog(string result)
    {
        if (spawnLog == null) return;
        spawnLog.Finish(result, Score);
        SaveSpawnLog();
    }

    /// <summary>基本線の表示名（ログ用）</summary>
    static string LineLabel(string name) => name switch
    {
        "TopLeft" => "左上",
        "MiddleLeft" => "左中",
        "BottomLeft" => "左下",
        "TopRight" => "右上",
        "MiddleRight" => "右中",
        "BottomRight" => "右下",
        "ArcLeft" => "左円(⑦)",
        "ArcRight" => "右円(⑧)",
        "ArcLowerLeft" => "左下円",
        "ArcUpperRight" => "右上円",
        "TopArc" => "上円(⑨)",
        "BottomArc" => "下円(⑩)",
        _ => name,
    };

    void Update()
    {
        if (!Application.isPlaying) return;

        // ヘルプを開いている間は操作を受け付けない（ゲームは HelpWindow 側で一時停止）
        if (HelpWindow.IsOpen)
        {
            if (drawing) CancelDrawing();
            return;
        }

        UpdateLive2DDamage();

        // 回収点の渦を回す
        foreach (var l in limbs)
            if (l.swirl != null) l.swirl.Rotate(0f, 0f, -swirlSpeed * Time.deltaTime);

        // デバッグ：O キーで即クリア（クリア記録の確認用）
        if (debugKeys && DebugClearPressed() &&
            CurrentPhase != Phase.GameOver && CurrentPhase != Phase.Clear)
        {
            StopAllCoroutines();
            if (drawing) CancelDrawing();
            StageClear();
            return;
        }

        // デバッグ：P キーで即ゲームオーバー
        if (debugKeys && DebugGameOverPressed() &&
            CurrentPhase != Phase.GameOver && CurrentPhase != Phase.Clear)
        {
            StopAllCoroutines();   // 進行中の演出を止める
            if (drawing) CancelDrawing();
            GameOver();
            return;
        }

        // デバッグ：M キーで、まだ残っている全部位の HP を 1 にする
        if (debugKeys && DebugHpOnePressed() && CurrentPhase != Phase.GameOver && CurrentPhase != Phase.Clear)
        {
            foreach (var l in limbs)
            {
                if (l.lost) continue;
                l.hp = Mathf.Min(l.hp, 1f);
                l.hpFill.fillAmount = l.hp / l.maxHp;
                if (l.gauge != null) l.gauge.fillAmount = l.hp / l.maxHp;
            }
            Debug.Log("[デバッグ] M キー：全部位の HP を 1 にしました");
        }

        // デバッグ：N キーで SAN を最大の 2 割ぶん減らす（ノイズの確認用）
        if (debugKeys && DebugSanDownPressed() && CurrentPhase != Phase.GameOver && CurrentPhase != Phase.Clear)
        {
            san = Mathf.Max(0f, san - maxSan * 0.2f);
            Debug.Log($"[デバッグ] N キー：SAN {san:0}/{maxSan:0}");
        }

        // デバッグ：B キーで、ノード回収時の背景演出を順番に出す（成功 → 左腕 → 右腕 → 左足 → 右足 の失敗色）
        if (debugKeys && DebugFlashPressed() && CurrentPhase != Phase.GameOver && CurrentPhase != Phase.Clear)
        {
            int i = debugFlashIndex++ % 5;
            Debug.Log($"[デバッグ] B キー：回収演出 {(i == 0 ? "成功" : "失敗（" + new[] { "左腕", "右腕", "左足", "右足" }[i - 1] + "）")}");
            ApplyCollectFlash(i != 0, Mathf.Max(0, i - 1));
        }

        // 安全装置：全部位が欠損しているのにズームが動いていなければ、リザルトへ
        if (gameOverPending && !zoomRunning && CurrentPhase != Phase.GameOver) { gameOverPending = false; GameOver(); }

        if (CurrentPhase == Phase.Route && !freeze) HandleDrawingInput();
        else if (drawing) CancelDrawing();

        UpdateDrawnVisuals();
        UpdateViolationVisuals();
        UpdateStatus();
        UpdateDanger(Time.unscaledDeltaTime);   // ゲームオーバー中（timeScale=0）も動かす
        UpdateCollectBg(Time.unscaledDeltaTime);
        UpdateSanNoise(Time.unscaledDeltaTime);
    }

    // ======================= 編集用プレビュー（非再生中） =======================

#if UNITY_EDITOR
    void OnEnable()
    {
        if (!Application.isPlaying) SchedulePreviewRebuild();
    }

    void OnDisable()
    {
        if (!Application.isPlaying) DestroyPreview();
    }

    void OnValidate()
    {
        MigrateSettings();
        if (!Application.isPlaying) SchedulePreviewRebuild();
    }

    void SchedulePreviewRebuild()
    {
        // OnValidate / OnEnable 中は生成・破棄ができないので次フレームで行う
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this != null && isActiveAndEnabled && !Application.isPlaying) RebuildPreview();
        };
    }
#endif

    /// <summary>非再生中のプレビュー画面を作り直す（シーンには保存されない）</summary>
    public void RebuildPreview()
    {
        if (Application.isPlaying) return;
        DestroyPreview();
        ClearBuiltState();

        font = ResolveFont();
        san = maxSan;
        currentMaxLineGauge = maxLineGauge;
        lineGauge = maxLineGauge;
        CurrentPhase = Phase.Preview;

        BuildScreen(PreviewCanvasName);
        UpdateStatus();
        dangerLevel = previewDanger;   // Inspector のスライダーで見た目を確認
        ApplyDanger();

        var canvas = transform.Find(PreviewCanvasName);
        if (canvas != null)
            foreach (var t in canvas.GetComponentsInChildren<Transform>(true))
                t.gameObject.hideFlags = HideFlags.DontSave;
#if UNITY_EDITOR
        // Canvas の拡縮が決まったあとで、Circle の目印を合わせ直す
        UnityEditor.EditorApplication.delayCall += () => { if (this != null && !Application.isPlaying) RefreshCirclePreview(); };
#endif
    }

    void DestroyPreview()
    {
        if (!Application.isPlaying) ReleaseLive2DView();
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var c = transform.GetChild(i);
            if (c.name != PreviewCanvasName) continue;
            if (Application.isPlaying) Destroy(c.gameObject);
            else DestroyImmediate(c.gameObject);
        }
        root = null;
    }

    void ClearBuiltState()
    {
        garbleTexts.Clear(); glitchActive.Clear(); garbled.Clear(); faceBars.Clear(); faceRoot = null; glitchLeft = 0f; collectBgTime = 999f; flashCircles.Clear(); collectBg = null; circleHolder = null;
        hardnessButtons.Clear();
        limbs.Clear();
        lines.Clear();
        drawnLines.Clear();
        moving.Clear();
        dashPool.Clear();
        drawing = false;
        hasEval = false;
        hlLine = null;
        hlSaved.Clear();
        flashForbidden.Clear();
        edgeFrame.Clear();
        edgeFrameTime = 0f;
        crossTime = 0f;
    }

    /// <summary>playerstatus_master を反映（1 左腕 / 2 左足 / 3 右腕 / 4 右足 / 5 最大SAN / 6 造線ゲージ最大 / 7 1m消費）</summary>
    void ApplyPlayerStatusCsv(string csv)
    {
        var tb = RushCsvLoader.ReadTable(csv, new[] { "id", "value" }, "playerstatus");
        if (tb == null) return;
        int cId = tb.Col("id"), cValue = tb.Col("value"), applied = 0;
        foreach (var r in tb.rows)
        {
            if (!int.TryParse(RushCsvLoader.Table.Get(r, cId), out int id)) continue;
            if (!float.TryParse(RushCsvLoader.Table.Get(r, cValue),
                                System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out float v)) continue;
            switch (id)
            {
                case 1: hpLeftArm = v; break;
                case 2: hpLeftLeg = v; break;
                case 3: hpRightArm = v; break;
                case 4: hpRightLeg = v; break;
                case 5: maxSan = v; break;
                case 6: maxLineGauge = v; break;
                case 7: costPerMeter = v; break;
                default: Debug.LogWarning($"[CSV:playerstatus] 不明な id: {id}"); continue;
            }
            applied++;
        }
        Debug.Log($"[CSV:playerstatus] {applied} 項目を反映");
    }

    /// <summary>旧形式 node_table.csv を反映</summary>
    void ApplyNodeTableCsv(string csv)
    {
        int applied = 0;
        foreach (var row in CsvUtil.ParseWithHeader(csv))
        {
            if (!RushCsvLoader.TryParseKind(row.Get("kind"), out var kind)) continue;
            if (!int.TryParse(row.Get("level"), out int lv) || lv < 1 || lv > 4) continue;
            int i = lv - 1;

            int.TryParse(row.Get("score", "0"), out int score);
            if (kind == RushModeNode.Kind.Good)
            {
                goodScore[i] = score;
            }
            else
            {
                float.TryParse(row.Get("damage", "0"), System.Globalization.NumberStyles.Float,
                               System.Globalization.CultureInfo.InvariantCulture, out float dmg);
                float.TryParse(row.Get("san", "0"), System.Globalization.NumberStyles.Float,
                               System.Globalization.CultureInfo.InvariantCulture, out float san0);
                badScore[i] = score;
                badDamage[i] = dmg;
                badSan[i] = san0;
            }
            applied++;
        }
        Debug.Log($"[CSV:node_table] {applied} 行を反映");
    }

    void LoadCsv()
    {
        string Logic(TextAsset a, string name) => RushCsvLoader.LoadText(a, name, useStreamingAssets, logicCsvFolder, useDebugCsv);
        string Common(TextAsset a, string name) => RushCsvLoader.LoadText(a, name, useStreamingAssets, commonCsvFolder, useDebugCsv);
        string Rush(TextAsset a, string name) => RushCsvLoader.LoadText(a, name, useStreamingAssets, rushCsvFolder, useDebugCsv);

        // 旧形式（あれば）
        string t = Logic(paramsCsv, paramsCsvName);
        if (t != null) RushCsvLoader.ApplyParams(this, t, "logic_params");
        t = Logic(nodeTableCsv, nodeTableCsvName);
        if (t != null) ApplyNodeTableCsv(t);

        // メイン共通
        t = Common(playerStatusCsv, playerStatusCsvName);
        if (t != null) ApplyPlayerStatusCsv(t);
        else Debug.LogWarning("[CSV] playerstatus_master が見つかりません → Inspector の値（部位HP・SAN・造線ゲージ）を使います");
        t = Rush(miscParamsCsv, miscParamsCsvName);   // その他の数値はラッシュのフォルダ
        if (t != null) RushCsvLoader.ApplyParams(this, t, "miscparams");
        t = Common(nodeStatusCsv, nodeStatusCsvName);
        nodeStatus = t != null ? RushCsvLoader.LoadNodeStatus(t) : new Dictionary<int, RushNodeStatus>();
        if (nodeStatus.Count == 0) Debug.LogWarning("[CSV] nodestatus_master が読めません → Inspector の値（スコア・ダメージ・SAN）を使います");
        fallbackStatus = null;

        // ラッシュ：ステージ表・ノードグループ・左右・基本線
        rushSpawner = RushSpawner.Load(
            Rush(rushStageCsv, rushStageCsvName),
            Rush(rushNodeGroupCsv, rushNodeGroupCsvName.Replace("{stage}", stageNumber.ToString())),
            Rush(rushSideCsv, rushSideCsvName),
            Rush(rushLineCsv, rushLineCsvName),
            stageNumber, defaultLevelSeconds,
            Common(nodeStatusCsv, nodeStatusCsvName));   // base 列が無いノードグループは nodestatus の hp の符号で良性/悪性を決める
        if (rushSpawner.LineGauge > 0f) maxLineGauge = rushSpawner.LineGauge;   // ステージ表の造線ゲージ（linegauge 列）
        problemCount = rushSpawner.Levels.Count;
        Debug.Log($"[出現] ラッシュ（ステージ{stageNumber}・{problemCount}レベル）");
    }

    /// <summary>nodetype のステータス。nodestatus_master に無い種類は id 1（通常）の行、それも無ければ Inspector の値</summary>
    RushNodeStatus StatusOf(int type)
    {
        if (nodeStatus != null)
        {
            if (nodeStatus.TryGetValue(type, out var st)) return st;
            if (nodeStatus.TryGetValue(RushNodeTypes.Normal, out st)) return st;
        }
        if (fallbackStatus == null)
        {
            fallbackStatus = new RushNodeStatus { id = 0, hp = Mathf.Abs(nodeStartGauge), value = Mathf.Abs(gaugePerSecond) };
            for (int i = 0; i < 4; i++)
            {
                fallbackStatus.goodScore[i] = At(goodScore, i);
                fallbackStatus.badScore[i] = At(badScore, i);
                fallbackStatus.goodDamage[i] = At(goodDamage, i);
                fallbackStatus.badDamage[i] = At(badDamage, i);
                fallbackStatus.goodSan[i] = At(goodSan, i);
                fallbackStatus.badSan[i] = At(badSan, i);
            }
        }
        return fallbackStatus;
    }

    static T At<T>(T[] a, int i) => a != null && i < a.Length ? a[i] : default;

    public void SetCenterSprite(Sprite s)
    {
        centerSprite = s;
        if (centerImage != null)
        {
            centerImage.sprite = s;
            centerImage.color = s != null ? Color.white : new Color(0.93f, 0.87f, 0.72f);
        }
    }

    // ======================= 画面構築 =======================

    void BuildScreen(string canvasName)
    {
        var canvasGo = new GameObject(canvasName, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        root = UIShapes.CreateRect(canvasGo.transform, "GameScreen", Vector2.zero, new Vector2(1920, 1080));
        root.gameObject.AddComponent<RectMask2D>();
        UIShapes.CreateImage(root, "Background", Vector2.zero, new Vector2(1920, 1080),
                             backgroundSprite != null ? backgroundSprite : UIShapes.White,
                             backgroundSprite != null ? backgroundColor : Color.black);
        // ノード回収時の背景演出（背景のすぐ上。普段は透明）
        if (collectBgOverlay)
        {
            collectBg = UIShapes.CreateImage(root, "CollectBgFlash", Vector2.zero, new Vector2(1920, 1080), UIShapes.White, Color.clear);
            collectBg.raycastTarget = false;
            collectBg.enabled = false;
        }
        // 目印の Circle と同じ位置に、回収時に光る画像を作る。Canvas の拡縮（CanvasScaler）が決まってから作るので、再生中は次のフレームで
        if (Application.isPlaying) StartCoroutine(BuildCirclesNextFrame());
        else BuildCollectCircles();

        // ノードの見た目（RushModeNode が参照）
        RushModeNode.GoodSprite = nodeGoodSprite;
        RushModeNode.BadSprite = nodeBadSprite;
        RushModeNode.RingSprite = nodeRingSprite;
        RushModeNode.DefaultSize = nodeSize;

        centerImage = UIShapes.CreateImage(root, "CenterImage", centerOffset, centerSize, centerSprite, Color.white);
        centerImage.preserveAspect = preserveAspect;

        // 顔のノイズ（SAN が低いとき、人体図の顔のあたりに出る帯）
        faceRoot = UIShapes.CreateRect(centerImage.transform.parent, "FaceNoise", centerOffset + faceNoiseOffset, faceNoiseSize);
        faceRoot.gameObject.AddComponent<RectMask2D>();
        for (int i = 0; i < Mathf.Max(1, faceNoiseMaxBars); i++)
        {
            var bar = UIShapes.CreateImage(faceRoot, "Bar", Vector2.zero, new Vector2(100, 8), UIShapes.White, Color.clear);
            bar.raycastTarget = false;
            bar.enabled = false;
            faceBars.Add(bar);
        }
        if (centerSprite == null && live2dModel != null)
        {
            // Live2D を使うときは、仮の黄色い板と文字は出さない（透明にして、Live2D だけを写す）
            centerImage.sprite = UIShapes.White;
            centerImage.color = Color.clear;
        }
        else if (centerSprite == null)
        {
            centerImage.sprite = UIShapes.White;
            centerImage.color = new Color(0.93f, 0.87f, 0.72f);
            UIShapes.CreateText(centerImage.transform, "Placeholder", "Center Image\n(centerSprite を設定)", font, 32,
                                new Color(0.4f, 0.32f, 0.2f), TextAnchor.MiddleCenter, Vector2.zero, centerSize, new Vector2(0.5f, 0.5f));
        }

        // 危険演出（人体図の上、線・ノード・UI の下）
        EnsureLostSprite();
        dangerVignette = UIShapes.CreateImage(root, "DangerVignette", Vector2.zero, Vector2.one * LostImageSize, lostSprite, lostLimbColor);
        dangerVignette.raycastTarget = false;
        flashVignette = UIShapes.CreateImage(root, "DamageFlashVignette", Vector2.zero, new Vector2(1920, 1080), dangerSprite != null ? dangerSprite : GetVignetteSprite(), damageFlashColor);
        flashVignette.raycastTarget = false;
        dangerLevel = 0f;
        dangerFlash = 0f; dangerFlashPeak = 0f; dangerFlashTime = 999f;
        ApplyDanger();

        lineLayer = UIShapes.CreateRect(root, "Lines", Vector2.zero, new Vector2(1920, 1080));
        drawnLayer = UIShapes.CreateRect(root, "DrawnLines", Vector2.zero, new Vector2(1920, 1080));
        limbLayer = UIShapes.CreateRect(root, "Limbs", Vector2.zero, new Vector2(1920, 1080));
        nodeLayer = UIShapes.CreateRect(root, "Nodes", Vector2.zero, new Vector2(1920, 1080));
        // 欠損の暗がりは、基本線・造線・ノードの上、回収点（四肢）の下（暗がりで基本線とノードが隠れる）
        if (nodesAboveLimbs)
        {
            // 並び：基本線 → 造線 → 欠損の暗がり → 四肢 → ノード（ノードが四肢の絵より上。暗がりはノードにはかからない）
            dangerVignette.transform.SetSiblingIndex(drawnLayer.GetSiblingIndex() + 1);
            limbLayer.SetSiblingIndex(dangerVignette.transform.GetSiblingIndex() + 1);
            nodeLayer.SetSiblingIndex(limbLayer.GetSiblingIndex() + 1);
        }
        else
        {
            dangerVignette.transform.SetSiblingIndex(nodeLayer.GetSiblingIndex() + 1);
            limbLayer.SetSiblingIndex(dangerVignette.transform.GetSiblingIndex() + 1);
        }
        uiLayer = UIShapes.CreateRect(root, "UI", Vector2.zero, new Vector2(1920, 1080));

        BuildLimbs();
        BuildLines();
        BuildUI();

        ApplyHierarchyOverrides(canvasGo.transform);
        BuildLimbBloom();   // 人体図を「四肢なし＋手足の切り抜き」に組み替える（ヒエラルキーの差し替えより後）
        SetupLive2DView(canvasGo);   // Live2D があれば、専用カメラで写して女の子の絵の位置に貼る
    }

    /// <summary>
    /// Live2D を真ん中の女の子の代わりに表示する。
    /// 専用カメラで Live2D だけを写して画像（RenderTexture）にし、女の子の絵（centerImage）の位置に貼る。
    /// ゲーム画面の中の 1 枚の絵になるので、背景 → Live2D → 線・回収点・ノード・UI の順に重なり、拡大演出・リザルトでも使える。
    /// Live2D 側（位置・Layer・描画の設定など）は何も変えない
    /// </summary>
    int live2dToken;

    /// <summary>Live2D の見た目の大きさ（Renderer の範囲）。形がまだ組み上がっていなくて 0 のときは false</summary>
    bool TryMeasureLive2D(out Bounds b)
    {
        b = default; bool any = false;
        foreach (var r in live2dModel.GetComponentsInChildren<Renderer>(true))
        {
            var rb = r.bounds;
            if (rb.size.x < 0.001f || rb.size.y < 0.001f) continue;   // まだ形が無い
            if (!any) { b = rb; any = true; } else b.Encapsulate(rb);
        }
        return any;
    }

    /// <summary>専用カメラの位置・写す範囲を、Live2D の範囲 b に合わせる</summary>
    void FrameLive2DCamera(Bounds b)
    {
        if (live2dCamera == null) return;
        float aspect = centerSize.x / Mathf.Max(1f, centerSize.y);
        float halfH = Mathf.Max(b.extents.y, b.extents.x / Mathf.Max(0.01f, aspect));
        live2dCamera.orthographicSize = halfH * Mathf.Max(0.1f, live2dPadding) / Mathf.Max(0.01f, live2dViewZoom);
        live2dCamera.farClipPlane = 100f + b.size.z * 2f;
        live2dCamera.transform.position = new Vector3(b.center.x + live2dViewOffset.x, b.center.y + live2dViewOffset.y, b.min.z - 50f);
        live2dCamera.transform.rotation = Quaternion.identity;
    }

    /// <summary>元の女の子の絵と手足の切り抜きを隠す（Live2D が写っているのを確かめてから）</summary>
    void HideOriginalFigure()
    {
        if (centerImage != null)
        {
            centerImage.enabled = false;   // もとの女の子の絵だけ隠す
            var ph = centerImage.transform.Find("Placeholder");
            if (ph != null) ph.gameObject.SetActive(false);   // 仮の文字も
        }
        // （四肢の切り抜き・彼岸花は子なので残す）（四肢の切り抜き・彼岸花は子なので残す）
        foreach (var l in new[] { leftArm, rightArm, leftLeg, rightLeg })   // 元絵の手足の切り抜きも隠す（Live2D と重ならないように）
            if (l != null && l.limbImage != null) l.limbImage.enabled = false;
    }

    /// <summary>専用カメラの映像に、何か（透明でない部分）が写っているか</summary>
    bool Live2DHasPixels()
    {
        if (live2dTexture == null) return false;
        try
        {
            var small = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(live2dTexture, small);
            var prev = RenderTexture.active;
            RenderTexture.active = small;
            var rd = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            rd.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(small);
            var px = rd.GetPixels32();
            Destroy(rd);
            int n = 0;
            for (int i = 0; i < px.Length; i++) if (px[i].a > 12 || px[i].r + px[i].g + px[i].b > 24) n++;   // 透明な背景（0,0,0,0）以外
            return n > 20;
        }
        catch (System.Exception e) { Debug.LogWarning("[Live2D] 映像の確認に失敗: " + e.Message); return false; }
    }

    /// <summary>
    /// ビルドで Live2D の形が組み上がるのが遅くても写るように、数フレーム待って測り直し、
    /// 実際に写っているのを確かめてから、元の女の子の絵を隠す。写らなければ、元の絵をそのまま残す
    /// </summary>
    /// <summary>
    /// ビルドでは Live2D の形・マテリアルが更新されないまま（見えない用のマテリアルのまま）になることがあるため、
    /// Cubism に「今すぐ更新して」と頼む（Cubism の型は名前で探すので、Cubism が無くてもコンパイルは通る）
    /// </summary>
    void ForceUpdateLive2D(string when)
    {
        try
        {
            int called = 0;
            foreach (var c in live2dModel.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                var t = c.GetType();
                string n = t.Name;
                string method = n == "CubismModel" ? "ForceUpdateNow" : (n == "CubismUpdateController" ? "Refresh" : null);
                if (method == null) continue;
                var m = t.GetMethod(method, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, System.Type.EmptyTypes, null);
                if (m == null) { Debug.Log($"[Live2D] {n}.{method} が見つかりません"); continue; }
                m.Invoke(c, null); called++;
            }
            var names = new System.Collections.Generic.HashSet<string>();
            int big = 0;
            foreach (var r in live2dModel.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterial != null && r.sharedMaterial.shader != null) names.Add(r.sharedMaterial.shader.name);
                if (r.bounds.size.x > 0.001f) big++;
            }
            Debug.Log($"[Live2D] 更新依頼（{when}）：呼んだ数={called} / 形のある Renderer={big} / シェーダー={string.Join(", ", names)}");
        }
        catch (System.Exception e) { Debug.LogWarning("[Live2D] 更新依頼に失敗：" + (e.InnerException != null ? e.InnerException.Message : e.Message)); }
    }

    IEnumerator Live2DFitRoutine(int token, bool framed)
    {
        float t0 = Time.unscaledTime, limit = Mathf.Max(0.5f, live2dWaitSeconds);
        int tries = 0;
        bool ok = false;
        ForceUpdateLive2D("開始時");
        bool forced2 = false;
        while (Time.unscaledTime - t0 < limit)
        {
            yield return null;
            if (!forced2 && Time.unscaledTime - t0 > 0.5f) { forced2 = true; ForceUpdateLive2D("0.5秒後"); framed = false; }
            if (token != live2dToken || live2dCamera == null || live2dModel == null)
            {
                Debug.LogWarning($"[Live2D] 確認を途中でやめました：作り直し={token != live2dToken} / カメラ消失={live2dCamera == null} / Live2Dモデル消失={live2dModel == null}");
                yield break;
            }
            if (!framed && TryMeasureLive2D(out var b)) { FrameLive2DCamera(b); framed = true; Debug.Log($"[Live2D] 写す範囲を測りました（{Time.unscaledTime - t0:0.00}秒後）: 中心 {b.center} / 大きさ {b.size}"); }
            if (++tries % 3 != 0) continue;
            yield return new WaitForEndOfFrame();
            if (token != live2dToken || live2dCamera == null)
            {
                Debug.LogWarning($"[Live2D] 確認を途中でやめました（描画後）：作り直し={token != live2dToken} / カメラ消失={live2dCamera == null}");
                yield break;
            }
            // 測れていれば、写っていればすぐ採用。測れていなければ、1.5 秒待っても測れないとき、仮の範囲で写っていれば採用
            if ((framed || Time.unscaledTime - t0 > Mathf.Min(1.5f, limit * 0.5f)) && Live2DHasPixels()) { ok = true; break; }
        }
        if (token != live2dToken) yield break;
        if (ok)
        {
            HideOriginalFigure();
            Debug.Log("[Live2D] 映像が写っているのを確認 → 元の女の子の絵を隠しました");
        }
        else
        {
            Debug.Log("[Live2D] 詳細：" + DescribeLive2D());
            Debug.LogWarning($"[Live2D] 映像が写りませんでした → 元の女の子の絵をそのまま表示します。" +
                             $" 有効={live2dModel.activeInHierarchy} / Layer={live2dModel.layer}({LayerMask.LayerToName(live2dModel.layer)}) / Renderer数={live2dModel.GetComponentsInChildren<Renderer>(true).Length}" +
                             $" / 範囲を測れた={framed} / カメラ位置={live2dCamera.transform.position} / 範囲サイズ={live2dCamera.orthographicSize}" +
                             $" / 映像={live2dTexture.width}x{live2dTexture.height}。Graphics の Always Included Shaders に Live2D のシェーダー（Live2D/Cubism）が入っているか確認してください");
        }
    }

    /// <summary>
    /// URP のとき：Live2D を写す専用カメラに、Cubism 用のレンダラー（CubismURPRenderer など、名前に Cubism を含むもの）を選ばせる。
    /// Cubism の URP 版は、このレンダラーでしか Live2D を描かない。URP の型は名前で探すので、URP が無くてもコンパイルは通る
    /// </summary>
    void SelectCubismRenderer(Camera cam)
    {
        try
        {
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            if (rp == null) return;   // URP ではない
            var list = rp.GetType().GetField("m_RendererDataList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(rp) as System.Array;
            if (list == null) { Debug.Log("[Live2D] URP のレンダラー一覧が読めませんでした"); return; }
            var names = new List<string>();
            int idx = -1;
            for (int i = 0; i < list.Length; i++)
            {
                var o = list.GetValue(i) as Object;
                string n = o != null ? o.name : "(空)";
                names.Add(i + ":" + n);
                if (idx < 0 && o != null && n.IndexOf("cubism", System.StringComparison.OrdinalIgnoreCase) >= 0) idx = i;
            }
            var t = System.Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (t == null) { Debug.Log("[Live2D] UniversalAdditionalCameraData が見つかりません"); return; }
            var data = cam.GetComponent(t) ?? cam.gameObject.AddComponent(t);
            if (idx >= 0) t.GetMethod("SetRenderer", new[] { typeof(int) })?.Invoke(data, new object[] { idx });
            Debug.Log($"[Live2D] 使っている URP 設定={rp.name} / レンダラー一覧=[{string.Join(", ", names)}] / Live2D のカメラに選んだ番号={(idx >= 0 ? idx.ToString() : "なし（Cubism という名前のレンダラーが一覧にありません）")}");
        }
        catch (System.Exception e) { Debug.LogWarning("[Live2D] レンダラーの選択に失敗：" + (e.InnerException != null ? e.InnerException.Message : e.Message)); }
    }

    /// <summary>映らないときの調査用：描画方式・シェーダー・マテリアルの状態をまとめた文字列</summary>
    string DescribeLive2D()
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            sb.Append("描画方式=").Append(rp != null ? rp.GetType().Name + "(" + rp.name + ")" : "Built-in");
            sb.Append(" / 画質レベル=").Append(QualitySettings.GetQualityLevel()).Append("(").Append(QualitySettings.names[QualitySettings.GetQualityLevel()]).Append(")");
            sb.Append(" / 画質ごとのURP設定=[");
            for (int q = 0; q < QualitySettings.names.Length; q++)
            {
                var qa = QualitySettings.GetRenderPipelineAssetAt(q);
                sb.Append(q).Append(":").Append(qa != null ? qa.name : "なし(Graphicsの既定)").Append(q < QualitySettings.names.Length - 1 ? ", " : "");
            }
            sb.Append("]");
            sb.Append(" / API=").Append(SystemInfo.graphicsDeviceType);
            sb.Append(" / 色空間=").Append(QualitySettings.activeColorSpace);
            var rs = live2dModel.GetComponentsInChildren<Renderer>(true);
            int enabledN = 0, noMat = 0, unsupported = 0, hasMask = 0;
            var names = new System.Collections.Generic.HashSet<string>();
            foreach (var r in rs)
            {
                if (r.enabled) enabledN++;
                var m = r.sharedMaterial;
                if (m == null) { noMat++; continue; }
                if (m.shader != null)
                {
                    names.Add(m.shader.name);
                    if (!m.shader.isSupported) unsupported++;
                }
                var kw = m.shaderKeywords;
                for (int i = 0; i < kw.Length; i++) if (kw[i].ToUpper().Contains("MASK")) { hasMask++; break; }
            }
            sb.Append(" / Renderer ").Append(rs.Length).Append("個（有効 ").Append(enabledN).Append("・Material無し ").Append(noMat)
              .Append("・シェーダー非対応 ").Append(unsupported).Append("・マスク付き ").Append(hasMask).Append("）");
            sb.Append(" / シェーダー=").Append(string.Join(", ", names));
            if (rs.Length > 0)
            {
                var r0 = rs[0];
                sb.Append(" / 先頭 ").Append(r0.name).Append(" Layer=").Append(r0.gameObject.layer).Append(" 範囲=").Append(r0.bounds.center).Append(" ").Append(r0.bounds.size);
            }
            if (live2dCamera != null)
                sb.Append(" / カメラ near=").Append(live2dCamera.nearClipPlane).Append(" far=").Append(live2dCamera.farClipPlane)
                  .Append(" 向き=").Append(live2dCamera.transform.forward).Append(" 有効=").Append(live2dCamera.enabled)
                  .Append(" cullingMask=").Append(live2dCamera.cullingMask).Append(" 位置=").Append(live2dCamera.transform.position);
            sb.Append(" / モデル位置=").Append(live2dModel.transform.position).Append(" 拡大=").Append(live2dModel.transform.lossyScale);
        }
        catch (System.Exception e) { sb.Append("（調査中にエラー：").Append(e.Message).Append("）"); }
        return sb.ToString();
    }

    void SetupLive2DView(GameObject canvasGo)
    {
        ReleaseLive2DView();
        live2dToken++;
        if (live2dModel == null || centerImage == null)
        {
            Debug.LogWarning($"[Live2D] 準備を中止：Live2D Model の指定={(live2dModel != null ? "あり" : "なし(None)")} / 人体図の Image={(centerImage != null ? "あり" : "なし")}");
            return;
        }
        Debug.Log($"[Live2D] 準備開始：{live2dModel.name} / 有効={live2dModel.activeInHierarchy} / Layer={live2dModel.layer} / Renderer数={live2dModel.GetComponentsInChildren<Renderer>(true).Length}");

        // 写す範囲：Live2D の見た目の大きさ（Renderer の範囲）。まだ測れないときは仮の範囲（あとで測り直す）
        bool measured = TryMeasureLive2D(out Bounds b);
        if (!measured)
            b = new Bounds(live2dModel.transform.position, Vector3.one * Mathf.Max(1f, live2dModel.transform.lossyScale.y) * 2f);

        Vector2 viewSize = centerSize;

        // 映像を受ける画像
        int tw = Mathf.Clamp(Mathf.RoundToInt(viewSize.x * live2dTextureScale), 64, 4096);
        int th = Mathf.Clamp(Mathf.RoundToInt(viewSize.y * live2dTextureScale), 64, 4096);
        live2dTexture = new RenderTexture(tw, th, 24, RenderTextureFormat.ARGB32) { name = "Live2DView", hideFlags = HideFlags.DontSave };
        live2dTexture.Create();

        // 専用カメラ（Live2D の正面・Live2D の Layer だけ写す・背景は透明）
        var camGo = new GameObject("Live2DCamera");
        camGo.transform.SetParent(canvasGo.transform, false);
        live2dCamera = camGo.AddComponent<Camera>();
        live2dCamera.orthographic = true;
        live2dCamera.clearFlags = CameraClearFlags.SolidColor;
        live2dCamera.backgroundColor = new Color(0, 0, 0, 0);
        live2dCamera.cullingMask = 1 << live2dModel.layer;
        live2dCamera.nearClipPlane = 0.01f;
        live2dCamera.depth = -100;
        live2dCamera.targetTexture = live2dTexture;
        SelectCubismRenderer(live2dCamera);
        FrameLive2DCamera(b);

        // 女の子の絵の位置に貼る
        var rt = UIShapes.CreateRect(centerImage.transform.parent, "Live2DView", centerOffset, viewSize);
        rt.SetSiblingIndex(centerImage.transform.GetSiblingIndex() + (live2dInFront ? 1 : 0));   // 人体図のすぐ上（前）／すぐ下（後ろ）
        live2dView = rt.gameObject.AddComponent<RawImage>();
        live2dView.texture = live2dTexture;
        live2dView.raycastTarget = false;

        SetupLive2DDamage();   // ダメージのアニメーション（Live2D Damage Clip があれば）
        if (Application.isPlaying) StartCoroutine(Live2DFitRoutine(live2dToken, measured));   // 写っているのを確かめてから、元の絵を隠す
        else HideOriginalFigure();                                                            // 非再生中のプレビューは、従来どおり
    }

    // ---- Live2D のダメージアニメーション（Playables：Live2D の元の動きに、Animation Clip を重ねる） ----
    PlayableGraph l2dGraph;
    AnimationLayerMixerPlayable l2dMixer;
    readonly AnimationClipPlayable[] l2dClipPlayables = new AnimationClipPlayable[5];   // 0 左腕 / 1 右腕 / 2 左足 / 3 右足 / 4 共通
    readonly int[] l2dInput = { -1, -1, -1, -1, -1 };                                   // 各クリップが入っているミキサーの入力番号（-1 = クリップなし）
    readonly AnimationClip[] l2dClips = new AnimationClip[5];
    int l2dActive = -1;
    float l2dDamageT = -1f, l2dDamageLen;

    int SlotOf(Limb limb) => limb == leftArm ? 0 : limb == rightArm ? 1 : limb == leftLeg ? 2 : limb == rightLeg ? 3 : 4;

    void SetupLive2DDamage()
    {
        DestroyLive2DDamage();
        if (live2dModel == null || !Application.isPlaying) return;
        l2dClips[0] = live2dDamageClipLeftArm; l2dClips[1] = live2dDamageClipRightArm;
        l2dClips[2] = live2dDamageClipLeftLeg; l2dClips[3] = live2dDamageClipRightLeg;
        l2dClips[4] = live2dDamageClip;
        bool any = false;
        foreach (var c in l2dClips) if (c != null) any = true;
        if (!any) return;
        try
        {
            var anim = live2dModel.GetComponentInChildren<Animator>(true);
            if (anim == null) { Debug.LogWarning("[Live2D] ダメージのアニメーション：Live2D に Animator がありません"); return; }
            l2dGraph = PlayableGraph.Create("Live2DDamage");
            l2dGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            var output = AnimationPlayableOutput.Create(l2dGraph, "Live2DDamageOut", anim);
            bool hasCtrl = anim.runtimeAnimatorController != null;
            int clipCount = 0;
            foreach (var c in l2dClips) if (c != null) clipCount++;
            l2dMixer = AnimationLayerMixerPlayable.Create(l2dGraph, clipCount + (hasCtrl ? 1 : 0));
            int next = 0;
            if (hasCtrl)
            {
                var ctrl = AnimatorControllerPlayable.Create(l2dGraph, anim.runtimeAnimatorController);   // 今までの動き（Animator Controller）はそのまま
                l2dGraph.Connect(ctrl, 0, l2dMixer, next);
                l2dMixer.SetInputWeight(next, 1f);
                next++;
            }
            var names = new List<string>();
            for (int k = 0; k < l2dClips.Length; k++)
            {
                if (l2dClips[k] == null) continue;
                l2dClipPlayables[k] = AnimationClipPlayable.Create(l2dGraph, l2dClips[k]);
                l2dClipPlayables[k].Pause();
                l2dGraph.Connect(l2dClipPlayables[k], 0, l2dMixer, next);
                l2dMixer.SetInputWeight(next, 0f);
                l2dInput[k] = next++;
                names.Add((k < 4 ? new[] { "左腕", "右腕", "左足", "右足" }[k] : "共通") + "=" + l2dClips[k].name);
            }
            output.SetSourcePlayable(l2dMixer);
            l2dGraph.Play();
            l2dDamageT = -1f; l2dActive = -1;
            Debug.Log("[Live2D] ダメージのアニメーションを準備しました：" + string.Join(" / ", names));
        }
        catch (System.Exception e) { Debug.LogWarning("[Live2D] ダメージのアニメーションの準備に失敗：" + e.Message); DestroyLive2DDamage(); }
    }

    void DestroyLive2DDamage()
    {
        if (l2dGraph.IsValid()) l2dGraph.Destroy();
        l2dDamageT = -1f; l2dActive = -1;
        for (int k = 0; k < l2dInput.Length; k++) l2dInput[k] = -1;
    }

    /// <summary>ダメージを受けたとき：その部位のクリップ（無ければ共通のクリップ）を頭から再生する（再生中なら、やり直す）</summary>
    void PlayLive2DDamage(Limb limb)
    {
        if (!l2dGraph.IsValid()) return;
        int slot = SlotOf(limb);
        if (l2dInput[slot] < 0) slot = 4;   // その部位のクリップが無ければ共通
        if (l2dInput[slot] < 0) return;     // 共通も無ければ何もしない
        if (l2dActive >= 0 && l2dActive != slot) { l2dMixer.SetInputWeight(l2dInput[l2dActive], 0f); l2dClipPlayables[l2dActive].Pause(); }
        float sp = Mathf.Max(0.05f, live2dDamageSpeed);
        l2dActive = slot;
        l2dClipPlayables[slot].SetTime(0d);
        l2dClipPlayables[slot].SetSpeed(sp);
        l2dClipPlayables[slot].Play();
        l2dDamageLen = l2dClips[slot].length / sp;
        l2dDamageT = 0f;
    }

    void UpdateLive2DDamage()
    {
        if (!l2dGraph.IsValid() || l2dActive < 0 || l2dDamageT < 0f) return;
        l2dDamageT += Time.deltaTime;
        float fin = Mathf.Max(0.001f, live2dDamageFadeIn), fout = Mathf.Max(0.001f, live2dDamageFadeOut);
        float w;
        if (l2dDamageT >= l2dDamageLen) { w = 0f; l2dDamageT = -1f; l2dClipPlayables[l2dActive].Pause(); }
        else w = Mathf.Clamp01(Mathf.Min(l2dDamageT / fin, (l2dDamageLen - l2dDamageT) / fout));
        l2dMixer.SetInputWeight(l2dInput[l2dActive], w);
        if (l2dDamageT < 0f) l2dActive = -1;
    }

    void ReleaseLive2DView()
    {
        DestroyLive2DDamage();
        if (live2dCamera != null) live2dCamera.targetTexture = null;
        if (live2dTexture != null)
        {
            live2dTexture.Release();
            if (Application.isPlaying) Destroy(live2dTexture); else DestroyImmediate(live2dTexture);
        }
        live2dTexture = null;
        live2dCamera = null;
        live2dView = null;
    }

    // ======================= ヒエラルキー変更の記録・反映 =======================

    /// <summary>Canvas からのパス。同じ親の下に同名が並ぶ場合は 名前#番号（2個目以降）</summary>
    public static string PathOf(Transform t, Transform canvas)
    {
        var parts = new List<string>();
        while (t != null && t != canvas)
        {
            var p = t.parent;
            int idx = 0;
            if (p != null)
                for (int i = 0; i < t.GetSiblingIndex(); i++)
                    if (p.GetChild(i).name == t.name) idx++;
            parts.Add(idx == 0 ? t.name : t.name + "#" + idx);
            t = p;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    void ApplyHierarchyOverrides(Transform canvas)
    {
        try { ApplyHierarchyOverridesCore(canvas); }
        finally { if (gaugeBorder != null) gaugeBorderColor = gaugeBorder.color; }   // 点滅後に戻す色（ヒエラルキーで変えた色も含む）
    }

    void ApplyHierarchyOverridesCore(Transform canvas)
    {
        if (hierarchyOverrides == null || hierarchyOverrides.Count == 0) return;
        var map = new Dictionary<string, HierarchyOverride>();
        foreach (var o in hierarchyOverrides)
            if (o != null && !string.IsNullOrEmpty(o.path)) map[o.path] = o;

        foreach (var t in canvas.GetComponentsInChildren<Transform>(true))
        {
            if (!map.TryGetValue(PathOf(t, canvas), out var o)) continue;
            var img = t.GetComponent<Image>();
            if (img != null)
            {
                if (o.overrideSprite) img.sprite = o.sprite;
                if (o.overrideColor) img.color = o.color;
            }
            if (o.overrideActive) t.gameObject.SetActive(o.active);
        }
    }

#if UNITY_EDITOR
    /// <summary>プレビュー画面上の t の変更を記録（エディタの自動記録から呼ばれる）</summary>
    public void RecordHierarchyChange(Transform t, bool sprite, bool color, bool active)
    {
        var canvas = transform.Find(PreviewCanvasName);
        if (canvas == null || t == null || t == canvas || !t.IsChildOf(canvas)) return;

        string path = PathOf(t, canvas);
        var o = hierarchyOverrides.Find(x => x != null && x.path == path);
        if (o == null) { o = new HierarchyOverride { path = path }; hierarchyOverrides.Add(o); }

        var img = t.GetComponent<Image>();
        if (sprite && img != null)
        {
            // コードで作った仮の図形は保存できないので、アセットの画像（または空）のときだけ記録
            if (img.sprite == null || UnityEditor.AssetDatabase.Contains(img.sprite))
            {
                o.overrideSprite = true;
                o.sprite = img.sprite;
            }
        }
        if (color && img != null)
        {
            o.overrideColor = true;
            o.color = img.color;
        }
        if (active)
        {
            o.overrideActive = true;
            o.active = t.gameObject.activeSelf;
        }
    }
#endif

    void BuildLimbs()
    {
        // 回収点は円の上。画面上の左右で命名
        leftArm = CreateLimb("LeftArm", CirclePt(180f - armAngle), true);
        rightArm = CreateLimb("RightArm", CirclePt(armAngle), true);
        leftLeg = CreateLimb("LeftLeg", CirclePt(180f - legAngle), false);
        rightLeg = CreateLimb("RightLeg", CirclePt(legAngle), false);
    }

    Limb CreateLimb(string name, Vector2 pos, bool isArm)
    {
        float maxHp = Mathf.Max(1f, MaxHpOf(name));
        var limb = new Limb { name = name, label = LimbLabel(name), pos = pos, isArm = isArm, hp = maxHp, maxHp = maxHp };
        limb.root = UIShapes.CreateRect(limbLayer, name, pos, new Vector2(80, 80));

        // 回収点：花（armSprite / legSprite があればその画像）→ 白い枠＝体力 → 真ん中の渦（回転）
        float s = Mathf.Max(limbIconSize.x, limbIconSize.y);
        Sprite icon = isArm ? armSprite : legSprite;
        if (icon != null)
        {
            var img = UIShapes.CreateImage(limb.root, "Icon", Vector2.zero, limbIconSize, icon, Color.white);
            img.preserveAspect = true;
        }
        else
        {
            // 仮の花：真ん中の丸＋花びら 8 枚
            var petal = new Color(0.42f, 0.03f, 0.05f);
            for (int i = 0; i < 8; i++)
            {
                float a = (90f + i * 45f) * Mathf.Deg2Rad;
                UIShapes.CreateImage(limb.root, "Petal", new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * s * 0.47f, Vector2.one * s * 0.34f, UIShapes.Circle, petal);
            }
            UIShapes.CreateImage(limb.root, "Flower", Vector2.zero, Vector2.one * s * 1.0f, UIShapes.Circle, petal);
            UIShapes.CreateImage(limb.root, "Fill", Vector2.zero, Vector2.one * s * 0.78f, UIShapes.Octagon, new Color(0.30f, 0.05f, 0.07f));
        }

        // 白い枠（体力）：下から溜まっている形で、ダメージで上から減る。減った所は赤い細い線（外周・内周）だけ見える
        var gaugeBg = UIShapes.CreateImage(limb.root, "GaugeBg", Vector2.zero, Vector2.one * s * 0.9f,
                                           limbGaugeSprite != null ? limbGaugeSprite : UIShapes.OctagonOutline, new Color(0.80f, 0.16f, 0.18f, 0.95f));
        gaugeBg.preserveAspect = true;
        limb.gauge = UIShapes.CreateImage(limb.root, "Gauge", Vector2.zero, Vector2.one * s * 0.9f,
                                          limbGaugeSprite != null ? limbGaugeSprite : UIShapes.OctagonRing, new Color(0.93f, 0.89f, 0.86f));
        limb.gauge.preserveAspect = true;
        limb.gauge.type = Image.Type.Filled;
        limb.gauge.fillMethod = Image.FillMethod.Vertical;
        limb.gauge.fillOrigin = (int)Image.OriginVertical.Bottom;
        limb.gauge.fillAmount = 1f;

        // 真ん中の渦
        limb.swirl = UIShapes.CreateRect(limb.root, "Swirl", Vector2.zero, Vector2.one * s * 0.62f);
        if (limbSwirlSprite != null)
        {
            var sw = UIShapes.CreateImage(limb.swirl, "Image", Vector2.zero, Vector2.one * s * 0.62f, limbSwirlSprite, Color.white);
            sw.preserveAspect = true;
        }
        else
        {
            UIShapes.CreateImage(limb.swirl, "Base", Vector2.zero, Vector2.one * s * 0.62f, UIShapes.Circle, new Color(0.55f, 0.12f, 0.14f));
            UIShapes.CreateImage(limb.swirl, "Blades", Vector2.zero, Vector2.one * s * 0.62f, UIShapes.Swirl, new Color(0.92f, 0.88f, 0.76f));
            UIShapes.CreateImage(limb.swirl, "Hole", Vector2.zero, Vector2.one * s * 0.22f, UIShapes.SoftCircle, new Color(0.04f, 0.0f, 0.01f));
        }

        // 縦書きの部位名（人体寄り。欠損しても残す）
        string labelText = LimbLabelText(name);
        if (!string.IsNullOrEmpty(labelText))
        {
            float sx = pos.x < circleCenter.x ? 1f : -1f;              // 内側へ
            float sy = pos.y > circleCenter.y ? -1f : 1f;              // 円の中心の高さへ
            Vector2 lp = pos + new Vector2(limbLabelOffset.x * sx, limbLabelOffset.y * sy);
            var frame = UIShapes.CreateFrame(limbLayer, name + "Label", lp, new Vector2(52, 94),
                                             new Color(0.85f, 0.8f, 0.78f, 0.22f), Color.clear, 1.5f);
            var t = UIShapes.CreateText(frame, "Text", string.Join("\n", labelText.ToCharArray()), font, 34,
                                        new Color(0.88f, 0.84f, 0.82f, 0.38f), TextAnchor.MiddleCenter,
                                        Vector2.zero, new Vector2(52, 94), new Vector2(0.5f, 0.5f));
            t.lineSpacing = 0.95f;
            garbleTexts.Add(t);
        }

        Vector2 barPos = new Vector2(0, isArm ? 52 : -52);
        var hpBg = UIShapes.CreateImage(limb.root, "HpBg", barPos, new Vector2(74, 10),
                             hpBarFrameSprite != null ? hpBarFrameSprite : UIShapes.White,
                             hpBarFrameSprite != null ? Color.white : new Color(0, 0, 0, 0.7f));
        limb.hpFill = UIShapes.CreateImage(limb.root, "HpFill", barPos, new Vector2(70, 6),
                                           hpBarFillSprite != null ? hpBarFillSprite : UIShapes.White,
                                           hpBarFillSprite != null ? Color.white : new Color(0.3f, 0.9f, 0.4f));
        limb.hpFill.type = Image.Type.Filled;
        limb.hpFill.fillMethod = Image.FillMethod.Horizontal;
        // 体力ゲージは出さない（侵食の見た目で表す）。確認用に showHpGauge で出せる
        hpBg.gameObject.SetActive(showHpGauge);
        limb.hpFill.gameObject.SetActive(showHpGauge);

        limbs.Add(limb);
        return limb;
    }

    static string LimbLabel(string name) => name switch
    {
        "LeftArm" => "左腕",
        "RightArm" => "右腕",
        "LeftLeg" => "左足",
        "RightLeg" => "右足",
        _ => name,
    };

    /// <summary>縦書きで出す部位名（limbLabelTexts：画面の左上・右上・左下・右下）</summary>
    string LimbLabelText(string name)
    {
        int i = name switch { "LeftArm" => 0, "RightArm" => 1, "LeftLeg" => 2, "RightLeg" => 3, _ => -1 };
        return limbLabelTexts != null && i >= 0 && i < limbLabelTexts.Length ? limbLabelTexts[i] : null;
    }

    Limb FindLimb(string name) => limbs.Find(l => l.name == name);

    /// <summary>部位の最大体力（playerstatus：1 左腕 / 2 左足 / 3 右腕 / 4 右足）</summary>
    float MaxHpOf(string name) => name switch
    {
        "LeftArm" => hpLeftArm,
        "LeftLeg" => hpLeftLeg,
        "RightArm" => hpRightArm,
        "RightLeg" => hpRightLeg,
        _ => 25f,
    };

    /// <summary>特殊ノードの札の文字</summary>
    string TagOf(int type, string limb)
    {
        if (IsLimbType(type)) return LimbLabel(string.IsNullOrEmpty(limb) ? RushNodeTypes.LimbOf(type) : limb);
        return type switch
        {
            TypeFast => "迅速",
            TypeHeavy => "重圧",
            TypeStop => "停滞",
            TypeCross => "交錯",
            TypeAddLine => "造線",
            _ => "",
        };
    }

    /// <summary>出現時のゲージの大きさ（nodestatus の hp。交錯ノードは固定値）</summary>
    float StartGaugeOf(int type) => type == TypeCross ? crossGauge : StatusOf(type).hp;

    /// <summary>ノード生成（Canvas の nodeLayer の下に UI Image として作る。レベルの区切りは nodestatus。交錯ノードはゲージ固定）</summary>
    RushModeNode CreateNode(ProblemNode pn)
    {
        var st = StatusOf(pn.type);
        var n = RushModeNode.Create(nodeLayer, pn.kind, pn.gauge, font);
        n.SetLevelThresholds(st.goodMin, st.badMin);
        if (pn.type == TypeCross) n.LockGauge(crossGauge);
        n.SetTag(TagOf(pn.type, pn.limb));
        return n;
    }

    void BuildLines()
    {
        // ルール2 の禁止範囲（中央の円の中）。普段は透明で、触れたときだけ赤く点滅
        // 女の子（centerImage）のすぐ後ろに置く
        Transform zoneParent = centerImage != null ? centerImage.transform.parent : lineLayer;
        centerZone = UIShapes.CreateImage(zoneParent, "CenterForbidden", circleCenter,
                                          Vector2.one * circleRadius * 2f, UIShapes.Circle, Color.clear);
        if (centerImage != null) centerZone.transform.SetSiblingIndex(centerImage.transform.GetSiblingIndex());

        float lArm = 180f - armAngle, lLeg = 180f - legAngle;   // 左側の角度
        float rArm = armAngle, rLeg = legAngle;                 // 右側の角度

        MakeLine("TopLeft", leftArm, new List<Vector2> { new Vector2(-960, 540), leftArm.pos });
        MakeLine("TopRight", rightArm, new List<Vector2> { new Vector2(960, 540), rightArm.pos });
        MakeLine("BottomLeft", leftLeg, new List<Vector2> { new Vector2(-960, -540), leftLeg.pos });
        MakeLine("BottomRight", rightLeg, new List<Vector2> { new Vector2(960, -540), rightLeg.pos });

        // 中央の円の線 ⑦（180° → 左腕）・⑧（0° → 右足）。時計回り（角度が減る方向）に進む
        var al = new List<Vector2> { CirclePt(180f) };
        AddArcPoints(al, 180f, lArm);
        var arcLeft = MakeLine("ArcLeft", leftArm, al);
        arcLeft.spawnable = false;

        var ar = new List<Vector2> { CirclePt(0f) };
        AddArcPoints(ar, 0f, rLeg);
        var arcRight = MakeLine("ArcRight", rightLeg, ar);
        arcRight.spawnable = false;

        // 左右中間の直線 ②⑤ → 円に当たったら ⑦⑧ に合流（足の欠損で直線だけ消える）
        var middleLeft = MakeLine("MiddleLeft", leftArm, new List<Vector2> { new Vector2(-960, circleCenter.y), CirclePt(180f) });
        middleLeft.next = arcLeft;
        middleLeft.nextDist = 0f;

        var middleRight = MakeLine("MiddleRight", rightLeg, new List<Vector2> { new Vector2(960, circleCenter.y), CirclePt(0f) });
        middleRight.next = arcRight;
        middleRight.nextDist = 0f;

        // 円の残り（左下・右上）も基本線。時計回りに進んで ⑦⑧ に合流
        var lowLeft = new List<Vector2> { CirclePt(lLeg) };
        AddArcPoints(lowLeft, lLeg, 180f);                      // 左足 → 180°
        var arcLL = MakeLine("ArcLowerLeft", leftArm, lowLeft);
        arcLL.spawnable = false;
        arcLL.next = arcLeft;
        arcLL.nextDist = 0f;                                    // 180° の点

        var upRight = new List<Vector2> { CirclePt(rArm) };
        AddArcPoints(upRight, rArm, 0f);                        // 右腕 → 0°
        var arcUR = MakeLine("ArcUpperRight", rightLeg, upRight);
        arcUR.spawnable = false;
        arcUR.next = arcRight;
        arcUR.nextDist = 0f;                                    // 0° の点

        // 欠損時の流れ先（時計回りで次の部位へ）
        //   右腕欠損 → 右上の円弧 → 右中間の円弧 → 右足
        //   左足欠損 → 左下の円弧 → 左中間の円弧 → 左腕
        //   左腕・右足は欠損時に上下の円弧を追加（LoseLimb）
        rightArm.overflow = arcUR;
        leftLeg.overflow = arcLL;
    }

    BasicLine MakeLine(string name, Limb target, List<Vector2> pts, int visibleSegments = -1)
    {
        var l = new BasicLine { name = name, target = target };
        l.pts.AddRange(pts);
        l.Bake();
        int segs = visibleSegments < 0 ? pts.Count - 1 : visibleSegments;
        for (int i = 0; i < segs; i++)
            l.visuals.Add(UIShapes.CreateLine(lineLayer, pts[i], pts[i + 1], LineThickness, LineColor, name));
        lines.Add(l);
        return l;
    }

    /// <summary>欠損した部位 from から時計回りに to まで続く円弧の基本線を追加</summary>
    void AddOverflowArc(Limb from, Limb to, float fromDeg, float toDeg, string name)
    {
        var pts = new List<Vector2> { CirclePt(fromDeg) };
        AddArcPoints(pts, fromDeg, toDeg);
        var l = MakeLine(name, to, pts);
        l.spawnable = false;
        from.overflow = l;
    }

    /// <summary>円周上の点（角度は度。右=0、反時計回りが正）</summary>
    public Vector2 CirclePt(float deg)
    {
        float r = deg * Mathf.Deg2Rad;
        return circleCenter + new Vector2(Mathf.Cos(r), Mathf.Sin(r)) * circleRadius;
    }

    int ArcSegCount(float spanDeg) => Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(spanDeg) / 360f * Mathf.Max(8, arcSegments)));

    /// <summary>from → to の円弧上の点を追加（from 自体は含まない）</summary>
    void AddArcPoints(List<Vector2> list, float fromDeg, float toDeg)
    {
        int n = ArcSegCount(toDeg - fromDeg);
        for (int i = 1; i <= n; i++) list.Add(CirclePt(Mathf.Lerp(fromDeg, toDeg, (float)i / n)));
    }

    void BuildUI()
    {
        // ルール3：画面の端の赤枠（普段は透明）
        float m = startEdgeMargin;
        foreach (var (name, pos, size) in new[] {
            ("EdgeTop", new Vector2(0, 540 - m * 0.5f), new Vector2(1920, m)),
            ("EdgeBottom", new Vector2(0, -540 + m * 0.5f), new Vector2(1920, m)),
            ("EdgeLeft", new Vector2(-960 + m * 0.5f, 0), new Vector2(m, 1080 - m * 2f)),
            ("EdgeRight", new Vector2(960 - m * 0.5f, 0), new Vector2(m, 1080 - m * 2f)) })
            edgeFrame.Add(UIShapes.CreateImage(uiLayer, name, pos, size, UIShapes.White, Color.clear));

        // 置けないときの ?
        crossMark = UIShapes.CreateRect(uiLayer, "CrossMark", Vector2.zero, Vector2.one * crossMarkSize);
        crossBars = new Image[2];
        for (int i = 0; i < 2; i++)
        {
            crossBars[i] = UIShapes.CreateImage(crossMark, "Bar" + i, Vector2.zero, new Vector2(crossMarkSize, crossMarkSize * 0.16f), UIShapes.White, violationColor);
            crossBars[i].rectTransform.localRotation = Quaternion.Euler(0, 0, i == 0 ? 45f : -45f);
        }
        crossMark.gameObject.SetActive(false);

        // 右上：スコア
        scoreText = UIShapes.CreateText(uiLayer, "Score", "", font, 40, Color.white, TextAnchor.UpperRight,
                                        new Vector2(700, 525), new Vector2(400, 50), new Vector2(1f, 1f));

        // 左上：残り時間＋状態
        timerText = UIShapes.CreateText(uiLayer, "Timer", "", font, 40, Color.white, TextAnchor.UpperLeft,
                                        new Vector2(-940, 528), new Vector2(500, 50), new Vector2(0f, 1f));
        statusText = UIShapes.CreateText(uiLayer, "Status", "", font, 22, new Color(1, 1, 1, 0.8f), TextAnchor.UpperLeft,
                                         new Vector2(-940, 476), new Vector2(600, 120), new Vector2(0f, 1f));

        // 上中央：硬さボタン 1 / 2 / 3（造線が「通過回数」で消えるときだけ。ラッシュ＝秒数で消える場合は不要）
        for (int i = 0; i < (vanishMode == VanishMode.Count ? 3 : 0); i++)
        {
            int hardness = i + 1;
            var btn = CreateButton("Hardness" + hardness, new Vector2(-110 + i * 110, 512), new Vector2(100, 38), BtnOff);
            Sprite hs = HardnessSprite(i);
            if (hs != null)
            {
                var bimg = (Image)btn.targetGraphic;
                bimg.sprite = hs;
                bimg.preserveAspect = true;
            }
            else
            {
                for (int d = 0; d < hardness; d++)
                {
                    float x = (d - (hardness - 1) * 0.5f) * 22f;
                    UIShapes.CreateImage(btn.transform, "Dot", new Vector2(x, 0), new Vector2(16, 16), UIShapes.Circle, Color.white);
                }
            }
            btn.onClick.AddListener(() => SelectHardness(hardness));
            hardnessButtons.Add(btn);
        }

        // 実行ボタン：ラッシュでは使わないので作るだけ作って隠す（SetRouteInteractable が参照するため）
        executeButton = CreateButton("Execute", new Vector2(0, 466), new Vector2(70, 38), BtnOff);
        executeButton.gameObject.SetActive(false);

        // 下：造線ゲージ
        Vector2 barPos = new Vector2(0, -505);
        Vector2 barSize = new Vector2(1000, 38);
        if (lineGaugeFrameSprite != null)
            gaugeBorder = UIShapes.CreateImage(uiLayer, "GaugeBorder", barPos, barSize + new Vector2(8, 8), lineGaugeFrameSprite, Color.white);
        else
        {
            gaugeBorder = UIShapes.CreateImage(uiLayer, "GaugeBorder", barPos, barSize + new Vector2(8, 8), UIShapes.White, new Color(0.35f, 0.65f, 0.9f));
            UIShapes.CreateImage(uiLayer, "GaugeBg", barPos, barSize, UIShapes.White, new Color(0.08f, 0.1f, 0.14f));
        }
        gaugePreviewFill = CreateFill("GaugePreview", barPos, barSize, Color.white, Image.OriginHorizontal.Left);   // 色は TickGaugePreviewColor で白?黒
        gaugeFill = CreateFill("GaugeFill", barPos, barSize, Color.white, Image.OriginHorizontal.Left);
        if (lineGaugeFillSprite != null) gaugeFill.sprite = lineGaugeFillSprite;
        gaugeLostFill = CreateFill("GaugeLost", barPos, barSize, new Color(0.45f, 0.05f, 0.05f), Image.OriginHorizontal.Right);
        gaugeText = UIShapes.CreateText(uiLayer, "GaugeText", "", font, 26, new Color(0.1f, 0.1f, 0.1f), TextAnchor.MiddleCenter,
                                        barPos, barSize, new Vector2(0.5f, 0.5f));
        gaugeText.gameObject.AddComponent<Outline>().effectColor = new Color(1, 1, 1, 0.9f);

        // 描画中の補助
        startMarker = UIShapes.CreateImage(uiLayer, "DrawStart", Vector2.zero, new Vector2(16, 16), UIShapes.Circle, Color.white);
        startMarker.gameObject.SetActive(false);
        hintText = UIShapes.CreateText(uiLayer, "Hint", "", font, 22, InvalidCol, TextAnchor.LowerLeft,
                                       Vector2.zero, new Vector2(400, 30), new Vector2(0f, 0f));
        hintText.gameObject.AddComponent<Outline>().effectColor = Color.black;

        garbleTexts.Add(scoreText); garbleTexts.Add(timerText); garbleTexts.Add(statusText); garbleTexts.Add(gaugeText);

        SelectHardness(1);
        SetRouteInteractable(false);
        UpdateGaugeUI(0f);
        UpdateScore();
    }

    Image CreateFill(string name, Vector2 pos, Vector2 size, Color c, Image.OriginHorizontal origin)
    {
        var img = UIShapes.CreateImage(uiLayer, name, pos, size, UIShapes.White, c);
        img.type = Image.Type.Filled;
        img.fillMethod = Image.FillMethod.Horizontal;
        img.fillOrigin = (int)origin;
        return img;
    }

    Button CreateButton(string name, Vector2 pos, Vector2 size, Color color)
    {
        var img = UIShapes.CreateImage(uiLayer, name, pos, size, UIShapes.White, color);
        img.raycastTarget = true;
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        var cb = btn.colors;
        cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
        btn.colors = cb;
        return btn;
    }

    // ======================= ラッシュ進行 =======================

    IEnumerator RushLoop()
    {
        CurrentPhase = Phase.Route;   // ラッシュでは Route を「プレイ中」（造線を引ける状態）として使う
        rushElapsed = 0f;
        levelIndex = -1;
        currentLevel = null;
        transStart = -999f; transLength = 0f;
        spawnCount = 0;
        timeLeft = rushSeconds;
        nextSpawn = firstSpawnDelay;
        SetRouteInteractable(true);
        rushSpawner.StopWhenEmpty = clearWhenNodesExhausted;
        bool allOut = false;

        while (timeLeft > 0f && !allOut)   // 時間（Rush Seconds）が 0 になるか、ノードを出し切ったら終わり
        {
            if (CurrentPhase == Phase.GameOver) yield break;
            if (freeze) { yield return null; continue; }   // 欠損ズーム演出中は時間も出現も止める
            float dt = Time.deltaTime;
            timeLeft = Mathf.Max(0f, timeLeft - dt);
            rushElapsed += dt;

            UpdateRushLevel();

            nextSpawn -= dt;
            while (nextSpawn <= 0f)
            {
                SpawnRush();
                float j = 1f + Random.Range(-spawnJitter, spawnJitter);
                nextSpawn += Mathf.Max(0.2f, EffectiveInterval * j);
                if (clearWhenNodesExhausted && levelIndex >= rushSpawner.Levels.Count - 1 && rushSpawner.IsExhausted(currentLevel))
                {
                    allOut = true;   // 最後のレベルのノードも出し終えた
                    Debug.Log($"<color=#ffd24a>[ラッシュ] 経過 {rushElapsed:0.0}s：ノードをすべて出し終えました（{spawnCount}個）。流れているノードが回収されたらクリアです</color>");
                    break;
                }
            }

            UpdateMoving(dt);
            yield return null;
        }

        // 時間切れ／ノードを出し終えた：新しいノードは出さず、流れているノードが回収されるまで待つ
        CurrentPhase = Phase.Execute;
        SetRouteInteractable(false);
        if (drawing) CancelDrawing();
        while (moving.Count > 0)
        {
            if (CurrentPhase == Phase.GameOver) yield break;
            if (freeze) { yield return null; continue; }
            UpdateMoving(Time.deltaTime);
            yield return null;
        }
        while (zoomRunning || gameOverPending) yield return null;   // 最後のノードで欠損したときは、ズームとゲームオーバーを先に済ませる
        if (CurrentPhase == Phase.GameOver) yield break;
        SaveSpawnLog();
        yield return new WaitForSeconds(0.8f);
        if (CurrentPhase == Phase.GameOver) yield break;
        StageClear();
    }

    /// <summary>経過時間から今のレベルを決め、速度倍率を反映</summary>
    void UpdateRushLevel()
    {
        var lv = rushSpawner.Levels;
        int idx = 0;
        for (int i = 0; i < lv.Count; i++) if (rushElapsed >= lv[i].startTime) idx = i;
        if (idx != levelIndex)
        {
            bool first = currentLevel == null;
            // 遷移の出発点は「今の（途中かもしれない）値」
            transFromSpeed = first ? lv[idx].speedRate : speedRate;
            transFromInterval = first ? lv[idx].interval : EffectiveInterval;
            levelIndex = idx;
            currentLevel = lv[idx];
            transStart = rushElapsed;
            transLength = first ? 0f : (currentLevel.transition >= 0f ? currentLevel.transition : levelTransitionSeconds);
            problemIndex = idx;   // 出現ログの「問題」列にはレベルの番号を入れる
            if (logGroupChange)
            {
                int prevGroup = idx > 0 ? lv[idx - 1].group : -1;
                Debug.Log($"<color=#ffd24a>[ラッシュ] ━━━━ 経過 {rushElapsed:0.0}s：LEVEL {currentLevel.level} 開始 ／ ノードグループ {(first ? "" : prevGroup + " → ")}{currentLevel.group}  {rushSpawner.GroupSummary(currentLevel.group)} ━━━━</color>");
            }
            Debug.Log($"[ラッシュ] LEVEL {currentLevel.level}  速度×{currentLevel.speedRate:0.00}  間隔 {currentLevel.interval:0.0}s  （{transLength:0.#}秒かけて遷移）");
        }
        // 速度は遷移中ずっとなめらかに変える（既に流れているノードも同じ倍率で動く）
        speedRate = Mathf.Lerp(transFromSpeed, currentLevel.speedRate, TransitionT());
    }

    /// <summary>CSV のグループからランダムに選んで 1 回出現（同時出現は 2 個）</summary>
    float SnapR => snapRadius * Mathf.Max(1f, snapRadiusScale);

    void SpawnRush()
    {
        var leftLines = new List<int>();
        var rightLines = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (!l.alive || !l.spawnable) continue;   // 円弧からは出さない
            if (l.name.EndsWith("Left")) leftLines.Add(i);
            else if (l.name.EndsWith("Right")) rightLines.Add(i);
        }

        foreach (var sp in rushSpawner.Next(currentLevel, leftLines, rightLines))
        {
            spawnCount++;
            if (logGroupChange)
                Debug.Log($"<color=#{ColorUtility.ToHtmlStringRGB(spawnLogColor)}>[出現] #{spawnCount}  LEVEL {currentLevel.level}／グループ {currentLevel.group}（{rushSpawner.DrawnInGroup}/{rushSpawner.GroupDrawSize}個目）  type{sp.type} {RushNodeTypes.Name(sp.type)}  {(sp.bad ? "悪性" : "良性")}  {lines[sp.line].name}</color>");
            SpawnMoving(new ProblemNode
            {
                line = sp.line,
                kind = sp.bad ? RushModeNode.Kind.Bad : RushModeNode.Kind.Good,
                gauge = StartGaugeOf(sp.type),
                time = rushElapsed,
                order = spawnCount,
                type = sp.type,
                limb = RushNodeTypes.LimbOf(sp.type)   // 帰属ノード(6?9)の対応部位。それ以外は ""
            });
        }
    }

    // ======================= 造線の描画 =======================

    static bool ClickMode => GameSettings.Operation == GameSettings.OperationType.Click;

    void HandleDrawingInput()
    {
        Vector2 p = MouseLocal();

        if (RightDown())
        {
            if (drawing) CancelDrawing();   // 引いている途中の取り消しだけ。引き終えた造線は右クリックでは消せない
            return;
        }

        bool begunNow = false;
        if (!drawing && LeftDown() && !PointerOverUI())
        {
            TryBeginDraw(p);
            begunNow = drawing;
        }

        if (!drawing) return;

        var e = EvaluateDraw(p);
        lastEval = e;
        hasEval = true;
        ShowPreview(e);

        if (ClickMode)
        {
            // クリック：2 回目のクリックで確定。基本線以外（ボタン含む）をクリックしたら解除
            if (begunNow || !LeftDown()) return;
            if (e.valid) { CommitDraw(e); CancelDrawing(); }
            else if (!e.onLine || PointerOverUI()) CancelDrawing();
            // 基本線の上だが禁止ルールに触れている → そのまま（点滅を見て置き直せる）
        }
        else if (LeftUp())
        {
            // ドラッグ&ドロップ：離したところで確定（置けなければ解除）
            if (e.valid) CommitDraw(e);
            CancelDrawing();
        }
    }

    void TryBeginDraw(Vector2 p)
    {
        BasicLine best = null;
        float bestD = SnapR, bestAlong = 0f;
        Vector2 bestPt = Vector2.zero;
        foreach (var l in lines)
        {
            if (!l.alive) continue;
            float d = l.Closest(p, out var pt, out var along);
            if (d <= bestD) { bestD = d; best = l; bestPt = pt; bestAlong = along; }
        }
        if (best == null) return;

        // ルール3：画面の端（赤枠）からは始められない
        if (Mathf.Abs(bestPt.x) > 960f - startEdgeMargin || Mathf.Abs(bestPt.y) > 540f - startEdgeMargin)
        {
            edgeFrameTime = edgeFrameSeconds;
            ShowCross(p);
            FlashHint(bestPt, "設置禁止範囲です");
            return;
        }

        // ルール5：既存の造線の端の開始禁止範囲（触れた範囲を 1 秒点滅）
        flashForbidden.Clear();
        foreach (var d in drawnLines)
            if (Vector2.Distance(bestPt, d.a) < forbiddenRadius || Vector2.Distance(bestPt, d.b) < forbiddenRadius)
                flashForbidden.Add(d);
        if (flashForbidden.Count > 0)
        {
            flashForbiddenTime = 1f;
            ShowCross(p);
            FlashHint(bestPt, "開始禁止範囲です");
            return;
        }

        drawing = true;
        drawStartLine = best;
        drawStartDist = bestAlong;
        drawStart = bestPt;
        startMarker.gameObject.SetActive(true);
        startMarker.rectTransform.anchoredPosition = bestPt;
    }

    DrawEval EvaluateDraw(Vector2 mouse) =>
        endPointMode == EndPointMode.Extend ? EvaluateExtend(mouse) : EvaluateOnCursor(mouse);

    string DropHere => ClickMode ? "別の基本線の上でクリック" : "別の基本線の上で離してください";

    /// <summary>
    /// 終点 = カーソルの下の基本線（snapRadius 以内）。
    /// 始点→終点の間で 基本線を跨ぐ（ルール1）/ 中央の円を通る（ルール2）/ 造線を跨ぐ（ルール4）/ ゲージ不足（ルール6）なら置けない
    /// </summary>
    DrawEval EvaluateOnCursor(Vector2 mouse)
    {
        var e = new DrawEval { end = mouse, valid = false, reason = DropHere };
        Vector2 s = drawStart;

        // 終点：始点の線以外で一番近い基本線（同じ点に複数の線が集まる所でも別の線を選べるように）
        BasicLine best = null;
        float bestD = SnapR, bestAlong = 0f;
        Vector2 bestPt = mouse;
        bool nearStartLine = false;
        foreach (var l in lines)
        {
            if (!l.alive) continue;
            float d = l.Closest(mouse, out var pt, out var along);
            if (d > SnapR) continue;
            if (l == drawStartLine) { nearStartLine = true; continue; }
            if (d <= bestD) { bestD = d; best = l; bestPt = pt; bestAlong = along; }
        }
        if (best == null)
        {
            if (nearStartLine) { e.onLine = true; e.reason = "同じ基本線には繋げません"; }
            // 終点が基本線の上でなくても、書けない所（基本線・造線・中央・ゲージ切れ）までは線が伸びない
            BlockReach(s, mouse, ref e);
            return e;
        }

        e.onLine = true;
        e.end = bestPt;
        e.length = Vector2.Distance(s, bestPt);
        e.cost = e.length / pixelsPerMeter * costPerMeter;
        if (e.length < minLineLength) { e.reason = "短すぎます"; return e; }

        // 書けない所には線が伸びない：基本線・造線を跨ぐ手前、中央の円の手前、ゲージが足りなくなる手前で止まる
        if (BlockReach(s, bestPt, ref e)) return e;

        e.valid = true;
        e.endLine = best;
        e.endDist = bestAlong;
        e.reason = "";
        return e;
    }

    /// <summary>
    /// 始点 s から target へ線を伸ばすとき、書けない所があれば、その手前で線を止める（e.end をそこまで縮める）。
    /// 書けない所 = 基本線を跨ぐ / 造線を跨ぐ / 中央の円の中 / 造線ゲージが足りなくなる所。止めたら true
    /// </summary>
    bool BlockReach(Vector2 s, Vector2 target, ref DrawEval e)
    {
        const float ignoreEnds = 6f, back = 2f;
        float full = Vector2.Distance(s, target);
        if (full < 0.01f) return false;
        float stopAt = full; int kind = 0; BasicLine bl = null; DrawnLine bd = null;

        foreach (var l in lines)
        {
            if (!l.alive) continue;
            for (int i = 1; i < l.pts.Count; i++)
            {
                if (!SegSeg(s, target, l.pts[i - 1], l.pts[i], out float t, out _)) continue;
                float a = t * full;
                if (a < ignoreEnds || a > full - ignoreEnds || a >= stopAt) continue;
                stopAt = a; kind = 1; bl = l;
            }
        }
        foreach (var d in drawnLines)
        {
            if (!SegSeg(s, target, d.a, d.b, out float t, out _)) continue;
            float a = t * full;
            if (a < ignoreEnds || a > full - ignoreEnds || a >= stopAt) continue;
            stopAt = a; kind = 2; bd = d; bl = null;
        }
        if (FirstCenterHit(s, target, out float ca) && ca < stopAt) { stopAt = ca; kind = 3; bl = null; bd = null; }
        // ルール3：画面の端（赤枠）の中へは伸ばせない。始点は枠の外なので、枠に入る手前で止める
        {
            float m = startEdgeMargin, ex = 960f - m, ey = 540f - m;
            Vector2 d0 = target - s;
            if (Mathf.Abs(s.x) <= ex && Mathf.Abs(s.y) <= ey)
            {
                float tx = d0.x > 0.0001f ? (ex - s.x) / d0.x : d0.x < -0.0001f ? (-ex - s.x) / d0.x : float.MaxValue;
                float ty = d0.y > 0.0001f ? (ey - s.y) / d0.y : d0.y < -0.0001f ? (-ey - s.y) / d0.y : float.MaxValue;
                float te = Mathf.Min(tx, ty);
                if (te < 1f && te * full < stopAt) { stopAt = te * full; kind = 5; bl = null; bd = null; }
            }
        }
        float maxLen = lineGauge / Mathf.Max(0.0001f, costPerMeter) * pixelsPerMeter;   // ゲージで引ける最大の長さ
        if (full > maxLen + 0.01f && maxLen < stopAt) { stopAt = maxLen; kind = 4; bl = null; bd = null; }

        if (kind == 0) return false;
        float L = Mathf.Max(0f, stopAt - back);
        Vector2 dir = (target - s) / full;
        e.end = s + dir * L;
        e.length = L;
        e.cost = L / pixelsPerMeter * costPerMeter;
        e.valid = false;
        e.onLine = false;
        e.crossedLine = kind == 1 ? bl : null;
        e.crossedDrawn = kind == 2 ? bd : null;
        e.hitCenter = kind == 3;
        e.hitGauge = kind == 4;
        e.hitEdge = kind == 5;
        e.reason = kind == 5 ? "設置禁止範囲です" : kind == 1 ? "基本線を跨いで書けません" : kind == 2 ? "造線を跨いで書けません" : kind == 3 ? "中央には書けません" : "造線ゲージが足りません";
        return true;
    }

    /// <summary>ルール2：始点 a から b へ進んで、中央の設置禁止範囲に最初に入る位置（a からの距離）</summary>
    bool FirstCenterHit(Vector2 a, Vector2 b, out float along)
    {
        along = 0f;
        if (!forbidCenter) return false;
        float r = circleRadius * centerForbiddenRate;
        if (DistPointSeg(circleCenter, a, b) >= r) return false;
        bool topOpen = !lines.Exists(l => l.alive && l.name == "TopArc");
        bool bottomOpen = !lines.Exists(l => l.alive && l.name == "BottomArc");
        float armY = circleCenter.y + circleRadius * Mathf.Sin(armAngle * Mathf.Deg2Rad);
        float legY = circleCenter.y + circleRadius * Mathf.Sin(legAngle * Mathf.Deg2Rad);
        float len = Vector2.Distance(a, b);
        int steps = Mathf.Max(2, Mathf.CeilToInt(len / 4f));
        for (int i = 1; i < steps; i++)
        {
            Vector2 p = Vector2.Lerp(a, b, (float)i / steps);
            if ((p - circleCenter).sqrMagnitude >= r * r) continue;
            if (topOpen && p.y > armY) continue;
            if (bottomOpen && p.y < legY) continue;
            along = len * i / steps;
            return true;
        }
        return false;
    }

    /// <summary>
    /// ルール2：線分が中央の設置禁止範囲を通るか。
    /// 禁止範囲 = 円（半径 × centerForbiddenRate）の中。ただし ⑨（上の円弧）がまだ無い間は両腕より上の部分、
    /// ⑩（下の円弧）がまだ無い間は両足より下の部分は通れる（人体図を跨いで左右を結べる）
    /// </summary>
    bool CrossesCenter(Vector2 a, Vector2 b)
    {
        if (!forbidCenter) return false;
        float r = circleRadius * centerForbiddenRate;
        if (DistPointSeg(circleCenter, a, b) >= r) return false;   // 円にかすりもしない

        bool topOpen = !lines.Exists(l => l.alive && l.name == "TopArc");
        bool bottomOpen = !lines.Exists(l => l.alive && l.name == "BottomArc");
        float armY = circleCenter.y + circleRadius * Mathf.Sin(armAngle * Mathf.Deg2Rad);
        float legY = circleCenter.y + circleRadius * Mathf.Sin(legAngle * Mathf.Deg2Rad);

        float len = Vector2.Distance(a, b);
        int steps = Mathf.Max(2, Mathf.CeilToInt(len / 4f));
        for (int i = 1; i < steps; i++)
        {
            Vector2 p = Vector2.Lerp(a, b, (float)i / steps);
            if ((p - circleCenter).sqrMagnitude >= r * r) continue;
            if (topOpen && p.y > armY) continue;
            if (bottomOpen && p.y < legY) continue;
            return true;
        }
        return false;
    }

    /// <summary>プロト：始点から mouse 方向へ伸ばした直線が最初に触れる線を調べる</summary>
    DrawEval EvaluateExtend(Vector2 mouse)
    {
        var e = new DrawEval { end = mouse, valid = false };
        Vector2 s = drawStart;
        Vector2 dir = mouse - s;
        float len = dir.magnitude;
        if (len < 1f) { e.end = s; e.reason = ""; return e; }

        Vector2 n = dir / len;
        float reach = len + SnapR;
        Vector2 far = s + n * reach;
        const float ignoreNearStart = 6f;

        float bestAlong = float.MaxValue;
        int hitKind = 0;               // 0=なし 1=基本線 2=跨げない
        BasicLine hitLine = null;
        float hitLineDist = 0f;

        foreach (var l in lines)
        {
            if (!l.alive) continue;
            for (int i = 1; i < l.pts.Count; i++)
            {
                if (!SegSeg(s, far, l.pts[i - 1], l.pts[i], out float t, out float u)) continue;
                float along = t * reach;
                if (along < ignoreNearStart || along >= bestAlong) continue;
                bestAlong = along; hitKind = 1; hitLine = l;
                hitLineDist = l.cum[i - 1] + (l.cum[i] - l.cum[i - 1]) * u;
            }
        }
        DrawnLine hitDrawn = null;
        foreach (var d in drawnLines)
        {
            if (!SegSeg(s, far, d.a, d.b, out float t, out _)) continue;
            float along = t * reach;
            if (along < ignoreNearStart || along >= bestAlong) continue;
            bestAlong = along; hitKind = 2; hitLine = null; hitDrawn = d;
        }

        if (hitKind == 0) { e.end = mouse; e.reason = "別の基本線まで伸ばしてください"; return e; }

        e.onLine = hitKind == 1;
        e.end = s + n * bestAlong;
        e.length = bestAlong;
        e.cost = bestAlong / pixelsPerMeter * costPerMeter;
        e.crossedDrawn = hitDrawn;
        e.hitCenter = hitKind == 1 && CrossesCenter(s, e.end);
        e.hitGauge = e.cost > lineGauge + 0.001f;

        if (hitKind == 2) { e.reason = "造線を跨いで書けません"; return e; }
        if (hitLine == drawStartLine) { e.reason = "同じ基本線には繋げません"; return e; }
        if (bestAlong < minLineLength) { e.reason = "短すぎます"; return e; }
        if (e.hitCenter) { e.reason = "中央には書けません"; return e; }
        if (e.hitGauge) { e.reason = "造線ゲージが足りません"; return e; }

        e.valid = true;
        e.endLine = hitLine;
        e.endDist = hitLineDist;
        e.reason = "";
        return e;
    }

    void ShowPreview(DrawEval e)
    {
        // 確定できる = 白 / 置けない = 灰色（禁止ルールに触れた所は UpdateViolationVisuals で赤く点滅）
        Color c = e.valid ? Color.white : unplaceableColor;
        if (e.hitEdge) edgeFrameTime = edgeFrameSeconds;   // 画面の端に入ろうとしている間は、赤枠を出し続ける
        DrawDashed(drawStart, e.end, c);
        startMarker.color = c;

        hintText.text = e.valid ? "" : e.reason;   // 置けるときの「-341」のような消費量の文字は出さない
        hintText.color = e.valid ? new Color(1f, 0.75f, 0.4f) : e.Forbidden ? InvalidCol : unplaceableColor;
        hintText.rectTransform.anchoredPosition = e.end + new Vector2(14, 10);

        UpdateGaugeUI(e.valid ? e.cost : 0f);
    }

    void CommitDraw(DrawEval e)
    {
        CreateDrawnLine(drawStart, e.end, drawStartLine, e.endLine, drawStartDist, e.endDist,
                        e.length, e.cost, SelectedHardness, false);
        lineGauge -= e.cost;
    }

    /// <summary>造線を作って登録（プレイヤーの造線・造線ノードの造線で共通）</summary>
    DrawnLine CreateDrawnLine(Vector2 a, Vector2 b, BasicLine lineA, BasicLine lineB, float distA, float distB,
                              float length, float cost, int hardness, bool auto)
    {
        var d = new DrawnLine
        {
            a = a,
            b = b,
            lineA = lineA,
            lineB = lineB,
            distA = distA,
            distB = distB,
            length = length,
            cost = cost,
            remaining = Mathf.Max(1, hardness),
            lifeLeft = vanishSeconds,
            state = DrawnState.Solid,
            auto = auto
        };

        d.root = UIShapes.CreateRect(drawnLayer, "DrawnLine", Vector2.zero, Vector2.zero);

        // 開始禁止範囲の表示（プレイ中のみ）
        d.forbiddenGroup = new GameObject("Forbidden", typeof(RectTransform));
        d.forbiddenGroup.transform.SetParent(d.root, false);
        foreach (var pt in new[] { d.a, d.b })
        {
            d.forbiddenImages.Add(UIShapes.CreateImage(d.forbiddenGroup.transform, "Area", pt, Vector2.one * forbiddenRadius * 2f, UIShapes.Circle, new Color(0.8f, 0.3f, 0.3f, 0.12f)));
            d.forbiddenImages.Add(UIShapes.CreateImage(d.forbiddenGroup.transform, "Ring", pt, Vector2.one * forbiddenRadius * 2f, UIShapes.Ring, new Color(0.85f, 0.4f, 0.4f, 0.5f)));
        }
        foreach (var img in d.forbiddenImages) d.forbiddenColors.Add(img.color);

        d.body = UIShapes.CreateLine(d.root, d.a, d.b, DrawnThickness, auto ? AutoDrawnColor : DrawnColor, "Body");

        Vector2 mid = (d.a + d.b) * 0.5f;
        UIShapes.CreateImage(d.root, "LabelBg", mid, new Vector2(30, 30), UIShapes.Circle, new Color(0.1f, 0.2f, 0.3f, 0.9f));
        d.label = UIShapes.CreateText(d.root, "Label", "", font, 20, Color.white, TextAnchor.MiddleCenter,
                                      mid, new Vector2(30, 30), new Vector2(0.5f, 0.5f));

        drawnLines.Add(d);
        RefreshDrawnState(d);
        return d;
    }

    void CancelDrawing()
    {
        drawing = false;
        hasEval = false;
        startMarker.gameObject.SetActive(false);
        hintText.text = "";
        foreach (var img in dashPool) img.gameObject.SetActive(false);
        UpdateGaugeUI(0f);
    }

    void TryDeleteDrawn(Vector2 p)
    {
        for (int i = drawnLines.Count - 1; i >= 0; i--)
        {
            var d = drawnLines[i];
            if (d.auto) continue;   // 造線ノードの造線は消せない
            if (DistPointSeg(p, d.a, d.b) <= 14f) { RemoveDrawn(d); return; }
        }
    }

    void DrawDashed(Vector2 a, Vector2 b, Color c)
    {
        const float dash = 14f, gap = 9f;
        float len = Vector2.Distance(a, b);
        Vector2 n = len > 0.001f ? (b - a) / len : Vector2.zero;
        int count = Mathf.CeilToInt(len / (dash + gap));
        while (dashPool.Count < count)
            dashPool.Add(UIShapes.CreateLine(uiLayer, Vector2.zero, Vector2.right, 4f, Color.white, "Dash"));

        for (int i = 0; i < dashPool.Count; i++)
        {
            var img = dashPool[i];
            if (i >= count) { img.gameObject.SetActive(false); continue; }
            float s0 = i * (dash + gap);
            float s1 = Mathf.Min(s0 + dash, len);
            img.gameObject.SetActive(true);
            img.color = c;
            UIShapes.SetLine(img, a + n * s0, a + n * s1, 4f, false);
        }
    }

    /// <summary>? を一瞬（0.6 秒）出す</summary>
    void ShowCross(Vector2 at) { crossTime = 0.6f; crossPos = at; }

    Coroutine hintRoutine;
    void FlashHint(Vector2 at, string msg)
    {
        if (hintRoutine != null) StopCoroutine(hintRoutine);
        hintRoutine = StartCoroutine(FlashHintCo(at, msg));
    }

    IEnumerator FlashHintCo(Vector2 at, string msg)
    {
        hintText.text = msg;
        hintText.color = InvalidCol;
        hintText.rectTransform.anchoredPosition = at + new Vector2(14, 10);
        yield return new WaitForSeconds(1f);
        if (!drawing) hintText.text = "";
    }

    // ======================= 造線の状態・消滅 =======================

    void RefreshDrawnState(DrawnLine d)
    {
        if (d.state == DrawnState.VanishPending) return;
        bool warn = vanishMode == VanishMode.Count
            ? d.remaining <= warnBeforeCount
            : d.lifeLeft <= warnBeforeSeconds;
        d.state = warn ? DrawnState.Warning : DrawnState.Solid;
    }

    void TickDrawnLifetimes(float dt)
    {
        for (int i = drawnLines.Count - 1; i >= 0; i--)
        {
            var d = drawnLines[i];
            if (d.state == DrawnState.VanishPending) continue;
            d.lifeLeft -= dt * (d.heavyOccupants > 0 ? Mathf.Max(1f, heavyLifeDrainRate) : 1f);   // 重圧ノードが乗っている間は速く減る
            if (d.lifeLeft <= 0f) Vanish(d);
            else RefreshDrawnState(d);
        }
    }

    /// <summary>消滅判定：上にノードが無ければ即削除、あれば α30 で固定し、通過後に削除</summary>
    void Vanish(DrawnLine d)
    {
        if (d.occupants <= 0) RemoveDrawn(d);
        else d.state = DrawnState.VanishPending;
    }

    void RemoveDrawn(DrawnLine d)
    {
        if (!drawnLines.Remove(d)) return;
        if (d.root != null) Destroy(d.root.gameObject);
        lineGauge = Mathf.Min(currentMaxLineGauge, lineGauge + d.cost);   // ゲージ返却
    }

    float BlinkAlpha()
    {
        float w = (Mathf.Cos(Time.time * blinkSpeed * Mathf.PI * 2f) + 1f) * 0.5f;
        return Mathf.Lerp(vanishAlpha, 1f, w);
    }

    float AlphaOf(DrawnLine d) =>
        d.state == DrawnState.Warning ? BlinkAlpha() :
        d.state == DrawnState.VanishPending ? vanishAlpha : 1f;

    void UpdateDrawnVisuals()
    {
        TickGaugePreviewColor();
        bool showForbidden = CurrentPhase == Phase.Route;
        foreach (var d in drawnLines)
        {
            float a = AlphaOf(d);
            var c = d.auto ? AutoDrawnColor : DrawnColor; c.a = a;
            d.body.color = c;
            d.label.text = vanishMode == VanishMode.Count ? d.remaining.ToString() : Mathf.CeilToInt(d.lifeLeft).ToString();
            d.forbiddenGroup.SetActive(showForbidden);
        }
        foreach (var m in moving)
            m.node.SetAlpha(m.onDrawn != null ? AlphaOf(m.onDrawn) : (m.line.fading ? vanishAlpha : 1f));

        if (!drawing) UpdateGaugeUI(0f);
    }

    // ======================= 禁止ルールの点滅 =======================

    /// <summary>禁止ルールに触れた所を赤く点滅（ルール1 基本線 / 2 中央の円 / 3 画面の端の赤枠 / 4 造線 / 5 開始禁止範囲 / 6 造線ゲージ）＋ ?</summary>
    void UpdateViolationVisuals()
    {
        float k = (Mathf.Sin(Time.unscaledTime * violationBlinkSpeed * Mathf.PI * 2f) + 1f) * 0.5f;
        bool show = drawing && hasEval && CurrentPhase == Phase.Route;

        // ルール1：跨いだ基本線
        SetLineHighlight(show ? lastEval.crossedLine : null, k);

        // ルール2：女の子の後ろに赤い丸を点滅（パッパッと点いたり消えたり）
        if (centerZone != null)
        {
            bool blinkOn = Mathf.Repeat(Time.unscaledTime * centerBlinkSpeed, 1f) < 0.5f;
            var c = centerZoneColor;
            c.a = show && lastEval.hitCenter && blinkOn ? centerZoneAlpha : 0f;
            centerZone.color = c;
        }

        // ルール4：跨いだ造線（色は UpdateDrawnVisuals で毎フレーム戻る）
        if (show && lastEval.crossedDrawn != null && lastEval.crossedDrawn.body != null)
        {
            var b = lastEval.crossedDrawn.body;
            b.color = Color.Lerp(b.color, violationColor, k);
        }

        // ルール6：造線ゲージ
        if (gaugeBorder != null)
            gaugeBorder.color = show && lastEval.hitGauge ? Color.Lerp(gaugeBorderColor, violationColor, k) : gaugeBorderColor;

        // ルール3：画面の端の赤枠（出た直後が一番濃く、だんだん消える）
        if (edgeFrameTime > 0f) edgeFrameTime -= Time.unscaledDeltaTime;
        float ea = edgeFrameTime > 0f ? Mathf.Clamp01(edgeFrameTime / Mathf.Max(0.01f, edgeFrameSeconds)) * Mathf.Lerp(0.6f, 0.9f, k) : 0f;
        foreach (var img in edgeFrame) { var ec = violationColor; ec.a = ea; img.color = ec; }

        // 置けないときの ?（描画中に禁止ルールに触れている間はカーソルに、ルール3・5 は一瞬だけ）
        if (crossTime > 0f) crossTime -= Time.unscaledDeltaTime;
        if (crossMark != null)
        {
            bool onDraw = show && lastEval.Forbidden;
            bool on = onDraw || crossTime > 0f;
            crossMark.gameObject.SetActive(on);
            if (on)
            {
                crossMark.anchoredPosition = onDraw ? MouseLocal() : crossPos;
                float pop = crossTime > 0f && !onDraw ? 1f + 0.4f * Mathf.Clamp01((crossTime - 0.45f) / 0.15f) : 1f;
                crossMark.localScale = Vector3.one * pop;
                foreach (var bar in crossBars) bar.color = violationColor;
            }
        }

        // ルール5：開始禁止範囲（1 秒）
        if (flashForbiddenTime > 0f) flashForbiddenTime -= Time.unscaledDeltaTime;
        foreach (var d in drawnLines)
        {
            bool flash = flashForbiddenTime > 0f && flashForbidden.Contains(d);
            for (int i = 0; i < d.forbiddenImages.Count; i++)
            {
                var baseCol = d.forbiddenColors[i];
                var hot = violationColor; hot.a = Mathf.Max(baseCol.a, 0.6f);
                d.forbiddenImages[i].color = flash ? Color.Lerp(baseCol, hot, k) : baseCol;
            }
        }
    }

    void SetLineHighlight(BasicLine l, float k)
    {
        if (hlLine != l)
        {
            if (hlLine != null)
                for (int i = 0; i < hlLine.visuals.Count && i < hlSaved.Count; i++)
                    if (hlLine.visuals[i] != null) hlLine.visuals[i].color = hlSaved[i];
            hlLine = l;
            hlSaved.Clear();
            if (l != null) foreach (var v in l.visuals) hlSaved.Add(v != null ? v.color : Color.white);
        }
        if (l == null) return;
        for (int i = 0; i < l.visuals.Count && i < hlSaved.Count; i++)
            if (l.visuals[i] != null) l.visuals[i].color = Color.Lerp(hlSaved[i], violationColor, k);
    }

    // ======================= ノード移動 =======================

    void SpawnMoving(ProblemNode pn)
    {
        var line = lines[pn.line];
        var record = spawnLog?.Add(problemIndex + 1, pn.order, pn.time, pn.type, pn.kind == RushModeNode.Kind.Bad,
                                   LineLabel(line.name), IsLimbType(pn.type) ? LimbLabel(pn.limb) : "");
        if (!line.alive)
        {
            spawnLog?.SetResult(record, "出現せず（基本線が消滅）");   // 消滅した基本線からは出現しない
            return;
        }
        var n = CreateNode(pn);
        n.Rect.anchoredPosition = line.Sample(0f);
        var m = new MovingNode
        {
            node = n,
            line = line,
            dist = 0f,
            type = pn.type,
            status = StatusOf(pn.type),
            record = record,
            targetLimb = IsLimbType(pn.type) ? FindLimb(pn.limb) : null
        };
        RegisterSpawnOverlaps(m);   // 出現した瞬間に重なっている分は「交錯」に数えない
        moving.Add(m);

        // type11 造線：出現時にランダムな位置・角度で造線を追加
        if (pn.type == TypeAddLine)
        {
            bool ok = TryAddRandomLine();
            if (spawnLogToConsole)
                Debug.Log(ok ? "[造線ノード] 造線を 1 本追加しました" : "[造線ノード] 条件に合う位置が見つからず、造線は追加されませんでした");
        }
    }

    // ======================= type10 交錯 =======================

    bool Overlaps(MovingNode a, MovingNode b)
    {
        float r = nodeSize * crossHitRate;
        return (a.node.Rect.anchoredPosition - b.node.Rect.anchoredPosition).sqrMagnitude <= r * r;
    }

    /// <summary>出現時点ですでに重なっている組を「重なり中」として登録（出現直後の誤反転を防ぐ）</summary>
    void RegisterSpawnOverlaps(MovingNode nm)
    {
        foreach (var o in moving)
        {
            if (!Overlaps(nm, o)) continue;
            if (nm.type == TypeCross) nm.touching.Add(o);
            if (o.type == TypeCross) o.touching.Add(nm);
        }
    }

    /// <summary>交錯ノードが他のノードと重なり始めたら良性⇔悪性を反転（Lv4 ⇔ Lv-4。離れるまでは再反転しない）</summary>
    void CheckCrossings()
    {
        foreach (var a in moving)
        {
            if (a.type != TypeCross) continue;
            a.touching.RemoveWhere(o => !moving.Contains(o));   // 回収・消滅したノードを外す
            foreach (var b in moving)
            {
                if (b == a) continue;
                if (Overlaps(a, b))
                {
                    if (a.touching.Add(b))
                    {
                        a.node.FlipKind();
                        if (spawnLogToConsole)
                            Debug.Log($"[交錯] 交錯ノードが反転 → {(a.node.CurrentKind == RushModeNode.Kind.Good ? "良性" : "悪性")}");
                    }
                }
                else a.touching.Remove(b);
            }
        }
    }

    // ======================= type11 造線 =======================

    /// <summary>
    /// ランダムな基本線上の点から、ランダムな角度で別の基本線まで造線を引く。
    /// プレイヤーの造線と同じ条件（別の基本線に届く・造線を跨がない・同じ基本線に繋がない・中央を通らない・最短長・開始禁止範囲）を満たすまで抽選。
    /// </summary>
    bool TryAddRandomLine()
    {
        var cands = lines.FindAll(x => x.alive && x.length > addLineEndMargin * 2f);
        if (cands.Count == 0) return false;

        float minDeg = Mathf.Min(addLineAngleMin, addLineAngleMax);
        float maxDeg = Mathf.Max(addLineAngleMin, addLineAngleMax);

        for (int tries = 0; tries < Mathf.Max(1, addLineTries); tries++)
        {
            var l = cands[Random.Range(0, cands.Count)];
            float dist = Random.Range(addLineEndMargin, l.length - addLineEndMargin);
            Vector2 s = l.Sample(dist);
            if (NearDrawnEnd(s)) continue;

            float deg = Random.Range(minDeg, maxDeg);
            if (addLineAngleBase == AngleBase.Line)
            {
                Vector2 tan = l.Sample(Mathf.Min(l.length, dist + 2f)) - l.Sample(Mathf.Max(0f, dist - 2f));
                float baseDeg = Mathf.Atan2(tan.y, tan.x) * Mathf.Rad2Deg;
                if (Random.value < 0.5f) deg = -deg;   // 基本線の左右どちらに振るか
                deg += baseDeg;
            }
            float rad = deg * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));

            if (!CastToBasicLine(s, dir, l, out var hitLine, out float hitDist, out float len)) continue;
            if (len < minLineLength) continue;
            if (addLineMaxLength > 0f && len > addLineMaxLength) continue;
            Vector2 e = s + dir * len;
            if (NearDrawnEnd(e)) continue;
            if (CrossesCenter(s, e)) continue;   // ルール2：中央の円の中は通らない

            CreateDrawnLine(s, e, l, hitLine, dist, hitDist, len, 0f, addLineHardness, true);
            return true;
        }
        return false;
    }

    bool NearDrawnEnd(Vector2 p)
    {
        foreach (var d in drawnLines)
            if (Vector2.Distance(p, d.a) < forbiddenRadius || Vector2.Distance(p, d.b) < forbiddenRadius) return true;
        return false;
    }

    /// <summary>s から dir 方向へ伸ばして最初に当たる線を調べる。基本線（start 以外）に当たれば true</summary>
    bool CastToBasicLine(Vector2 s, Vector2 dir, BasicLine start, out BasicLine hitLine, out float hitDist, out float along)
    {
        const float reach = 4000f, ignoreNearStart = 6f;
        Vector2 far = s + dir * reach;
        float best = float.MaxValue;
        bool hitDrawn = false;
        hitLine = null; hitDist = 0f; along = 0f;

        foreach (var l in lines)
        {
            if (!l.alive) continue;
            for (int i = 1; i < l.pts.Count; i++)
            {
                if (!SegSeg(s, far, l.pts[i - 1], l.pts[i], out float t, out float u)) continue;
                float a = t * reach;
                if (a < ignoreNearStart || a >= best) continue;
                best = a; hitLine = l; hitDrawn = false;
                hitDist = l.cum[i - 1] + (l.cum[i] - l.cum[i - 1]) * u;
            }
        }
        foreach (var d in drawnLines)
        {
            if (!SegSeg(s, far, d.a, d.b, out float t, out _)) continue;
            float a = t * reach;
            if (a < ignoreNearStart || a >= best) continue;
            best = a; hitLine = null; hitDrawn = true;
        }

        if (hitDrawn || hitLine == null || hitLine == start) return false;
        along = best;
        return true;
    }

    void UpdateMoving(float dt)
    {
        if (vanishMode == VanishMode.Seconds) TickDrawnLifetimes(dt);
        UpdateFadingLines();

        for (int i = moving.Count - 1; i >= 0; i--)
        {
            var m = moving[i];

            // 完全に消えた基本線の上にいるノードは消す（薄く残っている間（fading）は、ノードはそのまま進む）
            if (m.onDrawn == null && !m.line.alive && !m.line.fading)
            {
                spawnLog?.SetResult(m.record, "消滅（基本線が消滅）");
                Destroy(m.node.gameObject);
                moving.RemoveAt(i);
                continue;
            }

            m.node.TickGauge(dt, m.status != null ? m.status.value : gaugePerSecond);   // 停止中もゲージは進む（速さは nodestatus の value）
            m.elapsed += dt;

            // type5 停滞：stopAfterSeconds 秒後から stopSeconds 秒止まる（他のノードは追い越せる・止まっている間は灰色）
            if (m.type == TypeStop)
            {
                bool stop = m.elapsed >= stopAfterSeconds && m.elapsed < stopAfterSeconds + stopSeconds;
                if (stop != m.stopped)
                {
                    m.stopped = stop;
                    m.node.SetTag(stop ? "停止中" : TagOf(TypeStop, null));
                    m.node.SetTint(stop ? stopTint : Color.white);
                }
                if (stop) continue;
            }

            // レベルごとの速度倍率（speedRate）× 迅速ノードの倍率
            float step = nodeSpeed * speedRate * (m.type == TypeFast ? fastSpeedRate : 1f) * dt;

            // 造線の上
            if (m.onDrawn != null)
            {
                var d = m.onDrawn;
                m.drawnPos += step;
                Vector2 from = m.fromA ? d.a : d.b, to = m.fromA ? d.b : d.a;
                if (m.drawnPos >= d.length)
                {
                    // 反対側の基本線へ。そこからは回収点（中心）方向へ進む
                    m.line = m.fromA ? d.lineB : d.lineA;
                    m.dist = m.fromA ? d.distB : d.distA;
                    ExitDrawn(m);
                    m.node.Rect.anchoredPosition = m.line.Sample(m.dist);
                }
                else
                {
                    m.node.Rect.anchoredPosition = Vector2.Lerp(from, to, m.drawnPos / d.length);
                }
                continue;
            }

            // 基本線の上：通過区間に造線の端点があれば乗り換える
            float prev = m.dist, next = prev + step;
            var j = FindJunction(m.line, prev, next, m.type, out bool atA);
            if (j != null)
            {
                EnterDrawn(m, j, atA);
                m.node.Rect.anchoredPosition = atA ? j.a : j.b;
                continue;
            }

            m.dist = next;
            m.node.Rect.anchoredPosition = m.line.Sample(m.dist);
            if (m.dist >= m.line.length)
            {
                // 円弧の終点 → 中間線に合流
                if (m.line.next != null)
                {
                    var cur = m.line;
                    if (!cur.next.alive && !cur.next.fading)
                    {
                        // 合流先が消えている → 消滅（スコア・ダメージなし）
                        spawnLog?.SetResult(m.record, "消滅（合流先の線なし）");
                        Destroy(m.node.gameObject);
                        moving.RemoveAt(i);
                        continue;
                    }
                    m.line = cur.next;
                    m.dist = cur.nextDist;
                    m.node.Rect.anchoredPosition = m.line.Sample(m.dist);
                    continue;
                }

                // 欠損部位に届いたら、完成した円弧へ乗り換えて時計回りに進む
                var limb = m.line.target;
                if (limb.lost && limb.overflow != null && limb.overflow.alive)
                {
                    m.line = limb.overflow;
                    m.dist = 0f;
                    m.node.Rect.anchoredPosition = m.line.Sample(0f);
                    continue;
                }

                Collect(m);
                Destroy(m.node.gameObject);
                moving.RemoveAt(i);
                if (CurrentPhase == Phase.GameOver || freeze) return;   // 欠損ズームが始まったら、残りのノードは止めたまま
            }
        }

        CheckCrossings();   // 交錯：移動後の位置で重なりを判定
    }

    /// <summary>
    /// 基本線上の (prev, next] にある造線の端点を探す。
    /// 同じ位置に複数ある場合は、反対側の端点が中心に近い方を優先（中心の方向）。
    /// 消滅判定中（ノードが乗っている）の造線には移動できない。
    /// </summary>
    DrawnLine FindJunction(BasicLine line, float prev, float next, int nodeType, out bool atA)
    {
        DrawnLine best = null;
        float bestDist = float.MaxValue, bestCenter = float.MaxValue;
        atA = true;
        foreach (var d in drawnLines)
        {
            if (d.state == DrawnState.VanishPending) continue;
            if (!d.lineA.alive || !d.lineB.alive) continue;
            if (!CanPass(d, nodeType)) continue;   // 重圧ノードは硬さが足りない造線を通れない
            for (int side = 0; side < 2; side++)
            {
                bool isA = side == 0;
                var l = isA ? d.lineA : d.lineB;
                float jd = isA ? d.distA : d.distB;
                if (l != line || jd <= prev || jd > next) continue;
                float center = ((isA ? d.b : d.a) - circleCenter).magnitude;
                bool better = jd < bestDist - 0.5f || (Mathf.Abs(jd - bestDist) <= 0.5f && center < bestCenter);
                if (!better) continue;
                best = d; bestDist = jd; bestCenter = center; atA = isA;
            }
        }
        return best;
    }

    /// <summary>type4 重圧：硬さ（残り通過回数）が heavyMinHardness 以上の造線だけ通れる（回数消滅のときだけ。秒間消滅の造線は硬さ 1 なので、制限すると通れる造線が無くなる）</summary>
    bool CanPass(DrawnLine d, int nodeType) =>
        nodeType != TypeHeavy || vanishMode != VanishMode.Count || d.remaining >= heavyMinHardness;   // 硬さ（通過回数）があるのは Count のときだけ。秒間消滅では制限しない

    void EnterDrawn(MovingNode m, DrawnLine d, bool atA)
    {
        m.onDrawn = d;
        m.fromA = atA;
        m.drawnPos = 0f;
        d.occupants++;
        if (m.type == TypeHeavy) d.heavyOccupants++;
        if (vanishMode == VanishMode.Count)
        {
            d.remaining = Mathf.Max(0, d.remaining - (m.type == TypeHeavy ? Mathf.Max(1, heavyHardnessCost) : 1));
            if (d.remaining <= 0) d.state = DrawnState.VanishPending;   // 通り終わったら消える
            else RefreshDrawnState(d);
        }
    }

    void ExitDrawn(MovingNode m)
    {
        var d = m.onDrawn;
        m.onDrawn = null;
        m.node.SetAlpha(1f);
        d.occupants--;
        if (m.type == TypeHeavy) d.heavyOccupants = Mathf.Max(0, d.heavyOccupants - 1);
        if (d.state == DrawnState.VanishPending && d.occupants <= 0) RemoveDrawn(d);
    }

    void Collect(MovingNode m)
    {
        var limb = m.line.target;
        if (limb.lost)   // TODO: 欠損済み部位に届いた場合の仕様確認
        {
            spawnLog?.SetResult(m.record, "欠損部位に到達");
            return;
        }

        // スコア・ダメージ・SAN はこのノードの種類のステータス（nodestatus_master）× 回収時のレベル
        var st = m.status ?? StatusOf(m.type);
        int lv = m.node.Level;                                  // 1?4（悪性なら Lv-1?-4）
        bool bad = m.node.CurrentKind == RushModeNode.Kind.Bad;
        int scoreBefore = Score;
        float sanBefore = san;
        float rate = 1f;
        float sanLoss = st.San(bad, lv);
        float damage = st.Damage(bad, lv);
        string note = "";

        // 帰属（type6?9）：良性を対応する部位 → スコア×〇 ／ 違う部位 → SAN が △＋今のレベルの SAN 減少量。悪性は通常どおり
        if (!bad && IsLimbType(m.type) && m.targetLimb != null)
        {
            if (m.targetLimb == limb) { rate = limbMatchScoreRate; note = "（対応部位）"; }
            else
            {
                sanLoss += limbMismatchSan;
                note = "（違う部位）";
            }
        }

        AddScore(Mathf.RoundToInt(st.Score(bad, lv) * rate));
        if (sanLoss > 0f) san = Mathf.Max(0f, san - sanLoss);
        (bad ? badCollected : goodCollected)[lv - 1]++;

        if (m.record != null)
        {
            var r = m.record;
            r.collectLimb = limb.label;
            r.collectKind = bad ? "悪性" : "良性";
            r.collectLevel = lv;
            r.score = Score - scoreBefore;
            r.damage = damage;
            r.san = sanBefore - san;
            spawnLog?.SetResult(r, "回収" + note);
        }
        StartCoroutine(Pop(limb.root));
        TriggerCollectBg(bad, limb);   // 背景演出：成功 = 明るく / 失敗 = 部位ごとの赤
        PlayLimbHit(limb, bad, damage);   // 四肢の演出：良性 = 光と波紋 / 悪性 = 赤い波紋・ダメージの文字・花びら・ノイズ

        if (damage > 0f) PlayLive2DDamage(limb);   // Live2D にダメージのアニメーション
        if (damage > 0f) Damage(limb, damage);   // 最後に（欠損 → ゲームオーバーでもログが残るように）
    }

    void Damage(Limb limb, float dmg)
    {
        if (limb.lost) return;   // 欠損済みの部位には何も起きない（二重欠損の防止）
        limb.hp = Mathf.Max(0f, limb.hp - dmg);
        limb.hpFill.fillAmount = limb.hp / limb.maxHp;
        if (limb.gauge != null) limb.gauge.fillAmount = limb.hp / limb.maxHp;   // 白い枠が欠ける
        if (hpBarFillSprite == null) limb.hpFill.color = Color.Lerp(new Color(0.95f, 0.25f, 0.2f), new Color(0.3f, 0.9f, 0.4f), limb.hp / limb.maxHp);
        if (damageFlashRed) StartDangerFlash(damageFlash);   // ダメージで一瞬赤くなる（回収演出と同時に始まる）
        Debug.Log($"[赤] ダメージ {limb.label} -{dmg}（HP {limb.hp}/{limb.maxHp}）");
        if (limb.hp <= 0f) LoseLimb(limb);
    }

    void LoseLimb(Limb limb)
    {
        if (limb.lost) return;
        limb.lost = true;
        Debug.Log($"[赤] 欠損 {limb.label}");
        limb.root.gameObject.SetActive(false);
        PlayLimbBloom(limb);   // 手足を消して彼岸花を咲かせる
        if (damageFlashRed) StartDangerFlash(Mathf.Min(1f, damageFlash * 2f));   // 欠損は強めに脈打つ

        if (limb.isArm)
        {
            currentMaxLineGauge = Mathf.Max(0f, currentMaxLineGauge - armLostGaugePenalty);
            lineGauge = Mathf.Min(lineGauge, currentMaxLineGauge);

            // 左腕欠損 → 上の円弧が完成。左腕 → 頭上 → 右腕（時計回り）
            if (limb == leftArm)
                AddOverflowArc(leftArm, rightArm, 180f - armAngle, armAngle, "TopArc");
        }
        else
        {
            if (killMiddleOnLegLost)
                KillLine(limb == leftLeg ? "MiddleLeft" : "MiddleRight");

            // 左足欠損 → ② が消える ／ 右足欠損 → ⑤ が消え、下の円弧（⑩）が完成。右足 → 股下 → 左足（時計回り）
            if (limb == rightLeg)
                AddOverflowArc(rightLeg, leftLeg, legAngle, -180f - legAngle, "BottomArc");
        }

        bool allLost = true;
        foreach (var l in limbs) if (!l.lost) allLost = false;
        if (allLost && !limbLostZoom) { GameOver(); return; }
        if (allLost) gameOverPending = true;   // 最後の部位も、ズームして映してからゲームオーバー
        if (limbLostZoom)
        {
            zoomQueue.Add(limb);
            if (!zoomRunning) StartCoroutine(LimbLostZoomRoutine());
        }
    }

    // ======================= 四肢欠損のズーム演出 =======================

    /// <summary>ゲームを止める → 欠損した部位に寄る → 映す → 戻る → 再開（同時に複数欠損したら順番に）</summary>
    IEnumerator LimbLostZoomRoutine()
    {
        zoomRunning = true;
        freeze = true;
        if (drawing) CancelDrawing();
        yield return null;   // 同じタイミングで欠損した部位が出そろうのを 1 フレーム待つ

        // 寄せる対象：人体・線・ノードなど「ゲーム世界」のレイヤー（UI・赤い縁取りは動かさない）
        var targets = new List<RectTransform> { lineLayer, drawnLayer, limbLayer, nodeLayer };
        if (centerImage != null) targets.Add(centerImage.rectTransform);
        if (faceRoot != null) targets.Add(faceRoot);   // 顔のノイズも一緒に寄る
        if (live2dView != null) targets.Add(live2dView.rectTransform);   // Live2D も一緒に寄る
        var basePos = targets.Select(t => t.anchoredPosition).ToList();
        var baseScale = targets.Select(t => t.localScale).ToList();

        void Apply(Vector2 p, float k)   // k = 0（通常）?1（最大ズーム）
        {
            float sc = Mathf.Lerp(1f, limbLostZoomScale, k);
            for (int i = 0; i < targets.Count; i++)
            {
                targets[i].localScale = new Vector3(sc, sc, 1f);
                targets[i].anchoredPosition = p + sc * (basePos[i] - p);   // p を画面の同じ位置に保ったまま拡大
            }
        }

        while (zoomQueue.Count > 0 && CurrentPhase != Phase.GameOver)
        {
            // 優先順位：右側の部位から（x が大きい順。同じ側なら上＝腕が先）
            var limb = zoomQueue.OrderByDescending(l => l.pos.x).ThenByDescending(l => l.pos.y).First();
            zoomQueue.Remove(limb);
            Vector2 p = limb.root.anchoredPosition;

            for (float t = 0f; t < limbLostZoomInSeconds; t += Time.deltaTime)
            {
                Apply(p, Smooth(t / Mathf.Max(0.01f, limbLostZoomInSeconds)));
                yield return null;
            }
            Apply(p, 1f);
            bool isLast = gameOverPending && zoomQueue.Count == 0;   // 最後の部位
            float hold = isLast ? limbLostLastHoldSeconds : limbLostHoldSeconds;
            for (float t = 0f; t < hold; t += Time.deltaTime) yield return null;
            if (isLast) break;   // 最後の部位は寄ったまま終わり、戻さずにゲームオーバーへ
            for (float t = 0f; t < limbLostZoomOutSeconds; t += Time.deltaTime)
            {
                Apply(p, 1f - Smooth(t / Mathf.Max(0.01f, limbLostZoomOutSeconds)));
                yield return null;
            }
            Apply(p, 0f);
        }

        for (int i = 0; i < targets.Count; i++)   // 念のため元に戻す
        {
            targets[i].localScale = baseScale[i];
            targets[i].anchoredPosition = basePos[i];
        }
        zoomRunning = false;
        freeze = false;
        if (gameOverPending) { gameOverPending = false; GameOver(); }
    }

    static float Smooth(float k) { k = Mathf.Clamp01(k); return k * k * (3f - 2f * k); }

    // ======================= 四肢欠損の彼岸花演出 =======================

    void BuildLimbBloom()
    {
        if (!useLimbBloom || !useBaseNoLimbs || centerImage == null) return;   // useBaseNoLimbs が false のときは、四肢なしの人体図を使わない
        Sprite baseSprite = baseNoLimbsSprite != null
            ? baseNoLimbsSprite
            : HiganbanaLimbs.LoadSprite(limbBloomResources, "base_no_limbs");
        if (baseSprite == null) return;   // 素材が無ければ従来の人体図のまま

        centerImage.sprite = baseSprite;
        centerImage.color = Color.white;
        var placeholder = centerImage.transform.Find("Placeholder");
        if (placeholder != null) placeholder.gameObject.SetActive(false);

        var parent = (RectTransform)centerImage.transform;
        Vector2 fitted = HiganbanaLimbs.FittedSize(centerSize, preserveAspect);
        Limb[] order = { leftArm, rightArm, leftLeg, rightLeg };

        // 手足の切り抜き（下）… 4 枚重ねると元の絵に戻る
        for (int i = 0; i < order.Length; i++)
        {
            var limb = order[i];
            if (limb == null) continue;
            string key = HiganbanaLimbs.KeyOf(limb.name);
            Sprite s = limbSprites != null && i < limbSprites.Length && limbSprites[i] != null
                ? limbSprites[i]
                : HiganbanaLimbs.LoadSprite(limbBloomResources, "limb_" + key);
            limb.limbImage = HiganbanaLimbs.CreateLayer(parent, "Limb_" + key, HiganbanaLimbs.LimbRect(key), fitted, s);
        }

        // 花・脈・火の粉の入れ物（手足より上）。中身は欠損したときにコードで作る
        foreach (var limb in order)
        {
            if (limb == null) continue;
            limb.bloomLayer = HiganbanaLimbs.CreateContainer(parent, "Bloom_" + HiganbanaLimbs.KeyOf(limb.name), fitted);
            if (limb.bloomLayer != null)   // 花の位置のずらし（Inspector の Bloom Offsets）
            {
                int bi = System.Array.IndexOf(order, limb);
                if (limb.limbImage != null) ScaleAbout(limb.bloomLayer, BloomScaleOf(bi), BloomRotOf(bi), PivotWorld(limb.limbImage, bi));   // 範囲の大きさ（手足の絵のある範囲の、基準点から広げる）
                if (bloomOffsets != null && bi >= 0 && bi < bloomOffsets.Length) limb.bloomLayer.anchoredPosition += bloomOffsets[bi];
            }
        }

        // 非再生中だけ：彼岸花の出る位置の目安（手足の絵を赤く重ねる）。Bloom Offsets を変えるとシーン上で動く
        if (!Application.isPlaying)
        {
            for (int i = 0; i < order.Length; i++)
            {
                var limb = order[i];
                if (limb == null || limb.limbImage == null || limb.limbImage.sprite == null) continue;
                var go = new GameObject("BloomPreview_" + HiganbanaLimbs.KeyOf(limb.name), typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                var im = go.GetComponent<Image>();
                im.raycastTarget = false;
                im.sprite = limb.limbImage.sprite;
                im.color = new Color(1f, 0.15f, 0.2f, 0.55f);
                var src = limb.limbImage.rectTransform;
                var dst = im.rectTransform;
                dst.anchorMin = src.anchorMin; dst.anchorMax = src.anchorMax; dst.pivot = src.pivot;
                dst.sizeDelta = src.sizeDelta; dst.localRotation = src.localRotation; dst.localScale = src.localScale;
                Vector2 off = bloomOffsets != null && i < bloomOffsets.Length ? bloomOffsets[i] : Vector2.zero;
                ScaleAbout(dst, BloomScaleOf(i), BloomRotOf(i), PivotWorld(src, i, limb.limbImage.sprite));
                dst.anchoredPosition += off;
            }
        }

        // 花 1 輪のシート（24 コマ）… 画像 1 枚をコードで切り分ける
        if (Application.isPlaying)
        {
            bloomFrames = flowerSheet != null
                ? HiganbanaLimbs.SliceSheet(flowerSheet)
                : HiganbanaLimbs.LoadSheet(limbBloomResources);
            if (bloomFrames == null)
                Debug.LogWarning("[彼岸花] 花の画像がありません。Inspector の Flower Sheet に flower_bloom_sheet.png を入れてください");
        }
    }

    Vector2 BloomScaleOf(int i)
    {
        Vector2 v = bloomScales != null && i >= 0 && i < bloomScales.Length ? bloomScales[i] : Vector2.one;
        return new Vector2(v.x > 0.01f ? v.x : 1f, v.y > 0.01f ? v.y : 1f);
    }

    static Vector3 CenterWorld(RectTransform rt) => rt.TransformPoint(rt.rect.center);

    Vector3 PivotWorld(Graphic g, int i) => PivotWorld(g.rectTransform, i, (g as Image)?.sprite);

    /// <summary>広げるときの基準点（ワールド座標）。手足の絵の「絵がある範囲」の中の、bloomScalePivots の位置</summary>
    Vector3 PivotWorld(RectTransform rt, int i, Sprite sp)
    {
        Vector2 pv = bloomScalePivots != null && i >= 0 && i < bloomScalePivots.Length ? bloomScalePivots[i] : new Vector2(0.5f, 0.5f);
        Rect uv = OpaqueBounds(sp);   // 画像全体を 0?1 としたときの、絵がある範囲
        Vector2 n = new Vector2(uv.xMin + pv.x * uv.width, uv.yMin + pv.y * uv.height);
        var r = rt.rect;
        return rt.TransformPoint(new Vector2(r.xMin + n.x * r.width, r.yMin + n.y * r.height));
    }

    readonly Dictionary<Sprite, Rect> opaqueCache = new Dictionary<Sprite, Rect>();

    /// <summary>画像の中で、透明でない部分の外接長方形（画像全体 = 0?1）。読めなければ画像全体</summary>
    Rect OpaqueBounds(Sprite sp)
    {
        var full = new Rect(0f, 0f, 1f, 1f);
        if (sp == null) return full;
        if (opaqueCache.TryGetValue(sp, out var cached)) return cached;
        Rect result = full;
        try
        {
            var tex = sp.texture;
            Rect tr = sp.textureRect;
            var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(tex, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            int w = Mathf.Max(1, Mathf.RoundToInt(tr.width)), h = Mathf.Max(1, Mathf.RoundToInt(tr.height));
            var rd = new Texture2D(w, h, TextureFormat.RGBA32, false);
            rd.ReadPixels(new Rect(tr.x, tr.y, w, h), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = rd.GetPixels32();
            if (Application.isPlaying) Destroy(rd); else DestroyImmediate(rd);

            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            int step = Mathf.Max(1, Mathf.Max(w, h) / 256);
            for (int y = 0; y < h; y += step)
                for (int x = 0; x < w; x += step)
                    if (px[y * w + x].a > 16)
                    {
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
            if (x1 >= x0 && y1 >= y0)
                result = new Rect((float)x0 / w, (float)y0 / h, (float)(x1 - x0 + step) / w, (float)(y1 - y0 + step) / h);
        }
        catch (System.Exception e) { Debug.LogWarning("[彼岸花] 手足の画像の範囲が読めませんでした（画像全体を基準にします）: " + e.Message); }
        opaqueCache[sp] = result;
        return result;
    }

    /// <summary>rt を scale 倍・rotDeg 度回して、ワールド座標の点 world を基準に広げる（点は動かない）</summary>
    float BloomRotOf(int i) => bloomRotations != null && i >= 0 && i < bloomRotations.Length ? bloomRotations[i] : 0f;

    static void ScaleAbout(RectTransform rt, Vector2 scale, float rotDeg, Vector3 world)
    {
        Vector3 local = rt.InverseTransformPoint(world);
        rt.localScale = new Vector3(scale.x, scale.y, 1f);
        rt.localRotation = rt.localRotation * Quaternion.Euler(0f, 0f, rotDeg);
        rt.position += world - rt.TransformPoint(local);
    }

    Sprite[] bloomFrames;   // 花 1 輪が咲く 24 コマ

    void PlayLimbBloom(Limb limb)
    {
        if (limb.bloomLayer == null) return;
        StartCoroutine(HiganbanaLimbs.Play(limb.bloomLayer, limb.limbImage, HiganbanaLimbs.KeyOf(limb.name),
                                           bloomDirection, bloomFrames, bloomSettings));
    }

    void KillLine(string name)
    {
        foreach (var l in lines.ToArray())
        {
            if (l.name != name) continue;
            KillLine(l);
        }
    }

    /// <summary>この基本線の上にノードがいる、または造線を渡っていて行き先がこの基本線のノードがいるか</summary>
    bool IsAwaited(BasicLine l)
    {
        foreach (var m in moving)
        {
            if (m.onDrawn == null) { if (m.line == l) return true; continue; }
            if ((m.fromA ? m.onDrawn.lineB : m.onDrawn.lineA) == l) return true;
        }
        return false;
    }

    /// <summary>薄く残している消える基本線を、ノードが渡り終えたら完全に消す</summary>
    void UpdateFadingLines()
    {
        foreach (var l in lines)
        {
            if (!l.fading || IsAwaited(l)) continue;
            l.fading = false;
            foreach (var v in l.visuals) if (v != null) v.gameObject.SetActive(false);
        }
    }

    void KillLine(BasicLine l)
    {
        if (!l.alive) return;
        l.alive = false;   // 以後、ノードの出現・造線の接続・乗り換えには使われない
        if (IsAwaited(l))
        {
            // 線の上にいるノード・造線を渡ってこの線へ向かうノードがいる → すぐには消さず、造線が消えるときと同じように
            // 線もノードも薄くして、ノードが進み終えたら完全に消す（UpdateFadingLines）
            l.fading = true;
            foreach (var v in l.visuals) { if (v == null) continue; var c = v.color; c.a = vanishAlpha; v.color = c; }
        }
        else foreach (var v in l.visuals) v.gameObject.SetActive(false);
        // 繋がっていた造線も消滅
        for (int i = drawnLines.Count - 1; i >= 0; i--)
        {
            var d = drawnLines[i];
            if (d.lineA == l || d.lineB == l) Vanish(d);
        }
        // この線に合流する円弧も消滅
        foreach (var other in lines.ToArray())
            if (other.next == l) KillLine(other);
    }

    void GameOver()
    {
        CurrentPhase = Phase.GameOver;
        SetRouteInteractable(false);
        Time.timeScale = 0f;
        FinishSpawnLog("ゲームオーバー");
        ShowResult(false);
    }

    /// <summary>
    /// FogStageController.MarkCleared(string, int) を名前で探して呼ぶ。
    /// クラスが別のアセンブリ（asmdef）にあったり、名前が変わっていても、このファイルがコンパイルエラーにならないように
    /// </summary>
    static bool MarkClearedByName(string character, int stage)
    {
        try
        {
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (var type in asm.GetTypes())
                {
                    if (type.Name != "FogStageController") continue;
                    var m = type.GetMethod("MarkCleared", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                                           null, new[] { typeof(string), typeof(int) }, null);
                    if (m == null) continue;
                    m.Invoke(null, new object[] { character, stage });
                    return true;
                }
            }
        }
        catch (System.Exception e) { Debug.LogWarning("[クリア記録] FogStageController.MarkCleared を呼べませんでした: " + e.Message); return false; }
        Debug.LogWarning("[クリア記録] FogStageController.MarkCleared(string, int) が見つかりません（クリア記録は保存されません）");
        return false;
    }

    /// <summary>ステージクリア：クリアを記録してリザルト画面を出す</summary>
    void StageClear()
    {
        CurrentPhase = Phase.Clear;
        SetRouteInteractable(false);

        // キャラセレクトシーンに反映（例：Daughter の Stage2 クリア）
        if (markClearedOnClear)
        {
            if (MarkClearedByName(clearCharacter, stageNumber))
                Debug.Log($"[クリア記録] {clearCharacter} の Stage{stageNumber} をクリア済みにしました");
        }

        FinishSpawnLog("クリア");
        ShowResult(true);
    }

    /// <summary>リザルト画面（ResultScreen）を表示。未設定ならシーンから探し、無ければ自動で追加</summary>
    void ShowResult(bool clear)
    {
        if (resultScreen == null) resultScreen = FindObjectOfType<ResultScreen>();
        if (resultScreen == null) resultScreen = gameObject.AddComponent<ResultScreen>();

        // 取得スコア / スコアランク / 取得ノード（良性・悪性 × Lv1?4）
        var data = new ResultScreen.ResultData
        {
            score = Score,
            scoreDigits = scoreDigits,
            rank = ResultScreen.RankOf(Score, rankScoreS, rankScoreA, rankScoreB, rankScoreC),
            goodCounts = (int[])goodCollected.Clone(),
            badCounts = (int[])badCollected.Clone(),
            parts = null,   // 残った部位も出す場合は PartStatus のリストを入れる
            figure = live2dView != null ? live2dView.rectTransform : centerImage != null ? centerImage.rectTransform : null,   // 今の状態の女の子（欠損・彼岸花ごと）をリザルトに出す
        };
        if (clear) resultScreen.ShowClear(data);
        else resultScreen.ShowGameOver(data);
    }

    // ======================= UI更新 =======================

    void SelectHardness(int h)
    {
        SelectedHardness = h;
        for (int i = 0; i < hardnessButtons.Count; i++)
        {
            bool on = i + 1 == h;
            ((Image)hardnessButtons[i].targetGraphic).color = HardnessSprite(i) != null
                ? (on ? Color.white : new Color(0.5f, 0.5f, 0.5f))   // 画像あり：選択中以外は暗く
                : (on ? BtnOn : BtnOff);
        }
    }

    Sprite HardnessSprite(int i) =>
        hardnessSprites != null && i < hardnessSprites.Length ? hardnessSprites[i] : null;

    void SetRouteInteractable(bool on)
    {
        foreach (var b in hardnessButtons) b.interactable = on;
        if (executeButton != null) executeButton.interactable = on;
    }

    /// <summary>線を引いている間、ゲージの「これから減る分」を白と黒でなめらかに行き来させる（引ききって確定すると、その分が減って消える）</summary>
    void TickGaugePreviewColor()
    {
        if (gaugePreviewFill == null) return;
        float max = Mathf.Max(1f, maxLineGauge);
        float target = Mathf.Max(0f, lineGauge - gaugePreviewCostNow);   // 本体のゲージが行き着く値
        if (gaugeShown < 0f) gaugeShown = target;
        if (gaugeTrail < 0f) gaugeTrail = lineGauge;
        float dt = Time.unscaledDeltaTime;
        float smooth = gaugeDrainSeconds * 0.5f;

        // 本体：減るときは即座に（減った分は下の白い帯がぐいーんと追う）／戻るときはぐいーんと伸びる
        if (target <= gaugeShown || gaugeDrainSeconds <= 0.001f) { gaugeShown = target; gaugeShownVel = 0f; }
        else
        {
            gaugeShown = Mathf.SmoothDamp(gaugeShown, target, ref gaugeShownVel, smooth, Mathf.Infinity, dt);
            if (target - gaugeShown < 0.5f) { gaugeShown = target; gaugeShownVel = 0f; }
        }

        // 白い帯：線を引いている間は「これから減る分」まで／確定後は減った分が、本体まで滑らかに減る
        if (gaugePreviewCostNow > 0f || gaugeDrainSeconds <= 0.001f || gaugeTrail < gaugeShown)
        {
            gaugeTrail = gaugePreviewCostNow > 0f ? lineGauge : gaugeShown;
            gaugeTrailVel = 0f;
        }
        else if (gaugeTrail > gaugeShown)
        {
            gaugeTrail = Mathf.SmoothDamp(gaugeTrail, gaugeShown, ref gaugeTrailVel, smooth, Mathf.Infinity, dt);
            if (gaugeTrail - gaugeShown < 0.5f) { gaugeTrail = gaugeShown; gaugeTrailVel = 0f; }
        }

        ApplyGaugeFills();

        if (gaugePreviewCostNow > 0f)
        {
            // 線を引いている間：これから減る分を白?黒にゆっくり行き来させる
            float k = Mathf.PingPong(Time.unscaledTime * Mathf.Max(0.1f, gaugePreviewBlinkSpeed) * 2f, 1f);
            gaugePreviewFill.color = Color.Lerp(Color.white, Color.black, k);
        }
        else
        {
            gaugePreviewFill.color = Color.white;   // 減っていく途中の分
        }
    }

    void ApplyGaugeFills()
    {
        if (gaugeFill == null || gaugePreviewFill == null) return;
        float max = Mathf.Max(1f, maxLineGauge);
        float shown = gaugeShown >= 0f ? gaugeShown : Mathf.Max(0f, lineGauge - gaugePreviewCostNow);
        float trail = gaugeTrail >= 0f ? gaugeTrail : lineGauge;
        gaugeFill.fillAmount = shown / max;
        gaugePreviewFill.fillAmount = Mathf.Max(shown, gaugePreviewCostNow > 0f ? lineGauge : trail) / max;
    }

    void UpdateGaugeUI(float previewCost)
    {
        if (gaugeFill == null) return;
        gaugePreviewCostNow = previewCost;
        ApplyGaugeFills();
        gaugeLostFill.fillAmount = (maxLineGauge - currentMaxLineGauge) / maxLineGauge;
        gaugeText.text = previewCost > 0f
            ? $"造線ゲージ {lineGauge - previewCost:0} / {currentMaxLineGauge:0}  (-{previewCost:0})"
            : $"造線ゲージ {lineGauge:0} / {currentMaxLineGauge:0}";
    }

    void AddScore(int v)
    {
        int max = scoreDigits >= 9 ? int.MaxValue : (int)Mathf.Pow(10, scoreDigits) - 1;
        Score = (int)System.Math.Min((long)Score + v, (long)max);
        UpdateScore();
    }

    void UpdateScore() => scoreText.text = Score.ToString("D" + scoreDigits);

    void UpdateStatus()
    {
        if (statusText == null) return;
        timerText.text = CurrentPhase == Phase.Route ? $"残り {timeLeft:0.0}" : "残り --.-";   // Rush Seconds から減っていく
        timerText.color = CurrentPhase == Phase.Route && timeLeft <= 10f ? InvalidCol : Color.white;

        string phase = CurrentPhase switch
        {
            Phase.Preview => "準備中",
            Phase.Route => "ラッシュ",
            Phase.Execute => "回収待ち",
            Phase.Clear => "クリア",
            _ => "ゲームオーバー",
        };

        string levelText = currentLevel != null ? $"LEVEL {currentLevel.level}  速度×{speedRate:0.00}  " : "";
        statusText.text =
            $"STAGE {stageNumber}  {levelText}{phase}\n" +
            $"SAN {san:0}/{maxSan:0}" + (vanishMode == VanishMode.Count ? $"   硬さ {SelectedHardness}" : "") + "\n" +
            (CurrentPhase == Phase.Route
                ? (ClickMode ? "基本線をクリック → 別の基本線をクリックで造線" : "基本線からドラッグ → 別の基本線で離して造線") + " / 右クリックで取り消し"
                : "");
    }

    // ======================= 危険演出 =======================

    /// <summary>赤さの目標値（0?1）= 欠損数 × lostLimbDanger（SAN では赤くならない）</summary>
    float DangerTarget()
    {
        int lost = 0;
        foreach (var l in limbs) if (l.lost) lost++;
        return lostLimbRed ? Mathf.Clamp01(lost * lostLimbDanger) : 0f;
    }

    // ======================= ノード回収時の背景演出 =======================

    void TriggerCollectBg(bool bad, Limb limb)
    {
        ApplyCollectFlash(bad, limb == leftArm ? 0 : limb == rightArm ? 1 : limb == leftLeg ? 2 : 3);
    }

    /// <summary>成功 / 失敗（部位 0 左腕・1 右腕・2 左足・3 右足）の色で、光り始める</summary>
    void ApplyCollectFlash(bool bad, int limbIndex)
    {
        if (!collectBgEffect || (collectBg == null && flashCircles.Count == 0)) return;
        if (!bad) collectBgColor = successBgColor;
        else
            collectBgColor = failBgColors != null && failBgColors.Length > 0
                ? failBgColors[Mathf.Clamp(limbIndex, 0, failBgColors.Length - 1)] : new Color(0.9f, 0.1f, 0.1f, 0.5f);
        collectBgTime = 0f;
    }

    void UpdateCollectBg(float dt)
    {
        if (collectBg == null && flashCircles.Count == 0) return;
        collectBgTime += dt;
        float k = Mathf.Clamp01(collectBgTime / Mathf.Max(0.05f, collectFlashSeconds));
        bool on = k < 1f;
        float hold = Mathf.Clamp(collectFlashHold, 0f, 0.9f);
        float a = !on ? 0f : k < hold ? 1f : Mathf.Pow(1f - (k - hold) / (1f - hold), 1.5f);   // しばらく濃いまま → なめらかに消える
        var c = collectBgColor;
        if (collectBg != null)
        {
            collectBg.enabled = on;
            var oc = c; oc.a = Mathf.Clamp01(c.a * collectFlashBoost * a);
            collectBg.color = oc;
        }
        foreach (var fc in flashCircles)
        {
            if (fc.img == null) continue;
            if (on)
            {
                fc.img.enabled = true;
                var cc = c;
                cc.a = Mathf.Clamp01(c.a * collectFlashBoost * a * fc.maxAlpha * circleStrength);
                fc.img.color = cc;
            }
            else
            {
                fc.img.enabled = circleAlwaysShow;
                if (circleAlwaysShow) fc.img.color = new Color(1f, 0.2f, 0.2f, 0.4f * fc.maxAlpha);
            }
        }
    }

    Transform circleHolder;
    Texture2D glowTex; Sprite glowSprite;
    struct CircleSpec { public Vector2 pos, size; public float rot, weight; }

    /// <summary>光る画像を作る（半分の解像度）。色 = 背景の絵 × 明るさ倍率、透明度 = Circle の範囲（縁はぼかす）× 背景の明るさ</summary>
    Sprite BuildGlowSprite(List<CircleSpec> specs)
    {
        const int W = 960, H = 540;
        var bgPx = ReadBackgroundPixels(W, H);   // 背景が無ければ null（その場合は Circle の範囲だけ）
        var px = new Color32[W * H];
        float soft = Mathf.Max(0.05f, circleSoftness);
        float lo = circleBrightLow, hi = Mathf.Max(lo + 0.01f, circleBrightHigh);
        var cs = new float[specs.Count]; var sn = new float[specs.Count];
        for (int i = 0; i < specs.Count; i++) { float r = specs[i].rot * Mathf.Deg2Rad; cs[i] = Mathf.Cos(r); sn[i] = Mathf.Sin(r); }

        for (int y = 0; y < H; y++)
        {
            float cy = (y + 0.5f) / H * 1080f - 540f;
            for (int x = 0; x < W; x++)
            {
                float cx = (x + 0.5f) / W * 1920f - 960f;
                float m = 0f;
                for (int i = 0; i < specs.Count; i++)
                {
                    var sp = specs[i];
                    float dx = cx - sp.pos.x, dy = cy - sp.pos.y;
                    float lx = dx * cs[i] + dy * sn[i], ly = -dx * sn[i] + dy * cs[i];
                    float rx = Mathf.Max(0.5f, sp.size.x * 0.5f), ry = Mathf.Max(0.5f, sp.size.y * 0.5f);
                    float d = Mathf.Sqrt((lx / rx) * (lx / rx) + (ly / ry) * (ly / ry));
                    if (d >= 1f) continue;
                    float mi = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - d) / soft)) * sp.weight;
                    if (mi > m) m = mi;
                }
                if (m <= 0f) { px[y * W + x] = new Color32(0, 0, 0, 0); continue; }

                Color c = bgPx != null ? bgPx[y * W + x] : Color.white;
                float lum = bgPx != null ? Mathf.Max(c.r, Mathf.Max(c.g, c.b)) : 1f;
                float bright = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(lo, hi, lum));
                float a = Mathf.Clamp01(m) * bright;
                float gain = Mathf.Max(0.1f, circleGlowGain);
                px[y * W + x] = new Color32(
                    (byte)(Mathf.Clamp01(c.r * gain) * 255f), (byte)(Mathf.Clamp01(c.g * gain) * 255f),
                    (byte)(Mathf.Clamp01(c.b * gain) * 255f), (byte)(a * 255f));
            }
        }

        if (glowTex != null) Destroy(glowTex);
        glowTex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
        glowTex.SetPixels32(px);
        glowTex.Apply();
        glowSprite = Sprite.Create(glowTex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f));
        glowSprite.hideFlags = HideFlags.DontSave;
        return glowSprite;
    }

    /// <summary>背景の絵を w×h に縮めて、色を読む（背景色 Background Color も掛ける）。読めなければ null</summary>
    Color[] ReadBackgroundPixels(int w, int h)
    {
        if (backgroundSprite == null) return null;
        try
        {
            var tex = backgroundSprite.texture;
            Rect r = backgroundSprite.textureRect;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var rd = new Texture2D(w, h, TextureFormat.RGBA32, false);
            rd.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = rd.GetPixels();
            Destroy(rd);
            var tint = backgroundColor;
            for (int i = 0; i < px.Length; i++) { px[i].r *= tint.r; px[i].g *= tint.g; px[i].b *= tint.b; }
            return px;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[色変更] 背景の絵の色が読めませんでした（Circle の範囲だけで光らせます）: " + e.Message);
            return null;
        }
    }

    IEnumerator BuildCirclesNextFrame()
    {
        yield return null;
        if (root != null) BuildCollectCircles();
    }

    /// <summary>再生前：Circle を動かしたとき、Canvas 上の目印だけを作り直す（CollectColorCircles から呼ばれる）</summary>
    public void RefreshCirclePreview()
    {
        if (Application.isPlaying || root == null) return;
        BuildCollectCircles();
    }

    /// <summary>
    /// 色を変える場所の目印（空オブジェクトの子の 2D Circle）と同じ位置・大きさ・向きに、画像を作る。
    /// 位置は Canvas の座標をそのまま使う（シーンビューで Canvas の上に置いた通りになる）。
    /// 再生前は半透明の赤い目印、再生中は回収のとき光る画像
    /// </summary>
    void BuildCollectCircles()
    {
        if (root == null) return;
        if (circleHolder != null)
        {
            if (Application.isPlaying) Destroy(circleHolder.gameObject); else DestroyImmediate(circleHolder.gameObject);
            circleHolder = null;
        }
        flashCircles.Clear();

        var groups = circleGroup != null ? new[] { circleGroup } : FindObjectsOfType<CollectColorCircles>();
        if (groups == null || groups.Length == 0)
        {
            if (Application.isPlaying) Debug.LogWarning("[色変更] CollectColorCircles が見つかりません（Circle をまとめた空オブジェクトにアタッチしてください）");
            return;
        }

        // 背景のすぐ上（人体図より下）にまとめる
        var holder = UIShapes.CreateRect(root, "CollectColorCircles", Vector2.zero, new Vector2(1920, 1080));
        holder.SetSiblingIndex(1);
        circleHolder = holder;
        bool play = Application.isPlaying;
        float rootScale = Mathf.Max(0.0001f, root.lossyScale.x);
        int made = 0;
        var specs = new List<CircleSpec>();
        circleStrength = 1f;
        foreach (var g in groups)
        {
            if (g == null) continue;
            foreach (var sr in g.GetComponentsInChildren<SpriteRenderer>(false))
            {
                if (sr.sprite == null) continue;
                var t = sr.transform;
                Vector2 pos = root.InverseTransformPoint(t.position);                 // Canvas（ゲーム画面）の座標
                Vector3 ls = t.lossyScale;
                Vector2 size = new Vector2(sr.sprite.bounds.size.x * Mathf.Abs(ls.x), sr.sprite.bounds.size.y * Mathf.Abs(ls.y)) / rootScale;
                float rot = t.eulerAngles.z - root.eulerAngles.z;
                if (play)
                {
                    specs.Add(new CircleSpec { pos = pos, size = size, rot = rot, weight = sr.color.a * g.strength });
                    if (g.hideOriginals) sr.enabled = false;   // 元の Circle は Canvas の裏に隠れるので、再生中は隠す
                }
                else
                {
                    var img = UIShapes.CreateImage(holder, "Circle", pos, size, sr.sprite, Color.clear);
                    img.raycastTarget = false;
                    img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rot);
                    var pc = g.EditPreviewColor; pc.a *= sr.color.a;   // 再生前の目印（Canvas の上に半透明で出る）
                    img.color = pc;
                    img.enabled = pc.a > 0.001f;
                }
                made++;
            }
        }
        if (play && specs.Count > 0)
        {
            // 光る画像：背景の絵そのもの × Circle の範囲（縁はぼかす）× 背景の明るさ。暗い所は光らず、花などの明るい所だけ光る → 丸い形は見えない
            var glow = UIShapes.CreateImage(holder, "Glow", Vector2.zero, new Vector2(1920, 1080), BuildGlowSprite(specs), Color.clear);
            glow.raycastTarget = false;
            glow.enabled = false;
            flashCircles.Add(new FlashCircle { img = glow, maxAlpha = 1f });
        }
        if (!play)
        {
            foreach (var tr in holder.GetComponentsInChildren<Transform>(true)) tr.gameObject.hideFlags = HideFlags.DontSave;
            return;
        }
        if (made == 0) Debug.LogWarning("[色変更] CollectColorCircles の子に SpriteRenderer（2D の Circle）がありません");
        else Debug.Log($"[色変更] 回収時に光る Circle を {made} 個作りました（B キーで確認できます）");
    }

    // ======================= 四肢がノードを受けたときの演出 =======================

    void PlayLimbHit(Limb limb, bool bad, float damage)
    {
        if (!limbHitEffect || limb == null || limbLayer == null) return;
        if (!bad) { StartCoroutine(GoodHitFx(limb)); return; }
        StartCoroutine(BadHitFx(limb, damage));
        if (hitGlitch)
        {
            hitGlitchUntil = Time.unscaledTime + hitGlitchSeconds;
            glitchActive.Clear();
            foreach (var t in garbleTexts) if (t != null) glitchActive.Add(t);   // 画面の文字が一斉に化ける
            StartCoroutine(HitNoiseFx(limb));
        }
    }

    float LimbIconSize => Mathf.Max(limbIconSize.x, limbIconSize.y);

    static Sprite thinRingSprite; static float thinRingThickness;
    /// <summary>細い輪の画像（縁がくっきり細く、内側へ向かってすっと薄くなる）を作って使い回す</summary>
    static Sprite GetThinRingSprite(float thickness)
    {
        thickness = Mathf.Max(0.5f, thickness);
        if (thinRingSprite != null && Mathf.Approximately(thinRingThickness, thickness)) return thinRingSprite;
        const int N = 512; float c = (N - 1) * 0.5f;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                float edge = Mathf.Exp(-Mathf.Pow((d - 246f) / thickness, 2f));                       // 細い縁
                float trail = d < 246f ? 0.22f * Mathf.Pow(Mathf.Clamp01((d - 170f) / 76f), 2f) : 0f; // 内側へ薄くなる淡い広がり
                float a = Mathf.Clamp01(edge + trail);
                px[y * N + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        thinRingThickness = thickness;
        thinRingSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return thinRingSprite;
    }

    /// <summary>良性：白く透き通る光がふっと弾け、細い輪が外へ広がりながら、ピンク白→青灰へ変わって薄くなって消える</summary>
    IEnumerator GoodHitFx(Limb limb)
    {
        float s = LimbIconSize;
        var halo = UIShapes.CreateImage(limbLayer, "HitHalo", limb.pos, Vector2.one * s * 1.7f, UIShapes.SoftCircle, goodHitColor);
        var core = UIShapes.CreateImage(limbLayer, "HitCore", limb.pos, Vector2.one * s * 0.9f, UIShapes.SoftCircle, Color.white);
        halo.raycastTarget = core.raycastTarget = false;

        int rc = Mathf.Clamp(goodRingLines, 1, 6);
        var rings = new Image[rc]; const float ringDelay = 0.13f;
        for (int i = 0; i < rc; i++)
        {
            rings[i] = UIShapes.CreateImage(limbLayer, "HitRing", limb.pos, Vector2.one * s, GetThinRingSprite(goodRingThickness), Color.white);
            rings[i].raycastTarget = false;
            rings[i].enabled = false;
        }

        Color pinkWhite = new Color(1f, 0.86f, 0.92f), blueGray = Color.Lerp(goodHitColor, new Color(0.6f, 0.72f, 0.9f), 0.5f);
        float tg = Mathf.Max(0.05f, goodGlowSeconds), tr = Mathf.Max(0.05f, goodRingSeconds);
        float total = Mathf.Max(tg, tr + ringDelay * (rc - 1));
        for (float t = 0f; t < total; t += Time.unscaledDeltaTime)
        {
            if (halo == null || core == null) yield break;
            float kg = Mathf.Clamp01(t / tg);
            float fade = Mathf.Pow(1f - kg, 1.5f);
            var hc = goodHitColor; hc.a = 0.3f * fade; halo.color = hc;                           // 透き通った淡い光
            core.color = new Color(1f, 1f, 1f, Mathf.Pow(fade, 1.3f));                           // 中心の白い光（一瞬明るく、すっと消える）
            core.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.8f, kg);

            for (int i = 0; i < rc; i++)   // 輪：速く出て、だんだんゆっくり。外へ行くほど薄く
            {
                if (rings[i] == null) continue;
                float kr = Mathf.Clamp01((t - i * ringDelay) / tr);
                rings[i].enabled = t >= i * ringDelay && kr < 1f;
                float ease = 1f - Mathf.Pow(1f - kr, 2.4f);
                float size = s * Mathf.Lerp(1.15f, Mathf.Max(1.5f, goodRingScale), ease);
                rings[i].rectTransform.sizeDelta = Vector2.one * size * 1.04f;                   // 線の太さは変えず、輪だけ広げる
                var rcol = Color.Lerp(pinkWhite, blueGray, Mathf.Clamp01(kr * 2.2f));
                rcol.a = 0.95f * Mathf.Pow(1f - kr, 1.7f) * Mathf.Pow(0.62f, i);               // 外側ほど薄く、あとの輪ほど薄く
                rings[i].color = rcol;
            }
            yield return null;
        }
        if (halo != null) Destroy(halo.gameObject);
        if (core != null) Destroy(core.gameObject);
        for (int i = 0; i < rc; i++) if (rings[i] != null) Destroy(rings[i].gameObject);
    }

    static Sprite[] jaggedRings; static string jaggedKey;
    /// <summary>ギザギザの輪の画像を、形違いで 8 枚作って使い回す（これを切り替えてチラつかせる）。山の幅・高さ・並びはバラバラ</summary>
    Sprite[] GetJaggedRings()
    {
        int teeth = Mathf.Clamp(badRingTeeth, 6, 120), beats = badRingEcgBeats; bool ecg = badRingEcg;
        float height = badRingTeethHeight, thickness = Mathf.Max(1f, badRingThickness), irregularity = Mathf.Clamp01(badRingIrregularity);
        string key = string.Join("|", badRingDots, badDotSize, badDotSizeJitter, badDotCount, badDotGap, badDotScatter, teeth, height, thickness, irregularity, ecg, beats, badEcgP, badEcgQ, badEcgR, badEcgS, badEcgT, badEcgBeatWidth, badEcgBaseline, badEcgPosJitter, badEcgHeightJitter, badEcgFineNoise);
        if (jaggedRings != null && jaggedKey == key) return jaggedRings;
        bool dots = badRingDots;
        int V = ecg || dots ? 1 : 8;   // 心電図は 1 つの形で固定（動かさない）
        const int N = 256, A = 1440; float c = (N - 1) * 0.5f;
        float baseR = N * 0.5f * (ecg ? Mathf.Clamp(badEcgBaseline, 0.3f, 0.95f) : 0.88f - height), amp = N * 0.5f * height;
        var list = new Sprite[V];
        for (int v = 0; v < V; v++)
        {
            if (dots)
            {
                // 小さな点が輪に沿って並ぶ。間隔・大きさ・輪からのずれがバラバラで、ところどころ抜ける
                var dp = new Color32[N * N];
                float rR = N * 0.5f * 0.8f; int cnt = Mathf.Clamp(badDotCount, 6, 400);
                float ang = Random.value * 6.2832f;
                for (int di = 0; di < cnt; di++)
                {
                    ang += 6.2832f / cnt * Random.Range(0.4f, 1.6f);
                    if (Random.value < badDotGap) continue;
                    float rr = rR * (1f + Random.Range(-1f, 1f) * badDotScatter) + Random.Range(-1f, 1f) * badDotScatter * 0.5f * rR;
                    float pr = Mathf.Max(0.6f, badDotSize * (1f + Random.Range(-1f, 1f) * badDotSizeJitter));
                    float pxc = c + Mathf.Cos(ang) * rr, pyc = c + Mathf.Sin(ang) * rr;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt(pxc - pr - 1)), x1 = Mathf.Min(N - 1, Mathf.CeilToInt(pxc + pr + 1));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt(pyc - pr - 1)), y1 = Mathf.Min(N - 1, Mathf.CeilToInt(pyc + pr + 1));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float dd = Mathf.Sqrt((x - pxc) * (x - pxc) + (y - pyc) * (y - pyc));
                            byte al = (byte)Mathf.RoundToInt(Mathf.Clamp01(pr + 0.7f - dd) * 255f);
                            if (al > dp[y * N + x].a) dp[y * N + x] = new Color32(255, 255, 255, al);
                        }
                }
                var dtex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
                dtex.SetPixels32(dp); dtex.Apply();
                list[v] = Sprite.Create(dtex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
                list[v].hideFlags = HideFlags.DontSave;
                continue;
            }
            var rad = new float[A + 1];
            if (ecg)
            {
                // 心電図：ふだんは平らな輪で、ところどころに P・Q・R（高い）・S・T の波が出る。拍の位置と高さは毎回バラバラ
                int nb = Mathf.Clamp(beats, 1, 12);
                var cx = new float[nb]; var sc = new float[nb];
                float off = Random.value;
                for (int b = 0; b < nb; b++)
                {
                    cx[b] = Mathf.Repeat(off + (b + Random.Range(-0.5f, 0.5f) * Mathf.Clamp01(badEcgPosJitter)) / nb, 1f);
                    sc[b] = Mathf.Lerp(1f, Random.Range(0.4f, 1.4f), Mathf.Clamp01(badEcgHeightJitter));
                }
                float hw = 0.5f / nb * Mathf.Clamp(badEcgBeatWidth, 0.1f, 1f);   // 1 拍の幅（円周に対する割合の半分）
                float[] wx = { -1f, -0.78f, -0.58f, -0.22f, -0.12f, 0f, 0.12f, 0.24f, 0.5f, 0.74f, 1f };
                float[] wy = { 0f, badEcgP, 0f, 0f, badEcgQ, badEcgR, badEcgS, 0f, badEcgT, 0f, 0f };
                for (int ai = 0; ai <= A; ai++)
                {
                    float u = (float)ai / A, y = 0f;
                    for (int b = 0; b < nb; b++)
                    {
                        float dxu = Mathf.DeltaAngle(u * 360f, cx[b] * 360f) / 360f;   // 拍の中心からの距離（円周に対する割合）
                        float lx = -dxu / hw;
                        if (lx <= -1f || lx >= 1f) continue;
                        int k = 0; while (k < wx.Length - 2 && lx > wx[k + 1]) k++;
                        y = wy[k] + (wy[k + 1] - wy[k]) * Mathf.InverseLerp(wx[k], wx[k + 1], lx);
                        y *= sc[b];
                        break;
                    }
                    float fn = badEcgFineNoise > 0f ? (Mathf.PerlinNoise(u * 60f + v * 7.1f, v * 3.3f) - 0.5f) * 2f * badEcgFineNoise * 0.15f : 0f;   // 平らな所の細かいゆれ
                    rad[ai] = baseR + amp * (y + fn);
                }
            }
            else
            {
                // 山の幅をバラバラにして、円周を分ける
                var edge = new float[teeth + 1]; float sum = 0f;
                var wid = new float[teeth];
                for (int i = 0; i < teeth; i++) { wid[i] = Mathf.Lerp(1f, Random.Range(0.25f, 2.2f), irregularity); sum += wid[i]; }
                edge[0] = 0f; for (int i = 0; i < teeth; i++) edge[i + 1] = edge[i] + wid[i] / sum;
                // 山の高さ：ふつうの山・低い山・ほとんど平ら・ときどき長いトゲ
                var hgt = new float[teeth]; var lean = new float[teeth];
                for (int i = 0; i < teeth; i++)
                {
                    float r = Random.value, h = Random.Range(0.35f, 0.9f);
                    if (r < 0.15f * irregularity) h = Random.Range(0f, 0.12f);
                    else if (r > 1f - 0.18f * irregularity) h = Random.Range(1.1f, 1.8f);
                    hgt[i] = Mathf.Lerp(0.7f, h, irregularity);
                    lean[i] = Mathf.Lerp(0.5f, Random.Range(0.15f, 0.85f), irregularity);   // とがりの位置（左寄り・右寄り）
                }
                // 角度ごとの半径（円全体を、ゆるやかにゆがませる）
                float wob1 = Random.Range(0f, 6.28f), wob2 = Random.Range(0f, 6.28f); int k1 = Random.Range(2, 5), k2 = Random.Range(5, 9);
                for (int ai = 0; ai <= A; ai++)
                {
                    float u = (float)ai / A; int i = 0;
                    while (i < teeth - 1 && u >= edge[i + 1]) i++;
                    float f = Mathf.InverseLerp(edge[i], edge[i + 1], u);
                    float saw = f < lean[i] ? f / lean[i] : (1f - f) / (1f - lean[i]);
                    float th = u * Mathf.PI * 2f;
                    float wob = irregularity * 0.18f * (Mathf.Sin(th * k1 + wob1) + 0.6f * Mathf.Sin(th * k2 + wob2));
                    rad[ai] = baseR + amp * (saw * hgt[i] + wob);
                }
            }
            float phase = Random.value;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = x - c, dy = y - c, d = Mathf.Sqrt(dx * dx + dy * dy);
                    float u = Mathf.Repeat(Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) + phase, 1f) * A;
                    int i0 = Mathf.Min(A - 1, (int)u); float rt = Mathf.Lerp(rad[i0], rad[i0 + 1], u - i0);
                    float al = Mathf.Clamp01(1f - Mathf.Abs(d - rt) / thickness);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(al * 255f));
                }
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            tex.SetPixels32(px); tex.Apply();
            list[v] = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            list[v].hideFlags = HideFlags.DontSave;
        }
        jaggedRings = list; jaggedKey = key;
        return list;
    }

    static Sprite leafSprite;
    /// <summary>花びら（両端がとがった細長い葉っぱの形）の画像。縦長で、先に向かって細くなる</summary>
    static Sprite GetLeafSprite()
    {
        if (leafSprite != null) return leafSprite;
        const int W = 48, H = 128;
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
        {
            float v = (y + 0.5f) / H;                                          // 0 = 根元 / 1 = 先
            float half = Mathf.Pow(Mathf.Sin(Mathf.Clamp01(v) * Mathf.PI), 0.85f) * W * 0.42f * (1f - 0.35f * v);   // 根元寄りが膨らんで、先が細い
            float bend = Mathf.Sin(v * Mathf.PI) * W * 0.06f;                  // 少し反らせる
            for (int x = 0; x < W; x++)
            {
                float dx = Mathf.Abs(x + 0.5f - W * 0.5f - bend);
                float al = Mathf.Clamp01(half - dx + 0.7f);
                float shade = Mathf.Lerp(0.78f, 1f, 1f - Mathf.Abs((x + 0.5f - W * 0.5f) / (W * 0.45f)));   // 真ん中をやや明るく
                byte c = (byte)Mathf.RoundToInt(255f * shade);
                px[y * W + x] = new Color32(c, c, c, (byte)Mathf.RoundToInt(al * 255f));
            }
        }
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
        tex.SetPixels32(px); tex.Apply();
        leafSprite = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
        leafSprite.hideFlags = HideFlags.DontSave;
        return leafSprite;
    }

    /// <summary>悪性：赤い光がふくらみ、細い輪が広がり、「左腕 -7」の文字が出て、赤い花びらが散る（動画の演出）</summary>
    IEnumerator BadHitFx(Limb limb, float damage)
    {
        float s = LimbIconSize;
        bool plain = badRingPlain;
        Sprite[] jag = badRingEnabled && !plain && badRingNoise ? GetJaggedRings() : null;
        float frac = plain || jag == null ? 0.96f : badRingDots ? 0.8f : (badRingEcg ? Mathf.Clamp(badEcgBaseline, 0.3f, 0.95f) : 0.8f);

        var halo = UIShapes.CreateImage(limbLayer, "HitHalo", limb.pos, Vector2.one * s * 1.7f, UIShapes.SoftCircle, badHitColor);
        halo.raycastTarget = false;

        int rc = badRingEnabled ? (plain ? Mathf.Clamp(badRingCount, 1, 6) : Mathf.Clamp(badRingLines, 1, 6)) : 0;
        var rings = new Image[rc]; var rot = new float[rc]; const float ringDelay = 0.13f;
        for (int i = 0; i < rc; i++)
        {
            Sprite rsp = plain ? GetThinRingSprite(badRingLineWidth) : (jag != null ? jag[0] : UIShapes.Ring);
            rings[i] = UIShapes.CreateImage(limbLayer, "HitRing", limb.pos, Vector2.one * s, rsp, badHitColor);
            rings[i].raycastTarget = false;
            rings[i].enabled = false;
            rot[i] = Random.Range(0f, 360f);
        }

        Text label = null;
        if (showDamageText && damage > 0f)
        {
            label = UIShapes.CreateText(limbLayer, "HitText", $"{limb.label} -{damage:0.#}", font, damageTextSize, badHitColor,
                                        TextAnchor.MiddleCenter, limb.pos, new Vector2(300, 60), new Vector2(0.5f, 0.5f));
            label.fontStyle = FontStyle.Bold;
            label.raycastTarget = false;
            var ol = label.gameObject.AddComponent<Outline>();
            ol.effectColor = new Color(0f, 0f, 0f, 0.8f);
            ol.effectDistance = new Vector2(2f, -2f);
        }

        // 花びら：両端がとがった細長い葉っぱ。大きさはバラバラで、飛び出す向きに向きながら、くるくる回って散る
        float size = Mathf.Max(0.1f, petalSize);
        int n = Mathf.Max(0, petalCount);
        var petals = new Image[n]; var vel = new Vector2[n]; var spin = new float[n]; var alpha0 = new float[n]; var phase = new float[n];
        for (int i = 0; i < n; i++)
        {
            phase[i] = Random.Range(0f, 6.28f);
            float shade = Random.Range(1f - petalColorJitter, 1f + petalColorJitter * 0.4f);
            alpha0[i] = Random.Range(0.8f, 1f);
            var pc = new Color(Mathf.Clamp01(petalColor.r * shade), Mathf.Clamp01(petalColor.g * shade), Mathf.Clamp01(petalColor.b * shade), alpha0[i]);
            float len = Random.Range(10f, 28f) * size;
            petals[i] = UIShapes.CreateImage(limbLayer, "Petal", limb.pos + Random.insideUnitCircle * s * 0.25f, new Vector2(len * 0.34f, len), GetLeafSprite(), pc);
            petals[i].raycastTarget = false;
            float ang = Random.Range(0f, Mathf.PI * 2f);
            petals[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg - 90f + Random.Range(-40f, 40f));
            vel[i] = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * Random.Range(0.35f, 1f) * petalSpeed;
            spin[i] = Random.Range(-260f, 260f);
        }

        Color hot = Color.Lerp(badHitColor, new Color(1f, 0.3f, 0.35f), 0.5f);   // 輪の出始め：やや明るい赤 → 暗い赤へ
        float tg = Mathf.Max(0.05f, badGlowSeconds), tr = Mathf.Max(0.05f, badRingSeconds), tText = Mathf.Max(0.05f, damageTextSeconds), tPetal = Mathf.Max(0.05f, petalSeconds);
        float petalTime = petalFall ? Mathf.Max(0.5f, petalFallMaxSeconds) : tPetal;
        float total = Mathf.Max(tg, Mathf.Max(rc > 0 ? tr + ringDelay * (rc - 1) : 0f, Mathf.Max(label != null ? tText : 0f, n > 0 ? petalTime : 0f)));
        int alive = n;
        float fadeStart = Mathf.Clamp(petalFadeStart, 0f, 0.95f);
        float nextNoise = 0f;
        for (float t = 0f; t < total; t += Time.unscaledDeltaTime)
        {
            float dt = Time.unscaledDeltaTime;
            if (halo == null) yield break;
            float kg = Mathf.Clamp01(t / tg);
            var hc = badHitColor; hc.a = 0.55f * Mathf.Pow(1f - kg, 1.4f); halo.color = hc;          // 赤い光がふくらんで消える
            halo.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.85f, 1.5f, 1f - Mathf.Pow(1f - kg, 2f));

            bool flick = jag != null && !plain && !badRingDots && !badRingEcg && t >= nextNoise;
            if (flick) nextNoise = t + Mathf.Max(0.01f, badRingNoiseInterval);
            for (int i = 0; i < rc; i++)
            {
                if (rings[i] == null) continue;
                float kr = Mathf.Clamp01((t - i * ringDelay) / tr);
                rings[i].enabled = t >= i * ringDelay && kr < 1f;
                float ease = 1f - Mathf.Pow(1f - kr, 2.4f);
                float rs = s * Mathf.Lerp(1.15f, Mathf.Max(1.5f, badRingScale), ease);
                rings[i].rectTransform.sizeDelta = Vector2.one * rs * 0.96f / frac * 1.04f;
                if (flick) { rings[i].sprite = jag[Random.Range(0, jag.Length)]; rot[i] = Random.Range(0f, 360f); }
                rings[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, rot[i]);
                var rcol = Color.Lerp(hot, badHitColor, Mathf.Clamp01(kr * 2.2f));
                rcol.a = 0.95f * Mathf.Pow(1f - kr, 1.5f) * Mathf.Pow(0.62f, i);
                rings[i].color = rcol;
            }

            if (label != null)
            {
                float kt = Mathf.Clamp01(t / tText);
                var tc = badHitColor; tc.a = kt < 0.6f ? 1f : 1f - (kt - 0.6f) / 0.4f;   // しばらく出して、最後になめらかに消える
                label.color = tc;
            }

            float kp = Mathf.Clamp01(t / tPetal);
            float f = kp < fadeStart ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (kp - fadeStart) / Mathf.Max(0.01f, 1f - fadeStart));
            for (int i = 0; i < n; i++)
            {
                if (petals[i] == null) continue;
                var rt = petals[i].rectTransform;
                if (petalFall)
                {
                    // 消えずに落ちる：最初の勢いは空気で弱まり、ゆれながら下へ。画面の下に出たら片づける
                    vel[i].x *= Mathf.Exp(-1.5f * dt);
                    vel[i].x += Mathf.Sin(t * 6f + phase[i]) * petalSway * dt * 6f;
                    vel[i].y = Mathf.Max(vel[i].y * Mathf.Exp(-1.2f * dt) - petalGravity * dt, -Mathf.Max(10f, petalFallSpeed));
                    rt.anchoredPosition += vel[i] * dt;
                    rt.Rotate(0f, 0f, (spin[i] * 0.5f + Mathf.Sin(t * 5f + phase[i]) * 120f) * dt);
                    var pc2 = petals[i].color; pc2.a = alpha0[i]; petals[i].color = pc2;   // 薄くしない
                    if (rt.anchoredPosition.y < -640f || t > petalTime - 0.4f)
                    {
                        if (t > petalTime - 0.4f) { pc2.a = alpha0[i] * Mathf.Clamp01((petalTime - t) / 0.4f); petals[i].color = pc2; }   // 時間切れの片づけだけ、最後に消す
                        if (rt.anchoredPosition.y < -640f) { Destroy(petals[i].gameObject); petals[i] = null; alive--; }
                    }
                    continue;
                }
                vel[i] *= Mathf.Exp(-2.2f * dt);
                vel[i].y -= 60f * dt;
                rt.anchoredPosition += vel[i] * dt;
                rt.Rotate(0f, 0f, spin[i] * dt);
                var pc = petals[i].color; pc.a = alpha0[i] * f; petals[i].color = pc;
            }
            if (petalFall && alive <= 0 && n > 0 && t > Mathf.Max(tg, Mathf.Max(rc > 0 ? tr + ringDelay * (rc - 1) : 0f, label != null ? tText : 0f))) break;   // 全部落ちて、ほかの演出も終わった
            yield return null;
        }
        if (halo != null) Destroy(halo.gameObject);
        if (label != null) Destroy(label.gameObject);
        for (int i = 0; i < rc; i++) if (rings[i] != null) Destroy(rings[i].gameObject);
        for (int i = 0; i < n; i++) if (petals[i] != null) Destroy(petals[i].gameObject);
    }

    /// <summary>悪性：四肢の近く（人体図の腕のあたり）に、横線のノイズが一瞬走る</summary>
    IEnumerator HitNoiseFx(Limb limb)
    {
        float sx = limb.pos.x < circleCenter.x ? 1f : -1f;   // 人体図の側へ
        Vector2 size = new Vector2(200f, 150f);
        var box = UIShapes.CreateRect(limbLayer, "HitNoise", limb.pos + new Vector2(sx * 70f, -5f), size);
        box.gameObject.AddComponent<RectMask2D>();
        const int bars = 8;
        var imgs = new Image[bars];
        for (int i = 0; i < bars; i++)
        {
            imgs[i] = UIShapes.CreateImage(box, "Bar", Vector2.zero, new Vector2(100f, 6f), UIShapes.White, Color.clear);
            imgs[i].raycastTarget = false;
        }
        float next = 0f;
        for (float t = 0f; t < hitGlitchSeconds; t += Time.unscaledDeltaTime)
        {
            if (box == null) yield break;
            if (t >= next)
            {
                next = t + 0.04f;   // 0.04 秒ごとに作り直す（パチパチ変わる）
                int count = Mathf.RoundToInt(Mathf.Lerp(3f, bars, hitGlitchStrength));
                for (int i = 0; i < bars; i++)
                {
                    if (i >= count) { imgs[i].enabled = false; continue; }
                    imgs[i].enabled = true;
                    imgs[i].rectTransform.sizeDelta = new Vector2(size.x * Random.Range(0.4f, 1.1f), Random.Range(3f, 16f));
                    imgs[i].rectTransform.anchoredPosition = new Vector2(Random.Range(-size.x * 0.3f, size.x * 0.3f), Random.Range(-size.y * 0.5f, size.y * 0.5f));
                    Color c;
                    switch (Random.Range(0, 4))
                    {
                        case 0: c = new Color(0.1f, 0f, 0.02f); break;
                        case 1: c = badHitColor; break;
                        case 2: c = new Color(1f, 1f, 1f); break;
                        default: c = new Color(0.3f, 0.9f, 1f); break;
                    }
                    c.a = 0.55f;
                    imgs[i].color = c;
                }
            }
            yield return null;
        }
        if (box != null) Destroy(box.gameObject);
    }

    // ======================= SAN ノイズ（文字化け・顔のノイズ） =======================

    /// <summary>SAN が減るほど 0 → 1 に強くなるノイズの強さ</summary>
    float NoiseLevel()
    {
        if (!sanNoise || maxSan <= 0f || sanNoiseStartRatio <= 0f) return 0f;
        float ratio = Mathf.Clamp01(san / maxSan);
        return Mathf.Clamp01(Mathf.InverseLerp(sanNoiseStartRatio, 0f, ratio));
    }

    void UpdateSanNoise(float dt)
    {
        // 悪性ノードを回収した直後：SAN に関係なく、短い間ノイズを出す
        if (Time.unscaledTime < hitGlitchUntil)
        {
            glitchLevel = Mathf.Max(NoiseLevel(), hitGlitchStrength);
            glitchLeft = hitGlitchUntil - Time.unscaledTime;
            UpdateFaceNoise(glitchLevel);
            return;
        }
        float n = NoiseLevel();
        glitchLevel = n;
        if (n <= 0f)
        {
            glitchLeft = 0f;
        }
        else if (glitchLeft > 0f)
        {
            glitchLeft -= dt;
        }
        else
        {
            // ノイズが起きるか（1 秒あたりの回数は SAN が低いほど多い）
            float rate = Mathf.Lerp(sanNoiseMinPerSecond, sanNoiseMaxPerSecond, n);
            if (Random.value < rate * dt)
            {
                glitchLeft = Random.Range(sanNoiseMinSeconds, Mathf.Lerp(sanNoiseMinSeconds, sanNoiseMaxSeconds, n));
                glitchActive.Clear();
                foreach (var t in garbleTexts)   // どの文字が化けるか（強いほど多くが一斉に化ける）
                    if (t != null && Random.value < Mathf.Lerp(0.35f, 0.9f, n)) glitchActive.Add(t);
            }
        }
        UpdateFaceNoise(n);
    }

    void UpdateFaceNoise(float n)
    {
        bool on = glitchLeft > 0f && n > 0f && faceRoot != null;
        int count = on ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(2f, faceBars.Count, n)), 1, faceBars.Count) : 0;
        Vector2 size = faceRoot != null ? faceRoot.rect.size : Vector2.zero;
        for (int i = 0; i < faceBars.Count; i++)
        {
            var bar = faceBars[i];
            if (bar == null) continue;
            bar.enabled = i < count;
            if (i >= count) continue;
            float h = Random.Range(3f, Mathf.Lerp(10f, 28f, n));
            float w = size.x * Random.Range(0.4f, 1.1f);
            bar.rectTransform.sizeDelta = new Vector2(w, h);
            bar.rectTransform.anchoredPosition = new Vector2(Random.Range(-size.x * 0.3f, size.x * 0.3f), Random.Range(-size.y * 0.5f, size.y * 0.5f));
            Color c;
            switch (Random.Range(0, 4))
            {
                case 0: c = new Color(1f, 1f, 1f); break;
                case 1: c = new Color(0.3f, 0.9f, 1f); break;
                case 2: c = new Color(1f, 0.15f, 0.2f); break;
                default: c = new Color(0f, 0f, 0f); break;
            }
            c.a = faceNoiseAlpha * Mathf.Lerp(0.5f, 1f, n);
            bar.color = c;
        }
    }

    string Garble(string src)
    {
        if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(garbleChars)) return src;
        float rate = Mathf.Lerp(garbleMinRate, garbleMaxRate, glitchLevel);
        var sb = new System.Text.StringBuilder(src.Length);
        foreach (char ch in src)
        {
            if (char.IsWhiteSpace(ch) || Random.value > rate) sb.Append(ch);
            else sb.Append(garbleChars[Random.Range(0, garbleChars.Length)]);
        }
        return sb.ToString();
    }

    /// <summary>ほかの処理が文字を書き換えたあと（LateUpdate）に、化けさせる／元に戻す</summary>
    void LateUpdate()
    {
        if (!Application.isPlaying || garbleTexts.Count == 0) return;
        bool glitching = glitchLeft > 0f && glitchLevel > 0f;
        foreach (var t in garbleTexts)
        {
            if (t == null) continue;
            garbled.TryGetValue(t, out var st);
            if (st != null && t.text != st.shown) { garbled.Remove(t); st = null; }   // 持ち主が書き換えた（化けていない新しい文字）

            bool want = glitching && glitchActive.Contains(t);
            if (want)
            {
                if (st != null && Time.unscaledTime < st.nextRoll) continue;   // 少しの間は同じ化け方（チラつきすぎ防止）
                string src = st != null ? st.orig : t.text;
                string g = Garble(src);
                t.text = g;
                garbled[t] = new GarbleState { orig = src, shown = g, nextRoll = Time.unscaledTime + 0.05f };
            }
            else if (st != null)
            {
                t.text = st.orig;
                garbled.Remove(t);
            }
        }
    }

    /// <summary>ダメージの赤を始める。回収演出（TriggerCollectBg）と同じフレームから数え始める</summary>
    void StartDangerFlash(float level)
    {
        dangerFlashPeak = Mathf.Max(syncFlashWithCollect ? dangerFlash : 0f, level);
        dangerFlashTime = 0f;
        dangerFlash = Mathf.Max(dangerFlash, level);
    }

    void UpdateDanger(float dt)
    {
        if (dangerVignette == null) return;
        dangerLevel = Mathf.MoveTowards(dangerLevel, DangerTarget(), Mathf.Max(0.01f, lostLimbDanger) * dt / Mathf.Max(0.01f, lostRedSeconds));   // 1 か所の欠損ぶん（lostLimbDanger）を lostRedSeconds 秒かけて進める
        if (syncFlashWithCollect)
        {
            // 回収演出と同じ長さ・同じ消え方（しばらく濃いまま → なめらかに消える）
            dangerFlashTime += dt;
            float k = Mathf.Clamp01(dangerFlashTime / Mathf.Max(0.05f, collectFlashSeconds));
            float hold = Mathf.Clamp(collectFlashHold, 0f, 0.9f);
            float curve = k >= 1f ? 0f : k < hold ? 1f : Mathf.Pow(1f - (k - hold) / (1f - hold), 1.5f);
            dangerFlash = dangerFlashPeak * curve;
        }
        else dangerFlash = Mathf.MoveTowards(dangerFlash, 0f, Mathf.Max(0.01f, damageFlash * 2f) * dt / Mathf.Max(0.01f, flashSeconds));
        ApplyDanger();
    }

    /// <summary>
    /// 赤枠の見た目を反映。
    /// 赤さが小さいときは赤枠を画面より大きくして（外周が画面外に出る）薄く、
    /// 赤さが増えるほど画面サイズまで縮めて濃くする → 外から内へ赤が入ってくる
    /// </summary>
    void ApplyDanger()
    {
        if (dangerVignette == null) return;

        // 欠損：画面の外側から中心へ、円状に暗くなる（lostLimbColor）
        float v = Mathf.Clamp01(dangerLevel);
        dangerVignette.enabled = v > 0.001f;
        if (v > 0.001f) DrawLostCircle(v);
        var c = lostLimbColor;
        dangerVignette.color = c;   // 濃さはテクスチャ側（円の外側が α = lostLimbColor.a）

        // ダメージ：一瞬（damageFlashColor）
        if (flashVignette == null) return;
        float f = Mathf.Clamp01(dangerFlash);
        flashVignette.enabled = f > 0.001f;
        flashVignette.rectTransform.sizeDelta = new Vector2(1920, 1080) * Mathf.Lerp(dangerStartScale, 1f, f);
        var fc = damageFlashColor;
        fc.a = damageFlashColor.a * Mathf.Clamp01(f * 1.5f);
        flashVignette.color = fc;
    }

    // 暗がりの画像：画面の四隅が収まる正方形（円の半径 = 画面の対角の半分）。円の外側が暗く、内側が透明
    const float LostImageSize = 2210f;
    const int LostTexSize = 128;

    void EnsureLostSprite()
    {
        if (lostTex != null)
        {
            if (Application.isPlaying) Destroy(lostTex); else DestroyImmediate(lostTex);
        }
        lostTex = new Texture2D(LostTexSize, LostTexSize, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        lostSprite = Sprite.Create(lostTex, new Rect(0, 0, LostTexSize, LostTexSize), new Vector2(0.5f, 0.5f));
        lostSprite.hideFlags = HideFlags.DontSave;
        lostTexV = -1f;
    }

    /// <summary>進み具合 v（0?1）に合わせて、円の縁の位置を外 → 中心へ動かす</summary>
    void DrawLostCircle(float v)
    {
        if (lostTex == null || Mathf.Abs(v - lostTexV) < 0.002f) return;
        lostTexV = v;

        float soft = Mathf.Max(0.05f, lostEdgeSoftness);
        float outer = 1f + soft;                                       // v = 0：縁が画面の外（暗がりは見えない）
        float inner = Mathf.Lerp(0.8f, 0.12f, lostCenterDarkness);     // v = 1：縁がここまで中心に迫る（円の半径 = 1 が画面の四隅）
        float k = 1f - Mathf.Pow(1f - v, 3f);   // 最初の欠損で大きく広がり、あとは少しずつ（1 か所目でも暗さが分かるように）
        float edge = Mathf.Lerp(outer, inner, k);

        var px = new Color32[LostTexSize * LostTexSize];
        for (int y = 0; y < LostTexSize; y++)
        {
            for (int x = 0; x < LostTexSize; x++)
            {
                float u = ((x + 0.5f) / LostTexSize * 2f - 1f);
                float w = ((y + 0.5f) / LostTexSize * 2f - 1f);
                float r = Mathf.Sqrt(u * u + w * w);                   // 画像の端 = 1（= 画面の四隅の距離）
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge - soft, edge, r));
                px[y * LostTexSize + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        lostTex.SetPixels32(px);
        lostTex.Apply();
    }

    /// <summary>中心が透明・外周ほど不透明な白のビネット画像（色は Image.color で付ける）</summary>
    static Sprite GetVignetteSprite()
    {
        if (vignetteSprite != null) return vignetteSprite;
        const int W = 256, H = 144;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W * 2f - 1f;
                float v = (y + 0.5f) / H * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v) / 1.41421f;           // 中心 0 ? 四隅 1
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.95f, r));
                px[y * W + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        vignetteSprite = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f));
        vignetteSprite.hideFlags = HideFlags.DontSave;
        return vignetteSprite;
    }

    IEnumerator Pop(RectTransform rt)
    {
        float t = 0f;
        while (t < 0.2f && rt != null)
        {
            t += Time.deltaTime;
            float s = 1f + 0.3f * Mathf.Sin(t / 0.2f * Mathf.PI);
            rt.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        if (rt != null) rt.localScale = Vector3.one;
    }

    // ======================= 幾何 =======================

    static bool SegSeg(Vector2 p, Vector2 p2, Vector2 q, Vector2 q2, out float t, out float u)
    {
        Vector2 r = p2 - p, s = q2 - q;
        float den = r.x * s.y - r.y * s.x;
        t = u = 0f;
        if (Mathf.Abs(den) < 1e-6f) return false;
        Vector2 qp = q - p;
        t = (qp.x * s.y - qp.y * s.x) / den;
        u = (qp.x * r.y - qp.y * r.x) / den;
        return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
    }

    static float DistPointSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    // ======================= 入力・ユーティリティ =======================

    Vector2 MouseLocal()
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root, MouseScreen(), null, out var lp);
        return lp;
    }

#if NEW_INPUT_ONLY
    static Vector2 MouseScreen() => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
    static bool LeftDown()  => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
    static bool LeftUp()    => Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;
    static bool RightDown() => Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
    static bool DebugGameOverPressed() => Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame;
    static bool DebugClearPressed() => Keyboard.current != null && Keyboard.current.oKey.wasPressedThisFrame;
    static bool DebugHpOnePressed() => Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame;
    static bool DebugFlashPressed() => Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame;
    static bool DebugSanDownPressed() => Keyboard.current != null && Keyboard.current.nKey.wasPressedThisFrame;
#else
    static Vector2 MouseScreen() => Input.mousePosition;
    static bool LeftDown() => Input.GetMouseButtonDown(0);
    static bool LeftUp() => Input.GetMouseButtonUp(0);
    static bool RightDown() => Input.GetMouseButtonDown(1);
    static bool DebugGameOverPressed() => Input.GetKeyDown(KeyCode.P);
    static bool DebugClearPressed() => Input.GetKeyDown(KeyCode.O);
    static bool DebugHpOnePressed() => Input.GetKeyDown(KeyCode.M);
    static bool DebugFlashPressed() => Input.GetKeyDown(KeyCode.B);
    static bool DebugSanDownPressed() => Input.GetKeyDown(KeyCode.N);
#endif

    static bool PointerOverUI() => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    Font ResolveFont()
    {
        if (uiFont != null) return uiFont;
        Font f = null;
        try { f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
        if (f == null) { try { f = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { } }
        return f;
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

// ======================= シーンビュー編集（エディタ専用） =======================
// 別ファイル＋Editorフォルダだとアセンブリ定義(asmdef)次第で参照できないため、同じファイルに置いています。
#if UNITY_EDITOR
namespace RushModeEditorInternal
{
    using UnityEngine;
    using UnityEngine.UI;
    using UnityEditor;

    /// <summary>
    /// プレビュー画面（LogicModePreview）上の変更を検知して RushModeScreen に記録する。
    /// 対象：Image の Source Image（m_Sprite）・Color（m_Color）、GameObject の表示ON/OFF（m_IsActive）
    /// </summary>
    [InitializeOnLoad]
    static class RushModeHierarchyRecorder
    {
        static RushModeHierarchyRecorder()
        {
            Undo.postprocessModifications += OnModifications;
        }

        static UndoPropertyModification[] OnModifications(UndoPropertyModification[] mods)
        {
            if (Application.isPlaying) return mods;   // 再生中の変更は Unity の仕様で残らないので記録しない

            foreach (var m in mods)
            {
                var pm = m.currentValue ?? m.previousValue;
                if (pm == null || pm.target == null) continue;

                string prop = pm.propertyPath;
                bool sprite = prop == "m_Sprite";
                bool color = prop.StartsWith("m_Color");
                bool active = prop == "m_IsActive";
                if (!sprite && !color && !active) continue;
                if ((sprite || color) && !(pm.target is Image)) continue;

                Transform t = pm.target is Component c ? c.transform
                            : pm.target is GameObject g ? g.transform : null;
                var screen = FindScreen(t);
                if (screen == null) continue;

                // 値が反映された後に読み取る
                EditorApplication.delayCall += () =>
                {
                    if (screen == null || t == null) return;
                    Undo.RecordObject(screen, "ヒエラルキーの変更を記録");
                    screen.RecordHierarchyChange(t, sprite, color, active);
                    EditorUtility.SetDirty(screen);
                };
            }
            return mods;
        }

        static RushModeScreen FindScreen(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                var s = p.GetComponent<RushModeScreen>();
                if (s != null) return s;
            }
            return null;
        }
    }

    [CustomEditor(typeof(RushModeScreen))]
    public class RushModeScreenInspector : Editor
    {
        static readonly Color CircleCol = new Color(0.3f, 0.9f, 1f, 0.9f);
        static readonly Color CenterCol = new Color(1f, 0.9f, 0.2f);
        static readonly Color ArmCol = new Color(1f, 0.6f, 0.2f);
        static readonly Color LegCol = new Color(0.4f, 1f, 0.5f);

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("プレビューを再構築"))
                    ((RushModeScreen)target).RebuildPreview();
            }
            EditorGUILayout.HelpBox("シーンビューのハンドルで円の中心・半径・腕／足の位置をドラッグできます。", MessageType.Info);

            EditorGUILayout.Space();
            var s = (RushModeScreen)target;
            EditorGUILayout.HelpBox(
                "ヒエラルキーの LogicModePreview 以下で Image の Source Image / Color、オブジェクトの表示ON/OFFを変えると自動で記録され、作り直しても・再生しても残ります。\n" +
                $"記録数: {s.hierarchyOverrides.Count}", MessageType.Info);
            using (new EditorGUI.DisabledScope(Application.isPlaying || s.hierarchyOverrides.Count == 0))
            {
                if (GUILayout.Button("ヒエラルキーの変更をすべて元に戻す"))
                {
                    Undo.RecordObject(s, "ヒエラルキーの変更をクリア");
                    s.hierarchyOverrides.Clear();
                    EditorUtility.SetDirty(s);
                    s.RebuildPreview();
                }
            }
        }

        void OnSceneGUI()
        {
            var s = (RushModeScreen)target;
            var root = s.CanvasRoot;
            if (root == null) return;   // プレビュー（または再生中の画面）がまだ無い

            Vector3 W(Vector2 p) => root.TransformPoint(p);
            Vector2 L(Vector3 w) => root.InverseTransformPoint(w);

            // 円の表示（経路になる部分＝水色 / 線なし（欠損で完成する部分）＝薄い白）
            float lArm = 180f - s.armAngle, lLeg = 180f - s.legAngle;
            DrawArc(s, W, lArm, 180f, CircleCol);
            DrawArc(s, W, 180f, lLeg, CircleCol);
            DrawArc(s, W, s.armAngle, 0f, CircleCol);
            DrawArc(s, W, 0f, s.legAngle, CircleCol);
            DrawArc(s, W, s.armAngle, lArm, new Color(1f, 1f, 1f, 0.25f));
            DrawArc(s, W, s.legAngle, -180f - s.legAngle, new Color(1f, 1f, 1f, 0.25f));

            bool changed = false;

            // 中心
            EditorGUI.BeginChangeCheck();
            Vector3 c = Drag(W(s.circleCenter), CenterCol, Handles.RectangleHandleCap, 0.07f);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(s, "円の中心を移動");
                s.circleCenter = L(c);
                changed = true;
            }

            // 半径（真上）
            EditorGUI.BeginChangeCheck();
            Vector3 r = Drag(W(s.CirclePt(90f)), CircleCol, Handles.CircleHandleCap, 0.06f);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(s, "円の半径を変更");
                s.circleRadius = Mathf.Max(10f, Vector2.Distance(L(r), s.circleCenter));
                changed = true;
            }

            // 腕・足（左右対称）
            changed |= AngleHandle(s, W, L, s.armAngle, false, true, ArmCol, "右腕");
            changed |= AngleHandle(s, W, L, 180f - s.armAngle, true, true, ArmCol, "左腕");
            changed |= AngleHandle(s, W, L, s.legAngle, false, false, LegCol, "右足");
            changed |= AngleHandle(s, W, L, 180f - s.legAngle, true, false, LegCol, "左足");

            if (changed)
            {
                EditorUtility.SetDirty(s);
                if (!Application.isPlaying) s.RebuildPreview();
            }
        }

        static bool AngleHandle(RushModeScreen s, System.Func<Vector2, Vector3> W, System.Func<Vector3, Vector2> L,
                                float deg, bool mirrored, bool isArm, Color col, string label)
        {
            Vector3 pos = W(s.CirclePt(deg));
            Handles.color = col;
            Handles.Label(pos + Vector3.up * HandleUtility.GetHandleSize(pos) * 0.25f, label);

            EditorGUI.BeginChangeCheck();
            Vector3 np = Drag(pos, col, Handles.CircleHandleCap, 0.06f);
            if (!EditorGUI.EndChangeCheck()) return false;

            Vector2 v = L(np) - s.circleCenter;
            float a = Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;
            if (mirrored) a = 180f - a;
            a = Mathf.DeltaAngle(0f, a);

            Undo.RecordObject(s, label + "の位置を変更");
            if (isArm) s.armAngle = Mathf.Clamp(a, 0.1f, 89.9f);
            else s.legAngle = Mathf.Clamp(a, -89.9f, -0.1f);
            return true;
        }

        static void DrawArc(RushModeScreen s, System.Func<Vector2, Vector3> W, float from, float to, Color col)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(to - from) / 3f));
            var pts = new Vector3[n + 1];
            for (int i = 0; i <= n; i++) pts[i] = W(s.CirclePt(Mathf.Lerp(from, to, (float)i / n)));
            Handles.color = col;
            Handles.DrawAAPolyLine(4f, pts);
        }

        static Vector3 Drag(Vector3 pos, Color col, Handles.CapFunction cap, float scale)
        {
            Handles.color = col;
            float size = HandleUtility.GetHandleSize(pos) * scale;
#if UNITY_2022_1_OR_NEWER
            return Handles.FreeMoveHandle(pos, size, Vector3.zero, cap);
#else
            return Handles.FreeMoveHandle(pos, Quaternion.identity, size, Vector3.zero, cap);
#endif
        }
    }
}
#endif