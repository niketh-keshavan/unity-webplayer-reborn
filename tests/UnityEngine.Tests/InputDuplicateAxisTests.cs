// Issue #167: InputManager entries that share a name (Unity's stock "Horizontal" is a key axis plus a joystick
// axis; "Jump" is a key button plus a joystick button) must all be kept. Unity evaluates every entry with the name:
// GetAxis/GetAxisRaw return the largest-magnitude value, and GetButton* is true when any entry matches.
using System;
using System.Collections.Generic;

namespace UnityEngine.Tests
{
    [Collection("ServicesStatic")]
    public class InputDuplicateAxisTests : IDisposable
    {
        public InputDuplicateAxisTests()
        {
            Time.Reset();
            Input.SetSource(null);
            Input.ClearState();
        }

        public void Dispose()
        {
            Input.SetSource(null);
            Input.ClearState();
            Input.ResetAxesToDefaults();
        }

        private sealed class FakeSource : IInputSource
        {
            public readonly HashSet<KeyCode> Held = new HashSet<KeyCode>();
            public float Joy { get; set; }
            public float MouseX { get { return 0f; } }
            public float MouseY { get { return 0f; } }
            public float MouseDeltaX { get { return 0f; } }
            public float MouseDeltaY { get { return 0f; } }
            public float ScrollDelta { get { return 0f; } }
            public string InputString { get { return string.Empty; } }
            public Touch[] Touches { get { return new Touch[0]; } }
            public Vector3 Acceleration { get { return default(Vector3); } }
            public bool IsKeyHeld(KeyCode key) { return Held.Contains(key); }
            public float JoystickAxis(int joystick, int axis) { return Joy; }
        }

        private static InputAxisDefinition KeyHorizontal()
        {
            return new InputAxisDefinition
            {
                name = "Horizontal", positiveButton = "right", negativeButton = "left",
                altPositiveButton = "d", altNegativeButton = "a",
                type = InputAxisType.KeyOrMouseButton, axis = 1, sensitivity = 3f, gravity = 3f, dead = 0.001f
            };
        }

        private static InputAxisDefinition JoystickHorizontal()
        {
            return new InputAxisDefinition
            {
                name = "Horizontal", type = InputAxisType.JoystickAxis, axis = 1, joyNum = 0,
                sensitivity = 1f, gravity = 0f, dead = 0.001f
            };
        }

        private static InputAxisDefinition KeyJump()
        {
            return new InputAxisDefinition
            {
                name = "Jump", positiveButton = "space", type = InputAxisType.KeyOrMouseButton,
                sensitivity = 1000f, gravity = 1000f, dead = 0.001f
            };
        }

        private static InputAxisDefinition JoystickJump()
        {
            return new InputAxisDefinition
            {
                name = "Jump", positiveButton = "joystick button 0", type = InputAxisType.KeyOrMouseButton,
                sensitivity = 1000f, gravity = 1000f, dead = 0.001f
            };
        }

        private static void Load(bool joystickFirst, params InputAxisDefinition[] pair)
        {
            // pair is {key, joystick}; the order in the list is the only thing that changes.
            var list = joystickFirst
                ? new List<InputAxisDefinition> { pair[1], pair[0] }
                : new List<InputAxisDefinition> { pair[0], pair[1] };
            Input.LoadAxes(list);
        }

        private static void Step(FakeSource src)
        {
            Input.SetSource(src);
            Time.BeginFrame(0.1f);
            Input.BeginFrame();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateHorizontal_KeyHeld_IsPositive(bool joystickFirst)
        {
            Load(joystickFirst, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource();
            src.Held.Add(KeyCode.RightArrow);
            Step(src);

            Assert.Equal(1f, Input.GetAxisRaw("Horizontal"));
            Assert.True(Input.GetAxis("Horizontal") > 0f);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateHorizontal_KeyHeldLeft_IsNegative(bool joystickFirst)
        {
            Load(joystickFirst, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource();
            src.Held.Add(KeyCode.LeftArrow);
            Step(src);

            Assert.Equal(-1f, Input.GetAxisRaw("Horizontal"));
            Assert.True(Input.GetAxis("Horizontal") < 0f);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateHorizontal_JoystickLarger_JoystickWins(bool joystickFirst)
        {
            Load(joystickFirst, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource { Joy = 0.6f };
            Step(src);

            Assert.Equal(0.6f, Input.GetAxisRaw("Horizontal"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateHorizontal_KeyBeatsSmallerOppositeJoystick(bool joystickFirst)
        {
            // Largest magnitude wins, so the full key press (-1) beats a weaker joystick push the other way.
            Load(joystickFirst, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource { Joy = 0.4f };
            src.Held.Add(KeyCode.LeftArrow);
            Step(src);

            Assert.Equal(-1f, Input.GetAxisRaw("Horizontal"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateHorizontal_NeitherPressed_IsZero(bool joystickFirst)
        {
            Load(joystickFirst, KeyHorizontal(), JoystickHorizontal());
            Step(new FakeSource());

            Assert.Equal(0f, Input.GetAxisRaw("Horizontal"));
            Assert.Equal(0f, Input.GetAxis("Horizontal"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateHorizontal_KeySmoothingStillRampsWithJoystickEntry(bool joystickFirst)
        {
            // Smoothing belongs to the key entry: after 0.1s at sensitivity 3 the value is 0.3, not 1.
            Load(joystickFirst, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource();
            src.Held.Add(KeyCode.RightArrow);
            Step(src);

            Assert.True(Math.Abs(Input.GetAxis("Horizontal") - 0.3f) < 1e-5f);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateJump_KeyButton_IsTrueWhileHeldAndEdgesFire(bool joystickFirst)
        {
            Load(joystickFirst, KeyJump(), JoystickJump());
            var src = new FakeSource();
            src.Held.Add(KeyCode.Space);
            Step(src);

            Assert.True(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonDown("Jump"));
            Assert.False(Input.GetButtonUp("Jump"));

            Step(new FakeSource());
            Assert.False(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonUp("Jump"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateJump_JoystickButton_IsTrueWhenOnlyJoystickEntryMatches(bool joystickFirst)
        {
            Load(joystickFirst, KeyJump(), JoystickJump());
            var src = new FakeSource();
            src.Held.Add(KeyCode.JoystickButton0);
            Step(src);

            Assert.True(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonDown("Jump"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateJump_NeitherHeld_IsFalse(bool joystickFirst)
        {
            Load(joystickFirst, KeyJump(), JoystickJump());
            Step(new FakeSource());

            Assert.False(Input.GetButton("Jump"));
            Assert.False(Input.GetButtonDown("Jump"));
            Assert.False(Input.GetButtonUp("Jump"));
        }

        [Fact]
        public void DuplicateAxes_ClearStateZeroesEveryEntry()
        {
            Load(false, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource { Joy = 0.6f };
            src.Held.Add(KeyCode.RightArrow);
            Step(src);
            Assert.True(Input.GetAxis("Horizontal") > 0f);

            Input.ClearState();

            Assert.Equal(0f, Input.GetAxisRaw("Horizontal"));
            Assert.Equal(0f, Input.GetAxis("Horizontal"));
        }

        [Fact]
        public void DuplicateAxes_ResetToDefaultsKeepsKeyAndJoystickHorizontal()
        {
            Input.ResetAxesToDefaults();
            var src = new FakeSource();
            src.Held.Add(KeyCode.RightArrow);
            Step(src);

            Assert.Equal(1f, Input.GetAxisRaw("Horizontal"));
        }

        [Fact]
        public void DuplicateAxes_OtherNamesUnaffected()
        {
            Load(false, KeyHorizontal(), JoystickHorizontal());
            var src = new FakeSource();
            src.Held.Add(KeyCode.RightArrow);
            Step(src);

            // "Vertical" is not in this table at all: still 0 and still warns, not a crash.
            Assert.Equal(0f, Input.GetAxisRaw("Vertical"));
        }
    }
}
