using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.CameraTesting
{
    [DisallowMultipleComponent]
    public sealed class ArenaDiagnostics : MonoBehaviour
    {
        private static readonly Color PanelColor = new(0.036f, 0.057f, 0.091f, 0.95f);
        private static readonly Color AccentColor = new(0.46f, 0.87f, 1f);
        private static readonly Color TextColor = new(0.91f, 0.95f, 1f);

        [SerializeField] private ObserverCamera observer;

        private InputActionMap map;
        private InputAction toggleHud;
        private InputAction togglePause;
        private InputAction delete;
        private bool visible = true;
        private bool paused;
        private float previousTimeScale;
        private float fps;
        private float sampleTime;
        private int frames;
        private Camera view;
        private GUIStyle heading;
        private GUIStyle text;

        private void Awake()
        {
            view = observer.GetComponent<Camera>();
            map = new InputActionMap("Arena diagnostics");
            toggleHud = map.AddAction("Toggle HUD", InputActionType.Button, "<Keyboard>/f3");
            togglePause = map.AddAction("Toggle motion", InputActionType.Button, "<Keyboard>/space");
            delete = map.AddAction("Delete test target", InputActionType.Button, "<Keyboard>/delete");
        }

        private void Start()
        {
            Debug.Log($"CameraTestArena ready. {CameraTarget.Count} targets, {Camera.allCamerasCount} active cameras.");
        }

        private void OnEnable() => map.Enable();

        private void OnDisable()
        {
            map.Disable();
            if (paused)
                TogglePause();
        }

        private void OnDestroy() => map.Dispose();

        private void Update()
        {
            if (toggleHud.WasPressedThisFrame())
                visible = !visible;
            if (togglePause.WasPressedThisFrame())
                TogglePause();
            if (delete.WasPressedThisFrame() && observer.Selected &&
                observer.Selected.TryGetComponent<ArenaObject>(out var target))
            {
                Destroy(target.gameObject);
            }

            sampleTime += Time.unscaledDeltaTime;
            frames++;
            if (sampleTime >= 0.25f)
            {
                fps = frames / sampleTime;
                sampleTime = 0f;
                frames = 0;
            }
        }

        private void TogglePause()
        {
            if (paused)
            {
                Time.timeScale = previousTimeScale;
            }
            else
            {
                previousTimeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
            paused = !paused;
        }

        private void OnGUI()
        {
            if (!visible || Event.current.type != EventType.Repaint)
                return;

            if (heading == null)
            {
                heading = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
                heading.normal.textColor = AccentColor;
                text = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
                text.normal.textColor = TextColor;
            }

            var target = observer.Selected;
            var position = observer.transform.position;
            var panelWidth = Mathf.Min(365f, Screen.width - 28f);
            Fill(new Rect(14f, 14f, panelWidth, 148f), PanelColor);
            Fill(new Rect(14f, 14f, 3f, 148f), AccentColor);
            var mode = observer.IsFollowing ? "FOLLOW" : "FREE FLIGHT";
            GUI.Label(new Rect(27f, 23f, panelWidth - 24f, 24f), $"{mode}   /   {fps:0} FPS", heading);
            GUI.Label(new Rect(27f, 53f, panelWidth - 24f, 100f),
                $"Speed    {observer.CurrentSpeed:0.0} m/s   (base {observer.BaseSpeed:0.0})\n" +
                $"XYZ      {position.x:0.0}  /  {position.y:0.0}  /  {position.z:0.0} m\n" +
                (target ? $"Target   {target.Identifier}  /  {observer.Distance:0.0} m\n" : "Target   —\n") +
                $"Targets  {CameraTarget.Count}   /   Motion {(paused ? "PAUSED" : "RUNNING")}", text);

            if (target)
                DrawTargetMarker(target.Center);

            var helpWidth = Mathf.Min(570f, Screen.width - 28f);
            var helpHeight = helpWidth >= 430f ? 80f : 110f;
            var helpTop = Screen.height - helpHeight - 14f;
            var wheel = observer.IsFollowing ? "zoom" : "speed";
            Fill(new Rect(14f, helpTop, helpWidth, helpHeight), PanelColor);
            GUI.Label(new Rect(27f, helpTop + 7f, helpWidth - 24f, helpHeight - 12f),
                $"WASD / Q E  Move     RMB + mouse  Look / orbit     Wheel  {wheel}\n" +
                "LMB  Select     F  Follow     Tab  Next     Esc  Free flight\n" +
                "Shift / Ctrl  Fast / slow     Space  Pause     Del  Remove     F3  HUD", text);
        }

        private void DrawTargetMarker(Vector3 center)
        {
            var point = view.WorldToScreenPoint(center);
            if (point.z <= 0 || point.x < 12f || point.x > Screen.width - 12f ||
                point.y < 12f || point.y > Screen.height - 12f)
                return;

            var y = Screen.height - point.y;
            Fill(new Rect(point.x - 10f, y - 7f, 2f, 14f), AccentColor);
            Fill(new Rect(point.x + 8f, y - 7f, 2f, 14f), AccentColor);
        }

        private static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
