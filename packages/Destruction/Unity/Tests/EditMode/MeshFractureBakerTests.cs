using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityKits.Destruction.Editor;

namespace UnityKits.Destruction.Tests
{
    public sealed class MeshFractureBakerTests
    {
        private const string TempFolderRoot = "Assets/Temp_MeshFractureBakerTests";
        private GameObject _sourceCube;

        [SetUp]
        public void SetUp()
        {
            _sourceCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _sourceCube.name = "TestSourceCube";
        }

        [TearDown]
        public void TearDown()
        {
            if (_sourceCube != null)
            {
                UnityEngine.Object.DestroyImmediate(_sourceCube);
                _sourceCube = null;
            }

            if (AssetDatabase.IsValidFolder(TempFolderRoot))
            {
                AssetDatabase.DeleteAsset(TempFolderRoot);
                AssetDatabase.Refresh();
            }
        }

        [TestCase(FractureMethodKind.Voronoi)]
        [TestCase(FractureMethodKind.PlaneSlicing)]
        [TestCase(FractureMethodKind.Radial)]
        [TestCase(FractureMethodKind.BrickGrid)]
        [TestCase(FractureMethodKind.Splinter)]
        [TestCase(FractureMethodKind.NoiseCutter)]
        public void CreateAndBakeAsset_AllSixMethods_PersistsSubAssetMeshesAndValidSummary(FractureMethodKind method)
        {
            var assetPath = $"{TempFolderRoot}/{method}Cube.asset";
            var options = FractureBakeOptions.Default;
            options.SourceModel = _sourceCube;
            options.FractureMethod = method;
            options.PieceCount = 6;
            options.BrickGridDivisions = new Vector3Int(2, 2, 2);
            options.RadialSpokeCount = 4;
            options.RadialRingCount = 2;
            options.NoiseSurfaceSubdivisions = 2;
            options.UniformScale = 2f;
            options.TotalMass = 25f;

            var asset = MeshFractureBaker.CreateAndBakeAsset(assetPath, options);

            Assert.That(asset, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(asset), Is.EqualTo(assetPath));
            Assert.That(asset.HasBakedData, Is.True);
            Assert.That(asset.FractureMethod, Is.EqualTo(method));
            Assert.That(asset.Chunks.Count, Is.GreaterThanOrEqualTo(FracturedMeshAsset.MinPieceCount));
            Assert.That(asset.SourceBoundsSize.x, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(asset.SourceBoundsSize.y, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(asset.SourceBoundsSize.z, Is.EqualTo(2f).Within(1e-3f));

            var summary = MeshFractureBaker.Summarize(asset);
            Assert.That(summary.HasValidBakedData, Is.True);
            Assert.That(summary.Method, Is.EqualTo(method));
            Assert.That(summary.ChunkCount, Is.EqualTo(asset.Chunks.Count));
            Assert.That(summary.ValidMeshChunkCount, Is.EqualTo(asset.Chunks.Count));
            Assert.That(summary.AnchorCount, Is.GreaterThan(0));
            Assert.That(summary.TotalVertexCount, Is.GreaterThan(0));
            Assert.That(summary.TotalTriangleCount, Is.GreaterThan(0));
            Assert.That(summary.TotalMass, Is.EqualTo(25f).Within(0.1f));

            var expectNonConvex = method == FractureMethodKind.NoiseCutter;
            Assert.That(summary.NonConvexCount > 0, Is.EqualTo(expectNonConvex));

            var subAssetMeshCount = 0;
            var allAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (var i = 0; i < allAssets.Length; i++)
            {
                if (allAssets[i] is Mesh)
                {
                    subAssetMeshCount++;
                }
            }

            Assert.That(subAssetMeshCount, Is.EqualTo(asset.Chunks.Count));
        }

        [Test]
        public void BakeAsset_RebakeReplacesSubAssetMeshesWithoutLeakingOldMeshes()
        {
            var assetPath = $"{TempFolderRoot}/RebakeCube.asset";
            var options = FractureBakeOptions.Default;
            options.SourceModel = _sourceCube;
            options.FractureMethod = FractureMethodKind.Voronoi;
            options.PieceCount = 10;

            var asset = MeshFractureBaker.CreateAndBakeAsset(assetPath, options);
            Assert.That(asset.Chunks.Count, Is.EqualTo(10));

            options.PieceCount = 4;
            MeshFractureBaker.ApplyOptions(asset, options);
            var summary = MeshFractureBaker.BakeAsset(asset);

            Assert.That(summary.ChunkCount, Is.EqualTo(4));
            Assert.That(summary.HasValidBakedData, Is.True);

            var subAssetMeshCount = 0;
            var allAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (var i = 0; i < allAssets.Length; i++)
            {
                if (allAssets[i] is Mesh)
                {
                    subAssetMeshCount++;
                }
            }

            Assert.That(subAssetMeshCount, Is.EqualTo(4));
        }

        [Test]
        public void BakeAsset_ZeroAnchorHeightThreshold_GuaranteesAtLeastOneAnchor()
        {
            var assetPath = $"{TempFolderRoot}/AnchorFallbackCube.asset";
            var options = FractureBakeOptions.Default;
            options.SourceModel = _sourceCube;
            options.FractureMethod = FractureMethodKind.Voronoi;
            options.PieceCount = 6;
            options.AnchorHeightThreshold = 0f;

            var asset = MeshFractureBaker.CreateAndBakeAsset(assetPath, options);
            var summary = MeshFractureBaker.Summarize(asset);

            Assert.That(summary.AnchorCount, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void BakeAsset_InvalidInputs_ThrowsWithoutCorruptingExistingSubAssets()
        {
            Assert.Throws<ArgumentNullException>(() => MeshFractureBaker.BakeAsset(null));

            var unsaved = ScriptableObject.CreateInstance<FracturedMeshAsset>();
            try
            {
                Assert.Throws<InvalidOperationException>(() => MeshFractureBaker.BakeAsset(unsaved));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(unsaved);
            }

            var assetPath = $"{TempFolderRoot}/PreserveOnFailure.asset";
            var validOptions = FractureBakeOptions.Default;
            validOptions.SourceModel = _sourceCube;
            validOptions.PieceCount = 5;
            var asset = MeshFractureBaker.CreateAndBakeAsset(assetPath, validOptions);
            Assert.That(asset.Chunks.Count, Is.EqualTo(5));

            var emptyObject = new GameObject("EmptySource");
            try
            {
                var badOptions = validOptions;
                badOptions.SourceModel = emptyObject;
                MeshFractureBaker.ApplyOptions(asset, badOptions);

                Assert.Throws<InvalidOperationException>(() => MeshFractureBaker.BakeAsset(asset));
                var summary = MeshFractureBaker.Summarize(asset);
                Assert.That(summary.HasValidBakedData, Is.True);
                Assert.That(summary.ChunkCount, Is.EqualTo(5));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(emptyObject);
            }
        }

        [Test]
        public void CreateAndBakeAsset_FailureOnNewAsset_RollsBackWithoutLeavingEmptyAsset()
        {
            var missingSourcePath = $"{TempFolderRoot}/MissingSource.asset";
            var missingOptions = FractureBakeOptions.Default;
            missingOptions.SourceModel = null;
            Assert.Throws<InvalidOperationException>(() =>
                MeshFractureBaker.CreateAndBakeAsset(missingSourcePath, missingOptions)
            );
            Assert.That(AssetDatabase.LoadMainAssetAtPath(missingSourcePath), Is.Null);

            var emptyPath = $"{TempFolderRoot}/EmptyModel.asset";
            var emptyObject = new GameObject("EmptyModel");
            try
            {
                var emptyOptions = FractureBakeOptions.Default;
                emptyOptions.SourceModel = emptyObject;
                Assert.Throws<InvalidOperationException>(() =>
                    MeshFractureBaker.CreateAndBakeAsset(emptyPath, emptyOptions)
                );
                Assert.That(AssetDatabase.LoadMainAssetAtPath(emptyPath), Is.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(emptyObject);
            }
        }

        [Test]
        public void CreateAndBakeAsset_DifferentAssetTypeAtPath_ThrowsWithoutOverwriting()
        {
            MeshFractureBaker.EnsureFolderPath(TempFolderRoot);
            var conflictPath = $"{TempFolderRoot}/ExistingMaterial.asset";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }
            var existingMaterial = new Material(shader);
            AssetDatabase.CreateAsset(existingMaterial, conflictPath);

            var options = FractureBakeOptions.Default;
            options.SourceModel = _sourceCube;
            options.PieceCount = 4;

            Assert.Throws<InvalidOperationException>(() => MeshFractureBaker.CreateAndBakeAsset(conflictPath, options));
            Assert.That(AssetDatabase.LoadMainAssetAtPath(conflictPath), Is.TypeOf<Material>());
        }

        [Test]
        public void CreateAndBakeAsset_NonFiniteOptions_SanitizesToFiniteDefaultsAndBakesSuccessfully()
        {
            var assetPath = $"{TempFolderRoot}/NonFiniteCube.asset";
            var options = FractureBakeOptions.Default;
            options.SourceModel = _sourceCube;
            options.PieceCount = 4;
            options.UniformScale = float.NaN;
            options.TotalMass = float.PositiveInfinity;
            options.DefaultStrainThreshold = float.NegativeInfinity;
            options.AnchorHeightThreshold = float.NaN;
            options.InteriorCapUv = new Vector2(float.NaN, float.PositiveInfinity);

            var asset = MeshFractureBaker.CreateAndBakeAsset(assetPath, options);
            var summary = MeshFractureBaker.Summarize(asset);

            Assert.That(summary.HasValidBakedData, Is.True);
            Assert.That(asset.UniformScale, Is.EqualTo(FracturedMeshAsset.DefaultUniformScale));
            Assert.That(asset.TotalMass, Is.EqualTo(FracturedMeshAsset.DefaultTotalMass));
            Assert.That(asset.DefaultStrainThreshold, Is.EqualTo(FracturedMeshAsset.DefaultChunkStrainThreshold));
            Assert.That(asset.InteriorCapUv, Is.EqualTo(FracturedMeshAsset.DefaultInteriorCapUv));
        }

        [Test]
        public void NormalizeAssetPath_RejectsInvalidPathsAndAllowsDoubleDotsInFileName()
        {
            Assert.Throws<ArgumentException>(() => MeshFractureBaker.NormalizeAssetPath(""));
            Assert.Throws<ArgumentException>(() => MeshFractureBaker.NormalizeAssetPath("Packages/Foo/Bar.asset"));
            Assert.Throws<ArgumentException>(() => MeshFractureBaker.NormalizeAssetPath("Assets/../Outside.asset"));
            Assert.Throws<ArgumentException>(() => MeshFractureBaker.NormalizeAssetPath("Assets/Foo/Bar.mat"));
            Assert.Throws<ArgumentException>(() => MeshFractureBaker.NormalizeAssetPath("Assets/.asset"));
            Assert.That(
                MeshFractureBaker.NormalizeAssetPath("Assets\\Foo\\Bar..v2.asset"),
                Is.EqualTo("Assets/Foo/Bar..v2.asset")
            );
        }

        [Test]
        public void MeshFractureBakerWindow_OpensAndAcceptsTargetAsset()
        {
            var assetPath = $"{TempFolderRoot}/WindowTarget.asset";
            var options = FractureBakeOptions.Default;
            options.SourceModel = _sourceCube;
            options.PieceCount = 4;
            var asset = MeshFractureBaker.CreateAndBakeAsset(assetPath, options);

            var window = ScriptableObject.CreateInstance<MeshFractureBakerWindow>();
            try
            {
                Assert.DoesNotThrow(() => window.SetTargetAsset(asset));
                Assert.DoesNotThrow(() => window.SetTargetAsset(null));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }
    }
}
