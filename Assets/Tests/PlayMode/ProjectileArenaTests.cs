#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Presentation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class ProjectileArenaTests
    {
        Scene scene;
        ProjectileStressArena arena;

        [UnitySetUp] public IEnumerator Load()
        {
            scene=EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/ProjectileStressTestArena.unity",
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(()=>scene.isLoaded);
            arena=scene.GetRootGameObjects().Single().GetComponent<ProjectileStressArena>();
        }
        [UnityTearDown] public IEnumerator Unload()
        {
            if(scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
        }
        [UnityTest] public IEnumerator RealSegmentsAndCameraDoNotAffectOutcomes()
        {
            var shown=new StressScenario(10,100,true,43,Algorithm.Grid,64);
            var hidden=new StressScenario(10,100,true,43,Algorithm.Exhaustive,64);
            arena.Attach(shown,true);
            var observer=arena.GetComponentInChildren<ObserverCamera>();
            Assert.IsNotNull(observer);
            ulong hash=0,reference=0;
            for(int i=0;i<105;i++)
            {
                shown.Prepare();hidden.Prepare();
                shown.Run.Advance(shown.Bodies,shown.Ships+1);
                hidden.Run.Advance(hidden.Bodies,hidden.Ships+1);
                arena.Draw();
                if(i==0 && shown.Run.Count>0)
                {
                    var mesh=arena.transform.Find("Presentation/Flight segments").GetComponent<MeshFilter>().sharedMesh;
                    var vertices=mesh.vertices;
                    var p=shown.Run.At(0).Position;
                    Assert.That(Vector3.Distance(vertices[1],new Vector3((float)p.x,(float)p.y,(float)p.z)),Is.LessThan(.001f));
                }
                hash=shown.EventHash(hash);reference=hidden.EventHash(reference);
                if(i==5) {shown.RemoveLastShip();hidden.RemoveLastShip();observer.transform.position+=Vector3.one*2000;}
                if(i==7)
                {
                    arena.ToggleTracers();
                    Assert.IsFalse(arena.Tracers);
                    Assert.AreEqual(shown.Ships,arena.GetComponentsInChildren<CameraTarget>().Length);
                    Assert.AreSame(shown,arena.Scenario);
                }
                if(i==9) arena.Attach(shown,false);
                Assert.AreEqual(reference,hash);
            }
            Assert.AreEqual(0,shown.Run.Count);
            Assert.AreEqual(100,shown.Run.Finished);
            Assert.AreEqual(0,shown.Refills);
            Directory.CreateDirectory("TestResults/FS-P0-04");
            File.WriteAllText("TestResults/FS-P0-04/B03-Lifecycle.csv",
                $"seed,ticks,initial,removedShips,refills,active,finished,hashVisible,hashReference\n43,105,100,1,0,{shown.Run.Count},{shown.Run.Finished},{hash:X16},{reference:X16}\n");
            yield break;
        }

        [UnityTest] public IEnumerator KeyboardPauseAndRestartResetTheRun()
        {
            var input=new InputTestFixture();
            input.Setup();
            try
            {
                var keyboard=InputSystem.AddDevice<Keyboard>();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Space));
                yield return null;
                yield return null;
                Assert.IsTrue(arena.Paused);
                int tick=arena.Scenario.Run.Tick;
                yield return null;
                Assert.AreEqual(tick,arena.Scenario.Run.Tick);
                var old=arena.Scenario;
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.R));
                yield return null;
                yield return null;
                Assert.IsFalse(arena.Paused);
                Assert.AreNotSame(old,arena.Scenario);
                Assert.AreEqual(arena.Scenario.Run.Created-arena.Scenario.Run.Finished,arena.Scenario.Run.Count);
            }
            finally {input.TearDown();}
        }
    }
}
#endif
