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
        public sealed class ExtractedMarkerSample
        {
            public string Name = string.Empty;
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public int SampleIndex;
            public long SpanId;
            public long StartNs;
            public long DurationNs;
            public string ParentChain = string.Empty;
        }

        public sealed class ExtractedGcEvent
        {
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public int SampleIndex;
            public long Bytes;
            public long SpanId;
            public string ActiveMarker = string.Empty;
            public string ParentChain = string.Empty;
            public List<uint> FlowIds = new List<uint>();
            public bool InsideInjectionProbe;
            public bool InsideDelayedControl;
            public bool InsideFinalDrainControl;
        }

        public sealed class ExtractedProbeSummary
        {
            public string MarkerName = string.Empty;
            public long SpanId;
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public long GcBytes;
            public int GcCount;
            public string ParentChain = string.Empty;
        }

        public sealed class ExtractedProfileResult
        {
            public int FirstFrame;
            public int LastFrame;
            public int FrameCount;
            public List<ExtractedMarkerSample> Markers = new List<ExtractedMarkerSample>();
            public List<ExtractedProbeSummary> Probes = new List<ExtractedProbeSummary>();
            public List<ExtractedGcEvent> Events = new List<ExtractedGcEvent>();
        }

        private struct StackEntry
        {
            public string Name;
            public long SpanId;
            public int RemainingChildren;
            public bool IsInjectionProbe;
            public bool IsDelayedControl;
            public bool IsFinalDrainControl;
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
            var flowEvents = new List<RawFrameDataView.FlowEvent>(8);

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
                    var threadId = frameData.threadId;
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
                        var isCrowdMarker =
                            name.StartsWith("Crowd.", StringComparison.Ordinal)
                            || name.StartsWith("HpaStar.", StringComparison.Ordinal);

                        if (isCrowdMarker && metaCount > 0)
                        {
                            spanId = frameData.GetSampleMetadataAsLong(i, 0);
                        }

                        if (isCrowdMarker)
                        {
                            result.Markers.Add(
                                new ExtractedMarkerSample
                                {
                                    Name = name,
                                    Frame = frame,
                                    ThreadName = threadName,
                                    ThreadId = threadId,
                                    SampleIndex = i,
                                    SpanId = spanId,
                                    StartNs = (long)frameData.GetSampleStartTimeNs(i),
                                    DurationNs = (long)frameData.GetSampleTimeNs(i),
                                    ParentChain = BuildParentChain(stack),
                                }
                            );
                        }

                        var isInjProbe = string.Equals(name, "Crowd.InjectionProbe", StringComparison.Ordinal);
                        var isDelProbe = string.Equals(name, "Crowd.DelayedControlProbe", StringComparison.Ordinal);
                        var isDrainProbe = string.Equals(
                            name,
                            "Crowd.FinalDrainControlProbe",
                            StringComparison.Ordinal
                        );
                        var isTrackedProbe =
                            isInjProbe
                            || isDelProbe
                            || isDrainProbe
                            || string.Equals(name, "Crowd.SingleAllocProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.BackgroundProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.CalibrationSentinel", StringComparison.Ordinal);

                        var probeIdx = -1;
                        if (isTrackedProbe)
                        {
                            probeIdx = result.Probes.Count;
                            result.Probes.Add(
                                new ExtractedProbeSummary
                                {
                                    MarkerName = name,
                                    SpanId = spanId,
                                    Frame = frame,
                                    ThreadName = threadName,
                                    ThreadId = threadId,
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
                            var activeMarker = string.Empty;
                            var insideProbe = false;
                            var insideDelayed = false;
                            var insideFinalDrain = false;
                            var activeProbeIdx = -1;

                            for (var s = stack.Count - 1; s >= 0; s--)
                            {
                                var entry = stack[s];
                                if (entry.ProbeSummaryIndex >= 0 && activeProbeIdx < 0)
                                {
                                    activeProbeIdx = entry.ProbeSummaryIndex;
                                }

                                if (entry.IsInjectionProbe)
                                {
                                    insideProbe = true;
                                }

                                if (entry.IsDelayedControl)
                                {
                                    insideDelayed = true;
                                }

                                if (entry.IsFinalDrainControl)
                                {
                                    insideFinalDrain = true;
                                }

                                if (
                                    string.IsNullOrEmpty(activeMarker)
                                    && (
                                        entry.Name.StartsWith("Crowd.", StringComparison.Ordinal)
                                        || entry.Name.StartsWith("HpaStar.", StringComparison.Ordinal)
                                    )
                                )
                                {
                                    activeMarker = entry.Name;
                                }

                                if (entry.SpanId != 0L && activeSpanId == 0L)
                                {
                                    activeSpanId = entry.SpanId;
                                }
                            }

                            if (activeProbeIdx >= 0)
                            {
                                result.Probes[activeProbeIdx].GcBytes += allocBytes;
                                result.Probes[activeProbeIdx].GcCount += 1;
                            }

                            flowEvents.Clear();
                            frameData.GetSampleFlowEvents(i, flowEvents);
                            var flowIds = new List<uint>(flowEvents.Count);
                            for (var f = 0; f < flowEvents.Count; f++)
                            {
                                flowIds.Add(flowEvents[f].FlowId);
                            }

                            result.Events.Add(
                                new ExtractedGcEvent
                                {
                                    Frame = frame,
                                    ThreadName = threadName,
                                    ThreadId = threadId,
                                    SampleIndex = i,
                                    Bytes = allocBytes,
                                    SpanId = activeSpanId,
                                    ActiveMarker = activeMarker,
                                    ParentChain = BuildParentChain(stack),
                                    FlowIds = flowIds,
                                    InsideInjectionProbe = insideProbe,
                                    InsideDelayedControl = insideDelayed,
                                    InsideFinalDrainControl = insideFinalDrain,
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
                                    IsInjectionProbe = isInjProbe,
                                    IsDelayedControl = isDelProbe,
                                    IsFinalDrainControl = isDrainProbe,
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

            var sb = new StringBuilder(32768);
            sb.AppendLine("{");
            sb.AppendLine($"  \"first_frame\": {result.FirstFrame},");
            sb.AppendLine($"  \"last_frame\": {result.LastFrame},");
            sb.AppendLine($"  \"frame_count\": {result.FrameCount},");
            sb.AppendLine("  \"markers\": [");
            for (var i = 0; i < result.Markers.Count; i++)
            {
                var m = result.Markers[i];
                var comma = i + 1 < result.Markers.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"name\": \"{Escape(m.Name)}\", \"frame\": {m.Frame}, \"thread_name\": \"{Escape(m.ThreadName)}\", \"thread_id\": {m.ThreadId}, \"sample_index\": {m.SampleIndex}, \"span_id\": {m.SpanId}, \"start_ns\": {m.StartNs}, \"duration_ns\": {m.DurationNs}, \"parent_chain\": \"{Escape(m.ParentChain)}\"}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"probes\": [");
            for (var i = 0; i < result.Probes.Count; i++)
            {
                var p = result.Probes[i];
                var comma = i + 1 < result.Probes.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"marker_name\": \"{Escape(p.MarkerName)}\", \"span_id\": {p.SpanId}, \"frame\": {p.Frame}, \"thread_name\": \"{Escape(p.ThreadName)}\", \"thread_id\": {p.ThreadId}, \"gc_bytes\": {p.GcBytes}, \"gc_count\": {p.GcCount}, \"parent_chain\": \"{Escape(p.ParentChain)}\"}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"events\": [");
            for (var i = 0; i < result.Events.Count; i++)
            {
                var e = result.Events[i];
                var comma = i + 1 < result.Events.Count ? "," : string.Empty;
                var flows = e.FlowIds.Count > 0 ? string.Join(", ", e.FlowIds) : string.Empty;
                sb.AppendLine(
                    $"    {{\"frame\": {e.Frame}, \"thread_name\": \"{Escape(e.ThreadName)}\", \"thread_id\": {e.ThreadId}, \"sample_index\": {e.SampleIndex}, \"bytes\": {e.Bytes}, \"span_id\": {e.SpanId}, \"active_marker\": \"{Escape(e.ActiveMarker)}\", \"parent_chain\": \"{Escape(e.ParentChain)}\", \"flow_ids\": [{flows}], \"inside_injection_probe\": {(e.InsideInjectionProbe ? "true" : "false")}, \"inside_delayed_control\": {(e.InsideDelayedControl ? "true" : "false")}, \"inside_final_drain_control\": {(e.InsideFinalDrainControl ? "true" : "false")}}}{comma}"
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
