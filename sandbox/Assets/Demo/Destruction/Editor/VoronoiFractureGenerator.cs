using System;
using UnityEditor;
using UnityEngine;
using UnityKits.Destruction.Editor;

namespace UnityKits.Destruction.Sandbox.Editor
{
    public static class VoronoiFractureGenerator
    {
        public const string DefaultSourceModelPath =
            "Assets/ThirdParty/Kenney/CityKitCommercial/Models/FBX format/building-a.fbx";
        public const string DefaultColormapTexturePath =
            "Assets/ThirdParty/Kenney/CityKitCommercial/Models/FBX format/Textures/colormap.png";
        public const string DefaultOutputDirectory = "Assets/Demo/Destruction/Voronoi/Generated";
        public const string DefaultAssetPath = DefaultOutputDirectory + "/VoronoiBuildingA.asset";
        public const string DefaultMaterialPath = DefaultOutputDirectory + "/BuildingA_Exterior.mat";

        private const string BaseMapProperty = "_BaseMap";
        private const string MainTexProperty = "_MainTex";

        public static readonly DemoFractureMethod[] AllDemoMethods =
        {
            DemoFractureMethod.Voronoi,
            DemoFractureMethod.PlaneSlicing,
            DemoFractureMethod.Radial,
            DemoFractureMethod.BrickGrid,
            DemoFractureMethod.Splinter,
            DemoFractureMethod.NoiseCutter,
        };

        public static string GetDefaultAssetPath(DemoFractureMethod method)
        {
            return method switch
            {
                DemoFractureMethod.Voronoi => DefaultAssetPath,
                DemoFractureMethod.PlaneSlicing => DefaultOutputDirectory + "/PlaneSlicingBuildingA.asset",
                DemoFractureMethod.Radial => DefaultOutputDirectory + "/RadialBuildingA.asset",
                DemoFractureMethod.BrickGrid => DefaultOutputDirectory + "/BrickGridBuildingA.asset",
                DemoFractureMethod.Splinter => DefaultOutputDirectory + "/SplinterBuildingA.asset",
                DemoFractureMethod.NoiseCutter => DefaultOutputDirectory + "/NoiseCutterBuildingA.asset",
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

        public static VoronoiFractureAsset GenerateOrLoadDefaultAsset()
        {
            return GenerateOrLoadMethodAsset(DemoFractureMethod.Voronoi);
        }

        public static VoronoiFractureAsset[] GenerateOrLoadAllMethodAssets()
        {
            var assets = new VoronoiFractureAsset[AllDemoMethods.Length];
            for (var i = 0; i < AllDemoMethods.Length; i++)
            {
                assets[i] = GenerateOrLoadMethodAsset(AllDemoMethods[i]);
            }

            return assets;
        }

        public static VoronoiFractureAsset GenerateOrLoadMethodAsset(DemoFractureMethod method)
        {
            EnsureFolderPath(DefaultOutputDirectory);

            var sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultSourceModelPath);
            if (sourceModel == null)
            {
                throw new InvalidOperationException($"Source model not found at '{DefaultSourceModelPath}'.");
            }

            var exteriorMaterial = LoadOrCreateExteriorMaterial();
            var assetPath = GetDefaultAssetPath(method);
            var asset = AssetDatabase.LoadAssetAtPath<VoronoiFractureAsset>(assetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<VoronoiFractureAsset>();
                asset.ConfigureSource(
                    sourceModel,
                    exteriorMaterial,
                    VoronoiFractureAsset.DefaultCellCount,
                    VoronoiFractureAsset.DefaultRandomSeed,
                    VoronoiFractureAsset.DefaultUniformScale,
                    VoronoiFractureAsset.DefaultTotalMass,
                    VoronoiFractureAsset.DefaultChunkStrainThreshold,
                    VoronoiFractureAsset.DefaultAnchorHeightThreshold,
                    VoronoiFractureAsset.DefaultInteriorCapUv
                );
                asset.ConfigureFractureMethod(method);
                AssetDatabase.CreateAsset(asset, assetPath);
            }
            else if (asset.ExteriorMaterial == null)
            {
                asset.SetExteriorMaterial(exteriorMaterial);
            }

            BakeAsset(asset);
            return asset;
        }

        public static void BakeAsset(VoronoiFractureAsset asset)
        {
            if (asset == null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

            if (asset.SourceModel == null)
            {
                throw new InvalidOperationException("VoronoiFractureAsset.SourceModel is not assigned.");
            }

            var assetPath = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(assetPath))
            {
                throw new InvalidOperationException("VoronoiFractureAsset must be saved as an asset before baking.");
            }

            if (asset.ExteriorMaterial == null)
            {
                asset.SetExteriorMaterial(LoadOrCreateExteriorMaterial());
            }

            var triangles = MeshPlaneClipper.ExtractModelTriangles(
                asset.SourceModel,
                asset.UniformScale,
                out var sourceBounds,
                out var normalizationOffset
            );
            if (triangles.Count == 0)
            {
                throw new InvalidOperationException($"No triangles extracted from '{asset.SourceModel.name}'.");
            }

            var fractureMethod = CreateFractureMethod(asset);
            var pieces = fractureMethod.Fracture(new FractureInput(triangles, sourceBounds, asset.InteriorCapUv));
            if (pieces.Count == 0)
            {
                throw new InvalidOperationException($"Fracture method '{asset.FractureMethod}' produced zero pieces.");
            }

            RemoveExistingMeshSubAssets(assetPath);

            var masses = MeshPlaneClipper.ComputeNormalizedMasses(pieces, asset.TotalMass);
            var chunkData = new VoronoiChunkData[pieces.Count];
            var anchorLimitY = sourceBounds.min.y + asset.AnchorHeightThreshold;
            var hasAnyAnchor = false;
            var lowestChunkIndex = 0;
            var lowestChunkY = float.MaxValue;

            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var mesh = MeshPlaneClipper.BuildUnityMesh(
                    piece,
                    $"{asset.SourceModel.name}_{asset.FractureMethod}_Chunk_{i:D3}"
                );
                AssetDatabase.AddObjectToAsset(mesh, asset);

                var isAnchor = piece.MinY <= anchorLimitY;
                if (isAnchor)
                {
                    hasAnyAnchor = true;
                }

                if (piece.MinY < lowestChunkY)
                {
                    lowestChunkY = piece.MinY;
                    lowestChunkIndex = i;
                }

                chunkData[i] = new VoronoiChunkData
                {
                    Mesh = mesh,
                    LocalPosition = piece.LocalPosition,
                    HalfExtents = piece.HalfExtents,
                    Mass = masses[i],
                    StrainThreshold = asset.DefaultStrainThreshold,
                    IsAnchor = isAnchor,
                    ColliderVertices = piece.ColliderVertices,
                    IsNonConvex = !piece.IsConvex,
                };
            }

            if (!hasAnyAnchor && chunkData.Length > 0)
            {
                chunkData[lowestChunkIndex].IsAnchor = true;
            }

            asset.SetBakedData(sourceBounds.center, sourceBounds.size, normalizationOffset, chunkData);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
        }

        public static IMeshFractureMethod CreateFractureMethod(VoronoiFractureAsset asset)
        {
            return asset.FractureMethod switch
            {
                DemoFractureMethod.PlaneSlicing => new PlaneSlicingFractureMethod(
                    new PlaneSlicingFractureSettings(asset.CellCount, asset.RandomSeed, asset.PlaneAngleJitter)
                ),
                DemoFractureMethod.Radial => new RadialFractureMethod(
                    new RadialFractureSettings(
                        asset.RadialCenterNormalized,
                        asset.RadialSpokeCount,
                        asset.RadialRingCount,
                        asset.RadialDepthSlices,
                        asset.RadialAngleJitter,
                        asset.RandomSeed
                    )
                ),
                DemoFractureMethod.BrickGrid => new BrickGridFractureMethod(
                    new BrickGridFractureSettings(asset.BrickGridDivisions, asset.RunningBondOffset)
                ),
                DemoFractureMethod.Splinter => new SplinterFractureMethod(
                    new SplinterFractureSettings(
                        asset.FiberDirection,
                        asset.CellCount,
                        asset.FiberElongation,
                        asset.RandomSeed
                    )
                ),
                DemoFractureMethod.NoiseCutter => new NoiseCutterFractureMethod(
                    new NoiseCutterFractureSettings(
                        asset.CellCount,
                        asset.NoiseIrregularity,
                        asset.NoiseSurfaceSubdivisions,
                        asset.RandomSeed
                    )
                ),
                _ => new VoronoiFractureMethod(new VoronoiFractureSettings(asset.CellCount, asset.RandomSeed)),
            };
        }

        private static Material LoadOrCreateExteriorMaterial()
        {
            EnsureFolderPath(DefaultOutputDirectory);

            var material = AssetDatabase.LoadAssetAtPath<Material>(DefaultMaterialPath);
            var shader = VoronoiBuildingDestructionDemo.FindLitShader();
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

        private static void RemoveExistingMeshSubAssets(string assetPath)
        {
            var allAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (var i = 0; i < allAssets.Length; i++)
            {
                if (allAssets[i] is Mesh mesh)
                {
                    UnityEngine.Object.DestroyImmediate(mesh, allowDestroyingAssets: true);
                }
            }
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
