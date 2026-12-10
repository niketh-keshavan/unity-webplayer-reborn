// UnityEngine shim: wheel collider and joint data types (documented Unity 4 API surface).
// The games bind these as value types with property accessors (get_/set_ member refs) except where noted.
namespace UnityEngine
{
    public struct WheelFrictionCurve
    {
        private float m_ExtremumSlip;
        private float m_ExtremumValue;
        private float m_AsymptoteSlip;
        private float m_AsymptoteValue;
        private float m_Stiffness;

        public float extremumSlip { get { return m_ExtremumSlip; } set { m_ExtremumSlip = value; } }
        public float extremumValue { get { return m_ExtremumValue; } set { m_ExtremumValue = value; } }
        public float asymptoteSlip { get { return m_AsymptoteSlip; } set { m_AsymptoteSlip = value; } }
        public float asymptoteValue { get { return m_AsymptoteValue; } set { m_AsymptoteValue = value; } }
        public float stiffness { get { return m_Stiffness; } set { m_Stiffness = value; } }
    }

    public struct WheelHit
    {
        private Vector3 m_Point;
        private Vector3 m_Normal;
        private Vector3 m_ForwardDir;
        private Vector3 m_SidewaysDir;
        private float m_Force;
        private float m_ForwardSlip;
        private float m_SidewaysSlip;
        private Collider m_Collider;

        public Vector3 point { get { return m_Point; } internal set { m_Point = value; } }
        public Vector3 normal { get { return m_Normal; } internal set { m_Normal = value; } }
        public Vector3 forwardDir { get { return m_ForwardDir; } internal set { m_ForwardDir = value; } }
        public Vector3 sidewaysDir { get { return m_SidewaysDir; } internal set { m_SidewaysDir = value; } }
        public float force { get { return m_Force; } internal set { m_Force = value; } }
        public float forwardSlip { get { return m_ForwardSlip; } internal set { m_ForwardSlip = value; } }
        public float sidewaysSlip { get { return m_SidewaysSlip; } internal set { m_SidewaysSlip = value; } }
        public Collider collider { get { return m_Collider; } internal set { m_Collider = value; } }
    }

    public struct JointLimits
    {
        private float m_Min;
        private float m_Max;
        private float m_MinBounce;
        private float m_MaxBounce;

        public float min { get { return m_Min; } set { m_Min = value; } }
        public float max { get { return m_Max; } set { m_Max = value; } }
        public float minBounce { get { return m_MinBounce; } set { m_MinBounce = value; } }
        public float maxBounce { get { return m_MaxBounce; } set { m_MaxBounce = value; } }
    }

    public partial struct SoftJointLimit
    {
        private float m_Limit;
        private float m_Bounciness;
        private float m_ContactDistance;

        public float limit { get { return m_Limit; } set { m_Limit = value; } }
        public float bounciness { get { return m_Bounciness; } set { m_Bounciness = value; } }
        public float contactDistance { get { return m_ContactDistance; } set { m_ContactDistance = value; } }
    }
}
