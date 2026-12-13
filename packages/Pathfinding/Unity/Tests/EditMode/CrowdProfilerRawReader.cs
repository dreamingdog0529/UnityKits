using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class CrowdProfilerRawReader
    {
        public sealed class ExtractedGcEvent
        {
            public int Frame;
            public string ThreadName = string.Empty;
            public long Bytes;
            public long SpanId;
            public string Attribution = "unknown";
            public string ProvenExternalParent = string.Empty;
            public string ParentChain = string.Empty;
            public bool InsideInjectionProbe;
        }

        public sealed class ExtractedProbeSummary
        {
            public long SpanId;
            public int Frame;
            public string ThreadName = string.Empty;
            public long GcBytes;
            public int GcCount;
            public string ParentChain = string.Empty;
        }

        public sealed class ExtractedProfileResult
        {
            public int FirstFrame;
            public int LastFrame;
            public int FrameCount;
            public List<ExtractedGcEvent> Events = new List<ExtractedGcEvent>();
            public List<ExtractedProbeSummary> Probes = new List<ExtractedProbeSummary>();
        }

        private struct StackEntry
        {
            public string Name;
            public long SpanId;
            public int RemainingChildren;
            public bool IsInjectionProbe;
            public int ProbeSummaryIndex;
        }

        [Test]
        public void ExtractPathBFromEnvironment()
        {
            var rawPath = Environment.GetEnvironmentVariable("CROWD_RAW_PROFILE_IN");
            var outPath = Environment.GetEnvironmentVariable("CROWD_RAW_EXTRACT_OUT");
            if (string.IsNullOrWhiteSpace(rawPath) || string.IsNullOrWhiteSpace(outPath))
            {
                Assert.Pass("CROWD_RAW_PROFILE_IN / CROWD_RAW_EXTRACT_OUT not set; skipping standalone extraction.");
                return;
            }

            Assert.That(File.Exists(rawPath), Is.True, $"Raw profile file not found: {rawPath}");
            var result = ExtractRawProfile(rawPath);
            WriteJson(result, outPath);
            Assert.That(result.FrameCount, Is.GreaterThan(0), "Loaded raw profile contained 0 frames.");
        }

        public static ExtractedProfileResult ExtractRawProfile(string rawFilePath)
        {
            ProfilerDriver.ClearAllFrames();
            var loaded = ProfilerDriver.LoadProfile(rawFilePath, false);
            if (!loaded)
            {
                throw new InvalidOperationException($"ProfilerDriver.LoadProfile failed for: {rawFilePath}");
            }

            var result = new ExtractedProfileResult
            {
                FirstFrame = ProfilerDriver.firstFrameIndex,
                LastFrame = ProfilerDriver.lastFrameIndex,
            };

            if (result.FirstFrame < 0 || result.LastFrame < result.FirstFrame)
            {
                return result;
            }

            result.FrameCount = result.LastFrame - result.FirstFrame + 1;
            var stack = new List<StackEntry>(64);

            for (var frame = result.FirstFrame; frame <= result.LastFrame; frame++)
            {
                for (var threadIdx = 0; ; threadIdx++)
                {
                    using var frameData = ProfilerDriver.GetRawFrameDataView(frame, threadIdx);
                    if (frameData == null || !frameData.valid)
                    {
                        break;
                    }

                    var threadName = frameData.threadName ?? string.Empty;
                    var sampleCount = frameData.sampleCount;
                    stack.Clear();

                    for (var i = 0; i < sampleCount; i++)
                    {
                        while (stack.Count > 0 && stack[stack.Count - 1].RemainingChildren <= 0)
                        {
                            stack.RemoveAt(stack.Count - 1);
                        }

                        if (stack.Count > 0)
                        {
                            var parent = stack[stack.Count - 1];
                            parent.RemainingChildren--;
                            stack[stack.Count - 1] = parent;
                        }

                        var name = frameData.GetSampleName(i) ?? string.Empty;
                        var childrenCount = frameData.GetSampleChildrenCount(i);
                        var metaCount = frameData.GetSampleMetadataCount(i);

                        long spanId = 0L;
                        var isProbe = string.Equals(name, "Crowd.InjectionProbe", StringComparison.Ordinal);
                        var isCrowdMarker =
                            name.StartsWith("Crowd.", StringComparison.Ordinal)
                            || name.StartsWith("HpaStar.", StringComparison.Ordinal);

                        if (isCrowdMarker && metaCount > 0)
                        {
                            spanId = frameData.GetSampleMetadataAsLong(i, 0);
                        }

                        var probeIdx = -1;
                        if (isProbe)
                        {
                            probeIdx = result.Probes.Count;
                            result.Probes.Add(
                                new ExtractedProbeSummary
                                {
                                    SpanId = spanId,
                                    Frame = frame,
                                    ThreadName = threadName,
                                    GcBytes = 0L,
                                    GcCount = 0,
                                    ParentChain = BuildParentChain(stack),
                                }
                            );
                        }

                        if (string.Equals(name, "GC.Alloc", StringComparison.Ordinal))
                        {
                            var allocBytes = metaCount > 0 ? frameData.GetSampleMetadataAsLong(i, 0) : 0L;
                            var activeSpanId = 0L;
                            var insideTarget = false;
                            var insideBackgroundProbe = false;
                            var insideProbe = false;
                            var activeProbeIdx = -1;

                            for (var s = stack.Count - 1; s >= 0; s--)
                            {
                                var entry = stack[s];
                                if (entry.IsInjectionProbe && activeProbeIdx < 0)
                                {
                                    insideProbe = true;
                                    activeProbeIdx = entry.ProbeSummaryIndex;
                                }

                                if (entry.SpanId != 0L && activeSpanId == 0L)
                                {
                                    activeSpanId = entry.SpanId;
                                }

                                if (string.Equals(entry.Name, "Crowd.BackgroundProbe", StringComparison.Ordinal))
                                {
                                    insideBackgroundProbe = true;
                                }
                                else if (
                                    entry.Name.StartsWith("Crowd.", StringComparison.Ordinal)
                                    || entry.Name.StartsWith("HpaStar.", StringComparison.Ordinal)
                                )
                                {
                                    insideTarget = true;
                                }
                            }

                            var isMain = string.Equals(threadName, "Main Thread", StringComparison.Ordinal);
                            string attribution;
                            var provenExternal = string.Empty;
                            if (insideBackgroundProbe)
                            {
                                attribution = "background_proven";
                                provenExternal = "Crowd.BackgroundProbe";
                            }
                            else if (insideTarget)
                            {
                                attribution = isMain ? "target_main" : "target_job";
                            }
                            else if (stack.Count > 0)
                            {
                                var rootName = stack[0].Name;
                                if (
                                    rootName.StartsWith("Editor", StringComparison.Ordinal)
                                    || rootName.StartsWith("Profiler", StringComparison.Ordinal)
                                    || rootName.StartsWith("PlayerLoop", StringComparison.Ordinal)
                                    || rootName.StartsWith("Test", StringComparison.Ordinal)
                                )
                                {
                                    attribution = "background_proven";
                                    provenExternal = BuildParentChain(stack);
                                }
                                else
                                {
                                    attribution = "unknown";
                                }
                            }
                            else
                            {
                                attribution = "unknown";
                            }

                            if (activeProbeIdx >= 0)
                            {
                                result.Probes[activeProbeIdx].GcBytes += allocBytes;
                                result.Probes[activeProbeIdx].GcCount += 1;
                            }

                            result.Events.Add(
                                new ExtractedGcEvent
                                {
                                    Frame = frame,
                                    ThreadName = threadName,
                                    Bytes = allocBytes,
                                    SpanId = activeSpanId,
                                    Attribution = attribution,
                                    ProvenExternalParent = provenExternal,
                                    ParentChain = BuildParentChain(stack),
                                    InsideInjectionProbe = insideProbe,
                                }
                            );
                        }

                        if (childrenCount > 0)
                        {
                            stack.Add(
                                new StackEntry
                                {
                                    Name = name,
                                    SpanId = spanId,
                                    RemainingChildren = childrenCount,
                                    IsInjectionProbe = isProbe,
                                    ProbeSummaryIndex = probeIdx,
                                }
                            );
                        }
                    }
                }
            }

            return result;
        }

        private static string BuildParentChain(List<StackEntry> stack)
        {
            if (stack.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder(128);
            for (var i = 0; i < stack.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(" > ");
                }

                sb.Append(stack[i].Name);
            }

            return sb.ToString();
        }

        public static void WriteJson(ExtractedProfileResult result, string outputPath)
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var sb = new StringBuilder(16384);
            sb.AppendLine("{");
            sb.AppendLine($"  \"first_frame\": {result.FirstFrame},");
            sb.AppendLine($"  \"last_frame\": {result.LastFrame},");
            sb.AppendLine($"  \"frame_count\": {result.FrameCount},");
            sb.AppendLine("  \"probes\": [");
            for (var i = 0; i < result.Probes.Count; i++)
            {
                var p = result.Probes[i];
                var comma = i + 1 < result.Probes.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"span_id\": {p.SpanId}, \"frame\": {p.Frame}, \"thread_name\": \"{Escape(p.ThreadName)}\", \"gc_bytes\": {p.GcBytes}, \"gc_count\": {p.GcCount}, \"parent_chain\": \"{Escape(p.ParentChain)}\"}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"events\": [");
            for (var i = 0; i < result.Events.Count; i++)
            {
                var e = result.Events[i];
                var comma = i + 1 < result.Events.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"frame\": {e.Frame}, \"thread_name\": \"{Escape(e.ThreadName)}\", \"bytes\": {e.Bytes}, \"span_id\": {e.SpanId}, \"attribution\": \"{Escape(e.Attribution)}\", \"proven_external_parent\": \"{Escape(e.ProvenExternalParent)}\", \"parent_chain\": \"{Escape(e.ParentChain)}\", \"inside_injection_probe\": {(e.InsideInjectionProbe ? "true" : "false")}}}{comma}"
                );
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(false));
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", string.Empty);
        }
    }
}
