using System.Collections;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class TechnicalSceneTests
    {
        private const string ScenePath = "Assets/Scenes/TechnicalSmoke.unity";

        [UnityTest]
        public IEnumerator TechnicalSceneLoadsAndIsEmpty()
        {
            var load = SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Additive);
            Assert.That(load, Is.Not.Null);
            yield return load;

            var scene = SceneManager.GetSceneByPath(ScenePath);
            Assert.That(scene.isLoaded, Is.True);
            Assert.That(scene.rootCount, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTearDown]
        public IEnumerator UnloadTechnicalScene()
        {
            var scene = SceneManager.GetSceneByPath(ScenePath);
            if (scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
