using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Projectiles.Editor
{
    [CustomEditor(typeof(ProjectileAuthoring))]
    [CanEditMultipleObjects]
    public sealed class ProjectileAuthoringEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            if (serializedObject == null)
            {
                return root;
            }

            // プリセットバー
            var presetRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 6 } };

            presetRow.Add(CreatePresetButton("Bullet", ApplyBulletPreset));
            presetRow.Add(CreatePresetButton("Grenade", ApplyGrenadePreset));
            presetRow.Add(CreatePresetButton("Homing Missile", ApplyHomingMissilePreset));
            root.Add(presetRow);

            // Motion
            var motionFoldout = CreateFoldout("運動 (Motion)", true);
            AddProp(motionFoldout, nameof(ProjectileAuthoring.InitialSpeed));
            AddProp(motionFoldout, nameof(ProjectileAuthoring.Gravity));
            AddProp(motionFoldout, nameof(ProjectileAuthoring.Drag));
            AddProp(motionFoldout, nameof(ProjectileAuthoring.MaxSpeed));
            AddProp(motionFoldout, nameof(ProjectileAuthoring.OrientToVelocity));
            root.Add(motionFoldout);

            // Shape
            var shapeFoldout = CreateFoldout("形状 (Shape)", true);
            AddProp(shapeFoldout, nameof(ProjectileAuthoring.Radius));
            AddProp(shapeFoldout, nameof(ProjectileAuthoring.TargetRadius));
            AddProp(shapeFoldout, nameof(ProjectileAuthoring.RadiusGrowthRate));
            AddProp(shapeFoldout, nameof(ProjectileAuthoring.SyncTransformScale));
            root.Add(shapeFoldout);

            // Lifetime
            var lifetimeFoldout = CreateFoldout("寿命 (Lifetime)", true);
            AddProp(lifetimeFoldout, nameof(ProjectileAuthoring.MaxLifetime));
            AddProp(lifetimeFoldout, nameof(ProjectileAuthoring.MaxDistance));
            root.Add(lifetimeFoldout);

            // Collision
            var collisionFoldout = CreateFoldout("衝突応答 (Collision)", true);
            AddProp(collisionFoldout, nameof(ProjectileAuthoring.BelongsTo));
            AddProp(collisionFoldout, nameof(ProjectileAuthoring.CollidesWith));

            AddProp(collisionFoldout, nameof(ProjectileAuthoring.MaxBounces));
            var bounceGroup = new VisualElement();
            AddProp(bounceGroup, nameof(ProjectileAuthoring.Restitution));
            AddProp(bounceGroup, nameof(ProjectileAuthoring.BounceDamping));
            AddProp(bounceGroup, nameof(ProjectileAuthoring.BounceLayerMask));
            collisionFoldout.Add(bounceGroup);
            BindVisibility(bounceGroup, () =>
                serializedObject.FindProperty(nameof(ProjectileAuthoring.MaxBounces)).intValue > 0
            );

            AddProp(collisionFoldout, nameof(ProjectileAuthoring.MaxPierces));
            var pierceGroup = new VisualElement();
            AddProp(pierceGroup, nameof(ProjectileAuthoring.PierceSpeedRetention));
            AddProp(pierceGroup, nameof(ProjectileAuthoring.PierceLayerMask));
            collisionFoldout.Add(pierceGroup);
            BindVisibility(pierceGroup, () =>
                serializedObject.FindProperty(nameof(ProjectileAuthoring.MaxPierces)).intValue > 0
            );
            root.Add(collisionFoldout);

            // Meta
            var metaFoldout = CreateFoldout("メタ情報 (Meta)", false);
            AddProp(metaFoldout, nameof(ProjectileAuthoring.IgnoreOwnerDuration));
            AddProp(metaFoldout, nameof(ProjectileAuthoring.Faction));
            AddProp(metaFoldout, nameof(ProjectileAuthoring.PayloadId));
            root.Add(metaFoldout);

            // Homing
            var homingFoldout = CreateFoldout("追尾 (Homing)", false);
            AddProp(homingFoldout, nameof(ProjectileAuthoring.EnableHoming));
            var homingGroup = new VisualElement();
            AddProp(homingGroup, nameof(ProjectileAuthoring.TurnRateDegrees));
            AddProp(homingGroup, nameof(ProjectileAuthoring.HomingActivationDelay));
            AddProp(homingGroup, nameof(ProjectileAuthoring.MaxLockAngleDegrees));
            AddProp(homingGroup, nameof(ProjectileAuthoring.LoseTargetBehavior));
            homingFoldout.Add(homingGroup);
            BindVisibility(homingGroup, () =>
                serializedObject.FindProperty(nameof(ProjectileAuthoring.EnableHoming)).boolValue
            );
            root.Add(homingFoldout);

            // Detonation
            var detonationFoldout = CreateFoldout("起爆範囲 (Detonation)", false);
            AddProp(detonationFoldout, nameof(ProjectileAuthoring.EnableDetonation));
            var detonationGroup = new VisualElement();
            AddProp(detonationGroup, nameof(ProjectileAuthoring.DetonationTrigger));
            AddProp(detonationGroup, nameof(ProjectileAuthoring.DetonationRadius));
            AddProp(detonationGroup, nameof(ProjectileAuthoring.DetonationCollidesWith));
            AddProp(detonationGroup, nameof(ProjectileAuthoring.RequireLineOfSight));
            var losField = AddProp(detonationGroup, nameof(ProjectileAuthoring.LineOfSightCollidesWith));
            BindVisibility(losField, () =>
                serializedObject.FindProperty(nameof(ProjectileAuthoring.RequireLineOfSight)).boolValue
            );
            detonationFoldout.Add(detonationGroup);
            BindVisibility(detonationGroup, () =>
                serializedObject.FindProperty(nameof(ProjectileAuthoring.EnableDetonation)).boolValue
            );
            root.Add(detonationFoldout);

            return root;
        }

        private void OnSceneGUI()
        {
            var authoring = target as ProjectileAuthoring;
            if (authoring == null)
            {
                return;
            }

            var pos = authoring.transform.position;
            var forward = authoring.transform.forward;

            // 発射方向
            Handles.color = new Color(0.2f, 0.85f, 1f, 0.9f);
            Handles.DrawLine(pos, pos + forward * 1.5f);

            // 初期判定半径
            if (authoring.Radius > 1e-4f)
            {
                Handles.color = new Color(0.2f, 1f, 0.4f, 0.8f);
                Handles.DrawWireDisc(pos, authoring.transform.up, authoring.Radius);
                Handles.DrawWireDisc(pos, authoring.transform.right, authoring.Radius);
            }

            // 拡大目標半径
            if (authoring.RadiusGrowthRate > 0f && authoring.TargetRadius > authoring.Radius + 1e-4f)
            {
                Handles.color = new Color(0.2f, 1f, 0.4f, 0.35f);
                Handles.DrawWireDisc(pos, authoring.transform.up, authoring.TargetRadius);
            }

            // 起爆半径
            if (authoring.EnableDetonation && authoring.DetonationRadius > 1e-4f)
            {
                Handles.color = new Color(1f, 0.4f, 0.1f, 0.6f);
                Handles.DrawWireDisc(pos, Vector3.up, authoring.DetonationRadius);
                Handles.DrawWireDisc(pos, Vector3.right, authoring.DetonationRadius);
            }
        }

        private Button CreatePresetButton(string label, Action<ProjectileAuthoring> apply)
        {
            var button = new Button(() =>
            {
                Undo.RecordObjects(targets, $"Apply {label} Preset");
                foreach (var obj in targets)
                {
                    if (obj is ProjectileAuthoring authoring)
                    {
                        apply(authoring);
                        EditorUtility.SetDirty(authoring);
                    }
                }

                serializedObject.Update();
            })
            {
                text = label,
                style = { flexGrow = 1 },
            };
            return button;
        }

        private static void ApplyBulletPreset(ProjectileAuthoring a)
        {
            a.InitialSpeed = 80f;
            a.Gravity = Vector3.zero;
            a.Drag = 0f;
            a.MaxSpeed = 0f;
            a.OrientToVelocity = true;
            a.Radius = 0.05f;
            a.TargetRadius = 0.05f;
            a.RadiusGrowthRate = 0f;
            a.MaxLifetime = 3f;
            a.MaxBounces = 0;
            a.MaxPierces = 0;
            a.EnableHoming = false;
            a.EnableDetonation = false;
        }

        private static void ApplyGrenadePreset(ProjectileAuthoring a)
        {
            a.InitialSpeed = 16f;
            a.Gravity = new Vector3(0f, -9.81f, 0f);
            a.Drag = 0.05f;
            a.MaxSpeed = 0f;
            a.OrientToVelocity = false;
            a.Radius = 0.15f;
            a.TargetRadius = 0.15f;
            a.RadiusGrowthRate = 0f;
            a.MaxLifetime = 2.5f;
            a.MaxBounces = 6;
            a.Restitution = 0.45f;
            a.BounceDamping = 0.25f;
            a.BounceLayerMask = ~0u;
            a.MaxPierces = 0;
            a.EnableHoming = false;
            a.EnableDetonation = true;
            a.DetonationTrigger = DetonationTrigger.OnExpire;
            a.DetonationRadius = 5f;
            a.RequireLineOfSight = true;
        }

        private static void ApplyHomingMissilePreset(ProjectileAuthoring a)
        {
            a.InitialSpeed = 18f;
            a.Gravity = Vector3.zero;
            a.Drag = 0f;
            a.MaxSpeed = 32f;
            a.OrientToVelocity = true;
            a.Radius = 0.2f;
            a.TargetRadius = 0.2f;
            a.RadiusGrowthRate = 0f;
            a.MaxLifetime = 6f;
            a.MaxBounces = 0;
            a.MaxPierces = 0;
            a.EnableHoming = true;
            a.TurnRateDegrees = 180f;
            a.HomingActivationDelay = 0.15f;
            a.MaxLockAngleDegrees = 120f;
            a.LoseTargetBehavior = HomingLostBehavior.ContinueStraight;
            a.EnableDetonation = true;
            a.DetonationTrigger = DetonationTrigger.OnImpact;
            a.DetonationRadius = 3f;
            a.RequireLineOfSight = false;
        }

        private static Foldout CreateFoldout(string title, bool expanded)
        {
            return new Foldout { text = title, value = expanded };
        }

        private PropertyField AddProp(VisualElement parent, string propertyName)
        {
            var prop = serializedObject.FindProperty(propertyName);
            var field = new PropertyField(prop);
            field.BindProperty(prop);
            parent.Add(field);
            return field;
        }

        private void BindVisibility(VisualElement element, Func<bool> predicate)
        {
            void Update()
            {
                serializedObject.UpdateIfRequiredOrScript();
                element.style.display = predicate() ? DisplayStyle.Flex : DisplayStyle.None;
            }

            Update();
            element.TrackSerializedObjectValue(serializedObject, _ => Update());
        }
    }
}
