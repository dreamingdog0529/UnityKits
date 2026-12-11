using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    internal sealed class TestInputMaster : IDisposable
    {
        private const string Json =
            @"
            {
              ""name"": ""TestInput"",
              ""maps"": [
                {
                  ""name"": ""Player"",
                  ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e01"",
                  ""actions"": [
                    { ""name"": ""Move"", ""type"": ""Value"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e02"", ""expectedControlType"": ""Vector2"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""Jump"", ""type"": ""Button"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e03"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""Interact"", ""type"": ""Button"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e04"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": ""WASD"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e10"", ""path"": ""Dpad"", ""interactions"": """", ""processors"": """", ""groups"": """", ""action"": ""Move"", ""isComposite"": true, ""isPartOfComposite"": false },
                    { ""name"": ""up"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e11"", ""path"": ""<Keyboard>/w"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""down"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e12"", ""path"": ""<Keyboard>/s"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""left"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e13"", ""path"": ""<Keyboard>/a"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""right"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e14"", ""path"": ""<Keyboard>/d"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e15"", ""path"": ""<Keyboard>/space"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Jump"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e16"", ""path"": ""<Gamepad>/buttonSouth"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Jump"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e17"", ""path"": ""<Keyboard>/e"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Interact"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                },
                {
                  ""name"": ""UI"",
                  ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e20"",
                  ""actions"": [
                    { ""name"": ""Submit"", ""type"": ""Button"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e21"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""Cancel"", ""type"": ""Button"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e22"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e23"", ""path"": ""<Keyboard>/enter"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Submit"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e24"", ""path"": ""<Keyboard>/escape"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Cancel"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                },
                {
                  ""name"": ""Overlay"",
                  ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e30"",
                  ""actions"": [
                    { ""name"": ""ToggleDebug"", ""type"": ""Button"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e31"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e32"", ""path"": ""<Keyboard>/f1"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""ToggleDebug"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                },
                {
                  ""name"": ""Camera"",
                  ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e40"",
                  ""actions"": [
                    { ""name"": ""ResetView"", ""type"": ""Button"", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e41"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""3f6b8d0e-7a1c-4e2b-9c5d-1a2b3c4d5e42"", ""path"": ""<Keyboard>/r"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""ResetView"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                }
              ],
              ""controlSchemes"": [
                { ""name"": ""Keyboard&Mouse"", ""bindingGroup"": ""Keyboard&Mouse"", ""devices"": [ { ""devicePath"": ""<Keyboard>"", ""isOptional"": false, ""isOR"": false }, { ""devicePath"": ""<Mouse>"", ""isOptional"": false, ""isOR"": false } ] },
                { ""name"": ""Gamepad"", ""bindingGroup"": ""Gamepad"", ""devices"": [ { ""devicePath"": ""<Gamepad>"", ""isOptional"": false, ""isOR"": false } ] }
              ]
            }
            ";

        private const string SharedEscapeJson =
            @"
            {
              ""name"": ""SharedEscapeInput"",
              ""maps"": [
                {
                  ""name"": ""Player"",
                  ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e01"",
                  ""actions"": [
                    { ""name"": ""Pause"", ""type"": ""Button"", ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e02"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""Jump"", ""type"": ""Button"", ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e03"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e04"", ""path"": ""<Keyboard>/escape"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Pause"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e05"", ""path"": ""<Keyboard>/space"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Jump"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                },
                {
                  ""name"": ""UI"",
                  ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e10"",
                  ""actions"": [
                    { ""name"": ""Cancel"", ""type"": ""Button"", ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e11"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""7a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e12"", ""path"": ""<Keyboard>/escape"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Cancel"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                }
              ]
            }
            ";

        private const string ExtendedJson =
            @"
            {
              ""name"": ""ExtendedTestInput"",
              ""maps"": [
                {
                  ""name"": ""Player"",
                  ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e01"",
                  ""actions"": [
                    { ""name"": ""Move"", ""type"": ""Value"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e02"", ""expectedControlType"": ""Vector2"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""Look"", ""type"": ""Value"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e03"", ""expectedControlType"": ""Vector2"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""Jump"", ""type"": ""Button"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e04"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""Interact"", ""type"": ""Button"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e05"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""Aim"", ""type"": ""Button"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e06"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""LeftTrigger"", ""type"": ""Value"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e07"", ""expectedControlType"": ""Axis"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""RightTrigger"", ""type"": ""Value"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e08"", ""expectedControlType"": ""Axis"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""ZoomAxis"", ""type"": ""Value"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e09"", ""expectedControlType"": ""Axis"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""QuickSave"", ""type"": ""Button"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e0a"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": ""WASD"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e10"", ""path"": ""2DVector"", ""interactions"": """", ""processors"": """", ""groups"": """", ""action"": ""Move"", ""isComposite"": true, ""isPartOfComposite"": false },
                    { ""name"": ""up"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e11"", ""path"": ""<Keyboard>/w"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""down"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e12"", ""path"": ""<Keyboard>/s"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""left"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e13"", ""path"": ""<Keyboard>/a"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""right"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e14"", ""path"": ""<Keyboard>/d"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e15"", ""path"": ""<Gamepad>/leftStick"", ""interactions"": """", ""processors"": ""StickDeadzone(min=0,max=1)"", ""groups"": ""Gamepad"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e16"", ""path"": ""<Mouse>/delta"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Look"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e17"", ""path"": ""<Gamepad>/rightStick"", ""interactions"": """", ""processors"": ""StickDeadzone(min=0,max=1)"", ""groups"": ""Gamepad"", ""action"": ""Look"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e18"", ""path"": ""<Keyboard>/space"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Jump"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e19"", ""path"": ""<Gamepad>/buttonSouth"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Jump"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e1a"", ""path"": ""<Keyboard>/e"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Interact"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e1b"", ""path"": ""<Gamepad>/buttonWest"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Interact"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e1c"", ""path"": ""<Mouse>/rightButton"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Aim"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e1d"", ""path"": ""<Gamepad>/leftTrigger"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Aim"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e1e"", ""path"": ""<Gamepad>/leftTrigger"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""LeftTrigger"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e1f"", ""path"": ""<Gamepad>/rightTrigger"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""RightTrigger"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": ""1DAxis"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e20"", ""path"": ""1DAxis"", ""interactions"": """", ""processors"": """", ""groups"": """", ""action"": ""ZoomAxis"", ""isComposite"": true, ""isPartOfComposite"": false },
                    { ""name"": ""negative"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e21"", ""path"": ""<Keyboard>/q"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""ZoomAxis"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""positive"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e22"", ""path"": ""<Keyboard>/r"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""ZoomAxis"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""Chord"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e23"", ""path"": ""OneModifier"", ""interactions"": """", ""processors"": """", ""groups"": """", ""action"": ""QuickSave"", ""isComposite"": true, ""isPartOfComposite"": false },
                    { ""name"": ""modifier"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e24"", ""path"": ""<Keyboard>/leftCtrl"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""QuickSave"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""binding"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e25"", ""path"": ""<Keyboard>/s"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""QuickSave"", ""isComposite"": false, ""isPartOfComposite"": true }
                  ]
                },
                {
                  ""name"": ""UI"",
                  ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e30"",
                  ""actions"": [
                    { ""name"": ""Submit"", ""type"": ""Button"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e31"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false },
                    { ""name"": ""Cancel"", ""type"": ""Button"", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e32"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e33"", ""path"": ""<Keyboard>/enter"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Submit"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e34"", ""path"": ""<Gamepad>/buttonSouth"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Submit"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e35"", ""path"": ""<Keyboard>/escape"", ""interactions"": """", ""processors"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""Cancel"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""9a1c3f6b-8d0e-4e2b-9c5d-1a2b3c4d5e36"", ""path"": ""<Gamepad>/buttonEast"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Cancel"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                }
              ],
              ""controlSchemes"": [
                { ""name"": ""Keyboard&Mouse"", ""bindingGroup"": ""Keyboard&Mouse"", ""devices"": [ { ""devicePath"": ""<Keyboard>"", ""isOptional"": false, ""isOR"": false }, { ""devicePath"": ""<Mouse>"", ""isOptional"": false, ""isOR"": false } ] },
                { ""name"": ""Gamepad"", ""bindingGroup"": ""Gamepad"", ""devices"": [ { ""devicePath"": ""<Gamepad>"", ""isOptional"": false, ""isOR"": false } ] }
              ]
            }
            ";

        private bool _disposed;

        public TestInputMaster()
        {
            Asset = InputActionAsset.FromJson(Json);
            Player = new PlayerActions(Asset.FindActionMap("Player"));
            UI = new UIActions(Asset.FindActionMap("UI"));
            Overlay = new OverlayActions(Asset.FindActionMap("Overlay"));
            Camera = new CameraActions(Asset.FindActionMap("Camera"));
        }

        public static InputActionAsset CreateSharedEscapeAsset() => InputActionAsset.FromJson(SharedEscapeJson);

        public static InputActionAsset CreateExtendedAsset() => InputActionAsset.FromJson(ExtendedJson);

        public InputActionAsset Asset { get; }

        public PlayerActions Player { get; }

        public UIActions UI { get; }

        public OverlayActions Overlay { get; }

        public CameraActions Camera { get; }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (Asset != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(Asset);
                else
                    UnityEngine.Object.DestroyImmediate(Asset);
            }
        }

        public readonly struct PlayerActions
        {
            private readonly InputActionMap _map;

            public PlayerActions(InputActionMap map) => _map = map;

            public InputAction Move => _map.FindAction("Move");
            public InputAction Jump => _map.FindAction("Jump");
            public InputAction Interact => _map.FindAction("Interact");

            public static implicit operator InputActionMap(PlayerActions actions) => actions._map;
        }

        public readonly struct UIActions
        {
            private readonly InputActionMap _map;

            public UIActions(InputActionMap map) => _map = map;

            public InputAction Submit => _map.FindAction("Submit");
            public InputAction Cancel => _map.FindAction("Cancel");

            public static implicit operator InputActionMap(UIActions actions) => actions._map;
        }

        public readonly struct OverlayActions
        {
            private readonly InputActionMap _map;

            public OverlayActions(InputActionMap map) => _map = map;

            public InputAction ToggleDebug => _map.FindAction("ToggleDebug");

            public static implicit operator InputActionMap(OverlayActions actions) => actions._map;
        }

        public readonly struct CameraActions
        {
            private readonly InputActionMap _map;

            public CameraActions(InputActionMap map) => _map = map;

            public InputAction ResetView => _map.FindAction("ResetView");

            public static implicit operator InputActionMap(CameraActions actions) => actions._map;
        }
    }
}
