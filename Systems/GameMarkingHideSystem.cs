using System;
using System.Linq;
using System.Reflection;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Colossal.Mathematics;
using UnityEngine.Scripting;

namespace IMT.Systems
{
    /// <summary>On a node: the game's own markings of this intersection are hidden (saved with the city).</summary>
    public struct HideGameMarkings : IComponentData, IEmptySerializable
    {
    }

    /// <summary>On a marking lane hidden by this mod, with the intersection that asked. Not saved: put back after each load or rebuild.</summary>
    public struct HiddenGameMarking : IComponentData
    {
        public Entity m_Node;
    }

    /// <summary>
    /// Hides the game's markings (lane lines, crosswalks, stop lines: its "secondary lanes") on the intersections that ask for it,
    /// with the same Hidden tag the game tools use. Stop lines belong to the roads, not the node: the lines across each road end
    /// at the intersection are hidden too.
    /// </summary>
    public partial class GameMarkingHideSystem : GameSystemBase
    {
        private EntityQuery m_Nodes;
        private EntityQuery m_HiddenLanes;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Nodes = GetEntityQuery(ComponentType.ReadOnly<HideGameMarkings>(), ComponentType.ReadOnly<SubLane>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_HiddenLanes = GetEntityQuery(ComponentType.ReadOnly<HiddenGameMarking>());
            ExcludeFromGameReveal();
        }

        /// <summary>
        /// The game's LaneHiddenSystem shows again, every frame, any hidden lane whose owner is visible. Its query is narrowed so it leaves
        /// our lanes alone (what the Curbside mod does too). If the game changes and this fails, OnUpdate still hides them again every frame.
        /// </summary>
        private void ExcludeFromGameReveal()
        {
            try
            {
                LaneHiddenSystem system = World.GetOrCreateSystemManaged<LaneHiddenSystem>();
                FieldInfo field = typeof(LaneHiddenSystem).GetField("m_HiddenQuery", BindingFlags.Instance | BindingFlags.NonPublic);
                EntityQueryDesc[] descriptions = ((EntityQuery)field.GetValue(system)).GetEntityQueryDescs();
                foreach (EntityQueryDesc description in descriptions)
                {
                    description.None = (description.None ?? new ComponentType[0]).Append(ComponentType.ReadOnly<HiddenGameMarking>()).ToArray();
                }
                field.SetValue(system, EntityManager.CreateEntityQuery(descriptions));
            }
            catch (Exception e)
            {
                Mod.log.Warn(e, "Could not narrow the game's lane reveal query: hidden game markings are re-hidden every frame instead.");
            }
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (m_Nodes.IsEmptyIgnoreFilter && m_HiddenLanes.IsEmptyIgnoreFilter) return;
            var lanes = new NativeList<Entity>(Allocator.Temp);

            // Lanes of an intersection that no longer asks: without our tag the game shows them again by itself.
            using (NativeArray<Entity> hidden = m_HiddenLanes.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity lane in hidden)
                {
                    if (!EntityManager.HasComponent<HideGameMarkings>(EntityManager.GetComponentData<HiddenGameMarking>(lane).m_Node)) lanes.Add(lane);
                }
            }
            if (lanes.Length != 0) EntityManager.RemoveComponent<HiddenGameMarking>(lanes.AsArray());

            // ponytail: every asking intersection is re-read each frame (a few lookups per lane), because the game rebuilds the lanes of a
            // node whenever it changes and its tools drop Hidden; drive this from the node's Updated tag if it ever shows in the profiler.
            lanes.Clear();
            var owners = new NativeList<Entity>(Allocator.Temp);
            using (NativeArray<Entity> nodes = m_Nodes.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity node in nodes)
                {
                    DynamicBuffer<SubLane> subLanes = EntityManager.GetBuffer<SubLane>(node, true);
                    for (int i = 0; i < subLanes.Length; i++)
                    {
                        Entity lane = subLanes[i].m_SubLane;
                        if (EntityManager.HasComponent<Deleted>(lane)) continue;
                        // Markings, plus the painted surface of driving lanes (bike lane colour). Tracks, pipes and cables stay.
                        // Hidden only affects rendering: traffic keeps using the lane.
                        bool paint = EntityManager.HasComponent<LaneGeometry>(lane) && !EntityManager.HasComponent<TrackLane>(lane) && !EntityManager.HasComponent<UtilityLane>(lane);
                        if (!paint && !EntityManager.HasComponent<SecondaryLane>(lane)) continue;
                        if (!EntityManager.HasComponent<Hidden>(lane) || !EntityManager.HasComponent<HiddenGameMarking>(lane)) lanes.Add(lane);
                    }
                    AddStopLines(node, lanes);
                    while (owners.Length < lanes.Length) owners.Add(node);
                }
            }
            if (lanes.Length != 0)
            {
                EntityManager.AddComponent(lanes.AsArray(), new ComponentTypeSet(ComponentType.ReadWrite<Hidden>(), ComponentType.ReadWrite<BatchesUpdated>()));
                for (int i = 0; i < lanes.Length; i++) EntityManager.AddComponentData(lanes[i], new HiddenGameMarking { m_Node = owners[i] });
            }
            owners.Dispose();
            lanes.Dispose();
        }

        /// <summary>The road markings running across a road end of the intersection, within <see cref="kStopLineReach"/> of it.</summary>
        private void AddStopLines(Entity node, NativeList<Entity> lanes)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return;
            foreach (ConnectedEdge connected in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            {
                Entity edge = connected.m_Edge;
                if (!EntityManager.HasComponent<Edge>(edge) || !EntityManager.HasComponent<EdgeGeometry>(edge) || !EntityManager.HasBuffer<SubLane>(edge)) continue;
                EdgeGeometry geometry = EntityManager.GetComponentData<EdgeGeometry>(edge);
                bool isStart = EntityManager.GetComponentData<Edge>(edge).m_Start == node;
                float3 left = isStart ? geometry.m_Start.m_Left.a : geometry.m_End.m_Left.d;
                float3 right = isStart ? geometry.m_Start.m_Right.a : geometry.m_End.m_Right.d;
                float2 across = math.normalizesafe((right - left).xz);
                float3 centre = (left + right) * 0.5f;
                DynamicBuffer<SubLane> subLanes = EntityManager.GetBuffer<SubLane>(edge, true);
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!EntityManager.HasComponent<SecondaryLane>(lane) || !EntityManager.HasComponent<Curve>(lane) || EntityManager.HasComponent<Deleted>(lane)) continue;
                    Bezier4x3 curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
                    float2 direction = math.normalizesafe((curve.d - curve.a).xz);
                    float3 middle = MathUtils.Position(curve, 0.5f);
                    // Distance along the road from its end: lane lines run along the road, stop lines across it near the end.
                    float fromEnd = math.abs(math.dot((middle - centre).xz, new float2(-across.y, across.x)));
                    if (math.abs(math.dot(direction, across)) < 0.7f || fromEnd > kStopLineReach) continue;
                    if (EntityManager.HasComponent<Hidden>(lane) && EntityManager.HasComponent<HiddenGameMarking>(lane)) continue;
                    lanes.Add(lane);
                }
            }
        }

        private const float kStopLineReach = 4f;

        [Preserve]
        public GameMarkingHideSystem()
        {
        }
    }
}
