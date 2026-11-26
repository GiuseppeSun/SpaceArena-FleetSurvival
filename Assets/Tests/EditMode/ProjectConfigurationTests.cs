using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FleetSurvival.Tests
{
    public sealed class ProjectConfigurationTests
    {
        [Test]
        public void UsesUniversalRenderPipeline()
        {
            var pipeline = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;

            Assert.That(pipeline, Is.Not.Null);
            Assert.That(pipeline.scriptableRenderer, Is.Not.Null);
            for (var index = 0; index < QualitySettings.names.Length; index++)
            {
                var overrideAsset = QualitySettings.GetRenderPipelineAssetAt(index);
                Assert.That(overrideAsset == null || overrideAsset == pipeline, Is.True, QualitySettings.names[index]);
            }
        }

        [Test]
        public void UsesWindows64MonoWithTheCameraArenaFirstAndTechnicalSceneEnabled()
        {
            Assert.That(Application.unityVersion, Is.EqualTo("6000.3.28f1"));
            Assert.That(EditorUserBuildSettings.activeBuildTarget, Is.EqualTo(BuildTarget.StandaloneWindows64));
            Assert.That(PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone), Is.EqualTo(ScriptingImplementation.Mono2x));

            var scenes = EditorBuildSettings.scenes;
            Assert.That(scenes, Has.Length.EqualTo(2));
            Assert.That(scenes[0].enabled, Is.True);
            Assert.That(scenes[0].path, Is.EqualTo("Assets/Scenes/CameraTestArena.unity"));
            Assert.That(scenes[1].enabled, Is.True);
            Assert.That(scenes[1].path, Is.EqualTo("Assets/Scenes/TechnicalSmoke.unity"));
        }
    }
}
