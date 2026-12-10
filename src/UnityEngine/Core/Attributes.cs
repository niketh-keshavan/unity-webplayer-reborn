using System;
using System.Collections.Generic;

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
    public sealed class AddComponentMenu : Attribute
    {
        public string componentMenu;
        public int componentOrder;

        public AddComponentMenu(string menuName)
        {
            componentMenu = menuName;
            componentOrder = 0;
        }

        public AddComponentMenu(string menuName, int order)
        {
            componentMenu = menuName;
            componentOrder = order;
        }
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
    public sealed class ExecuteInEditMode : Attribute
    {
        public ExecuteInEditMode() { }
    }

    [AttributeUsage(AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
    public sealed class HideInInspector : Attribute
    {
        public HideInInspector() { }
    }

    [AttributeUsage(AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
    public sealed class SerializeField : Attribute
    {
        public SerializeField() { }
    }

    /// <summary>Adding a component with this attribute also adds the listed component types when missing.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = true)]
    public sealed partial class RequireComponent : Attribute
    {
        private readonly Type[] m_Types;

        public RequireComponent(Type requiredComponent)
        {
            m_Types = new[] { requiredComponent };
        }

        public RequireComponent(Type requiredComponent, Type requiredComponent2)
        {
            m_Types = new[] { requiredComponent, requiredComponent2 };
        }

        public RequireComponent(Type requiredComponent, Type requiredComponent2, Type requiredComponent3)
        {
            m_Types = new[] { requiredComponent, requiredComponent2, requiredComponent3 };
        }

        internal Type[] RequiredTypes
        {
            get
            {
                var list = new List<Type>();
                foreach (Type t in m_Types)
                {
                    if (t != null && typeof(Component).IsAssignableFrom(t)) list.Add(t);
                }
                return list.ToArray();
            }
        }
    }
}
