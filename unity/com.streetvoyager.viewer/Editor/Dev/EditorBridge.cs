using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GaussianSplatting.Runtime;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using StreetVoyager.Capture;
using StreetVoyager.Core;
using StreetVoyager.Editing;
using StreetVoyager.Editor;
using StreetVoyager.Menus;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.Presentation;
using StreetVoyager.Vehicle;
using StreetVoyager.Views;

namespace StreetVoyager.Editor.Dev
{
    /// <summary>
    /// Lets scripts drive an open editor (batch mode cannot open a project that is already open).
    /// Drop a JSON command into &lt;project&gt;/Library/StreetVoyagerBridge/inbox/&lt;id&gt;.json; the editor runs it within a second
    /// and writes &lt;project&gt;/Library/StreetVoyagerBridge/outbox/&lt;id&gt;.json with {ok, message, log}.
    ///   {"command": "ping"}
    ///   {"command": "refresh"}                                  re-import changed files, recompile scripts
    ///   {"command": "import", "sceneFolder": "C:/.../scenes/x", "quality": "Medium", "renderPreset": "Laptop",
    ///    "force": false, "play": false, "discardChanges": false, "comfortVignette": false}
    ///   {"command": "open", "scene": "Assets/StreetVoyagerScenes/x/x.unity", "play": false}
    ///   {"command": "play"} / {"command": "stop"} / {"command": "save"}
    ///   {"command": "focus-game"}                               Game tab to the front (hides a Scene tab docked with it)
    ///   {"command": "maximize-game"} / {"command": "restore-layout"}   only the Game view is drawn (faster VR in the editor)
    ///   {"command": "stats"}                                    frame rate over the last seconds of play + what is rendered
    ///   {"command": "view", "arg": "Driver"}                    switch the view mode (Walk, Driver, Drone, TopDown, Tabletop), in play
    ///   {"command": "cabin", "arg": "1"}                        car interior for the Driver view (0 = code-built, 1.. models), in play
    ///   {"command": "crop", "arg": "2.7"}                       hide background splats above this world height ("off"), in play;
    ///                                                           a measurement aid for every camera, not a feature
    ///   {"command": "car-library", "arg": "C:/.../scenes/_library/asset_harvester"}   import a car library (assets + thumbnails)
    ///   {"command": "car-thumbs"}                               link the library into the open scene, thumbnails of its cars, save
    ///   {"command": "setting", "arg": "detail=1"}              viewer settings (detail=0|1|2, view=Walk|Driver|Drone|Tabletop, tips=on|off, spectator=test|off, rig=auto|nuscenes_6cam|waymo_5cam|tesla_8cam)
    ///   {"command": "back-to-start"}                           the Home menu's "Back to start" (the start screen), in play
    ///   {"command": "where", "arg": "StartScreen"}              where an object is (and the camera), in play
    ///   {"command": "look", "arg": "30,15"}                     turn the head (pitch down, yaw right, degrees; optional third: metres back) when no headset drives it, in play
    ///   {"command": "cabin-parts", "arg": "0.15"}               list the car interior's meshes nearest its screen (or this far below it), in play
    ///   {"command": "edit", "arg": "on"}                        car edit mode on / off (the Add menu shows when no car is selected), in play
    ///   {"command": "add-car", "arg": "0"}                      drop add-menu car 0 on the road ahead (as the trigger would), in play
    ///   {"command": "start", "arg": "1"}                       press Play on the start screen (arg: street index), in play
    ///   {"command": "settings"} / {"command": "settings", "arg": "close"}   open / close Settings on the start screen, in play
    ///   {"command": "time", "arg": "play"}                     play / pause the street's traffic, in play
    ///   {"command": "drive", "arg": "on"}                       drive the car yourself: on, off, or "throttle brake steer" test inputs, in play
    ///   {"command": "capture", "arg": "snapshot"}               camera-rig capture (snapshot, clip, cones on / cones off, view), in play
    ///   {"command": "screenshot", "arg": "C:/.../shot.png"}     Game view to a PNG (written at the end of the frame), in play
    ///   {"command": "render-preset", "arg": "Laptop"}          RenderQuality preset (Full, Balanced, Laptop), in play
    ///   {"command": "hide-object", "arg": "bus_01"}            leave an object out of the open scene for good (TrackPlayer.hide);
    ///                                                           saves the scene after a copy in SceneBackups
    ///   {"command": "start-screen", "arg": "waymo_002_lite,parking_0916_v2"}   build the start screen for these scenes
    ///   {"command": "build-player", "arg": "C:/builds/StreetVoyager/StreetVoyager.exe"}  standalone Windows player
    /// tools/build/unity-command.ps1 writes commands and waits for the result.
    /// </summary>
    [InitializeOnLoad]
    public static partial class EditorBridge
    {
        public static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "StreetVoyagerBridge"));
        static string Inbox => Path.Combine(Root, "inbox");
        static string Outbox => Path.Combine(Root, "outbox");
        static double s_nextPoll;
        static double s_lastFrame;
        static readonly Queue<(double time, double dt)> s_frames = new Queue<(double, double)>();

#pragma warning disable 0649 // filled by JsonUtility
        [Serializable]
        class Command
        {
            public string id;
            public string command;
            public string sceneFolder;
            public string scene;
            public string quality;
            public string renderPreset;
            public bool force;
            public bool play;
            public bool discardChanges;
            public bool comfortVignette;
            public string arg;
        }
#pragma warning restore 0649

        [Serializable]
        class Result
        {
            public string id;
            public string command;
            public bool ok;
            public string message;
            public string log;
            public string time;
        }

        static EditorBridge()
        {
            if (Application.isBatchMode)
                return;
            Directory.CreateDirectory(Inbox);
            Directory.CreateDirectory(Outbox);
            EditorApplication.update += Poll;
        }

        static void Poll()
        {
            RecordFrame();
            if (EditorApplication.timeSinceStartup < s_nextPoll)
                return;
            s_nextPoll = EditorApplication.timeSinceStartup + 1.0;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            string[] files;
            try
            {
                files = Directory.GetFiles(Inbox, "*.json");
            }
            catch (IOException)
            {
                return;
            }
            if (files.Length == 0)
                return;
            Array.Sort(files, StringComparer.Ordinal);
            Run(files[0]);
        }

        // EditorApplication.update runs once per player loop in Play mode, so its spacing is the frame time.
        static void RecordFrame()
        {
            double now = EditorApplication.timeSinceStartup;
            if (EditorApplication.isPlaying && s_lastFrame > 0)
                s_frames.Enqueue((now, now - s_lastFrame));
            s_lastFrame = now;
            while (s_frames.Count > 0 && (now - s_frames.Peek().time > 5.0 || !EditorApplication.isPlaying))
                s_frames.Dequeue();
        }

        static void Run(string file)
        {
            var id = Path.GetFileNameWithoutExtension(file);
            Command cmd;
            try
            {
                cmd = JsonUtility.FromJson<Command>(File.ReadAllText(file)) ?? throw new InvalidDataException("empty command");
            }
            catch (Exception e)
            {
                File.Delete(file);
                Write(new Result { id = id, ok = false, message = "bad command: " + e.Message });
                return;
            }
            // scene changes need edit mode: leave the command queued and stop playing first
            bool needsEditMode = cmd.command == "import" || cmd.command == "open" || cmd.command == "refresh" || cmd.command == "save"
                                 || cmd.command == "start-screen" || cmd.command == "build-player"
                                 || cmd.command == "car-library" || cmd.command == "car-thumbs";
            if (needsEditMode && EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (EditorApplication.isPlaying)
                    EditorApplication.ExitPlaymode();
                return;
            }
            File.Delete(file);
            cmd.id = string.IsNullOrEmpty(cmd.id) ? id : cmd.id;

            var log = new StringBuilder();
            void Capture(string message, string stack, LogType type)
            {
                if (type != LogType.Log)
                    log.AppendLine($"{type}: {message}");
            }
            var result = new Result { id = cmd.id, command = cmd.command, ok = true };
            Application.logMessageReceived += Capture;
            try
            {
                result.message = Execute(cmd);
            }
            catch (Exception e)
            {
                result.ok = false;
                result.message = e.Message;
            }
            finally
            {
                Application.logMessageReceived -= Capture;
            }
            result.log = log.ToString();
            Write(result);
        }

        static string Execute(Command cmd)
        {
            switch (cmd.command)
            {
                case "ping":
                    return $"ready: {Application.productName}, Unity {Application.unityVersion}, playing: {EditorApplication.isPlaying}";
                case "refresh":
                    AssetDatabase.Refresh();
                    return "refreshed (changed scripts recompile now)";
                case "import":
                {
                    RefuseUnsavedChanges(cmd);
                    var options = new SceneImporter.Options { quality = cmd.quality ?? "Medium", force = cmd.force, comfortVignette = cmd.comfortVignette };
                    if (!string.IsNullOrEmpty(cmd.renderPreset))
                        options.renderPreset = (RenderQuality.Preset)Enum.Parse(typeof(RenderQuality.Preset), cmd.renderPreset, true);
                    var path = SceneImporter.Import(cmd.sceneFolder, options);
                    EditorSceneManager.OpenScene(path);
                    if (cmd.play)
                        EditorApplication.EnterPlaymode();
                    return $"built and opened {path}" + (cmd.play ? ", entering play mode" : "");
                }
                case "open":
                    RefuseUnsavedChanges(cmd);
                    EditorSceneManager.OpenScene(cmd.scene);
                    if (cmd.play)
                        EditorApplication.EnterPlaymode();
                    return $"opened {cmd.scene}" + (cmd.play ? ", entering play mode" : "");
                case "play":
                    EditorApplication.EnterPlaymode();
                    return "entering play mode";
                case "stop":
                    EditorApplication.ExitPlaymode();
                    return "leaving play mode";
                case "stats":
                    return Stats();
                case "drive":
                {
                    var views = PlayingViews();
                    var d = views.Drive;
                    var a = cmd.arg.Split(' ');
                    if (a[0] == "on") d.Begin();
                    else if (a[0] == "off") d.Stop();
                    else if (a.Length == 3)
                    {
                        d.TestThrottle = float.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture);
                        d.TestBrake = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
                        d.TestSteer = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    }
                    views.EgoWorldAt(0f, out _, out var egoRot);
                    var sc = views.transform;
                    return $"driving {d.Active}, {d.SpeedMph:0.0} mph, heading {d.Heading:0} (scene), scene rot {sc.eulerAngles}, scale {sc.lossyScale}";
                }
                case "time":   // for tests: "play" / "pause" the street's traffic
                {
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    var player = UnityEngine.Object.FindObjectOfType<TrackPlayer>();
                    if (player == null)
                        throw new InvalidOperationException("no street in the open scene");
                    player.Paused = cmd.arg == "pause";
                    return $"time: {(player.Paused ? "paused" : "playing")} at frame {player.Frame:0.0}";
                }
                case "capture":
                {
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    var rc = UnityEngine.Object.FindObjectOfType<RigCapture>();
                    if (rc == null || !rc.Available)
                        throw new InvalidOperationException("no camera rig in this scene (needs ego.json)");
                    if (cmd.arg == "clip") rc.Clip();
                    else if (cmd.arg == "cones on") rc.SetConesVisible(true);
                    else if (cmd.arg == "cones off") rc.SetConesVisible(false);
                    else if (cmd.arg == "view") rc.OpenViewer();
                    else rc.Snapshot();
                    return $"capture {cmd.arg}";
                }
                case "view":
                {
                    var views = PlayingViews();
                    var m = (ViewModeController.Mode)Enum.Parse(typeof(ViewModeController.Mode), cmd.arg, true);
                    views.SetMode(m);
                    return $"switching to {m}";
                }
                case "start-screen":
                    RefuseUnsavedChanges(cmd);
                    return StartScreenBuilder.Build(cmd.arg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                case "build-player":
                    RefuseUnsavedChanges(cmd);
                    return StartScreenBuilder.BuildPlayer(cmd.arg);
                case "cabin":
                {
                    var views = PlayingViews();
                    if (int.TryParse(cmd.arg, out int cabinIndex))
                        views.SetCabin(cabinIndex);
                    else if (!views.SetCabin(cmd.arg))   // by name, e.g. "Simple cabin"
                        throw new ArgumentException($"no car interior named {cmd.arg}");
                    return $"car interior: {views.CabinName}";
                }
                case "car-library":
                    return CarLibraryImporter.ImportLibrary(cmd.arg);
                case "car-thumbs":
                    return CarLibraryImporter.SetupOpenScene();
                case "setting":
                {
                    var kv = cmd.arg.Split('=');
                    if (kv[0] == "detail")   // 0 Low (trimmed at 2.5 m), 1 Medium (4 m), 2 High: the scene copy the start screen opens
                        UserSettings.Detail = int.Parse(kv[1]);
                    else if (kv[0] == "view")   // the view a session starts in: Walk, Driver, Drone, TopDown, Tabletop
                        UserSettings.StartView = kv[1];
                    else if (kv[0] == "tips")
                        UserSettings.ShowTips = kv[1] == "on";
                    else if (kv[0] == "rig")
                        CameraRig.Select(kv[1]);   // auto, nuscenes_6cam, waymo_5cam, tesla_8cam
                    else if (kv[0] == "spectator")
                        SpectatorView.forceWithoutHeadset = kv[1].StartsWith("test");   // the audience view without a headset
                    else
                        throw new ArgumentException($"unknown setting {kv[0]}");
                    return $"setting {cmd.arg}";
                }
                case "back-to-start":
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    Session.BackToStart();
                    return "back to the start screen";
                case "goto":   // tests: move the viewer so the eyes are at "x,y,z" (world)
                {
                    var cam = Camera.main;
                    if (cam == null)
                        throw new InvalidOperationException("no main camera");
                    var v = cmd.arg.Split(',');
                    var target = new Vector3(float.Parse(v[0], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(v[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(v[2], System.Globalization.CultureInfo.InvariantCulture));
                    cam.transform.root.position += target - cam.transform.position;
                    return $"eyes at {cam.transform.position.ToString("F2")}";
                }
                case "where":
                {
                    var go = GameObject.Find(cmd.arg);
                    var cam = Camera.main;
                    return (go == null ? $"{cmd.arg}: not found" : $"{cmd.arg}: {go.transform.position.ToString("F2")} active {go.activeInHierarchy}")
                        + (cam == null ? ", no main camera" : $"; camera {cam.name} at {cam.transform.position.ToString("F2")} rot {cam.transform.eulerAngles.ToString("F0")}, rig {cam.transform.root.name} rot {cam.transform.root.eulerAngles.ToString("F0")} scale {cam.transform.root.localScale.ToString("F2")}");
                }
                case "look":
                {
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    var a = cmd.arg.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    Camera.main.transform.localRotation = Quaternion.Euler(a[0], a.Length > 1 ? a[1] : 0f, 0f);
                    if (a.Length > 2)   // step back this far (metres) from the start, as if walking away: moves the rig
                    {
                        var rig = Camera.main.transform.root;
                        var p = rig.position;
                        rig.position = new Vector3(a.Length > 3 ? a[3] : p.x, p.y, -a[2]);   // fourth: metres to the right
                    }
                    return $"looking {a[0]} down, {(a.Length > 1 ? a[1] : 0f)} right";
                }
                case "cabin-parts":
                {
                    PlayingViews();
                    var cabin = UnityEngine.Object.FindObjectsOfType<CarInterior>().FirstOrDefault(c => c.gameObject.activeInHierarchy);
                    if (cabin == null || cabin.ScreenAnchor == null)
                        throw new InvalidOperationException("no car interior shown (Driver view, a model car)");
                    // optional arg: metres below the screen centre to look around (e.g. "0.15")
                    float below = string.IsNullOrEmpty(cmd.arg) ? 0f : float.Parse(cmd.arg, System.Globalization.CultureInfo.InvariantCulture);
                    var at = cabin.ScreenAnchor.position - cabin.ScreenAnchor.up * below;
                    var parts = cabin.GetComponentsInChildren<Renderer>().Where(r => r.enabled)
                        .Select(r => (r, d: Vector3.Distance(r.bounds.ClosestPoint(at), at)))
                        .OrderBy(x => x.d).Take(12)
                        .Select(x => $"{x.r.name} [{x.r.sharedMaterial?.name}] gap {x.d:0.00} size {x.r.bounds.size.x:0.00}x{x.r.bounds.size.y:0.00}x{x.r.bounds.size.z:0.00} centre-offset {(x.r.bounds.center - at).ToString("F2")}");
                    return string.Join(" | ", parts);
                }
                case "ego-test":   // tests: nudge the recording car "right,forward,turn" and try to delete / copy it
                {
                    PlayingViews();
                    var v = cmd.arg.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    return UnityEngine.Object.FindObjectOfType<CarEditor>().MoveEgoForTest(v[0], v[1], v[2]);
                }
                case "diag-cars":
                {
                    PlayingViews();
                    return UnityEngine.Object.FindObjectOfType<CarEditor>().DescribeForTest();
                }
                case "controller-test":
                {
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    return ControllerHint.TestForTest(cmd.arg);
                }
                case "edit":
                {
                    PlayingViews();
                    bool on = cmd.arg != "off";
                    UnityEngine.Object.FindObjectOfType<CarEditor>().SetEditing(on);
                    return on ? "editing on" : "editing off";
                }
                case "add-car":
                {
                    PlayingViews();
                    var editor = UnityEngine.Object.FindObjectOfType<CarEditor>();
                    return editor.PlaceForTest(int.Parse(cmd.arg));
                }
                case "start":
                {
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    var screen = UnityEngine.Object.FindObjectOfType<StartScreen>();
                    if (screen == null)
                        throw new InvalidOperationException("no start screen in the open scene");
                    if (!string.IsNullOrEmpty(cmd.arg))   // "start 1": the second street
                        screen.SelectForTest(int.Parse(cmd.arg));
                    screen.Play();
                    return "Play pressed";
                }
                case "settings":
                {
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    var screen = UnityEngine.Object.FindObjectOfType<StartScreen>();
                    if (screen == null)
                        throw new InvalidOperationException("no start screen in the open scene");
                    if (cmd.arg == "close")
                        screen.CloseSettings();
                    else
                        screen.OpenSettings();
                    return $"settings {(cmd.arg == "close" ? "closed" : "open")}";
                }
                case "screenshot":
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    ScreenCapture.CaptureScreenshot(cmd.arg);
                    return $"capturing the Game view to {cmd.arg}";
                case "render-preset":
                {
                    PlayingViews();
                    var q = UnityEngine.Object.FindObjectOfType<RenderQuality>();
                    q.CurrentPreset = (RenderQuality.Preset)Enum.Parse(typeof(RenderQuality.Preset), cmd.arg, true);
                    q.Apply();
                    return $"render preset {q.CurrentPreset}";
                }
                case "crop":
                {
                    PlayingViews();
                    return Crop(cmd.arg);
                }
                case "focus-game":
                {
                    // bring the Game tab to the front; a Scene tab docked in the same area then stops rendering
                    var gameView = Type.GetType("UnityEditor.GameView,UnityEditor");
                    EditorWindow.FocusWindowIfItsOpen(gameView);
                    return "Game view focused";
                }
                case "maximize-game":
                case "restore-layout":
                {
                    // a maximized Game view hides every other panel, so Scene views stop rendering the splats
                    var gameView = Type.GetType("UnityEditor.GameView,UnityEditor");
                    EditorWindow.FocusWindowIfItsOpen(gameView);
                    var window = EditorWindow.focusedWindow;
                    if (window == null || window.GetType() != gameView)
                        throw new InvalidOperationException("no Game view open");
                    window.maximized = cmd.command == "maximize-game";
                    return window.maximized ? "Game view maximized" : "layout restored";
                }
                case "hide-object":
                    return HideObject(cmd.arg);
                case "menus-hide":   // screenshots: close every open panel (Home menu, Controls card, hints stay)
                    if (!EditorApplication.isPlaying)
                        throw new InvalidOperationException("not in play mode");
                    foreach (var panel in StreetVoyager.UI.UiPanel.Visible.ToArray())
                        panel.Hide();
                    return "menus hidden";
                case "save":
                    EditorSceneManager.SaveOpenScenes();
                    return "saved open scenes";
                default:
                    throw new ArgumentException($"unknown command '{cmd.command}'");
            }
        }

        static string HideObject(string name)
        {
            if (EditorApplication.isPlaying)
                throw new InvalidOperationException("stop play mode first");
            var player = UnityEngine.Object.FindObjectOfType<TrackPlayer>();
            if (player == null)
                throw new InvalidOperationException("no TrackPlayer in the open scene");
            if (player.transform.Find(name) == null)
                throw new ArgumentException($"no object named {name} under {player.name}");
            if (Array.IndexOf(player.Hide, name) >= 0)
                return $"{name} is already hidden";
            // the scene file as it was, next to the project (never only the edited version)
            var scene = player.gameObject.scene;
            var backups = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SceneBackups"));
            Directory.CreateDirectory(backups);
            var copy = Path.Combine(backups, $"{scene.name}_{DateTime.Now:yyyy-MM-dd_HHmmss}.unity");
            File.Copy(Path.GetFullPath(scene.path), copy);
            Undo.RecordObject(player, "Hide object");
            var list = new List<string>(player.Hide) { name };
            player.Hide = list.ToArray();
            EditorUtility.SetDirty(player);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"{name} hidden in {scene.name} (previous scene saved as {copy})";
        }

        static ViewModeController PlayingViews()
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("not in play mode");
            var views = UnityEngine.Object.FindObjectOfType<ViewModeController>();
            if (views == null)
                throw new InvalidOperationException("no ViewModeController in the scene");
            return views;
        }

        // Never throw away someone's edits without being asked to.
        static void RefuseUnsavedChanges(Command cmd)
        {
            if (cmd.discardChanges)
                return;
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var scene = EditorSceneManager.GetSceneAt(i);
                if (scene.isDirty)
                    throw new InvalidOperationException($"scene '{scene.name}' has unsaved changes: save it, or send discardChanges: true");
            }
        }

        static void Write(Result result)
        {
            result.time = DateTime.Now.ToString("s");
            var tmp = Path.Combine(Outbox, result.id + ".tmp");
            File.WriteAllText(tmp, JsonUtility.ToJson(result, true));
            var dst = Path.Combine(Outbox, result.id + ".json");
            if (File.Exists(dst))
                File.Delete(dst);
            File.Move(tmp, dst);
        }
    }
}
