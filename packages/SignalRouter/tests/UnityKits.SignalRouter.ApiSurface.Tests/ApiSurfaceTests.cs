using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityKits.SignalRouter.Http;

namespace UnityKits.SignalRouter.ApiSurface.Tests
{
    [TestFixture]
    public sealed class ApiSurfaceTests
    {
        [Test]
        public void SignalRouterCore_MatchesBaseline() => AssertAssemblyMatchesBaseline(typeof(SignalHost).Assembly);

        [Test]
        public void SignalRouterHttp_MatchesBaseline() =>
            AssertAssemblyMatchesBaseline(typeof(SignalHttpServer).Assembly);

        [Test]
        public void SignalRouterR3_MatchesBaseline() =>
            AssertAssemblyMatchesBaseline(typeof(SignalRouterR3Extensions).Assembly);

        private static void AssertAssemblyMatchesBaseline(Assembly assembly)
        {
            var name = assembly.GetName().Name!;
            var actual = Render(assembly);
            var baselinePath = Path.Combine(FindBaselinesDirectory(), name + ".txt");

            if (
                string.Equals(
                    Environment.GetEnvironmentVariable("SIGNALROUTER_UPDATE_API_BASELINES"),
                    "1",
                    StringComparison.Ordinal
                )
            )
            {
                Directory.CreateDirectory(Path.GetDirectoryName(baselinePath)!);
                File.WriteAllText(baselinePath, actual, Encoding.UTF8);
                Assert.Fail(
                    "Updated API surface baseline for "
                        + name
                        + ". Unset SIGNALROUTER_UPDATE_API_BASELINES and re-run tests."
                );
            }

            Assert.That(File.Exists(baselinePath), Is.True, "Missing baseline file: " + baselinePath);
            var expected = File.ReadAllText(baselinePath, Encoding.UTF8)
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.That(
                actual.Replace("\r\n", "\n", StringComparison.Ordinal),
                Is.EqualTo(expected),
                "Public API surface of " + name + " changed."
            );
        }

        private static string Render(Assembly assembly)
        {
            var sb = new StringBuilder();
            sb.Append("# API surface of ").AppendLine(assembly.GetName().Name);

            var types = assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray();

            foreach (var type in types)
            {
                sb.AppendLine();
                sb.Append(KindOf(type)).Append(' ').AppendLine(FormatType(type));

                if (type.IsEnum)
                {
                    foreach (var name in Enum.GetNames(type).OrderBy(n => n, StringComparer.Ordinal))
                    {
                        sb.Append("  ").AppendLine(name);
                    }

                    continue;
                }

                foreach (
                    var field in type.GetFields(
                            BindingFlags.Public
                                | BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.DeclaredOnly
                        )
                        .OrderBy(f => f.Name, StringComparer.Ordinal)
                )
                {
                    if (field.IsLiteral && !field.IsInitOnly)
                    {
                        sb.Append("  const ")
                            .Append(field.Name)
                            .Append(" : ")
                            .Append(FormatType(field.FieldType))
                            .Append(" = ")
                            .AppendLine(FormatConstantValue(field.GetRawConstantValue()));
                    }
                    else
                    {
                        sb.Append("  field ").Append(field.Name).Append(" : ").AppendLine(FormatType(field.FieldType));
                    }
                }

                foreach (
                    var prop in type.GetProperties(
                            BindingFlags.Public
                                | BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.DeclaredOnly
                        )
                        .OrderBy(p => p.Name, StringComparer.Ordinal)
                )
                {
                    sb.Append("  property ").Append(prop.Name).Append(" : ").AppendLine(FormatType(prop.PropertyType));
                }

                foreach (
                    var evt in type.GetEvents(
                            BindingFlags.Public
                                | BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.DeclaredOnly
                        )
                        .OrderBy(e => e.Name, StringComparer.Ordinal)
                )
                {
                    sb.Append("  event ").Append(evt.Name).Append(" : ").AppendLine(FormatType(evt.EventHandlerType!));
                }

                foreach (
                    var ctor in type.GetConstructors(
                            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
                        )
                        .OrderBy(c => FormatParameters(c.GetParameters()), StringComparer.Ordinal)
                )
                {
                    sb.Append("  ctor(").Append(FormatParameters(ctor.GetParameters())).AppendLine(")");
                }

                foreach (
                    var method in type.GetMethods(
                            BindingFlags.Public
                                | BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.DeclaredOnly
                        )
                        .Where(m => !m.IsSpecialName)
                        .OrderBy(m => m.Name, StringComparer.Ordinal)
                        .ThenBy(m => FormatParameters(m.GetParameters()), StringComparer.Ordinal)
                )
                {
                    sb.Append("  method ")
                        .Append(method.Name)
                        .Append('(')
                        .Append(FormatParameters(method.GetParameters()))
                        .Append(") : ")
                        .AppendLine(FormatType(method.ReturnType));
                }

                foreach (
                    var op in type.GetMethods(
                            BindingFlags.Public
                                | BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.DeclaredOnly
                        )
                        .Where(m => m.IsSpecialName && m.Name.StartsWith("op_", StringComparison.Ordinal))
                        .OrderBy(m => m.Name, StringComparer.Ordinal)
                        .ThenBy(m => FormatParameters(m.GetParameters()), StringComparer.Ordinal)
                )
                {
                    sb.Append("  operator ")
                        .Append(op.Name)
                        .Append('(')
                        .Append(FormatParameters(op.GetParameters()))
                        .Append(") : ")
                        .AppendLine(FormatType(op.ReturnType));
                }
            }

            return sb.ToString();
        }

        private static string FormatConstantValue(object? value) =>
            value switch
            {
                null => "null",
                string s => "\""
                    + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
                    + "\"",
                bool b => b ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty,
            };

        private static string KindOf(Type type)
        {
            if (type.IsInterface)
            {
                return "interface";
            }

            if (type.IsEnum)
            {
                return "enum";
            }

            if (type.IsValueType)
            {
                return "struct";
            }

            if (type.IsAbstract && type.IsSealed)
            {
                return "static class";
            }

            if (type.IsAbstract)
            {
                return "abstract class";
            }

            return type.IsSealed ? "sealed class" : "class";
        }

        private static string FormatParameters(ParameterInfo[] parameters) =>
            string.Join(", ", parameters.Select(p => FormatType(p.ParameterType) + " " + p.Name));

        private static string FormatType(Type type)
        {
            if (type.IsByRef)
            {
                return FormatType(type.GetElementType()!) + "&";
            }

            if (type.IsGenericType)
            {
                var defName = type.GetGenericTypeDefinition().FullName ?? type.Name;
                var tick = defName.IndexOf('`', StringComparison.Ordinal);
                if (tick >= 0)
                {
                    defName = defName.Substring(0, tick);
                }

                return defName + "<" + string.Join(", ", type.GetGenericArguments().Select(FormatType)) + ">";
            }

            return type.FullName ?? type.Name;
        }

        private static string FindBaselinesDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current is not null)
            {
                var candidate = Path.Combine(
                    current.FullName,
                    "packages",
                    "SignalRouter",
                    "tests",
                    "UnityKits.SignalRouter.ApiSurface.Tests",
                    "Baselines"
                );
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                current = current.Parent;
            }

            throw new InvalidOperationException("Could not locate ApiSurface Baselines directory.");
        }
    }
}
