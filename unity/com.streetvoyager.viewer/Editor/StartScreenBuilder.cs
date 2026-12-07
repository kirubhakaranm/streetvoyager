using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using StreetVoyager.Core;
using StreetVoyager.Menus;
using StreetVoyager.Playback;
using StreetVoyager.Views;

namespace StreetVoyager.Editor
{
    /// <summary>
    /// Builds the start screen scene (Assets/StreetVoyagerScenes/StartScreen.unity) for a list of imported street
    /// scenes, with a preview image of each (rendered from above and behind the recording car at its first frame),
    /// puts it first in the build settings, and builds the standalone player.
    ///   StreetVoyager &gt; Build Start Screen          all imported scenes
    ///   EditorBridge: {"command": "start-screen", "arg": "waymo_002_lite,parking_0916_v2"}
    ///                 {"command": "build-player", "arg": "C:/.../StreetVoyager.exe"}
    /// </summary>
    public static class StartScreenBuilder
    {
        public static string ScenePath => $"{SceneImporter.Root}/{Session.StartScene}.unity";

        // shaders the runtime finds by name (Shader.Find): a player only contains shaders something references
        static readonly string[] ShadersByName = { "Unlit/Texture", "Unlit/Color", "Sprites/Default" };

        [MenuItem("StreetVoyager/Build Start Screen")]
        static void Menu()
        {
            var names = AssetDatabase.FindAssets("t:Scene", new[] { SceneImporter.Root })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => n != Session.StartScene)
                .ToArray();
            Build(names);
        }

        public static string Build(string[] sceneNames)
        {
            var entries = new List<StreetCatalog.Entry>();
            var scenePaths = new List<string>();
            foreach (var name in sceneNames)
            {
                var path = $"{SceneImporter.Root}/{name}/{name}.unity";
                if (!File.Exists(path))
                    throw new FileNotFoundException($"scene {name} is not imported ({path})");
                scenePaths.Add(path);
                entries.Add(Describe(name, path));
            }

            // the start screen scene: a light, the VR rig and the StartScreen component
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            SceneImporter.AddRig(new SceneImporter.Options());
            var screen = new GameObject("StartScreen").AddComponent<StartScreen>();
            screen.Scenes = entries;
            EditorSceneManager.SaveScene(scene, ScenePath);

            // the start screen first, then the street scenes
            var list = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            list.AddRange(scenePaths.Select(p => new EditorBuildSettingsScene(p, true)));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            return $"start screen with {entries.Count} scenes: {string.Join(", ", entries.Select(e => e.Title))}";
        }

        // Card text and preview image for one street scene.
        static StreetCatalog.Entry Describe(string name, string path)
        {
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var views = UnityEngine.Object.FindObjectOfType<ViewModeController>();
            var player = UnityEngine.Object.FindObjectOfType<TrackPlayer>();
            string lower = name.ToLowerInvariant();
            string title = lower.Contains("parking") ? "Parking lot" : lower.Contains("waymo") ? "Residential street" : name;
            // height-trimmed copies (streetvoyager trim) are the same street at a lower detail level, on one card:
            // name_h25 (2.5 m) Low, name_h4 (4 m) Medium, name itself High
            var trim = System.Text.RegularExpressions.Regex.Match(name, @"_h(\d+)$");
            string group = trim.Success ? name.Substring(0, trim.Index) : name;
            int level = !trim.Success ? 2 : trim.Groups[1].Value == "4" ? 1 : 0;
            string dataset = lower.Contains("waymo") ? "Waymo" : lower.Contains("nusc") || lower.Contains("parking") ? "nuScenes" : "";

            var facts = new List<string>();
            string splats = "";
            if (dataset.Length > 0)
                facts.Add(dataset);
            EgoPath.EgoFile ego = null;
            if (views != null && views.EgoJson != null)
            {
                ego = JsonUtility.FromJson<EgoPath.EgoFile>(views.EgoJson.text);
                if (ego?.frames != null && ego.frames.Length > 1 && ego.fps > 0f)
                    facts.Add($"{(ego.frames[ego.frames.Length - 1] - ego.frames[0]) / ego.fps:0} s");
            }
            if (player != null && player.TracksJson != null)
            {
                var tracks = JsonUtility.FromJson<TrackCount>(player.TracksJson.text);
                if (tracks?.objects != null)
                    facts.Add($"{tracks.objects.Count(o => Array.IndexOf(player.Hide, o.name) < 0)} cars");
            }
            foreach (var r in UnityEngine.Object.FindObjectsOfType<GaussianSplatting.Runtime.GaussianSplatRenderer>())
                if (r.GetComponent<SplatObject>()?.ObjectRole == SplatObject.Role.Background && r.asset != null)
                    splats = r.asset.splatCount >= 1000000 ? $"{r.asset.splatCount / 1e6f:0.0#} M splats" : $"{r.asset.splatCount / 1000} k splats";
            return new StreetCatalog.Entry
            {
                Title = title,
                Facts = string.Join(" · ", facts),
                Scene = name,
                GroupId = group,
                Level = level,
                Splats = splats,
                Preview = CapturePreview(name, views, ego),
            };
        }

#pragma warning disable 0649 // filled by JsonUtility
        [Serializable] class TrackCount { public TrackName[] objects; }
        [Serializable] class TrackName { public string name; }
#pragma warning restore 0649

        // Rendered from above and behind the recording car at its first frame (the scene centre without ego.json).
        static Texture2D CapturePreview(string name, ViewModeController views, EgoPath.EgoFile ego)
        {
            var world = views != null ? views.transform : null;
            Vector3 carPos = Vector3.zero, carFwd = Vector3.forward;
            // the recording can be longer than the reconstructed street: use the first point of the drive that lies
            // over the background splats
            Bounds? street = null;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<GaussianSplatting.Runtime.GaussianSplatRenderer>())
                if (r.GetComponent<SplatObject>()?.ObjectRole == SplatObject.Role.Background && r.asset != null)
                {
                    var c = r.transform.TransformPoint((r.asset.boundsMin + r.asset.boundsMax) * 0.5f);
                    street = new Bounds(c, Vector3.Scale(r.asset.boundsMax - r.asset.boundsMin, r.transform.lossyScale));
                }
            if (world != null && ego?.pos != null && ego.pos.Length >= 3)
            {
                int n = ego.pos.Length / 3, pick = 0;
                for (int i = 0; i < n && street != null; i++)
                {
                    var p = world.TransformPoint(new Vector3(ego.pos[3 * i], ego.pos[3 * i + 1], ego.pos[3 * i + 2]));
                    var s = street.Value;
                    if (Mathf.Abs(p.x - s.center.x) < s.extents.x * 0.8f && Mathf.Abs(p.z - s.center.z) < s.extents.z * 0.8f)
                    {
                        pick = i;
                        break;
                    }
                }
                carPos = world.TransformPoint(new Vector3(ego.pos[3 * pick], ego.pos[3 * pick + 1], ego.pos[3 * pick + 2]));
                var rot = world.rotation * new Quaternion(ego.rot[4 * pick], ego.rot[4 * pick + 1], ego.rot[4 * pick + 2], ego.rot[4 * pick + 3]);
                carFwd = Vector3.ProjectOnPlane(rot * Vector3.forward, Vector3.up).normalized;
            }
            else if (street != null)
                carPos = street.Value.center;
            var go = new GameObject("Preview camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = 55f;
                cam.nearClipPlane = 0.3f;
                cam.farClipPlane = 500f;
                cam.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.62f, 0.7f, 0.8f);
                go.transform.position = carPos - carFwd * 9f + Vector3.up * 6f;
                go.transform.rotation = Quaternion.LookRotation(carPos + carFwd * 10f - go.transform.position, Vector3.up);
                var rt = new RenderTexture(960, 540, 24);
                cam.targetTexture = rt;
                cam.Render();
                cam.Render();   // the splats sort on the first render
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;
                rt.Release();
                var file = $"{SceneImporter.Root}/{name}/preview.png";
                File.WriteAllBytes(file, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(file);
                var importer = (TextureImporter)AssetImporter.GetAtPath(file);
                importer.npotScale = TextureImporterNPOTScale.None;   // keep 16:9
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
                return AssetDatabase.LoadAssetAtPath<Texture2D>(file);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---------------------------------------------------------------- player

        public static string BuildPlayer(string output)
        {
            if (EditorBuildSettings.scenes.Length == 0 || EditorBuildSettings.scenes[0].path != ScenePath)
                throw new InvalidOperationException("build the start screen first (it must be the first scene)");
            IncludeShaders(ShadersByName);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            var s = report.summary;
            if (s.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new Exception($"build {s.result}: {s.totalErrors} errors (see the editor log)");
            return $"built {output}: {s.totalSize / (1024f * 1024f):0} MB in {s.totalTime.TotalMinutes:0.0} min";
        }

        // Adds shaders to Project Settings > Graphics > Always Included Shaders.
        static void IncludeShaders(IEnumerable<string> names)
        {
            var settings = new SerializedObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("ProjectSettings/GraphicsSettings.asset"));
            var list = settings.FindProperty("m_AlwaysIncludedShaders");
            foreach (var n in names)
            {
                var shader = Shader.Find(n);
                if (shader == null)
                    continue;
                bool present = false;
                for (int i = 0; i < list.arraySize; i++)
                    present |= list.GetArrayElementAtIndex(i).objectReferenceValue == shader;
                if (present)
                    continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            }
            settings.ApplyModifiedProperties();
        }
    }
}
