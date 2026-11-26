using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FleetSurvival.Editor
{
    internal static class MovementWindowsBuild
    {
        public const string ArenaScene = "Assets/Scenes/MovementTestArena.unity";

        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                throw new BuildFailedException("The movement build requires Windows x64, Mono and URP.");

            var scenes = new[] { ArenaScene, WindowsSmokeBuild.CameraScene, WindowsSmokeBuild.TechnicalScene };
            var output = Path.GetFullPath("Builds/FS-P0-02/Windows-x64/FleetSurvival.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var summary = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode
            }).summary;

            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new BuildFailedException($"Build result: {summary.result}; errors: {summary.totalErrors}.");

            Debug.Log($"FS-P0-02 build: {summary.result}; {summary.platform}; Mono; startup {scenes[0]}; " +
                $"{summary.totalSize} bytes; warnings: {summary.totalWarnings}; {summary.outputPath}");
        }
    }
}
