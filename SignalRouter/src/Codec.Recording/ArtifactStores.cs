using System;
using System.Collections.Generic;
using System.IO;

namespace SignalRouter.Codec.Recording
{
    public enum WriteAnswer
    {
        Committed,

        InFlight,

        Fault,

        OverBudget,
    }

    public interface IArtifactStorage : IDisposable
    {
        bool IsDurable { get; }

        long WrittenBytes { get; }

        WriteAnswer Append(ReadOnlySpan<byte> framedRecord);
    }

    public interface IArtifactStore
    {
        IArtifactStorage Create(string artifactId);

        byte[] ReadAll(string artifactId, long maxBytes);
    }

    public sealed class FileArtifactStore : IArtifactStore
    {
        private readonly string _root;

        public FileArtifactStore(string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                throw new ArgumentException("A store root is required.", nameof(root));
            }

            this._root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        }

        public IArtifactStorage Create(string artifactId) =>
            new FileStorage(ResolveConfined(artifactId));

        public byte[] ReadAll(string artifactId, long maxBytes)
        {
            var path = ResolveConfined(artifactId);
            var length = new FileInfo(path).Length;
            if (length > maxBytes)
            {
                throw new InvalidOperationException(
                    "The artifact exceeds the caller's read budget."
                );
            }

            return File.ReadAllBytes(path);
        }

        private string ResolveConfined(string artifactId)
        {
            if (
                string.IsNullOrEmpty(artifactId)
                || artifactId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || artifactId.Contains("..", StringComparison.Ordinal)
            )
            {
                throw new ArgumentException(
                    "The artifact id must be a plain file name.",
                    nameof(artifactId)
                );
            }

            var path = Path.GetFullPath(Path.Combine(_root, artifactId + ".srre"));
            if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "The artifact id escapes the configured root.",
                    nameof(artifactId)
                );
            }

            return path;
        }

        private sealed class FileStorage : IArtifactStorage
        {
            private readonly FileStream _stream;

            internal FileStorage(string path)
            {
                _stream = new FileStream(
                    path,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read
                );
            }

            public bool IsDurable => true;

            public long WrittenBytes => _stream.Length;

            public WriteAnswer Append(ReadOnlySpan<byte> framedRecord)
            {
                try
                {
                    _stream.Write(framedRecord);
                    _stream.Flush(flushToDisk: true);
                    return WriteAnswer.Committed;
                }
                catch (IOException)
                {
                    return WriteAnswer.Fault;
                }
            }

            public void Dispose() => _stream.Dispose();
        }
    }

    public sealed class MemoryArtifactStore : IArtifactStore
    {
        private readonly Dictionary<string, MemoryStorage> _artifacts = new Dictionary<
            string,
            MemoryStorage
        >(StringComparer.Ordinal);

        public IArtifactStorage Create(string artifactId)
        {
            var storage = new MemoryStorage(this);
            _artifacts.Add(artifactId, storage);
            return storage;
        }

        public byte[] ReadAll(string artifactId, long maxBytes)
        {
            var bytes = _artifacts[artifactId].Snapshot();
            if (bytes.LongLength > maxBytes)
            {
                throw new InvalidOperationException(
                    "The artifact exceeds the caller's read budget."
                );
            }

            return bytes;
        }

        public Queue<WriteAnswer> ScriptedAnswers { get; } = new Queue<WriteAnswer>();

        public void Truncate(string artifactId, int length) =>
            _artifacts[artifactId].Truncate(length);

        private sealed class MemoryStorage : IArtifactStorage
        {
            private readonly MemoryArtifactStore _owner;
            private readonly MemoryStream _stream = new MemoryStream();

            internal MemoryStorage(MemoryArtifactStore owner)
            {
                this._owner = owner;
            }

            public bool IsDurable => false;

            public long WrittenBytes => _stream.Length;

            public WriteAnswer Append(ReadOnlySpan<byte> framedRecord)
            {
                var answer =
                    _owner.ScriptedAnswers.Count > 0
                        ? _owner.ScriptedAnswers.Dequeue()
                        : WriteAnswer.Committed;
                if (answer == WriteAnswer.Committed)
                {
                    _stream.Write(framedRecord);
                }

                return answer;
            }

            internal byte[] Snapshot() => _stream.ToArray();

            internal void Truncate(int length) => _stream.SetLength(length);

            public void Dispose() { }
        }
    }
}
