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
        internal const string TechnicalScene = "Assets/Scenes/TechnicalSmoke.unity";
        internal const string CameraScene = "Assets/Scenes/CameraTestArena.unity";

        public static void Build()
        {
            BuildPlayer("FS-PRE-05", TechnicalScene);
        }

        public static void BuildCameraTestArena()
        {
            BuildPlayer("FS-CAM-001", CameraScene, TechnicalScene);
        }

        private static void BuildPlayer(string stage, params string[] scenes)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
            {
                throw new BuildFailedException("The smoke build requires Windows x64, Mono and URP.");
            }

            var enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (!scenes.All(scene => enabled.Contains(scene)))
                throw new BuildFailedException($"Enable the required scenes: {string.Join(", ", scenes)}.");
            if (scenes[0] == CameraScene && !enabled.SequenceEqual(scenes))
                throw new BuildFailedException("CameraTestArena must be first, followed by TechnicalSmoke.");

            var fullPath = Path.GetFullPath($"Builds/{stage}/Windows-x64/FleetSurvival.exe");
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

            Debug.Log($"{stage} build: {summary.result}; {summary.platform}; Mono; startup {scenes[0]}; " +
                $"{summary.totalSize} bytes; warnings: {summary.totalWarnings}; {summary.outputPath}");
        }
    }
}
