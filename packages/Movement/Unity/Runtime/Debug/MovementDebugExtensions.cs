using System;
using System.IO;
using System.Text.Json;
using UnityEngine;
using UnityKits.Debug.Signals;

namespace UnityKits.Movement.Debug
{
    public static class MovementDebugExtensions
    {
        public static IDisposable BindDebug(
            this CharacterMotor motor,
            SignalHost host,
            string sectionName = "movement",
            string controlPrefix = "movement"
        )
        {
            if (motor == null)
                throw new ArgumentNullException(nameof(motor));
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            return host.Register(
                new MovementDebugSection(motor, sectionName),
                SignalNode.Slider(
                    $"{controlPrefix}.maxSpeed",
                    0.0,
                    30.0,
                    () => motor != null ? motor.Settings.Locomotion.MaxSpeed : 0.0,
                    v =>
                    {
                        if (motor != null)
                        {
                            motor.Settings.Locomotion.MaxSpeed = (float)v;
                        }
                    },
                    step: 0.25,
                    label: "Max Speed",
                    isEnabled: () => motor != null
                ),
                SignalNode.Slider(
                    $"{controlPrefix}.acceleration",
                    0.0,
                    100.0,
                    () => motor != null ? motor.Settings.Locomotion.Acceleration : 0.0,
                    v =>
                    {
                        if (motor != null)
                        {
                            motor.Settings.Locomotion.Acceleration = (float)v;
                        }
                    },
                    step: 1.0,
                    label: "Acceleration",
                    isEnabled: () => motor != null
                ),
                SignalNode.Slider(
                    $"{controlPrefix}.gravity",
                    -60.0,
                    0.0,
                    () => motor != null ? motor.Settings.Gravity : 0.0,
                    v =>
                    {
                        if (motor != null)
                        {
                            motor.Settings.Gravity = (float)v;
                        }
                    },
                    step: 0.5,
                    label: "Gravity",
                    isEnabled: () => motor != null
                ),
                SignalNode.Slider(
                    $"{controlPrefix}.slopeLimitDegrees",
                    0.0,
                    90.0,
                    () => motor != null ? motor.Settings.SlopeLimitDegrees : 0.0,
                    v =>
                    {
                        if (motor != null)
                        {
                            motor.Settings.SlopeLimitDegrees = (float)v;
                        }
                    },
                    step: 1.0,
                    label: "Slope Limit (deg)",
                    isEnabled: () => motor != null
                ),
                SignalNode.Toggle(
                    $"{controlPrefix}.groundConstraint",
                    () => motor != null && motor.GroundConstraintEnabled,
                    v =>
                    {
                        if (motor != null)
                        {
                            motor.GroundConstraintEnabled = v;
                        }
                    },
                    label: "Ground Constraint",
                    isEnabled: () => motor != null
                )
            );
        }

        private sealed class MovementDebugSection : ISignalSection
        {
            private readonly CharacterMotor _motor;

            public MovementDebugSection(CharacterMotor motor, string name)
            {
                _motor = motor;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    if (_motor == null)
                    {
                        writer.WriteStartObject();
                        writer.WriteBoolean("destroyed", true);
                        writer.WriteEndObject();
                    }
                    else
                    {
                        var pos = _motor.Position;
                        var vel = _motor.Velocity;
                        var kin = _motor.KinematicVelocity;
                        var dyn = _motor.DynamicVelocity;
                        var ground = _motor.Ground;
                        var horizontalSpeed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);

                        writer.WriteStartObject();
                        writer.WriteBoolean("destroyed", false);
                        WriteVector3(writer, "position", pos);
                        WriteVector3(writer, "velocity", vel);
                        WriteVector3(writer, "kinematicVelocity", kin);
                        WriteVector3(writer, "dynamicVelocity", dyn);
                        writer.WriteNumber("speed", vel.magnitude);
                        writer.WriteNumber("horizontalSpeed", horizontalSpeed);
                        writer.WriteBoolean("isGrounded", _motor.IsGrounded);
                        writer.WriteBoolean("wasGrounded", _motor.WasGrounded);
                        writer.WriteBoolean("isCrouching", _motor.IsCrouching);
                        writer.WriteNumber("remainingJumps", _motor.RemainingJumps);
                        writer.WriteBoolean("groundConstraintEnabled", _motor.GroundConstraintEnabled);

                        writer.WriteStartObject("ground");
                        writer.WriteBoolean("found", ground.Found);
                        writer.WriteBoolean("isWalkable", ground.IsWalkable);
                        writer.WriteNumber("slopeDegrees", ground.SlopeDegrees);
                        writer.WriteString("objectName", ground.GameObject != null ? ground.GameObject.name : null);
                        WriteVector3(writer, "normal", ground.Normal);
                        writer.WriteEndObject();

                        writer.WriteStartObject("settings");
                        writer.WriteNumber("maxSpeed", _motor.Settings.Locomotion.MaxSpeed);
                        writer.WriteNumber("acceleration", _motor.Settings.Locomotion.Acceleration);
                        writer.WriteNumber("gravity", _motor.Settings.Gravity);
                        writer.WriteNumber("slopeLimitDegrees", _motor.Settings.SlopeLimitDegrees);
                        writer.WriteEndObject();

                        writer.WriteEndObject();
                    }
                }

                stream.Position = 0;
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.Clone();
            }

            private static void WriteVector3(Utf8JsonWriter writer, string propertyName, Vector3 value)
            {
                writer.WriteStartObject(propertyName);
                writer.WriteNumber("x", value.x);
                writer.WriteNumber("y", value.y);
                writer.WriteNumber("z", value.z);
                writer.WriteEndObject();
            }
        }
    }
}
