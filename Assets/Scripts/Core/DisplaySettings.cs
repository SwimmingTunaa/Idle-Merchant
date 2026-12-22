using UnityEngine;

/// <summary>
/// Window mode + frame rate (Settings → Graphics).
/// Window: borderless fullscreen by default (Player Settings); the Fullscreen toggle switches to a window and back.
/// Unity remembers mode and size per machine, so they're not in SaveData. A window never comes up bigger than its
/// monitor's work area (taskbar + title bar): <see cref="Fit"/> shrinks a stale oversized one at boot.
/// Frame rate: <see cref="MaxFps"/> (saved in SettingsSave.maxFps; -1 = VSync) while focused, <see cref="BackgroundFps"/>
/// while alt-tabbed — the game keeps simulating in the background (Run In Background), it just draws less.
/// </summary>
public static class DisplaySettings
{
    public static readonly int[] FpsOptions = { 30, 60, -1 };

    // ≥ 10 for the 10 Hz AI tick, ≥ 12 so a 4× speed frame stays under Time.maximumDeltaTime (1/3 s) and loses no game time
    const int BackgroundFps = 15;
    const int TitleBar = 48; // ponytail: title-bar allowance guessed; a 175%+ DPI title bar is taller

    static int maxFps = 60;
    static bool focused = true;

    public static int MaxFps
    {
        get => maxFps;
        set { maxFps = value; Apply(); }
    }

    public static bool Fullscreen => Screen.fullScreenMode != FullScreenMode.Windowed;

    public static void SetFullscreen(bool on)
    {
        var display = Screen.mainWindowDisplayInfo;
        if (on) { Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow); return; }
        Window(display, 1600, 900);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        Application.focusChanged += f => { focused = f; Apply(); };
        Fit();
        Apply();
    }

    // VSync overrides targetFrameRate, so it's off whenever a number caps the rate
    static void Apply()
    {
        int fps = focused || Application.isEditor ? maxFps : BackgroundFps;   // editor: agents' play tests run unfocused
        QualitySettings.vSyncCount = fps < 0 ? 1 : 0;
        Application.targetFrameRate = fps;
    }

    static void Fit()
    {
        if (Application.isEditor || Fullscreen) return;
        var display = Screen.mainWindowDisplayInfo;
        if (Screen.height > display.workArea.height - TitleBar || Screen.width > display.workArea.width)
            Window(display, Screen.width, Screen.height);
    }

    // the wanted size, shrunk to the largest 16:9 that fits the work area, centred in it
    static void Window(DisplayInfo display, int w, int h)
    {
        var work = display.workArea;
        h = Mathf.Min(h, work.height - TitleBar, work.width * 9 / 16);
        w = Mathf.Min(w, h * 16 / 9);
        Screen.SetResolution(w, h, FullScreenMode.Windowed);
        Screen.MoveMainWindowTo(display, new Vector2Int(work.x + (work.width - w) / 2, work.y + (work.height - h - TitleBar) / 2));
    }
}
