using System;
using UnityEngine;

namespace SnugSort
{
    /// <summary>A short line at the top of the screen, for when a sort moves nothing: otherwise it looks as if the mod did not react.</summary>
    internal static class Toast
    {
        private const float Seconds = 3f;
        private static ToastView? _view;
        private static float _until;
        internal static string Text { get; private set; } = "";

        internal static void Attach(ToastView view) { _view = view; view.useGUILayout = false; view.enabled = false; }
        internal static void Detach() { _view = null; Text = ""; }

        internal static void Show(string key)
        {
            if (_view == null || !(ModEntry.Messages?.Value ?? true)) return;
            Text = ModEntry.Text(key);
            _until = Time.unscaledTime + Seconds;
            _view.enabled = true;   // drawn only while there is something to say
        }

        internal static bool Expired => Time.unscaledTime >= _until;
    }

    public sealed class ToastView : MonoBehaviour
    {
        private GUIStyle? _style;

        private void OnGUI()
        {
            if (Toast.Expired) { enabled = false; return; }
            if (Event.current.type != EventType.Repaint) return;
            Color color = GUI.color;
            int depth = GUI.depth;
            try
            {
                float scale = Math.Max(1f, Screen.height / 1080f), pad = 12f * scale;
                _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
                _style.fontSize = (int)(18f * scale);
                _style.normal.textColor = new Color(0.92f, 0.95f, 0.96f, 1f);
                var content = new GUIContent(Toast.Text);
                float width = Math.Min(_style.CalcSize(content).x + 2f * pad + 2f, Math.Min(640f * scale, Screen.width - 20f));
                float height = _style.CalcHeight(content, width - 2f * pad) + pad;
                float left = (Screen.width - width) / 2f, top = 24f * scale, line = Math.Max(1f, scale);
                GUI.depth = -1000;
                GUI.color = new Color(0.25f, 0.70f, 0.68f, 1f);   // the turquoise of our menu rows
                GUI.DrawTexture(new Rect(left - line, top - line, width + 2f * line, height + 2f * line), Texture2D.whiteTexture);
                GUI.color = new Color(0.08f, 0.10f, 0.12f, 1f);
                GUI.DrawTexture(new Rect(left, top, width, height), Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(left + pad, top, width - 2f * pad, height), content, _style);
            }
            catch (Exception ex) { enabled = false; ModEntry.Log?.Error("The message could not be drawn: " + ex); }
            finally { GUI.color = color; GUI.depth = depth; }
        }
    }
}
