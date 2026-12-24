using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Release builds for Steam into Builds/ (git-ignored). Standalone uses Mono, so Windows builds from a Mac.</summary>
public static class SteamBuild
{
    [MenuItem("Tools/Build/Windows (Steam)")]
    public static void Windows() => Build(BuildTarget.StandaloneWindows64, "Builds/Windows/Idle Merchant Guild.exe");

    [MenuItem("Tools/Build/macOS (Steam)")]
    public static void Mac() => Build(BuildTarget.StandaloneOSX, "Builds/Mac/Idle Merchant Guild.app");

    static void Build(BuildTarget target, string path)
    {
        // Stamp the build <date>-<commit> (the butler --userversion string; shown on the main menu), then put the
        // project's value back so ProjectSettings.asset doesn't change on every build
        string projectVersion = PlayerSettings.bundleVersion;
        PlayerSettings.bundleVersion = $"{System.DateTime.Now:yyyy.MM.dd}-{GitShortHash()}";
        BuildReport report;
        try
        {
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = path,
                target = target,
                options = BuildOptions.None,
            });
        }
        finally { PlayerSettings.bundleVersion = projectVersion; }
        var s = report.summary;
        if (s.result == BuildResult.Succeeded)
        {
            Debug.Log($"[SteamBuild] {target}: {path} ({s.totalSize / (1024 * 1024)} MB)");
            EditorUtility.RevealInFinder(path);
        }
        else Debug.LogError($"[SteamBuild] {target} {s.result}, {s.totalErrors} errors");
    }

    static string GitShortHash()
    {
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", "rev-parse --short HEAD")
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
            string hash = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            return hash.Length > 0 ? hash : "nogit";
        }
        catch { return "nogit"; }   // git not on PATH: still build
    }
}
