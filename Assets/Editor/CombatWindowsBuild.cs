using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FleetSurvival.Editor
{
    internal static class CombatWindowsBuild
    {
        private const string ArenaScene = "Assets/Scenes/CombatResourceTestArena.unity";

        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                throw new BuildFailedException("The combat resource build requires Windows x64, Mono and URP.");

            var output = Path.GetFullPath("Builds/FS-P0-03/Windows-x64/FleetSurvival.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var summary = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ArenaScene, MovementWindowsBuild.ArenaScene, WindowsSmokeBuild.CameraScene,
                    WindowsSmokeBuild.TechnicalScene },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode
            }).summary;

            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new BuildFailedException($"Build result: {summary.result}, errors: {summary.totalErrors}.");

            Debug.Log($"FS-P0-03 build: {summary.result}, {summary.platform}, Mono, startup {ArenaScene}, " +
                $"{summary.totalSize} bytes, warnings: {summary.totalWarnings}, {summary.outputPath}");
        }
    }
}
