using System;
using System.Collections.Generic;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Editor
{
    public enum SaveTreeNodeKind
    {
        Group,
        Save,
        LiveSession,
        Document,
        LiveDocument,
    }

    public sealed class SaveTreeNode
    {
        internal SaveTreeNode(
            int id,
            string displayName,
            SaveTreeNodeKind kind,
            IReadOnlyList<SaveTreeNode> children,
            SaveLocation? location,
            string? storageKey,
            string? sessionName,
            string? propertyName,
            DocumentState? state = null,
            long? registrationId = null,
            SaveStamp? stamp = null
        )
        {
            Id = id;
            DisplayName = displayName;
            Kind = kind;
            Children = children;
            Location = location;
            StorageKey = storageKey;
            SessionName = sessionName;
            PropertyName = propertyName;
            State = state;
            RegistrationId = registrationId;
            Stamp = stamp;
        }

        public int Id { get; }

        public string DisplayName { get; }

        public SaveTreeNodeKind Kind { get; }

        public IReadOnlyList<SaveTreeNode> Children { get; }

        public SaveLocation? Location { get; }

        public string? StorageKey { get; }

        public string? SessionName { get; }

        public string? PropertyName { get; }

        public DocumentState? State { get; }

        public long? RegistrationId { get; }

        public SaveStamp? Stamp { get; }

        public bool IsSelectableForDetail => Kind is SaveTreeNodeKind.Document or SaveTreeNodeKind.LiveDocument;
    }

    public sealed class SaveTreeLiveSession
    {
        public SaveTreeLiveSession(long registrationId, string name, IReadOnlyList<LiveDocumentDescriptor> documents)
        {
            if (registrationId <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(registrationId),
                    registrationId,
                    "Registration id must be positive."
                );
            RegistrationId = registrationId;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Documents = documents ?? throw new ArgumentNullException(nameof(documents));
        }

        public long RegistrationId { get; }

        public string Name { get; }

        public IReadOnlyList<LiveDocumentDescriptor> Documents { get; }
    }

    public static class SaveTreeModel
    {
        public const string PlayingNowLabel = "Playing now";

        public const string RootSaveLabel = "(root)";

        public static IReadOnlyList<SaveTreeNode> Build(
            string rootDirectory,
            IReadOnlyList<LoadedSave> saves,
            IReadOnlyList<SaveTreeLiveSession> liveSessions
        )
        {
            if (rootDirectory is null)
                throw new ArgumentNullException(nameof(rootDirectory));
            if (saves is null)
                throw new ArgumentNullException(nameof(saves));
            if (liveSessions is null)
                throw new ArgumentNullException(nameof(liveSessions));

            int nextId = 0;
            List<SaveTreeNode> groups = new List<SaveTreeNode>();

            List<SaveTreeNode> saveNodes = new List<SaveTreeNode>(saves.Count);
            foreach (LoadedSave save in saves)
                saveNodes.Add(BuildSaveNode(rootDirectory, save, ref nextId));
            groups.Add(
                new SaveTreeNode(
                    nextId++,
                    ViewerDisplayNames.SavedFilesLabel,
                    SaveTreeNodeKind.Group,
                    saveNodes,
                    location: null,
                    storageKey: null,
                    sessionName: null,
                    propertyName: null
                )
            );

            if (liveSessions.Count > 0)
            {
                List<SaveTreeNode> sessionNodes = new List<SaveTreeNode>(liveSessions.Count);
                foreach (SaveTreeLiveSession session in liveSessions)
                    sessionNodes.Add(BuildLiveSessionNode(session, ref nextId));
                groups.Add(
                    new SaveTreeNode(
                        nextId++,
                        PlayingNowLabel,
                        SaveTreeNodeKind.Group,
                        sessionNodes,
                        location: null,
                        storageKey: null,
                        sessionName: null,
                        propertyName: null
                    )
                );
            }

            return groups;
        }

        private static SaveTreeNode BuildSaveNode(string rootDirectory, LoadedSave save, ref int nextId)
        {
            List<SaveTreeNode> documents = new List<SaveTreeNode>(save.Documents.Count);
            foreach (DocumentEntry entry in save.Documents)
            {
                documents.Add(
                    new SaveTreeNode(
                        nextId++,
                        ViewerDisplayNames.DocumentDisplayName(
                            entry.StorageKey,
                            entry.Descriptor?.PropertyName,
                            entry.Descriptor?.DocumentType.Name
                        ),
                        SaveTreeNodeKind.Document,
                        Array.Empty<SaveTreeNode>(),
                        save.Location,
                        entry.StorageKey,
                        sessionName: null,
                        propertyName: null,
                        entry.State,
                        registrationId: null,
                        stamp: save.Stamp
                    )
                );
            }

            return new SaveTreeNode(
                nextId++,
                SaveDisplayName(rootDirectory, save.Location),
                SaveTreeNodeKind.Save,
                documents,
                save.Location,
                storageKey: null,
                sessionName: null,
                propertyName: null,
                state: null,
                registrationId: null,
                stamp: save.Stamp
            );
        }

        private static SaveTreeNode BuildLiveSessionNode(SaveTreeLiveSession session, ref int nextId)
        {
            List<SaveTreeNode> documents = new List<SaveTreeNode>(session.Documents.Count);
            foreach (LiveDocumentDescriptor descriptor in session.Documents)
            {
                documents.Add(
                    new SaveTreeNode(
                        nextId++,
                        descriptor.PropertyName,
                        SaveTreeNodeKind.LiveDocument,
                        Array.Empty<SaveTreeNode>(),
                        location: null,
                        storageKey: null,
                        session.Name,
                        descriptor.PropertyName,
                        state: null,
                        registrationId: session.RegistrationId
                    )
                );
            }

            return new SaveTreeNode(
                nextId++,
                session.Name,
                SaveTreeNodeKind.LiveSession,
                documents,
                location: null,
                storageKey: null,
                session.Name,
                propertyName: null,
                state: null,
                registrationId: session.RegistrationId
            );
        }

        private static string SaveDisplayName(string rootDirectory, SaveLocation location)
        {
            string root = Normalize(rootDirectory);
            string directory = Normalize(location.Directory);
            if (string.Equals(directory, root, StringComparison.Ordinal))
                return RootSaveLabel;

            string prefix = root + "/";
            if (directory.StartsWith(prefix, StringComparison.Ordinal))
                return directory.Substring(prefix.Length);

            return directory;
        }

        private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
    }
}
