using System;
using System.IO;
using System.Threading.Tasks;
using MessagePack.Resolvers;
using NUnit.Framework;
using UnityKits.MasterSerializer.Cli;
using UnityKits.MasterSerializer.Schema;
using UnityKits.MasterSerializer.Tests.Tables;

namespace UnityKits.MasterSerializer.Tests;

public class CliApplicationTests
{
    string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "masterserializer-cli-tests-" + Path.GetRandomFileName());
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public async Task CsvSyncDiffValidate_EndToEnd_ReturnsExpectedExitCodes()
    {
        var manifestPath = Path.Combine(_tempDir, "master-schema.json");
        var csvDir = Path.Combine(_tempDir, "csv");
        File.WriteAllText(manifestPath, MasterSchemaManifest.Serialize(new[] { SampleMasterTable.Schema }));

        var (syncCode, _, _) = await RunAsync(
            "csv",
            "sync",
            "--schema",
            manifestPath,
            "--dir",
            csvDir,
            "--mode",
            "create-only"
        );
        Assert.That(syncCode, Is.EqualTo(CliApplication.ExitSuccess));

        var (diffOkCode, _, _) = await RunAsync("csv", "diff", "--schema", manifestPath, "--dir", csvDir);
        Assert.That(diffOkCode, Is.EqualTo(CliApplication.ExitSuccess));

        var csvPath = Path.Combine(csvDir, "sample_master.csv");
        File.WriteAllText(csvPath, "Id,Name,Value\n1,Alpha,100\n2,Bravo,200\n");

        var (validateOkCode, _, _) = await RunAsync("csv", "validate", "--schema", manifestPath, "--dir", csvDir);
        Assert.That(validateOkCode, Is.EqualTo(CliApplication.ExitSuccess));

        File.WriteAllText(csvPath, "Id,Name,Value\n1,,9999\n");
        var (validateFailCode, _, stderr) = await RunAsync(
            "csv",
            "validate",
            "--schema",
            manifestPath,
            "--dir",
            csvDir
        );
        Assert.That(validateFailCode, Is.EqualTo(CliApplication.ExitValidationOrDiffError));
        Assert.That(stderr, Does.Contain("Required"));

        File.WriteAllText(csvPath, "Id,WrongHeader,Value\n1,Alpha,10\n");
        var (diffFailCode, _, _) = await RunAsync("csv", "diff", "--schema", manifestPath, "--dir", csvDir);
        Assert.That(diffFailCode, Is.EqualTo(CliApplication.ExitValidationOrDiffError));
    }

    [Test]
    public async Task SchemaExportAndBuild_FromCompiledAssembly_ProducesValidMasterMemoryBinary()
    {
        var assemblyPath = typeof(SampleMaster).Assembly.Location;
        var manifestPath = Path.Combine(_tempDir, "exported-schema.json");
        var csvDir = Path.Combine(_tempDir, "build-csv");
        var bytesPath = Path.Combine(_tempDir, "MasterData.bytes");

        var (exportCode, _, exportErr) = await RunAsync(
            "schema",
            "export",
            "--assembly",
            assemblyPath,
            "--out",
            manifestPath
        );
        Assert.That(exportCode, Is.EqualTo(CliApplication.ExitSuccess), exportErr);
        var exportedSchemas = MasterSchemaManifest.Deserialize(File.ReadAllText(manifestPath));
        Assert.That(exportedSchemas.Count, Is.EqualTo(4));

        Directory.CreateDirectory(csvDir);
        File.WriteAllText(Path.Combine(csvDir, "sample_master.csv"), "Id,Name,Value\n1,Potion,50\n");
        File.WriteAllText(
            Path.Combine(csvDir, "rich_master.csv"),
            "Id,Code,Category,Rarity,IsEnabled,Price,ReleasedAt,OptionalBonus,Tags,Levels\n1,AA-001,Alpha,Common,true,10.5,2026-01-01T00:00:00Z,,a,1\n"
        );
        File.WriteAllText(Path.Combine(csvDir, "ref_parent_master.csv"), "Id,Code\n10,P-10\n");
        File.WriteAllText(Path.Combine(csvDir, "ref_child_master.csv"), "Id,ParentId,ParentCode\n1,10,P-10\n");

        var (buildCode, _, buildErr) = await RunAsync(
            "build",
            "--assembly",
            assemblyPath,
            "--source",
            "csv",
            "--dir",
            csvDir,
            "--out",
            bytesPath
        );
        Assert.That(buildCode, Is.EqualTo(CliApplication.ExitSuccess), buildErr);
        Assert.That(File.Exists(bytesPath), Is.True);

        var resolver = CompositeResolver.Create(MasterMemoryResolver.Instance, StandardResolver.Instance);
        var db = new MemoryDatabase(File.ReadAllBytes(bytesPath), internString: true, formatterResolver: resolver);
        Assert.That(db.SampleMasterTable.FindById(1).Name, Is.EqualTo("Potion"));
        Assert.That(db.RefChildMasterTable.FindById(1).ParentId, Is.EqualTo(10));
    }

    [Test]
    public async Task InvalidArgumentsAndMissingFiles_ReturnExitCode2()
    {
        var (unknownCode, _, _) = await RunAsync("nonexistent");
        Assert.That(unknownCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));

        var (missingOptCode, _, _) = await RunAsync("csv", "sync");
        Assert.That(missingOptCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));

        var (missingSchemaCode, _, _) = await RunAsync(
            "csv",
            "validate",
            "--schema",
            Path.Combine(_tempDir, "missing.json"),
            "--dir",
            _tempDir
        );
        Assert.That(missingSchemaCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));

        // Option value missing (next token starts with '--')
        var (flagAsValueCode, _, flagAsValueErr) = await RunAsync(
            "schema",
            "export",
            "--out",
            "--assembly",
            typeof(SampleMaster).Assembly.Location
        );
        Assert.That(flagAsValueCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));
        Assert.That(flagAsValueErr, Does.Contain("requires a value"));

        // Trailing option without value
        var (trailingOptCode, _, _) = await RunAsync("csv", "sync", "--schema");
        Assert.That(trailingOptCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));

        // Invalid --source on build
        var (badSourceCode, _, _) = await RunAsync(
            "build",
            "--assembly",
            typeof(SampleMaster).Assembly.Location,
            "--source",
            "invalid",
            "--out",
            Path.Combine(_tempDir, "out.bytes")
        );
        Assert.That(badSourceCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));
    }

    [Test]
    public async Task Help_PrintsBuildNamespaceAndTokenDirOptions()
    {
        var (code, stdout, stderr) = await RunAsync("--help");

        Assert.That(code, Is.EqualTo(CliApplication.ExitSuccess));
        Assert.That(stderr, Is.Empty);
        Assert.That(stdout, Does.Contain("build"));
        Assert.That(stdout, Does.Contain("--namespace"));
        Assert.That(stdout, Does.Contain("--token-dir"));
    }

    [Test]
    public async Task CsvValidateAndDiff_MissingCsvFilesAndEmptyManifest_ReturnExpectedExitCodes()
    {
        var manifestPath = Path.Combine(_tempDir, "schema.json");
        var emptyDir = Path.Combine(_tempDir, "empty-csv");
        Directory.CreateDirectory(emptyDir);
        File.WriteAllText(manifestPath, MasterSchemaManifest.Serialize(new[] { SampleMasterTable.Schema }));

        var (validateCode, _, validateErr) = await RunAsync(
            "csv",
            "validate",
            "--schema",
            manifestPath,
            "--dir",
            emptyDir
        );
        Assert.That(validateCode, Is.EqualTo(CliApplication.ExitValidationOrDiffError));
        Assert.That(validateErr, Does.Contain("Missing CSV file"));

        var (diffCode, _, diffErr) = await RunAsync("csv", "diff", "--schema", manifestPath, "--dir", emptyDir);
        Assert.That(diffCode, Is.EqualTo(CliApplication.ExitValidationOrDiffError));
        Assert.That(diffErr, Does.Contain("Missing file"));

        var emptyManifestPath = Path.Combine(_tempDir, "empty-manifest.json");
        File.WriteAllText(emptyManifestPath, MasterSchemaManifest.Serialize(Array.Empty<MasterSchema>()));
        var (emptyManifestCode, _, _) = await RunAsync(
            "csv",
            "validate",
            "--schema",
            emptyManifestPath,
            "--dir",
            emptyDir
        );
        Assert.That(emptyManifestCode, Is.EqualTo(CliApplication.ExitConfigurationOrAuthError));
    }

    static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliApplication.RunAsync(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }
}
