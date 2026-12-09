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
                name = "Horizontal", type = InputAxisType.JoystickAxis, axis = 0, joyNum = 0,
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

        // BOXGAME's third Vertical: up/down with axis 4 and no snap, next to the key and joystick entries.
        private static InputAxisDefinition ThirdVertical()
        {
            return new InputAxisDefinition
            {
                name = "Vertical", positiveButton = "up", negativeButton = "down",
                type = InputAxisType.KeyOrMouseButton, axis = 4, sensitivity = 3f, gravity = 3f, dead = 0.001f
            };
        }

        private static InputAxisDefinition KeyVertical()
        {
            return new InputAxisDefinition
            {
                name = "Vertical", positiveButton = "up", negativeButton = "down",
                altPositiveButton = "w", altNegativeButton = "s",
                type = InputAxisType.KeyOrMouseButton, axis = 0, snap = true, sensitivity = 3f, gravity = 3f, dead = 0.001f
            };
        }

        private static InputAxisDefinition JoystickVertical()
        {
            return new InputAxisDefinition
            {
                name = "Vertical", type = InputAxisType.JoystickAxis, axis = 1, invert = true, joyNum = 0,
                sensitivity = 1f, gravity = 0f, dead = 0.19f
            };
        }

        // All six orders of the three Vertical entries (key, third key entry, joystick).
        public static IEnumerable<object[]> ThreeEntryOrders()
        {
            int[][] perms = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };
            foreach (int[] p in perms) yield return new object[] { p[0], p[1], p[2] };
        }

        [Theory]
        [MemberData(nameof(ThreeEntryOrders))]
        public void ThreeVerticalEntries_UpHeld_IsPositiveInEveryOrder(int first, int second, int third)
        {
            InputAxisDefinition[] all = { KeyVertical(), ThirdVertical(), JoystickVertical() };
            Input.LoadAxes(new[] { all[first], all[second], all[third] });

            var src = new FakeSource();
            src.Held.Add(KeyCode.UpArrow);
            Step(src);
            Assert.Equal(1f, Input.GetAxisRaw("Vertical"));
        }

        [Fact]
        public void ThreeVerticalEntries_KeyWsHeld_UsesKeyEntry()
        {
            Input.LoadAxes(new[] { KeyVertical(), ThirdVertical(), JoystickVertical() });
            var src = new FakeSource();
            src.Held.Add(KeyCode.S);
            Step(src);

            Assert.Equal(-1f, Input.GetAxisRaw("Vertical"));
        }

        [Fact]
        public void ThreeVerticalEntries_JoystickWinsOnlyWhenLargerThanKeys()
        {
            Input.LoadAxes(new[] { ThirdVertical(), JoystickVertical(), KeyVertical() });
            // Joystick Y is inverted: a pushed-up stick (raw -0.8 on axis 1) reads +0.8 on Vertical.
            var src = new FakeSource { Joy = -0.8f };
            Step(src);

            Assert.Equal(0.8f, Input.GetAxisRaw("Vertical"));
        }

        [Fact]
        public void ThreeVerticalEntries_SnapIsPerEntry()
        {
            // Up for one frame (dt 0.1, sensitivity 3): both key-type entries reach +0.3 smoothed.
            // Then Down: the snap entry (KeyVertical) resets to 0 and steps to -0.3; the no-snap third entry
            // steps from +0.3 toward -1 and reaches 0.0. The largest magnitude is the snapped -0.3.
            Input.LoadAxes(new[] { KeyVertical(), ThirdVertical(), JoystickVertical() });
            var up = new FakeSource();
            up.Held.Add(KeyCode.UpArrow);
            Step(up);
            Assert.True(Math.Abs(Input.GetAxis("Vertical") - 0.3f) < 1e-5f);

            var down = new FakeSource();
            down.Held.Add(KeyCode.DownArrow);
            Step(down);
            Assert.True(Math.Abs(Input.GetAxis("Vertical") - (-0.3f)) < 1e-5f);
            Assert.Equal(-1f, Input.GetAxisRaw("Vertical"));
        }

        [Fact]
        public void DuplicateButton_ASeHeldThenBPressed_GetButtonDownIsFalse()
        {
            // Jump bound to Space (entry A) and to joystick button 0 (entry B). A is held; B goes down.
            Load(false, KeyJump(), JoystickJump());
            var frame1 = new FakeSource();
            frame1.Held.Add(KeyCode.Space);
            Step(frame1);
            Assert.True(Input.GetButtonDown("Jump"));

            var frame2 = new FakeSource();
            frame2.Held.Add(KeyCode.Space);
            frame2.Held.Add(KeyCode.JoystickButton0);
            Step(frame2);
            Assert.True(Input.GetButton("Jump"));
            Assert.False(Input.GetButtonDown("Jump")); // the button was already held: no new press
            Assert.False(Input.GetButtonUp("Jump"));

            var frame3 = new FakeSource();
            frame3.Held.Add(KeyCode.JoystickButton0);
            Step(frame3);
            Assert.True(Input.GetButton("Jump")); // B still holds the button
            Assert.False(Input.GetButtonUp("Jump"));
            Assert.False(Input.GetButtonDown("Jump"));

            Step(new FakeSource());
            Assert.False(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonUp("Jump"));
        }

        [Fact]
        public void DuplicateButton_BothBindingsReleasedThenOneRepressed_GetButtonDownIsTrue()
        {
            Load(false, KeyJump(), JoystickJump());
            var press = new FakeSource();
            press.Held.Add(KeyCode.Space);
            press.Held.Add(KeyCode.JoystickButton0);
            Step(press);
            Assert.True(Input.GetButtonDown("Jump"));

            Step(new FakeSource());
            Assert.True(Input.GetButtonUp("Jump"));

            var again = new FakeSource();
            again.Held.Add(KeyCode.JoystickButton0);
            Step(again);
            Assert.True(Input.GetButtonDown("Jump"));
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
