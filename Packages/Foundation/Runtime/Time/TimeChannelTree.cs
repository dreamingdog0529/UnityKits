using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityKits.Foundation.Time
{
    internal static class TimeChannelTree
    {
        public static (TimeChannel[] AllChannels, TimeChannel[] RootChannels, Dictionary<string, TimeChannel> ByPath) Build(object root)
        {
            var entries = new List<ChannelEntry>();
            var visited = new HashSet<TimeChannel>();
            var byPath = new Dictionary<string, TimeChannel>(StringComparer.OrdinalIgnoreCase);
            var rootChildren = new List<TimeChannel>();

            CollectChildren(root, parent: null, parentPath: null, entries, visited, byPath, rootChildren);

            var allChannels = new TimeChannel[entries.Count];
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var children = entry.Children.Count == 0 ? Array.Empty<TimeChannel>() : entry.Children.ToArray();
                entry.Channel.Attach(entry.Name, entry.Path, entry.Parent, children, initialGlobalPaused: false);
                allChannels[i] = entry.Channel;
            }

            var roots = rootChildren.Count == 0 ? Array.Empty<TimeChannel>() : rootChildren.ToArray();
            return (allChannels, roots, byPath);
        }

        private static void CollectChildren(object owner, TimeChannel? parent, string? parentPath, List<ChannelEntry> entries, HashSet<TimeChannel> visited, Dictionary<string, TimeChannel> byPath, List<TimeChannel> directChildren)
        {
            var ownerType = owner.GetType();
            var properties = ownerType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

            for (var i = 0; i < properties.Length; i++)
            {
                var property = properties[i];

                // TimeChannel 自身が公開する Parent などのプロパティは子チャネルではないため除外する。
                if (property.DeclaringType == typeof(TimeChannel))
                {
                    continue;
                }

                if (property.GetMethod is null || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (!typeof(TimeChannel).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                var channel = (TimeChannel?)property.GetValue(owner);
                if (channel is null)
                {
                    throw new InvalidOperationException($"Channel property '{ownerType.FullName}.{property.Name}' returned null.");
                }

                if (channel.IsAttached || !visited.Add(channel))
                {
                    throw new InvalidOperationException($"Channel '{property.Name}' on '{ownerType.FullName}' is already attached to a tree.");
                }

                var path = parentPath is null ? property.Name : parentPath + "." + property.Name;
                if (byPath.ContainsKey(path))
                {
                    throw new InvalidOperationException($"Duplicate channel path '{path}' on '{ownerType.FullName}'.");
                }

                byPath.Add(path, channel);
                directChildren.Add(channel);

                var childList = new List<TimeChannel>();
                entries.Add(new ChannelEntry(channel, property.Name, path, parent, childList));

                if (channel.GetType() != typeof(TimeChannel))
                {
                    CollectChildren(channel, channel, path, entries, visited, byPath, childList);
                }
            }
        }

        private readonly struct ChannelEntry
        {
            public ChannelEntry(TimeChannel channel, string name, string path, TimeChannel? parent, List<TimeChannel> children)
            {
                Channel = channel;
                Name = name;
                Path = path;
                Parent = parent;
                Children = children;
            }

            public TimeChannel Channel { get; }

            public string Name { get; }

            public string Path { get; }

            public TimeChannel? Parent { get; }

            public List<TimeChannel> Children { get; }
        }
    }
}
