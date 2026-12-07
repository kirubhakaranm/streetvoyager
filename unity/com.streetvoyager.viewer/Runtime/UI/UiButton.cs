using System;
using UnityEngine;
using UnityEngine.UI;

namespace StreetVoyager.UI
{
    /// <summary>
    /// Button state and animation; UiPointer decides hover / press. Optional onScrub turns it into a slider:
    /// while pressed it reports the horizontal position under the ray (0 = left edge, 1 = right edge).
    /// </summary>
    public class UiButton : MonoBehaviour
    {
        public Image Background { get; set; }
        public Text Icon { get; set; }
        public Text Label { get; set; }
        public UiKit.Style Style { get; set; }
        public Action OnClick { get; set; }
        /// <summary>Makes the button a slider: while pressed it gets the position under the ray (0 left, 1 right).</summary>
        public Action<float> OnScrub { get; set; }
        public UiFeedback.Sound Sound { get; set; } = UiFeedback.Sound.Click;
        public bool Interactable { get; set; } = true;
        /// <summary>Shown as active (the current view, a toggle that is on).</summary>
        public bool Selected { get; set; }
        /// <summary>Under the ray (set by UiPointer).</summary>
        public bool Hover { get; set; }

        float _pressTime = -1f;

        public RectTransform Rect => (RectTransform)transform;

        public void Press()
        {
            _pressTime = Time.unscaledTime;
            OnClick?.Invoke();
        }

        public void SetIcon(string value)
        {
            if (Icon != null && Icon.text != value)
                Icon.text = value;
        }

        public void SetLabel(string value)
        {
            if (Label != null && Label.text != value)
                Label.text = value;
        }

        void Update()
        {
            var baseColor = Selected ? Theme.Accent : UiKit.ColorFor(Style);
            if (Selected && Style == UiKit.Style.Danger)
                baseColor = Theme.Danger;
            var c = !Interactable ? new Color(baseColor.r, baseColor.g, baseColor.b, baseColor.a * 0.35f)
                : Hover ? Color.Lerp(baseColor, Color.white, 0.25f)
                : baseColor;
            if (Style == UiKit.Style.Quiet && Hover && Interactable)
                c = Theme.HoverTint;
            Background.color = c;
            var textColor = Interactable ? Theme.Text : Theme.TextDisabled;
            if (Icon != null)
                Icon.color = textColor;
            if (Label != null)
                Label.color = textColor;

            // grow a little under the ray, dip briefly when pressed
            float pressed = _pressTime < 0f ? 0f : Mathf.Clamp01(1f - (Time.unscaledTime - _pressTime) / 0.15f);
            float target = (Hover && Interactable ? 1.06f : 1f) - 0.08f * pressed;
            float s = Mathf.Lerp(transform.localScale.x, target, 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime));
            transform.localScale = new Vector3(s, s, 1f);
        }

        void OnDisable()
        {
            Hover = false;
            transform.localScale = Vector3.one;
        }
    }
}
