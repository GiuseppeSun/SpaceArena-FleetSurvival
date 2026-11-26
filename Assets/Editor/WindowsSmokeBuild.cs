using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FleetSurvival.Editor
{
    internal static class WindowsSmokeBuild
    {
        private const string ScenePath = "Assets/Scenes/TechnicalSmoke.unity";
        private const string OutputPath = "Builds/FS-PRE-05/Windows-x64/FleetSurvival.exe";

        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
            {
                throw new BuildFailedException("The smoke build requires Windows x64, Mono and URP.");
            }

            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length != 1 || scenes[0] != ScenePath)
                throw new BuildFailedException($"Enable only {ScenePath} for the smoke build.");

            var fullPath = Path.GetFullPath(OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = fullPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode
            });

            var summary = report.summary;
            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new BuildFailedException($"Build result: {summary.result}; errors: {summary.totalErrors}.");

            Debug.Log($"FS-PRE-05 build: {summary.result}; {summary.platform}; Mono; {scenes[0]}; " +
                $"{summary.totalSize} bytes; warnings: {summary.totalWarnings}; {summary.outputPath}");
        }
    }
}
