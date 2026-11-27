using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FleetSurvival.Editor
{
    internal static class ProjectileWindowsBuild
    {
        private const string ArenaScene = "Assets/Scenes/ProjectileStressTestArena.unity";

        public static void Build() => BuildAt("Builds/FS-P0-04/Windows-x64/FleetSurvival.exe");

        public static void BuildAccuracy() => BuildAt("Builds/FS-P0-04/Accuracy-Windows-x64/FleetSurvival.exe");

        private static void BuildAt(string path)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                throw new BuildFailedException("The projectile benchmark requires Windows x64, Mono and URP.");

            var output = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var summary = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ArenaScene, "Assets/Scenes/CombatResourceTestArena.unity", MovementWindowsBuild.ArenaScene, WindowsSmokeBuild.CameraScene,
                    WindowsSmokeBuild.TechnicalScene },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode
            }).summary;

            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new BuildFailedException($"Build result: {summary.result}, errors: {summary.totalErrors}.");

            Debug.Log($"FS-P0-04 build: {summary.result}, {summary.platform}, Mono, startup {ArenaScene}, " +
                $"{summary.totalSize} bytes, warnings: {summary.totalWarnings}, {summary.outputPath}");
        }
    }
}
