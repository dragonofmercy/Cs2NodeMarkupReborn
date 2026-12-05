using System;
using System.Collections.Generic;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using IMT.Markings;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Scripting;

namespace IMT.Systems
{
    /// <summary>
    /// The marking tool: click an intersection, then click two points to draw a line between them (click the same pair again to remove it).
    /// Shift + two points of the same road end draws a crosswalk. Right click steps back: first point, then intersection, then tool.
    /// </summary>
    public partial class MarkingToolSystem : ToolBaseSystem
    {
        public const string kToolID = "IMT Marking Tool";
        private const float kPickRadius = 1.5f;

        public override string toolID => kToolID;
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        // Style of the next line (edited from the panel).
        public LineStyle Style = LineStyle.Dashed;
        public Color32 Color = new Color32(255, 255, 255, 230);
        public float Width = 0.15f;
        public float Dash = 1.5f;
        public float Gap = 1.5f;

        public Entity SelectedNode { get; private set; }
        public Entity HoveredNode { get; private set; }
        /// <summary>Points of the selected intersection, refreshed every frame while the tool runs.</summary>
        public readonly List<NodePoint> Points = new List<NodePoint>();
        public int HoveredPoint { get; private set; } = -1;
        public int FirstPoint { get; private set; } = -1;

        public bool IsActive => m_ToolSystem.activeTool == this;

        public int LineCount => SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingLine>(SelectedNode) ? EntityManager.GetBuffer<MarkingLine>(SelectedNode, true).Length : 0;

        private int m_ErrorCount;

        public void Toggle()
        {
            m_ToolSystem.activeTool = IsActive ? (ToolBaseSystem)m_DefaultToolSystem : this;
        }

        public bool HidesGameMarkings => SelectedNode != Entity.Null && EntityManager.HasComponent<HideGameMarkings>(SelectedNode);

        public void ToggleHideGameMarkings()
        {
            if (SelectedNode == Entity.Null) return;
            if (HidesGameMarkings) EntityManager.RemoveComponent<HideGameMarkings>(SelectedNode);
            else EntityManager.AddComponent<HideGameMarkings>(SelectedNode);
        }

        public void ClearSelectedNode()
        {
            if (SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingLine>(SelectedNode)) EntityManager.RemoveComponent<MarkingLine>(SelectedNode);
            FirstPoint = -1;
        }

        [Preserve]
        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            applyAction.shouldBeEnabled = true;
            secondaryApplyAction.shouldBeEnabled = true;
        }

        [Preserve]
        protected override void OnStopRunning()
        {
            applyAction.shouldBeEnabled = false;
            secondaryApplyAction.shouldBeEnabled = false;
            SelectedNode = HoveredNode = Entity.Null;
            HoveredPoint = FirstPoint = -1;
            Points.Clear();
            base.OnStopRunning();
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Net;
            m_ToolRaycastSystem.netLayerMask = Layer.Road;
        }

        [Preserve]
        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            applyMode = ApplyMode.None;
            try
            {
                UpdateTool();
            }
            catch (Exception e)
            {
                // A tool bug must never take the game loop down.
                if (m_ErrorCount++ < 10) Mod.log.Error(e, "Marking tool update failed");
            }
            return inputDeps;
        }

        private void UpdateTool()
        {
            if (SelectedNode != Entity.Null && (!EntityManager.Exists(SelectedNode) || EntityManager.HasComponent<Deleted>(SelectedNode)))
            {
                SelectedNode = Entity.Null;
                FirstPoint = -1;
            }

            Points.Clear();
            if (SelectedNode != Entity.Null) MarkingPoints.GetNodePoints(EntityManager, SelectedNode, Points);
            if (FirstPoint >= Points.Count) FirstPoint = -1;

            HoveredNode = Entity.Null;
            HoveredPoint = -1;
            if (GetRaycastResult(out Entity hitEntity, out RaycastHit hit))
            {
                float best = kPickRadius * kPickRadius;
                for (int i = 0; i < Points.Count; i++)
                {
                    float distance = math.distancesq(Points[i].Point.Position.xz, hit.m_HitPosition.xz);
                    if (distance < best) { best = distance; HoveredPoint = i; }
                }
                if (HoveredPoint < 0)
                {
                    Entity node = MarkingPoints.GetNode(EntityManager, hitEntity, hit.m_HitPosition);
                    if (node != SelectedNode) HoveredNode = node;
                }
            }

            // The raw mouse as well: the game masks plain actions while a modifier key is held.
            InputManager input = InputManager.instance;
            bool overWorld = input != null && input.controlOverWorld;
            Mouse mouse = Mouse.current;
            if (applyAction.WasPressedThisFrame() || (overWorld && mouse != null && mouse.leftButton.wasPressedThisFrame)) OnClick();
            else if (secondaryApplyAction.WasPressedThisFrame() || (overWorld && mouse != null && mouse.rightButton.wasPressedThisFrame)) OnBack();
        }

        private void OnClick()
        {
            if (HoveredPoint >= 0)
            {
                if (FirstPoint < 0) FirstPoint = HoveredPoint;
                else if (FirstPoint == HoveredPoint) FirstPoint = -1;
                else
                {
                    ToggleLine(Points[FirstPoint], Points[HoveredPoint]);
                    FirstPoint = -1;
                }
            }
            else if (HoveredNode != Entity.Null)
            {
                SelectedNode = HoveredNode;
                FirstPoint = -1;
            }
        }

        private void OnBack()
        {
            if (FirstPoint >= 0) FirstPoint = -1;
            else if (SelectedNode != Entity.Null) SelectedNode = Entity.Null;
            else Toggle();
        }

        private void ToggleLine(NodePoint a, NodePoint b)
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.HasBuffer<MarkingLine>(SelectedNode) ? EntityManager.GetBuffer<MarkingLine>(SelectedNode) : EntityManager.AddBuffer<MarkingLine>(SelectedNode);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Connects(a.Edge, a.Index, b.Edge, b.Index)) continue;
                lines.RemoveAt(i);
                if (lines.Length == 0) EntityManager.RemoveComponent<MarkingLine>(SelectedNode);
                return;
            }

            var line = new MarkingLine { m_EdgeA = a.Edge, m_IndexA = (byte)a.Index, m_EdgeB = b.Edge, m_IndexB = (byte)b.Index, m_Style = Style, m_Color = Color, m_Width = Width, m_Dash = Dash, m_Gap = Gap };
            Keyboard keyboard = Keyboard.current;
            if (a.Edge == b.Edge && keyboard != null && keyboard.shiftKey.isPressed)
            {
                line.m_Style = LineStyle.Zebra;
                line.m_Width = 2f;
                line.m_Dash = 0.4f;
                line.m_Gap = 0.6f;
            }
            lines.Add(line);
        }

        [Preserve]
        public MarkingToolSystem()
        {
        }
    }
}
