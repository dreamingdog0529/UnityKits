using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Godot;

namespace UnityKits.SaveData.Persistence;

/// <summary>
/// Godot の <c>user://</c> パス解決とトラバーサル防止を提供するユーティリティ。
/// </summary>
/// <remarks>
/// <see cref="UserDataDirectory"/> および <see cref="Resolve(string)"/> は Godot ランタイム初期化後に呼び出す必要があります。
/// </remarks>
public static class GodotSavePaths
{
    /// <summary>Godot のユーザーデータ URI スキーム。</summary>
    public const string UserScheme = "user://";

    /// <summary><c>user://</c> 配下の既定保存フォルダ名。</summary>
    public const string DefaultRelativePath = "PlayerData";

    /// <summary>既定の <c>user://</c> 保存パス。</summary>
    public const string DefaultUserPath = UserScheme + DefaultRelativePath;

    private static readonly HashSet<string> _windowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
    };

    /// <summary>現在の Godot ランタイムにおける <c>user://</c> ルートの OS 絶対パス。</summary>
    public static string UserDataDirectory => GetUserDataRoot();

    /// <summary>
    /// <c>user://</c> URI または相対パスを正規化し、<c>user://...</c> 形式へ揃える。
    /// </summary>
    /// <param name="path"><c>user://</c> で始まるパス、または <c>user://</c> からの相対パス。</param>
    /// <returns>正規化済みの <c>user://...</c> URI。</returns>
    public static string ToUserUri(string path)
    {
        var relative = NormalizeRelativePath(path);
        return UserScheme + relative;
    }

    /// <summary>
    /// <c>user://</c> URI または相対パスを、Godot の <c>user://</c> 配下の OS 絶対パスへ解決する。
    /// </summary>
    /// <param name="path"><c>user://</c> で始まるパス、または <c>user://</c> からの相対パス。</param>
    /// <returns><see cref="UserDataDirectory"/> 配下に解決された正規化済み絶対パス。</returns>
    public static string Resolve(string path) => ResolvePair(path).RootDirectory;

    internal static (string UserPath, string RootDirectory) ResolvePair(string path)
    {
        var relative = NormalizeRelativePath(path);
        var rootDirectory = ResolveWithinRoot(relative, GetUserDataRoot());
        return (UserScheme + relative, rootDirectory);
    }

    private static string ResolveWithinRoot(string normalizedRelative, string userDataRoot)
    {
        if (string.IsNullOrWhiteSpace(userDataRoot) || !Path.IsPathRooted(userDataRoot))
        {
            throw new InvalidOperationException("Godot user:// directory is unavailable.");
        }

        var normalizedBase = NormalizeRootPath(userDataRoot);
        var basePrefix = EnsureTrailingSeparator(normalizedBase);
        var relativeOsPath = normalizedRelative.Replace('/', Path.DirectorySeparatorChar);
        var fullTarget = NormalizeRootPath(Path.Combine(normalizedBase, relativeOsPath));

        var comparison =
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        if (!fullTarget.StartsWith(basePrefix, comparison))
        {
            throw new ArgumentException("path must resolve to a subdirectory within Godot user:// directory.", "path");
        }

        EnsureNoSymlinkEscape(normalizedBase, fullTarget, comparison);
        return fullTarget;
    }

    private static void EnsureNoSymlinkEscape(string normalizedBase, string fullTarget, StringComparison comparison)
    {
        var baseReal = ResolveExistingRealPath(normalizedBase) ?? normalizedBase;
        var baseRealPrefix = EnsureTrailingSeparator(baseReal);

        var probe = fullTarget;
        while (!string.IsNullOrEmpty(probe) && !string.Equals(probe, normalizedBase, comparison))
        {
            var resolved = ResolveLinkOrExistingPath(probe);
            if (resolved is not null)
            {
                var isBaseItself = string.Equals(resolved, baseReal, comparison);
                var isWithinBase = resolved.StartsWith(baseRealPrefix, comparison);
                if (!isBaseItself && !isWithinBase)
                {
                    throw new ArgumentException(
                        "path must not escape Godot user:// directory via symbolic links.",
                        "path"
                    );
                }
            }

            var parent = Path.GetDirectoryName(probe);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, probe, StringComparison.Ordinal))
            {
                break;
            }

            probe = parent;
        }
    }

    private static string? ResolveLinkOrExistingPath(string path)
    {
        var dirInfo = new DirectoryInfo(path);
        if (dirInfo.LinkTarget is not null)
        {
            return ResolveLinkTargetPath(dirInfo, path);
        }

        var fileInfo = new FileInfo(path);
        if (fileInfo.LinkTarget is not null)
        {
            return ResolveLinkTargetPath(fileInfo, path);
        }

        if (dirInfo.Exists)
        {
            var resolved = dirInfo.ResolveLinkTarget(returnFinalTarget: true);
            return NormalizeRootPath((resolved ?? dirInfo).FullName);
        }

        if (fileInfo.Exists)
        {
            var resolved = fileInfo.ResolveLinkTarget(returnFinalTarget: true);
            return NormalizeRootPath((resolved ?? fileInfo).FullName);
        }

        return null;
    }

    private static string ResolveLinkTargetPath(FileSystemInfo info, string linkPath)
    {
        var resolved = info.ResolveLinkTarget(returnFinalTarget: true);
        if (resolved is not null)
        {
            return NormalizeRootPath(resolved.FullName);
        }

        var rawTarget = info.LinkTarget!;
        if (Path.IsPathRooted(rawTarget))
        {
            return NormalizeRootPath(rawTarget);
        }

        var linkDir = Path.GetDirectoryName(linkPath) ?? string.Empty;
        return NormalizeRootPath(Path.Combine(linkDir, rawTarget));
    }

    private static string? ResolveExistingRealPath(string path)
    {
        if (Directory.Exists(path))
        {
            var info = new DirectoryInfo(path);
            var resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            return NormalizeRootPath((resolved ?? info).FullName);
        }

        if (File.Exists(path))
        {
            var info = new FileInfo(path);
            var resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            return NormalizeRootPath((resolved ?? info).FullName);
        }

        return null;
    }

    private static string GetUserDataRoot()
    {
        string? globalized = null;
        string? userDataDir = null;
        try
        {
            globalized = ProjectSettings.GlobalizePath(UserScheme);
        }
        catch (Exception ex)
            when (ex is NullReferenceException or TypeInitializationException or InvalidOperationException)
        {
            throw new InvalidOperationException("Godot user:// directory is unavailable.", ex);
        }

        if (IsValidRootedPath(globalized))
        {
            return NormalizeRootPath(globalized!);
        }

        try
        {
            userDataDir = OS.GetUserDataDir();
        }
        catch (Exception ex)
            when (ex is NullReferenceException or TypeInitializationException or InvalidOperationException)
        {
            throw new InvalidOperationException("Godot user:// directory is unavailable.", ex);
        }

        if (!IsValidRootedPath(userDataDir))
        {
            throw new InvalidOperationException("Godot user:// directory is unavailable.");
        }

        return NormalizeRootPath(userDataDir!);
    }

    private static bool IsValidRootedPath(string? candidate) =>
        !string.IsNullOrWhiteSpace(candidate)
        && !candidate.StartsWith(UserScheme, StringComparison.OrdinalIgnoreCase)
        && Path.IsPathRooted(candidate);

    private static string NormalizeRootPath(string path)
    {
        var full = Path.GetFullPath(path);
        var pathRoot = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(pathRoot) && string.Equals(full, pathRoot, StringComparison.Ordinal))
        {
            return full;
        }

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;

    private static string NormalizeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("path must be non-empty.", nameof(path));
        }

        for (var i = 0; i < path.Length; i++)
        {
            if (path[i] < 0x20)
            {
                throw new ArgumentException("path must not contain control characters.", nameof(path));
            }
        }

        string remainder;
        if (path.StartsWith(UserScheme, StringComparison.Ordinal))
        {
            remainder = path[UserScheme.Length..];
        }
        else if (path.Contains("://", StringComparison.Ordinal))
        {
            throw new ArgumentException("Only user:// URIs or relative paths are supported.", nameof(path));
        }
        else
        {
            remainder = path;
        }

        var unified = remainder.Replace('\\', '/');
        if (
            string.IsNullOrWhiteSpace(unified)
            || unified.StartsWith('/')
            || Path.IsPathRooted(remainder)
            || (unified.Length >= 2 && char.IsLetter(unified[0]) && unified[1] == ':')
        )
        {
            throw new ArgumentException("path must be a non-empty relative path under user://.", nameof(path));
        }

        var segments = unified.Split('/');
        var stack = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (stack.Count == 0)
                {
                    throw new ArgumentException("path must not traverse outside user://.", nameof(path));
                }

                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            ValidateSegment(segment);
            stack.Add(segment);
        }

        if (stack.Count == 0)
        {
            throw new ArgumentException(
                "path must resolve to a subdirectory within user://, not the user:// root itself.",
                nameof(path)
            );
        }

        var result = string.Join('/', stack);
        if (Path.IsPathRooted(result))
        {
            throw new ArgumentException("path must be a non-empty relative path under user://.", nameof(path));
        }

        return result;
    }

    private static void ValidateSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            throw new ArgumentException("path segments must not be whitespace-only.", nameof(segment));
        }

        if (segment[^1] is ' ' or '.')
        {
            throw new ArgumentException("path segments must not end with whitespace or '.'.", nameof(segment));
        }

        foreach (var ch in segment)
        {
            if (ch is ':' or '<' or '>' or '"' or '|' or '?' or '*')
            {
                throw new ArgumentException($"path segment contains unsupported character '{ch}'.", nameof(segment));
            }
        }

        var dotIndex = segment.IndexOf('.', StringComparison.Ordinal);
        var baseName = dotIndex >= 0 ? segment[..dotIndex] : segment;
        if (_windowsReservedNames.Contains(baseName))
        {
            throw new ArgumentException($"path segment uses reserved device name '{baseName}'.", nameof(segment));
        }
    }
}
