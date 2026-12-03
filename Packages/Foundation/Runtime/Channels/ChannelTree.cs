using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityKits.Foundation.Channels
{
    // 定義の入れ子をたどり、各チャンネルへ親とパスを結び付ける
    public static class ChannelTree
    {
        public static IReadOnlyList<TNode> Bind<TNode>(object root, Action<TNode> bindNode)
            where TNode : ChannelNodeBase
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            if (bindNode == null)
            {
                throw new ArgumentNullException(nameof(bindNode));
            }

            var channels = new List<TNode>();
            BindChildren(root, null, null, bindNode, channels);
            return channels;
        }

        // 逆引きはドット区切りの完全パスで引く。入れ子では葉の名前が重なり得るため、葉の名前だけでは引けない
        public static bool TryFind<TNode>(IReadOnlyList<TNode> channels, string path, out TNode channel)
            where TNode : ChannelNodeBase
        {
            foreach (var candidate in channels)
            {
                if (string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    channel = candidate;
                    return true;
                }
            }

            channel = null;
            return false;
        }

        private static void BindChildren<TNode>(object owner, TNode parent, string parentPath, Action<TNode> bindNode, List<TNode> channels)
            where TNode : ChannelNodeBase
        {
            foreach (var property in owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetMethod == null || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (!typeof(TNode).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                var node = (TNode)property.GetValue(owner);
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
