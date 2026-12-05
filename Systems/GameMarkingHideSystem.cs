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
using UnityEngine.Scripting;

namespace IMT.Systems
{
    /// <summary>On a node: the game's own markings of this intersection are hidden (saved with the city).</summary>
    public struct HideGameMarkings : IComponentData, IEmptySerializable
    {
    }

    /// <summary>On a marking lane hidden by this mod. Not saved: put back after each load or rebuild of the node.</summary>
    public struct HiddenGameMarking : IComponentData
    {
    }

    /// <summary>
    /// Hides the game's markings (lane lines, crosswalks, stop lines: its "secondary lanes") on the intersections that ask for it,
    /// with the same Hidden tag the game tools use.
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
            m_HiddenLanes = GetEntityQuery(ComponentType.ReadOnly<HiddenGameMarking>(), ComponentType.ReadOnly<Owner>());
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
                    if (!EntityManager.HasComponent<HideGameMarkings>(EntityManager.GetComponentData<Owner>(lane).m_Owner)) lanes.Add(lane);
                }
            }
            if (lanes.Length != 0) EntityManager.RemoveComponent<HiddenGameMarking>(lanes.AsArray());

            // ponytail: every asking intersection is re-read each frame (a few lookups per lane), because the game rebuilds the lanes of a
            // node whenever it changes and its tools drop Hidden; drive this from the node's Updated tag if it ever shows in the profiler.
            lanes.Clear();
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
                }
            }
            if (lanes.Length != 0) EntityManager.AddComponent(lanes.AsArray(), new ComponentTypeSet(ComponentType.ReadWrite<HiddenGameMarking>(), ComponentType.ReadWrite<Hidden>(), ComponentType.ReadWrite<BatchesUpdated>()));
            lanes.Dispose();
        }

        [Preserve]
        public GameMarkingHideSystem()
        {
        }
    }
}
