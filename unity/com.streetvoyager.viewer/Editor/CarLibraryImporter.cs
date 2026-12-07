using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GaussianSplatting.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using StreetVoyager.Core;
using StreetVoyager.Editing;
using StreetVoyager.Playback;

namespace StreetVoyager.Editor
{
    /// <summary>
    /// The car editor's Add menu: a library of complete cars (from `streetvoyager car-library`) and thumbnails.
    ///   StreetVoyager &gt; Import Car Library...      ImportLibrary(folder): splat assets + a thumbnail per car
    ///                                               -&gt; Assets/StreetVoyagerLocal/CarLibrary/CarLibrary.asset
    ///   StreetVoyager &gt; Set Up Add Menu for Open Scene   SetupOpenScene(): links the library into the open scene's
    ///                                               car editor and renders thumbnails of the scene's own cars
    ///                                               (the scene file is copied to SceneBackups first), then saves
    ///   EditorBridge: {"command": "car-library", "arg": "C:/.../scenes/_library/asset_harvester"}, {"command": "car-thumbs"}
    /// </summary>
    public static class CarLibraryImporter
    {
        const string Root = "Assets/StreetVoyagerLocal/CarLibrary";
        static string LibraryPath => $"{Root}/CarLibrary.asset";
        static readonly Color Backdrop = new Color(0.13f, 0.15f, 0.18f);

#pragma warning disable 0649 // filled by JsonUtility
        [Serializable] class LibraryFile { public LibraryCar[] cars; }
        [Serializable] class LibraryCar { public string id, label, file; }
#pragma warning restore 0649

        [MenuItem("StreetVoyager/Import Car Library...")]
        static void ImportLibraryMenu()
        {
            var folder = EditorUtility.OpenFolderPanel("Car library folder (contains library.json)", "", "");
            if (string.IsNullOrEmpty(folder))
                return;
            RunFromMenu("Import car library", () => ImportLibrary(folder));
        }

        [MenuItem("StreetVoyager/Set Up Add Menu for Open Scene")]
        static void SetupOpenSceneMenu() => RunFromMenu("Set up Add menu", () =>
        {
            var result = SetupOpenScene();
            EditorSceneManager.SaveOpenScenes();
            return result;
        });

        static void RunFromMenu(string title, Func<string> action)
        {
            try
            {
                EditorUtility.DisplayDialog(title, action(), "OK");
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog($"{title} failed", e.Message, "OK");
                Debug.LogException(e);
            }
        }

        public static string ImportLibrary(string folder)
        {
            var file = JsonUtility.FromJson<LibraryFile>(File.ReadAllText(Path.Combine(folder, "library.json")));
            var library = AssetDatabase.LoadAssetAtPath<CarLibrary>(LibraryPath);
            if (library == null)
            {
                Directory.CreateDirectory(Root);
                library = ScriptableObject.CreateInstance<CarLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            foreach (var c in file.cars)
            {
                var dir = $"{Root}/{c.id}";
                Directory.CreateDirectory(dir);
                AssetDatabase.Refresh();
                var asset = SceneImporter.CreateSplatAsset(Path.Combine(folder, c.file), dir, "Medium", false);
                var temp = new GameObject("Thumbnail car");
                try
                {
                    temp.SetActive(false);   // the renderer sets up its GPU data when enabled: give it the asset first
                    temp.transform.position = new Vector3(0f, 1000f, 0f);   // away from any scene content
                    temp.AddComponent<GaussianSplatRenderer>().m_Asset = asset;
                    temp.SetActive(true);
                    var bounds = new Bounds(temp.transform.TransformPoint((asset.boundsMin + asset.boundsMax) * 0.5f), asset.boundsMax - asset.boundsMin);
                    var thumb = RenderThumbnail(temp.transform, bounds, $"{dir}/thumb.png");
                    library.Cars.RemoveAll(e => e.Id == c.id);
                    library.Cars.Add(new CarLibrary.Entry { Id = c.id, Label = c.label, Asset = asset, Thumbnail = thumb });
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(temp);
                }
            }
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            return $"car library: {string.Join(", ", library.Cars.Select(e => e.Label))}";
        }

        public static string SetupOpenScene()
        {
            var editor = UnityEngine.Object.FindObjectOfType<CarEditor>();
            var player = UnityEngine.Object.FindObjectOfType<TrackPlayer>();
            if (editor == null || player == null)
                throw new InvalidOperationException("the open scene has no CarEditor / TrackPlayer");
            var scene = editor.gameObject.scene;
            var backups = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SceneBackups"));
            Directory.CreateDirectory(backups);
            File.Copy(Path.GetFullPath(scene.path), Path.Combine(backups, $"{scene.name}_{DateTime.Now:yyyy-MM-dd_HHmmss}.unity"));

            var dir = $"{Path.GetDirectoryName(scene.path).Replace('\\', '/')}/Thumbs";
            Directory.CreateDirectory(dir);
            var thumbs = new List<CarThumbnail>();
            foreach (Transform child in player.transform)
            {
                var marker = child.GetComponent<SplatObject>();
                var r = child.GetComponent<GaussianSplatRenderer>();
                if (marker == null || marker.ObjectRole != SplatObject.Role.Object || r == null || r.asset == null
                    || Array.IndexOf(player.Hide, child.name) >= 0)
                    continue;
                var a = r.asset;
                var bounds = new Bounds(child.TransformPoint((a.boundsMin + a.boundsMax) * 0.5f), Vector3.Scale(a.boundsMax - a.boundsMin, child.lossyScale));
                thumbs.Add(new CarThumbnail { Name = child.name, Image = RenderThumbnail(child, bounds, $"{dir}/{child.name}.png") });
            }
            Undo.RecordObject(editor, "Car library");
            editor.Library = AssetDatabase.LoadAssetAtPath<CarLibrary>(LibraryPath);
            editor.Thumbnails = thumbs;
            EditorUtility.SetDirty(editor);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"{scene.name}: library {(editor.Library != null ? editor.Library.Cars.Count : 0)} cars, {thumbs.Count} scene-car thumbnails";
        }

        // Front three-quarter view of one car, alone (every other splat renderer is switched off meanwhile).
        static Texture2D RenderThumbnail(Transform car, Bounds bounds, string path)
        {
            var others = UnityEngine.Object.FindObjectsOfType<GaussianSplatRenderer>()
                .Where(x => x.enabled && x.transform != car).ToList();
            others.ForEach(x => x.enabled = false);
            var go = new GameObject("Thumbnail camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = 30f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 200f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Backdrop;
                var dir = (car.rotation * new Vector3(-0.75f, 0.45f, 1f)).normalized;   // from the front left, above
                float radius = bounds.extents.magnitude;
                go.transform.position = bounds.center + dir * radius / Mathf.Sin(Mathf.Deg2Rad * cam.fieldOfView * 0.5f) * 0.6f;   // the bounds include loose splats: frame a bit tighter
                go.transform.rotation = Quaternion.LookRotation(bounds.center - go.transform.position, Vector3.up);
                var rt = new RenderTexture(256, 144, 24);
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
                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                others.ForEach(x => x.enabled = true);
            }
        }
    }
}
