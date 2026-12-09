using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace UnityKits.Health.Editor
{
    [CustomEditor(typeof(HealthAuthoring))]
    [CanEditMultipleObjects]
    public sealed class HealthAuthoringInspector : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            if (serializedObject == null)
            {
                return root;
            }

            var healthFoldout = new Foldout { text = "体力 (Health)", value = true };
            AddProperty(healthFoldout, nameof(HealthAuthoring.MaxHealth));
            var useCustomProp = serializedObject.FindProperty(nameof(HealthAuthoring.UseCustomInitialHealth));
            AddProperty(healthFoldout, nameof(HealthAuthoring.UseCustomInitialHealth));

            var initialHealthField = AddProperty(healthFoldout, nameof(HealthAuthoring.InitialHealth));
            void UpdateInitialVisibility()
            {
                if (useCustomProp != null)
                {
                    initialHealthField.style.display = useCustomProp.boolValue ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }

            UpdateInitialVisibility();
            root.TrackSerializedObjectValue(serializedObject, _ => UpdateInitialVisibility());
            AddProperty(healthFoldout, nameof(HealthAuthoring.AllowOverheal));
            root.Add(healthFoldout);

            var shieldFoldout = new Foldout { text = "シールド (Shield)", value = true };
            AddProperty(shieldFoldout, nameof(HealthAuthoring.MaxShield));
            AddProperty(shieldFoldout, nameof(HealthAuthoring.InitialShield));
            root.Add(shieldFoldout);

            var invulnerabilityFoldout = new Foldout { text = "無敵 (Invulnerability)", value = true };
            AddProperty(invulnerabilityFoldout, nameof(HealthAuthoring.StartInvulnerable));
            AddProperty(invulnerabilityFoldout, nameof(HealthAuthoring.InitialInvulnerabilityDuration));
            AddProperty(invulnerabilityFoldout, nameof(HealthAuthoring.HitInvulnerabilityDuration));
            root.Add(invulnerabilityFoldout);

            var policyFoldout = new Foldout { text = "ポリシー (Policy)", value = false };
            AddProperty(policyFoldout, nameof(HealthAuthoring.DefaultMaxChangePolicy));
            AddProperty(policyFoldout, nameof(HealthAuthoring.MinEffectiveDelta));
            root.Add(policyFoldout);

            return root;
        }

        private PropertyField AddProperty(VisualElement parent, string propertyName)
        {
            var prop = serializedObject.FindProperty(propertyName);
            var field = new PropertyField(prop);
            field.Bind(serializedObject);
            parent.Add(field);
            return field;
        }
    }
}
