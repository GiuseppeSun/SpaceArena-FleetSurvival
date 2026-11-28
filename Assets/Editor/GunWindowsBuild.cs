using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FleetSurvival.Editor
{
    internal static class GunWindowsBuild
    {
        private const string ArenaScene = "Assets/Scenes/GunTestArena.unity";

        public static void Build() => BuildAt("FS-P0-05");

        public static void BuildP0() => BuildAt("FS-P0-06");

        private static void BuildAt(string stage)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                throw new BuildFailedException("The gun build requires Windows x64, Mono and URP.");

            var output = Path.GetFullPath($"Builds/{stage}/Windows-x64/FleetSurvival.exe");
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

            Debug.Log($"{stage} build: {summary.result}, {summary.platform}, Mono, startup {ArenaScene}, " +
                $"{summary.totalSize} bytes, warnings: {summary.totalWarnings}, {summary.outputPath}");
        }
    }
}
