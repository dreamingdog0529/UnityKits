using System;
using UnityEditor;
using UnityEngine;
using UnityKits.Destruction;
using UnityKits.Destruction.Editor;
using UnityKits.Sandbox.DestructionDemo;

namespace UnityKits.Sandbox.DestructionDemo.Editor
{
    public static class VoronoiFractureGenerator
    {
        public const string DefaultSourceModelPath =
            "Assets/ThirdParty/Kenney/CityKitCommercial/Models/FBX format/building-a.fbx";
        public const string DefaultColormapTexturePath =
            "Assets/ThirdParty/Kenney/CityKitCommercial/Models/FBX format/Textures/colormap.png";
        public const string DefaultOutputDirectory = "Assets/Demo/Destruction/Generated";
        public const string DefaultAssetPath = DefaultOutputDirectory + "/VoronoiBuildingA.asset";
        public const string DefaultMaterialPath = DefaultOutputDirectory + "/BuildingA_Exterior.mat";

        private const string BaseMapProperty = "_BaseMap";
        private const string MainTexProperty = "_MainTex";
        private const float DemoUniformScale = 3f;
        private const int DemoPlaneSlicingPieceCount = 16;
        private const int DemoSplinterPieceCount = 20;
        private const int DemoNoiseCutterPieceCount = 12;

        // Kenney CityKitCommercial colormap.png のコンクリートグレー領域の UV 座標
        private static readonly Vector2 _demoInteriorCapUv = new Vector2(0.4385f, 0.0166f);
        private static readonly Vector3 _demoRadialCenterNormalized = new Vector3(0.5f, 0.55f, 0.5f);

        public static readonly FractureMethodKind[] AllDemoMethods =
        {
            FractureMethodKind.Voronoi,
            FractureMethodKind.PlaneSlicing,
            FractureMethodKind.Radial,
            FractureMethodKind.BrickGrid,
            FractureMethodKind.Splinter,
            FractureMethodKind.NoiseCutter,
        };

        public static string GetDefaultAssetPath(FractureMethodKind method)
        {
            return method switch
            {
                FractureMethodKind.Voronoi => DefaultAssetPath,
                FractureMethodKind.PlaneSlicing => DefaultOutputDirectory + "/PlaneSlicingBuildingA.asset",
                FractureMethodKind.Radial => DefaultOutputDirectory + "/RadialBuildingA.asset",
                FractureMethodKind.BrickGrid => DefaultOutputDirectory + "/BrickGridBuildingA.asset",
                FractureMethodKind.Splinter => DefaultOutputDirectory + "/SplinterBuildingA.asset",
                FractureMethodKind.NoiseCutter => DefaultOutputDirectory + "/NoiseCutterBuildingA.asset",
                _ => DefaultAssetPath,
            };
        }

        [MenuItem("UnityKits.Destruction/Voronoi Demo/Regenerate Building-A Fragments")]
        public static void RegenerateDefaultBuildingAssetMenu()
        {
            var asset = GenerateOrLoadDefaultAsset();
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        [MenuItem("UnityKits.Destruction/Voronoi Demo/Regenerate All Fracture Method Assets")]
        public static void RegenerateAllMethodAssetsMenu()
        {
            var assets = GenerateOrLoadAllMethodAssets();
            if (assets.Length > 0)
            {
                Selection.activeObject = assets[0];
                EditorGUIUtility.PingObject(assets[0]);
            }
        }

        public static void GenerateDefaultBuildingAssetBatch()
        {
            try
            {
                GenerateOrLoadAllMethodAssets();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[VoronoiFractureGenerator] All Building-A fracture method assets generated.");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
        }

        public static FracturedMeshAsset GenerateOrLoadDefaultAsset()
        {
            return GenerateOrLoadMethodAsset(FractureMethodKind.Voronoi);
        }

        public static FracturedMeshAsset[] GenerateOrLoadAllMethodAssets()
        {
            var assets = new FracturedMeshAsset[AllDemoMethods.Length];
            for (var i = 0; i < AllDemoMethods.Length; i++)
            {
                assets[i] = GenerateOrLoadMethodAsset(AllDemoMethods[i]);
            }

            return assets;
        }

        public static FracturedMeshAsset GenerateOrLoadMethodAsset(FractureMethodKind method)
        {
            var sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultSourceModelPath);
            if (sourceModel == null)
            {
                throw new InvalidOperationException($"Source model not found at '{DefaultSourceModelPath}'.");
            }

            var exteriorMaterial = LoadOrCreateExteriorMaterial();
            var assetPath = GetDefaultAssetPath(method);
            var options = CreateDemoBakeOptions(sourceModel, exteriorMaterial, method);
            return MeshFractureBaker.CreateAndBakeAsset(assetPath, options);
        }

        private static FractureBakeOptions CreateDemoBakeOptions(
            GameObject sourceModel,
            Material exteriorMaterial,
            FractureMethodKind method
        )
        {
            var options = FractureBakeOptions.Default;
            options.SourceModel = sourceModel;
            options.ExteriorMaterial = exteriorMaterial;
            options.FractureMethod = method;
            options.UniformScale = DemoUniformScale;
            options.InteriorCapUv = _demoInteriorCapUv;

            switch (method)
            {
                case FractureMethodKind.PlaneSlicing:
                    options.PieceCount = DemoPlaneSlicingPieceCount;
                    break;
                case FractureMethodKind.Radial:
                    options.RadialCenterNormalized = _demoRadialCenterNormalized;
                    break;
                case FractureMethodKind.Splinter:
                    options.PieceCount = DemoSplinterPieceCount;
                    break;
                case FractureMethodKind.NoiseCutter:
                    options.PieceCount = DemoNoiseCutterPieceCount;
                    break;
            }

            return options;
        }

        private static Material LoadOrCreateExteriorMaterial()
        {
            EnsureFolderPath(DefaultOutputDirectory);

            var material = AssetDatabase.LoadAssetAtPath<Material>(DefaultMaterialPath);
            var shader = DestructionDemoEnvironment.FindLitShader();
            if (shader == null)
            {
                throw new InvalidOperationException("No compatible Lit shader found for BuildingA_Exterior material.");
            }

            if (material == null)
            {
                material = new Material(shader) { name = "BuildingA_Exterior", enableInstancing = true };
                AssetDatabase.CreateAsset(material, DefaultMaterialPath);
            }
            else
            {
                material.shader = shader;
                material.enableInstancing = true;
            }

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultColormapTexturePath);
            if (texture != null)
            {
                if (material.HasProperty(BaseMapProperty))
                {
                    material.SetTexture(BaseMapProperty, texture);
                }

                if (material.HasProperty(MainTexProperty))
                {
                    material.SetTexture(MainTexProperty, texture);
                }
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        private static void EnsureFolderPath(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            var parts = folderPath.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
