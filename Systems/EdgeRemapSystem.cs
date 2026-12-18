using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using IMT.Markings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.Scripting;

namespace IMT.Systems
{
    /// <summary>
    /// Keeps the markings of an intersection when the game replaces one of its roads. Merging two segments (a road lengthened past
    /// a node) deletes both and creates a new edge entity, with nothing that links them; the points saved with the old edge would no
    /// longer resolve. Each marked node's road ends are remembered (not saved): when one goes and a new one with as many points comes
    /// at the same place, every reference moves to the new edge, its point indices reversed if the new edge runs the other way.
    /// The original NodeMarkup did the same (one entrance gone, one added, same point count).
    /// The rows across a roundabout's ring are numbered from the road at the lowest angle: when a rebuilt road crosses -180 degrees
    /// they all shift, and each saved row moves to the new row at its angle.
    /// </summary>
    public partial class EdgeRemapSystem : GameSystemBase
    {
        private struct RoadEnd
        {
            public Entity Edge;
            public bool IsStart;
            public float3 Middle;
            public int Count;
        }

        // The middle of the road end may move a little when the road is rebuilt; another road end is metres away.
        private const float kMatchDistance = 2f;

        // Half the narrowest row spacing in practice (roads 25 degrees apart); a rebuilt road moves its row by less.
        private const float kRowAngle = 0.1f;

        private delegate void Fix(ref Entity edge, ref byte index);

        private EntityQuery m_Nodes;
        private readonly Dictionary<Entity, List<RoadEnd>> m_Ends = new Dictionary<Entity, List<RoadEnd>>();
        private readonly Dictionary<Entity, List<float>> m_Rows = new Dictionary<Entity, List<float>>();
        private readonly List<float> m_NewRows = new List<float>();
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>();
        private readonly List<MarkingPoint> m_Points = new List<MarkingPoint>();

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Nodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
                Any = new[] { ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingFiller>(), ComponentType.ReadOnly<MarkingPointOffset>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        // Entities of another city may reuse the same ids.
        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            m_Ends.Clear();
            m_Rows.Clear();
        }

        [Preserve]
        protected override void OnUpdate()
        {
            m_Seen.Clear();
            using (NativeArray<Entity> nodes = m_Nodes.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity node in nodes)
                {
                    m_Seen.Add(node);
                    DynamicBuffer<ConnectedEdge> edges = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                    if (!m_Ends.TryGetValue(node, out List<RoadEnd> known) || !Same(known, edges))
                    {
                        List<RoadEnd> now = ReadEnds(node, edges);
                        // A new road without its geometry yet has no points: wait for it rather than forget the old one, and leave
                        // the ring rows, computed without that road, for later too.
                        if (now == null) continue;
                        if (known != null) Remap(node, known, now);
                        m_Ends[node] = now;
                    }
                    RemapRows(node);
                }
            }
            m_Gone.Clear();
            foreach (Entity node in m_Ends.Keys)
            {
                if (!m_Seen.Contains(node)) m_Gone.Add(node);
            }
            foreach (Entity node in m_Gone)
            {
                m_Ends.Remove(node);
                m_Rows.Remove(node);
            }
        }

        /// <summary>Moves the saved ring points to the row now at their angle, when the rows were renumbered.</summary>
        private void RemapRows(Entity node)
        {
            // A road going or still without geometry would count, or not, in the rows: wait for the node to settle.
            DynamicBuffer<ConnectedEdge> edges = EntityManager.GetBuffer<ConnectedEdge>(node, true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (EntityManager.HasComponent<Deleted>(edges[i].m_Edge) || !EntityManager.HasComponent<EdgeGeometry>(edges[i].m_Edge)) return;
            }
            MarkingPoints.GetRingRows(EntityManager, node, m_NewRows);
            if (!m_Rows.TryGetValue(node, out List<float> old))
            {
                m_Rows[node] = new List<float>(m_NewRows);
                return;
            }
            var map = new int[old.Count];
            bool moved = false;
            for (int r = 0; r < old.Count; r++)
            {
                map[r] = r;
                int best = -1;
                float bestAngle = kRowAngle;
                for (int i = 0; i < m_NewRows.Count; i++)
                {
                    float angle = math.abs(math.atan2(math.sin(m_NewRows[i] - old[r]), math.cos(m_NewRows[i] - old[r])));
                    if (angle < bestAngle)
                    {
                        bestAngle = angle;
                        best = i;
                    }
                }
                if (best >= 0 && best != r)
                {
                    map[r] = best;
                    moved = true;
                }
            }
            old.Clear();
            old.AddRange(m_NewRows);
            if (!moved) return;
            Rewrite(node, (ref Entity edge, ref byte index) =>
            {
                int row = MarkingPoints.RingRow(index);
                if (edge == node && row >= 0 && row < map.Length) index = (byte)MarkingPoints.WithRingRow(index, map[row]);
            }, false);
        }

        private static bool Same(List<RoadEnd> known, DynamicBuffer<ConnectedEdge> edges)
        {
            if (known.Count != edges.Length) return false;
            for (int i = 0; i < edges.Length; i++)
            {
                if (known[i].Edge != edges[i].m_Edge) return false;
            }
            return true;
        }

        /// <summary>
        /// The edges of the node in ConnectedEdge order, with their road end here (no points for an edge that only passes by); null
        /// while an edge created or updated this frame has no points yet.
        /// </summary>
        private List<RoadEnd> ReadEnds(Entity node, DynamicBuffer<ConnectedEdge> edges)
        {
            var ends = new List<RoadEnd>(edges.Length);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                m_Points.Clear();
                MarkingPoints.GetPoints(EntityManager, node, edge, m_Points, out float3 left, out float3 right, out _, out _);
                if (m_Points.Count == 0 && (EntityManager.HasComponent<Created>(edge) || EntityManager.HasComponent<Updated>(edge))) return null;
                ends.Add(new RoadEnd { Edge = edge, IsStart = EntityManager.GetComponentData<Edge>(edge).m_Start == node, Middle = (left + right) * 0.5f, Count = m_Points.Count });
            }
            return ends;
        }

        /// <summary>Each road end gone goes to the nearest new one at its place with as many points.</summary>
        private void Remap(Entity node, List<RoadEnd> known, List<RoadEnd> now)
        {
            var taken = new List<Entity>();
            foreach (RoadEnd old in known)
            {
                if (old.Count == 0 || now.Exists(end => end.Edge == old.Edge)) continue;
                int best = -1;
                float bestDistance = kMatchDistance;
                for (int i = 0; i < now.Count; i++)
                {
                    RoadEnd end = now[i];
                    if (end.Count != old.Count || known.Exists(k => k.Edge == end.Edge) || taken.Contains(end.Edge)) continue;
                    float distance = math.distance(end.Middle.xz, old.Middle.xz);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = i;
                    }
                }
                if (best < 0) continue;
                taken.Add(now[best].Edge);
                Move(node, old.Edge, now[best].Edge, old.IsStart != now[best].IsStart, old.Count);
            }
        }

        /// <summary>Points the node's saved references from one edge to another; reversed, a point index counts from the other side.</summary>
        private void Move(Entity node, Entity from, Entity to, bool reversed, int count)
        {
            Rewrite(node, (ref Entity edge, ref byte index) =>
            {
                if (edge != from) return;
                edge = to;
                if (reversed) index = (byte)(count - 1 - index);
            }, reversed);
        }

        /// <summary>
        /// Applies <paramref name="fix"/> to every saved point of the node. A moved point offset is negated with
        /// <paramref name="flipOffsets"/>: the shift runs across the road end from the edge's left, the other way on a reversed edge.
        /// </summary>
        private void Rewrite(Entity node, Fix fix, bool flipOffsets)
        {
            if (EntityManager.HasBuffer<MarkingLine>(node))
            {
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(node);
                for (int i = 0; i < lines.Length; i++)
                {
                    MarkingLine line = lines[i];
                    fix(ref line.m_EdgeA, ref line.m_IndexA);
                    fix(ref line.m_EdgeB, ref line.m_IndexB);
                    lines[i] = line;
                }
            }
            if (EntityManager.HasBuffer<MarkingSegment>(node))
            {
                DynamicBuffer<MarkingSegment> segments = EntityManager.GetBuffer<MarkingSegment>(node);
                for (int i = 0; i < segments.Length; i++)
                {
                    MarkingSegment segment = segments[i];
                    fix(ref segment.m_EdgeA, ref segment.m_IndexA);
                    fix(ref segment.m_EdgeB, ref segment.m_IndexB);
                    segments[i] = segment;
                }
            }
            if (EntityManager.HasBuffer<MarkingPointOffset>(node))
            {
                DynamicBuffer<MarkingPointOffset> offsets = EntityManager.GetBuffer<MarkingPointOffset>(node);
                for (int i = 0; i < offsets.Length; i++)
                {
                    MarkingPointOffset offset = offsets[i];
                    Entity before = offset.m_Edge;
                    fix(ref offset.m_Edge, ref offset.m_Index);
                    if (flipOffsets && offset.m_Edge != before) offset.m_Offset = -offset.m_Offset;
                    offsets[i] = offset;
                }
            }
            if (EntityManager.HasBuffer<MarkingFillerVertex>(node))
            {
                DynamicBuffer<MarkingFillerVertex> vertices = EntityManager.GetBuffer<MarkingFillerVertex>(node);
                for (int i = 0; i < vertices.Length; i++)
                {
                    MarkingFillerVertex vertex = vertices[i];
                    fix(ref vertex.m_EdgeA, ref vertex.m_IndexA);
                    fix(ref vertex.m_EdgeB, ref vertex.m_IndexB);
                    fix(ref vertex.m_EdgeC, ref vertex.m_IndexC);
                    fix(ref vertex.m_EdgeD, ref vertex.m_IndexD);
                    vertices[i] = vertex;
                }
            }
        }
    }
}
