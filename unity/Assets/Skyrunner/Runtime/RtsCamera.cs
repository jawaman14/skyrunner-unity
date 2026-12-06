using System.Collections.Generic;
using UnityEngine;

namespace Skyrunner.Client
{
    /// <summary>
    /// A strategy camera over the map: WASD or the arrow keys (or the screen edge) to pan, the wheel to zoom, Q and E to
    /// turn, the middle button to drag. Input comes through IMGUI events, so it works with either of Unity's input
    /// systems and stops while a text field has the keyboard.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class RtsCamera : MonoBehaviour
    {
        public Vector3 focus = Vector3.zero;
        public float distance = 140f;
        public float yaw = 0f;
        public float pitch = 58f;
        public float minDistance = 25f;
        public float maxDistance = 420f;
        public bool edgePan = false;

        private readonly HashSet<KeyCode> _held = new HashSet<KeyCode>();
        private Vector3? _glideTo;

        public void FocusOn(Vector3 p) => _glideTo = new Vector3(p.x, 0, p.z);

        private void OnGUI()
        {
            Event e = Event.current;
            bool typing = GUIUtility.keyboardControl != 0;
            switch (e.type)
            {
                case EventType.KeyDown when !typing && e.keyCode != KeyCode.None:
                    _held.Add(e.keyCode);
                    break;
                case EventType.KeyUp:
                    _held.Remove(e.keyCode);
                    break;
                case EventType.ScrollWheel:
                    distance = Mathf.Clamp(distance * (1f + e.delta.y * 0.06f), minDistance, maxDistance);
                    break;
                case EventType.MouseDrag when e.button == 2:
                    Pan(new Vector2(-e.delta.x, e.delta.y) * distance * 0.0025f);
                    break;
            }
            if (typing)
                _held.Clear();
        }

        private bool Held(KeyCode a, KeyCode b) => _held.Contains(a) || _held.Contains(b);

        private void Pan(Vector2 d)
        {
            Quaternion q = Quaternion.Euler(0, yaw, 0);
            focus += q * new Vector3(d.x, 0, d.y);
            _glideTo = null;
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            float speed = distance * 0.9f * dt;
            var move = Vector2.zero;
            if (Held(KeyCode.W, KeyCode.UpArrow)) move.y += 1;
            if (Held(KeyCode.S, KeyCode.DownArrow)) move.y -= 1;
            if (Held(KeyCode.D, KeyCode.RightArrow)) move.x += 1;
            if (Held(KeyCode.A, KeyCode.LeftArrow)) move.x -= 1;
            if (edgePan && Application.isFocused)
            {
                Vector3 m = Input.mousePosition;
                if (m.x < 4) move.x -= 1;
                if (m.x > Screen.width - 4) move.x += 1;
                if (m.y < 4) move.y -= 1;
                if (m.y > Screen.height - 4) move.y += 1;
            }
            if (move != Vector2.zero)
                Pan(move.normalized * speed);
            if (_held.Contains(KeyCode.Q)) yaw -= 90f * dt;
            if (_held.Contains(KeyCode.E)) yaw += 90f * dt;
            if (_held.Contains(KeyCode.Equals) || _held.Contains(KeyCode.KeypadPlus)) distance = Mathf.Max(minDistance, distance * (1f - dt));
            if (_held.Contains(KeyCode.Minus) || _held.Contains(KeyCode.KeypadMinus)) distance = Mathf.Min(maxDistance, distance * (1f + dt));
            if (_glideTo.HasValue)
            {
                focus = Vector3.Lerp(focus, _glideTo.Value, 1f - Mathf.Exp(-6f * dt));
                if ((focus - _glideTo.Value).sqrMagnitude < 0.01f)
                    _glideTo = null;
            }
            float half = 180f;
            focus.x = Mathf.Clamp(focus.x, -half, half);
            focus.z = Mathf.Clamp(focus.z, -half, half);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0);
            transform.position = focus - rot * Vector3.forward * distance;
            transform.rotation = rot;
        }
    }
}
