using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using PrefabRef = Game.Prefabs.PrefabRef;
using SecondaryNetLane = Game.Prefabs.SecondaryNetLane;
using SecondaryNetLaneFlags = Game.Prefabs.SecondaryNetLaneFlags;
using Game.Tools;
using IMT.Markings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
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
    /// with the same Hidden tag the game tools use. Stop and yield lines belong to the roads, not the node: those at the intersection
    /// are hidden too.
    /// </summary>
    public partial class GameMarkingHideSystem : GameSystemBase
    {
        private EntityQuery m_Nodes;
        private EntityQuery m_TempNodes;
        private EntityQuery m_HiddenLanes;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Nodes = GetEntityQuery(ComponentType.ReadOnly<HideGameMarkings>(), ComponentType.ReadOnly<SubLane>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_TempNodes = GetEntityQuery(ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<SubLane>(), ComponentType.Exclude<Deleted>());
            m_HiddenLanes = GetEntityQuery(ComponentType.ReadOnly<HiddenGameMarking>());
            ExcludeFromGameReveal();
        }

        /// <summary>
        /// The game's LaneHiddenSystem shows again, every frame, any hidden lane whose owner is visible. Its query is narrowed so it leaves
        /// our lanes alone. If the game changes and this fails, OnUpdate still hides them again every frame.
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
            using (NativeArray<Entity> nodes = m_Nodes.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity node in nodes) Hide(node, node, lanes);
            }
            // A road tool previewing over an intersection draws a temporary copy of it, with lanes of its own.
            if (!m_Nodes.IsEmptyIgnoreFilter)
            {
                using (NativeArray<Entity> temps = m_TempNodes.ToEntityArray(Allocator.Temp))
                {
                    foreach (Entity temp in temps)
                    {
                        Entity original = EntityManager.GetComponentData<Temp>(temp).m_Original;
                        if (original != Entity.Null && EntityManager.HasComponent<HideGameMarkings>(original)) Hide(temp, original, lanes);
                    }
                }
            }
            lanes.Dispose();
        }

        /// <summary>Hides the markings of <paramref name="node"/> (the asking intersection, or a temporary copy of it).</summary>
        private void Hide(Entity node, Entity asking, NativeList<Entity> lanes)
        {
            lanes.Clear();
            DynamicBuffer<SubLane> subLanes = EntityManager.GetBuffer<SubLane>(node, true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!NeedsHiding(lane)) continue;
                // Markings, plus the painted surface of driving lanes (bike lane colour). Tracks, pipes and cables stay.
                // Hidden only affects rendering: traffic keeps using the lane.
                bool paint = EntityManager.HasComponent<LaneGeometry>(lane) && !EntityManager.HasComponent<TrackLane>(lane) && !EntityManager.HasComponent<UtilityLane>(lane);
                if (paint || EntityManager.HasComponent<SecondaryLane>(lane)) lanes.Add(lane);
            }
            AddStopLines(node, lanes);
            if (lanes.Length == 0) return;
            EntityManager.AddComponent(lanes.AsArray(), new ComponentTypeSet(ComponentType.ReadWrite<HiddenGameMarking>(), ComponentType.ReadWrite<Hidden>(), ComponentType.ReadWrite<BatchesUpdated>()));
            foreach (Entity lane in lanes) EntityManager.SetComponentData(lane, new HiddenGameMarking { m_Node = asking });
        }

        private bool NeedsHiding(Entity lane)
        {
            return !EntityManager.HasComponent<Deleted>(lane) && !(EntityManager.HasComponent<Hidden>(lane) && EntityManager.HasComponent<HiddenGameMarking>(lane));
        }

        private readonly HashSet<Entity> m_StopLinePrefabs = new HashSet<Entity>();

        /// <summary>
        /// The stop and yield lines of the roads at this intersection. The game adds them to a road's end (they belong to the road, not the
        /// node) from the entries of its lane prefabs flagged as a crossing that requires a stop or a yield.
        /// </summary>
        private void AddStopLines(Entity node, NativeList<Entity> lanes)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return;
            foreach (ConnectedEdge connected in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            {
                Entity edge = connected.m_Edge;
                if (!EntityManager.HasComponent<Edge>(edge) || !EntityManager.HasBuffer<SubLane>(edge)) continue;
                Edge ends = EntityManager.GetComponentData<Edge>(edge);
                Entity other = ends.m_Start == node ? ends.m_End : ends.m_Start;
                if (!EntityManager.HasComponent<Node>(other)) continue;
                DynamicBuffer<SubLane> subLanes = EntityManager.GetBuffer<SubLane>(edge, true);

                m_StopLinePrefabs.Clear();
                for (int i = 0; i < subLanes.Length; i++)
                {
                    if (!EntityManager.HasComponent<PrefabRef>(subLanes[i].m_SubLane)) continue;
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(subLanes[i].m_SubLane).m_Prefab;
                    if (!EntityManager.HasBuffer<SecondaryNetLane>(prefab)) continue;
                    foreach (SecondaryNetLane secondary in EntityManager.GetBuffer<SecondaryNetLane>(prefab, true))
                    {
                        if ((secondary.m_Flags & SecondaryNetLaneFlags.Crossing) != 0 && (secondary.m_Flags & (SecondaryNetLaneFlags.RequireStop | SecondaryNetLaneFlags.RequireYield)) != 0) m_StopLinePrefabs.Add(secondary.m_Lane);
                    }
                }
                if (m_StopLinePrefabs.Count == 0) continue;

                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!EntityManager.HasComponent<SecondaryLane>(lane) || !EntityManager.HasComponent<Curve>(lane) || !NeedsHiding(lane)) continue;
                    if (!m_StopLinePrefabs.Contains(EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab)) continue;
                    // The road has one at each end: only the one at this intersection.
                    float3 middle = MathUtils.Position(EntityManager.GetComponentData<Curve>(lane).m_Bezier, 0.5f);
                    if (MarkingPoints.NearerStart(EntityManager, edge, middle) == (ends.m_Start == node)) lanes.Add(lane);
                }
            }
        }

        [Preserve]
        public GameMarkingHideSystem()
        {
        }
    }
}
