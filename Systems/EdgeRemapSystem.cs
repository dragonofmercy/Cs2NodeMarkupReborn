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

        private EntityQuery m_Nodes;
        private readonly Dictionary<Entity, List<RoadEnd>> m_Ends = new Dictionary<Entity, List<RoadEnd>>();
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
                    if (m_Ends.TryGetValue(node, out List<RoadEnd> known) && Same(known, edges)) continue;
                    List<RoadEnd> now = ReadEnds(node, edges);
                    // A new road without its geometry yet has no points: wait for it rather than forget the old one.
                    if (now == null) continue;
                    if (known != null) Remap(node, known, now);
                    m_Ends[node] = now;
                }
            }
            m_Gone.Clear();
            foreach (Entity node in m_Ends.Keys)
            {
                if (!m_Seen.Contains(node)) m_Gone.Add(node);
            }
            foreach (Entity node in m_Gone) m_Ends.Remove(node);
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
            void Swap(ref Entity edge, ref byte index)
            {
                if (edge != from) return;
                edge = to;
                if (reversed) index = (byte)(count - 1 - index);
            }

            if (EntityManager.HasBuffer<MarkingLine>(node))
            {
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(node);
                for (int i = 0; i < lines.Length; i++)
                {
                    MarkingLine line = lines[i];
                    Swap(ref line.m_EdgeA, ref line.m_IndexA);
                    Swap(ref line.m_EdgeB, ref line.m_IndexB);
                    lines[i] = line;
                }
            }
            if (EntityManager.HasBuffer<MarkingSegment>(node))
            {
                DynamicBuffer<MarkingSegment> segments = EntityManager.GetBuffer<MarkingSegment>(node);
                for (int i = 0; i < segments.Length; i++)
                {
                    MarkingSegment segment = segments[i];
                    Swap(ref segment.m_EdgeA, ref segment.m_IndexA);
                    Swap(ref segment.m_EdgeB, ref segment.m_IndexB);
                    segments[i] = segment;
                }
            }
            if (EntityManager.HasBuffer<MarkingPointOffset>(node))
            {
                DynamicBuffer<MarkingPointOffset> offsets = EntityManager.GetBuffer<MarkingPointOffset>(node);
                for (int i = 0; i < offsets.Length; i++)
                {
                    MarkingPointOffset offset = offsets[i];
                    bool moved = offset.m_Edge == from;
                    Swap(ref offset.m_Edge, ref offset.m_Index);
                    // The shift runs across the road end from the edge's left: the other way on a reversed edge.
                    if (moved && reversed) offset.m_Offset = -offset.m_Offset;
                    offsets[i] = offset;
                }
            }
            if (EntityManager.HasBuffer<MarkingFillerVertex>(node))
            {
                DynamicBuffer<MarkingFillerVertex> vertices = EntityManager.GetBuffer<MarkingFillerVertex>(node);
                for (int i = 0; i < vertices.Length; i++)
                {
                    MarkingFillerVertex vertex = vertices[i];
                    Swap(ref vertex.m_EdgeA, ref vertex.m_IndexA);
                    Swap(ref vertex.m_EdgeB, ref vertex.m_IndexB);
                    Swap(ref vertex.m_EdgeC, ref vertex.m_IndexC);
                    Swap(ref vertex.m_EdgeD, ref vertex.m_IndexD);
                    vertices[i] = vertex;
                }
            }
        }
    }
}
