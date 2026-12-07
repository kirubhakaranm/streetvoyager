using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GaussianSplatting.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using StreetVoyager.Core;
using StreetVoyager.Editing;
using StreetVoyager.Menus;
using StreetVoyager.Movement;
using StreetVoyager.Playback;
using StreetVoyager.Presentation;
using StreetVoyager.Views;

namespace StreetVoyager.Editor
{
    /// <summary>
    /// Builds a ready-to-play Unity scene from a scene folder made by `streetvoyager ingest` (scene.json + PLYs):
    ///   Assets/StreetVoyagerScenes/&lt;name&gt;/            tracks.json, ego.json, sky texture + material, &lt;name&gt;.unity
    ///   Assets/StreetVoyagerScenes/&lt;name&gt;/Splats/     one GaussianSplatAsset per PLY (aras-p importer)
    /// and a scene with a "StreetScene" root (TrackPlayer, TimeControls, CarEditor, ViewModeController), one child per
    /// splat file, the sky, and an XR rig (XRI Starter Assets "XR Interaction Setup" prefab, gravity off, if the Starter Assets are imported,
    /// otherwise a plain camera for desktop use).
    ///
    /// Menu:   StreetVoyager &gt; Import Scene Folder...
    /// Batch:  Unity -batchmode -nographics -projectPath &lt;proj&gt; -executeMethod StreetVoyager.EditorTools.SceneImporter.Batch
    ///               -sceneFolder &lt;path/to/scenes/name&gt; [-quality Medium] [-renderPreset Laptop] [-comfortVignette] [-force]
    ///               [-buildPlayer &lt;out.exe&gt;] -quit
    /// </summary>
    public static class SceneImporter
    {
        public const string Root = "Assets/StreetVoyagerScenes";

#pragma warning disable 0649 // filled by JsonUtility
        [Serializable]
        class Entry
        {
            public string id;
            public string file;
            public int splats;
            public string @class;
            public bool animated;
        }

        [Serializable]
        class Manifest
        {
            public string format;
            public int version;
            public string name;
            public Entry background;
            public Entry tabletop_background;   // optional
            public Entry[] objects;
            public string tracks;
            public string ego;
            public string sky;
        }
#pragma warning restore 0649

        public class Options
        {
            public string quality = "Medium";   // VeryHigh, High, Medium, Low, VeryLow
            public bool force;                  // re-create splat assets that already exist
            public bool addToBuildSettings = true;
            public RenderQuality.Preset renderPreset = RenderQuality.Preset.Laptop;   // changeable later in the Inspector
            public bool comfortVignette;        // XRI tunneling vignette (darkened edges while moving); off by default
        }

        [MenuItem("StreetVoyager/Import Scene Folder...")]
        static void ImportMenu()
        {
            var folder = EditorUtility.OpenFolderPanel("Scene folder (contains scene.json)", "", "");
            if (string.IsNullOrEmpty(folder) || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            try
            {
                var scenePath = Import(folder, new Options());
                EditorSceneManager.OpenScene(scenePath);
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("StreetVoyager import failed", e.Message, "OK");
                Debug.LogException(e);
            }
        }

        // Entry point for -executeMethod. Exits with code 1 on failure so build scripts can stop.
        public static void Batch()
        {
            try
            {
                var folder = Arg("-sceneFolder") ?? throw new ArgumentException("missing -sceneFolder <path>");
                var options = new Options { quality = Arg("-quality") ?? "Medium", force = HasArg("-force") };
                options.comfortVignette = HasArg("-comfortVignette");
                if (Arg("-renderPreset") != null)
                    options.renderPreset = (RenderQuality.Preset)Enum.Parse(typeof(RenderQuality.Preset), Arg("-renderPreset"), true);
                var scenePath = Import(folder, options);
                var player = Arg("-buildPlayer");
                if (player != null)
                    Build(new[] { scenePath }, player);
            }
            catch (Exception e)
            {
                Debug.LogError($"StreetVoyager import failed: {e}");
                EditorApplication.Exit(1);
            }
        }

        // Returns the path of the created .unity scene.
        public static string Import(string sceneFolder, Options options)
        {
            sceneFolder = Path.GetFullPath(sceneFolder);
            var manifestPath = Path.Combine(sceneFolder, "scene.json");
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException($"no scene.json in {sceneFolder} (run `streetvoyager ingest` first)");
            var m = JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath));
            if (m == null || m.format != "streetvoyager-scene" || m.background == null)
                throw new InvalidDataException($"{manifestPath} is not a StreetVoyager scene manifest");
            if (string.IsNullOrEmpty(m.name))
                m.name = Path.GetFileName(sceneFolder);
            m.objects ??= new Entry[0];

            var dir = $"{Root}/{m.name}";
            var splatDir = $"{dir}/Splats";
            Directory.CreateDirectory(splatDir);

            // side files go into the project so they are part of builds
            var tracks = CopyIn<TextAsset>(sceneFolder, m.tracks, dir);
            var ego = CopyIn<TextAsset>(sceneFolder, m.ego, dir);
            var sky = string.IsNullOrEmpty(m.sky) ? null : MakeSkyMaterial(sceneFolder, m.sky, dir);

            // splat assets
            bool hasTabletop = m.tabletop_background != null && !string.IsNullOrEmpty(m.tabletop_background.file);
            var all = new List<Entry> { m.background };
            if (hasTabletop)
                all.Add(m.tabletop_background);
            all.AddRange(m.objects);
            var assets = new Dictionary<Entry, GaussianSplatAsset>();
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                EditorUtility.DisplayProgressBar("StreetVoyager", $"Splat asset {e.id} ({i + 1}/{all.Count})", (float)i / all.Count);
                assets[e] = CreateSplatAsset(Path.Combine(sceneFolder, e.file), splatDir, options.quality, options.force);
            }
            EditorUtility.ClearProgressBar();

            // scene
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            if (sky != null)
                RenderSettings.skybox = sky;

            var root = new GameObject("StreetScene");
            AddSplat(root.transform, m.background, assets[m.background], SplatObject.Role.Background, 0);
            if (hasTabletop)   // inactive until ViewModeController enters the Tabletop view
                AddSplat(root.transform, m.tabletop_background, assets[m.tabletop_background],
                    SplatObject.Role.TabletopBackground, 0).SetActive(false);
            foreach (var e in m.objects)
                AddSplat(root.transform, e, assets[e], SplatObject.Role.Object, 1);  // cars draw over the background

            var rig = AddRig(options);
            root.AddComponent<RenderQuality>().CurrentPreset = options.renderPreset;
            var player = root.AddComponent<TrackPlayer>();
            player.TracksJson = tracks;
            root.AddComponent<TimeControls>().Player = player;
            root.AddComponent<CarEditor>().Player = player;
            var views = root.AddComponent<ViewModeController>();
            views.Player = player;
            views.EgoJson = ego;
            views.Rig = rig;
            root.AddComponent<HomeMenu>();

            var scenePath = $"{dir}/{m.name}.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            if (options.addToBuildSettings)
                AddToBuildSettings(scenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"StreetVoyager: built {scenePath} ({m.objects.Length} objects, tracks: {tracks != null}, ego: {ego != null}, sky: {sky != null})");
            return scenePath;
        }

        public static void Build(string[] scenes, string outputPath)
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = EditorUserBuildSettings.activeBuildTarget,
                options = BuildOptions.None,
            });
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new Exception($"build failed: {report.summary.result}");
            Debug.Log($"StreetVoyager: player built at {outputPath}");
        }

        // ---------------------------------------------------------------- splats

        static GameObject AddSplat(Transform parent, Entry e, GaussianSplatAsset asset, SplatObject.Role role, int renderOrder)
        {
            var go = new GameObject(e.id);
            go.transform.SetParent(parent, false);
            var r = go.AddComponent<GaussianSplatRenderer>();
            r.m_Asset = asset;
            r.m_RenderOrder = renderOrder;
            var marker = go.AddComponent<SplatObject>();
            marker.ObjectRole = role;
            marker.ObjectId = e.id;
            marker.ObjectClass = string.IsNullOrEmpty(e.@class) ? "object" : e.@class;
            return go;
        }

        // Drives aras-p's "Create GaussianSplatAsset" window without UI (its fields and methods are private).
        public static GaussianSplatAsset CreateSplatAsset(string plyPath, string outputFolder, string quality, bool force)
        {
            var assetPath = $"{outputFolder}/{Path.GetFileNameWithoutExtension(plyPath)}.asset";
            if (!force)
            {
                var existing = AssetDatabase.LoadAssetAtPath<GaussianSplatAsset>(assetPath);
                if (existing != null)
                    return existing;
            }
            var type = Type.GetType("GaussianSplatting.Editor.GaussianSplatAssetCreator, GaussianSplattingEditor")
                ?? throw new MissingMemberException("GaussianSplatAssetCreator not found (is the aras-p package installed?)");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var creator = ScriptableObject.CreateInstance(type);
            try
            {
                var qualityField = Field(type, "m_Quality");
                Field(type, "m_InputFile").SetValue(creator, plyPath);
                Field(type, "m_OutputFolder").SetValue(creator, outputFolder);
                Field(type, "m_ImportCameras").SetValue(creator, false);
                qualityField.SetValue(creator, Enum.Parse(qualityField.FieldType, quality, true));
                Method(type, "ApplyQualityLevel").Invoke(creator, null);
                Method(type, "CreateAsset").Invoke(creator, null);
                var error = (string)type.GetField("m_ErrorMessage", flags)?.GetValue(creator);
                if (!string.IsNullOrEmpty(error))
                    throw new Exception($"{Path.GetFileName(plyPath)}: {error}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(creator);
                EditorUtility.ClearProgressBar();
            }
            return AssetDatabase.LoadAssetAtPath<GaussianSplatAsset>(assetPath)
                ?? throw new Exception($"{Path.GetFileName(plyPath)}: no asset was created at {assetPath}");
        }

        static FieldInfo Field(Type t, string name) =>
            t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingMemberException(t.Name, name);

        static MethodInfo Method(Type t, string name) =>
            t.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingMemberException(t.Name, name);

        // ---------------------------------------------------------------- side files, sky, rig

        static T CopyIn<T>(string sceneFolder, string file, string dir) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(file))
                return null;
            var dst = $"{dir}/{Path.GetFileName(file)}";
            File.Copy(Path.Combine(sceneFolder, file), dst, true);
            AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<T>(dst);
        }

        static Material MakeSkyMaterial(string sceneFolder, string file, string dir)
        {
            var tex = CopyIn<Texture2D>(sceneFolder, file, dir);
            var texPath = AssetDatabase.GetAssetPath(tex);
            if (AssetImporter.GetAtPath(texPath) is TextureImporter ti)
            {
                ti.wrapModeU = TextureWrapMode.Repeat;
                ti.wrapModeV = TextureWrapMode.Clamp;
                ti.mipmapEnabled = false;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            }
            var shader = Shader.Find("Skybox/Panoramic");
            if (shader == null)
            {
                Debug.LogWarning("StreetVoyager: Skybox/Panoramic shader not found, keeping the default sky.");
                return null;
            }
            var mat = new Material(shader) { name = "Sky" };
            mat.SetTexture("_MainTex", tex);
            mat.SetFloat("_Mapping", 1f);     // latitude-longitude layout
            mat.SetFloat("_ImageType", 0f);   // 360 degrees
            var matPath = $"{dir}/Sky.mat";
            AssetDatabase.DeleteAsset(matPath);
            AssetDatabase.CreateAsset(mat, matPath);
            return mat;
        }

        // XRI Starter Assets rig if available, else a desktop camera; both at the origin, standing on the road.
        internal static Transform AddRig(Options options)
        {
            // the complete set-up ("XR Interaction Setup", shown as "Complete XR Origin Set Up" in some XRI versions)
            // includes the Input Action Manager, interaction manager and event system
            var prefab = FindAsset<GameObject>("t:Prefab", "XR Interaction Setup")
                ?? FindAsset<GameObject>("t:Prefab", "Complete XR Origin Set Up")
                ?? FindAsset<GameObject>("t:Prefab", "XR Origin (XR Rig)");
            if (prefab != null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                // splat scenes have no colliders: with gravity the rig falls through the road
                foreach (var move in instance.GetComponentsInChildren<ContinuousMoveProviderBase>(true))
                {
                    move.useGravity = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(move);
                }
                if (!options.comfortVignette)
                {
                    foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name != "TunnelingVignette")
                            continue;
                        t.gameObject.SetActive(false);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(t.gameObject);
                    }
                }
                EnsureInputActionManager();
                var cc = instance.GetComponentInChildren<CharacterController>(true);
                var origin = cc != null ? cc.gameObject : instance;
                origin.AddComponent<VerticalMove>();
                origin.AddComponent<SpeedPresets>();
                return origin.transform;
            }
            Debug.LogWarning("StreetVoyager: XRI Starter Assets not found (Package Manager > XR Interaction Toolkit > Samples), " +
                             "adding a desktop camera instead.");
            var cam = new GameObject("Main Camera") { tag = "MainCamera" };
            cam.AddComponent<Camera>().nearClipPlane = 0.05f;
            cam.AddComponent<AudioListener>();
            cam.AddComponent<DesktopFly>();        // WASD + right-mouse look without a headset
            cam.transform.position = new Vector3(0f, 2f, 0f);
            return cam.transform;
        }

        // XRI controllers read Input Actions that only work once enabled; the Input Action Manager enables them.
        static void EnsureInputActionManager()
        {
            if (UnityEngine.Object.FindObjectOfType<InputActionManager>() != null)
                return;
            var actions = FindAsset<InputActionAsset>("t:InputActionAsset", "XRI Default Input Actions");
            if (actions == null)
            {
                Debug.LogWarning("StreetVoyager: 'XRI Default Input Actions' not found; controllers will not respond.");
                return;
            }
            var manager = new GameObject("Input Action Manager").AddComponent<InputActionManager>();
            manager.actionAssets = new List<InputActionAsset> { actions };
        }

        // Exact file-name match (AssetDatabase.FindAssets matches names loosely).
        static T FindAsset<T>(string filter, string fileName) where T : UnityEngine.Object
        {
            foreach (var guid in AssetDatabase.FindAssets(filter))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == fileName)
                    return AssetDatabase.LoadAssetAtPath<T>(path);
            }
            return null;
        }

        static void AddToBuildSettings(string scenePath)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == scenePath))
                return;
            scenes.Add(new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static bool HasArg(string name) => Environment.GetCommandLineArgs().Contains(name);
    }
}
