using FleetSurvival.Combat;
using System;
using System.Collections.Generic;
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
        private const string MixedScene = "Assets/Scenes/MixedFleetArena.unity";
        private const string AutonomousScene = "Assets/Scenes/AutonomousFleetArena.unity";

        public static void ValidateCatalogs()
        {
            SurvivalCatalog.LoadResources();
            Debug.Log("Fleet Survival catalogs validated.");
        }

        public static void Build() => BuildAt("FS-P0-05", ArenaScene);

        public static void BuildP0() => BuildAt("FS-P0-06", ArenaScene);

        public static void BuildP1() => BuildAt("FS-P1-01", MixedScene);

        public static void BuildP1Pilot() => BuildAt("FS-P1-02", MixedScene);

        public static void BuildP1Ai() => BuildAt("FS-P1-03", AutonomousScene);

        public static void BuildQol() => BuildAt("FS-QOL-01", AutonomousScene);

        public static void BuildP1Mounts() => BuildAt("FS-P1-04", AutonomousScene);

        public static void BuildP1Benchmark() => BuildAt("FS-P1-05", AutonomousScene, "FS_P1_05_PLAYER");

        public static void BuildP1Time() => BuildAt("FS-P1-06", AutonomousScene, "FS_P1_06_PLAYER");

        public static void BuildQol2() => BuildAt("FS-QOL-02", AutonomousScene, "FS_QOL_02_PLAYER");

        public static void BuildP2() => BuildAt("FS-P2-01", "Assets/Scenes/SurvivalArena.unity");

        public static void BuildP2Economy() => BuildAt("FS-P2-02", "Assets/Scenes/SurvivalArena.unity");

        public static void BuildP2FleetRights() => BuildAt("FS-P2-03", "Assets/Scenes/SurvivalArena.unity");

        public static void BuildP2Equipment() => BuildAt("FS-P2-04", "Assets/Scenes/SurvivalArena.unity");

        public static void BuildP2Loadouts() => BuildAt("FS-P2-05", "Assets/Scenes/SurvivalArena.unity");
        public static void BuildP2Shipyard() => BuildAt("FS-P2-06", "Assets/Scenes/SurvivalArena.unity");
        public static void BuildP2Waves() => BuildAt("FS-P2-07", "Assets/Scenes/SurvivalArena.unity");
        public static void BuildP2Lifecycle() => BuildAt("FS-P2-08", "Assets/Scenes/SurvivalArena.unity");
        public static void BuildP2Interface() => BuildAt("FS-P2-10", "Assets/Scenes/SurvivalArena.unity");

        public static void BuildP2Acceptance() => BuildAt("FS-P2-11", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B2() => BuildAt("FS-P3-B2", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B3() => BuildAt("FS-P3-B3", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B4() => BuildAt("FS-P3-B4", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B5() => BuildAt("FS-P3-B5", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B6() => BuildAt("FS-P3-B6", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B7() => BuildAt("FS-P3-B7", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B8() => BuildAt("FS-P3-B8", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3B9() => BuildAt("FS-P3-B9", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3C1() => BuildAt("FS-P3-C1", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3C2() => BuildAt("FS-P3-C2", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3C3() => BuildAt("FS-P3-C3", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3C3Memory() => BuildAt("FS-P3-C3-Memory", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput(), BuildOptions.Development);

        public static void BuildP3C4() => BuildAt("FS-P3-C4", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3C4Memory() => BuildAt("FS-P3-C4-Memory", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput(), BuildOptions.Development);

        public static void BuildP3C5() => BuildAt("FS-P3-C5", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput());

        public static void BuildP3C5Memory() => BuildAt("FS-P3-C5-Memory", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput(), BuildOptions.Development);

        public static void BuildCombatPreview() => BuildAt("FS-Combat-Preview-0.1.1", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput(), version: "0.1.1");

        public static void BuildCombatPreviewMemory() => BuildAt("FS-Combat-Preview-0.1.1-Memory", "Assets/Scenes/SurvivalArena.unity",
            "FS_P2_11_PLAYER", GetAcceptanceOutput(), BuildOptions.Development, "0.1.1");

        public static void BuildP2Command() => BuildAt("FS-P2-09", "Assets/Scenes/SurvivalArena.unity");

        private static string GetAcceptanceOutput()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-fleet-build-output");
            if (index < 0)
                return null;

            if (index + 1 >= args.Length || !Path.IsPathFullyQualified(args[index + 1]) ||
                !string.Equals(Path.GetExtension(args[index + 1]), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("-fleet-build-output requires an absolute .exe path.");

            return args[index + 1];
        }

        private static void BuildAt(string stage, string startupScene, string define = null, string outputOverride = null,
            BuildOptions flags = BuildOptions.None, string version = null)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                throw new BuildFailedException("The gun build requires Windows x64, Mono and URP.");

            var output = Path.GetFullPath(outputOverride ?? $"Builds/{stage}/Windows-x64/FleetSurvival.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var scenes = new List<string> { startupScene };
            if (startupScene != ArenaScene)
                scenes.Add(ArenaScene);
            scenes.AddRange(new[] { "Assets/Scenes/CombatResourceTestArena.unity", MovementWindowsBuild.ArenaScene,
                WindowsSmokeBuild.CameraScene, WindowsSmokeBuild.TechnicalScene });
            BuildSummary summary;
            bool frameTiming = PlayerSettings.enableFrameTimingStats;
            string previousVersion = PlayerSettings.bundleVersion;
            try
            {
                if (define != null)
                    PlayerSettings.enableFrameTimingStats = true;
                if (version != null)
                    PlayerSettings.bundleVersion = version;
                summary = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes.ToArray(),
                    locationPathName = output,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.StrictMode | flags,
                    extraScriptingDefines = define == null ? System.Array.Empty<string>() : new[] { define }
                }).summary;
            }
            finally
            {
                PlayerSettings.enableFrameTimingStats = frameTiming;
                if (version != null)
                    PlayerSettings.bundleVersion = previousVersion;
            }

            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new BuildFailedException($"Build result: {summary.result}, errors: {summary.totalErrors}.");

            Debug.Log($"{stage} build: {summary.result}, {summary.platform}, Mono, startup {startupScene}, " +
                $"{summary.totalSize} bytes, warnings: {summary.totalWarnings}, {summary.outputPath}");
        }
    }
}
