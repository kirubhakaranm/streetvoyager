using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;

namespace StreetVoyager.Onboarding
{
    /// <summary>
    /// Optional: the viewer's controllers as Meta Quest Touch Plus models, in place of the generic XR models, exactly
    /// where the real controllers are. Their buttons move with the real ones (trigger, grip, A/B or X/Y, menu, the
    /// stick tilting), and the Controls card makes the button a row is about glow teal on the model itself (Show /
    /// Hide; shader StreetVoyager/TouchController). One per hand, rebuilt in every scene (each scene has its own rig).
    /// </summary>
    /// <remarks>
    /// The models are Meta's and come under the Oculus SDK License, so they are not part of this package. To use
    /// them, get <c>MetaQuestTouchPlus_Left</c>, <c>MetaQuestTouchPlus_Right</c> and their
    /// <c>..._BaseColor_AO_AlphaRoughness</c> textures from the Meta XR Core SDK and put them in a folder
    /// <c>Resources/StreetVoyager/Controllers/</c> in your Unity project (for example
    /// <c>Assets/StreetVoyagerLocal/Resources/StreetVoyager/Controllers/</c>). Without them the generic controllers
    /// stay, and the Controls card still lists every action.
    /// </remarks>
    /// <summary>
    /// The button poses come from Meta's model file (its animation's pressed frames: A / X frame 6, B / Y 10, menu 30,
    /// trigger 20, grip 26, stick N / S / W / E 36-42; FBX local transforms, right-handed, centimetres). The build has
    /// no animation module, so they are applied here as deltas from the bones' rest poses.
    /// </summary>
    public class ControllerHint : MonoBehaviour
    {
        public enum Part { Trigger, Grip, Primary, Secondary, Menu, Stick }   // Primary: A / X, Secondary: B / Y

        static readonly ControllerHint[] s_hands = new ControllerHint[2];   // left, right
        static readonly Part?[] s_wanted = new Part?[2];

        // where the model sits on the tracked controller (Meta places it with no offset on its controller anchor;
        // adjustable here if it looks a few millimetres off in the headset)
        static readonly Vector3 Offset = Vector3.zero;
        static readonly Vector3 Turn = Vector3.zero;

        struct BonePose { public string Bone; public Vector3 RestPos, RestRot, PressedPos, PressedRot; }

        static readonly BonePose[] Right =
        {
            new BonePose { Bone = "b_button_a", RestPos = new Vector3(0.4872f, 0.4382f, -0.9725f), RestRot = new Vector3(-8.3542f, 0f, 0f), PressedPos = new Vector3(0.4872f, 0.3391f, -0.9580f), PressedRot = new Vector3(-8.3542f, 0f, 0f) },
            new BonePose { Bone = "b_button_b", RestPos = new Vector3(1.5421f, 0.6515f, 0.2794f), RestRot = new Vector3(-7.6616f, 0f, 0f), PressedPos = new Vector3(1.5421f, 0.5516f, 0.2928f), PressedRot = new Vector3(-7.6616f, 0f, 0f) },
            new BonePose { Bone = "right_b_button_oculus", RestPos = new Vector3(-1.1407f, 0.1951f, -1.0852f), RestRot = new Vector3(-8.2518f, 0.4785f, 1.0984f), PressedPos = new Vector3(-1.1407f, 0.1720f, -1.0819f), PressedRot = new Vector3(-8.2518f, 0.4785f, 1.0984f) },
            new BonePose { Bone = "right_b_trigger_front", RestPos = new Vector3(1.5652f, -0.1446f, 2.4317f), RestRot = new Vector3(5.3512f, 5.0376f, -2.6635f), PressedPos = new Vector3(1.5652f, -0.1446f, 2.4317f), PressedRot = new Vector3(23.5934f, 5.0376f, -2.6635f) },
            new BonePose { Bone = "right_b_trigger_grip", RestPos = new Vector3(1.1568f, -2.1416f, 1.2625f), RestRot = new Vector3(11.7322f, -10.0143f, -7.9131f), PressedPos = new Vector3(1.1568f, -2.1416f, 1.2625f), PressedRot = new Vector3(10.6013f, -2.8457f, -12.7838f) },
        };
        static readonly BonePose[] Left =
        {
            new BonePose { Bone = "b_button_x", RestPos = new Vector3(-0.5366f, 0.4256f, -0.9632f), RestRot = new Vector3(-8.3542f, 0f, 0f), PressedPos = new Vector3(-0.5366f, 0.3266f, -0.9489f), PressedRot = new Vector3(-8.3542f, 0f, 0f) },
            new BonePose { Bone = "b_button_y", RestPos = new Vector3(-1.5607f, 0.5966f, 0.3206f), RestRot = new Vector3(-7.6616f, 0f, 0f), PressedPos = new Vector3(-1.5607f, 0.4965f, 0.3340f), PressedRot = new Vector3(-7.6616f, 0f, 0f) },
            new BonePose { Bone = "left_b_button_oculus", RestPos = new Vector3(1.0468f, 0.2482f, -1.1252f), RestRot = new Vector3(-8.2518f, 0.4785f, 1.0984f), PressedPos = new Vector3(1.0468f, 0.2245f, -1.1221f), PressedRot = new Vector3(-8.2518f, 0.4785f, 1.0984f) },
            new BonePose { Bone = "left_b_trigger_front", RestPos = new Vector3(-1.4855f, -0.1985f, 2.4721f), RestRot = new Vector3(5.3512f, 5.0376f, -2.6635f), PressedPos = new Vector3(-1.4855f, -0.1985f, 2.4721f), PressedRot = new Vector3(22.4510f, 3.9506f, 5.7883f) },
            new BonePose { Bone = "left_b_trigger_grip", RestPos = new Vector3(-1.0321f, -2.1779f, 1.2898f), RestRot = new Vector3(10.3006f, 4.5560f, 19.7837f), PressedPos = new Vector3(-1.0321f, -2.1779f, 1.2898f), PressedRot = new Vector3(8.7894f, -2.0888f, 24.6929f) },
        };
        // the stick's rest, and pushed fully north (forward), south, west, east
        static readonly Vector3 StickRest = new Vector3(-7.6452f, 12.8794f, -0.8585f);
        static readonly Vector3[] StickRight = { new Vector3(15.2940f, 0.5596f, 1.2958f), new Vector3(-30.9449f, 0.6012f, 0.4087f), new Vector3(-1.7826f, -0.6308f, -22.9920f), new Vector3(-2.9071f, -2.6648f, 22.9057f) };
        static readonly Vector3[] StickLeft = { new Vector3(13.7446f, 0.5822f, 1.0570f), new Vector3(-31.6052f, 0.5683f, 0.4042f), new Vector3(-1.7668f, -0.6738f, -20.1319f), new Vector3(-2.8379f, -2.6217f, 23.7773f) };

        class Bone
        {
            public Transform Transform;
            public Part Part;
            public Vector3 RestPos, DeltaPos;
            public Quaternion RestRot, DeltaRot;
            public Quaternion N, S, W, E;   // the stick's tilts
            public float Value;
        }

        bool _right;
        Material _material;
        readonly List<Bone> _bones = new List<Bone>();
        readonly List<InputAction> _actions = new List<InputAction>();
        InputAction _trigger, _grip, _primary, _secondary, _menu, _stick;
        Vector2 _stickValue;
        bool _shown = true;
        float _testPress = -1f;   // for tests: every button held this far (0..1) instead of the real inputs

        // ---------------------------------------------------------------- the steps' hints

        // The button a step asks for glows on that controller until Hide.
        public static void Show(bool right, Part part) => s_wanted[right ? 1 : 0] = part;

        public static void Hide(bool right) => s_wanted[right ? 1 : 0] = null;

        public static void HideAll()
        {
            Hide(false);
            Hide(true);
        }

        // the XR rig's tracked controller ("Right Controller" with its XR controller component), also while the rig has
        // it switched off (untracked: before the controllers wake, and always on a desktop). Never the smoothed
        // "Stabilized" helpers, which lag behind the hand.
        public static Transform FindController(bool right)
        {
            string exact = right ? "Right Controller" : "Left Controller", side = right ? "right" : "left";
            Transform loose = null;
            foreach (var xr in FindObjectsOfType<XRBaseController>(true))
            {
                var t = xr.transform;
                if (t.GetComponentInParent<ControllerHint>() != null)
                    continue;
                if (t.name == exact)
                    return t;
                var n = t.name.ToLowerInvariant();
                if (loose == null && n.Contains(side) && !n.Contains("stabil") && !n.Contains("teleport"))
                    loose = t;
            }
            return loose;
        }

        // ---------------------------------------------------------------- building

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("Controller models");
            DontDestroyOnLoad(go);
            go.AddComponent<Keeper>();
        }

        const string ModelFolder = "StreetVoyager/Controllers/";

        // gives each controller its model, in every scene (nothing to do when the models are not in the project)
        class Keeper : MonoBehaviour
        {
            void Start()
            {
                if (Resources.Load<GameObject>(ModelFolder + "MetaQuestTouchPlus_Right") == null)
                    enabled = false;
            }

            void Update()
            {
                if (Time.frameCount % 15 != 0)
                    return;
                for (int i = 0; i < 2; i++)
                    if (s_hands[i] == null)
                    {
                        var c = FindController(i == 1);
                        if (c != null)
                            s_hands[i] = Build(c, i == 1, true);
                    }
            }
        }

        static ControllerHint Build(Transform parent, bool right, bool replaceGeneric)
        {
            var prefab = Resources.Load<GameObject>(ModelFolder + (right ? "MetaQuestTouchPlus_Right" : "MetaQuestTouchPlus_Left"));
            var shader = Resources.Load<Shader>("StreetVoyager/Shaders/TouchController");
            if (prefab == null || shader == null)
                return null;
            if (replaceGeneric)
            {
                var xr = parent.GetComponent<XRBaseController>();
                if (xr != null)
                    xr.hideControllerModel = true;   // the generic XR model
            }
            var go = Instantiate(prefab, parent, false);
            go.name = right ? "Touch Plus right" : "Touch Plus left";
            go.transform.localPosition = Offset;
            go.transform.localRotation = Quaternion.Euler(Turn);
            foreach (var c in go.GetComponents<Component>())   // the bones are posed here (the build has no animation module)
                if (c != null && c.GetType().Name == "Animator")
                    Destroy(c);
            FitSize(go.transform);
            var hint = go.AddComponent<ControllerHint>();
            hint._right = right;
            hint.Setup(shader);
            return hint;
        }

        // Meta's file is in centimetres: its trigger and thumbstick bones sit 2.65 cm apart. The model is scaled until
        // they do in the scene, whatever unit the import assumed (a mesh's bounds are unreliable before it is drawn).
        const float TriggerToStick = 0.0265f;

        static void FitSize(Transform model)
        {
            Transform trigger = null, stick = null;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.EndsWith("trigger_front")) trigger = t;
                if (t.name.EndsWith("thumbstick")) stick = t;
            }
            if (trigger == null || stick == null)
                return;
            float d = Vector3.Distance(trigger.position, stick.position);
            float parent = model.parent != null ? model.parent.lossyScale.x : 1f;
            s_lastSize = d / parent / TriggerToStick;   // how many times too big it came in
            if (d > 1e-6f)
                model.localScale *= TriggerToStick * parent / d;
        }

        static float s_lastSize;

        void Setup(Shader shader)
        {
            var tex = Resources.Load<Texture2D>(ModelFolder + (_right ? "MetaQuestTouchPlus_Right" : "MetaQuestTouchPlus_Left") + "_BaseColor_AO_AlphaRoughness");
            _material = new Material(shader) { name = "Touch Plus", mainTexture = tex };
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.Contains("battery"))
                {
                    r.enabled = false;
                    continue;
                }
                r.sharedMaterial = _material;
                if (r is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                {
                    MarkParts(skin);
                    skin.updateWhenOffscreen = true;   // its bounds follow the bones (else it can be culled while in view)
                }
            }
            foreach (var p in _right ? Right : Left)
                AddBone(p);
            var stick = Find(transform, _right ? "right_b_thumbstick" : "left_b_thumbstick");
            if (stick != null)
            {
                var tilts = _right ? StickRight : StickLeft;
                var rest = Inverse(Fbx(StickRest));
                _bones.Add(new Bone
                {
                    Transform = stick, Part = Part.Stick, RestPos = stick.localPosition, RestRot = stick.localRotation,
                    N = rest * Fbx(tilts[0]), S = rest * Fbx(tilts[1]), W = rest * Fbx(tilts[2]), E = rest * Fbx(tilts[3]),
                });
            }
            string hand = _right ? "{RightHand}" : "{LeftHand}";
            _trigger = Action($"<XRController>{hand}/{{Trigger}}");
            _grip = Action($"<XRController>{hand}/{{Grip}}");
            _primary = Action($"<XRController>{hand}/{{PrimaryButton}}");
            _secondary = Action($"<XRController>{hand}/{{SecondaryButton}}");
            _menu = Action($"<XRController>{hand}/{{MenuButton}}");
            _stick = new InputAction("Stick", InputActionType.Value, $"<XRController>{hand}/{{Primary2DAxis}}", expectedControlType: "Vector2");
            _stick.Enable();
            _actions.Add(_stick);
        }

        InputAction Action(string binding)
        {
            var a = new InputAction(binding, InputActionType.Value, binding, expectedControlType: "Axis");
            a.Enable();
            _actions.Add(a);
            return a;
        }

        // each vertex's button (from the bone that moves it most) in its colour's red channel, for the shader
        void MarkParts(SkinnedMeshRenderer skin)
        {
            var mesh = Instantiate(skin.sharedMesh);
            var weights = mesh.boneWeights;
            var colors = new Color32[mesh.vertexCount];
            for (int v = 0; v < colors.Length; v++)
            {
                int part = -1;
                if (v < weights.Length && weights[v].boneIndex0 < skin.bones.Length && skin.bones[weights[v].boneIndex0] != null)
                    part = PartOf(skin.bones[weights[v].boneIndex0].name);
                colors[v] = new Color32((byte)((part + 1) * 30), 0, 0, 255);
            }
            mesh.colors32 = colors;
            skin.sharedMesh = mesh;
        }

        static int PartOf(string bone)
        {
            if (bone.Contains("trigger_front")) return (int)Part.Trigger;
            if (bone.Contains("trigger_grip")) return (int)Part.Grip;
            if (bone.EndsWith("button_a") || bone.EndsWith("button_x")) return (int)Part.Primary;
            if (bone.EndsWith("button_b") || bone.EndsWith("button_y")) return (int)Part.Secondary;
            if (bone.Contains("button_oculus")) return (int)Part.Menu;
            if (bone.Contains("thumbstick")) return (int)Part.Stick;
            return -1;
        }

        void AddBone(BonePose p)
        {
            var t = Find(transform, p.Bone);
            if (t == null)
                return;
            // the file's centimetres to this bone's parent units (Unity's import scales and mirrors x)
            float k = p.RestPos.magnitude > 1e-4f ? t.localPosition.magnitude / p.RestPos.magnitude : 0.01f;
            var d = p.PressedPos - p.RestPos;
            _bones.Add(new Bone
            {
                Transform = t, Part = (Part)PartOf(p.Bone), RestPos = t.localPosition, RestRot = t.localRotation,
                DeltaPos = new Vector3(-d.x, d.y, d.z) * k, DeltaRot = Inverse(Fbx(p.RestRot)) * Fbx(p.PressedRot),
            });
        }

        // an FBX rotation (degrees, X then Y then Z, right-handed) as Unity's import sees it (x mirrored)
        static Quaternion Fbx(Vector3 e)
        {
            var q = Quaternion.AngleAxis(e.z, Vector3.forward) * Quaternion.AngleAxis(e.y, Vector3.up) * Quaternion.AngleAxis(e.x, Vector3.right);
            return new Quaternion(q.x, -q.y, -q.z, q.w);
        }

        static Quaternion Inverse(Quaternion q) => Quaternion.Inverse(q);

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t;
            return null;
        }

        // ---------------------------------------------------------------- every frame

        void Update()
        {
            // only with a headset on: on a desktop (editor tests) the untracked controllers sit at the eye
            bool show = _testPress >= 0f || UnityEngine.XR.XRSettings.isDeviceActive;
            if (show != _shown)
            {
                _shown = show;
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                    r.enabled = show && !r.name.Contains("battery");
            }
            var wanted = s_wanted[_right ? 1 : 0];
            _material.SetFloat("_Highlight", wanted.HasValue ? (int)wanted.Value + 1 : 0);
            float dt = Time.unscaledDeltaTime * 20f;   // quick, but no snapping
            var stick = _testPress >= 0f ? new Vector2(0f, _testPress) : _stick.ReadValue<Vector2>();
            _stickValue = Vector2.MoveTowards(_stickValue, stick, dt);
            foreach (var b in _bones)
            {
                if (b.Part == Part.Stick)
                {
                    var y = Quaternion.Slerp(Quaternion.identity, _stickValue.y >= 0f ? b.N : b.S, Mathf.Abs(_stickValue.y));
                    var x = Quaternion.Slerp(Quaternion.identity, _stickValue.x >= 0f ? b.E : b.W, Mathf.Abs(_stickValue.x));
                    b.Transform.localRotation = b.RestRot * y * x;
                    continue;
                }
                float target = _testPress >= 0f ? _testPress : Value(b.Part);
                b.Value = Mathf.MoveTowards(b.Value, target, dt);
                b.Transform.localRotation = b.RestRot * Quaternion.Slerp(Quaternion.identity, b.DeltaRot, b.Value);
                b.Transform.localPosition = b.RestPos + b.DeltaPos * b.Value;
            }
        }

        float Value(Part part)
        {
            var a = part == Part.Trigger ? _trigger : part == Part.Grip ? _grip : part == Part.Primary ? _primary
                : part == Part.Secondary ? _secondary : _menu;
            return a != null ? Mathf.Clamp01(a.ReadValue<float>()) : 0f;
        }

        void OnDestroy()
        {
            foreach (var a in _actions)
                a.Dispose();
            if (_material != null)
                Destroy(_material);
        }

        // ---------------------------------------------------------------- tests

        // for tests (EditorBridge "controller-test right|left <part> <press 0..1>"): a model 30 cm in front of the
        // camera, that button glowing and every button held that far
        public static string TestForTest(string arg)
        {
            var a = arg.Split(' ');
            var cam = Camera.main;
            if (cam == null)
                return "no camera";
            if (a[0] == "help")   // the Controls card, pointing at a row (and a left + right model to see it light)
            {
                var card = FindObjectOfType<ControlsCard>();
                var said = card != null ? card.PointAtRowForTest(int.Parse(a[1])) : "no Controls card";
                return said + " | " + TestForTest("left") + " | " + TestForTest("right");
            }
            if (a[0] == "hands")   // the models on the real controllers
            {
                var sb = new System.Text.StringBuilder();
                foreach (var h in FindObjectsOfType<ControllerHint>())
                {
                    var rs = h.GetComponentsInChildren<Renderer>();
                    var bounds = rs.Length > 0 ? rs[0].bounds : default;
                    foreach (var r in rs) bounds.Encapsulate(r.bounds);
                    sb.Append($"{h.name} on {h.transform.parent?.name} (parent scale {h.transform.parent?.lossyScale.ToString("F3")}, own {h.transform.localScale.ToString("F4")}, lossy {h.transform.lossyScale.ToString("F4")}): at {cam.transform.InverseTransformPoint(bounds.center).ToString("F2")} from the camera, size {bounds.size.ToString("F2")}; ");
                }
                void Tree(Transform t, int depth)
                {
                    if (depth > 5 || t.GetComponent<ControllerHint>() != null)
                        return;
                    var comps = new System.Collections.Generic.List<string>();
                    foreach (var c in t.GetComponents<Component>())
                        if (c != null && !(c is Transform))
                            comps.Add(c.GetType().Name);
                    sb.Append($"\n{new string('.', depth * 2)}{t.name} [{string.Join(",", comps)}]");
                    foreach (Transform child in t)
                        Tree(child, depth + 1);
                }
                Tree(cam.transform.root, 0);
                return sb.ToString();
            }
            bool right = a[0] != "left";
            string holderName = right ? "Controller test right" : "Controller test left";
            var old = cam.transform.Find(holderName);
            if (old != null)
                Destroy(old.gameObject);
            var holder = new GameObject(holderName).transform;
            holder.SetParent(cam.transform, false);
            holder.localPosition = new Vector3(right ? 0.06f : -0.06f, -0.03f, 0.28f);
            holder.localRotation = Quaternion.LookRotation(new Vector3(0f, 0.85f, 0.3f), new Vector3(0f, 0.3f, -1f));   // its top face toward the camera, ring up
            var hint = Build(holder, right, false);
            if (hint == null)
                return "no controller models in the project (see the notes at the top of ControllerHint.cs)";
            if (a.Length > 1 && System.Enum.TryParse<Part>(a[1], true, out var part))
                Show(right, part);
            hint._testPress = a.Length > 2 ? float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : 0f;
            SkinnedMeshRenderer skin = null;
            foreach (var r in hint.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (!r.name.Contains("battery"))
                    skin = r;
            return $"{hint.name}: {hint._bones.Count} moving parts, skinned mesh {(skin != null ? skin.sharedMesh.vertexCount : 0)} vertices, imported at {s_lastSize:0.000}x real size, scale now {hint.transform.localScale.x:0.0000}, renderers {hint.GetComponentsInChildren<Renderer>().Length}"
                + (skin != null ? $", drawn at {cam.transform.InverseTransformPoint(skin.bounds.center).ToString("F3")} from the camera, size {skin.bounds.size.ToString("F3")}, enabled {skin.enabled}, layer {skin.gameObject.layer}, camera mask {cam.cullingMask}, near {cam.nearClipPlane}" : "");
        }
    }
}
