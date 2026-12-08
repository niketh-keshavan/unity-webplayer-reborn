// UnityEngine shim: interfaces games implement and the shim invokes.

namespace UnityEngine
{
    /// <summary>
    /// Implemented by classes that want a callback around serialization. The shim has no serializer of its own;
    /// the interface exists so games that implement it load and bind.
    /// </summary>
    public interface ISerializationCallbackReceiver
    {
        void OnBeforeSerialize();
        void OnAfterDeserialize();
    }
}
