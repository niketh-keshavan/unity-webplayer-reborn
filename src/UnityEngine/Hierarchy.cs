// UnityEngine shim: pinned type hierarchy (Unity 4.x era).
// Every class is partial; members live in per-area files owned by different authors.
// Do NOT change bases here without updating all owners.

namespace UnityEngine
{
    public partial class Object { }
    public partial class Component : Object { }
    public partial class Behaviour : Component { }
    public partial class MonoBehaviour : Behaviour { }
    public partial class GameObject : Object { }
    public partial class Transform : Component { }
    public partial class ScriptableObject : Object { }
    public partial class Renderer : Component { }
    public partial class MeshRenderer : Renderer { }
    public partial class SkinnedMeshRenderer : Renderer { }
    public partial class LineRenderer : Renderer { }
    public partial class MeshFilter : Component { }
    public partial class Mesh : Object { }
    public partial class Material : Object { }
    public partial class Shader : Object { }
    public partial class Texture : Object { }
    public partial class Texture2D : Texture { }
    public partial class Cubemap : Texture { }
    public partial class RenderTexture : Texture { }
    public partial class MovieTexture : Texture { }
    public partial class Font : Object { }
    public partial class TextAsset : Object { }
    public partial class Camera : Behaviour { }
    public partial class Light : Behaviour { }
    public partial class GUIElement : Behaviour { }
    public partial class GUIText : GUIElement { }
    public partial class GUITexture : GUIElement { }
    public partial class TextMesh : Component { }
    public partial class GUILayer : Behaviour { }
    public partial class Skybox : Behaviour { }
    public partial class LightProbeGroup : Component { }
    public partial class ParticleEmitter : Component { }
    public partial class EllipsoidParticleEmitter : ParticleEmitter { }
    public partial class ParticleRenderer : Renderer { }
    public partial class ParticleSystem : Component { }
    public partial class Collider : Component { }
    public partial class BoxCollider : Collider { }
    public partial class SphereCollider : Collider { }
    public partial class CapsuleCollider : Collider { }
    public partial class MeshCollider : Collider { }
    public partial class CharacterController : Collider { }
    public partial class Rigidbody : Component { }
    public partial class Joint : Component { }
    public partial class SpringJoint : Joint { }
    public partial class PhysicMaterial : Object { }
    public partial class AudioClip : Object { }
    public partial class AudioSource : Behaviour { }
    public partial class AudioListener : Behaviour { }
    public partial class Animation : Behaviour { }
    public partial class Motion : Object { }
    public partial class AnimationClip : Motion { }
    public partial class TrackedReference { }
    public partial class AnimationState : TrackedReference { }
    public partial class Animator : Behaviour { }
    public partial class RuntimeAnimatorController : Object { }
    public partial class NavMeshAgent : Behaviour { }
    public partial class YieldInstruction { }
    public partial class Coroutine : YieldInstruction { }
    public partial class WaitForSeconds : YieldInstruction { }
    public partial class WaitForEndOfFrame : YieldInstruction { }
    public partial class WaitForFixedUpdate : YieldInstruction { }
    public partial class AsyncOperation : YieldInstruction { }
    public partial class GUISkin : ScriptableObject { }
    public partial class UnityException : System.Exception { }
    public partial class ParticleAnimator : Component { }
}
