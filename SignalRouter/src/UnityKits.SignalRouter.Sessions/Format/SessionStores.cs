using System;
using System.Collections.Generic;
using System.IO;

namespace UnityKits.SignalRouter.Sessions
{
    public enum WriteAnswer
    {
        Committed,

        InFlight,

        Fault,

        OverBudget,
    }

    public interface ISessionStorage : IDisposable
    {
        bool IsDurable { get; }

        long WrittenBytes { get; }

        WriteAnswer Append(ReadOnlySpan<byte> framedRecord);
    }

    public interface ISessionStore
    {
        ISessionStorage Create(string sessionId);

        byte[] ReadAll(string sessionId, long maxBytes);
    }

    public sealed class FileSessionStore : ISessionStore
    {
        private readonly string _root;

        public FileSessionStore(string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                throw new ArgumentException("A store root is required.", nameof(root));
            }

            _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        }

        public ISessionStorage Create(string sessionId) => new FileStorage(ResolveConfined(sessionId));

        public byte[] ReadAll(string sessionId, long maxBytes)
        {
            var path = ResolveConfined(sessionId);
            var length = new FileInfo(path).Length;
            if (length > maxBytes)
            {
                throw new InvalidOperationException("The session exceeds the caller's read budget.");
            }

            return File.ReadAllBytes(path);
        }

        private string ResolveConfined(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId) || sessionId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || sessionId.Contains("..", StringComparison.Ordinal))
            {
                throw new ArgumentException("The session id must be a plain file name.", nameof(sessionId));
            }

            var path = Path.GetFullPath(Path.Combine(_root, sessionId + ".srre"));
            if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new ArgumentException("The session id escapes the configured root.", nameof(sessionId));
            }

            return path;
        }

        private sealed class FileStorage : ISessionStorage
        {
            private readonly FileStream _stream;

            internal FileStorage(string path)
            {
                _stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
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

    public sealed class InMemorySessionStore : ISessionStore
    {
        private readonly Dictionary<string, MemoryStorage> _sessions = new Dictionary<string, MemoryStorage>(StringComparer.Ordinal);

        public ISessionStorage Create(string sessionId)
        {
            var storage = new MemoryStorage(this);
            _sessions.Add(sessionId, storage);
            return storage;
        }

        public byte[] ReadAll(string sessionId, long maxBytes)
        {
            var bytes = _sessions[sessionId].Snapshot();
            if (bytes.LongLength > maxBytes)
            {
                throw new InvalidOperationException("The session exceeds the caller's read budget.");
            }

            return bytes;
        }

        public Queue<WriteAnswer> ScriptedAnswers { get; } = new Queue<WriteAnswer>();

        public void Truncate(string sessionId, int length) => _sessions[sessionId].Truncate(length);

        private sealed class MemoryStorage : ISessionStorage
        {
            private readonly InMemorySessionStore _owner;
            private readonly MemoryStream _stream = new MemoryStream();

            internal MemoryStorage(InMemorySessionStore owner)
            {
                _owner = owner;
            }

            public bool IsDurable => false;

            public long WrittenBytes => _stream.Length;

            public WriteAnswer Append(ReadOnlySpan<byte> framedRecord)
            {
                var answer = _owner.ScriptedAnswers.Count > 0 ? _owner.ScriptedAnswers.Dequeue() : WriteAnswer.Committed;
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
