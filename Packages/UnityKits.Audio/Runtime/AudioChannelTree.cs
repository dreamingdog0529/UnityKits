using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityKits.Audio
{
    // 定義の入れ子をたどり、各チャンネルへ親とパスを結び付ける
    internal static class AudioChannelTree
    {
        public static IReadOnlyList<AudioChannelNode> Bind(object root, Action<AudioChannelNode> bindNode)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            if (bindNode == null)
            {
                throw new ArgumentNullException(nameof(bindNode));
            }

            var channels = new List<AudioChannelNode>();
            BindChildren(root, null!, null!, bindNode, channels);
            return channels;
        }

        // 逆引きはドット区切りの完全パスで引く。入れ子では葉の名前が重なり得るため、葉の名前だけでは引けない
        public static bool TryFind(IReadOnlyList<AudioChannelNode> channels, string path, out AudioChannelNode channel)
        {
            foreach (var candidate in channels)
            {
                if (string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    channel = candidate;
                    return true;
                }
            }

            channel = null!;
            return false;
        }

        private static void BindChildren(object owner, AudioChannelNode parent, string parentPath, Action<AudioChannelNode> bindNode, List<AudioChannelNode> channels)
        {
            foreach (var property in owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetMethod == null || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (!typeof(AudioChannelNode).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                var node = (AudioChannelNode)property.GetValue(owner);
                if (node == null)
                {
                    throw new InvalidOperationException($"チャンネルのプロパティ '{property.Name}' が null です");
                }

                if (node.IsBound)
                {
                    throw new InvalidOperationException($"チャンネル '{node.Path}' は既に結び付いています。同じインスタンスを複数の場所へ置けません");
                }

                var path = parentPath == null ? property.Name : parentPath + "." + property.Name;
                node.BindIdentity(property.Name, path, parent);
                bindNode(node);
                channels.Add(node);
                BindChildren(node, node, path, bindNode, channels);
            }
        }
    }
}
