using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct FractureBakeSummary
    {
        public FractureMethodKind Method { get; }
        public int ChunkCount { get; }
        public int ValidMeshChunkCount { get; }
        public int AnchorCount { get; }
        public int NonConvexCount { get; }
        public int TotalVertexCount { get; }
        public int TotalTriangleCount { get; }
        public float TotalMass { get; }
        public Vector3 SourceBoundsSize { get; }

        public bool HasValidBakedData => ChunkCount > 0 && ValidMeshChunkCount == ChunkCount;

        public FractureBakeSummary(
            FractureMethodKind method,
            int chunkCount,
            int validMeshChunkCount,
            int anchorCount,
            int nonConvexCount,
            int totalVertexCount,
            int totalTriangleCount,
            float totalMass,
            Vector3 sourceBoundsSize
        )
        {
            Method = method;
            ChunkCount = chunkCount;
            ValidMeshChunkCount = validMeshChunkCount;
            AnchorCount = anchorCount;
            NonConvexCount = nonConvexCount;
            TotalVertexCount = totalVertexCount;
            TotalTriangleCount = totalTriangleCount;
            TotalMass = totalMass;
            SourceBoundsSize = sourceBoundsSize;
        }
    }

    public struct FractureBakeOptions
    {
        public GameObject SourceModel;
        public Material ExteriorMaterial;
        public FractureMethodKind FractureMethod;
        public int PieceCount;
        public int RandomSeed;
        public float PlaneAngleJitter;
        public Vector3 RadialCenterNormalized;
        public int RadialSpokeCount;
        public int RadialRingCount;
        public int RadialDepthSlices;
        public float RadialAngleJitter;
        public Vector3Int BrickGridDivisions;
        public float RunningBondOffset;
        public Vector3 FiberDirection;
        public float FiberElongation;
        public float NoiseIrregularity;
        public int NoiseSurfaceSubdivisions;
        public float UniformScale;
        public float TotalMass;
        public float DefaultStrainThreshold;
        public float AnchorHeightThreshold;
        public Vector2 InteriorCapUv;

        public static FractureBakeOptions Default =>
            new FractureBakeOptions
            {
                FractureMethod = FractureMethodKind.Voronoi,
                PieceCount = FracturedMeshAsset.DefaultPieceCount,
                RandomSeed = FracturedMeshAsset.DefaultRandomSeed,
                PlaneAngleJitter = FracturedMeshAsset.DefaultPlaneAngleJitter,
                RadialCenterNormalized = FracturedMeshAsset.DefaultRadialCenterNormalized,
                RadialSpokeCount = FracturedMeshAsset.DefaultRadialSpokeCount,
                RadialRingCount = FracturedMeshAsset.DefaultRadialRingCount,
                RadialDepthSlices = FracturedMeshAsset.DefaultRadialDepthSlices,
                RadialAngleJitter = FracturedMeshAsset.DefaultRadialAngleJitter,
                BrickGridDivisions = FracturedMeshAsset.DefaultBrickGridDivisions,
                RunningBondOffset = FracturedMeshAsset.DefaultRunningBondOffset,
                FiberDirection = Vector3.up,
                FiberElongation = FracturedMeshAsset.DefaultFiberElongation,
                NoiseIrregularity = FracturedMeshAsset.DefaultNoiseIrregularity,
                NoiseSurfaceSubdivisions = FracturedMeshAsset.DefaultNoiseSurfaceSubdivisions,
                UniformScale = FracturedMeshAsset.DefaultUniformScale,
                TotalMass = FracturedMeshAsset.DefaultTotalMass,
                DefaultStrainThreshold = FracturedMeshAsset.DefaultChunkStrainThreshold,
                AnchorHeightThreshold = FracturedMeshAsset.DefaultAnchorHeightThreshold,
                InteriorCapUv = FracturedMeshAsset.DefaultInteriorCapUv,
            };
    }

    public static class MeshFractureBaker
    {
        private const string AssetsRootPrefix = "Assets/";
        private const string AssetExtension = ".asset";
        private const int VerticesPerTriangle = 3;

        public static IMeshFractureMethod CreateFractureMethod(FracturedMeshAsset asset)
        {
            if (asset == null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

            return asset.FractureMethod switch
            {
                FractureMethodKind.PlaneSlicing => new PlaneSlicingFractureMethod(
                    new PlaneSlicingFractureSettings(asset.PieceCount, asset.RandomSeed, asset.PlaneAngleJitter)
                ),
                FractureMethodKind.Radial => new RadialFractureMethod(
                    new RadialFractureSettings(
                        asset.RadialCenterNormalized,
                        asset.RadialSpokeCount,
                        asset.RadialRingCount,
                        asset.RadialDepthSlices,
                        asset.RadialAngleJitter,
                        asset.RandomSeed
                    )
                ),
                FractureMethodKind.BrickGrid => new BrickGridFractureMethod(
                    new BrickGridFractureSettings(asset.BrickGridDivisions, asset.RunningBondOffset)
                ),
                FractureMethodKind.Splinter => new SplinterFractureMethod(
                    new SplinterFractureSettings(
                        asset.FiberDirection,
                        asset.PieceCount,
                        asset.FiberElongation,
                        asset.RandomSeed
                    )
                ),
                FractureMethodKind.NoiseCutter => new NoiseCutterFractureMethod(
                    new NoiseCutterFractureSettings(
                        asset.PieceCount,
                        asset.NoiseIrregularity,
                        asset.NoiseSurfaceSubdivisions,
                        asset.RandomSeed
                    )
                ),
                _ => new VoronoiFractureMethod(new VoronoiFractureSettings(asset.PieceCount, asset.RandomSeed)),
            };
        }

        public static void ApplyOptions(FracturedMeshAsset asset, in FractureBakeOptions options)
        {
            if (asset == null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

            asset.ConfigureParameters(
                options.SourceModel,
                options.ExteriorMaterial,
                options.FractureMethod,
                options.PieceCount,
                options.RandomSeed,
                options.PlaneAngleJitter,
                options.RadialCenterNormalized,
                options.RadialSpokeCount,
                options.RadialRingCount,
                options.RadialDepthSlices,
                options.RadialAngleJitter,
                options.BrickGridDivisions,
                options.RunningBondOffset,
                options.FiberDirection,
                options.FiberElongation,
                options.NoiseIrregularity,
                options.NoiseSurfaceSubdivisions,
                options.UniformScale,
                options.TotalMass,
                options.DefaultStrainThreshold,
                options.AnchorHeightThreshold,
                options.InteriorCapUv
            );
            EditorUtility.SetDirty(asset);
        }

        public static FracturedMeshAsset CreateOrLoadAsset(string assetPath, in FractureBakeOptions options)
        {
            return CreateOrLoadAssetInternal(assetPath, options, out _);
        }

        public static FracturedMeshAsset CreateAndBakeAsset(string assetPath, in FractureBakeOptions options)
        {
            if (options.SourceModel == null)
            {
                throw new InvalidOperationException("FractureBakeOptions.SourceModel is not assigned.");
            }

            var normalizedPath = NormalizeAssetPath(assetPath);
            var asset = CreateOrLoadAssetInternal(normalizedPath, options, out var createdNew);
            try
            {
                BakeAsset(asset);
                return asset;
            }
            catch
            {
                if (createdNew)
                {
                    AssetDatabase.DeleteAsset(normalizedPath);
                }

                throw;
            }
        }

        public static FractureBakeSummary BakeAsset(FracturedMeshAsset asset)
        {
            if (asset == null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

            if (asset.SourceModel == null)
            {
                throw new InvalidOperationException("FracturedMeshAsset.SourceModel is not assigned.");
            }

            var assetPath = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(assetPath))
            {
                throw new InvalidOperationException("FracturedMeshAsset must be saved as an asset before baking.");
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

            var masses = MeshPlaneClipper.ComputeNormalizedMasses(pieces, asset.TotalMass);
            var builtMeshes = new Mesh[pieces.Count];
            var attachedToAsset = false;

            try
            {
                // 全 Mesh のメモリ上生成を完了してから旧サブアセットを削除し、途中失敗時の破損を防止
                for (var i = 0; i < pieces.Count; i++)
                {
                    builtMeshes[i] = MeshPlaneClipper.BuildUnityMesh(
                        pieces[i],
                        $"{asset.SourceModel.name}_{asset.FractureMethod}_Chunk_{i:D3}"
                    );
                }

                RemoveExistingMeshSubAssets(assetPath);

                var chunkData = new FracturedChunkData[pieces.Count];
                var anchorLimitY = sourceBounds.min.y + asset.AnchorHeightThreshold;
                var hasAnyAnchor = false;
                var lowestChunkIndex = 0;
                var lowestChunkY = float.MaxValue;

                for (var i = 0; i < pieces.Count; i++)
                {
                    var piece = pieces[i];
                    var mesh = builtMeshes[i];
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

                    chunkData[i] = new FracturedChunkData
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

                attachedToAsset = true;

                if (!hasAnyAnchor && chunkData.Length > 0)
                {
                    chunkData[lowestChunkIndex].IsAnchor = true;
                }

                asset.SetBakedData(sourceBounds.center, sourceBounds.size, normalizationOffset, chunkData);
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
            }
            catch
            {
                if (!attachedToAsset)
                {
                    for (var i = 0; i < builtMeshes.Length; i++)
                    {
                        if (builtMeshes[i] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(builtMeshes[i]);
                        }
                    }
                }

                throw;
            }

            return Summarize(asset);
        }

        public static FractureBakeSummary Summarize(FracturedMeshAsset asset)
        {
            if (asset == null)
            {
                return default;
            }

            var chunks = asset.Chunks;
            var validMeshCount = 0;
            var anchorCount = 0;
            var nonConvexCount = 0;
            var totalVertices = 0;
            var totalTriangles = 0;
            var totalMass = 0f;

            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                if (chunk.Mesh != null)
                {
                    validMeshCount++;
                    totalVertices += chunk.Mesh.vertexCount;
                    var subMeshCount = chunk.Mesh.subMeshCount;
                    for (var s = 0; s < subMeshCount; s++)
                    {
                        totalTriangles += (int)(chunk.Mesh.GetIndexCount(s) / VerticesPerTriangle);
                    }
                }

                if (chunk.IsAnchor)
                {
                    anchorCount++;
                }

                if (!chunk.IsConvex)
                {
                    nonConvexCount++;
                }

                totalMass += chunk.Mass;
            }

            return new FractureBakeSummary(
                asset.FractureMethod,
                chunks.Count,
                validMeshCount,
                anchorCount,
                nonConvexCount,
                totalVertices,
                totalTriangles,
                totalMass,
                asset.SourceBoundsSize
            );
        }

        internal static string NormalizeAssetPath(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                throw new ArgumentException("Asset path must not be null or empty.", nameof(assetPath));
            }

            var normalized = assetPath.Trim().Replace('\\', '/');
            if (!normalized.StartsWith(AssetsRootPrefix, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Asset path must start with '{AssetsRootPrefix}': '{assetPath}'.",
                    nameof(assetPath)
                );
            }

            var segments = normalized.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                if (segments[i] == "..")
                {
                    throw new ArgumentException($"Asset path must not contain '..': '{assetPath}'.", nameof(assetPath));
                }
            }

            if (!normalized.EndsWith(AssetExtension, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"Asset path must end with '{AssetExtension}': '{assetPath}'.",
                    nameof(assetPath)
                );
            }

            if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(normalized)))
            {
                throw new ArgumentException(
                    $"Asset path must include a non-empty file name: '{assetPath}'.",
                    nameof(assetPath)
                );
            }

            return normalized;
        }

        internal static void EnsureFolderPath(string folderPath)
        {
            var normalized = folderPath.Trim().Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized))
            {
                return;
            }

            var parts = normalized.Split('/');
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

        private static FracturedMeshAsset CreateOrLoadAssetInternal(
            string assetPath,
            in FractureBakeOptions options,
            out bool createdNew
        )
        {
            var normalizedPath = NormalizeAssetPath(assetPath);
            var folderPath = Path.GetDirectoryName(normalizedPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folderPath))
            {
                EnsureFolderPath(folderPath);
            }

            var existingMain = AssetDatabase.LoadMainAssetAtPath(normalizedPath);
            if (existingMain != null && existingMain is not FracturedMeshAsset)
            {
                throw new InvalidOperationException(
                    $"Existing asset at '{normalizedPath}' is '{existingMain.GetType().Name}', not '{nameof(FracturedMeshAsset)}'."
                );
            }

            var asset = existingMain as FracturedMeshAsset;
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<FracturedMeshAsset>();
                ApplyOptions(asset, options);
                AssetDatabase.CreateAsset(asset, normalizedPath);
                createdNew = true;
            }
            else
            {
                ApplyOptions(asset, options);
                createdNew = false;
            }

            return asset;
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
    }
}
