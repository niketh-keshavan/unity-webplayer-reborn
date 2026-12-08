// UnityEngine shim: OnMouse* picking dispatcher driven by Camera.ScreenPointToRay + Physics.Raycast.
using UnityEngine.Internal;

namespace UnityEngine
{
    /// <summary>
    /// Per-frame dispatcher for Unity's OnMouse* MonoBehaviour callbacks
    /// (OnMouseEnter, OnMouseOver, OnMouseExit, OnMouseDown, OnMouseDrag, OnMouseUp, OnMouseUpAsButton).
    /// Call <see cref="Update"/> once per frame with the single camera that owns picking. Hover and
    /// press state is kept globally, so calling it once per camera in the same frame is not supported.
    /// </summary>
    internal static class MousePicking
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
        /// Picking uses <c>Physics.DefaultRaycastLayers &amp; camera.cullingMask</c>. A null, disabled,
        /// or inactive camera picks nothing.
        /// </summary>
        public static void Update(Camera camera, Vector3 mousePosition, bool mouseDown)
        {
            // Drop tracked colliders that were destroyed, disabled, or deactivated since the last frame.
            // Unity does not deliver OnMouse* messages to them, so their state is discarded silently.
            if (!IsLive(_hoveredCollider)) _hoveredCollider = null;
            if (!IsLive(_pressedCollider)) _pressedCollider = null;

            Collider hitCollider = null;
            if (IsCameraActive(camera))
            {
                int layerMask = Physics.DefaultRaycastLayers & camera.cullingMask;
                Ray ray = camera.ScreenPointToRay(mousePosition);
                RaycastHit hit = new RaycastHit();
                if (Physics.Raycast(ray, ref hit, float.PositiveInfinity, layerMask))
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

        private static bool IsCameraActive(Camera camera)
        {
            if (camera == null || !camera.enabled) return false;
            GameObject go = camera.gameObject;
            return go != null && go.activeInHierarchy;
        }

        // Unity "fake null": a destroyed collider compares equal to null.
        private static bool IsLive(Collider collider)
        {
            if (collider == null || !collider.enabled) return false;
            GameObject go = collider.gameObject;
            return go != null && go.activeInHierarchy;
        }

        private static void Dispatch(Collider collider, string methodName)
        {
            if (!IsLive(collider)) return;
            collider.gameObject.SendMessage(methodName, SendMessageOptions.DontRequireReceiver);
        }
    }
}
