using System;
using System.Collections.Generic;
using Colossal.Mathematics;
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
    /// The marking tool: click an intersection, then click two markers (edge points or crossings) on one line to select the span
    /// between them, or a part to select it; the panel edits the selection. Two edge points with no line between them wait for a
    /// style picked in the panel to draw one. Holding Shift shows the crosswalk points: two of the same road end toggle a crosswalk.
    /// A click on a crosswalk selects it whole.
    /// Right click steps back: pending click, selection, intersection, then tool.
    /// </summary>
    public partial class MarkingToolSystem : ToolBaseSystem
    {
        public const string kToolID = "IMT Marking Tool";
        private const float kPickRadius = 1.5f;
        /// <summary>How far from its pill a crosswalk point still catches the mouse.</summary>
        private const float kPillPickRadius = 0.8f;

        /// <summary>The pill drawn for a crosswalk point (just inside the intersection, along the road): it is also what the mouse picks.</summary>
        public static Line3.Segment CrosswalkPill(MarkingPoint point)
        {
            float3 center = point.Position + point.Direction * (MarkingStrokes.kCrosswalkOffset + 1f);
            return new Line3.Segment(center - point.Direction * 0.8f, center + point.Direction * 0.8f);
        }
        /// <summary>
        /// Markers sit close together on busy intersections: only their drawn circle picks them (0.9 m for road points, 0.6 m for
        /// crossings, as MarkingRenderSystem draws them), the rest picks the part.
        /// </summary>
        private const float kPointPickRadius = 0.45f;
        private const float kCrossingPickRadius = 0.3f;
        private const float kDoubleClickTime = 0.4f;
        /// <summary>A press on a road point becomes a drag once the cursor has moved this far; a shorter one is a click.</summary>
        private const float kDragThreshold = 0.3f;
        /// <summary>A dragged point this close to its lane border snaps back onto it.</summary>
        private const float kDragSnap = 0.15f;

        public override string toolID => kToolID;
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        // Style of the next line (edited from the panel).
        public LineStyle Style = LineStyle.Dashed;
        public Color32 Color = new Color32(255, 255, 255, 230);
        public float Width = 0.15f;
        public float Dash = 1.5f;
        public float Gap = 1.5f;
        public bool Invert;
        /// <summary>Look of the next crosswalk (preview and creation): the default crosswalk template, set by the panel.</summary>
        public LineLook NewCrosswalk = MarkingStrokes.DefaultCrosswalk;

        public Entity SelectedNode { get; private set; }
        public Entity HoveredNode { get; private set; }
        /// <summary>Points of the selected intersection, refreshed every frame while the tool runs.</summary>
        public readonly List<NodePoint> Points = new List<NodePoint>();
        /// <summary>Road surface of the selected intersection, refreshed with <see cref="Points"/> (which are lifted onto it).</summary>
        public readonly MarkingSurface Surface = new MarkingSurface();
        public int HoveredPoint { get; private set; } = -1;
        public int FirstPoint { get; private set; } = -1;
        /// <summary>Layout of the selected intersection, refreshed every frame like <see cref="Points"/>.</summary>
        public readonly List<LinePart> Parts = new List<LinePart>();
        public int HoveredPart { get; private set; } = -1;

        /// <summary>While Shift is held: the edge points become crosswalk points and markers are not shown.</summary>
        public bool CrosswalkMode { get; private set; }
        /// <summary>Edit mode markers, refreshed every frame (empty otherwise): the first Points.Count entries are the edge points in Points order.</summary>
        public readonly List<Anchor> Anchors = new List<Anchor>();
        public int HoveredAnchor { get; private set; } = -1;
        public int FirstAnchor { get; private set; } = -1;
        /// <summary>Two edge points picked in edit mode with no line between them: picking a style in the panel draws it.</summary>
        public int NewLineA { get; private set; } = -1;
        public int NewLineB { get; private set; } = -1;
        public bool HasNewLine => NewLineA >= 0;

        /// <summary>Indices into Parts of the selected parts, re-resolved every frame.</summary>
        public readonly List<int> SelectedParts = new List<int>();
        public bool HasSelection => SelectedParts.Count > 0;
        public bool SelectionIsWholeLine => HasSelection && Parts[SelectedParts[0]].Range.x <= 1e-3f && Parts[SelectedParts[SelectedParts.Count - 1]].Range.y >= 1f - 1e-3f;
        /// <summary>The selection or the pending new line joins two points of one road end: a stop line (its own templates).</summary>
        public bool IsStopLine => HasSelection ? m_SelEdgeA == m_SelEdgeB
            : HasNewLine && NewLineA < Points.Count && NewLineB < Points.Count && Points[NewLineA].Edge == Points[NewLineB].Edge;
        /// <summary>Look shown in the panel: the selected part closest to the start of the range.</summary>
        public LineLook SelectedLook => HasSelection ? Parts[m_SelLookPart].Look : default;
        /// <summary>The selection is a crosswalk (always whole): it takes crosswalk styles only.</summary>
        public bool SelectionIsCrosswalk => HasSelection && Parts[m_SelLookPart].Crosswalk;

        /// <summary>The ends of the pending or selected whole line can be shifted sideways (not a crosswalk).</summary>
        public bool CanOffset => CanTrim && (HasNewLine || SelectionIsWholeLine);
        /// <summary>
        /// The ends of the pending line or of the selection, whole line or not, can be cut (not a crosswalk). LineCount: the panel also asks
        /// while a city loads, when the node of the last selection is already destroyed.
        /// </summary>
        public bool CanTrim => HasNewLine || (HasSelection && !SelectionIsCrosswalk && m_SelLine < LineCount);
        /// <summary>
        /// Sideways shifts (x: A end, y: B end) and cuts (z: A, w: B) of the selected line, else of the pending line. Selected segments
        /// have no shifts, and the cuts of the two ends of the selection.
        /// </summary>
        public float4 EndOffsets
        {
            get
            {
                if (!CanTrim) return float4.zero;
                if (!HasSelection) return m_NewOffsets;
                if (!CanOffset) return new float4(0f, 0f, Parts[SelectedParts[0]].Look.CutA, Parts[SelectedParts[SelectedParts.Count - 1]].Look.CutB);
                return EntityManager.GetBuffer<MarkingLine>(SelectedNode, true)[m_SelLine].Offsets;
            }
            private set
            {
                if (!CanTrim) return;
                if (!HasSelection)
                {
                    m_NewOffsets = value;
                    return;
                }
                if (!CanOffset)
                {
                    int first = SelectedParts[0], last = SelectedParts[SelectedParts.Count - 1];
                    EditParts((index, look) =>
                    {
                        if (index == first) look.CutA = value.z;
                        if (index == last) look.CutB = value.w;
                        return look;
                    });
                    return;
                }
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode);
                MarkingLine line = lines[m_SelLine];
                line.Offsets = value;
                lines[m_SelLine] = line;
            }
        }

        /// <summary>The same as the panel shows them: shifts of the start (x) and end (y), positive towards the sidewalk for a stop line, then their cuts (z, w).</summary>
        public float4 Offsets => SwapView(EndOffsets);

        /// <param name="index">Component of <see cref="Offsets"/> to set; a shift (0 or 1) does nothing on segments.</param>
        public void SetOffset(int index, float value)
        {
            if (index < 2 && !CanOffset) return;
            float4 offsets = Offsets;
            offsets[index] = value;
            EndOffsets = SwapView(offsets);
        }

        /// <summary>From A/B ends to the panel's start/end, and back: it is its own inverse.</summary>
        private float4 SwapView(float4 offsets)
        {
            GetStart(out _, out bool startIsB, out float sign);
            if (startIsB) offsets = offsets.yxwz;
            offsets.xy *= sign;
            return offsets;
        }

        /// <summary>
        /// A line starts at its A end, the first point picked, and its offsets go right. A stop line starts at its sidewalk end
        /// whatever the order, and its offsets go towards that sidewalk: a template gives the same line on both sides of a road.
        /// </summary>
        /// <param name="start">Index in Anchors (road points lead it) of the start of the line or of the selected segments, -1 when there is none.</param>
        public void GetStart(out int start, out bool startIsB, out float sign)
        {
            start = -1;
            startIsB = false;
            sign = 1f;
            if (!CanTrim) return;
            int a = NewLineA, b = NewLineB;
            if (HasSelection)
            {
                a = MarkingPoints.IndexOf(Points, m_SelEdgeA, m_SelIndexA);
                b = MarkingPoints.IndexOf(Points, m_SelEdgeB, m_SelIndexB);
            }
            start = a;
            if (IsStopLine && a >= 0 && b >= 0 && a < Points.Count && b < Points.Count)
            {
                NodePoint pa = Points[a], pb = Points[b];
                startIsB = MarkingStrokes.StopLineStartsAtB(pa.Point, pb.Point, pa.SideDistance, pb.SideDistance);
                if (startIsB) start = b;
                if (MarkingStrokes.IsLeftOf(pa.Point, pb.Point) != startIsB) sign = -1f;
            }
            if (CanOffset) return;
            float t = startIsB ? Parts[SelectedParts[SelectedParts.Count - 1]].Range.y : Parts[SelectedParts[0]].Range.x;
            start = Anchors.FindIndex(anchor => anchor.Hits.Exists(hit => hit.Line == m_SelLine && hit.T == t));
        }

        public bool SelectionHasHidden => SelectedParts.Exists(index => Parts[index].Look.Hidden);
        // Valid only when HasSelection.
        public float2 SelectionRange => m_SelRange;

        // The selection is kept as its line endpoints and a [from, to] range of its axis, re-resolved against Parts every frame.
        private bool m_HasSelection;
        private Entity m_SelEdgeA, m_SelEdgeB;
        private byte m_SelIndexA, m_SelIndexB;
        // A stop line and a crosswalk may join the same two points.
        private bool m_SelCrosswalk;
        private float2 m_SelRange;
        private int m_SelLine = -1;
        // EndOffsets of the pending new line, taken by ToggleLine.
        private float4 m_NewOffsets;
        private int m_SelLookPart = -1;
        private int m_LastClickLine = -1;
        private float m_LastClickTime;
        // A press on a road point, clicked on release unless dragged first.
        private int m_PressAnchor = -1;
        private float3 m_PressPosition;
        private float m_PressOffset;
        private Entity m_PressEdge;
        private int m_PressIndex;
        public bool IsDragging { get; private set; }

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
            if (SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingSegment>(SelectedNode)) EntityManager.RemoveComponent<MarkingSegment>(SelectedNode);
            if (SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingPointOffset>(SelectedNode)) EntityManager.RemoveComponent<MarkingPointOffset>(SelectedNode);
            FirstPoint = FirstAnchor = NewLineA = NewLineB = -1;
            ClearSelection();
        }

        /// <summary>Applies a change to the look of each selected part, so a single-field change keeps the other fields of every part.</summary>
        public void EditSelection(Func<LineLook, LineLook> change)
        {
            if (!HasSelection) return;
            if (SelectionIsCrosswalk)
            {
                // A crosswalk has no segments: its look is the line's.
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode);
                MarkingLine line = lines[m_SelLine];
                line.SetLook(change(line.Look));
                lines[m_SelLine] = line;
                return;
            }
            EditParts((_, look) => change(look));
        }

        /// <summary>Applies a change to the look of each selected part (given with its index in Parts), in Parts too: the next edit of the frame reads it.</summary>
        private void EditParts(Func<int, LineLook, LineLook> change)
        {
            EditSelectedRanges(ranges =>
            {
                for (int index = 0; index < Parts.Count; index++)
                {
                    LinePart part = Parts[index];
                    if (part.Line != m_SelLine) continue;
                    // Trimmed neighbours are saved again on their present ends: painting over a crossing that moved would drop their trims.
                    if (SelectedParts.Contains(index)) part.Look = change(index, part.Look);
                    else if (part.Look.CutA <= 0f && part.Look.CutB <= 0f) continue;
                    MarkingParts.Set(ranges, part.Range.x, part.Range.y, part.Look);
                    Parts[index] = part;
                }
            });
        }

        /// <summary>Applies an edit to the selected line's look ranges and rewrites its MarkingSegment entries.</summary>
        private void EditSelectedRanges(Action<List<LookRange>> edit)
        {
            MarkingLine line = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true)[m_SelLine];
            bool hasSegments = EntityManager.HasBuffer<MarkingSegment>(SelectedNode);
            DynamicBuffer<MarkingSegment> segments = hasSegments ? EntityManager.GetBuffer<MarkingSegment>(SelectedNode) : EntityManager.AddBuffer<MarkingSegment>(SelectedNode);
            var ranges = new List<LookRange>();
            for (int i = segments.Length - 1; i >= 0; i--)
            {
                if (!segments[i].IsOn(line)) continue;
                ranges.Add(segments[i].Range);
                segments.RemoveAt(i);
            }
            edit(ranges);
            foreach (LookRange range in ranges) segments.Add(MarkingSegment.Create(line, range));
            if (segments.Length == 0) EntityManager.RemoveComponent<MarkingSegment>(SelectedNode);
        }

        private void ClearSelection()
        {
            m_HasSelection = false;
            SelectedParts.Clear();
            m_SelLine = m_SelLookPart = -1;
        }

        // Every node change resets the pending clicks.
        private void SelectNode(Entity node)
        {
            SelectedNode = node;
            FirstPoint = FirstAnchor = NewLineA = NewLineB = m_PressAnchor = -1;
            IsDragging = false;
            ClearSelection();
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
            SelectNode(Entity.Null);
            HoveredNode = Entity.Null;
            HoveredPoint = HoveredPart = HoveredAnchor = -1;
            Points.Clear();
            Parts.Clear();
            Anchors.Clear();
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
            if (SelectedNode != Entity.Null && (!EntityManager.Exists(SelectedNode) || EntityManager.HasComponent<Deleted>(SelectedNode))) SelectNode(Entity.Null);

            Points.Clear();
            Parts.Clear();
            SelectedParts.Clear(); // indices into Parts: never left stale if this update throws
            Anchors.Clear();
            Surface.Clear();
            if (SelectedNode != Entity.Null) MarkingPoints.GetNodePoints(EntityManager, SelectedNode, Points, Surface);
            if (FirstPoint >= Points.Count) FirstPoint = -1;
            if (SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingLine>(SelectedNode))
            {
                bool hasSegments = EntityManager.HasBuffer<MarkingSegment>(SelectedNode);
                DynamicBuffer<MarkingSegment> segments = hasSegments ? EntityManager.GetBuffer<MarkingSegment>(SelectedNode, true) : default;
                MarkingLayout.Build(EntityManager.GetBuffer<MarkingLine>(SelectedNode, true), hasSegments, segments, Points, Parts);
            }
            Keyboard keyboard = Keyboard.current;
            // Not while typing in a panel field: Shift there is for capitals.
            bool crosswalk = keyboard != null && keyboard.shiftKey.isPressed && !InputManager.instance.hasInputFieldFocus;
            if (crosswalk != CrosswalkMode)
            {
                CrosswalkMode = crosswalk;
                FirstPoint = FirstAnchor = NewLineA = NewLineB = m_PressAnchor = -1;
                IsDragging = false;
            }
            if (!CrosswalkMode) BuildAnchors();
            if (FirstAnchor >= Anchors.Count) FirstAnchor = -1;
            if (NewLineA >= Points.Count || NewLineB >= Points.Count) NewLineA = NewLineB = -1;
            ResolveSelection();

            HoveredNode = Entity.Null;
            HoveredPoint = -1;
            HoveredPart = -1;
            HoveredAnchor = -1;
            bool hasHit = GetRaycastResult(out Entity hitEntity, out RaycastHit hit);
            Mouse mouse = Mouse.current;
            if (m_PressAnchor >= 0 && UpdateDrag(mouse, hasHit, hit.m_HitPosition)) return;
            if (hasHit)
            {
                float2 position = hit.m_HitPosition.xz;
                if (!CrosswalkMode)
                {
                    HoveredAnchor = FindMarker(position);
                    if (HoveredAnchor < 0 && FirstAnchor < 0) HoveredPart = FindPart(position);
                }
                else
                {
                    float best = kPillPickRadius;
                    for (int i = 0; i < Points.Count; i++)
                    {
                        float distance = MathUtils.Distance(CrosswalkPill(Points[i].Point).xz, position, out _);
                        if (distance < best) { best = distance; HoveredPoint = i; }
                    }
                }
                if (HoveredPoint < 0 && HoveredAnchor < 0 && HoveredPart < 0)
                {
                    Entity node = MarkingPoints.GetNode(EntityManager, hitEntity, hit.m_HitPosition);
                    if (node != SelectedNode) HoveredNode = node;
                }
            }

            // The raw mouse as well: the game masks plain actions while a modifier key is held.
            InputManager input = InputManager.instance;
            bool overWorld = input != null && input.controlOverWorld;
            if (applyAction.WasPressedThisFrame() || (overWorld && mouse != null && mouse.leftButton.wasPressedThisFrame))
            {
                // A road point waits for the release: the press may be the start of a drag.
                if (!CrosswalkMode && HoveredAnchor >= 0 && HoveredAnchor < Points.Count && mouse != null && mouse.leftButton.isPressed)
                {
                    m_PressAnchor = HoveredAnchor;
                    m_PressPosition = hit.m_HitPosition;
                    m_PressEdge = Points[HoveredAnchor].Edge;
                    m_PressIndex = Points[HoveredAnchor].Index;
                    m_PressOffset = Points[HoveredAnchor].Offset;
                }
                else OnClick();
            }
            else if (secondaryApplyAction.WasPressedThisFrame() || (overWorld && mouse != null && mouse.rightButton.wasPressedThisFrame)) OnBack();
        }

        // Edge points first (in Points order), then the part ends: line ends join their edge point, interior ends become crossings.
        private void BuildAnchors()
        {
            foreach (NodePoint point in Points) MarkingAnchors.AddPoint(Anchors, point.Point.Position);
            if (Parts.Count == 0) return;
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
            foreach (LinePart part in Parts)
            {
                if (!part.Selectable || part.Crosswalk) continue;
                MarkingLine line = lines[part.Line];
                // Line ends join their road point by identity (a shifted end is not at the point); interior ends and crossings by position.
                if (part.Range.x == 0f) MarkingAnchors.AddHit(Anchors[MarkingPoints.IndexOf(Points, line.m_EdgeA, line.m_IndexA)], part.Line, 0f);
                else MarkingAnchors.Add(Anchors, MathUtils.Position(part.Axis, part.Range.x), part.Line, part.Range.x);
                if (part.Range.y == 1f) MarkingAnchors.AddHit(Anchors[MarkingPoints.IndexOf(Points, line.m_EdgeB, line.m_IndexB)], part.Line, 1f);
                else MarkingAnchors.Add(Anchors, MathUtils.Position(part.Axis, part.Range.y), part.Line, part.Range.y);
            }
        }

        private void ResolveSelection()
        {
            SelectedParts.Clear();
            if (!m_HasSelection) return;
            m_SelLine = -1;
            if (SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingLine>(SelectedNode))
            {
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
                for (int i = 0; i < lines.Length; i++)
                {
                    MarkingLine line = lines[i];
                    if (line.m_EdgeA == m_SelEdgeA && line.m_IndexA == m_SelIndexA && line.m_EdgeB == m_SelEdgeB && line.m_IndexB == m_SelIndexB
                        && MarkingStrokes.IsCrosswalk(line.m_Style) == m_SelCrosswalk) { m_SelLine = i; break; }
                }
            }
            float from = float.MaxValue;
            for (int i = 0; m_SelLine >= 0 && i < Parts.Count; i++)
            {
                LinePart part = Parts[i];
                float middle = (part.Range.x + part.Range.y) * 0.5f;
                if (part.Line != m_SelLine || !part.Selectable || middle < m_SelRange.x || middle > m_SelRange.y) continue;
                SelectedParts.Add(i);
                if (part.Range.x < from)
                {
                    from = part.Range.x;
                    m_SelLookPart = i;
                }
            }
            if (SelectedParts.Count == 0) ClearSelection();
        }

        private int FindMarker(float2 position)
        {
            int found = MarkingAnchors.Find(Anchors, position, kPointPickRadius);
            if (found >= Points.Count && math.distance(Anchors[found].Position.xz, position) > kCrossingPickRadius) found = MarkingAnchors.Find(Anchors.GetRange(0, Points.Count), position, kPointPickRadius);
            return found;
        }

        /// <summary>The selectable part (hidden ones included) whose axis is closest to the cursor, within max(1 m, its width); -1 if none.</summary>
        private int FindPart(float2 position)
        {
            int found = -1;
            float best = float.MaxValue;
            for (int i = 0; i < Parts.Count; i++)
            {
                LinePart part = Parts[i];
                if (!part.Selectable) continue;
                float distance = MathUtils.Distance(MathUtils.Cut(part.Axis, part.Range).xz, position, out _);
                float reach = part.Crosswalk ? MarkingStrokes.CrosswalkDepth(part.Look) * 0.5f : part.Look.Width;
                if (distance <= math.max(1f, reach) && distance < best)
                {
                    best = distance;
                    found = i;
                }
            }
            return found;
        }

        private void Select(int lineIndex, float2 range)
        {
            MarkingLine line = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true)[lineIndex];
            m_SelEdgeA = line.m_EdgeA;
            m_SelIndexA = line.m_IndexA;
            m_SelEdgeB = line.m_EdgeB;
            m_SelIndexB = line.m_IndexB;
            m_SelCrosswalk = MarkingStrokes.IsCrosswalk(line.m_Style);
            m_SelRange = range;
            m_HasSelection = true;
            ResolveSelection();
        }

        /// <summary>Follows a press on a road point: drags it along its road end, or clicks it on release. True while it owns the mouse.</summary>
        private bool UpdateDrag(Mouse mouse, bool hasHit, float3 position)
        {
            // Road points lead Anchors in Points order: a point index is its anchor index.
            int point = MarkingPoints.IndexOf(Points, m_PressEdge, m_PressIndex);
            if (mouse == null || !mouse.leftButton.isPressed || point < 0)
            {
                m_PressAnchor = -1;
                if (IsDragging) IsDragging = false;
                else if (point >= 0 && point < Anchors.Count)
                {
                    HoveredAnchor = point;
                    HoveredPart = -1;
                    OnClick();
                }
                return true;
            }
            HoveredAnchor = point;
            HoveredPart = -1;
            if (!hasHit) return true;
            NodePoint p = Points[point];
            float moved = math.dot(position - m_PressPosition, p.Across);
            if (!IsDragging && math.abs(moved) < kDragThreshold) return true;
            if (!IsDragging)
            {
                IsDragging = true;
                FirstAnchor = NewLineA = NewLineB = -1;
            }
            float offset = math.clamp(m_PressOffset + moved, p.Limits.x, p.Limits.y);
            if (math.abs(offset) < kDragSnap) offset = 0f;
            SetPointOffset(p.Edge, p.Index, offset);
            return true;
        }

        private void SetPointOffset(Entity edge, int index, float offset)
        {
            bool has = EntityManager.HasBuffer<MarkingPointOffset>(SelectedNode);
            if (!has && offset == 0f) return;
            DynamicBuffer<MarkingPointOffset> offsets = has ? EntityManager.GetBuffer<MarkingPointOffset>(SelectedNode) : EntityManager.AddBuffer<MarkingPointOffset>(SelectedNode);
            for (int i = offsets.Length - 1; i >= 0; i--)
            {
                if (offsets[i].m_Edge == edge && offsets[i].m_Index == index) offsets.RemoveAt(i);
            }
            if (offset != 0f) offsets.Add(new MarkingPointOffset { m_Edge = edge, m_Index = (byte)index, m_Offset = offset });
            if (offsets.Length == 0) EntityManager.RemoveComponent<MarkingPointOffset>(SelectedNode);
        }

        private void OnClick()
        {
            if (!CrosswalkMode)
            {
                // Clicks only select; lines are created and deleted from the panel.
                NewLineA = NewLineB = -1;
                if (HoveredAnchor >= 0)
                {
                    // A new pair of markers replaces the current selection.
                    if (FirstAnchor < 0)
                    {
                        ClearSelection();
                        FirstAnchor = HoveredAnchor;
                    }
                    else if (FirstAnchor == HoveredAnchor) FirstAnchor = -1;
                    else if (MarkingAnchors.TryGetRange(Anchors[FirstAnchor], Anchors[HoveredAnchor], out int line, out float2 range))
                    {
                        Select(line, range);
                        FirstAnchor = -1;
                    }
                    else if (FirstAnchor < Points.Count && HoveredAnchor < Points.Count)
                    {
                        ClearSelection();
                        NewLineA = FirstAnchor;
                        NewLineB = HoveredAnchor;
                        m_NewOffsets = float4.zero;
                        FirstAnchor = -1;
                    }
                    else FirstAnchor = HoveredAnchor;
                }
                else if (HoveredPart >= 0)
                {
                    // A double click on a part selects its whole line.
                    int line = Parts[HoveredPart].Line;
                    bool twice = line == m_LastClickLine && UnityEngine.Time.realtimeSinceStartup - m_LastClickTime < kDoubleClickTime;
                    Select(line, twice ? new float2(0f, 1f) : Parts[HoveredPart].Range);
                    m_LastClickLine = twice ? -1 : line;
                    m_LastClickTime = UnityEngine.Time.realtimeSinceStartup;
                }
                else if (HoveredNode != Entity.Null) SelectNode(HoveredNode);
            }
            else if (HoveredPoint >= 0)
            {
                // A crosswalk spans one road end: a point of another road starts over from there.
                if (FirstPoint < 0 || Points[FirstPoint].Edge != Points[HoveredPoint].Edge) FirstPoint = HoveredPoint;
                else if (FirstPoint == HoveredPoint) FirstPoint = -1;
                else
                {
                    // A new crosswalk is selected, so the panel shows it.
                    if (ToggleLine(Points[FirstPoint], Points[HoveredPoint], true)) SelectLastLine();
                    FirstPoint = -1;
                }
            }
            else if (HoveredNode != Entity.Null) SelectNode(HoveredNode);
        }

        private void OnBack()
        {
            if (FirstAnchor >= 0) FirstAnchor = -1;
            else if (HasNewLine) NewLineA = NewLineB = -1;
            else if (HasSelection) ClearSelection();
            else if (FirstPoint >= 0) FirstPoint = -1;
            else if (SelectedNode != Entity.Null) SelectNode(Entity.Null);
            else Toggle();
        }

        /// <summary>Draws the pending new line with this style (the other settings are those of the next line) and selects it whole.</summary>
        public void CreateNewLine(LineStyle style)
        {
            if (!HasNewLine) return;
            NodePoint a = Points[NewLineA], b = Points[NewLineB];
            NewLineA = NewLineB = -1;
            Style = style;
            ToggleLine(a, b, false);
            SelectLastLine();
        }

        /// <summary>Selects the whole line added last, from the next frame, once the layout has it.</summary>
        private void SelectLastLine()
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
            MarkingLine line = lines[lines.Length - 1];
            ClearSelection();
            m_SelEdgeA = line.m_EdgeA;
            m_SelIndexA = line.m_IndexA;
            m_SelEdgeB = line.m_EdgeB;
            m_SelIndexB = line.m_IndexB;
            m_SelCrosswalk = MarkingStrokes.IsCrosswalk(line.m_Style);
            m_SelRange = new float2(0f, 1f);
            m_HasSelection = true;
        }

        public void DeleteSelectedLine()
        {
            if (SelectionIsWholeLine) RemoveLine(m_SelLine);
        }

        /// <summary>Removes a line of the selected node with the look ranges of its parts.</summary>
        private void RemoveLine(int index)
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode);
            MarkingLine removed = lines[index];
            lines.RemoveAt(index);
            if (lines.Length == 0) EntityManager.RemoveComponent<MarkingLine>(SelectedNode);
            if (EntityManager.HasBuffer<MarkingSegment>(SelectedNode))
            {
                DynamicBuffer<MarkingSegment> segments = EntityManager.GetBuffer<MarkingSegment>(SelectedNode);
                for (int s = segments.Length - 1; s >= 0; s--)
                {
                    if (segments[s].IsOn(removed)) segments.RemoveAt(s);
                }
                if (segments.Length == 0) EntityManager.RemoveComponent<MarkingSegment>(SelectedNode);
            }
            ClearSelection();
        }

        /// <summary>
        /// Removes the line (crosswalk or not, as asked) between two points, or draws it with the next line's settings (a crosswalk
        /// with NewCrosswalk); true when it drew one.
        /// </summary>
        private bool ToggleLine(NodePoint a, NodePoint b, bool crosswalk)
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.HasBuffer<MarkingLine>(SelectedNode) ? EntityManager.GetBuffer<MarkingLine>(SelectedNode) : EntityManager.AddBuffer<MarkingLine>(SelectedNode);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Connects(a.Edge, a.Index, b.Edge, b.Index) || MarkingStrokes.IsCrosswalk(lines[i].m_Style) != crosswalk) continue;
                RemoveLine(i);
                return false;
            }

            var line = new MarkingLine { m_EdgeA = a.Edge, m_IndexA = (byte)a.Index, m_EdgeB = b.Edge, m_IndexB = (byte)b.Index, m_Style = Style, m_Color = Color, m_Width = Width, m_Dash = Dash, m_Gap = Gap, m_Invert = Invert };
            if (crosswalk) line.SetLook(NewCrosswalk);
            else line.Offsets = m_NewOffsets;
            lines.Add(line);
            return true;
        }

        [Preserve]
        public MarkingToolSystem()
        {
        }
    }
}
