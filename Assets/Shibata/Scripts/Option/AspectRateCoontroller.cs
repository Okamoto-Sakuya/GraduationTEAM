using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class AspectRateCoontroller : MonoBehaviour
{
    public static AspectRateCoontroller instance;

    [SerializeField]
    Vector2 startAspectRate = new Vector2(1920,1080);

    [SerializeField]
    List<Canvas> canvasList;

    int currentWidth;
    int currentHeight;
    bool isFullScreen = false;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);

        currentWidth = (int)startAspectRate.x;
        currentHeight = (int)startAspectRate.y;

        Screen.SetResolution(currentWidth, currentHeight, FullScreenMode.Windowed);
    }

    void Update()
    {
        if(Input.GetKeyDown(KeyCode.A))
        {
            Debug.Log("W" + currentWidth + "*H" + currentHeight);
        }

        if (Input.GetKeyDown(KeyCode.N))
        {
            SceneManager.LoadScene("Test01");
        }
    }

    //============================================================
    // シーン移動時の処理
    //============================================================

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        UpdateCanvasList();
    }

    void UpdateCanvasList()
    {
        // リストを初期化
        canvasList.Clear();

        // シーン内のCanvasをすべて取得
        Canvas[] canvases = FindObjectsByType<Canvas>(
            FindObjectsSortMode.None
        );

        // リストに追加
        canvasList.AddRange(canvases);

        Debug.Log("Canvasの数：" + canvasList.Count);

        foreach(Canvas c in canvasList)
        {
            CanvasScaler scaler = c.gameObject.GetComponent<CanvasScaler>();

            //画面更新時に画面比率を統一
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;

            scaler.referenceResolution = new Vector2(currentWidth, currentHeight);
        }
    }

    //============================================================
    // ボタン用
    //============================================================

    public void SetAspectRate(int width, int height)
    {
        //Screen.SetResolution(width, height, FullScreenMode.Windowed);

        currentWidth = width;
        currentHeight = height;
    }

    public void SetFullScreenMode(bool b)
    {
        isFullScreen = b;
    }

    public void Enter()
    {
        FullScreenMode currentMode;

        if (isFullScreen)
        {
            //フルスクリーン
            currentMode = Screen.fullScreenMode;

            foreach (Canvas c in canvasList)
            {
                CanvasScaler scaler = c.gameObject.GetComponent<CanvasScaler>();

                //画面更新時に画面比率を統一
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;

                scaler.referenceResolution = new Vector2(Screen.width, Screen.height);
            }
        }
        else
        {
            //ウィンドウ
            Screen.SetResolution(currentWidth, currentHeight, FullScreenMode.Windowed);

            foreach (Canvas c in canvasList)
            {
                CanvasScaler scaler = c.gameObject.GetComponent<CanvasScaler>();

                //画面更新時に画面比率を統一
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;

                scaler.referenceResolution = new Vector2(currentWidth, currentHeight);
            }
        }
    }
}
