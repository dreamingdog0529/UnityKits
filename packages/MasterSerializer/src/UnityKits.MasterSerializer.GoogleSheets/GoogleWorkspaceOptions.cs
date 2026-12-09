using System;

namespace UnityKits.MasterSerializer.GoogleSheets;

public sealed record GoogleWorkspaceOptions
{
    public GoogleWorkspaceOptions(
        string rootFolderId,
        string version,
        GoogleSheetTemplateOptions? templateOptions = null
    )
    {
        if (string.IsNullOrWhiteSpace(rootFolderId))
        {
            throw new ArgumentException("Root folder id must not be empty.", nameof(rootFolderId));
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new ArgumentException("Version must not be empty.", nameof(version));
        }

        RootFolderId = rootFolderId;
        Version = version;
        TemplateOptions = templateOptions ?? GoogleSheetTemplateOptions.Default;
    }

    public string RootFolderId { get; }

    public string Version { get; }

    public GoogleSheetTemplateOptions TemplateOptions { get; }
}

public readonly record struct GoogleSheetsNamespaceInfo(string Namespace, string SpreadsheetId, string SpreadsheetUrl);
