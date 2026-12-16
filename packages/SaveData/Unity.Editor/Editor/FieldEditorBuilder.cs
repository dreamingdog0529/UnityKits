using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.SaveData.Schema;

namespace UnityKits.SaveData.Editor
{
    public enum FieldEditorKind
    {
        Toggle,
        Text,
        Number,
        Enum,
        ReadOnly,
    }

    public sealed class FieldRow
    {
        internal FieldRow(
            string memberName,
            Type memberType,
            FieldEditorKind kind,
            string displayValue,
            bool initialBool,
            IReadOnlyList<string> enumChoices,
            string enumValue,
            string? hint
        )
        {
            MemberName = memberName;
            MemberType = memberType;
            Kind = kind;
            DisplayValue = displayValue;
            InitialBool = initialBool;
            EnumChoices = enumChoices;
            EnumValue = enumValue;
            Hint = hint;
        }

        public string MemberName { get; }

        public Type MemberType { get; }

        public FieldEditorKind Kind { get; }

        public string DisplayValue { get; }

        public bool InitialBool { get; }

        public IReadOnlyList<string> EnumChoices { get; }

        public string EnumValue { get; }

        public string? Hint { get; }

        public bool IsValid { get; internal set; } = true;
    }

    // 編集は JSON を経由する。リフレクションで直接書く形では records や init-only のメンバーを避けられず、最後のデシリアライズを MissingMemberHandling で守れなくなるため
    public sealed class FieldEditorModel
    {
        public const string JsonOnlyHint = ViewerDisplayNames.JsonOnlyHint;

        private const int PreviewMaxLength = 120;

        private readonly JObject _root;
        private readonly List<FieldRow> _rows = new List<FieldRow>();
        private readonly HashSet<string> _invalidMembers = new HashSet<string>(StringComparer.Ordinal);
        private bool _dirty;

        private FieldEditorModel(JObject root, Type documentType)
        {
            _root = root;
            JsonObjectContract contract = MemoryPackJsonConverter.ResolveObjectContract(documentType);
            foreach (JsonProperty property in contract.Properties)
            {
                if (
                    property.Ignored
                    || !property.Readable
                    || property.PropertyName is null
                    || property.PropertyType is null
                )
                    continue;
                _rows.Add(CreateRow(property));
            }
        }

        public static FieldEditorModel Create(string json, Type documentType)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));
            if (documentType is null)
                throw new ArgumentNullException(nameof(documentType));

            JObject root = MemoryPackJsonConverter.ParseStrictObject(json);
            return new FieldEditorModel(root, documentType);
        }

        public IReadOnlyList<FieldRow> Rows => _rows;

        public bool HasInvalid => _invalidMembers.Count > 0;

        public bool IsDirty => _dirty;

        public void SetBool(string memberName, bool value)
        {
            FieldRow row = RequireRow(memberName, FieldEditorKind.Toggle);
            _root[memberName] = value;
            row.IsValid = true;
            _invalidMembers.Remove(memberName);
            _dirty = true;
        }

        public void SetString(string memberName, string value)
        {
            FieldRow row = RequireRow(memberName, FieldEditorKind.Text);
            _root[memberName] = value ?? string.Empty;
            row.IsValid = true;
            _invalidMembers.Remove(memberName);
            _dirty = true;
        }

        public bool TrySetNumber(string memberName, string text)
        {
            FieldRow row = RequireRow(memberName, FieldEditorKind.Number);
            if (TryParseNumber(row.MemberType, text, out JValue? parsed))
            {
                _root[memberName] = parsed;
                row.IsValid = true;
                _invalidMembers.Remove(memberName);
                _dirty = true;
                return true;
            }

            row.IsValid = false;
            _invalidMembers.Add(memberName);
            _dirty = true;
            return false;
        }

        public void SetEnum(string memberName, string valueName)
        {
            FieldRow row = RequireRow(memberName, FieldEditorKind.Enum);
            object value = Enum.Parse(row.MemberType, valueName);
            _root[memberName] = JToken.FromObject(value);
            row.IsValid = true;
            _invalidMembers.Remove(memberName);
            _dirty = true;
        }

        public string ToJson() => _root.ToString(Formatting.Indented);

        internal JToken? GetMemberToken(string memberName) => _root[memberName];

        private FieldRow CreateRow(JsonProperty property)
        {
            Type type = property.PropertyType!;
            string name = property.PropertyName!;
            JToken? token = _root[name];
            FieldEditorKind kind = Classify(type, property.Writable);

            switch (kind)
            {
                case FieldEditorKind.Toggle:
                {
                    bool valid = token is null || token.Type == JTokenType.Boolean;
                    bool current = token is JValue boolValue && boolValue.Type == JTokenType.Boolean && (bool)boolValue;
                    FieldRow row = new FieldRow(
                        name,
                        type,
                        kind,
                        current.ToString(),
                        current,
                        Array.Empty<string>(),
                        string.Empty,
                        hint: null
                    );
                    if (!valid)
                    {
                        row.IsValid = false;
                        _invalidMembers.Add(name);
                    }
                    return row;
                }
                case FieldEditorKind.Text:
                {
                    bool valid = token is null || token.Type is JTokenType.String or JTokenType.Null;
                    FieldRow row = new FieldRow(
                        name,
                        type,
                        kind,
                        TokenToText(token),
                        initialBool: false,
                        Array.Empty<string>(),
                        string.Empty,
                        hint: null
                    );
                    if (!valid)
                    {
                        row.IsValid = false;
                        _invalidMembers.Add(name);
                    }
                    return row;
                }
                case FieldEditorKind.Number:
                {
                    string text = TokenToText(token);
                    bool valid =
                        token is null
                        || (token.Type is JTokenType.Integer or JTokenType.Float && TryParseNumber(type, text, out _));
                    FieldRow row = new FieldRow(
                        name,
                        type,
                        kind,
                        text,
                        initialBool: false,
                        Array.Empty<string>(),
                        string.Empty,
                        hint: null
                    );
                    if (!valid)
                    {
                        row.IsValid = false;
                        _invalidMembers.Add(name);
                    }
                    return row;
                }
                case FieldEditorKind.Enum:
                {
                    string current = EnumNameFromToken(type, token);
                    bool valid = IsValidEnumToken(type, token);
                    List<string> choices = new List<string>(Enum.GetNames(type));
                    if (!choices.Contains(current))
                        choices.Insert(0, current); // 保存されていた値が未定義でも、構築で例外にならないよう選べるままにしておく
                    FieldRow row = new FieldRow(
                        name,
                        type,
                        kind,
                        current,
                        initialBool: false,
                        choices,
                        current,
                        hint: null
                    );
                    if (!valid)
                    {
                        row.IsValid = false;
                        _invalidMembers.Add(name);
                    }
                    return row;
                }
                default:
                    return new FieldRow(
                        name,
                        type,
                        kind,
                        Preview(token),
                        initialBool: false,
                        Array.Empty<string>(),
                        string.Empty,
                        JsonOnlyHint
                    );
            }
        }

        private static FieldEditorKind Classify(Type type, bool writable)
        {
            if (!writable)
                return FieldEditorKind.ReadOnly;
            if (type == typeof(bool))
                return FieldEditorKind.Toggle;
            if (type == typeof(string))
                return FieldEditorKind.Text;
            if (type.IsEnum)
                return FieldEditorKind.Enum;
            if (IsSupportedNumber(type))
                return FieldEditorKind.Number;
            return FieldEditorKind.ReadOnly;
        }

        private static bool IsSupportedNumber(Type type)
        {
            if (type.IsEnum)
                return false;
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryParseNumber(Type type, string text, out JValue? value)
        {
            value = null;
            if (text is null)
                return false;
            text = text.Trim();
            CultureInfo culture = CultureInfo.InvariantCulture;

            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte:
                    if (sbyte.TryParse(text, NumberStyles.Integer, culture, out sbyte i8))
                        value = new JValue(i8);
                    break;
                case TypeCode.Byte:
                    if (byte.TryParse(text, NumberStyles.Integer, culture, out byte u8))
                        value = new JValue(u8);
                    break;
                case TypeCode.Int16:
                    if (short.TryParse(text, NumberStyles.Integer, culture, out short i16))
                        value = new JValue(i16);
                    break;
                case TypeCode.UInt16:
                    if (ushort.TryParse(text, NumberStyles.Integer, culture, out ushort u16))
                        value = new JValue(u16);
                    break;
                case TypeCode.Int32:
                    if (int.TryParse(text, NumberStyles.Integer, culture, out int i32))
                        value = new JValue(i32);
                    break;
                case TypeCode.UInt32:
                    if (uint.TryParse(text, NumberStyles.Integer, culture, out uint u32))
                        value = new JValue(u32);
                    break;
                case TypeCode.Int64:
                    if (long.TryParse(text, NumberStyles.Integer, culture, out long i64))
                        value = new JValue(i64);
                    break;
                case TypeCode.UInt64:
                    if (ulong.TryParse(text, NumberStyles.Integer, culture, out ulong u64))
                        value = new JValue(u64);
                    break;
                case TypeCode.Single:
                    if (
                        float.TryParse(text, NumberStyles.Float, culture, out float f32)
                        && !float.IsNaN(f32)
                        && !float.IsInfinity(f32)
                    )
                        value = new JValue(f32);
                    break;
                case TypeCode.Double:
                    if (
                        double.TryParse(text, NumberStyles.Float, culture, out double f64)
                        && !double.IsNaN(f64)
                        && !double.IsInfinity(f64)
                    )
                        value = new JValue(f64);
                    break;
                case TypeCode.Decimal:
                    if (decimal.TryParse(text, NumberStyles.Float, culture, out decimal dec))
                        value = new JValue(dec);
                    break;
            }

            return value is not null;
        }

        private static string TokenToText(JToken? token)
        {
            if (token is not JValue value || value.Type == JTokenType.Null || value.Value is null)
                return string.Empty;
            return Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static bool IsValidEnumToken(Type enumType, JToken? token)
        {
            if (token is null)
                return true;
            if (token is not JValue value || value.Value is null)
                return false;
            if (value.Type == JTokenType.Integer)
                return true;
            if (value.Type == JTokenType.String)
            {
                string raw = (string)value.Value;
                if (Enum.IsDefined(enumType, raw))
                    return true;
                try
                {
                    _ = Enum.Parse(enumType, raw, ignoreCase: false);
                    return true;
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }

            return false;
        }

        private static string EnumNameFromToken(Type enumType, JToken? token)
        {
            if (token is JValue value && value.Value is not null)
            {
                if (value.Type == JTokenType.Integer)
                    return Enum.ToObject(enumType, value.Value).ToString();
                if (value.Type == JTokenType.String)
                    return (string)value.Value;
            }

            return Enum.ToObject(enumType, 0).ToString();
        }

        private static string Preview(JToken? token)
        {
            if (token is null)
                return string.Empty;
            string text = token.ToString(Formatting.None);
            return text.Length <= PreviewMaxLength ? text : text.Substring(0, PreviewMaxLength) + "…";
        }

        private FieldRow RequireRow(string memberName, FieldEditorKind kind)
        {
            if (memberName is null)
                throw new ArgumentNullException(nameof(memberName));

            foreach (FieldRow row in _rows)
            {
                if (!string.Equals(row.MemberName, memberName, StringComparison.Ordinal))
                    continue;
                if (row.Kind != kind)
                    throw new InvalidOperationException($"Member '{memberName}' is a {row.Kind} field, not {kind}.");
                return row;
            }

            throw new KeyNotFoundException($"No serializable member named '{memberName}' exists on this document.");
        }
    }

    internal interface IFieldsEditor
    {
        VisualElement Root { get; }

        string ToJson();

        bool TryToJson(out string json, out string? error);

        bool HasInvalid { get; }

        event Action Changed;
    }

    internal sealed class FieldEditorView : IFieldsEditor
    {
        internal const string InvalidClassName = "savedata-field-invalid";
        internal const string HintClassName = "savedata-field-hint";

        private readonly FieldEditorModel _model;
        private readonly Dictionary<string, Action<string>> _textSetters = new Dictionary<string, Action<string>>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, Action<bool>> _toggleSetters = new Dictionary<string, Action<bool>>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, Action<string>> _enumSetters = new Dictionary<string, Action<string>>(
            StringComparer.Ordinal
        );

        internal FieldEditorView(FieldEditorModel model)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            Root = new VisualElement();
            foreach (FieldRow row in model.Rows)
                Root.Add(BuildRow(row));
        }

        public VisualElement Root { get; }

        internal FieldEditorModel Model => _model;

        public string ToJson() => _model.ToJson();

        public bool TryToJson(out string json, out string? error)
        {
            if (_model.HasInvalid)
            {
                json = string.Empty;
                error = "Fix the highlighted fields before continuing.";
                return false;
            }

            json = _model.ToJson();
            error = null;
            return true;
        }

        public bool HasInvalid => _model.HasInvalid;

        public event Action? Changed;

        internal static string FieldName(string memberName) => "field-" + memberName;

        internal static string HintName(string memberName) => "field-" + memberName + "-hint";

        internal void SetTextForTests(string memberName, string text) => RequireSetter(_textSetters, memberName)(text);

        internal void SetToggleForTests(string memberName, bool value) =>
            RequireSetter(_toggleSetters, memberName)(value);

        internal void SetEnumForTests(string memberName, string choice) =>
            RequireSetter(_enumSetters, memberName)(choice);

        private static Action<T> RequireSetter<T>(Dictionary<string, Action<T>> setters, string memberName)
        {
            if (setters.TryGetValue(memberName, out Action<T> setter))
                return setter;
            throw new KeyNotFoundException($"No editor of the requested kind exists for member '{memberName}'.");
        }

        private VisualElement BuildRow(FieldRow row)
        {
            string member = row.MemberName;
            switch (row.Kind)
            {
                case FieldEditorKind.Toggle:
                {
                    Toggle toggle = new Toggle(member) { value = row.InitialBool };
                    toggle.name = FieldName(member);
                    toggle.RegisterValueChangedCallback(e => ApplyToggle(member, e.newValue));
                    _toggleSetters[member] = value =>
                    {
                        toggle.SetValueWithoutNotify(value);
                        ApplyToggle(member, value);
                    };
                    return toggle;
                }
                case FieldEditorKind.Text:
                {
                    TextField text = new TextField(member) { value = row.DisplayValue };
                    text.name = FieldName(member);
                    text.RegisterValueChangedCallback(e => ApplyText(member, e.newValue));
                    _textSetters[member] = value =>
                    {
                        text.SetValueWithoutNotify(value);
                        ApplyText(member, value);
                    };
                    return text;
                }
                case FieldEditorKind.Number:
                {
                    TextField number = new TextField(member) { value = row.DisplayValue };
                    number.name = FieldName(member);
                    if (!row.IsValid)
                    {
                        number.EnableInClassList(InvalidClassName, true);
                        SetInvalidStyle(number, true);
                    }
                    number.RegisterValueChangedCallback(e => ApplyNumber(number, member, e.newValue));
                    _textSetters[member] = value =>
                    {
                        number.SetValueWithoutNotify(value);
                        ApplyNumber(number, member, value);
                    };
                    return number;
                }
                case FieldEditorKind.Enum:
                {
                    List<string> choices = new List<string>(row.EnumChoices);
                    int index = choices.IndexOf(row.EnumValue);
                    DropdownField dropdown = new DropdownField(member, choices, index < 0 ? 0 : index);
                    dropdown.name = FieldName(member);
                    dropdown.RegisterValueChangedCallback(e => ApplyEnum(member, e.newValue));
                    _enumSetters[member] = value =>
                    {
                        dropdown.SetValueWithoutNotify(value);
                        ApplyEnum(member, value);
                    };
                    return dropdown;
                }
                default:
                {
                    VisualElement readOnlyRow = new VisualElement();
                    readOnlyRow.name = FieldName(member);
                    readOnlyRow.style.flexDirection = FlexDirection.Row;

                    Label label = new Label(member);
                    label.AddToClassList("savedata-field__label");
                    readOnlyRow.Add(label);

                    Label preview = new Label(row.DisplayValue);
                    preview.style.flexShrink = 1;
                    readOnlyRow.Add(preview);

                    Label hint = new Label(row.Hint ?? string.Empty);
                    hint.name = HintName(member);
                    hint.AddToClassList(HintClassName);
                    hint.style.unityFontStyleAndWeight = FontStyle.Italic;
                    hint.style.marginLeft = 8;
                    readOnlyRow.Add(hint);
                    return readOnlyRow;
                }
            }
        }

        private void ApplyToggle(string member, bool value)
        {
            _model.SetBool(member, value);
            Changed?.Invoke();
        }

        private void ApplyText(string member, string value)
        {
            _model.SetString(member, value);
            Changed?.Invoke();
        }

        private void ApplyNumber(TextField field, string member, string text)
        {
            bool valid = _model.TrySetNumber(member, text);
            field.EnableInClassList(InvalidClassName, !valid);
            SetInvalidStyle(field, !valid);
            Changed?.Invoke();
        }

        private void ApplyEnum(string member, string choice)
        {
            _model.SetEnum(member, choice);
            Changed?.Invoke();
        }

        private static void SetInvalidStyle(TextField field, bool invalid)
        {
            if (invalid)
            {
                Color red = new Color(0.9f, 0.25f, 0.25f);
                field.style.borderTopColor = red;
                field.style.borderBottomColor = red;
                field.style.borderLeftColor = red;
                field.style.borderRightColor = red;
                field.style.borderTopWidth = 1;
                field.style.borderBottomWidth = 1;
                field.style.borderLeftWidth = 1;
                field.style.borderRightWidth = 1;
            }
            else
            {
                field.style.borderTopColor = StyleKeyword.Null;
                field.style.borderBottomColor = StyleKeyword.Null;
                field.style.borderLeftColor = StyleKeyword.Null;
                field.style.borderRightColor = StyleKeyword.Null;
                field.style.borderTopWidth = StyleKeyword.Null;
                field.style.borderBottomWidth = StyleKeyword.Null;
                field.style.borderLeftWidth = StyleKeyword.Null;
                field.style.borderRightWidth = StyleKeyword.Null;
            }
        }
    }

    internal sealed class CollectionFieldsEditor : IFieldsEditor
    {
        internal const string EmptyLabelName = "collection-empty";
        internal const string AddButtonName = "collection-add";
        internal const string RemoveButtonName = "collection-remove";
        internal const string DuplicateWarningName = "collection-dup-warning";

        private const int EntryIndent = 12;
        private const string DefaultNewStringKey = "newEntry";

        private static readonly JsonSerializerSettings _jsonParseSettings = new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None,
        };

        private readonly Type _entityType;
        private readonly Type? _keyType;
        private readonly string? _keyMemberName;
        private readonly bool _keyIsNumeric;
        private readonly VisualElement _entriesContainer;
        private readonly Label _emptyLabel;
        private readonly Button _addButton;
        private readonly string? _defaultEntityJson;
        private readonly List<Entry> _entries = new List<Entry>();
        private bool _hasDuplicate;

        internal CollectionFieldsEditor(string json, Type entityType, Type? keyType)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));
            _entityType = entityType ?? throw new ArgumentNullException(nameof(entityType));
            _keyType = keyType;
            _keyMemberName = ResolveKeyMemberJsonName(entityType);
            _keyIsNumeric = keyType is not null && IsNumericKey(keyType);
            _defaultEntityJson = TryBuildDefaultEntityJson(entityType);

            JObject dictionary = MemoryPackJsonConverter.ParseStrictObject(json);
            ValidateInitialCollectionEntries(dictionary);

            Root = new VisualElement();
            _entriesContainer = new VisualElement();
            Root.Add(_entriesContainer);

            _emptyLabel = new Label(ViewerDisplayNames.EmptyCollectionLabel);
            _emptyLabel.name = EmptyLabelName;
            _emptyLabel.style.unityFontStyleAndWeight = FontStyle.Italic;
            _entriesContainer.Add(_emptyLabel);

            foreach (JProperty property in dictionary.Properties())
            {
                Entry entry = BuildEntry(property.Name, property.Value);
                _entries.Add(entry);
                _entriesContainer.Add(entry.Section);
            }

            _addButton = new Button(AddEntry) { text = ViewerDisplayNames.AddEntryLabel };
            _addButton.name = AddButtonName;
            if (_defaultEntityJson is null)
            {
                _addButton.SetEnabled(false);
                _addButton.tooltip = $"Cannot create a default {ViewerDisplayNames.ShortTypeName(entityType)}.";
            }

            Root.Add(_addButton);

            RecomputeKeys();
        }

        public VisualElement Root { get; }

        public event Action? Changed;

        public bool HasInvalid
        {
            get
            {
                if (_hasDuplicate)
                    return true;
                foreach (Entry entry in _entries)
                {
                    if (entry.Model is not null && entry.Model.HasInvalid)
                        return true;
                }

                return false;
            }
        }

        public string ToJson()
        {
            if (!TryToJson(out string json, out string? error))
                throw new InvalidOperationException(error ?? "Collection has invalid or duplicate entries.");
            return json;
        }

        public bool TryToJson(out string json, out string? error)
        {
            if (_hasDuplicate)
            {
                json = string.Empty;
                error = "Duplicate collection keys are not allowed.";
                return false;
            }

            foreach (Entry entry in _entries)
            {
                if (entry.Model is not null && entry.Model.HasInvalid)
                {
                    json = string.Empty;
                    error = "Fix the highlighted fields before continuing.";
                    return false;
                }
            }

            JObject root = new JObject();
            HashSet<object> seenLogicalKeys = new HashSet<object>(EqualityComparer<object>.Default);
            foreach (Entry entry in _entries)
            {
                object logicalKey = ResolveLogicalKey(entry.DerivedKey);
                if (root.ContainsKey(entry.DerivedKey) || !seenLogicalKeys.Add(logicalKey))
                {
                    json = string.Empty;
                    error = $"Duplicate collection key '{entry.DerivedKey}' is not allowed.";
                    return false;
                }

                if (entry.Model is not null)
                    root[entry.DerivedKey] = JsonConvert.DeserializeObject<JToken>(
                        entry.Model.ToJson(),
                        _jsonParseSettings
                    ) ?? JValue.CreateNull();
                else
                    root[entry.DerivedKey] = entry.RawValue.DeepClone();
            }

            json = root.ToString(Formatting.Indented);
            error = null;
            return true;
        }

        internal static string EntrySectionName(string key) => "collection-entry-" + key;

        internal IReadOnlyList<string> EntryKeysForTests
        {
            get
            {
                List<string> keys = new List<string>(_entries.Count);
                foreach (Entry entry in _entries)
                    keys.Add(entry.DerivedKey);
                return keys;
            }
        }

        internal bool HasDuplicateKeysForTests => _hasDuplicate;

        internal FieldEditorView EntryViewForTests(string key)
        {
            Entry entry = RequireEntry(key);
            return entry.View
                ?? throw new InvalidOperationException($"Collection entry '{key}' has no editable fields.");
        }

        internal FieldEditorModel EntryModelForTests(string key)
        {
            Entry entry = RequireEntry(key);
            return entry.Model
                ?? throw new InvalidOperationException($"Collection entry '{key}' has no editable fields.");
        }

        internal void AddEntryForTests() => AddEntry();

        internal void RemoveEntryForTests(string key) => RemoveEntry(RequireEntry(key));

        private Entry RequireEntry(string key)
        {
            foreach (Entry entry in _entries)
            {
                if (string.Equals(entry.DerivedKey, key, StringComparison.Ordinal))
                    return entry;
            }

            throw new KeyNotFoundException($"No collection entry named '{key}'.");
        }

        private Entry BuildEntry(string key, JToken value)
        {
            VisualElement section = new VisualElement();
            section.name = EntrySectionName(key);
            section.AddToClassList("savedata-viewer__entry-card");

            VisualElement headerRow = new VisualElement();
            headerRow.style.flexDirection = FlexDirection.Row;
            headerRow.style.alignItems = Align.Center;

            Label header = new Label(key);
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            headerRow.Add(header);

            Label duplicateWarning = new Label(ViewerDisplayNames.DuplicateKeyWarning);
            duplicateWarning.name = DuplicateWarningName;
            duplicateWarning.style.marginLeft = 8;
            duplicateWarning.style.color = new Color(0.9f, 0.4f, 0.4f);
            duplicateWarning.style.display = DisplayStyle.None;
            headerRow.Add(duplicateWarning);

            VisualElement spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            headerRow.Add(spacer);

            Entry entry;
            if (!(value is JObject entityJson))
            {
                section.Add(headerRow);
                Label preview = new Label(value is null ? "null" : value.ToString(Formatting.None));
                preview.style.marginLeft = EntryIndent;
                section.Add(preview);
                entry = new Entry(
                    key,
                    model: null,
                    view: null,
                    value ?? JValue.CreateNull(),
                    section,
                    header,
                    duplicateWarning
                );
            }
            else
            {
                FieldEditorModel model = FieldEditorModel.Create(entityJson.ToString(Formatting.Indented), _entityType);
                FieldEditorView view = new FieldEditorView(model);
                view.Changed += OnEntryChanged;
                view.Root.style.marginLeft = EntryIndent;
                section.Add(headerRow);
                section.Add(view.Root);
                entry = new Entry(key, model, view, value, section, header, duplicateWarning);
            }

            Button remove = new Button(() => RemoveEntry(entry)) { text = ViewerDisplayNames.RemoveEntryLabel };
            remove.name = RemoveButtonName;
            headerRow.Add(remove);
            return entry;
        }

        private void AddEntry()
        {
            if (_defaultEntityJson is null)
                return;

            JObject entityJson = JsonConvert.DeserializeObject<JObject>(_defaultEntityJson, _jsonParseSettings)
                ?? new JObject();
            AssignUniqueKey(entityJson);

            Entry entry = BuildEntry(DeriveKey(entityJson), entityJson);
            _entries.Add(entry);
            _entriesContainer.Add(entry.Section);
            RecomputeKeys();
            RaiseChanged();
        }

        private void RemoveEntry(Entry entry)
        {
            if (!_entries.Remove(entry))
                return;

            if (entry.View is not null)
                entry.View.Changed -= OnEntryChanged;
            _entriesContainer.Remove(entry.Section);
            RecomputeKeys();
            RaiseChanged();
        }

        private void OnEntryChanged()
        {
            RecomputeKeys();
            RaiseChanged();
        }

        private void RecomputeKeys()
        {
            Dictionary<object, int> counts = new Dictionary<object, int>(EqualityComparer<object>.Default);
            object[] logicalKeys = new object[_entries.Count];
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                entry.DerivedKey = entry.Model is not null ? DeriveKey(entry.Model) : entry.OriginalKey;
                object logicalKey = ResolveLogicalKey(entry.DerivedKey);
                logicalKeys[i] = logicalKey;
                counts[logicalKey] = counts.TryGetValue(logicalKey, out int count) ? count + 1 : 1;
            }

            _hasDuplicate = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                bool duplicate = counts[logicalKeys[i]] > 1;
                _hasDuplicate |= duplicate;
                entry.RefreshHeader(duplicate);
            }

            _emptyLabel.style.display = _entries.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void ValidateInitialCollectionEntries(JObject dictionary)
        {
            HashSet<object> seenLogicalKeys = new HashSet<object>(EqualityComparer<object>.Default);
            foreach (JProperty property in dictionary.Properties())
            {
                if (property.Value.Type == JTokenType.Null)
                    throw new JsonSerializationException($"Collection entry '{property.Name}' must not be null.");

                object outerLogicalKey;
                if (_keyType is not null)
                {
                    if (
                        !MemoryPackJsonConverter.TryConvertDictionaryKey(
                            property.Name,
                            _keyType,
                            out object? convertedOuter,
                            out string? keyError
                        )
                    )
                    {
                        throw new JsonSerializationException(
                            keyError ?? $"Collection key '{property.Name}' is invalid for '{_keyType.Name}'."
                        );
                    }

                    outerLogicalKey = convertedOuter!;
                }
                else
                {
                    outerLogicalKey = property.Name;
                }

                if (!seenLogicalKeys.Add(outerLogicalKey))
                {
                    throw new JsonSerializationException(
                        $"Duplicate logical collection key '{outerLogicalKey}' (from JSON key '{property.Name}')."
                    );
                }

                if (_keyMemberName is not null && property.Value is JObject entityObj)
                {
                    string innerKeyText = DeriveKey(entityObj);
                    if (_keyType is not null)
                    {
                        if (
                            !MemoryPackJsonConverter.TryConvertDictionaryKey(
                                innerKeyText,
                                _keyType,
                                out object? convertedInner,
                                out string? innerError
                            )
                        )
                        {
                            throw new JsonSerializationException(
                                innerError
                                    ?? $"Entity key '{innerKeyText}' in entry '{property.Name}' is invalid for '{_keyType.Name}'."
                            );
                        }

                        if (!EqualityComparer<object>.Default.Equals(outerLogicalKey, convertedInner!))
                        {
                            throw new JsonSerializationException(
                                $"Entity key '{convertedInner}' does not match dictionary key '{property.Name}'."
                            );
                        }
                    }
                    else if (!string.Equals(property.Name, innerKeyText, StringComparison.Ordinal))
                    {
                        throw new JsonSerializationException(
                            $"Entity key '{innerKeyText}' does not match dictionary key '{property.Name}'."
                        );
                    }
                }
            }
        }

        private object ResolveLogicalKey(string rawKey)
        {
            if (
                _keyType is not null
                && MemoryPackJsonConverter.TryConvertDictionaryKey(rawKey, _keyType, out object? typedKey, out _)
                && typedKey is not null
            )
            {
                return typedKey;
            }

            return rawKey;
        }

        private string DeriveKey(FieldEditorModel model) =>
            _keyMemberName is null ? string.Empty : KeyString(model.GetMemberToken(_keyMemberName));

        private string DeriveKey(JObject entityJson) =>
            _keyMemberName is null ? string.Empty : KeyString(entityJson[_keyMemberName]);

        private static string KeyString(JToken? token)
        {
            if (token is JValue value && value.Value is not null)
                return Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? string.Empty;
            return string.Empty;
        }

        private void AssignUniqueKey(JObject entityJson)
        {
            if (_keyMemberName is null)
                return;

            HashSet<string> existing = new HashSet<string>(StringComparer.Ordinal);
            foreach (Entry entry in _entries)
                existing.Add(entry.DerivedKey);

            if (_keyIsNumeric && _keyType is not null)
            {
                if (Type.GetTypeCode(_keyType) == TypeCode.UInt64)
                {
                    ulong max = 0;
                    bool any = false;
                    foreach (string key in existing)
                    {
                        if (
                            ulong.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsed)
                            && (!any || parsed > max)
                        )
                        {
                            max = parsed;
                            any = true;
                        }
                    }

                    ulong next = !any ? 0UL : (max < ulong.MaxValue ? max + 1UL : FindFirstUnusedUInt64(existing));
                    entityJson[_keyMemberName] = new JValue(next);
                    return;
                }

                GetNumericKeyBounds(_keyType, out long minAllowed, out long maxAllowed);
                long signedMax = -1;
                bool anySigned = false;
                foreach (string key in existing)
                {
                    if (
                        long.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
                        && parsed >= minAllowed
                        && parsed <= maxAllowed
                    )
                    {
                        if (!anySigned || parsed > signedMax)
                        {
                            signedMax = parsed;
                            anySigned = true;
                        }
                    }
                }

                long nextSigned;
                if (!anySigned || signedMax < 0)
                    nextSigned = 0;
                else if (signedMax < maxAllowed)
                    nextSigned = signedMax + 1;
                else
                    nextSigned = FindFirstUnusedInt64(existing, minAllowed, maxAllowed);

                entityJson[_keyMemberName] = new JValue(nextSigned);
                return;
            }

            if (_keyType == typeof(string))
            {
                string candidate = DefaultNewStringKey;
                int suffix = 2;
                while (existing.Contains(candidate))
                    candidate = DefaultNewStringKey + suffix++;
                entityJson[_keyMemberName] = new JValue(candidate);
            }
        }

        private static void GetNumericKeyBounds(Type keyType, out long min, out long max)
        {
            switch (Type.GetTypeCode(keyType))
            {
                case TypeCode.SByte:
                    min = sbyte.MinValue;
                    max = sbyte.MaxValue;
                    return;
                case TypeCode.Byte:
                    min = byte.MinValue;
                    max = byte.MaxValue;
                    return;
                case TypeCode.Int16:
                    min = short.MinValue;
                    max = short.MaxValue;
                    return;
                case TypeCode.UInt16:
                    min = ushort.MinValue;
                    max = ushort.MaxValue;
                    return;
                case TypeCode.Int32:
                    min = int.MinValue;
                    max = int.MaxValue;
                    return;
                case TypeCode.UInt32:
                    min = uint.MinValue;
                    max = uint.MaxValue;
                    return;
                case TypeCode.Int64:
                    min = long.MinValue;
                    max = long.MaxValue;
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "Unsupported numeric key type.");
            }
        }

        private static long FindFirstUnusedInt64(HashSet<string> existing, long minAllowed, long maxAllowed)
        {
            for (long candidate = 0; candidate <= maxAllowed; candidate++)
            {
                if (!existing.Contains(candidate.ToString(CultureInfo.InvariantCulture)))
                    return candidate;
                if (candidate == long.MaxValue)
                    break;
            }

            for (long candidate = -1; candidate >= minAllowed; candidate--)
            {
                if (!existing.Contains(candidate.ToString(CultureInfo.InvariantCulture)))
                    return candidate;
                if (candidate == long.MinValue)
                    break;
            }

            throw new InvalidOperationException("No unused numeric key values remain in range.");
        }

        private static ulong FindFirstUnusedUInt64(HashSet<string> existing)
        {
            for (ulong candidate = 0; candidate < ulong.MaxValue; candidate++)
            {
                if (!existing.Contains(candidate.ToString(CultureInfo.InvariantCulture)))
                    return candidate;
            }

            throw new InvalidOperationException("No unused numeric key values remain in range.");
        }

        private static bool IsNumericKey(Type keyType)
        {
            switch (Type.GetTypeCode(keyType))
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    return true;
                default:
                    return false;
            }
        }

        private static string? ResolveKeyMemberJsonName(Type entityType)
        {
            const BindingFlags declaredInstance =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

            string? memberName = null;
            foreach (PropertyInfo property in entityType.GetProperties(declaredInstance))
            {
                if (property.IsDefined(typeof(PlayerDataKeyAttribute), inherit: false))
                {
                    memberName = property.Name;
                    break;
                }
            }

            if (memberName is null)
            {
                foreach (FieldInfo field in entityType.GetFields(declaredInstance))
                {
                    if (field.IsDefined(typeof(PlayerDataKeyAttribute), inherit: false))
                    {
                        memberName = field.Name;
                        break;
                    }
                }
            }

            if (memberName is null)
                return null;

            try
            {
                JsonObjectContract contract = MemoryPackJsonConverter.ResolveObjectContract(entityType);
                foreach (JsonProperty property in contract.Properties)
                {
                    if (string.Equals(property.UnderlyingName, memberName, StringComparison.Ordinal))
                        return property.PropertyName ?? memberName;
                }
            }
            catch (InvalidOperationException)
            {
                // オブジェクトコントラクトに解決できない型はメンバー名をそのまま使う
            }
            catch (JsonException)
            {
                // JSON 契約解決に失敗した場合もメンバー名をそのまま使う
            }

            return memberName;
        }

        private static string? TryBuildDefaultEntityJson(Type entityType)
        {
            return ViewerDisplayNames.TryCreateDefaultJson(entityType, out string json, out _) ? json : null;
        }

        private void RaiseChanged() => Changed?.Invoke();

        private sealed class Entry
        {
            private readonly Label _header;
            private readonly Label _duplicateWarning;

            public Entry(
                string originalKey,
                FieldEditorModel? model,
                FieldEditorView? view,
                JToken rawValue,
                VisualElement section,
                Label header,
                Label duplicateWarning
            )
            {
                OriginalKey = originalKey;
                DerivedKey = originalKey;
                Model = model;
                View = view;
                RawValue = rawValue;
                Section = section;
                _header = header;
                _duplicateWarning = duplicateWarning;
            }

            public string OriginalKey { get; }

            public string DerivedKey { get; set; }

            public FieldEditorModel? Model { get; }

            public FieldEditorView? View { get; }

            public JToken RawValue { get; }

            public VisualElement Section { get; }

            public void RefreshHeader(bool duplicate)
            {
                _header.text = string.IsNullOrEmpty(DerivedKey) ? "(empty key)" : DerivedKey;
                _duplicateWarning.style.display = duplicate ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
    }
}
