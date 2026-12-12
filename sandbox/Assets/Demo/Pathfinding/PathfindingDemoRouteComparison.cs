using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.AStar;

namespace UnityKits.Sandbox.PathfindingDemo
{
    public readonly struct CandidateRouteSummary
    {
        public string Name { get; }
        public float LengthMeters { get; }
        public bool IsReachable { get; }
        public bool IsShortest { get; }
        public Color Color { get; }

        public CandidateRouteSummary(string name, float lengthMeters, bool isReachable, bool isShortest, Color color)
        {
            Name = name;
            LengthMeters = lengthMeters;
            IsReachable = isReachable;
            IsShortest = isShortest;
            Color = color;
        }
    }

    public readonly struct PathfindingDemoRouteDisplayModel
    {
        public float GroundLengthMeters { get; }
        public float SurfaceLengthMeters { get; }
        public float AirLengthMeters { get; }
        public IReadOnlyList<CandidateRouteSummary> CandidateRoutes { get; }
        public int ShortestCandidateIndex { get; }
        public bool ShowCandidateRoutes { get; }

        public PathfindingDemoRouteDisplayModel(
            float groundLengthMeters,
            float surfaceLengthMeters,
            float airLengthMeters,
            IReadOnlyList<CandidateRouteSummary> candidateRoutes,
            int shortestCandidateIndex,
            bool showCandidateRoutes
        )
        {
            GroundLengthMeters = groundLengthMeters;
            SurfaceLengthMeters = surfaceLengthMeters;
            AirLengthMeters = airLengthMeters;
            CandidateRoutes = candidateRoutes;
            ShortestCandidateIndex = shortestCandidateIndex;
            ShowCandidateRoutes = showCandidateRoutes;
        }
    }

    public sealed class PathfindingDemoRouteComparison
    {
        private const float DuplicatePointEpsilonSq = 1e-4f;

        private readonly struct CandidateDefinition
        {
            public string Name { get; }
            public Vector3 Via0 { get; }
            public Vector3 Via1 { get; }
            public Color Color { get; }

            public CandidateDefinition(string name, Vector3 via0, Vector3 via1, Color color)
            {
                Name = name;
                Via0 = via0;
                Via1 = via1;
                Color = color;
            }
        }

        private static readonly CandidateDefinition[] _definitions =
        {
            new CandidateDefinition(
                "Skybridge Over (High)",
                PathfindingDemoConstants.CandidateSkybridgeViaWestDeck,
                PathfindingDemoConstants.CandidateSkybridgeViaHighBridge,
                PathfindingDemoConstants.CandidateOverpassOverColor
            ),
            new CandidateDefinition(
                "Underpass & N.Ramp",
                PathfindingDemoConstants.CandidateUnderpassViaWestArch,
                PathfindingDemoConstants.CandidateUnderpassViaHighBridgeUnder,
                PathfindingDemoConstants.CandidateOverpassUnderColor
            ),
            new CandidateDefinition(
                "East Arch & Viaduct",
                PathfindingDemoConstants.CandidateEastViaArchDeck,
                PathfindingDemoConstants.CandidateEastViaViaduct,
                PathfindingDemoConstants.CandidateEastRampColor
            ),
        };

        private readonly List<PathWaypoint> _segmentScratch = new List<PathWaypoint>(128);
        private readonly List<Vector3>[] _candidatePaths;
        private readonly IReadOnlyList<Vector3>[] _readonlyPaths;
        private readonly CandidateRouteSummary[] _summaries;
        private int _shortestCandidateIndex = -1;

        public IReadOnlyList<IReadOnlyList<Vector3>> CandidatePaths => _readonlyPaths;
        public IReadOnlyList<CandidateRouteSummary> Summaries => _summaries;
        public int ShortestCandidateIndex => _shortestCandidateIndex;

        public PathfindingDemoRouteComparison()
        {
            var count = _definitions.Length;
            _candidatePaths = new List<Vector3>[count];
            _readonlyPaths = new IReadOnlyList<Vector3>[count];
            _summaries = new CandidateRouteSummary[count];

            for (var i = 0; i < count; i++)
            {
                var path = new List<Vector3>(128);
                _candidatePaths[i] = path;
                _readonlyPaths[i] = path;
                _summaries[i] = new CandidateRouteSummary(
                    _definitions[i].Name,
                    0f,
                    isReachable: false,
                    isShortest: false,
                    _definitions[i].Color
                );
            }
        }

        public void Evaluate(
            PathfindingWorld astarWorld,
            Vector3 groundStart,
            Vector3 groundGoal,
            in AgentProfile groundProfile
        )
        {
            _shortestCandidateIndex = -1;
            var shortestLength = float.MaxValue;

            for (var i = 0; i < _definitions.Length; i++)
            {
                var def = _definitions[i];
                var points = _candidatePaths[i];
                points.Clear();

                var reachable =
                    astarWorld != null
                    && AppendSegment(astarWorld, groundStart, def.Via0, in groundProfile, points)
                    && AppendSegment(astarWorld, def.Via0, def.Via1, in groundProfile, points)
                    && AppendSegment(astarWorld, def.Via1, groundGoal, in groundProfile, points);

                var length = 0f;
                if (reachable)
                {
                    length = ComputePathLength(points);
                    if (length < shortestLength)
                    {
                        shortestLength = length;
                        _shortestCandidateIndex = i;
                    }
                }
                else
                {
                    points.Clear();
                }

                _summaries[i] = new CandidateRouteSummary(
                    def.Name,
                    length,
                    isReachable: reachable,
                    isShortest: false,
                    def.Color
                );
            }

            if (_shortestCandidateIndex >= 0)
            {
                var best = _summaries[_shortestCandidateIndex];
                _summaries[_shortestCandidateIndex] = new CandidateRouteSummary(
                    best.Name,
                    best.LengthMeters,
                    best.IsReachable,
                    isShortest: true,
                    best.Color
                );
            }
        }

        public void SyncLineRenderers(LineRenderer[] lines, bool visible)
        {
            if (lines == null)
            {
                return;
            }

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line == null)
                {
                    continue;
                }

                if (
                    !visible
                    || i >= _candidatePaths.Length
                    || !_summaries[i].IsReachable
                    || _candidatePaths[i].Count < 2
                )
                {
                    line.positionCount = 0;
                    line.enabled = false;
                    continue;
                }

                var points = _candidatePaths[i];
                line.enabled = true;
                line.positionCount = points.Count;
                for (var p = 0; p < points.Count; p++)
                {
                    line.SetPosition(p, points[p]);
                }
            }
        }

        public static float ComputePathLength(IReadOnlyList<Vector3> points)
        {
            if (points == null || points.Count < 2)
            {
                return 0f;
            }

            var total = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                total += Vector3.Distance(points[i - 1], points[i]);
            }

            return total;
        }

        private bool AppendSegment(
            PathfindingWorld astarWorld,
            Vector3 from,
            Vector3 to,
            in AgentProfile profile,
            List<Vector3> destination
        )
        {
            _segmentScratch.Clear();
            var status = astarWorld.FindPathImmediate((float3)from, (float3)to, in profile, _segmentScratch);
            if (status != PathStatus.Complete || _segmentScratch.Count == 0)
            {
                return false;
            }

            var lift = Vector3.up * PathfindingDemoConstants.CandidatePathLineLiftOffset;
            for (var i = 0; i < _segmentScratch.Count; i++)
            {
                var pos = _segmentScratch[i].Position.ToVector3() + lift;
                if (
                    destination.Count > 0
                    && (pos - destination[destination.Count - 1]).sqrMagnitude < DuplicatePointEpsilonSq
                )
                {
                    continue;
                }

                destination.Add(pos);
            }

            return true;
        }
    }
}
