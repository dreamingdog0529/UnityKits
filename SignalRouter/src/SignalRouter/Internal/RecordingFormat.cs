using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityKits.SignalRouter.Recording;

namespace UnityKits.SignalRouter.Internal
{
    internal sealed class RecordingData
    {
        internal int _formatVersion;
        internal string? _applicationName;
        internal List<EvidenceEntry> _entries = new List<EvidenceEntry>();
        internal long? _footerEntryCount;
        internal bool _isComplete;
        internal ContentHash? _contentHash;
        internal string? _hashError;
    }

    internal static class RecordingFormat
    {
        internal const int CurrentFormatVersion = 2;

        internal static Dictionary<string, object?> EntryToJson(EvidenceEntry entry)
        {
            var map = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"] = "entry",
                ["sequence"] = entry.Sequence,
                ["tick"] = entry.Tick,
                ["kind"] = entry.Kind.ToString(),
                ["operationId"] = entry.OperationId.HasValue ? (object)entry.OperationId.Value.Value : null,
                ["nodeId"] = entry.NodeId,
                ["capability"] = entry.Capability,
                ["outcome"] = entry.Outcome.HasValue ? entry.Outcome.Value.ToString() : null,
                ["reason"] = entry.Reason,
                ["values"] = StateValueJson.EncodeValues(entry.Values),
                ["stateHash"] = entry.StateHash.HasValue ? entry.StateHash.Value.ToString() : null,
                ["documentId"] = entry.DocumentId,
                ["detail"] = entry.Detail,
            };
            return map;
        }

        internal static EvidenceEntry EntryFromJson(Dictionary<string, object> map)
        {
            var kind = Enum.Parse<EvidenceEntryKind>(StateValueJson.RequireString(map, "kind"));
            OperationId? operationId = null;
            if (map.TryGetValue("operationId", out var rawId) && rawId != null)
                operationId = new OperationId(StateValueJson.ToLong(rawId));
            OutcomeKind? outcome = null;
            var outcomeText = StateValueJson.OptionalString(map, "outcome");
            if (outcomeText != null)
                outcome = Enum.Parse<OutcomeKind>(outcomeText);
            ContentHash? stateHash = null;
            var hashText = StateValueJson.OptionalString(map, "stateHash");
            if (hashText != null)
                stateHash = ContentHash.Parse(hashText);
            return new EvidenceEntry(StateValueJson.ToLong(map["sequence"]), StateValueJson.ToLong(map["tick"]), kind, operationId, StateValueJson.OptionalString(map, "nodeId"), StateValueJson.OptionalString(map, "capability"), outcome, StateValueJson.OptionalString(map, "reason"), StateValueJson.DecodeValues(map.TryGetValue("values", out var values) ? values : null), stateHash, StateValueJson.OptionalString(map, "documentId"), StateValueJson.OptionalString(map, "detail"));
        }

        internal static RecordingData Read(Stream stream)
        {
            var data = new RecordingData();
            string text;
            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, true))
            {
                text = reader.ReadToEnd();
            }

            var lines = new List<string>();
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                if (trimmed.Length > 0)
                    lines.Add(trimmed);
            }

            if (lines.Count == 0)
                throw new EvidenceFormatException("The recording is empty.");
            var header = StateValueJson.RequireMap(JsonParser.Parse(lines[0]));
            if (StateValueJson.OptionalString(header, "type") != "header")
                throw new EvidenceFormatException("The recording has no header line.");
            data._formatVersion = checked((int)StateValueJson.ToLong(header["formatVersion"]));
            data._applicationName = StateValueJson.OptionalString(header, "appName");
            if (data._formatVersion != CurrentFormatVersion)
                return data;

            var hashLines = new List<string> { lines[0] };
            for (var i = 1; i < lines.Count; i++)
            {
                var map = StateValueJson.RequireMap(JsonParser.Parse(lines[i]));
                var type = StateValueJson.OptionalString(map, "type");
                if (type == "footer")
                {
                    data._footerEntryCount = StateValueJson.ToLong(map["entryCount"]);
                    data._isComplete = map.TryGetValue("isComplete", out var complete) && complete is bool flag && flag;
                    var hashText = StateValueJson.OptionalString(map, "contentHash");
                    if (hashText != null && ContentHash.TryParse(hashText, out var hash))
                        data._contentHash = hash;
                    var builder = new StringBuilder();
                    foreach (var hashLine in hashLines)
                        builder.Append(hashLine).Append('\n');
                    var actual = ContentHash.FromBytes(Encoding.UTF8.GetBytes(builder.ToString()));
                    if (!data._contentHash.HasValue || data._contentHash.Value != actual)
                    {
                        data._hashError = "The recording content hash does not match its footer.";
                    }
                }
                else if (type == "entry")
                {
                    hashLines.Add(lines[i]);
                    data._entries.Add(EntryFromJson(map));
                }
                else
                {
                    throw new EvidenceFormatException("Unknown recording line type '" + type + "'.");
                }
            }

            return data;
        }
    }
}
