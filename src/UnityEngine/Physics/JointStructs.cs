// UnityEngine shim: data structs used by joint components (issue #181). Data only; the physics backend
// owns the joint simulation.

namespace UnityEngine
{
    /// <summary>Spring settings of a joint (HingeJoint.spring).</summary>
    public struct JointSpring
    {
        /// <summary>Spring force that pulls the joint toward targetPosition.</summary>
        public float spring;

        /// <summary>Damping applied to the spring's velocity.</summary>
        public float damper;

        /// <summary>Angle the spring pulls toward, in degrees.</summary>
        public float targetPosition;
    }

    /// <summary>Motor settings of a 2D hinge joint (HingeJoint2D.motor).</summary>
    public struct JointMotor2D
    {
        private float _motorSpeed;
        private float _maxMotorTorque;

        /// <summary>Target speed of the motor, in degrees per second.</summary>
        public float motorSpeed
        {
            get { return _motorSpeed; }
            set { _motorSpeed = value; }
        }

        /// <summary>Largest torque the motor may apply.</summary>
        public float maxMotorTorque
        {
            get { return _maxMotorTorque; }
            set { _maxMotorTorque = value; }
        }
    }
}
