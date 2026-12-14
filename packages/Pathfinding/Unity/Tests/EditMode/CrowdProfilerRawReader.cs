using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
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
            public List<uint> FlowIds = new List<uint>();
        }

        public sealed class ExtractedJobSample
        {
            public string Name = string.Empty;
            public string Category = string.Empty;
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public int SampleIndex;
            public long StartNs;
            public long DurationNs;
            public long EndNs;
            public string ParentChain = string.Empty;
            public List<uint> FlowIds = new List<uint>();
        }

        public sealed class ExtractedFlowEvent
        {
            public uint FlowId;
            public string FlowType = string.Empty;
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public int SampleIndex;
            public string SampleName = string.Empty;
            public long SpanId;
            public long StartNs;
        }

        public sealed class ExtractedGcEvent
        {
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public int SampleIndex;
            public long Bytes;
            public long StartNs;
            public long DurationNs;
            public long SpanId;
            public string ActiveMarker = string.Empty;
            public string ParentChain = string.Empty;
            public List<uint> FlowIds = new List<uint>();
            public List<string> Callstack = new List<string>();
        }

        public sealed class ExtractedProbeSummary
        {
            public string MarkerName = string.Empty;
            public long SpanId;
            public int Frame;
            public string ThreadName = string.Empty;
            public ulong ThreadId;
            public long StartNs;
            public long DurationNs;
            public long GcBytes;
            public int GcCount;
            public string ParentChain = string.Empty;
        }

        public sealed class ExtractedProfileResult
        {
            public string RawProfilePath = string.Empty;
            public string RawProfileSha256 = string.Empty;
            public string ExtractorBootId = string.Empty;
            public int FirstFrame;
            public int LastFrame;
            public int FrameCount;
            public List<ExtractedMarkerSample> Markers = new List<ExtractedMarkerSample>();
            public List<ExtractedJobSample> JobSamples = new List<ExtractedJobSample>();
            public List<ExtractedFlowEvent> FlowEvents = new List<ExtractedFlowEvent>();
            public List<ExtractedProbeSummary> Probes = new List<ExtractedProbeSummary>();
            public List<ExtractedGcEvent> Events = new List<ExtractedGcEvent>();
        }

        private struct StackEntry
        {
            public string Name;
            public long SpanId;
            public int RemainingChildren;
            public int ProbeSummaryIndex;
            public uint FirstFlowId;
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

        public static string ComputeFileSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(filePath);
            var hash = sha.ComputeHash(fs);
            var sb = new StringBuilder(hash.Length * 2);
            for (var i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }

            return sb.ToString();
        }

        public static string DeriveRuntimeBootId()
        {
            var proc = Process.GetCurrentProcess();
            var kernelBoot = "no-kernel-boot-id";
            try
            {
                if (File.Exists("/proc/sys/kernel/random/boot_id"))
                {
                    kernelBoot = File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim();
                }
            }
            catch
            {
                // Ignore if unavailable
            }

            var raw = $"{kernelBoot}:{proc.Id}:{proc.StartTime.ToUniversalTime().Ticks}";
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
            var sb = new StringBuilder(32);
            sb.Append("boot-");
            for (var i = 0; i < 8; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }

            sb.Append($"-pid{proc.Id}");
            return sb.ToString();
        }

        private static string ClassifyCrowdJobCategory(string sampleName)
        {
            if (string.IsNullOrEmpty(sampleName))
            {
                return string.Empty;
            }

            if (sampleName.IndexOf("BurstGround", StringComparison.Ordinal) >= 0)
            {
                return "Ground";
            }

            if (sampleName.IndexOf("BurstSurface", StringComparison.Ordinal) >= 0)
            {
                return "Surface";
            }

            if (sampleName.IndexOf("BurstAir", StringComparison.Ordinal) >= 0)
            {
                return "Air";
            }

            if (sampleName.IndexOf("BurstCrowdTransformSyncJob", StringComparison.Ordinal) >= 0)
            {
                return "TransformSync";
            }

            return string.Empty;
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
                RawProfilePath = rawFilePath,
                RawProfileSha256 = ComputeFileSha256(rawFilePath),
                ExtractorBootId = DeriveRuntimeBootId(),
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
            var callstackAddrs = new List<ulong>(32);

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
                        var startNs = (long)frameData.GetSampleStartTimeNs(i);
                        var durationNs = (long)frameData.GetSampleTimeNs(i);

                        long spanId = 0L;
                        var isCrowdMarker =
                            name.StartsWith("Crowd.", StringComparison.Ordinal)
                            || name.StartsWith("HpaStar.", StringComparison.Ordinal);

                        if (isCrowdMarker && metaCount > 0)
                        {
                            spanId = frameData.GetSampleMetadataAsLong(i, 0);
                        }

                        flowEvents.Clear();
                        frameData.GetSampleFlowEvents(i, flowEvents);
                        uint firstFlowId = 0u;
                        List<uint>? sampleFlowIds = null;
                        if (flowEvents.Count > 0)
                        {
                            sampleFlowIds = new List<uint>(flowEvents.Count);
                            firstFlowId = flowEvents[0].FlowId;
                            for (var f = 0; f < flowEvents.Count; f++)
                            {
                                var fe = flowEvents[f];
                                sampleFlowIds.Add(fe.FlowId);
                                if (
                                    isCrowdMarker
                                    || !string.IsNullOrEmpty(ClassifyCrowdJobCategory(name))
                                    || fe.FlowId >= 1000u
                                )
                                {
                                    result.FlowEvents.Add(
                                        new ExtractedFlowEvent
                                        {
                                            FlowId = fe.FlowId,
                                            FlowType = fe.FlowEventType.ToString(),
                                            Frame = frame,
                                            ThreadName = threadName,
                                            ThreadId = threadId,
                                            SampleIndex = i,
                                            SampleName = name,
                                            SpanId = spanId,
                                            StartNs = startNs,
                                        }
                                    );
                                }
                            }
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
                                    StartNs = startNs,
                                    DurationNs = durationNs,
                                    ParentChain = BuildParentChain(stack),
                                    FlowIds = sampleFlowIds ?? new List<uint>(),
                                }
                            );
                        }

                        var jobCategory = ClassifyCrowdJobCategory(name);
                        if (!string.IsNullOrEmpty(jobCategory))
                        {
                            result.JobSamples.Add(
                                new ExtractedJobSample
                                {
                                    Name = name,
                                    Category = jobCategory,
                                    Frame = frame,
                                    ThreadName = threadName,
                                    ThreadId = threadId,
                                    SampleIndex = i,
                                    StartNs = startNs,
                                    DurationNs = durationNs,
                                    EndNs = startNs + durationNs,
                                    ParentChain = BuildParentChain(stack),
                                    FlowIds = sampleFlowIds ?? new List<uint>(),
                                }
                            );
                        }

                        var isTrackedProbe =
                            string.Equals(name, "Crowd.InjectionProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.DelayedControlProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.FinalDrainControlProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.SingleAllocProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.BackgroundProbe", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.CalibrationSentinel", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.SessionBegin", StringComparison.Ordinal)
                            || string.Equals(name, "Crowd.SessionEnd", StringComparison.Ordinal);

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
                                    StartNs = startNs,
                                    DurationNs = durationNs,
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
                            var activeProbeIdx = -1;
                            var collectedFlows = new List<uint>(4);
                            if (sampleFlowIds != null)
                            {
                                for (var f = 0; f < sampleFlowIds.Count; f++)
                                {
                                    if (!collectedFlows.Contains(sampleFlowIds[f]))
                                    {
                                        collectedFlows.Add(sampleFlowIds[f]);
                                    }
                                }
                            }

                            for (var s = stack.Count - 1; s >= 0; s--)
                            {
                                var entry = stack[s];
                                if (entry.ProbeSummaryIndex >= 0 && activeProbeIdx < 0)
                                {
                                    activeProbeIdx = entry.ProbeSummaryIndex;
                                }

                                if (entry.FirstFlowId != 0u && !collectedFlows.Contains(entry.FirstFlowId))
                                {
                                    collectedFlows.Add(entry.FirstFlowId);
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

                            callstackAddrs.Clear();
                            frameData.GetSampleCallstack(i, callstackAddrs);
                            var callstackNames = new List<string>(callstackAddrs.Count);
                            for (var c = 0; c < callstackAddrs.Count; c++)
                            {
                                var addr = callstackAddrs[c];
                                var mi = frameData.ResolveMethodInfo(addr);
                                if (!string.IsNullOrEmpty(mi.methodName))
                                {
                                    callstackNames.Add(mi.methodName);
                                }
                                else
                                {
                                    callstackNames.Add($"0x{addr:x}");
                                }
                            }

                            result.Events.Add(
                                new ExtractedGcEvent
                                {
                                    Frame = frame,
                                    ThreadName = threadName,
                                    ThreadId = threadId,
                                    SampleIndex = i,
                                    Bytes = allocBytes,
                                    StartNs = startNs,
                                    DurationNs = durationNs,
                                    SpanId = activeSpanId,
                                    ActiveMarker = activeMarker,
                                    ParentChain = BuildParentChain(stack),
                                    FlowIds = collectedFlows,
                                    Callstack = callstackNames,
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
                                    ProbeSummaryIndex = probeIdx,
                                    FirstFlowId = firstFlowId,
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

            var sb = new StringBuilder(65536);
            sb.AppendLine("{");
            sb.AppendLine($"  \"raw_profile_path\": \"{Escape(result.RawProfilePath)}\",");
            sb.AppendLine($"  \"raw_profile_sha256\": \"{Escape(result.RawProfileSha256)}\",");
            sb.AppendLine($"  \"extractor_boot_id\": \"{Escape(result.ExtractorBootId)}\",");
            sb.AppendLine($"  \"first_frame\": {result.FirstFrame},");
            sb.AppendLine($"  \"last_frame\": {result.LastFrame},");
            sb.AppendLine($"  \"frame_count\": {result.FrameCount},");

            sb.AppendLine("  \"markers\": [");
            for (var i = 0; i < result.Markers.Count; i++)
            {
                var m = result.Markers[i];
                var comma = i + 1 < result.Markers.Count ? "," : string.Empty;
                var flows = m.FlowIds.Count > 0 ? string.Join(", ", m.FlowIds) : string.Empty;
                sb.AppendLine(
                    $"    {{\"name\": \"{Escape(m.Name)}\", \"frame\": {m.Frame}, \"thread_name\": \"{Escape(m.ThreadName)}\", \"thread_id\": {m.ThreadId}, \"sample_index\": {m.SampleIndex}, \"span_id\": {m.SpanId}, \"start_ns\": {m.StartNs}, \"duration_ns\": {m.DurationNs}, \"parent_chain\": \"{Escape(m.ParentChain)}\", \"flow_ids\": [{flows}]}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"job_samples\": [");
            for (var i = 0; i < result.JobSamples.Count; i++)
            {
                var j = result.JobSamples[i];
                var comma = i + 1 < result.JobSamples.Count ? "," : string.Empty;
                var flows = j.FlowIds.Count > 0 ? string.Join(", ", j.FlowIds) : string.Empty;
                sb.AppendLine(
                    $"    {{\"name\": \"{Escape(j.Name)}\", \"category\": \"{Escape(j.Category)}\", \"frame\": {j.Frame}, \"thread_name\": \"{Escape(j.ThreadName)}\", \"thread_id\": {j.ThreadId}, \"sample_index\": {j.SampleIndex}, \"start_ns\": {j.StartNs}, \"duration_ns\": {j.DurationNs}, \"end_ns\": {j.EndNs}, \"parent_chain\": \"{Escape(j.ParentChain)}\", \"flow_ids\": [{flows}]}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"flow_events\": [");
            for (var i = 0; i < result.FlowEvents.Count; i++)
            {
                var fe = result.FlowEvents[i];
                var comma = i + 1 < result.FlowEvents.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"flow_id\": {fe.FlowId}, \"flow_type\": \"{Escape(fe.FlowType)}\", \"frame\": {fe.Frame}, \"thread_name\": \"{Escape(fe.ThreadName)}\", \"thread_id\": {fe.ThreadId}, \"sample_index\": {fe.SampleIndex}, \"sample_name\": \"{Escape(fe.SampleName)}\", \"span_id\": {fe.SpanId}, \"start_ns\": {fe.StartNs}}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"probes\": [");
            for (var i = 0; i < result.Probes.Count; i++)
            {
                var p = result.Probes[i];
                var comma = i + 1 < result.Probes.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"marker_name\": \"{Escape(p.MarkerName)}\", \"span_id\": {p.SpanId}, \"frame\": {p.Frame}, \"thread_name\": \"{Escape(p.ThreadName)}\", \"thread_id\": {p.ThreadId}, \"start_ns\": {p.StartNs}, \"duration_ns\": {p.DurationNs}, \"gc_bytes\": {p.GcBytes}, \"gc_count\": {p.GcCount}, \"parent_chain\": \"{Escape(p.ParentChain)}\"}}{comma}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"events\": [");
            for (var i = 0; i < result.Events.Count; i++)
            {
                var e = result.Events[i];
                var comma = i + 1 < result.Events.Count ? "," : string.Empty;
                var flows = e.FlowIds.Count > 0 ? string.Join(", ", e.FlowIds) : string.Empty;
                var csSb = new StringBuilder();
                for (var c = 0; c < e.Callstack.Count; c++)
                {
                    if (c > 0)
                    {
                        csSb.Append(", ");
                    }

                    csSb.Append('"').Append(Escape(e.Callstack[c])).Append('"');
                }

                sb.AppendLine(
                    $"    {{\"frame\": {e.Frame}, \"thread_name\": \"{Escape(e.ThreadName)}\", \"thread_id\": {e.ThreadId}, \"sample_index\": {e.SampleIndex}, \"bytes\": {e.Bytes}, \"start_ns\": {e.StartNs}, \"duration_ns\": {e.DurationNs}, \"span_id\": {e.SpanId}, \"active_marker\": \"{Escape(e.ActiveMarker)}\", \"parent_chain\": \"{Escape(e.ParentChain)}\", \"flow_ids\": [{flows}], \"callstack\": [{csSb}]}}{comma}"
                );
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(false));
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\n", "\\n")
                .Replace("\r", string.Empty);
        }
    }
}
