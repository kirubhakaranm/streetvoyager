using System.Collections;
using UnityEngine;
using StreetVoyager.UI;

namespace StreetVoyager.Views
{
    /// <summary>
    /// What the viewer sees while the view changes: a short fade to black in front of the eyes, and the name of
    /// the new view floating ahead for a moment.
    /// </summary>
    public class ViewOverlay
    {
        const float FadeSeconds = 0.2f;
        const float LabelSeconds = 2f;
        const int FadeRenderQueue = 5000;   // over everything, including the menus
        static readonly Vector3 FadeOffset = new Vector3(0f, 0f, 0.12f);
        static readonly Vector3 LabelOffset = new Vector3(0f, 0.12f, 1f);

        readonly Material _fade;
        readonly TextMesh _label;
        float _labelUntil;

        public ViewOverlay(Transform head, int layer)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(quad.GetComponent<Collider>());
            quad.name = "ViewFade";
            quad.layer = layer;
            quad.transform.SetParent(head, false);
            quad.transform.localPosition = FadeOffset;
            quad.transform.localScale = Vector3.one * 2f;
            _fade = new Material(Shader.Find("Sprites/Default")) { renderQueue = FadeRenderQueue, color = Color.clear };
            quad.GetComponent<Renderer>().material = _fade;

            var go = new GameObject("ViewLabel") { layer = layer };
            go.transform.SetParent(head, false);
            go.transform.localPosition = LabelOffset;
            _label = go.AddComponent<TextMesh>();
            _label.fontSize = 48;
            _label.characterSize = 0.006f;
            _label.anchor = TextAnchor.MiddleCenter;
            _label.alignment = TextAlignment.Center;
            _label.color = Theme.Teal;
            _label.font = UiKit.TextFont;
            go.GetComponent<MeshRenderer>().material = _label.font.material;
            go.SetActive(false);
        }

        /// <summary>Fades from one black level to another (0 clear, 1 black).</summary>
        public IEnumerator Fade(float from, float to)
        {
            for (float t = 0f; t < FadeSeconds; t += Time.unscaledDeltaTime)
            {
                _fade.color = new Color(0f, 0f, 0f, Mathf.Lerp(from, to, t / FadeSeconds));
                yield return null;
            }
            _fade.color = new Color(0f, 0f, 0f, to);
        }

        public void ShowLabel(string text)
        {
            _label.text = text;
            _label.gameObject.SetActive(true);
            _labelUntil = Time.time + LabelSeconds;
        }

        /// <summary>Call every frame: hides the label when its time is up.</summary>
        public void Tick()
        {
            if (_label.gameObject.activeSelf && Time.time > _labelUntil)
                _label.gameObject.SetActive(false);
        }
    }
}
