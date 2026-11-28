using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Batch build entry point used by Tools/nettest:
//   Unity -batchmode -quit -executeMethod BuildScript.BuildLinux -buildOutput <path/to/game.x86_64>
public static class BuildScript {
    public static void BuildLinux() {
        build(BuildTarget.StandaloneLinux64, argument("-buildOutput") ?? "Builds/Linux/mmo.x86_64");
    }

    public static void BuildWindows() {
        build(BuildTarget.StandaloneWindows64, argument("-buildOutput") ?? "Builds/Windows/mmo.exe");
    }

    private static void build(BuildTarget target, string output) {
        var options = new BuildPlayerOptions {
            scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
            locationPathName = output,
            target = target,
            options = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        Debug.Log("[BUILD] " + report.summary.result + " -> " + output + " (" + report.summary.totalErrors + " errors)");
        if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    private static string argument(string name) {
        string[] args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) {
            if (args[i] == name) return args[i + 1];
        }
        return null;
    }
}
