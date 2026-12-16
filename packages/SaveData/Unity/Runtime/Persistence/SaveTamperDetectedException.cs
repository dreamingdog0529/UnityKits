using System;
using System.Globalization;
using System.IO;

namespace UnityKits.SaveData.Persistence;

public sealed class SaveTamperDetectedException : Exception
{
    public SaveTamperDetectedException(string message)
        : base(message) { }

    public SaveTamperDetectedException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>
/// 期待した世代番号と保存先の現在世代が一致しないため書込を中断した例外。
/// </summary>
public sealed class SaveGenerationConflictException : InvalidOperationException
{
    public SaveGenerationConflictException(long expectedGeneration, long actualGeneration)
        : base(
            string.Format(
                CultureInfo.InvariantCulture,
                "Save generation conflict: expected generation {0}, but current generation is {1}.",
                expectedGeneration,
                actualGeneration
            )
        )
    {
        ExpectedGeneration = expectedGeneration;
        ActualGeneration = actualGeneration;
    }

    public long ExpectedGeneration { get; }

    public long ActualGeneration { get; }
}

/// <summary>
/// 既存の保存履歴が存在するにもかかわらず検証済みの予備世代を確保できないため公開を停止した例外。
/// </summary>
public sealed class SaveHistoryUnverifiableException : IOException
{
    public SaveHistoryUnverifiableException(string message)
        : base(message) { }

    public SaveHistoryUnverifiableException(string message, Exception innerException)
        : base(message, innerException) { }
}
