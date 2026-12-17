using UnityEngine;

/// <summary>
/// ノード回収時に色が変わる場所を指定する目印。
/// 空のオブジェクトにこれをアタッチし、その子に 2D の Circle（2D Object → Sprites → Circle など。SpriteRenderer）を置く。
///   ・Circle は「シーンビューに出ているゲーム画面（Canvas）の上」に置いた位置・大きさ・向きのまま、画面に反映される
///     （Canvas の座標をそのまま使うので、人体図や背景の絵と、ずれない）
///   ・再生前（シーンビュー）は、Circle と同じ場所に半透明の赤い丸が Canvas の上に出る（Canvas の裏に隠れた白い Circle の代わり）。Circle を動かすとついてくる
///   ・再生中は、Circle の場所が、ノード回収のとき光る。成功 = 明るく／失敗 = 部位ごとの色（RushModeScreen の Success Bg Color / Fail Bg Colors）
///   ・Circle の Color の「透明度（A）」が、その場所の最大の濃さの倍率になる（0 なら光らない）
///   ・光っていないときは見えない。再生中、元の Circle は隠す
/// RushModeScreen と同じシーンに置けば自動で見つかる（複数の空オブジェクトに分けてもよい）
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class CollectColorCircles : MonoBehaviour
{
    [Range(0f, 2f)] public float strength = 1f;   // この空オブジェクトの Circle 全体の濃さの倍率（光り方の強さ）
    public bool hideOriginals = true;             // true = 再生中、元の Circle を隠す
    public Color editPreviewColor = new Color(1f, 0.25f, 0.25f, 0.4f);   // 再生前に、Canvas の上に出す目印の色（Circle の Color の A が掛かる）。A を 0 にすると出さない

    int lastSignature;
    float nextCheck;

    public Color EditPreviewColor => editPreviewColor;

    int Signature()
    {
        unchecked
        {
            int h = 17;
            foreach (var sr in GetComponentsInChildren<SpriteRenderer>(false))
            {
                var t = sr.transform;
                h = h * 31 + t.position.GetHashCode();
                h = h * 31 + t.lossyScale.GetHashCode();
                h = h * 31 + Mathf.RoundToInt(t.eulerAngles.z * 10f);
                h = h * 31 + (sr.sprite != null ? sr.sprite.GetInstanceID() : 0);
                h = h * 31 + sr.color.GetHashCode();
            }
            h = h * 31 + editPreviewColor.GetHashCode();
            return h;
        }
    }

    // 再生前：Circle を動かしたら、Canvas の上の目印を作り直す
    void Update()
    {
        if (Application.isPlaying) return;
        if (Time.realtimeSinceStartup < nextCheck) return;
        nextCheck = Time.realtimeSinceStartup + 0.1f;
        int sig = Signature();
        if (sig == lastSignature) return;
        lastSignature = sig;
        foreach (var s in FindObjectsOfType<RushModeScreen>()) s.RefreshCirclePreview();
    }

    void OnEnable() { lastSignature = 0; }
}