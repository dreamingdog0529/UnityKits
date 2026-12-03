using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityKits.Foundation.Time
{
    // 定義の入れ子をたどり、各チャンネルへ親とパスと状態を結び付ける
    internal static class TimeChannelTree
    {
        public static IReadOnlyList<TimeChannelNode> Bind(object root, ITimeService service)
        {
            var channels = new List<TimeChannelNode>();
            BindChildren(root, null, null, service, channels);
            return channels;
        }

        private static void BindChildren(object owner, TimeChannelNode parent, string parentPath, ITimeService service, List<TimeChannelNode> channels)
        {
            foreach (var property in owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetMethod == null || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (!typeof(TimeChannelNode).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                var node = (TimeChannelNode)property.GetValue(owner);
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
                node.BindState(service.GetChannel(node));
                channels.Add(node);
                BindChildren(node, node, path, service, channels);
            }
        }
    }
}
