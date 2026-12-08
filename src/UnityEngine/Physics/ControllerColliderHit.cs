// UnityEngine shim: ControllerColliderHit. Delivered as OnControllerColliderHit(ControllerColliderHit)
// by CharacterController.Move. Members are the ones the shipped games bind (api-audit).
namespace UnityEngine
{
    public partial class ControllerColliderHit
    {
        public CharacterController controller { get; internal set; }
        public Collider collider { get; internal set; }
        public Rigidbody rigidbody { get; internal set; }
        public GameObject gameObject { get; internal set; }
        public Transform transform { get; internal set; }
        public Vector3 point { get; internal set; }
        public Vector3 normal { get; internal set; }
        public Vector3 moveDirection { get; internal set; }
        public float moveLength { get; internal set; }
    }
}
