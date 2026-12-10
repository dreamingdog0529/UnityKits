using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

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
        private const float SingularMatrixThreshold = 1e-8f;
        private const float DegenerateFaceNormalSq = 1e-12f;

        [MenuItem("UnityKits.Destruction/Voronoi Demo/Regenerate Building-A Fragments")]
        public static void RegenerateDefaultBuildingAssetMenu()
        {
            var asset = GenerateOrLoadDefaultAsset();
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        public static void GenerateDefaultBuildingAssetBatch()
        {
            try
            {
                GenerateOrLoadDefaultAsset();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[VoronoiFractureGenerator] Default Building-A fracture asset generated.");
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
            EnsureFolderPath(DefaultOutputDirectory);

            var sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultSourceModelPath);
            if (sourceModel == null)
            {
                throw new InvalidOperationException($"Source model not found at '{DefaultSourceModelPath}'.");
            }

            var exteriorMaterial = LoadOrCreateExteriorMaterial();
            var asset = AssetDatabase.LoadAssetAtPath<VoronoiFractureAsset>(DefaultAssetPath);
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
                AssetDatabase.CreateAsset(asset, DefaultAssetPath);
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

            var triangles = ExtractModelTriangles(
                asset.SourceModel,
                asset.UniformScale,
                out var sourceBounds,
                out var normalizationOffset
            );
            if (triangles.Count == 0)
            {
                throw new InvalidOperationException($"No triangles extracted from '{asset.SourceModel.name}'.");
            }

            var cells = VoronoiMeshClipper.Fracture(
                triangles,
                sourceBounds,
                asset.CellCount,
                asset.RandomSeed,
                asset.InteriorCapUv
            );
            if (cells.Count == 0)
            {
                throw new InvalidOperationException("Voronoi fracture produced zero cells.");
            }

            RemoveExistingMeshSubAssets(assetPath);

            var masses = VoronoiMeshClipper.ComputeNormalizedMasses(cells, asset.TotalMass);
            var chunkData = new VoronoiChunkData[cells.Count];
            var anchorLimitY = sourceBounds.min.y + asset.AnchorHeightThreshold;
            var hasAnyAnchor = false;
            var lowestChunkIndex = 0;
            var lowestChunkY = float.MaxValue;

            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                var mesh = VoronoiMeshClipper.BuildUnityMesh(cell, $"{asset.SourceModel.name}_Chunk_{i:D3}");
                AssetDatabase.AddObjectToAsset(mesh, asset);

                var isAnchor = cell.MinY <= anchorLimitY;
                if (isAnchor)
                {
                    hasAnyAnchor = true;
                }

                if (cell.MinY < lowestChunkY)
                {
                    lowestChunkY = cell.MinY;
                    lowestChunkIndex = i;
                }

                chunkData[i] = new VoronoiChunkData
                {
                    Mesh = mesh,
                    LocalPosition = cell.LocalPosition,
                    HalfExtents = cell.HalfExtents,
                    Mass = masses[i],
                    StrainThreshold = asset.DefaultStrainThreshold,
                    IsAnchor = isAnchor,
                    ColliderVertices = cell.ColliderVertices,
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

        private static List<VoronoiInputTriangle> ExtractModelTriangles(
            GameObject sourceModel,
            float uniformScale,
            out Bounds scaledBounds,
            out Vector3 normalizationOffset
        )
        {
            var meshFilters = sourceModel.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            var rawTriangles = new List<VoronoiInputTriangle>(2048);
            var rootWorldToLocal = sourceModel.transform.worldToLocalMatrix;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            var verticesBuffer = new List<Vector3>(1024);
            var normalsBuffer = new List<Vector3>(1024);
            var uvsBuffer = new List<Vector2>(1024);
            var indicesBuffer = new List<int>(2048);

            for (var f = 0; f < meshFilters.Length; f++)
            {
                var filter = meshFilters[f];
                var mesh = filter.sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                var toRoot = rootWorldToLocal * filter.transform.localToWorldMatrix;
                var det = toRoot.determinant;
                var canTransformNormals = Mathf.Abs(det) > SingularMatrixThreshold;
                var normalMatrix = canTransformNormals ? toRoot.inverse.transpose : Matrix4x4.identity;
                var flipWinding = det < 0f;

                verticesBuffer.Clear();
                normalsBuffer.Clear();
                uvsBuffer.Clear();
                mesh.GetVertices(verticesBuffer);
                mesh.GetNormals(normalsBuffer);
                mesh.GetUVs(0, uvsBuffer);
                var hasNormals = canTransformNormals && normalsBuffer.Count == verticesBuffer.Count;
                var hasUvs = uvsBuffer.Count == verticesBuffer.Count;

                for (var subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    if (mesh.GetTopology(subMesh) != MeshTopology.Triangles)
                    {
                        continue;
                    }

                    indicesBuffer.Clear();
                    mesh.GetTriangles(indicesBuffer, subMesh);
                    for (var i = 0; i + 2 < indicesBuffer.Count; i += 3)
                    {
                        var i0 = indicesBuffer[i];
                        var i1 = flipWinding ? indicesBuffer[i + 2] : indicesBuffer[i + 1];
                        var i2 = flipWinding ? indicesBuffer[i + 1] : indicesBuffer[i + 2];

                        var p0 = toRoot.MultiplyPoint3x4(verticesBuffer[i0]) * uniformScale;
                        var p1 = toRoot.MultiplyPoint3x4(verticesBuffer[i1]) * uniformScale;
                        var p2 = toRoot.MultiplyPoint3x4(verticesBuffer[i2]) * uniformScale;

                        var faceNormal = Vector3.Cross(p1 - p0, p2 - p0);
                        if (faceNormal.sqrMagnitude <= DegenerateFaceNormalSq)
                        {
                            continue;
                        }

                        faceNormal.Normalize();

                        var n0 = hasNormals ? normalMatrix.MultiplyVector(normalsBuffer[i0]).normalized : faceNormal;
                        var n1 = hasNormals ? normalMatrix.MultiplyVector(normalsBuffer[i1]).normalized : faceNormal;
                        var n2 = hasNormals ? normalMatrix.MultiplyVector(normalsBuffer[i2]).normalized : faceNormal;

                        var uv0 = hasUvs ? uvsBuffer[i0] : Vector2.zero;
                        var uv1 = hasUvs ? uvsBuffer[i1] : Vector2.zero;
                        var uv2 = hasUvs ? uvsBuffer[i2] : Vector2.zero;

                        min = Vector3.Min(min, p0);
                        min = Vector3.Min(min, p1);
                        min = Vector3.Min(min, p2);
                        max = Vector3.Max(max, p0);
                        max = Vector3.Max(max, p1);
                        max = Vector3.Max(max, p2);

                        rawTriangles.Add(
                            new VoronoiInputTriangle(
                                new VoronoiVertex(p0, n0, uv0),
                                new VoronoiVertex(p1, n1, uv1),
                                new VoronoiVertex(p2, n2, uv2)
                            )
                        );
                    }
                }
            }

            if (rawTriangles.Count == 0)
            {
                scaledBounds = default;
                normalizationOffset = Vector3.zero;
                return rawTriangles;
            }

            // 底面を y = 0 かつ XZ 中央揃えに正規化し、床面へそのまま接地させる
            var shift = new Vector3(-(min.x + max.x) * 0.5f, -min.y, -(min.z + max.z) * 0.5f);
            normalizationOffset = shift;
            var normalizedTriangles = new List<VoronoiInputTriangle>(rawTriangles.Count);
            for (var i = 0; i < rawTriangles.Count; i++)
            {
                var tri = rawTriangles[i];
                normalizedTriangles.Add(
                    new VoronoiInputTriangle(
                        new VoronoiVertex(tri.A.Position + shift, tri.A.Normal, tri.A.Uv),
                        new VoronoiVertex(tri.B.Position + shift, tri.B.Normal, tri.B.Uv),
                        new VoronoiVertex(tri.C.Position + shift, tri.C.Normal, tri.C.Uv)
                    )
                );
            }

            scaledBounds = new Bounds();
            scaledBounds.SetMinMax(min + shift, max + shift);
            return normalizedTriangles;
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
