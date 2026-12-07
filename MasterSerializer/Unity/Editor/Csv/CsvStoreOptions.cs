using System;
using System.Text;

namespace UnityKits.MasterSerializer.Csv;

public sealed record CsvStoreOptions
{
    static readonly Encoding _defaultEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public CsvStoreOptions(string rootDirectory, Encoding? encoding = null, string? newLine = null)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Root directory must not be empty.", nameof(rootDirectory));
        }

        RootDirectory = rootDirectory;
        Encoding = encoding ?? _defaultEncoding;
        NewLine = string.IsNullOrEmpty(newLine) ? Environment.NewLine : newLine!;
    }

    public string RootDirectory { get; }

    public Encoding Encoding { get; }

    public string NewLine { get; }
}
