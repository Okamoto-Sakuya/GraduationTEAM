using UnityEngine;
using UnityEngine.UI;

public class MouseSensController : MonoBehaviour
{
    [SerializeField]
    Slider sensSlider;
    [SerializeField]
    RectTransform cursor;

    float add = 100.0f;

    void Update()
    {
        OptionManager.mouseSens = sensSlider.value * add;
    }
}
