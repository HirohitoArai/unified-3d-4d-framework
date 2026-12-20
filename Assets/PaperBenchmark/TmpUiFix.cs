// TmpUiFix.cs
// The scene's TextMeshPro texts render as pink blocks in this project
// and reassigning the font/material did not fix it, so the TMP texts
// are hidden and the FPS readout is drawn with IMGUI instead.
using TMPro;
using UnityEngine;

public class TmpUiFix : MonoBehaviour
{
    float _elapsed;
    int _frames;
    float _fps;
    float _lowest = float.MaxValue;
    float _avg;
    int _samples;
    float _start;

    // Explicit activation only (benchmark runs). Normal scenes keep
    // their TMP texts; RenderBenchmark.Start calls this.
    public static void Activate()
    {
        if (Object.FindObjectOfType<TmpUiFix>() != null) return;
        var texts = Object.FindObjectsOfType<TMP_Text>(true);
        Debug.Log("[TmpUiFix] hiding " + texts.Length + " TMP texts");
        foreach (var text in texts)
            text.gameObject.SetActive(false);
        var go = new GameObject("TmpUiFix");
        DontDestroyOnLoad(go);
        go.AddComponent<TmpUiFix>();
    }

    void Start() { _start = Time.unscaledTime; }

    void Update()
    {
        _frames++;
        _elapsed += Time.unscaledDeltaTime;
        if (_elapsed >= 0.2f)
        {
            _fps = _frames / _elapsed;
            if (Time.unscaledTime - _start > 1f)
            {
                if (_fps < _lowest) _lowest = _fps;
                _avg = (_avg * _samples + _fps) / (_samples + 1);
                _samples++;
            }
            _frames = 0;
            _elapsed = 0f;
        }
    }

    void OnGUI()
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = 20,
            normal = { textColor = Color.white }
        };
        string lowest = _lowest == float.MaxValue ? "-" : _lowest.ToString("F1");
        GUI.Label(new Rect(Screen.width - 220, 10, 210, 110),
            $"FPS:     {_fps:F1}\nAvg:     {_avg:F1}\nLowest : {lowest}", style);
    }
}
