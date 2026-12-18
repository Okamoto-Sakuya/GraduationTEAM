#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
#define NEW_INPUT_ONLY
#endif
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
#if NEW_INPUT_ONLY
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// 「ロジック」モード プロト。
/// 空の GameObject にアタッチして再生するだけで、Canvas 以下の画面一式をコードで構築します。
/// 非再生中もプレビュー画面を構築するので、ゲームビューで確認できます（シーンには保存されません）。
/// シーンビューでは円の中心・半径・回収点をハンドルでドラッグ編集できます（LogicModeScreenEditor）。
///
/// 画面構成（1920×1080 基準。11/17 モック準拠）
///   中央   : 人体図（後ろは背景がそのまま見える）（UI Image。centerSprite に画像を設定）
///   円     : 人体を囲む円。回収点 4 つはこの円の上
///   四肢   : 回収点（八角形）＋ 縦書きの部位名（体力の数値は出さない）
///   線     : 基本線 6 本 ＋ プレイヤーが描く造線
///   上中央 : 「再生」＋ 実行ボタン ▶
///   下中央 : 「造線数変更」＋ 造線の硬さ 1/2/3（ノードが通れる回数）＋ 造線ゲージ（数値は出さない）
///   左上   : 制限時間
///   スコア : ゲーム中は表示しない（内部で数え、リザルト画面に出す）
///   左下   : オプション等のアイコン枠 ／ 右下 : 操作説明・問題・SAN
///
/// フェーズ : 問題準備 → 経路(1分・造線を描く) → 実行(操作不可) → 次の問題 …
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
/// 出現モード（Inspector の spawnMode）: 自動 / 指定出現(logic_fixed*_master.csv) / 確率出現(logic_random*_master.csv)
/// ノードの種類（nodetype。メイン共通仕様 11/12。LogicNodeTypes）… 良性・悪性は base 列（1 良性 / 2 悪性）
///   1 通常     : 基本のノード
///   2 同時出現 : 2 か所の基本線から 2 個同時に出る（見た目は通常と同じ）
///   3 迅速     : 移動速度×fastSpeedRate
///   4 重圧     : 硬さ（残り回数）が heavyMinHardness 以上の造線しか通れず、通ると heavyHardnessCost 減る
///   5 停滞     : 移動開始から stopAfterSeconds 秒後に stopSeconds 秒止まる（ゲージは進む・他のノードは追い越せる・停止中は灰色）
///   6〜9 帰属  : 6 左腕 / 7 右腕 / 8 左足 / 9 右足。札に部位名。良性を対応する部位へ → スコア×limbMatchScoreRate
///                良性を違う部位へ → SAN が limbMismatchSan ＋ 今のレベルの SAN 減少量だけ減る。悪性は通常どおり（ダメージ＋SAN）
///  10 交錯     : Lv4 か Lv-4 だけ（ゲージ固定・時間で変化しない）。他のノードと重なる（すれ違う・座標が一致する）たびに良性⇔悪性が反転
///                重なり判定 = 中心間の距離が nodeSize × crossHitRate 以下。離れてから再び重なると再反転
///  11 造線     : 出現した瞬間に、ランダムな基本線上の位置からランダムな角度で造線を 1 本追加（ゲージ消費なし・右クリックで消せない）
///                角度の範囲 = addLineAngleMin〜Max（addLineAngleBase：Line = 基本線の向きからの角度（左右どちらかに振る）/ Screen = 画面の角度。右=0、反時計回り）
/// ノードのステータス（ゲージ・レベル・スコア・ダメージ・SAN）は nodestatus_master（nodetype ごと。無い種類は id 1 の行）
/// プレイヤーのステータス（部位ごとの HP・SAN・造線ゲージ）は playerstatus_master
/// 出現ログ : 出たノードの種類・順番・位置・結果を Console と CSV（Excel 用、プロジェクト直下の SpawnLogs/）に出す（LogicSpawnLog）
/// リザルト : 取得スコア / スコアランク(S〜D。rankScoreS〜C) / 取得ノード（良性・悪性 × Lv1〜4）
/// Live2D  : live2dModel に入れると、専用カメラで写した Live2D を女の子の絵の位置に貼る（背景 → Live2D → 線・ノード・UI）。Live2D 側は変えない
/// 部位欠損 : HP が 0 になった部位をゲームを止めて lostZoomSeconds 秒拡大（lostZoom）。最後の部位なら拡大の後にゲームオーバー
/// 危険演出 : SAN が減るほど・部位が欠損するほど、画面の外周から内側へ赤くなる（ダメージ時は一瞬強まる）
/// 画像の差し替え
///   ① Inspector の「画像差し替え」欄に入れる
///   ② ヒエラルキーの LogicModePreview 以下で Image を直接変更（自動記録され、作り直し・再生後も残る）
///   UI の位置 : 非再生中にヒエラルキーの LogicModePreview/GameScreen/UI の 〇〇Group（TimerGroup など）を動かす（同じく自動記録）
///
/// 造線の操作（経路フェーズのみ）… 操作タイプは GameSettings.Operation（今は GameSettingsInspector で切り替え）
///   ドラッグ&ドロップ : 基本線の上で左ボタンを押す → ドラッグ → 別の基本線の上で離す
///   クリック          : 基本線の上でクリック → カーソルを動かす → 別の基本線の上でクリック（基本線以外をクリックで解除）
///   終点は endPointMode：OnCursor = カーソルの下の基本線（新仕様）/ Extend = 始点から伸ばして最初に触れた基本線（プロト）
///   描画中は点線（白=確定可能 / 灰=置けない）。禁止ルールに触れたら、触れた所を赤く点滅
///     ルール1 基本線を跨ぐ / ルール2 中央の円の中を通る（女の子の後ろで赤い丸が点滅） / ルール3 画面の端（赤枠）から始める（画面の縁に赤枠）
///     ルール4 造線を跨ぐ / ルール5 造線の端の禁止範囲から始める / ルール6 ゲージ不足
///     置けないときはカーソルの位置に赤い ✕ を出す
///   右クリック : 描画キャンセル / 造線の削除（ゲージ返却）※プロト用
/// </summary>
[ExecuteAlways]
public class LogicModeScreen : MonoBehaviour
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
    [Range(0f, 1f)] public float backgroundDarkness = 0.45f;   // 背景を暗くする強さ（0 = そのまま）

    [Header("ノード回収時の背景の点滅（背景の画像そのものを 明るく／暗く する）")]
    public bool useCollectFlash = true;
    public Shader backgroundFlashShader;                  // UIBackgroundFlash.shader（空欄なら名前で探す。ビルドでは入れておく）
    public float collectGoodBrightness = 1.6f;            // 成功：背景の明るさ（1 = そのまま。大きいほど白っぽく）
    [Range(0f, 1f)] public float collectGoodSaturation = 0.55f;   // 成功：背景の色の濃さ（小さいほど白っぽい）
    [Range(0f, 1f)] public float collectBadBrightness = 0.45f;    // 失敗：背景の明るさ（小さいほど黒く）
    public float collectFlashDecay = 4.5f;                // 消える速さ（大きいほど早い）

    [Header("基本線の上を這う赤黒い点（ノードが進む向きにゆっくり流れる。Web 試遊版と同じ）")]
    public bool showFlowDots = true;
    public Color flowDotColor = new Color(150f / 255f, 0f, 12f / 255f, 0.55f);
    public float flowDotSpacing = 170f;                  // 点の間隔（px）
    public float flowDotSpeed = 55f;                     // 流れる速さ（px/秒）
    public float flowDotSize = 26f;                      // 点（ぼかした丸）の大きさ（px）
    public bool flowDotsOnArcs = true;                   // true = 中央の円の線（時計回り）にも出す

    [Header("ノード到着の演出（円・花びら。Web 試遊版と同じ。CollectFx.cs）")]
    public bool useCollectFx = true;                      // true = 良性：広がる円＋立ちのぼる光 ／ 悪性：途切れていく円＋彼岸花の花びら ／ 欠損：花びらが大きく舞う
    public CollectFx.Settings collectFxSettings = new CollectFx.Settings();

    [Header("SAN の演出（文字化け・顔のノイズ）")]
    public bool useSanGlitch = true;
    [Tooltip("女の子の絵の中の顔の位置（0〜1、左下が原点）")]
    public Rect faceRect = new Rect(0.408f, 0.667f, 0.184f, 0.138f);
    public float sanGlitchFrequency = 2.2f;               // SAN 0 のとき 1 秒あたり何回くらい乱れるか
    public Sprite armSprite;                             // 腕の回収点（今は ▼）
    public Sprite legSprite;                             // 足の回収点（今は ▲）
    public Vector2 limbIconSize = new Vector2(78, 78);   // 回収点の画像サイズ（px）
    public Sprite limbGaugeSprite;                       // 回収点の白い枠＝体力（ダメージで上から減る）。空欄なら八角形の枠
    public Sprite limbSwirlSprite;                       // 回収点の真ん中の渦（回転する）。空欄なら仮の渦
    public float swirlSpeed = 40f;                       // 渦の回転速度（度/秒。マイナスで逆回転）
    public Sprite hpBarFrameSprite;                      // 部位の体力ゲージの枠
    public Sprite hpBarFillSprite;                       // 部位の体力ゲージの中身（入れると緑→赤の色変化はしない）
    public Sprite nodeGoodSprite;                        // 良性ノード本体（今は青い丸）
    public Sprite nodeBadSprite;                         // 悪性ノード本体（今は赤い丸）
    public Sprite nodeRingSprite;                        // ノードの周りのゲージリング（良性/悪性の色が乗る）
    public float nodeSize = 60f;                         // ノードの大きさ（px）
    public Sprite[] hardnessSprites = new Sprite[3];     // 硬さ 1/2/3 ボタン（入れるとその丸の表示は消える。選択中以外は暗く表示）
    public Sprite executeSprite;                         // 実行ボタン（入れると ▶ の表示は消える）
    public Sprite lineGaugeFrameSprite;                  // 造線ゲージの枠
    public Sprite lineGaugeFillSprite;                   // 造線ゲージの中身
    public Sprite dangerSprite;                          // 危険演出の赤枠（中心が透明・外周が不透明な白い画像。色は dangerColor が乗る）

    [Header("画面レイアウト（11/17 モック準拠。Inspector 下の「モックの配置にする」で円・線・大きさを合わせられる）")]
    public float outerLineEdgeY = 540f;                  // 上下の基本線が画面の左右端のどの高さから出るか（540 = 四隅。モックは 355）
    public Color basicLineColor = new Color(0.80f, 0.76f, 0.72f, 0.85f);   // 基本線（直線）の色
    public float basicLineThickness = 4f;
    public Color arcLineColor = new Color(0.55f, 0.22f, 0.22f, 0.5f);      // 中央の円の線の色（モックは薄い赤）
    public float arcLineThickness = 3f;
    public Sprite basicLineSprite;                       // 線の画像（筆っぽい横長の画像。空欄なら単色）
    public Sprite frameSprite;                           // 制限時間・スコア・説明欄の枠（9スライス推奨。空欄なら細い線の枠）
    public Sprite ribbonSprite;                          // 「再生」「造線数変更」の下の帯
    public Sprite pillSprite;                            // ボタンの下地（9スライス推奨。空欄なら角丸）
    public Sprite[] menuIconSprites = new Sprite[2];     // 左下のアイコン（オプション等。モックの空き枠）
    public bool showMenuIconSlots = true;                // true = 画像が無くても左下に空き枠を出す
    public string[] limbLabelTexts = { "右腕", "左腕", "右脚", "左脚" };   // 縦書きの部位名（画面の 左上・右上・左下・右下 の順。モックは女の子から見た左右）
    public Vector2 limbLabelOffset = new Vector2(73f, 100f);               // 部位名の位置（回収点から x = 内側へ / y = 円の中心の高さへ）

    [Header("Live2D（真ん中の女の子の代わりに表示。Live2D 側の設定は何も変えない）")]
    public GameObject live2dModel;                       // ヒエラルキーの Live2D をドラッグ。専用カメラで写した映像を、女の子の絵の位置に貼る
    public float live2dPadding = 1.05f;                  // 写す範囲の余白（1 = モデルぴったり。大きいほど小さく写る）
    public float live2dViewZoom = 1f;                    // 写す大きさ（大きいほど大きく写る）
    public Vector2 live2dViewOffset = Vector2.zero;      // 写す位置のずれ（Live2D 側の座標。右・上が正。顔や足が切れるときに）
    public float live2dTextureScale = 1.5f;              // 画質（表示サイズに対する倍率。上げるほどきれい・重い）

    [Header("四肢欠損の彼岸花演出（素材が無ければ従来どおり）")]
    public bool useLimbBloom = true;                     // true = 欠損した部位の手足を消して彼岸花を咲かせる
    public string limbBloomResources = "Higanbana";      // 素材を置いた Resources 以下のフォルダ（Assets/Resources/Higanbana）
    public HiganbanaLimbs.Direction bloomDirection = HiganbanaLimbs.Direction.FromTip;   // FromTip = 指先・つま先から / FromRoot = 付け根から
    public Sprite baseNoLimbsSprite;                     // 四肢を消した人体図。空欄なら Resources の base_no_limbs
    public Sprite[] limbSprites = new Sprite[4];         // 手足の切り抜き（左腕・右腕・左足・右足 の順。画面上の左右）。空欄なら Resources の limb_*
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
        public bool overridePosition;
        public Vector2 position;         // RectTransform の Pos X / Pos Y
        public bool overrideSize;
        public Vector2 size;             // Width / Height
        public bool overrideScale;
        public Vector3 scale = Vector3.one;
    }

    [Header("ヒエラルキーで変更した内容（非再生中の変更を自動記録。要素を消すと元に戻る）")]
    public List<HierarchyOverride> hierarchyOverrides = new List<HierarchyOverride>();

    [Header("ステージ（ステージごとにシーンを分ける：LogicScene1〜5）")]
    [FormerlySerializedAs("clearStageNumber")]
    public int stageNumber = 1;                          // 何ステージ目か。問題構成（fixedproblem / randomproblem の stage）とクリア記録の両方に使う
    public bool stageFromSceneName = true;               // true = シーン名 LogicScene〇 の数字をステージ番号にする（上の値より優先）
    public const string StageScenePrefix = "LogicScene";

    [Header("クリア記録（キャラセレクトに反映）")]
    public bool markClearedOnClear = true;               // true = ステージクリア時に FogStageController.MarkCleared を呼ぶ
    public string clearCharacter = "Daughter";           // どのキャラのステージか（FogStageController と同じ名前）

    [Header("情報ウィンドウ（InfoWindow.cs ／ infowindow_master.csv。チュートリアル・初めてのノードの説明など）")]
    public bool useInfoWindow = true;

    [Header("デバッグ")]
    public bool debugKeys = true;                        // true = P キーで即ゲームオーバー / O キーで即クリア（リリース前に外す）

    [Header("出現ログ（出たノードの種類・順番・結果）")]
    public bool writeSpawnLog = true;                    // true = CSV（Excel 用）に書き出す。エディタはプロジェクト直下、ビルドは persistentDataPath の下
    public bool spawnLogToConsole = true;                // true = Unity の Console にも 1 体ずつ出す
    public string spawnLogFolder = "SpawnLogs";          // CSV を置くフォルダ名

    [Header("リザルト画面（クリア / ゲームオーバー）")]
    public ResultScreen resultScreen;                    // 空欄ならシーンから探し、無ければ自動で追加（イラスト等は ResultScreen 側で設定）

    [Header("フォント（未設定ならビルトインフォント）")]
    public Font uiFont;                                  // UI の文字に使うフォント。日本語が化ける場合はここに日本語フォントを設定

    public enum SpawnMode
    {
        Auto,     // 指定出現のマスターにこのステージがあれば指定出現、無ければ確率出現
        Fixed,    // 指定出現：logic_fixed*_master.csv の通りに出す
        Random    // 確率出現：logic_random*_master.csv で抽選
    }

    [Header("出現モード")]
    public SpawnMode spawnMode = SpawnMode.Auto;         // 指定出現 / 確率出現の切り替え（11/28 からステージ制＝指定出現。Auto なら CSV にステージがあれば指定出現）

    [Header("CSV（Resources → StreamingAssets → TextAsset → どれも無ければInspectorの値）")]
    public string commonCsvFolder = "MasterData/Main/Common";   // メイン共通の CSV（Resources 以下）。nodestatus / playerstatus / miscparams
    public string logicCsvFolder = "MasterData/Main/Logic";     // ロジックのみの CSV（Resources 以下）。logic_*_master
    public bool useDebugCsv = false;                     // true = {名前}_debug があればそちらを優先（デバッグ用データ）
    public bool useStreamingAssets = true;               // true = Resources に無ければ StreamingAssets の CSV を読む（旧置き場所）
    public string paramsCsvName = "logic_params.csv";    // 参照数値の CSV ファイル名（StreamingAssets 内）。読めた値は下の Inspector 値を上書き
    public string nodeTableCsvName = "node_table.csv";   // ノード表（スコア・ダメージ等の Lv 別テーブル）の CSV ファイル名
    public TextAsset paramsCsv;                          // StreamingAssets に無いときに使う参照数値 CSV
    public TextAsset nodeTableCsv;                       // StreamingAssets に無いときに使うノード表 CSV

    [Header("メイン共通のマスター CSV（commonCsvFolder）")]
    public string nodeStatusCsvName = "nodestatus_master.csv";       // ノードの種類ごとのステータス（id = nodetype）
    public string playerStatusCsvName = "playerstatus_master.csv";   // 部位ごとの HP・最大 SAN・造線ゲージ・1m の消費量
    public string miscParamsCsvName = "miscparams_master.csv";       // その他の数値（key, value。形式が決まったら合わせる）
    public TextAsset nodeStatusCsv;
    public TextAsset playerStatusCsv;
    public TextAsset miscParamsCsv;

    [Header("確率出現のマスター CSV（StreamingAssets 優先 → TextAsset）")]
    public string randomProblemCsvName = "logic_randomproblem_master.csv";   // ステージの問題構成（stage, problem, nodegroup, nodecount）
    public string randomNodeCsvName = "logic_randomnode_master.csv";         // グループごとのノード（id, nodegroup, nodetype）
    public string randomSideCsvName = "logic_randomside_master.csv";         // 左右の確率（count, same, opposite）
    public string randomLineCsvName = "logic_randomline_master.csv";         // 基本線の確率（count, sameline, differentline）
    public TextAsset randomProblemCsv;
    public TextAsset randomNodeCsv;
    public TextAsset randomSideCsv;
    public TextAsset randomLineCsv;

    [Header("指定出現のマスター CSV（StreamingAssets 優先 → TextAsset）")]
    public string fixedProblemCsvName = "logic_fixedproblem_master.csv";     // ステージの問題構成（stage, problem, nodecount）
    public string fixedNodeCsvName = "logic_fixednode_master.csv";           // 問題ごとのノード（id, stage, problem, nodegroup, nodetype, nodeorder, nodeposition1〜）
    public TextAsset fixedProblemCsv;
    public TextAsset fixedNodeCsv;

    [Header("参照数値：体力・SAN")]
    public float hpLeftArm = 25f;                        // 左腕の最大体力（playerstatus id1）。0 になるとその部位は欠損
    public float hpLeftLeg = 25f;                        // 左足の最大体力（playerstatus id2）
    public float hpRightArm = 25f;                       // 右腕の最大体力（playerstatus id3）
    public float hpRightLeg = 25f;                       // 右足の最大体力（playerstatus id4）
    public bool showHpGauge = false;                     // true = 回収点に体力ゲージを出す（新仕様では出さず、侵食の見た目で表す。確認用）
    public bool killMiddleOnLegLost = true;              // true = 足が欠損したら同じ側の中間の直線（左足 → ② / 右足 → ⑤）を消す（新仕様）
    public float maxSan = 40f;                           // 正気度の最大値。悪性ノード回収で減る（現状、0 になっても効果なし）

    [Header("参照数値：造線")]
    public float maxLineGauge = 1000f;                   // 造線ゲージの最大値（playerstatus id6 → 指定出現なら fixedproblem の linegauge が優先。造線を引くと消費、消すと返却）
    public float armLostGaugePenalty = 500f;             // 腕が1本欠損するごとに造線ゲージの上限が減る量
    public float costPerMeter = 100f;                    // 造線 1m あたりのゲージ消費量（playerstatus id7）
    public float pixelsPerMeter = 100f;                  // 1m を何 px とみなすか（仮）。コスト = 長さ(px) ÷ これ × costPerMeter
    public enum VanishMode { Count, Seconds }            // 造線の消え方：Count = ノード通過回数 / Seconds = 経過秒数
    public VanishMode vanishMode = VanishMode.Count;     // ロジックは回数（＝硬さ。硬さ1/2/3 = 通れる回数）
    public float vanishSeconds = 7f;                     // Seconds 時の造線の寿命（秒）。実行フェーズ中のみ減る
    public float warnBeforeSeconds = 2f;                 // Seconds 時、残りこの秒数以下で点滅（消滅準備）
    public int warnBeforeCount = 1;                      // Count 時、残り通過回数がこれ以下で点滅（消滅準備）
    public float blinkSpeed = 1.5f;                      // 消滅準備の点滅速度（往復/秒）
    [Range(0f, 1f)] public float vanishAlpha = 0.3f;     // 点滅の最低不透明度。消滅待ち（ノードが乗ったまま寿命切れ）の造線もこの濃さ

    [Header("参照数値：ノード・スコア")]
    public float routePhaseSeconds = 60f;                // 経路フェーズ（造線を描ける時間）の制限時間（秒）
    // ↓ nodestatus_master が読めないときの値（読めたときは nodetype ごとの行を使う）
    public float nodeStartGauge = 100f;                  // ノード出現時のゲージの大きさ（良性 +100 / 悪性 −100 で出る）
    public float gaugePerSecond = 10f;                   // ノードのゲージが 1 秒あたりに増減する量（−100〜+100 を往復、0 をまたぐと良性⇔悪性）
    public int[] goodScore = { 1000, 1500, 2000, 3000 }; // 良性ノード回収時のスコア（Lv1〜4）
    public int[] badScore = { 50, 200, 350, 500 };       // 悪性ノード回収時のスコア（Lv-1〜-4。nodestatus_master と同じ向き）
    public float[] goodDamage = { 0, 0, 0, 0 };          // 良性ノード回収時のダメージ（Lv1〜4）
    public float[] badDamage = { 5, 7, 10, 15 };         // 悪性ノード回収時に、その部位が受けるダメージ（Lv-1〜-4）
    public float[] goodSan = { 0, 0, 0, 0 };             // 良性ノード回収時の SAN 減少量（Lv1〜4）
    public float[] badSan = { 3, 5, 8, 10 };             // 悪性ノード回収時の SAN 減少量（Lv-1〜-4）
    public int scoreDigits = 8;                          // スコアの表示桁数（ゼロ埋め）。この桁の最大値で頭打ち

    [Header("参照数値：特殊ノード（miscparams_master が届くまでの仮の値）")]
    public float fastSpeedRate = 2f;                     // type3 迅速：通常ノードに対する移動速度の倍率
    public int heavyMinHardness = 2;                     // type4 重圧：通れる造線の硬さ（残り通過回数）の下限
    public int heavyHardnessCost = 2;                    // type4 重圧：通ったときに減る硬さ
    public float stopAfterSeconds = 2f;                  // type5 停滞：移動開始から止まるまでの秒数
    public float stopSeconds = 2f;                       // type5 停滞：止まっている秒数（その間もゲージは進む）
    public Color stopTint = new Color(0.55f, 0.55f, 0.55f);   // type5 停滞：止まっている間のノードの色（灰色）
    public float limbMatchScoreRate = 1.5f;              // type6〜9 帰属：良性を対応する部位に運んだときのスコア倍率（〇倍）
    public float limbMismatchSan = 5f;                   // type6〜9 帰属：良性を違う部位に運んだときの SAN 減少量（△。今のレベルの SAN 減少量に足す）
    public float crossGauge = 100f;                      // type10 交錯：固定するゲージの大きさ（100 = Lv4 / Lv-4）
    public float crossHitRate = 0.8f;                    // type10 交錯：中心間の距離が nodeSize × これ以下で「交錯」とみなす
    public enum AngleBase { Line, Screen }
    public AngleBase addLineAngleBase = AngleBase.Line;  // type11 造線：角度の基準（Line = 基本線の向きから / Screen = 画面の右=0°・反時計回り）
    public float addLineAngleMin = 30f;                  // type11 造線：生成角度の下限（度）
    public float addLineAngleMax = 150f;                 // type11 造線：生成角度の上限（度）。Line のとき 90 = 基本線に直角
    public int addLineHardness = 1;                      // type11 造線：追加する造線の硬さ（通れる回数）
    public float addLineMaxLength = 600f;                // type11 造線：造線の最大長さ（px）。0 = 制限なし
    public float addLineEndMargin = 40f;                 // type11 造線：基本線の端からこの距離（px）以内には始点を置かない
    public int addLineTries = 50;                        // type11 造線：条件を満たす線が見つかるまでの抽選回数（見つからなければ追加なし）

    [Header("参照数値：スコアランク（リザルト。この点以上でそのランク、どれも満たさなければ D）")]
    public int rankScoreS = 60000;
    public int rankScoreA = 45000;
    public int rankScoreB = 30000;
    public int rankScoreC = 15000;

    [Header("部位欠損の拡大演出（HP が 0 になった部位をゲームを止めて拡大）")]
    public bool lostZoom = true;                         // true = 部位の HP が 0 になったら、ゲームを止めてその部位を拡大表示
    public enum LostZoomTarget { BodyPart, CollectPoint }
    public LostZoomTarget lostZoomTarget = LostZoomTarget.BodyPart;   // BodyPart = 女の子の手足（彼岸花が咲く所）/ CollectPoint = 回収点
    public float lostZoomSeconds = 2f;                   // 拡大したまま止めておく秒数
    public float lostZoomScale = 2.2f;                   // 拡大率
    public float lostZoomEaseSeconds = 0.3f;             // 寄る・戻るのにかける秒数（止まっている時間には含まない）
    public bool lostZoomHideUI = true;                   // true = 拡大中は制限時間・ボタンなどの UI を隠す

    [Header("危険演出（画面の外周から内側へ赤くなる）")]
    public Color dangerColor = new Color(0.85f, 0f, 0f, 0.85f); // 赤さの色。α が最大時の濃さ
    [Range(0f, 1f)] public float lostLimbDanger = 0.25f;       // 部位が1か所欠損するごとに加算される赤さ（SAN分と合計、最大1）
    [Range(0f, 1f)] public float damageFlash = 0.35f;          // ダメージを受けた瞬間に一時的に強まる量（欠損時はこの2倍）
    public float dangerFadeSpeed = 1.5f;                       // 赤さが目標値へ追従する速さ（/秒）
    public float flashDecay = 2f;                              // 一時的な強まりが引く速さ（/秒）
    [Range(1f, 4f)] public float dangerStartScale = 2.2f;      // 赤さ0のときの赤枠の大きさ（画面比）。大きいほど赤が外から入ってくる距離が長い
    [Range(0f, 1f)] public float previewDanger = 0f;           // 非再生中のプレビュー用。見た目の確認・調整に使う

    [Header("ダメージで周りから暗くなる（Web 試遊版と同じ。オフにすると上の赤い危険演出）")]
    public bool useDarkVignette = true;                        // true = 暗くなる演出 / false = 従来の赤くなる演出
    public float darkSpring = 70f;                             // ばねの強さ（暗さが目標へ戻る力）
    public float darkDamping = 7f;                             // 減衰（小さいほどよく跳ねる＝バウンドする）
    public float darkHitBase = 2.2f;                           // ダメージを受けた瞬間に内側へ踏み込む勢い（基本）
    public float darkHitPerDamage = 0.12f;                     // 同上（ダメージ 1 あたり）
    public float darkLostHit = 18f;                            // 部位が欠損した瞬間の踏み込み（ダメージ量に換算）
    public Vector2 darkCenter = new Vector2(0f, 20f);          // 暗さの中心（画面中央からのずらし。右・上が正）
    public float darkRadiusMax = 1250f;                        // 明るく残る円の半径（無傷のとき。大きいほど暗さは画面の外）
    public float darkRadiusShrink = 450f;                      // 体力が 0 に近づくほど縮む量
    public float darkRadiusMin = 600f;                         // これより小さくはならない
    [Range(0.1f, 0.95f)] public float darkInner = 0.62f;       // 円の半径のこの割合より内側は暗くならない
    [Range(1f, 6f)] public float darkLightDamageBoost = 3f;    // 少しのダメージでも見えるように濃さを持ち上げる倍率（濃さ = 暗さ × これ、最大 1）
    [Header("欠損したら暗さの縁が心臓の鼓動のように脈打つ")]
    public float heartbeatBpm = 62f;                           // 鼓動の速さ（1 か所欠損）
    public float heartbeatBpmPerLost = 16f;                    // 欠損が 1 か所増えるごとに速くなる量
    public float heartbeatSqueeze = 55f;                       // 鼓動で円が締まる量（px）
    public float heartbeatSqueezePerLost = 22f;                // 欠損 1 か所ごとに足す量
    public Color heartbeatColor = new Color(0.45f, 0f, 0.04f, 1f);   // 鼓動の瞬間に縁に乗る赤
    public AudioClip heartbeatClip;                            // 鼓動の音（任意。ドクン 1 回分。0.22 秒後に弱くもう一度鳴らす）
    [Range(0f, 1f)] public float heartbeatVolume = 0.6f;

    // 設定の版。古い版のまま保存されていたら、新仕様で変わった値を一度だけ直す（HelpWindow と同じ仕組み）
    [SerializeField, HideInInspector] int settingsVersion = 0;
    const int CurrentSettingsVersion = 2;

    /// <summary>11/12 仕様：造線ゲージ 2000→1000、悪性スコアの向き、足欠損で中間線を消す</summary>
    void MigrateSettings()
    {
        if (settingsVersion >= CurrentSettingsVersion) return;
        if (settingsVersion < 2 && spawnMode == SpawnMode.Random)
        {
            // 11/28：ステージ制（指定出現）に。指定出現の CSV にこのステージがあればそちらを使う
            spawnMode = SpawnMode.Auto;
            Debug.Log("[LogicMode] 出現モードを「自動（指定出現の CSV があれば指定出現）」に変更しました");
        }
        if (settingsVersion >= 1) { settingsVersion = CurrentSettingsVersion; MarkDirty(); return; }
        if (Mathf.Approximately(maxLineGauge, 2000f)) maxLineGauge = 1000f;
        if (badScore != null && badScore.Length == 4 && badScore[0] == 500 && badScore[3] == 50) badScore = new[] { 50, 200, 350, 500 };
        if (goodDamage == null || goodDamage.Length < 4) goodDamage = new float[4];
        if (goodSan == null || goodSan.Length < 4) goodSan = new float[4];
        killMiddleOnLegLost = true;
        settingsVersion = CurrentSettingsVersion;
        Debug.Log("[LogicMode] 設定を 11/12 仕様に更新しました（造線ゲージ最大 1000 / 悪性スコア lv-1→-4 = 50→500 / 足欠損で中間線を消す）");
        MarkDirty();
    }

    void MarkDirty()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    [Header("造線の操作")]
    public float gaugePreviewBlinkSpeed = 2f;            // 造線ゲージの「これから減る分」が白⇔黒に変わる速さ（往復/秒。ラッシュモードと同じ）
    public float snapRadius = 22f;                       // 基本線をクリックできる距離（px）。終点判定の伸ばし分にも使用
    public float forbiddenRadius = 45f;                  // 既存の造線の両端からこの距離（px）以内では新しい造線を始められない
    public float minLineLength = 30f;                    // 造線の最短長（px）。これより短いと確定できない
    public enum EndPointMode { OnCursor, Extend }
    public EndPointMode endPointMode = EndPointMode.OnCursor;   // 終点：OnCursor = カーソルの下の基本線（新仕様）/ Extend = 始点から伸ばして最初に触れた基本線（プロト）
    public bool forbidCenter = true;                     // ルール2：中央の円の中を通る造線は置けない
    [Range(0.5f, 1f)] public float centerForbiddenRate = 0.98f;   // ルール2：禁止範囲の半径（円の半径 × これ）。1 未満にして、円周上の終点は通れるように
    public Color unplaceableColor = new Color(0.55f, 0.55f, 0.55f);   // 置けないときの点線の色（灰色）
    public Color violationColor = new Color(1f, 0.2f, 0.2f);          // 禁止ルールに触れた所を点滅させる色
    public float violationBlinkSpeed = 4f;               // 禁止ルールの点滅の速さ（往復/秒）
    [Range(0f, 1f)] public float centerZoneAlpha = 0.42f; // ルール2：女の子の後ろに出す赤い丸の濃さ（控えめ）
    public Color centerZoneColor = new Color(0.59f, 0.03f, 0.06f);   // ルール2：赤い丸の色（暗めの赤）
    public float centerBlinkSpeed = 2.5f;                // ルール2：赤い丸の点滅の速さ（回/秒。パッパッと点いたり消えたり）
    public float startEdgeMargin = 60f;                  // ルール3：画面の端からこの幅（px）は始点を置けない（赤枠）
    public float edgeFrameSeconds = 0.8f;                // ルール3：赤枠を出しておく秒数
    public float crossMarkSize = 40f;                    // 置けないときにカーソルに出す ✕ の大きさ（px）

    [Header("早送り（実行フェーズ中にマウスを長押し。表示は出さない）")]
    public bool holdFastForward = true;
    public float fastForwardHoldSeconds = 0.5f;          // この秒数押し続けたら早送り
    public float fastForwardRate = 1.5f;                 // 早送りの倍率（ノードの移動・ゲージ・出現の間隔がすべてこの倍）

    [Header("ノード移動・出現")]
    public float nodeSpeed = 160f;                       // ノードの移動速度（px/秒）
    public float spawnInterval = 1.5f;                   // ノードの出現間隔（秒）。同じ順番のノードは同時に出る
    public float previewRevealInterval = 0.4f;           // 問題準備フェーズで、出題ノードを1つずつ見せる間隔（秒）

    // ======================= 公開状態 =======================

    public enum Phase { Preview, Route, Execute, Clear, GameOver }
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
        public bool dying;              // true = 消える予定。上のノードが渡りきるまで残す（点滅・新しく使えない）
        public bool spawnable = true;   // false = ノードの出現元にしない（円弧用）
        public BasicLine next;          // 終点まで来たら合流する線（null なら回収点）
        public float nextDist;          // 合流先の線上の位置
        public readonly List<Vector2> pts = new List<Vector2>();
        public readonly List<float> cum = new List<float>();
        public readonly List<Graphic> visuals = new List<Graphic>();
        public readonly List<Image> dots = new List<Image>();     // 線の上を這う赤黒い点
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
        public int line; public ProtoNode.Kind kind; public float gauge; public float time; public int order;
        public int type;      // nodetype（1〜11。LogicNodeTypes）
        public string limb;   // 帰属ノードの対応部位（Limb.name）
    }

    // nodetype（メイン共通仕様 11/12）
    const int TypeFast = LogicNodeTypes.Fast, TypeHeavy = LogicNodeTypes.Heavy, TypeStop = LogicNodeTypes.Stop,
              TypeCross = LogicNodeTypes.Cross, TypeAddLine = LogicNodeTypes.AddLine;
    static bool IsLimbType(int t) => LogicNodeTypes.IsLimb(t);

    Dictionary<int, NodeStatus> nodeStatus;   // nodestatus_master（id = nodetype）
    NodeStatus fallbackStatus;                // nodestatus_master が無いとき（Inspector の値）

    LogicRandomSpawner randomSpawner;                       // 確率出現のマスター（読めたときだけ）
    LogicFixedSpawner fixedSpawner;                         // 指定出現のマスター（読めたときだけ）
    List<LogicFixedSpawner.ProblemDef> fixedStageProblems;   // このステージの問題（指定出現）
    List<LogicRandomSpawner.ProblemDef> stageProblems;       // このステージの問題（確率出現）

    bool useFixedSpawn;   // 実際に指定出現で動いているか（spawnMode と CSV の有無から決定）
    int problemCount;     // このステージの問題数（CSV から決まる）

    class MovingNode
    {
        public ProtoNode node;
        public BasicLine line;
        public float dist;
        public DrawnLine onDrawn;
        public bool fromA;
        public float drawnPos;
        public int type;          // nodetype（1〜11）
        public NodeStatus status; // このノードのステータス（nodestatus_master）
        public Limb targetLimb;   // 帰属ノードの対応部位
        public float elapsed;     // 移動開始からの秒数（type8 用）
        public bool stopped;      // type8：停止中
        public readonly HashSet<MovingNode> touching = new HashSet<MovingNode>();   // type9：いま重なっているノード（重なり始めの 1 回だけ反転するため）
        public LogicSpawnLog.Record record;   // 出現ログの行
    }

    struct DrawEval
    {
        public bool valid;
        public Vector2 end;
        public BasicLine endLine;
        public float endDist, length, cost;
        public string reason;
        public bool onLine;             // 終点が基本線の上（クリック操作で「基本線以外をクリック」かどうかの判定）
        public BasicLine crossedLine;   // ルール1：跨いだ基本線
        public DrawnLine crossedDrawn;  // ルール4：跨いだ造線
        public bool hitCenter;          // ルール2：中央の円の中を通る
        public bool hitGauge;           // ルール6：造線ゲージが足りない
        public DrawnLine endNearDrawn;  // ルール5：終点が造線の端の設置禁止範囲に入っている（始点と同じく置けない）
        public bool endOnEdge;          // ルール3：終点が画面の端（赤枠）に入っている
        public bool Forbidden => crossedLine != null || crossedDrawn != null || hitCenter || hitGauge || endNearDrawn != null || endOnEdge;
    }

    // 色
    static readonly Color DrawnColor = new Color(0.75f, 0.92f, 1f);
    static readonly Color AutoDrawnColor = new Color(0.85f, 0.65f, 1f);   // 線追加ノードが引いた造線
    static readonly Color InvalidCol = new Color(1f, 0.35f, 0.3f);
    static readonly Color BtnOff = new Color(0.27f, 0.26f, 0.26f);
    static readonly Color BtnOn = new Color(0.70f, 0.64f, 0.58f);
    static readonly Color FrameLine = new Color(0.85f, 0.82f, 0.80f, 0.55f);
    static readonly Color FrameFill = new Color(0f, 0f, 0f, 0.35f);
    static readonly Color UiText = new Color(0.92f, 0.90f, 0.88f);
    const float DrawnThickness = 6f;

    const string RuntimeCanvasName = "LogicModeCanvas";
    const string PreviewCanvasName = "LogicModePreview";

    Font font;
    Camera canvasCamera;   // 今は使わない（Overlay なので null）
    RawImage live2dView;                 // Live2D の映像（女の子の絵の位置）
    Camera live2dCamera;                 // Live2D を写す専用カメラ
    RenderTexture live2dTexture;   // Screen Space - Camera のときのカメラ（Overlay なら null）
    RectTransform root, lineLayer, drawnLayer, limbLayer, nodeLayer, uiLayer;
    CollectFx collectFx;                  // ノード到着の演出（円・花びら）
    Image centerImage;
    Text scoreText, timerText, hintText;
    readonly Text[] infoTexts = new Text[3];   // 右下の説明欄（見出し＋2行）
    Image gaugeFill, gaugePreviewFill, gaugeLostFill, gaugeMarker;
    Vector2 gaugeSize;
    readonly List<RectTransform> uiBlockers = new List<RectTransform>();   // ノードの番号が隠れる UI（制限時間・アイコン枠・説明欄）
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
    RectTransform crossMark;                               // 置けないときの ✕
    Image[] crossBars;
    float crossTime; Vector2 crossPos;                     // 一瞬だけ出す ✕（ルール3・5）

    // 危険演出
    Image dangerVignette;
    float dangerLevel, dangerFlash;
    static Sprite vignetteSprite;

    // ダメージで周りから暗くなる演出（ばね＋鼓動）
    Image darkVignette, darkPulse;
    float darkD, darkV;                 // 暗さ（0〜1。ばねで跳ねるので少しはみ出す）とその速さ
    float beatTimer, lastBeatTime = -99f;
    AudioSource beatAudio;
    static Sprite darkSprite, darkRingSprite;
    static float darkSpriteInner = -1f;   // darkSprite を作ったときの darkInner（変えたら作り直す）

    LogicSpawnLog spawnLog;   // 出現ログ（再生中のみ）
    float san, currentMaxLineGauge, lineGauge, timeLeft;
    readonly int[] goodCollected = new int[4];   // 取得した良性ノードの数（Lv1〜4）… リザルト用
    readonly int[] badCollected = new int[4];    // 取得した悪性ノードの数（Lv1〜4）
    int problemIndex;
    bool executeRequested;
    float holdTime;                                    // 長押しの秒数（早送り）
    float FastForwardMul => holdFastForward && CurrentPhase == Phase.Execute && holdTime >= fastForwardHoldSeconds ? Mathf.Max(1f, fastForwardRate) : 1f;

    // 部位欠損の拡大演出
    bool zooming;                                         // true = 拡大演出中（ゲームの進行を止める）
    readonly Queue<Limb> zoomQueue = new Queue<Limb>();   // 同じフレームで複数欠損したら順に見せる
    bool pendingGameOver;                                 // 最後の部位の拡大が終わってからゲームオーバー
    Coroutine zoomRoutine;
    CanvasGroup uiGroup;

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
        if (stageFromSceneName && TryStageFromSceneName(SceneManager.GetActiveScene().name, out int sceneStage))
            stageNumber = sceneStage;
        font = ResolveFont();
        LoadCsv();
        san = maxSan;
        currentMaxLineGauge = maxLineGauge;
        lineGauge = maxLineGauge;

        EnsureEventSystem();
        BuildScreen(RuntimeCanvasName);

        // ヘルプ：シーンに HelpWindow が無ければ自動で追加（「？」ボタンが出る）
        if (FindObjectOfType<HelpWindow>() == null) gameObject.AddComponent<HelpWindow>();

        // 問題が読めなかったら始めない（そのまま進むと 0 問で即クリア扱いになるため）
        if (problemCount <= 0) return;

        spawnLog = new LogicSpawnLog(stageNumber, useFixedSpawn ? "指定出現" : "確率出現", spawnLogFolder, spawnLogToConsole);
        if (writeSpawnLog) Debug.Log($"[出現ログ] CSV の保存先：{spawnLog.FilePath}");

        StartCoroutine(GameLoop());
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

        // ヘルプ・情報ウィンドウを開いている間は操作を受け付けない（ゲームはそれぞれの側で一時停止）
        if (HelpWindow.IsOpen || InfoWindow.IsOpen)
        {
            if (drawing) CancelDrawing();
            holdTime = 0f;
            return;
        }

        // 早送り：実行フェーズ中にマウスを押し続けた秒数（離したら等速に戻る）
        holdTime = CurrentPhase == Phase.Execute && LeftHeld() ? holdTime + Time.unscaledDeltaTime : 0f;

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
            StopAllCoroutines();   // 進行中の問題・演出を止める
            if (drawing) CancelDrawing();
            GameOver();
            return;
        }

        // 回収点の渦を回す（ゲームオーバー中は止まる）
        foreach (var l in limbs)
            if (l.swirl != null) l.swirl.Rotate(0f, 0f, -swirlSpeed * Time.deltaTime);

        if (CurrentPhase == Phase.Route) HandleDrawingInput();
        else if (drawing) CancelDrawing();

        UpdateDrawnVisuals();
        UpdateDyingVisuals();
        UpdateFlowDots();
        UpdateViolationVisuals();
        UpdateStatus();
        UpdateDanger(Time.unscaledDeltaTime);   // ゲームオーバー中（timeScale=0）も動かす
        UpdateBgFx(Time.deltaTime);
        UpdateGlitch(Time.deltaTime);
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
        UpdateFlowDots();   // 非再生中も点の位置を見られるように
        dangerLevel = previewDanger;   // Inspector のスライダーで見た目を確認
        ApplyDanger();

        var canvas = transform.Find(PreviewCanvasName);
        if (canvas != null)
            foreach (var t in canvas.GetComponentsInChildren<Transform>(true))
                t.gameObject.hideFlags = HideFlags.DontSave;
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
        hardnessButtons.Clear();
        uiBlockers.Clear();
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
        zooming = false;
        zoomQueue.Clear();
        pendingGameOver = false;
        zoomRoutine = null;
        uiGroup = null;
    }

    void LoadCsv()
    {
        string Logic(TextAsset a, string name) => LogicCsvLoader.LoadText(a, name, useStreamingAssets, logicCsvFolder, useDebugCsv);
        string Common(TextAsset a, string name) => LogicCsvLoader.LoadText(a, name, useStreamingAssets, commonCsvFolder, useDebugCsv);

        // 旧形式（あれば）
        string t = Logic(paramsCsv, paramsCsvName);
        if (t != null) LogicCsvLoader.ApplyParams(this, t, "logic_params");
        t = Logic(nodeTableCsv, nodeTableCsvName);
        if (t != null) LogicCsvLoader.ApplyNodeTable(this, t);

        // メイン共通
        t = Common(playerStatusCsv, playerStatusCsvName);
        if (t != null) LogicCsvLoader.ApplyPlayerStatus(this, t);
        else Debug.LogWarning("[CSV] playerstatus_master が見つかりません → Inspector の値（部位HP・SAN・造線ゲージ）を使います");
        t = Common(miscParamsCsv, miscParamsCsvName);
        if (t != null) LogicCsvLoader.ApplyParams(this, t, "miscparams");
        t = Common(nodeStatusCsv, nodeStatusCsvName);
        nodeStatus = t != null ? LogicCsvLoader.LoadNodeStatus(t) : new Dictionary<int, NodeStatus>();
        if (nodeStatus.Count == 0) Debug.LogWarning("[CSV] nodestatus_master が読めません → Inspector の値（スコア・ダメージ・SAN）を使います");
        fallbackStatus = null;

        // --- 指定出現（Fixed / Auto のとき） ---
        fixedStageProblems = null;
        problemCount = 0;
        if (spawnMode != SpawnMode.Random)
        {
            fixedSpawner = LogicFixedSpawner.Load(
                Logic(fixedProblemCsv, fixedProblemCsvName),
                Logic(fixedNodeCsv, fixedNodeCsvName));
            if (fixedSpawner != null)
            {
                fixedStageProblems = fixedSpawner.ProblemsOf(stageNumber);
                if (fixedStageProblems.Count == 0)
                {
                    if (spawnMode == SpawnMode.Fixed)
                        Debug.LogWarning($"[指定出現] fixedproblem にステージ{stageNumber} の問題がありません → 確率出現で動かします");
                    fixedStageProblems = null;
                }
            }
            else if (spawnMode == SpawnMode.Fixed)
                Debug.LogWarning("[指定出現] 指定出現の CSV が見つかりません → 確率出現で動かします");
        }

        useFixedSpawn = fixedStageProblems != null;
        if (useFixedSpawn)
        {
            problemCount = fixedStageProblems.Count;

            // 造線ゲージ（fixedproblem の linegauge）。最初の問題の値で始め、問題が変わるたびに ApplyProblemLineGauge で切り替える
            float g = fixedSpawner.LineGaugeOf(stageNumber);
            if (g > 0f)
            {
                maxLineGauge = g;
                Debug.Log($"[指定出現] ステージ{stageNumber} の造線ゲージ最大値（問題1）= {g:0}（fixedproblem の linegauge）");
            }
        }

        // 確率出現のマスター
        stageProblems = null;
        if (!useFixedSpawn)
        {
            randomSpawner = LogicRandomSpawner.Load(
                Logic(randomProblemCsv, randomProblemCsvName),
                Logic(randomNodeCsv, randomNodeCsvName),
                Logic(randomSideCsv, randomSideCsvName),
                Logic(randomLineCsv, randomLineCsvName));
            if (randomSpawner != null)
            {
                stageProblems = randomSpawner.ProblemsOf(stageNumber);
                if (stageProblems.Count > 0)
                {
                    problemCount = stageProblems.Count;
                    randomSpawner.BeginStage();
                }
                else
                {
                    Debug.LogError($"[確率出現] randomproblem にステージ{stageNumber} の問題がありません");
                    stageProblems = null;
                }
            }
        }

        if (useFixedSpawn) Debug.Log($"[出現] 指定出現（ステージ{stageNumber}・{problemCount}問）");
        else if (stageProblems != null) Debug.Log($"[出現] 確率出現（ステージ{stageNumber}・{problemCount}問）");
        else Debug.LogError($"[出現] ステージ{stageNumber} の問題が CSV にありません。Resources/{logicCsvFolder} の CSV と Stage Number を確認してください");
    }

    /// <summary>nodetype のステータス。nodestatus_master に無い種類は id 1（通常）の行、それも無ければ Inspector の値</summary>
    NodeStatus StatusOf(int type)
    {
        if (nodeStatus != null)
        {
            if (nodeStatus.TryGetValue(type, out var st)) return st;
            if (nodeStatus.TryGetValue(LogicNodeTypes.Normal, out st)) return st;
        }
        if (fallbackStatus == null)
        {
            fallbackStatus = new NodeStatus { id = 0, hp = Mathf.Abs(nodeStartGauge), value = Mathf.Abs(gaugePerSecond) };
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

    /// <summary>基本線の名前 → lines の番号（無ければ -1）</summary>
    int FindLineIndex(string name)
    {
        for (int i = 0; i < lines.Count; i++)
            if (string.Equals(lines[i].name, name, System.StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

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
        SetupCanvas(canvasGo.GetComponent<Canvas>());
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        root = UIShapes.CreateRect(canvasGo.transform, "GameScreen", Vector2.zero, new Vector2(1920, 1080));
        root.gameObject.AddComponent<RectMask2D>();
        bgImage = UIShapes.CreateImage(root, "Background", Vector2.zero, new Vector2(1920, 1080),
                             backgroundSprite != null ? backgroundSprite : UIShapes.White,
                             backgroundSprite != null ? Color.white : Color.black);
        bgDim = UIShapes.CreateImage(root, "BackgroundDim", Vector2.zero, new Vector2(1920, 1080), UIShapes.White, new Color(0.016f, 0f, 0.008f, backgroundDarkness));
        bgDim.raycastTarget = false;
        SetupBgFlash();

        // ノードの見た目（ProtoNode が参照）
        ProtoNode.GoodSprite = nodeGoodSprite;
        ProtoNode.BadSprite = nodeBadSprite;
        ProtoNode.RingSprite = nodeRingSprite;
        ProtoNode.DefaultSize = nodeSize;

        centerImage = UIShapes.CreateImage(root, "CenterImage", centerOffset, centerSize, centerSprite, Color.white);
        centerImage.preserveAspect = preserveAspect;
        if (centerSprite == null)
        {
            centerImage.sprite = UIShapes.White;
            centerImage.color = new Color(0.93f, 0.87f, 0.72f);
            UIShapes.CreateText(centerImage.transform, "Placeholder", "Center Image\n(centerSprite を設定)", font, 32,
                                new Color(0.4f, 0.32f, 0.2f), TextAnchor.MiddleCenter, Vector2.zero, centerSize, new Vector2(0.5f, 0.5f));
        }

        // 危険演出（人体図の上、線・ノード・UI の下）
        dangerVignette = UIShapes.CreateImage(root, "DangerVignette", Vector2.zero, new Vector2(1920, 1080), dangerSprite != null ? dangerSprite : GetVignetteSprite(), dangerColor);
        dangerVignette.raycastTarget = false;
        dangerLevel = 0f;
        dangerFlash = 0f;

        // 暗くなる演出（赤い危険演出と同じ重なり位置。線・ノード・UI は暗くならない）
        darkVignette = UIShapes.CreateImage(root, "DarkVignette", darkCenter, Vector2.one * 4f * darkRadiusMax, GetDarkSprite(), new Color(0f, 0f, 0f, 0f));
        darkVignette.raycastTarget = false;
        darkPulse = UIShapes.CreateImage(root, "DarkPulse", darkCenter, Vector2.one * 4f * darkRadiusMax, GetDarkRingSprite(), new Color(0f, 0f, 0f, 0f));
        darkPulse.raycastTarget = false;
        darkD = darkV = 0f; beatTimer = 0f; lastBeatTime = -99f;
        ApplyDanger();

        lineLayer = UIShapes.CreateRect(root, "Lines", Vector2.zero, new Vector2(1920, 1080));
        drawnLayer = UIShapes.CreateRect(root, "DrawnLines", Vector2.zero, new Vector2(1920, 1080));
        nodeLayer = UIShapes.CreateRect(root, "Nodes", Vector2.zero, new Vector2(1920, 1080));
        // 回収点はノードより上（到着したノードは回収点の下にもぐる）
        limbLayer = UIShapes.CreateRect(root, "Limbs", Vector2.zero, new Vector2(1920, 1080));
        // ノード到着の演出（ノードの上・UI の下）。拡大演出のときも一緒に拡大される
        var fxLayer = UIShapes.CreateRect(root, "CollectFx", Vector2.zero, new Vector2(1920, 1080));
        collectFx = Application.isPlaying ? fxLayer.gameObject.AddComponent<CollectFx>() : null;
        if (collectFx != null) collectFx.settings = collectFxSettings;
        uiLayer = UIShapes.CreateRect(root, "UI", Vector2.zero, new Vector2(1920, 1080));

        BuildLimbs();
        BuildLines();
        BuildUI();

        ApplyHierarchyOverrides(canvasGo.transform);
        BuildLimbBloom();   // 人体図を「四肢なし＋手足の切り抜き」に組み替える（ヒエラルキーの差し替えより後）
        SetupLive2DView(canvasGo);   // Live2D があれば、専用カメラで写して女の子の絵の位置に貼る
    }

    void SetupCanvas(Canvas canvas)
    {
        canvasCamera = null;
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    }

    /// <summary>
    /// Live2D を真ん中の女の子の代わりに表示する。
    /// 専用カメラで Live2D だけを写して画像（RenderTexture）にし、女の子の絵（centerImage）の位置に貼る。
    /// ゲーム画面の中の 1 枚の絵になるので、背景 → Live2D → 線・回収点・ノード・UI の順に重なり、拡大演出・リザルトでも使える。
    /// Live2D 側（位置・Layer・描画の設定など）は何も変えない
    /// </summary>
    void SetupLive2DView(GameObject canvasGo)
    {
        ReleaseLive2DView();
        if (live2dModel == null || centerImage == null) return;

        // 写す範囲：Live2D の見た目の大きさ（Renderer の範囲）
        Bounds b = default;
        bool any = false;
        foreach (var r in live2dModel.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        if (!any || b.size.x < 0.001f || b.size.y < 0.001f)   // まだ見た目の大きさが取れないとき（初期化前など）は仮の範囲
            b = new Bounds(live2dModel.transform.position, Vector3.one * Mathf.Max(1f, live2dModel.transform.lossyScale.y) * 2f);

        Vector2 viewSize = centerSize;
        float aspect = viewSize.x / Mathf.Max(1f, viewSize.y);
        float halfH = Mathf.Max(b.extents.y, b.extents.x / Mathf.Max(0.01f, aspect));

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
        live2dCamera.orthographicSize = halfH * Mathf.Max(0.1f, live2dPadding) / Mathf.Max(0.01f, live2dViewZoom);
        live2dCamera.clearFlags = CameraClearFlags.SolidColor;
        live2dCamera.backgroundColor = new Color(0, 0, 0, 0);
        live2dCamera.cullingMask = 1 << live2dModel.layer;
        live2dCamera.nearClipPlane = 0.01f;
        live2dCamera.farClipPlane = 100f + b.size.z * 2f;
        live2dCamera.depth = -100;
        live2dCamera.targetTexture = live2dTexture;
        camGo.transform.position = new Vector3(b.center.x + live2dViewOffset.x, b.center.y + live2dViewOffset.y, b.min.z - 50f);
        camGo.transform.rotation = Quaternion.identity;

        // 女の子の絵の位置に貼る
        var rt = UIShapes.CreateRect(centerImage.transform.parent, "Live2DView", centerOffset, viewSize);
        rt.SetSiblingIndex(centerImage.transform.GetSiblingIndex());
        live2dView = rt.gameObject.AddComponent<RawImage>();
        live2dView.texture = live2dTexture;
        live2dView.raycastTarget = false;

        centerImage.gameObject.SetActive(false);   // もとの女の子の絵は隠す
    }

    void ReleaseLive2DView()
    {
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
            if (t is RectTransform rt)
            {
                if (o.overridePosition) rt.anchoredPosition = o.position;
                if (o.overrideSize) rt.sizeDelta = o.size;
                if (o.overrideScale) rt.localScale = o.scale;
            }
        }
    }

#if UNITY_EDITOR
    /// <summary>プレビュー画面上の t の変更を記録（エディタの自動記録から呼ばれる）</summary>
    public void RecordHierarchyChange(Transform t, bool sprite, bool color, bool active, bool position = false, bool size = false, bool scale = false)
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
        if (t is RectTransform rt)
        {
            if (position) { o.overridePosition = true; o.position = rt.anchoredPosition; }
            if (size) { o.overrideSize = true; o.size = rt.sizeDelta; }
            if (scale) { o.overrideScale = true; o.scale = rt.localScale; }
        }
    }
#endif

    void BuildLimbs()
    {
        // 回収点は円の上。画面上の左右で命名（プロト）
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
        // 新仕様では体力ゲージは出さない（侵食の見た目で表す）。確認用に showHpGauge で出せる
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
        if (IsLimbType(type)) return LimbLabel(string.IsNullOrEmpty(limb) ? LogicNodeTypes.LimbOf(type) : limb);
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

    /// <summary>ノード生成（レベルの区切りは nodestatus。交錯ノードはゲージ固定）</summary>
    ProtoNode CreateNode(ProblemNode pn)
    {
        var st = StatusOf(pn.type);
        var n = ProtoNode.Create(nodeLayer, pn.kind, pn.gauge, font);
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

        float ey = Mathf.Clamp(outerLineEdgeY, 0f, 540f);
        MakeLine("TopLeft", leftArm, new List<Vector2> { new Vector2(-960, ey), leftArm.pos });
        MakeLine("TopRight", rightArm, new List<Vector2> { new Vector2(960, ey), rightArm.pos });
        MakeLine("BottomLeft", leftLeg, new List<Vector2> { new Vector2(-960, -ey), leftLeg.pos });
        MakeLine("BottomRight", rightLeg, new List<Vector2> { new Vector2(960, -ey), rightLeg.pos });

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
        bool arc = name.Contains("Arc");   // 中央の円の線（ArcLeft / TopArc など）は薄い赤
        for (int i = 0; i < segs; i++)
        {
            var img = UIShapes.CreateLine(lineLayer, pts[i], pts[i + 1], arc ? arcLineThickness : basicLineThickness,
                                          arc ? arcLineColor : basicLineColor, name);
            if (!arc && basicLineSprite != null) img.sprite = basicLineSprite;
            l.visuals.Add(img);
        }
        // 線の上を這う赤黒い点（ノードが進む向きに流れる。位置は UpdateFlowDots）
        if (showFlowDots && (!arc || flowDotsOnArcs))
        {
            int n = Mathf.CeilToInt(l.length / Mathf.Max(20f, flowDotSpacing)) + 1;
            for (int i = 0; i < n; i++)
                l.dots.Add(UIShapes.CreateImage(lineLayer, name + "Dot", pts[0], Vector2.one * flowDotSize, UIShapes.SoftCircle, Color.clear));
        }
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

        // 置けないときの ✕
        crossMark = UIShapes.CreateRect(uiLayer, "CrossMark", Vector2.zero, Vector2.one * crossMarkSize);
        crossBars = new Image[2];
        for (int i = 0; i < 2; i++)
        {
            crossBars[i] = UIShapes.CreateImage(crossMark, "Bar" + i, Vector2.zero, new Vector2(crossMarkSize, crossMarkSize * 0.16f), UIShapes.White, violationColor);
            crossBars[i].rectTransform.localRotation = Quaternion.Euler(0, 0, i == 0 ? 45f : -45f);
        }
        crossMark.gameObject.SetActive(false);

        // UI はまとまりごとに入れ物（〇〇Group）に入れる。ヒエラルキーで入れ物を動かせば中身ごと動き、位置は記録されて再生後も残る
        // ---------- 左上：制限時間 ----------
        var timerGroup = UIShapes.CreateRect(uiLayer, "TimerGroup", new Vector2(-768, 488), new Vector2(314, 57));
        UIShapes.CreateFrame(timerGroup, "TimerLabelFrame", new Vector2(-82, 0), new Vector2(150, 57), FrameLine, FrameFill, 2f, frameSprite);
        UIShapes.CreateText(timerGroup, "TimerLabel", "制限時間", font, 28, UiText, TextAnchor.MiddleCenter,
                            new Vector2(-82, 0), new Vector2(150, 57), new Vector2(0.5f, 0.5f));
        UIShapes.CreateFrame(timerGroup, "TimerFrame", new Vector2(75, 0), new Vector2(164, 57), FrameLine, FrameFill, 2f, frameSprite);
        timerText = UIShapes.CreateText(timerGroup, "Timer", "", font, 40, Color.white, TextAnchor.MiddleCenter,
                                        new Vector2(75, 0), new Vector2(164, 57), new Vector2(0.5f, 0.5f));
        uiBlockers.Add(timerGroup);

        // スコアはゲーム中は表示しない（内部では数えていて、リザルトに出す）

        // ---------- 上中央：「再生」＋ ▶ ----------
        var playGroup = UIShapes.CreateRect(uiLayer, "PlayGroup", new Vector2(0, 486), new Vector2(250, 50));
        CreateRibbon(playGroup, "PlayRibbon", new Vector2(-70, -8), new Vector2(100, 18), new Color(0.30f, 0.29f, 0.29f, 0.95f));
        UIShapes.CreateText(playGroup, "PlayLabel", "再生", font, 30, UiText, TextAnchor.MiddleCenter,
                            new Vector2(-66, 4), new Vector2(110, 44), new Vector2(0.5f, 0.5f));
        executeButton = CreateButton(playGroup, "Execute", new Vector2(54, 0), new Vector2(125, 45), BtnOff);
        if (executeSprite != null)
        {
            var eimg = (Image)executeButton.targetGraphic;
            eimg.type = Image.Type.Simple;
            HideRim(playGroup, "Execute");
            eimg.sprite = executeSprite;
            eimg.color = Color.white;
            eimg.preserveAspect = true;
        }
        else
        {
            UIShapes.CreateImage(executeButton.transform, "Play", new Vector2(4, 0), new Vector2(28, 28), UIShapes.TriRight, Color.white);
        }
        executeButton.onClick.AddListener(() => { if (CurrentPhase == Phase.Route) executeRequested = true; });

        // ---------- 下中央：「造線数変更」＋ 硬さ 1 / 2 / 3 ----------
        var hardGroup = UIShapes.CreateRect(uiLayer, "HardnessGroup", new Vector2(0, -387), new Vector2(560, 60));
        CreateRibbon(hardGroup, "HardnessRibbon", new Vector2(-222, -7), new Vector2(185, 18), new Color(0.55f, 0.53f, 0.52f, 0.75f));
        UIShapes.CreateText(hardGroup, "HardnessLabel", "造線数変更", font, 30, UiText, TextAnchor.MiddleCenter,
                            new Vector2(-218, 4), new Vector2(200, 44), new Vector2(0.5f, 0.5f));
        for (int i = 0; i < 3; i++)
        {
            int hardness = i + 1;
            var btn = CreateButton(hardGroup, "Hardness" + hardness, new Vector2(-42 + i * 135, 0), new Vector2(125, 45), BtnOff);
            Sprite hs = HardnessSprite(i);
            if (hs != null)
            {
                var bimg = (Image)btn.targetGraphic;
                bimg.type = Image.Type.Simple;
                HideRim(hardGroup, "Hardness" + hardness);
                bimg.sprite = hs;
                bimg.preserveAspect = true;
            }
            else
            {
                // 横線に斜線を硬さの数だけ（モックの「╪」）
                var icon = UIShapes.CreateRect(btn.transform, "Icon", new Vector2(4, -2), new Vector2(60, 30));
                UIShapes.CreateLine(icon, new Vector2(-30, -1), new Vector2(30, 1), 2.5f, Color.white, "Base");
                for (int d = 0; d < hardness; d++)
                {
                    float x = (d - (hardness - 1) * 0.5f) * 11f;
                    UIShapes.CreateLine(icon, new Vector2(x - 6, -12), new Vector2(x + 6, 12), 3f, Color.white, "Slash");
                }
            }
            // 番号（ボタンの左上にはみ出す）
            var num = UIShapes.CreateText(btn.transform, "Num", hardness.ToString(), font, 40, Color.white, TextAnchor.MiddleCenter,
                                          new Vector2(-41, 22), new Vector2(40, 46), new Vector2(0.5f, 0.5f));
            num.fontStyle = FontStyle.Bold;
            num.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.6f);
            btn.onClick.AddListener(() => SelectHardness(hardness));
            hardnessButtons.Add(btn);
        }

        // ---------- 下：造線ゲージ（数値は出さない） ----------
        gaugeSize = new Vector2(730, 20);
        var gaugeGroup = UIShapes.CreateRect(uiLayer, "GaugeGroup", new Vector2(5, -460), new Vector2(740, 60));
        if (lineGaugeFrameSprite != null)
            gaugeBorder = UIShapes.CreateImage(gaugeGroup, "GaugeBorder", Vector2.zero, gaugeSize + new Vector2(8, 8), lineGaugeFrameSprite, Color.white);
        else
        {
            gaugeBorder = UIShapes.CreateImage(gaugeGroup, "GaugeBorder", Vector2.zero, gaugeSize + new Vector2(4, 4), UIShapes.White, new Color(0.45f, 0.42f, 0.40f, 0.7f));
            UIShapes.CreateImage(gaugeGroup, "GaugeBg", Vector2.zero, gaugeSize, UIShapes.White, new Color(0.14f, 0.13f, 0.13f));
        }
        gaugePreviewFill = CreateFill(gaugeGroup, "GaugePreview", gaugeSize, Color.white, Image.OriginHorizontal.Left);   // 色は TickGaugePreviewColor で白⇔黒に点滅
        gaugeFill = CreateFill(gaugeGroup, "GaugeFill", gaugeSize, new Color(0.80f, 0.76f, 0.72f), Image.OriginHorizontal.Left);
        if (lineGaugeFillSprite != null) { gaugeFill.sprite = lineGaugeFillSprite; gaugeFill.color = Color.white; }
        gaugeLostFill = CreateFill(gaugeGroup, "GaugeLost", gaugeSize, new Color(0.40f, 0.05f, 0.05f), Image.OriginHorizontal.Right);
        // 今の残量の位置に縦線（モックの目盛り）
        gaugeMarker = UIShapes.CreateImage(gaugeGroup, "GaugeMarker", Vector2.zero, new Vector2(2, 60), UIShapes.White, new Color(0.85f, 0.82f, 0.80f, 0.8f));

        // ---------- 左下：オプション等のアイコン枠 ----------
        var menuGroup = UIShapes.CreateRect(uiLayer, "MenuGroup", new Vector2(-796, -492), new Vector2(258, 39));
        Vector2[] iconPos = { new Vector2(-69, 0), new Vector2(69, 0) };
        bool anyIcon = false;
        for (int i = 0; i < iconPos.Length; i++)
        {
            Sprite ms = menuIconSprites != null && i < menuIconSprites.Length ? menuIconSprites[i] : null;
            if (ms != null)
            {
                var mi = UIShapes.CreateImage(menuGroup, "MenuIcon" + (i + 1), iconPos[i], new Vector2(120, 39), ms, Color.white);
                mi.preserveAspect = true;
                anyIcon = true;
            }
            else if (showMenuIconSlots)
            {
                UIShapes.CreateFrame(menuGroup, "MenuIcon" + (i + 1), iconPos[i], new Vector2(120, 39), FrameLine, FrameFill, 2f, frameSprite);
                anyIcon = true;
            }
        }
        if (anyIcon) uiBlockers.Add(menuGroup);

        // ---------- 右下：操作説明・状態（見出し＋2行） ----------
        var infoGroup = UIShapes.CreateRect(uiLayer, "InfoGroup", new Vector2(747, -447), new Vector2(370, 122));
        float[] rowY = { 45, 1, -44 };
        float[] rowH = { 31, 33, 33 };
        for (int i = 0; i < 3; i++)
        {
            UIShapes.CreateFrame(infoGroup, "InfoFrame" + (i + 1), new Vector2(0, rowY[i]), new Vector2(370, rowH[i]), FrameLine, FrameFill, 2f, frameSprite);
            infoTexts[i] = UIShapes.CreateText(infoGroup, "Info" + (i + 1), "", font, 18, UiText, TextAnchor.MiddleLeft,
                                               new Vector2(-175, rowY[i]), new Vector2(352, rowH[i]), new Vector2(0f, 0.5f));
        }
        uiBlockers.Add(infoGroup);

        // 描画中の補助
        startMarker = UIShapes.CreateImage(uiLayer, "DrawStart", Vector2.zero, new Vector2(16, 16), UIShapes.Circle, Color.white);
        startMarker.gameObject.SetActive(false);
        hintText = UIShapes.CreateText(uiLayer, "Hint", "", font, 22, InvalidCol, TextAnchor.LowerLeft,
                                       Vector2.zero, new Vector2(400, 30), new Vector2(0f, 0f));
        hintText.gameObject.AddComponent<Outline>().effectColor = Color.black;

        SelectHardness(1);
        SetRouteInteractable(!Application.isPlaying);   // 非再生中のプレビューはモックと見比べやすいよう明るく
        UpdateGaugeUI(0f);
        UpdateScore();
    }

    Image CreateFill(Transform parent, string name, Vector2 size, Color c, Image.OriginHorizontal origin)
    {
        var img = UIShapes.CreateImage(parent, name, Vector2.zero, size, UIShapes.White, c);
        img.type = Image.Type.Filled;
        img.fillMethod = Image.FillMethod.Horizontal;
        img.fillOrigin = (int)origin;
        return img;
    }

    /// <summary>ボタン画像を差し替えたときは仮の縁を消す</summary>
    static void HideRim(Transform parent, string buttonName)
    {
        var rim = parent.Find(buttonName + "Rim");
        if (rim != null) rim.gameObject.SetActive(false);
    }

    /// <summary>文字の下に敷く斜めの帯</summary>
    Image CreateRibbon(Transform parent, string name, Vector2 pos, Vector2 size, Color c)
    {
        return ribbonSprite != null
            ? UIShapes.CreateImage(parent, name, pos, size, ribbonSprite, Color.white)
            : UIShapes.CreateImage(parent, name, pos, size, UIShapes.Ribbon, c);
    }

    Button CreateButton(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
    {
        // 縁（少し明るい角丸）→ 本体
        var rim = UIShapes.CreateImage(parent, name + "Rim", pos, size + new Vector2(4, 4),
                                       pillSprite != null ? pillSprite : UIShapes.Pill, new Color(0.62f, 0.60f, 0.58f, 0.55f));
        rim.type = Image.Type.Sliced;
        if (pillSprite != null) rim.gameObject.SetActive(false);

        var img = UIShapes.CreateImage(parent, name, pos, size, pillSprite != null ? pillSprite : UIShapes.Pill, color);
        img.type = Image.Type.Sliced;
        img.raycastTarget = true;
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        var cb = btn.colors;
        cb.disabledColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        btn.colors = cb;
        img.gameObject.AddComponent<CanvasGroup>();   // 押せない間は文字・アイコンごと暗くする（SetRouteInteractable）
        return btn;
    }

    /// <summary>点 p（画面の座標）が制限時間・アイコン枠・説明欄などの UI に隠れるか（r = 余白）。UI を動かしても今の位置で判定</summary>
    bool HiddenByUI(Vector2 p, float r)
    {
        var corners = new Vector3[4];
        foreach (var b in uiBlockers)
        {
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            b.GetWorldCorners(corners);
            Vector2 min = root.InverseTransformPoint(corners[0]);
            Vector2 max = root.InverseTransformPoint(corners[2]);
            if (p.x > min.x - r && p.x < max.x + r && p.y > min.y - r && p.y < max.y + r) return true;
        }
        return false;
    }

    /// <summary>ノード（中心 p）の下に出す種類の札が、画面の中に収まり UI にも隠れないか</summary>
    bool TagBelowVisible(Vector2 p)
    {
        float ty = p.y - (nodeSize * 0.5f + 14f);
        if (ty - 14f < -540f) return false;                    // 画面の下からはみ出す
        return !HiddenByUI(new Vector2(p.x, ty), 16f);         // 右下の説明欄・左下のアイコン枠などに隠れる
    }

    // ======================= ゲーム進行 =======================

    IEnumerator GameLoop()
    {
        var shownTypes = new HashSet<int>();   // このステージで説明を出したノードの種類
        for (problemIndex = 0; problemIndex < problemCount; problemIndex++)
        {
            var problem = GenerateProblem();
            ApplyProblemLineGauge();   // 造線ゲージの最大値は問題ごと（fixedproblem の linegauge）

            // --- 問題準備フェーズ ---
            CurrentPhase = Phase.Preview;
            if (problemIndex == 0) yield return ShowInfo("stage_start");   // ステージの始め（チュートリアルなど）
            yield return ShowInfo("phase_preview");
            var previews = new List<ProtoNode>();
            var perLine = new int[lines.Count];
            for (int i = 0; i < problem.Count; i++)
            {
                var line = lines[problem[i].line];
                if (!line.alive) continue;
                int k = perLine[problem[i].line]++;
                var n = CreateNode(problem[i]);
                n.SetOrder(problem[i].order > 0 ? problem[i].order : i + 1);
                float pd = nodeSize * 0.8f + k * Mathf.Max(64f, nodeSize * 1.25f);
                n.Rect.anchoredPosition = line.Sample(pd);
                n.SetTagAbove(!TagBelowVisible(n.Rect.anchoredPosition));   // 下の札が画面の外・UI に隠れるなら上に
                PlaceOrderBadge(n, line, pd);
                previews.Add(n);
                if (shownTypes.Add(problem[i].type)) yield return ShowInfo("first_node", problem[i].type);   // 初めて出た種類の説明
                yield return new WaitForSeconds(previewRevealInterval);
            }

            // --- 経路フェーズ（硬さ選択・造線） ---
            CurrentPhase = Phase.Route;
            yield return ShowInfo("phase_route");
            executeRequested = false;
            timeLeft = routePhaseSeconds;
            SetRouteInteractable(true);
            while (timeLeft > 0f && !executeRequested)
            {
                if (!zooming) timeLeft = Mathf.Max(0f, timeLeft - Time.deltaTime);
                yield return null;
            }
            SetRouteInteractable(false);
            foreach (var p in previews) Destroy(p.gameObject);

            // --- 実行フェーズ（操作不可） ---
            CurrentPhase = Phase.Execute;
            yield return ShowInfo("phase_execute");
            int spawned = 0;
            float t = 0f;
            while (spawned < problem.Count || moving.Count > 0)
            {
                if (CurrentPhase == Phase.GameOver) yield break;
                if (zooming) { yield return null; continue; }   // 部位欠損の拡大中は止める（出現・移動・ゲージ）
                float dtx = Time.deltaTime * FastForwardMul;   // 長押し中は早送り
                t += dtx;
                while (spawned < problem.Count && t >= problem[spawned].time)
                {
                    SpawnMoving(problem[spawned]);
                    spawned++;
                }
                UpdateMoving(dtx);
                yield return null;
            }
            if (CurrentPhase == Phase.GameOver) yield break;
            UpdateDyingLines(true);   // 全部のノードが終わった → 消える予定の線を消す
            SaveSpawnLog();
            yield return new WaitForSeconds(0.8f);
        }

        StageClear();
    }

    /// <summary>InfoWindow（infowindow_master.csv）を出す。出たら閉じるまで待つ（開いている間は Time.timeScale = 0）</summary>
    IEnumerator ShowInfo(string trigger, int value = 0)
    {
        if (!useInfoWindow || !Application.isPlaying) yield break;
        if (!InfoWindow.Trigger(trigger, stageNumber, value, "logic")) yield break;
        while (InfoWindow.IsOpen) yield return null;
    }

    /// <summary>
    /// 問題ごとの造線ゲージ（fixedproblem の linegauge）。問題の始めに最大値をその値にして満タンに戻す。
    /// 前の問題から残っている造線の分は使用中のまま（消すと返ってくる）。腕の欠損による上限の減少も引き続き効く
    /// </summary>
    void ApplyProblemLineGauge()
    {
        if (!useFixedSpawn || fixedStageProblems == null || problemIndex >= fixedStageProblems.Count) return;
        float g = fixedStageProblems[problemIndex].linegauge;
        if (g <= 0f) return;

        int lostArms = 0;
        foreach (var l in limbs) if (l.isArm && l.lost) lostArms++;
        float used = 0f;
        foreach (var d in drawnLines) used += d.cost;

        maxLineGauge = g;
        currentMaxLineGauge = Mathf.Max(0f, g - armLostGaugePenalty * lostArms);
        lineGauge = Mathf.Max(0f, currentMaxLineGauge - used);
        UpdateGaugeUI(0f);
        Debug.Log($"[指定出現] 問題{problemIndex + 1} の造線ゲージ最大値 = {g:0}（使用中 {used:0}）");
    }

    /// <summary>
    /// 出現順の番号バッジを見える位置に置く。ふだんは右上。
    /// 画面の外・制限時間などの枠にかかるときは、ノードの周り 8 方向から見える所を探し、
    /// どこも隠れるときは少し離して置く（線の上＝前後のノードと重なる向きはなるべく避ける）
    /// </summary>
    void PlaceOrderBadge(ProtoNode n, BasicLine line, float dist)
    {
        Vector2 p = line.Sample(dist);
        Vector2 dir = line.Sample(Mathf.Min(line.length, dist + 5f)) - line.Sample(Mathf.Max(0f, dist - 5f));
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector2.right;
        float r = Mathf.Max(20f, nodeSize * 0.32f) * 0.5f + 4f;
        float[] radii = { 0.51f, 0.75f, 1.0f, 1.3f };   // ノードの大きさに対する中心からの距離（0.51 = 右上の角）

        Vector2 best = ProtoNode.BadgeOffset(new Vector2(1, 1), nodeSize);
        float bestScore = float.MaxValue;
        for (int ri = 0; ri < radii.Length; ri++)
        {
            for (int ai = 0; ai < 8; ai++)
            {
                float deg = 45f + ai * 45f;   // 右上から反時計回り
                Vector2 c = new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad));
                Vector2 off = ri == 0 && ai % 2 == 0
                    ? ProtoNode.BadgeOffset(c, nodeSize)          // 斜めの4つの角はいつもの位置
                    : c * nodeSize * Mathf.Max(radii[ri], 0.62f);  // 上下左右は少し離す
                Vector2 bp = p + off;
                bool hidden = Mathf.Abs(bp.x) > 960f - r || Mathf.Abs(bp.y) > 540f - r || HiddenByUI(bp, r);
                if (hidden) continue;
                float score = ri * 1.0f
                            + Mathf.Abs(Vector2.Dot(c, dir)) * 0.8f
                            + (n.HasTag && (n.TagAbove ? c.y > 0.1f : c.y < -0.1f) ? 0.5f : 0f)   // 種類の札がある側は避ける
                            + (ri == 0 && ai == 0 ? 0f : 0.3f);       // 見えるなら右上（いつもの位置）を優先
                if (score < bestScore) { bestScore = score; best = off; }
            }
        }
        n.SetBadgeOffset(best);
    }

    List<ProblemNode> GenerateProblem()
    {
        var list = new List<ProblemNode>();

        // 指定出現（マスターあり）：問題ごとにグループを抽選し、nodeposition1 から順に出せる基本線を探す
        if (fixedStageProblems != null && problemIndex < fixedStageProblems.Count)
        {
            System.Func<int, int> resolve = pos =>
            {
                if (pos < 1 || pos >= LogicFixedSpawner.PositionLineNames.Length) return -1;
                int li = FindLineIndex(LogicFixedSpawner.PositionLineNames[pos]);
                return li >= 0 && Usable(lines[li]) && lines[li].spawnable ? li : -1;
            };
            foreach (var sp in fixedSpawner.Generate(fixedStageProblems[problemIndex], resolve, spawnInterval))
                list.Add(new ProblemNode
                {
                    line = sp.line,
                    kind = sp.bad ? ProtoNode.Kind.Bad : ProtoNode.Kind.Good,
                    gauge = StartGaugeOf(sp.type),
                    time = sp.time,
                    order = sp.order,
                    type = sp.type,
                    limb = sp.limb
                });
            ResolveLimbTargets(list);
            return list;
        }

        // 確率出現：サイド → 基本線 の順に抽選。円弧からは出現しない
        if (stageProblems != null && problemIndex < stageProblems.Count)
        {
            var leftLines = new List<int>();
            var rightLines = new List<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (!Usable(l) || !l.spawnable) continue;
                if (l.name.EndsWith("Left")) leftLines.Add(i);
                else if (l.name.EndsWith("Right")) rightLines.Add(i);
            }
            foreach (var sp in randomSpawner.Generate(stageProblems[problemIndex], leftLines, rightLines, spawnInterval))
                list.Add(new ProblemNode
                {
                    line = sp.line,
                    kind = sp.bad ? ProtoNode.Kind.Bad : ProtoNode.Kind.Good,
                    gauge = StartGaugeOf(sp.type),
                    time = sp.time,
                    order = sp.order,
                    type = sp.type,
                    limb = sp.limb
                });
            ResolveLimbTargets(list);
            return list;
        }

        return list;
    }

    /// <summary>帰属ノード（type6〜9）の対応部位を nodetype から決める（6 左腕 / 7 右腕 / 8 左足 / 9 右足）</summary>
    void ResolveLimbTargets(List<ProblemNode> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var pn = list[i];
            if (!IsLimbType(pn.type)) continue;
            if (string.IsNullOrEmpty(pn.limb) || FindLimb(pn.limb) == null) pn.limb = LogicNodeTypes.LimbOf(pn.type);
            list[i] = pn;
        }
    }

    // ======================= 造線の描画 =======================

    static bool ClickMode => GameSettings.Operation == GameSettings.OperationType.Click;

    void HandleDrawingInput()
    {
        Vector2 p = MouseLocal();

        if (RightDown())
        {
            if (drawing) CancelDrawing();
            else TryDeleteDrawn(p);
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
        float bestD = snapRadius, bestAlong = 0f;
        Vector2 bestPt = Vector2.zero;
        foreach (var l in lines)
        {
            if (!Usable(l)) continue;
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
    /// 新仕様：終点 = カーソルの下の基本線（snapRadius 以内）。
    /// 始点→終点の間で 基本線を跨ぐ（ルール1）/ 中央の円を通る（ルール2）/ 造線を跨ぐ（ルール4）/ ゲージ不足（ルール6）なら置けない
    /// </summary>
    DrawEval EvaluateOnCursor(Vector2 mouse)
    {
        var e = new DrawEval { end = mouse, valid = false, reason = DropHere };
        Vector2 s = drawStart;

        // 終点：始点の線以外で一番近い基本線（同じ点に複数の線が集まる所でも別の線を選べるように）
        BasicLine best = null;
        float bestD = snapRadius, bestAlong = 0f;
        Vector2 bestPt = mouse;
        bool nearStartLine = false;
        foreach (var l in lines)
        {
            if (!Usable(l)) continue;
            float d = l.Closest(mouse, out var pt, out var along);
            if (d > snapRadius) continue;
            if (l == drawStartLine) { nearStartLine = true; continue; }
            if (d <= bestD) { bestD = d; best = l; bestPt = pt; bestAlong = along; }
        }
        if (best == null)
        {
            if (nearStartLine) { e.onLine = true; e.reason = "同じ基本線には繋げません"; }
            return e;
        }

        e.onLine = true;
        e.end = bestPt;
        e.length = Vector2.Distance(s, bestPt);
        e.cost = e.length / pixelsPerMeter * costPerMeter;
        if (e.length < minLineLength) { e.reason = "短すぎます"; return e; }

        // 終点も始点と同じく、造線の端の禁止範囲（ルール5）・画面の端の赤枠（ルール3）には置けない
        e.endNearDrawn = DrawnEndNear(bestPt);
        e.endOnEdge = OnStartEdge(bestPt);

        // 途中で跨いだ線（端の近くの接触は数えない）
        const float ignoreEnds = 6f;
        float firstCross = float.MaxValue;
        foreach (var l in lines)
        {
            if (!l.alive) continue;
            for (int i = 1; i < l.pts.Count; i++)
            {
                if (!SegSeg(s, bestPt, l.pts[i - 1], l.pts[i], out float t, out _)) continue;
                float a = t * e.length;
                if (a < ignoreEnds || a > e.length - ignoreEnds || a >= firstCross) continue;
                firstCross = a; e.crossedLine = l;
            }
        }
        float firstDrawn = float.MaxValue;
        foreach (var d in drawnLines)
        {
            if (!SegSeg(s, bestPt, d.a, d.b, out float t, out _)) continue;
            float a = t * e.length;
            if (a < ignoreEnds || a > e.length - ignoreEnds || a >= firstDrawn) continue;
            firstDrawn = a; e.crossedDrawn = d;
        }
        e.hitCenter = CrossesCenter(s, bestPt);
        e.hitGauge = e.cost > lineGauge + 0.001f;

        if (e.crossedLine != null) { e.reason = "基本線を跨いで書けません"; return e; }
        if (e.hitCenter) { e.reason = "中央には書けません"; return e; }
        if (e.crossedDrawn != null) { e.reason = "造線を跨いで書けません"; return e; }
        if (e.hitGauge) { e.reason = "造線ゲージが足りません"; return e; }
        if (e.endNearDrawn != null || e.endOnEdge) { e.reason = "設置禁止範囲です"; return e; }

        e.valid = true;
        e.endLine = best;
        e.endDist = bestAlong;
        e.reason = "";
        return e;
    }

    /// <summary>
    /// ルール2：線分が中央の設置禁止範囲を通るか。
    /// 禁止範囲 = 円（半径 × centerForbiddenRate）の中。ただし ⑨（上の円弧）がまだ無い間は両腕より上の部分、
    /// ⑩（下の円弧）がまだ無い間は両足より下の部分は通れる（仕様の「黄色の部分」。人体図を跨いで左右を結べる）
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
        float reach = len + snapRadius;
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
        if (hitKind == 1) { e.endNearDrawn = DrawnEndNear(e.end); e.endOnEdge = OnStartEdge(e.end); }

        if (hitKind == 2) { e.reason = "造線を跨いで書けません"; return e; }
        if (hitLine == drawStartLine) { e.reason = "同じ基本線には繋げません"; return e; }
        if (bestAlong < minLineLength) { e.reason = "短すぎます"; return e; }
        if (e.hitCenter) { e.reason = "中央には書けません"; return e; }
        if (e.hitGauge) { e.reason = "造線ゲージが足りません"; return e; }
        if (e.endNearDrawn != null || e.endOnEdge) { e.reason = "設置禁止範囲です"; return e; }

        e.valid = true;
        e.endLine = hitLine;
        e.endDist = hitLineDist;
        e.reason = "";
        return e;
    }

    /// <summary>点 p が既存の造線の端の設置禁止範囲（forbiddenRadius）に入っていれば、その造線</summary>
    DrawnLine DrawnEndNear(Vector2 p)
    {
        foreach (var d in drawnLines)
            if (Vector2.Distance(p, d.a) < forbiddenRadius || Vector2.Distance(p, d.b) < forbiddenRadius) return d;
        return null;
    }

    /// <summary>点 p が画面の端の赤枠（startEdgeMargin）に入っているか</summary>
    bool OnStartEdge(Vector2 p) => Mathf.Abs(p.x) > 960f - startEdgeMargin || Mathf.Abs(p.y) > 540f - startEdgeMargin;

    void ShowPreview(DrawEval e)
    {
        // 確定できる = 白 / 置けない = 灰色（禁止ルールに触れた所は UpdateViolationVisuals で赤く点滅）
        Color c = e.valid ? Color.white : unplaceableColor;
        DrawDashed(drawStart, e.end, c);
        startMarker.color = c;

        hintText.text = e.valid ? $"-{e.cost:0}" : e.reason;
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

    /// <summary>造線を作って登録（プレイヤーの造線・線追加ノードの造線で共通）</summary>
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

        // 開始禁止範囲の表示（経路フェーズ中のみ）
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
            if (d.auto) continue;   // 線追加ノードの造線は消せない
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

    /// <summary>✕ を一瞬（0.6 秒）出す</summary>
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
            d.lifeLeft -= dt;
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
            m.node.SetAlpha(m.onDrawn != null ? AlphaOf(m.onDrawn) : 1f);

        if (!drawing) UpdateGaugeUI(0f);
    }

    // ======================= 禁止ルールの点滅 =======================

    /// <summary>禁止ルールに触れた所を赤く点滅（ルール1 基本線 / 2 中央の円 / 3 画面の端の赤枠 / 4 造線 / 5 開始禁止範囲 / 6 造線ゲージ）＋ ✕</summary>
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

        // ルール3：画面の端の赤枠（出た直後が一番濃く、だんだん消える）。終点が赤枠に入っている間は出し続ける
        if (show && lastEval.endOnEdge) edgeFrameTime = edgeFrameSeconds;
        if (edgeFrameTime > 0f) edgeFrameTime -= Time.unscaledDeltaTime;
        float ea = edgeFrameTime > 0f ? Mathf.Clamp01(edgeFrameTime / Mathf.Max(0.01f, edgeFrameSeconds)) * Mathf.Lerp(0.6f, 0.9f, k) : 0f;
        foreach (var img in edgeFrame) { var ec = violationColor; ec.a = ea; img.color = ec; }

        // 置けないときの ✕（描画中に禁止ルールに触れている間はカーソルに、ルール3・5 は一瞬だけ）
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
            bool flash = (flashForbiddenTime > 0f && flashForbidden.Contains(d))
                      || (show && lastEval.endNearDrawn == d);   // 終点が禁止範囲に入っている間も点滅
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
        var record = spawnLog?.Add(problemIndex + 1, pn.order, pn.time, pn.type, pn.kind == ProtoNode.Kind.Bad,
                                   LineLabel(line.name), IsLimbType(pn.type) ? LimbLabel(pn.limb) : "");
        if (!Usable(line))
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
        RegisterSpawnOverlaps(m);   // 出現した瞬間に重なっている分は「交差」に数えない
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
                            Debug.Log($"[交錯] 交錯ノードが反転 → {(a.node.CurrentKind == ProtoNode.Kind.Good ? "良性" : "悪性")}");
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
        var cands = lines.FindAll(x => Usable(x) && x.length > addLineEndMargin * 2f);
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

        for (int i = moving.Count - 1; i >= 0; i--)
        {
            var m = moving[i];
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

            float step = nodeSpeed * (m.type == TypeFast ? fastSpeedRate : 1f) * dt;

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
                    if (!cur.next.alive)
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
                if (CurrentPhase == Phase.GameOver) return;
                if (zooming) return;   // 部位が欠損した → このフレームの残りの移動も止める
            }
        }

        foreach (var mv in moving) mv.node.SetTagAbove(!TagBelowVisible(mv.node.Rect.anchoredPosition));   // 札が隠れるなら上に
        CheckCrossings();   // type9 交差：移動後の位置で重なりを判定
        UpdateDyingLines(); // ノードが渡りきった線を消す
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

    /// <summary>type4 重圧：硬さ（残り通過回数）が heavyMinHardness 以上の造線だけ通れる。秒間消滅では選んだ硬さで判定</summary>
    bool CanPass(DrawnLine d, int nodeType) => nodeType != TypeHeavy || d.remaining >= heavyMinHardness;

    void EnterDrawn(MovingNode m, DrawnLine d, bool atA)
    {
        m.onDrawn = d;
        m.fromA = atA;
        m.drawnPos = 0f;
        d.occupants++;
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
        int lv = m.node.Level;                                  // 1〜4（悪性なら Lv-1〜-4）
        bool bad = m.node.CurrentKind == ProtoNode.Kind.Bad;
        int scoreBefore = Score;
        float sanBefore = san;
        float rate = 1f;
        float sanLoss = st.San(bad, lv);
        float damage = st.Damage(bad, lv);
        string note = "";

        // 帰属（type6〜9）：良性を対応する部位 → スコア×〇 ／ 違う部位 → SAN が △＋今のレベルの SAN 減少量。悪性は通常どおり
        if (!bad && IsLimbType(m.type) && m.targetLimb != null)
        {
            if (m.targetLimb == limb) { rate = limbMatchScoreRate; note = "（対応部位）"; }
            else
            {
                sanLoss += limbMismatchSan;
                dangerFlash = Mathf.Max(dangerFlash, damageFlash * 0.5f);
                note = "（違う部位）";
            }
        }

        AddScore(Mathf.RoundToInt(st.Score(bad, lv) * rate));
        if (sanLoss > 0f) san = Mathf.Max(0f, san - sanLoss);
        (bad ? badCollected : goodCollected)[lv - 1]++;
        CollectFlash(bad, limb);              // 背景の点滅（成功＝青白い／失敗＝赤い）
        if (useCollectFx && collectFx != null) collectFx.Collect(limb.pos, bad, lv);   // 円・花びら
        if (sanLoss > 0f) GlitchKick();       // SAN が減った → 文字化け・顔のノイズ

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

        if (damage > 0f) Damage(limb, damage);   // 最後に（欠損 → ゲームオーバーでもログが残るように）
    }

    void Damage(Limb limb, float dmg)
    {
        limb.hp = Mathf.Max(0f, limb.hp - dmg);
        limb.hpFill.fillAmount = limb.hp / limb.maxHp;
        if (limb.gauge != null) limb.gauge.fillAmount = limb.hp / limb.maxHp;   // 白い枠が欠ける
        if (hpBarFillSprite == null) limb.hpFill.color = Color.Lerp(new Color(0.95f, 0.25f, 0.2f), new Color(0.3f, 0.9f, 0.4f), limb.hp / limb.maxHp);
        dangerFlash = Mathf.Max(dangerFlash, damageFlash);   // ダメージで一瞬赤くなる
        DarkHit(dmg);                                        // 周りの暗さが内側へ踏み込む
        if (limb.hp <= 0f) LoseLimb(limb);
    }

    void LoseLimb(Limb limb)
    {
        limb.lost = true;
        bool zoom = lostZoom && Application.isPlaying && root != null;
        if (zoom) StartLostZoom(limb);                       // 回収点は拡大が終わってから消す
        else limb.root.gameObject.SetActive(false);
        PlayLimbBloom(limb);   // 手足を消して彼岸花を咲かせる
        if (useCollectFx && collectFx != null) collectFx.LimbLost(limb.pos);   // 花びらが大きく舞い散る＋途切れていく赤い円
        dangerFlash = Mathf.Min(1f, Mathf.Max(dangerFlash, damageFlash * 2f));   // 欠損は強めに脈打つ
        DarkHit(darkLostHit);   // 欠損した瞬間に強く一打ち
        beatTimer = 0.25f;      // すぐ鼓動が始まる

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
        if (allLost)
        {
            if (zoom) pendingGameOver = true;   // 拡大を見せてからゲームオーバー
            else GameOver();
        }
    }

    // ======================= 部位欠損の拡大演出 =======================

    void StartLostZoom(Limb limb)
    {
        zoomQueue.Enqueue(limb);
        zooming = true;
        if (zoomRoutine == null) zoomRoutine = StartCoroutine(LostZoomCo());
    }

    /// <summary>
    /// HP が 0 になった部位へ寄って lostZoomSeconds 秒止め、元に戻す。その間ゲームの進行は止まる
    /// （Time.timeScale は変えないので、彼岸花・渦・赤い演出は動き続ける）
    /// </summary>
    IEnumerator LostZoomCo()
    {
        if (uiGroup == null && uiLayer != null)
        {
            uiGroup = uiLayer.GetComponent<CanvasGroup>();
            if (uiGroup == null) uiGroup = uiLayer.gameObject.AddComponent<CanvasGroup>();
        }

        while (zoomQueue.Count > 0)
        {
            var limb = zoomQueue.Dequeue();
            Vector2 focus = ZoomFocusOf(limb);

            yield return ZoomStep(focus, 0f, 1f);                                    // 寄る
            float t = 0f;
            while (t < lostZoomSeconds) { t += Time.unscaledDeltaTime; yield return null; }   // 止める
            if (limb.root != null) limb.root.gameObject.SetActive(false);           // 回収点を消す
            yield return ZoomStep(focus, 1f, 0f);                                    // 戻る
        }

        zoomRoutine = null;   // 自分自身を止めないように先に外す
        ResetZoom();
        if (pendingGameOver) { pendingGameOver = false; GameOver(); yield break; }
        // 部位を失ったときの説明（出ている間はゲームを止めておく）
        zooming = true;
        yield return ShowInfo("limb_lost");
        zooming = false;
    }

    IEnumerator ZoomStep(Vector2 focus, float from, float to)
    {
        float dur = Mathf.Max(0.01f, lostZoomEaseSeconds), t = 0f;
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            ApplyZoom(focus, Mathf.SmoothStep(from, to, Mathf.Clamp01(t / dur)));
            yield return null;
        }
        ApplyZoom(focus, to);
    }

    /// <summary>e = 0（等倍）〜 1（focus を画面の中心に lostZoomScale 倍）。画面の外の黒が見えないよう寄せ過ぎない</summary>
    void ApplyZoom(Vector2 focus, float e)
    {
        if (root == null) return;
        float k = Mathf.Lerp(1f, Mathf.Max(1f, lostZoomScale), e);
        Vector2 pos = -focus * e * k;
        pos.x = Mathf.Clamp(pos.x, -960f * (k - 1f), 960f * (k - 1f));
        pos.y = Mathf.Clamp(pos.y, -540f * (k - 1f), 540f * (k - 1f));
        root.localScale = new Vector3(k, k, 1f);
        root.anchoredPosition = pos;
        if (uiGroup != null) uiGroup.alpha = lostZoomHideUI ? 1f - e : 1f;
    }

    void ResetZoom()
    {
        zooming = false;
        zoomQueue.Clear();
        if (zoomRoutine != null) { StopCoroutine(zoomRoutine); zoomRoutine = null; }
        if (root != null) { root.localScale = Vector3.one; root.anchoredPosition = Vector2.zero; }
        if (uiGroup != null) uiGroup.alpha = 1f;
    }

    /// <summary>拡大の中心（画面の座標）。BodyPart = 女の子の手足の切り抜き（無ければ回収点）</summary>
    Vector2 ZoomFocusOf(Limb limb)
    {
        if (lostZoomTarget == LostZoomTarget.BodyPart && limb.limbImage != null && root != null)
        {
            var c = new Vector3[4];
            limb.limbImage.rectTransform.GetWorldCorners(c);
            Vector2 a = root.InverseTransformPoint(c[0]), b = root.InverseTransformPoint(c[2]);
            return (a + b) * 0.5f;
        }
        return limb.pos;
    }

    // ======================= 四肢欠損の彼岸花演出 =======================

    void BuildLimbBloom()
    {
        if (!useLimbBloom || centerImage == null) return;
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

    /// <summary>
    /// 基本線を消す。ただし上をノードが進んでいる間（造線から降りてくる途中も含む）は、渡りきるまで残す。
    /// 残している間は点滅し、ノードの出現元・造線の端には使えない（UpdateDyingLines で消える）
    /// </summary>
    void KillLine(BasicLine l)
    {
        if (!l.alive || l.dying) return;
        // 繋がっていた造線も消滅
        for (int i = drawnLines.Count - 1; i >= 0; i--)
        {
            var d = drawnLines[i];
            if (d.lineA == l || d.lineB == l) Vanish(d);
        }
        // この線に合流する円弧も消滅
        foreach (var other in lines.ToArray())
            if (other.next == l) KillLine(other);

        if (HasNodesOn(l) || lines.Exists(o => o.dying && o.next == l)) { l.dying = true; return; }
        FinishKill(l);
    }

    void FinishKill(BasicLine l)
    {
        l.dying = false;
        l.alive = false;
        foreach (var v in l.visuals) if (v != null) v.gameObject.SetActive(false);
    }

    /// <summary>その線の上にいるノードがあるか（造線を渡ってその線に降りてくる途中も含む）</summary>
    bool HasNodesOn(BasicLine l) =>
        moving.Exists(m => m.onDrawn != null ? (m.fromA ? m.onDrawn.lineB : m.onDrawn.lineA) == l : m.line == l);

    /// <summary>消える予定の線のうち、ノードが渡りきったものを消す（force = 残っていても全部消す）</summary>
    void UpdateDyingLines(bool force = false)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var l in lines)
            {
                if (!l.dying) continue;
                if (force || (!HasNodesOn(l) && !lines.Exists(o => o.dying && o.next == l)))
                {
                    FinishKill(l);
                    changed = true;
                }
            }
        }
    }

    /// <summary>ノードの出現元・造線の端に使える線か（消える予定の線は使えない）</summary>
    static bool Usable(BasicLine l) => l != null && l.alive && !l.dying;

    /// <summary>基本線の上の赤黒い点を、ノードが進む向きにゆっくり流す（消えた線では隠す・消える予定の線では一緒に点滅）</summary>
    void UpdateFlowDots()
    {
        float sp = Mathf.Max(20f, flowDotSpacing);
        float off = Mathf.Repeat((Application.isPlaying ? Time.time : 0f) * flowDotSpeed, sp);
        float blink = BlinkAlpha();
        foreach (var l in lines)
        {
            if (l.dots.Count == 0) continue;
            bool show = showFlowDots && l.alive;
            float la = l.dying ? blink : 1f;
            for (int i = 0; i < l.dots.Count; i++)
            {
                var img = l.dots[i];
                if (img == null) continue;
                float d = off + i * sp;
                bool on = show && d <= l.length;
                img.enabled = on;
                if (!on) continue;
                img.rectTransform.anchoredPosition = l.Sample(d);
                var c = flowDotColor; c.a *= la;
                img.color = c;
            }
        }
    }

    /// <summary>消える予定の線を点滅させる</summary>
    void UpdateDyingVisuals()
    {
        float k = BlinkAlpha();
        foreach (var l in lines)
        {
            if (!l.dying) continue;
            bool arc = l.name.Contains("Arc");
            var baseCol = arc ? arcLineColor : basicLineColor;
            foreach (var v in l.visuals)
            {
                if (v == null) continue;
                var c = baseCol; c.a = baseCol.a * k; v.color = c;
            }
        }
    }

    void GameOver()
    {
        ResetZoom();
        CurrentPhase = Phase.GameOver;
        SetRouteInteractable(false);
        Time.timeScale = 0f;
        FinishSpawnLog("ゲームオーバー");
        ShowResult(false);
        if (useInfoWindow) InfoWindow.Trigger("game_over", stageNumber, 0, "logic");
    }

    /// <summary>ステージクリア：クリアを記録してリザルト画面を出す</summary>
    void StageClear()
    {
        ResetZoom();
        CurrentPhase = Phase.Clear;
        SetRouteInteractable(false);

        // キャラセレクトシーンに反映（例：Daughter の Stage2 クリア）
        if (markClearedOnClear)
        {
            StageController.MarkCleared(clearCharacter, stageNumber);
            Debug.Log($"[クリア記録] {clearCharacter} の Stage{stageNumber} をクリア済みにしました");
        }

        FinishSpawnLog("クリア");
        ShowResult(true);
        if (useInfoWindow) InfoWindow.Trigger("stage_clear", stageNumber, 0, "logic");
    }

    /// <summary>シーン名 LogicScene〇 → ステージ番号（全角数字も可）</summary>
    public static bool TryStageFromSceneName(string sceneName, out int stage)
    {
        stage = 0;
        if (string.IsNullOrEmpty(sceneName) || !sceneName.StartsWith(StageScenePrefix, System.StringComparison.OrdinalIgnoreCase)) return false;
        string rest = sceneName.Substring(StageScenePrefix.Length).Trim();
        if (rest.Length == 0) return false;
        int v = 0;
        foreach (char ch in rest)
        {
            if (!char.IsDigit(ch)) return false;
            v = v * 10 + (int)char.GetNumericValue(ch);
        }
        stage = v;
        return v > 0;
    }

    /// <summary>リザルト画面（ResultScreen）を表示。未設定ならシーンから探し、無ければ自動で追加</summary>
    void ShowResult(bool clear)
    {
        if (resultScreen == null) resultScreen = FindObjectOfType<ResultScreen>();
        if (resultScreen == null) resultScreen = gameObject.AddComponent<ResultScreen>();


        // 10/30 仕様：取得スコア / スコアランク / 取得ノード（良性・悪性 × Lv1〜4）
        var data = new ResultScreen.ResultData
        {
            score = Score,
            scoreDigits = scoreDigits,
            rank = ResultScreen.RankOf(Score, rankScoreS, rankScoreA, rankScoreB, rankScoreC),
            goodCounts = (int[])goodCollected.Clone(),
            badCounts = (int[])badCollected.Clone(),
            parts = null,   // 残った部位も出す場合は PartStatus のリストを入れる
            figure = live2dView != null ? live2dView.rectTransform : centerImage != null ? centerImage.rectTransform : null,   // 今の状態の女の子（Live2D ならその映像）   // 今の状態の女の子（欠損・彼岸花ごと）をリザルトに出す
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
        foreach (var b in hardnessButtons) SetButtonOn(b, on);
        if (executeButton != null) SetButtonOn(executeButton, on);
    }

    static void SetButtonOn(Button b, bool on)
    {
        b.interactable = on;
        var g = b.GetComponent<CanvasGroup>();
        if (g != null) g.alpha = on ? 1f : 0.5f;
    }

    /// <summary>線を引いている間、ゲージの「これから減る分」を白と黒でなめらかに行き来させる（引ききって確定すると、その分が減って消える）。ラッシュモードと同じ</summary>
    void TickGaugePreviewColor()
    {
        if (gaugePreviewFill == null) return;
        float k = Mathf.PingPong(Time.unscaledTime * Mathf.Max(0.1f, gaugePreviewBlinkSpeed) * 2f, 1f);
        gaugePreviewFill.color = Color.Lerp(Color.white, Color.black, k);
    }

    void UpdateGaugeUI(float previewCost)
    {
        if (gaugeFill == null) return;
        gaugePreviewFill.fillAmount = lineGauge / maxLineGauge;
        gaugeFill.fillAmount = Mathf.Max(0f, lineGauge - previewCost) / maxLineGauge;
        gaugeLostFill.fillAmount = (maxLineGauge - currentMaxLineGauge) / maxLineGauge;
        if (gaugeMarker != null)
        {
            float f = Mathf.Clamp01(Mathf.Max(0f, lineGauge - previewCost) / maxLineGauge);
            gaugeMarker.rectTransform.anchoredPosition = new Vector2(-gaugeSize.x * 0.5f + gaugeSize.x * f, -12f);
        }
    }

    void AddScore(int v)
    {
        int max = scoreDigits >= 9 ? int.MaxValue : (int)Mathf.Pow(10, scoreDigits) - 1;
        Score = (int)System.Math.Min((long)Score + v, (long)max);
        UpdateScore();
    }

    void UpdateScore()
    {
        if (scoreText != null) scoreText.text = Score.ToString("D" + scoreDigits);
    }

    void UpdateStatus()
    {
        if (timerText == null) return;
        timerText.text = (CurrentPhase == Phase.Route ? $"{timeLeft:0.0}" : "--.-") + " <size=22>秒</size>";
        timerText.color = CurrentPhase == Phase.Route && timeLeft <= 10f ? InvalidCol : Color.white;

        string phase = CurrentPhase switch
        {
            Phase.Preview => "問題準備フェーズ",
            Phase.Route => "経路フェーズ",
            Phase.Execute => "実行フェーズ",
            Phase.Clear => "クリア",
            _ => "ゲームオーバー",
        };
        foreach (var t in infoTexts) if (t != null) t.color = UiText;

        // 再生中に問題が読めなかったとき
        if (Application.isPlaying && problemCount <= 0)
        {
            SetInfo($"ステージ{stageNumber} の問題が CSV にありません", $"Resources/{logicCsvFolder} を確認", "Inspector の Stage Number も確認");
            foreach (var t in infoTexts) if (t != null) t.color = InvalidCol;
            return;
        }

        string guide = CurrentPhase switch
        {
            Phase.Preview => "ノードの出現順を確認してください",
            Phase.Route => ClickMode ? "基本線をクリック → 別の基本線をクリック" : "基本線からドラッグ → 別の基本線で離す",
            Phase.Execute => "ノードが進んでいます",
            _ => phase,
        };
        string progress = problemCount > 0 ? $"問題 {Mathf.Min(problemIndex + 1, problemCount)}/{problemCount}   " : "";
        string spawn = useFixedSpawn ? "指定出現" : "確率出現";
        SetInfo(guide,
                $"{progress}{phase}",
                CurrentPhase == Phase.Route ? $"SAN {san:0}/{maxSan:0}   右クリックで造線を削除" : $"SAN {san:0}/{maxSan:0}   [{spawn}]");
    }

    void SetInfo(string a, string b, string c)
    {
        string[] s = { a, b, c };
        for (int i = 0; i < infoTexts.Length; i++) if (infoTexts[i] != null) infoTexts[i].text = s[i];
    }

    // ======================= 背景の点滅（ノード回収） =======================
    // 背景の画像そのものを、成功なら白っぽく明るく、失敗なら黒く沈める（画面に色を重ねるのではない）
    Image bgImage, bgDim;
    Material bgFlashMat;
    float bgFlashK;
    bool bgFlashBad;

    void SetupBgFlash()
    {
        if (bgImage == null) return;
        var sh = backgroundFlashShader != null ? backgroundFlashShader : Shader.Find("Hiso/UIBackgroundFlash");
        if (sh == null)
        {
            if (Application.isPlaying) Debug.LogWarning("[LogicMode] UIBackgroundFlash.shader が見つかりません → 回収時は背景を暗くするだけになります（Inspector の Background Flash Shader に入れてください）");
            return;
        }
        bgFlashMat = new Material(sh) { hideFlags = HideFlags.DontSave };
        bgImage.material = bgFlashMat;
    }

    void CollectFlash(bool bad, Limb limb)
    {
        if (!useCollectFlash || bgImage == null) return;
        bgFlashBad = bad;
        bgFlashK = 1f;
    }

    void UpdateBgFx(float dt)
    {
        if (bgDim != null) bgDim.color = new Color(0.016f, 0f, 0.008f, backgroundDarkness);
        if (bgImage == null) return;
        bgFlashK = Mathf.Max(0f, bgFlashK - dt * collectFlashDecay * (0.4f + bgFlashK));
        float bright = bgFlashBad ? Mathf.Lerp(1f, collectBadBrightness, bgFlashK) : Mathf.Lerp(1f, collectGoodBrightness, bgFlashK);
        float sat = bgFlashBad ? 1f : Mathf.Lerp(1f, collectGoodSaturation, bgFlashK);
        if (bgFlashMat != null)
        {
            bgFlashMat.SetFloat("_Brightness", bright);
            bgFlashMat.SetFloat("_Saturation", sat);
        }
        else
        {
            // シェーダーが無いとき：暗くする方だけ（色を掛けるだけでは明るくできない）
            float v = Mathf.Min(1f, bright);
            var baseCol = backgroundSprite != null ? Color.white : Color.black;
            bgImage.color = new Color(baseCol.r * v, baseCol.g * v, baseCol.b * v, 1f);
        }
    }

    // ======================= SAN の演出：文字化け・顔のノイズ =======================
    // SAN が減った瞬間に強く乱れる。SAN が低いほど、何もしなくても乱れる回数と強さが増える。
    float glitch;                     // 今の乱れの強さ 0〜1
    float glitchTick;
    readonly System.Random glitchRnd = new System.Random();
    readonly Dictionary<Text, string[]> glitchTexts = new Dictionary<Text, string[]>();   // [元の文字, 化けた文字]
    const string GlitchChars = "縺繧譁蛻荳ｦ繝ｳ逕ｻ髱｢蜿門ｾ礼ｵ先棡▓▒░╋※＃∴";
    RectTransform faceFx;
    RawImage[] faceStrips;
    RawImage faceRed, faceCyan;
    Image[] faceSpecks;

    float SanLow => maxSan > 0f ? 1f - Mathf.Clamp01(san / maxSan) : 0f;

    void GlitchKick() { if (useSanGlitch) glitch = Mathf.Max(glitch, 0.5f + 0.5f * SanLow); }

    void UpdateGlitch(float dt)
    {
        if (!Application.isPlaying) return;
        float s = SanLow;
        if (useSanGlitch && dt > 0f && s > 0.15f && Random.value < dt * (0.15f + sanGlitchFrequency * s * s))
            glitch = Mathf.Max(glitch, (0.2f + 0.6f * s) * (0.5f + 0.5f * Random.value));
        glitch = Mathf.Max(0f, glitch - Time.unscaledDeltaTime * 2.4f);   // 止まっている間も消えていく
        glitchTick -= Time.unscaledDeltaTime;
        bool reseed = glitchTick <= 0f;
        if (reseed) glitchTick = 0.07f;
        GlitchTexts(reseed);
        GlitchFace(reseed);
    }

    // 画面の文字を化けさせる（ゲームが文字を書き換えたら、それを新しい元の文字として扱う）
    void GlitchTexts(bool reseed)
    {
        if (glitch < 0.08f)
        {
            if (glitchTexts.Count == 0) return;
            foreach (var kv in glitchTexts) if (kv.Key != null && kv.Key.text == kv.Value[1]) kv.Key.text = kv.Value[0];
            glitchTexts.Clear();
            return;
        }
        if (!reseed || root == null) return;
        foreach (var t in root.GetComponentsInChildren<Text>())
        {
            string cur = t.text;
            string orig = glitchTexts.TryGetValue(t, out var g) && cur == g[1] ? g[0] : cur;
            string shown = Garble(orig);
            t.text = shown;
            glitchTexts[t] = new[] { orig, shown };
        }
    }

    string Garble(string text)
    {
        if (string.IsNullOrEmpty(text) || glitchRnd.NextDouble() > glitch * 1.2f) return text;
        var sb = new System.Text.StringBuilder(text.Length);
        bool tag = false;
        foreach (char ch in text)
        {
            if (ch == '<') tag = true;
            if (!tag && ch != ' ' && ch != '\n' && glitchRnd.NextDouble() < glitch * 0.7f) sb.Append(GlitchChars[glitchRnd.Next(GlitchChars.Length)]);
            else sb.Append(ch);
            if (ch == '>') tag = false;
        }
        return sb.ToString();
    }

    // 顔の所に、横にずれる帯・赤青のずれ・砂嵐
    void GlitchFace(bool reseed)
    {
        Graphic fig = live2dView != null ? (Graphic)live2dView : (centerImage != null && centerImage.gameObject.activeInHierarchy ? centerImage : null);
        if (fig == null) { if (faceFx != null) faceFx.gameObject.SetActive(false); return; }
        Texture tex = null; Rect uv = new Rect(0, 0, 1, 1);
        if (fig is RawImage ri) { tex = ri.texture; uv = ri.uvRect; }
        else if (fig is Image im && im.sprite != null)
        {
            tex = im.sprite.texture; var tr = im.sprite.textureRect;
            uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
        }
        if (tex == null) return;
        if (faceFx == null || faceFx.parent != fig.rectTransform.parent) BuildFaceFx(fig);
        bool on = glitch > 0.04f;
        faceFx.gameObject.SetActive(on);
        if (!on || !reseed) return;

        var src = fig.rectTransform;
        faceFx.anchorMin = src.anchorMin; faceFx.anchorMax = src.anchorMax; faceFx.pivot = src.pivot;
        faceFx.anchoredPosition = src.anchoredPosition; faceFx.sizeDelta = src.sizeDelta; faceFx.localScale = src.localScale;
        Vector2 size = src.rect.size;
        Rect F = faceRect;
        Vector2 P(float u, float v) => new Vector2(u * size.x, v * size.y);
        Rect UV(float u, float v, float w, float h) => new Rect(uv.x + u * uv.width, uv.y + v * uv.height, w * uv.width, h * uv.height);

        int n = 2 + Mathf.RoundToInt(glitch * 7);
        for (int i = 0; i < faceStrips.Length; i++)
        {
            var st = faceStrips[i];
            st.enabled = i < n;
            if (!st.enabled) continue;
            float bh = F.height * Random.Range(0.03f, 0.12f) * (0.5f + glitch);
            float by = F.y + Random.value * (F.height - bh);
            float dx = (Random.value - 0.5f) * (10f + 60f * glitch);
            st.texture = tex;
            st.uvRect = UV(F.x, by, F.width, bh);
            st.rectTransform.anchoredPosition = P(F.x, by) + new Vector2(dx, 0);
            st.rectTransform.sizeDelta = P(F.width, bh);
        }
        float off = 4f + 10f * glitch;
        for (int i = 0; i < 2; i++)   // 赤を左へ、青を右へずらして重ねる
        {
            var img = i == 0 ? faceRed : faceCyan;
            img.texture = tex;
            img.uvRect = UV(F.x, F.y, F.width, F.height);
            img.rectTransform.anchoredPosition = P(F.x, F.y) + new Vector2(i == 0 ? -off : off, 0);
            img.rectTransform.sizeDelta = P(F.width, F.height);
            img.color = i == 0 ? new Color(1f, 0.15f, 0.15f, 0.35f * glitch) : new Color(0.15f, 0.9f, 1f, 0.35f * glitch);
        }
        int ns = Mathf.RoundToInt(6 + glitch * 24);
        for (int i = 0; i < faceSpecks.Length; i++)
        {
            var sp = faceSpecks[i];
            sp.enabled = i < ns;
            if (!sp.enabled) continue;
            float v = Random.value < 0.5f ? 0f : 0.9f;
            sp.color = new Color(v, v, v, 0.25f + 0.5f * Random.value * glitch);
            sp.rectTransform.anchoredPosition = P(F.x + Random.value * F.width, F.y + Random.value * F.height);
            sp.rectTransform.sizeDelta = new Vector2(2f + Random.value * 10f * glitch, 1f + Random.value * 3f);
        }
    }

    void BuildFaceFx(Graphic fig)
    {
        if (faceFx != null) Destroy(faceFx.gameObject);
        var go = new GameObject("FaceGlitch", typeof(RectTransform));
        faceFx = (RectTransform)go.transform;
        faceFx.SetParent(fig.rectTransform.parent, false);
        faceFx.SetSiblingIndex(fig.rectTransform.GetSiblingIndex() + 1);   // 絵のすぐ上
        T Child<T>(string name) where T : Graphic
        {
            var c = new GameObject(name, typeof(RectTransform), typeof(T));
            var rt = (RectTransform)c.transform;
            rt.SetParent(faceFx, false);
            rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
            var g = c.GetComponent<T>(); g.raycastTarget = false;
            return g;
        }
        faceStrips = new RawImage[10];
        for (int i = 0; i < faceStrips.Length; i++) faceStrips[i] = Child<RawImage>("Strip");
        faceRed = Child<RawImage>("Red"); faceCyan = Child<RawImage>("Cyan");
        faceSpecks = new Image[32];
        for (int i = 0; i < faceSpecks.Length; i++) { faceSpecks[i] = Child<Image>("Speck"); faceSpecks[i].sprite = UIShapes.White; }
    }

    // ======================= 危険演出 =======================

    /// <summary>赤さの目標値（0〜1）= SAN の減り具合 ＋ 欠損数 × lostLimbDanger</summary>
    float DangerTarget()
    {
        float sanPart = maxSan > 0f ? 1f - Mathf.Clamp01(san / maxSan) : 0f;
        int lost = 0;
        foreach (var l in limbs) if (l.lost) lost++;
        return Mathf.Clamp01(sanPart + lost * lostLimbDanger);
    }

    void UpdateDanger(float dt)
    {
        if (useDarkVignette) { UpdateDark(dt); return; }
        if (dangerVignette == null) return;
        dangerLevel = Mathf.MoveTowards(dangerLevel, DangerTarget(), dangerFadeSpeed * dt);
        dangerFlash = Mathf.MoveTowards(dangerFlash, 0f, flashDecay * dt);
        ApplyDanger();
    }

    /// <summary>
    /// 赤枠の見た目を反映。
    /// 赤さが小さいときは赤枠を画面より大きくして（外周が画面外に出る）薄く、
    /// 赤さが増えるほど画面サイズまで縮めて濃くする → 外から内へ赤が入ってくる
    /// </summary>
    void ApplyDanger()
    {
        if (darkVignette != null) darkVignette.enabled = useDarkVignette;
        if (darkPulse != null) darkPulse.enabled = useDarkVignette;
        if (useDarkVignette)
        {
            if (dangerVignette != null) dangerVignette.enabled = false;
            if (!Application.isPlaying) darkD = previewDanger;   // 非再生中はスライダーで見た目を確認
            ApplyDark(0f);
            return;
        }
        if (dangerVignette == null) return;
        float v = Mathf.Clamp01(dangerLevel + dangerFlash);
        dangerVignette.enabled = v > 0.001f;
        dangerVignette.rectTransform.sizeDelta = new Vector2(1920, 1080) * Mathf.Lerp(dangerStartScale, 1f, v);
        var c = dangerColor;
        c.a = dangerColor.a * Mathf.Clamp01(v * 1.5f);
        dangerVignette.color = c;
    }

    // ======================= ダメージで周りから暗くなる演出 =======================

    int LostCount() { int n = 0; foreach (var l in limbs) if (l.lost) n++; return n; }

    /// <summary>暗さの目標 = 体力の減った割合（欠損した部位は 0 として数える）</summary>
    float DarkTarget()
    {
        float hp = 0f, mx = 0f;
        foreach (var l in limbs) { hp += l.lost ? 0f : l.hp; mx += l.maxHp; }
        return mx > 0f ? 1f - Mathf.Clamp01(hp / mx) : 0f;
    }

    /// <summary>ダメージを受けた瞬間、暗さが内側へ踏み込む（そのあと、ばねで跳ねて落ち着く）</summary>
    void DarkHit(float dmg)
    {
        darkV += darkHitBase + dmg * darkHitPerDamage;
    }

    void UpdateDark(float dt)
    {
        if (darkVignette == null) return;
        dt = Mathf.Min(dt, 0.05f);
        float a = darkSpring * (DarkTarget() - darkD) - darkDamping * darkV;
        darkV += a * dt;
        darkD = Mathf.Clamp(darkD + darkV * dt, -0.15f, 1.15f);

        // 鼓動：欠損が多いほど速い（ゲームオーバー・クリア後は止める）
        int n = LostCount();
        bool playing = CurrentPhase != Phase.GameOver && CurrentPhase != Phase.Clear;
        if (n > 0 && playing)
        {
            beatTimer -= dt;
            if (beatTimer <= 0f)
            {
                beatTimer += 60f / Mathf.Max(1f, heartbeatBpm + heartbeatBpmPerLost * n);
                lastBeatTime = Time.unscaledTime;
                PlayHeartbeat(n);
            }
        }
        ApplyDark(n);
    }

    /// <summary>ドクン（強）→ ドクン（弱）の波（0〜1.2）</summary>
    float DarkPulse()
    {
        float t = Time.unscaledTime - lastBeatTime;
        float F(float x) => x < 0f ? 0f : (1f - Mathf.Exp(-x * 55f)) * Mathf.Exp(-x * 8.5f);
        return Mathf.Min(1.2f, F(t) + 0.65f * F(t - 0.22f));
    }

    void ApplyDark(float lostCount)
    {
        if (darkVignette == null) return;
        float dark = Mathf.Max(0f, darkD);
        float p = lostCount > 0 && Application.isPlaying ? DarkPulse() : 0f;
        float r = darkRadiusMax - darkRadiusShrink * Mathf.Pow(Mathf.Min(1f, dark), 0.8f);   // 明るく残る円の半径
        r -= p * (heartbeatSqueeze + heartbeatSqueezePerLost * lostCount);                   // 鼓動で締まる
        r = Mathf.Max(darkRadiusMin, r);
        float s = Mathf.Min(1f, dark * darkLightDamageBoost + p * 0.5f);                      // 少しのダメージでは淡く

        // 画像は半径 2r まで描いてある（外側は一様に暗い）。中心からの比率 darkInner までは透明
        Vector2 size = Vector2.one * 4f * r;
        darkVignette.rectTransform.anchoredPosition = darkCenter;
        darkVignette.rectTransform.sizeDelta = size;
        darkVignette.color = new Color(0f, 0f, 0f, s);
        darkVignette.enabled = s > 0.004f;

        darkPulse.rectTransform.anchoredPosition = darkCenter;
        darkPulse.rectTransform.sizeDelta = size;
        var pc = heartbeatColor; pc.a = heartbeatColor.a * Mathf.Clamp01(0.3f * p);
        darkPulse.color = pc;
        darkPulse.enabled = pc.a > 0.004f;
    }

    void PlayHeartbeat(int lost)
    {
        if (heartbeatClip == null || !Application.isPlaying) return;
        if (beatAudio == null) { beatAudio = gameObject.AddComponent<AudioSource>(); beatAudio.playOnAwake = false; beatAudio.ignoreListenerPause = true; }
        float v = Mathf.Clamp01(heartbeatVolume * (0.6f + 0.2f * lost));
        beatAudio.PlayOneShot(heartbeatClip, v);
        StartCoroutine(PlayLater(heartbeatClip, v * 0.7f, 0.22f));
    }

    IEnumerator PlayLater(AudioClip c, float v, float delay)
    {
        float t = 0f;
        while (t < delay) { t += Time.unscaledDeltaTime; yield return null; }
        if (beatAudio != null) beatAudio.PlayOneShot(c, v);
    }

    /// <summary>
    /// 暗くなる演出の画像。画像の半分の大きさ = 半径 2r。
    /// 中心〜 r×darkInner は透明、そこから r まで濃くなり（0 → .32 → .78 → .95）、r より外は .95 で一様
    /// </summary>
    Sprite GetDarkSprite()
    {
        if (darkSprite != null && Mathf.Approximately(darkSpriteInner, darkInner)) return darkSprite;
        darkSpriteInner = darkInner;
        darkSprite = MakeRadialSprite(rr =>
        {
            float u = (rr - darkInner) / Mathf.Max(0.01f, 1f - darkInner);
            if (u <= 0f) return 0f;
            if (u < 0.55f) return Mathf.Lerp(0f, 0.32f, u / 0.55f);
            if (u < 0.85f) return Mathf.Lerp(0.32f, 0.78f, (u - 0.55f) / 0.30f);
            if (u < 1f) return Mathf.Lerp(0.78f, 0.95f, (u - 0.85f) / 0.15f);
            return 0.95f;
        });
        return darkSprite;
    }

    /// <summary>鼓動の瞬間に縁へ乗せる赤（r×0.6 から外へ濃くなる）</summary>
    static Sprite GetDarkRingSprite()
    {
        if (darkRingSprite != null) return darkRingSprite;
        darkRingSprite = MakeRadialSprite(rr =>
        {
            float u = (rr - 0.6f) / 0.45f;
            if (u <= 0f) return 0f;
            if (u < 0.8f) return Mathf.Lerp(0f, 0.667f, u / 0.8f);
            return Mathf.Lerp(0.667f, 1f, Mathf.Clamp01((u - 0.8f) / 0.2f));
        });
        return darkRingSprite;
    }

    /// <summary>中心からの距離（半径 r を 1 とする。画像の端 = 2）→ 不透明度 の白い丸画像</summary>
    static Sprite MakeRadialSprite(System.Func<float, float> alphaOf)
    {
        const int N = 512;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float rr = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
                px[y * N + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alphaOf(rr)) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
        sp.hideFlags = HideFlags.DontSave;
        return sp;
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
                float r = Mathf.Sqrt(u * u + v * v) / 1.41421f;           // 中心 0 〜 四隅 1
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
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root, MouseScreen(), canvasCamera, out var lp);   // Screen Space - Camera のときはカメラが要る
        return lp;
    }

#if NEW_INPUT_ONLY
    static Vector2 MouseScreen() => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
    static bool LeftDown()  => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
    static bool LeftUp()    => Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;
    static bool LeftHeld()  => Mouse.current != null && Mouse.current.leftButton.isPressed;
    static bool RightDown() => Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
    static bool DebugGameOverPressed() => Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame;
    static bool DebugClearPressed() => Keyboard.current != null && Keyboard.current.oKey.wasPressedThisFrame;
#else
    static Vector2 MouseScreen() => Input.mousePosition;
    static bool LeftDown() => Input.GetMouseButtonDown(0);
    static bool LeftUp() => Input.GetMouseButtonUp(0);
    static bool LeftHeld() => Input.GetMouseButton(0);
    static bool RightDown() => Input.GetMouseButtonDown(1);
    static bool DebugGameOverPressed() => Input.GetKeyDown(KeyCode.P);
    static bool DebugClearPressed() => Input.GetKeyDown(KeyCode.O);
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
namespace LogicModeEditorInternal
{
    using UnityEditor;

    /// <summary>
    ///   黄色の四角 : 円の中心（ドラッグで移動）
    ///   水色の丸   : 半径（円の真上。ドラッグで拡大・縮小）
    ///   橙の丸     : 腕の位置（左右どちらを動かしても左右対称に反映）
    ///   緑の丸     : 足の位置（同上）
    /// </summary>
    /// <summary>
    /// プレビュー画面（LogicModePreview）上の変更を検知して LogicModeScreen に記録する。
    /// 対象：Image の Source Image（m_Sprite）・Color（m_Color）、GameObject の表示ON/OFF（m_IsActive）、
    ///       RectTransform の位置（m_AnchoredPosition）・大きさ（m_SizeDelta）・拡大率（m_LocalScale）
    /// </summary>
    [InitializeOnLoad]
    static class LogicModeHierarchyRecorder
    {
        static LogicModeHierarchyRecorder()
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
                bool position = prop.StartsWith("m_AnchoredPosition");
                bool size = prop.StartsWith("m_SizeDelta");
                bool scale = prop.StartsWith("m_LocalScale");
                if (!sprite && !color && !active && !position && !size && !scale) continue;
                if ((sprite || color) && !(pm.target is Image)) continue;
                if ((position || size || scale) && !(pm.target is RectTransform)) continue;

                Transform t = pm.target is Component c ? c.transform
                            : pm.target is GameObject g ? g.transform : null;
                var screen = FindScreen(t);
                if (screen == null) continue;

                // 値が反映された後に読み取る
                EditorApplication.delayCall += () =>
                {
                    if (screen == null || t == null) return;
                    Undo.RecordObject(screen, "ヒエラルキーの変更を記録");
                    screen.RecordHierarchyChange(t, sprite, color, active, position, size, scale);
                    EditorUtility.SetDirty(screen);
                };
            }
            return mods;
        }

        static LogicModeScreen FindScreen(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                var s = p.GetComponent<LogicModeScreen>();
                if (s != null) return s;
            }
            return null;
        }
    }

    /// <summary>
    /// 今開いているシーン（LogicModeScreen 入り）を、CSV にあるステージの数だけ LogicScene1, LogicScene2 … にコピーする。
    /// 各シーンの Stage Number をそのステージにし、Build Settings にも追加する（同じフォルダに作る）
    /// </summary>
    public static class LogicStageSceneMaker
    {
        [MenuItem("Tools/ロジックモード/ステージのシーンを作る（LogicScene1〜）")]
        public static void Make()
        {
            var src = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            var screen = UnityEngine.Object.FindObjectOfType<LogicModeScreen>();
            if (screen == null)
            {
                EditorUtility.DisplayDialog("ステージのシーンを作る", "今開いているシーンに LogicModeScreen がありません。\n元にするシーンを開いてから実行してください。", "OK");
                return;
            }
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (string.IsNullOrEmpty(src.path))
            {
                EditorUtility.DisplayDialog("ステージのシーンを作る", "先に今のシーンを保存してください。", "OK");
                return;
            }

            // ステージ数は指定出現の CSV（fixedproblem）から。読めなければ 5
            var stages = new List<int>();
            var spawner = LogicFixedSpawner.Load(
                LogicCsvLoader.LoadText(screen.fixedProblemCsv, screen.fixedProblemCsvName, screen.useStreamingAssets, screen.logicCsvFolder, screen.useDebugCsv),
                LogicCsvLoader.LoadText(screen.fixedNodeCsv, screen.fixedNodeCsvName, screen.useStreamingAssets, screen.logicCsvFolder, screen.useDebugCsv));
            if (spawner != null) stages = spawner.Stages();
            if (stages.Count == 0) for (int i = 1; i <= 5; i++) stages.Add(i);

            string folder = System.IO.Path.GetDirectoryName(src.path).Replace('\\', '/');
            string PathOf(int st) => $"{folder}/{LogicModeScreen.StageScenePrefix}{st}.unity";

            bool recreate = true;
            if (stages.Exists(st => PathOf(st) != src.path && System.IO.File.Exists(PathOf(st))))
            {
                int r = EditorUtility.DisplayDialogComplex("ステージのシーンを作る",
                    "すでにある LogicScene があります。\n「作り直す」= 今のシーンをコピーし直す（そのシーンでの変更は消えます）\n「ステージ番号だけ」= 既存のシーンは残して Stage Number だけ合わせる",
                    "作り直す", "キャンセル", "ステージ番号だけ");
                if (r == 1) return;
                recreate = r == 0;
            }

            string srcPath = src.path;
            var made = new List<string>();
            foreach (int st in stages)
            {
                string path = PathOf(st);
                if (path != srcPath)
                {
                    bool exists = System.IO.File.Exists(path);
                    if (exists && recreate) AssetDatabase.DeleteAsset(path);
                    if (!exists || recreate)
                    {
                        if (!AssetDatabase.CopyAsset(srcPath, path)) { Debug.LogError($"[ステージ] {path} を作れませんでした"); continue; }
                    }
                }

                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Single);
                var s = UnityEngine.Object.FindObjectOfType<LogicModeScreen>();
                if (s != null)
                {
                    s.stageNumber = st;
                    s.stageFromSceneName = true;
                    EditorUtility.SetDirty(s);
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                }
                made.Add(path);
            }

            // Build Settings に追加（無いものだけ。ステージ順）
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            foreach (var path in made)
                if (!list.Exists(x => x.path == path)) list.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();

            if (System.IO.File.Exists(srcPath)) UnityEditor.SceneManagement.EditorSceneManager.OpenScene(srcPath);
            Debug.Log($"[ステージ] シーンを用意しました：{string.Join(", ", made)}（Build Settings に追加済み）");
            EditorUtility.DisplayDialog("ステージのシーンを作る", $"{made.Count} 個のシーンを用意しました。\n{folder}/{LogicModeScreen.StageScenePrefix}1 〜", "OK");
        }
    }

    [CustomEditor(typeof(LogicModeScreen))]
    public class LogicModeScreenEditor : Editor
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
                    ((LogicModeScreen)target).RebuildPreview();
                if (GUILayout.Button("モックの配置にする（円・腕足の位置・基本線の出口・ノード／回収点の大きさ）"))
                {
                    var m = (LogicModeScreen)target;
                    Undo.RecordObject(m, "モックの配置にする");
                    m.circleCenter = Vector2.zero;
                    m.circleRadius = 375f;
                    m.armAngle = 34f;
                    m.legAngle = -34f;
                    m.outerLineEdgeY = 355f;
                    m.nodeSize = 88f;
                    m.limbIconSize = new Vector2(140, 140);
                    EditorUtility.SetDirty(m);
                    m.RebuildPreview();
                }
            }
            EditorGUILayout.HelpBox("シーンビューのハンドルで円の中心・半径・腕／足の位置をドラッグできます。", MessageType.Info);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("ステージのシーンを作る（今のシーンを LogicScene1〜 にコピー）"))
                    LogicStageSceneMaker.Make();
            }

            EditorGUILayout.Space();
            var s = (LogicModeScreen)target;
            EditorGUILayout.HelpBox(
                "ヒエラルキーの LogicModePreview 以下で Image の Source Image / Color、オブジェクトの表示ON/OFF、位置・大きさ（Rect Transform）を変えると自動で記録され、作り直しても・再生しても残ります（再生中の変更は残りません）。\n" +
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
            var s = (LogicModeScreen)target;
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

        static bool AngleHandle(LogicModeScreen s, System.Func<Vector2, Vector3> W, System.Func<Vector3, Vector2> L,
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

        static void DrawArc(LogicModeScreen s, System.Func<Vector2, Vector3> W, float from, float to, Color col)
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