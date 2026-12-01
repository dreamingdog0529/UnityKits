#nullable enable
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    /// <summary>
    /// テスト用の InputActionAsset を JSON から組み立てる、生成コードの代わり。
    /// 持つ内容はテストが使う分だけに絞ってある。
    /// </summary>
    internal sealed class TestInputMaster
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
                }
              ],
              ""controlSchemes"": [
                { ""name"": ""Keyboard&Mouse"", ""bindingGroup"": ""Keyboard&Mouse"", ""devices"": [ { ""devicePath"": ""<Keyboard>"", ""isOptional"": false, ""isOR"": false }, { ""devicePath"": ""<Mouse>"", ""isOptional"": false, ""isOR"": false } ] },
                { ""name"": ""Gamepad"", ""bindingGroup"": ""Gamepad"", ""devices"": [ { ""devicePath"": ""<Gamepad>"", ""isOptional"": false, ""isOR"": false } ] }
              ]
            }
            ";

        public TestInputMaster()
        {
            Asset = InputActionAsset.FromJson(Json);
            Player = new PlayerActions(Asset.FindActionMap("Player"));
        }

        public InputActionAsset Asset { get; }

        public PlayerActions Player { get; }

        public readonly struct PlayerActions
        {
            private readonly InputActionMap _map;

            public PlayerActions(InputActionMap map) => _map = map;

            public InputAction Move => _map.FindAction("Move");
            public InputAction Jump => _map.FindAction("Jump");
            public InputAction Interact => _map.FindAction("Interact");
        }
    }
}
