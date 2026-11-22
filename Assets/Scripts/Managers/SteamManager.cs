#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif
using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

/// <summary>
/// Steamworks lifetime: created before the first scene, Init → RunCallbacks every frame → Shutdown on quit.
/// Survives New Guild (PauseMenuController.Reboot skips it). The game runs without Steam if Init fails.
/// </summary>
public class SteamManager : PersistentSingleton<SteamManager>
{
    // ponytail: 480 = Valve's Spacewar test app; put the real App ID here (and in steam_appid.txt) once Steamworks issues it
    public const uint AppId = 480;

    public static bool Initialized => Instance != null && Instance.initialized;

    bool initialized;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot() => new GameObject("SteamManager").AddComponent<SteamManager>();

#if !DISABLESTEAMWORKS
    protected override void Awake()
    {
        base.Awake();
        if (Instance != this) return;

#if !UNITY_EDITOR
        // Launched outside Steam → Steam relaunches us through the client. Skipped for the test ID: Spacewar would launch.
        if (AppId != 480 && SteamAPI.RestartAppIfNecessary(new AppId_t(AppId)))
        {
            Application.Quit();
            return;
        }
#endif
        if (SteamAPI.InitEx(out var err) == ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
            initialized = true;
        else
            Debug.LogWarning($"[SteamManager] Steam unavailable, playing without it: {err}");
    }

    void Update()
    {
        if (initialized) SteamAPI.RunCallbacks();
    }

    void OnApplicationQuit()
    {
        if (!initialized) return;
        initialized = false;
        SteamAPI.Shutdown();
    }
#endif
}
