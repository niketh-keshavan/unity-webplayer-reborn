// UnityEngine shim: OnMouse* picking dispatcher driven by Camera.ScreenPointToRay + Physics.Raycast.
using UnityEngine.Internal;

namespace UnityEngine
{
    /// <summary>
    /// Per-frame dispatcher for Unity's OnMouse* MonoBehaviour callbacks
    /// (OnMouseEnter, OnMouseOver, OnMouseExit, OnMouseDown, OnMouseDrag, OnMouseUp, OnMouseUpAsButton).
    /// </summary>
    public static class MousePicking
    {
        private static Collider _hoveredCollider;
        private static Collider _pressedCollider;
        private static bool _wasMouseDown;

        /// <summary>Resets tracked hover and press state (useful between scenes or unit tests).</summary>
        public static void Reset()
        {
            _hoveredCollider = null;
            _pressedCollider = null;
            _wasMouseDown = false;
        }

        /// <summary>
        /// Evaluates mouse picking for the current frame using <paramref name="camera"/>,
        /// <paramref name="mousePosition"/> (screen coordinates), and <paramref name="mouseDown"/>,
        /// dispatching OnMouse* messages to the hit GameObject's MonoBehaviours.
        /// </summary>
        public static void Update(Camera camera, Vector3 mousePosition, bool mouseDown)
        {
            Collider hitCollider = null;
            if (camera != null)
            {
                Ray ray = camera.ScreenPointToRay(mousePosition);
                RaycastHit hit = new RaycastHit();
                if (Physics.Raycast(ray, ref hit))
                {
                    hitCollider = hit.collider;
                }
            }

            if (_hoveredCollider != null && _hoveredCollider != hitCollider)
            {
                Dispatch(_hoveredCollider, "OnMouseExit");
            }

            if (hitCollider != null && hitCollider != _hoveredCollider)
            {
                Dispatch(hitCollider, "OnMouseEnter");
            }

            if (hitCollider != null)
            {
                Dispatch(hitCollider, "OnMouseOver");
            }

            if (!_wasMouseDown && mouseDown)
            {
                if (hitCollider != null)
                {
                    _pressedCollider = hitCollider;
                    Dispatch(_pressedCollider, "OnMouseDown");
                }
            }
            else if (mouseDown && _pressedCollider != null)
            {
                Dispatch(_pressedCollider, "OnMouseDrag");
            }
            else if (_wasMouseDown && !mouseDown)
            {
                if (_pressedCollider != null)
                {
                    Dispatch(_pressedCollider, "OnMouseUp");
                    if (hitCollider == _pressedCollider)
                    {
                        Dispatch(_pressedCollider, "OnMouseUpAsButton");
                    }
                    _pressedCollider = null;
                }
            }

            _hoveredCollider = hitCollider;
            _wasMouseDown = mouseDown;
        }

        private static void Dispatch(Collider collider, string methodName)
        {
            GameObject go = collider.gameObject;
            if (go == null || !go.activeInHierarchy) return;
            go.SendMessage(methodName, SendMessageOptions.DontRequireReceiver);
        }
    }
}
