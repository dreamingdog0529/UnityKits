using System;
using System.Text.Json;
using UnityEngine;
using UnityKits.Debug;

namespace UnityKits.Movement.Debug
{
    public static class MovementDebugExtensions
    {
        public static IDisposable BindDebug(
            this CharacterMotor motor,
            DebugHub hub,
            string sectionName = "movement",
            string controlPrefix = "movement"
        )
        {
            if (motor == null)
                throw new ArgumentNullException(nameof(motor));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            return hub.Register(
                new MovementDebugSection(motor, sectionName),
                new DebugSlider(
                    $"{controlPrefix}.maxSpeed",
                    0.0,
                    30.0,
                    () => motor.Settings.Locomotion.MaxSpeed,
                    v => motor.Settings.Locomotion.MaxSpeed = (float)v,
                    step: 0.25,
                    label: "Max Speed",
                    isInteractable: () => motor != null
                ),
                new DebugSlider(
                    $"{controlPrefix}.acceleration",
                    0.0,
                    100.0,
                    () => motor.Settings.Locomotion.Acceleration,
                    v => motor.Settings.Locomotion.Acceleration = (float)v,
                    step: 1.0,
                    label: "Acceleration",
                    isInteractable: () => motor != null
                ),
                new DebugSlider(
                    $"{controlPrefix}.gravity",
                    -60.0,
                    0.0,
                    () => motor.Settings.Gravity,
                    v => motor.Settings.Gravity = (float)v,
                    step: 0.5,
                    label: "Gravity",
                    isInteractable: () => motor != null
                ),
                new DebugSlider(
                    $"{controlPrefix}.slopeLimitDegrees",
                    0.0,
                    89.0,
                    () => motor.Settings.SlopeLimitDegrees,
                    v => motor.Settings.SlopeLimitDegrees = (float)v,
                    step: 1.0,
                    label: "Slope Limit (deg)",
                    isInteractable: () => motor != null
                ),
                new DebugToggle(
                    $"{controlPrefix}.groundConstraint",
                    () => motor.GroundConstraintEnabled,
                    v => motor.GroundConstraintEnabled = v,
                    label: "Ground Constraint",
                    isInteractable: () => motor != null
                )
            );
        }

        private sealed class MovementDebugSection : IDebugSection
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
                if (_motor == null)
                {
                    return JsonSerializer.SerializeToElement(new { destroyed = true });
                }

                var pos = _motor.Position;
                var vel = _motor.Velocity;
                var kin = _motor.KinematicVelocity;
                var dyn = _motor.DynamicVelocity;
                var ground = _motor.Ground;
                var horizontalSpeed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        destroyed = false,
                        position = new
                        {
                            x = pos.x,
                            y = pos.y,
                            z = pos.z,
                        },
                        velocity = new
                        {
                            x = vel.x,
                            y = vel.y,
                            z = vel.z,
                        },
                        kinematicVelocity = new
                        {
                            x = kin.x,
                            y = kin.y,
                            z = kin.z,
                        },
                        dynamicVelocity = new
                        {
                            x = dyn.x,
                            y = dyn.y,
                            z = dyn.z,
                        },
                        speed = vel.magnitude,
                        horizontalSpeed,
                        isGrounded = _motor.IsGrounded,
                        wasGrounded = _motor.WasGrounded,
                        isCrouching = _motor.IsCrouching,
                        remainingJumps = _motor.RemainingJumps,
                        groundConstraintEnabled = _motor.GroundConstraintEnabled,
                        ground = new
                        {
                            found = ground.Found,
                            isWalkable = ground.IsWalkable,
                            slopeDegrees = ground.SlopeDegrees,
                            objectName = ground.GameObject != null ? ground.GameObject.name : null,
                            normal = new
                            {
                                x = ground.Normal.x,
                                y = ground.Normal.y,
                                z = ground.Normal.z,
                            },
                        },
                        settings = new
                        {
                            maxSpeed = _motor.Settings.Locomotion.MaxSpeed,
                            acceleration = _motor.Settings.Locomotion.Acceleration,
                            gravity = _motor.Settings.Gravity,
                            slopeLimitDegrees = _motor.Settings.SlopeLimitDegrees,
                        },
                    }
                );
            }
        }
    }
}
