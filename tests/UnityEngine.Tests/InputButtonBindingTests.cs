// Issue #171: Unity's GetButton/GetButtonDown/GetButtonUp are true when any of an InputManager entry's four
// bindings (positive, negative, alt positive, alt negative) is held. BOXGAME's Jump binds up and W as the
// negative and alt negative buttons (its tutorial says "To Jump: press the up key, W key"), so those must count.
using System;
using System.Collections.Generic;

namespace UnityEngine.Tests
{
    [Collection("ServicesStatic")]
    public class InputButtonBindingTests : IDisposable
    {
        public InputButtonBindingTests()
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
            public float MouseX { get { return 0f; } }
            public float MouseY { get { return 0f; } }
            public float MouseDeltaX { get { return 0f; } }
            public float MouseDeltaY { get { return 0f; } }
            public float ScrollDelta { get { return 0f; } }
            public string InputString { get { return string.Empty; } }
            public Touch[] Touches { get { return new Touch[0]; } }
            public Vector3 Acceleration { get { return default(Vector3); } }
            public bool IsKeyHeld(KeyCode key) { return Held.Contains(key); }
            public float JoystickAxis(int joystick, int axis) { return 0f; }
        }

        private static void Step(FakeSource src)
        {
            Input.SetSource(src);
            Time.BeginFrame(0.1f);
            Input.BeginFrame();
        }

        // BOXGAME's Jump entry as stored in the bundle: positive empty, negative w, alt positive joystick 0, alt negative up.
        private static InputAxisDefinition BoxgameJump()
        {
            return new InputAxisDefinition
            {
                name = "Jump", positiveButton = "", negativeButton = "w",
                altPositiveButton = "joystick button 0", altNegativeButton = "up",
                type = InputAxisType.KeyOrMouseButton, sensitivity = 1000f, gravity = 1000f, dead = 0.001f
            };
        }

        private static InputAxisDefinition NegativeOnlyJump()
        {
            return new InputAxisDefinition
            {
                name = "Jump", negativeButton = "w", type = InputAxisType.KeyOrMouseButton,
                sensitivity = 1000f, gravity = 1000f, dead = 0.001f
            };
        }

        private static InputAxisDefinition AltNegativeOnlyJump()
        {
            return new InputAxisDefinition
            {
                name = "Jump", altNegativeButton = "up", type = InputAxisType.KeyOrMouseButton,
                sensitivity = 1000f, gravity = 1000f, dead = 0.001f
            };
        }

        [Fact]
        public void NegativeOnlyBinding_GetButtonDownAndUpFollowHeldState()
        {
            Input.LoadAxes(new[] { NegativeOnlyJump() });
            var press = new FakeSource();
            press.Held.Add(KeyCode.W);
            Step(press);

            Assert.True(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonDown("Jump"));
            Assert.False(Input.GetButtonUp("Jump"));

            Step(new FakeSource());
            Assert.False(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonUp("Jump"));
        }

        [Fact]
        public void AltNegativeOnlyBinding_GetButtonDownAndUpFollowHeldState()
        {
            Input.LoadAxes(new[] { AltNegativeOnlyJump() });
            var press = new FakeSource();
            press.Held.Add(KeyCode.UpArrow);
            Step(press);

            Assert.True(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonDown("Jump"));
            Assert.False(Input.GetButtonUp("Jump"));

            Step(new FakeSource());
            Assert.False(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonUp("Jump"));
        }

        [Fact]
        public void BoxgameJump_UpArrowAndWEachReportButton()
        {
            Input.LoadAxes(new[] { BoxgameJump() });

            var up = new FakeSource();
            up.Held.Add(KeyCode.UpArrow);
            Step(up);
            Assert.True(Input.GetButton("Jump"));

            Step(new FakeSource());
            var w = new FakeSource();
            w.Held.Add(KeyCode.W);
            Step(w);
            Assert.True(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonDown("Jump"));
        }

        [Fact]
        public void BoxgameJump_SecondBindingWhileFirstHeld_IsNotANewPress()
        {
            // Up is held (Down fires), then W is also pressed while Up is still held: the button was already down.
            Input.LoadAxes(new[] { BoxgameJump() });
            var up = new FakeSource();
            up.Held.Add(KeyCode.UpArrow);
            Step(up);
            Assert.True(Input.GetButtonDown("Jump"));

            var both = new FakeSource();
            both.Held.Add(KeyCode.UpArrow);
            both.Held.Add(KeyCode.W);
            Step(both);
            Assert.True(Input.GetButton("Jump"));
            Assert.False(Input.GetButtonDown("Jump"));
            Assert.False(Input.GetButtonUp("Jump"));
        }

        [Fact]
        public void BoxgameJump_JoystickButtonStillReports()
        {
            Input.LoadAxes(new[] { BoxgameJump() });
            var src = new FakeSource();
            src.Held.Add(KeyCode.JoystickButton0);
            Step(src);
            Assert.True(Input.GetButton("Jump"));
            Assert.True(Input.GetButtonDown("Jump"));
        }

        [Fact]
        public void BoxgameJump_NoBindingHeld_IsFalse()
        {
            Input.LoadAxes(new[] { BoxgameJump() });
            var src = new FakeSource();
            src.Held.Add(KeyCode.Space); // not bound in BOXGAME's Jump
            Step(src);
            Assert.False(Input.GetButton("Jump"));
            Assert.False(Input.GetButtonDown("Jump"));
            Assert.False(Input.GetButtonUp("Jump"));
        }

        [Fact]
        public void NegativeBinding_DoesNotChangeAxisValueSemantics()
        {
            // The negative binding is still a negative contribution for GetAxis; only GetButton gained it.
            Input.LoadAxes(new[]
            {
                new InputAxisDefinition
                {
                    name = "Vertical", positiveButton = "up", negativeButton = "down",
                    type = InputAxisType.KeyOrMouseButton, axis = 0, sensitivity = 3f, gravity = 3f, dead = 0.001f
                }
            });
            var src = new FakeSource();
            src.Held.Add(KeyCode.DownArrow);
            Step(src);
            Assert.Equal(-1f, Input.GetAxisRaw("Vertical"));
            Assert.True(Input.GetButton("Vertical"));
        }
    }
}
