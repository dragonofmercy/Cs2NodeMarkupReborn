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
    /// between them, or a part to select it; the panel edits the selection. Two edge points with no line between them draw one and
    /// select it whole. Holding Shift shows the crosswalk points: two of the same road end toggle a crosswalk.
    /// A click on a crosswalk selects it whole. Holding Alt draws a filler: click around an area, its first marker again to close it.
    /// Holding Ctrl, two markers select the lines between them and a click on a part adds it to the selection or removes it.
    /// Right click steps back: last corner, pending click, selection, intersection, then tool.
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

        /// <summary>Looks of the next line and stop line: their default templates, set by the panel.</summary>
        public LineLook NewLook = MarkingStrokes.DefaultLine(false), NewStopLook = MarkingStrokes.DefaultLine(true);
        /// <summary>Their offsets, as <see cref="Offsets"/>.</summary>
        public float4 NewOffsets, NewStopOffsets;
        /// <summary>Look of the next crosswalk (preview and creation): the default crosswalk template, set by the panel.</summary>
        public LineLook NewCrosswalk = MarkingStrokes.DefaultCrosswalk;
        /// <summary>Look of the next filler.</summary>
        public LineLook NewFiller = MarkingStrokes.DefaultFiller(LineStyle.FillerStripe);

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
        /// <summary>While Ctrl is held (outside crosswalk and filler modes): two markers select the lines between them, a click on a part toggles it.</summary>
        public bool PathMode { get; private set; }
        /// <summary>The markers, refreshed every frame: the first Points.Count entries are the edge points in Points order.</summary>
        public readonly List<Anchor> Anchors = new List<Anchor>();
        public int HoveredAnchor { get; private set; } = -1;
        public int FirstAnchor { get; private set; } = -1;
        /// <summary>The marker a Ctrl click picked with nothing selected (index in Anchors), -1 if none: kept when Ctrl is released, the next Ctrl click on a marker selects the lines from it.</summary>
        public int PathStart { get; private set; } = -1;
        /// <summary>Where the pointer is on the road, when it is on one.</summary>
        public float3? Cursor { get; private set; }

        /// <summary>While Alt is held or a contour is started: only the markers that can be its next corner are shown and picked.</summary>
        public bool FillerMode { get; private set; }
        /// <summary>The corners picked so far, as indices in Anchors: dropped when these change.</summary>
        public readonly List<int> Contour = new List<int>();
        /// <summary>The markers that can be clicked next in filler mode, refreshed every frame.</summary>
        public readonly List<int> Candidates = new List<int>();
        /// <summary>The sides between the corners picked so far, then the one to the hovered marker.</summary>
        public readonly List<Bezier4x3> ContourCurves = new List<Bezier4x3>();
        /// <summary>The free area under the pointer with Alt held (indices into Anchors), filled by a click; empty when there is none.</summary>
        public readonly List<int> AutoArea = new List<int>();
        /// <summary>The fillers of the selected intersection, refreshed every frame like Parts.</summary>
        public readonly List<FillerShape> FillerShapes = new List<FillerShape>();
        /// <summary>Index in FillerShapes.</summary>
        public int HoveredFiller { get; private set; } = -1;
        /// <summary>Index in the MarkingFiller buffer; never set together with a line selection.</summary>
        public int SelectedFiller { get; private set; } = -1;
        // Both read the buffer: the panel also asks while a city loads, when the node of the last selection is already destroyed.
        public bool HasFiller => SelectedFiller >= 0 && SelectedFiller < FillerCount;
        public int FillerCount => SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingFiller>(SelectedNode) && EntityManager.HasBuffer<MarkingFillerVertex>(SelectedNode)
            ? EntityManager.GetBuffer<MarkingFiller>(SelectedNode, true).Length : 0;
        private readonly Dictionary<int, Bezier4x3> m_Axes = new Dictionary<int, Bezier4x3>();
        private readonly List<ContourVertex> m_ContourVertices = new List<ContourVertex>();

        /// <summary>Indices into Parts of the selected parts, re-resolved every frame.</summary>
        public readonly List<int> SelectedParts = new List<int>();
        public bool HasSelection => SelectedParts.Count > 0;
        // SelectedParts is in axis order.
        private int LastSelected => SelectedParts[SelectedParts.Count - 1];
        /// <summary>Every entry of the selection covers its whole line.</summary>
        public bool SelectionIsWholeLine => HasSelection && m_Selection.TrueForAll(entry => entry.Range.x <= 1e-3f && entry.Range.y >= 1f - 1e-3f);
        /// <summary>The selection spans more than one entry (several lines, or pieces of one).</summary>
        public bool IsMultiSelection => HasSelection && m_Selection.Count > 1;
        /// <summary>The selection joins two points of one road end: a stop line (its own templates).</summary>
        public bool IsStopLine => HasSelection && !IsMultiSelection && MarkingPoints.SameEnd(Main.EdgeA, Main.IndexA, Main.EdgeB, Main.IndexB);
        /// <summary>Look shown in the panel: the selected part closest to the start of the range, or the selected filler.</summary>
        public LineLook SelectedLook => HasSelection ? Parts[m_SelLookPart].Look : HasFiller ? EntityManager.GetBuffer<MarkingFiller>(SelectedNode, true)[SelectedFiller].Look : default;
        /// <summary>The selection is a crosswalk (always whole): it takes crosswalk styles only.</summary>
        public bool SelectionIsCrosswalk => HasSelection && Parts[m_SelLookPart].Crosswalk;

        /// <summary>The ends of the selected whole line or crosswalk can be shifted sideways.</summary>
        public bool CanOffset => HasSelection && !IsMultiSelection && SelectionIsWholeLine && Main.Line < LineCount;
        /// <summary>
        /// The ends of the selection, whole line or not, can be cut (not a crosswalk). LineCount: the panel also asks
        /// while a city loads, when the node of the last selection is already destroyed.
        /// </summary>
        public bool CanTrim => HasSelection && !IsMultiSelection && !SelectionIsCrosswalk && Main.Line < LineCount;
        /// <summary>
        /// Sideways shifts (x: A end, y: B end) and cuts (z: A, w: B) of the selected line. Selected segments
        /// have no shifts, and the cuts of the two ends of the selection.
        /// </summary>
        private float4 EndOffsets
        {
            get
            {
                if (CanOffset) return EntityManager.GetBuffer<MarkingLine>(SelectedNode, true)[Main.Line].Offsets;
                if (CanTrim) return new float4(0f, 0f, Parts[SelectedParts[0]].Look.CutA, Parts[LastSelected].Look.CutB);
                return float4.zero;
            }
            set
            {
                if (!CanOffset)
                {
                    if (!CanTrim) return;
                    int first = SelectedParts[0], last = LastSelected;
                    EditParts((index, look) =>
                    {
                        if (index == first) look.CutA = value.z;
                        if (index == last) look.CutB = value.w;
                        return look;
                    });
                    return;
                }
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode);
                MarkingLine line = lines[Main.Line];
                line.Offsets = value;
                lines[Main.Line] = line;
            }
        }

        /// <summary>The same as the panel shows them: shifts of the start (x) and end (y), positive towards the sidewalk for a stop line, then their cuts (z, w).</summary>
        public float4 Offsets
        {
            get
            {
                GetStart(out _, out bool startIsB, out float2 sign);
                return MarkingStrokes.ToEndView(EndOffsets, startIsB, sign);
            }
        }

        /// <param name="index">Component of <see cref="Offsets"/> to set; a shift (0 or 1) does nothing on segments, a cut (2 or 3) nothing on a crosswalk.</param>
        public void SetOffset(int index, float value)
        {
            if (index < 2 ? !CanOffset : !CanTrim) return;
            float4 offsets = Offsets;
            offsets[index] = value;
            GetStart(out _, out bool startIsB, out float2 sign);
            EndOffsets = MarkingStrokes.FromEndView(offsets, startIsB, sign);
        }

        /// <summary>The start of the selection and how its offsets are shown, see GetLineView.</summary>
        /// <param name="start">Index in Anchors (road points lead it) of the start of the line or of the selected segments, -1 when there is none.</param>
        public void GetStart(out int start, out bool startIsB, out float2 sign)
        {
            start = -1;
            startIsB = false;
            sign = 1f;
            if (!CanOffset && !CanTrim) return;
            int a = MarkingPoints.IndexOf(Points, Main.EdgeA, Main.IndexA), b = MarkingPoints.IndexOf(Points, Main.EdgeB, Main.IndexB);
            start = a;
            if (a >= 0 && b >= 0)
            {
                GetLineView(Points[a], Points[b], out startIsB, out sign);
                if (startIsB) start = b;
            }
            if (CanOffset) return;
            float t = startIsB ? Parts[LastSelected].Range.y : Parts[SelectedParts[0]].Range.x;
            start = Anchors.FindIndex(anchor => anchor.Hits.Exists(hit => hit.Line == Main.Line && hit.T == t));
        }

        /// <summary>
        /// A line starts at its A end, the first point picked, and its offsets (sign: start x, end y) go right. A stop line or a
        /// crosswalk starts at its sidewalk end whatever the order, and its offsets go inwards, so positive shortens it at both
        /// ends: a template gives the same line on both sides of a road.
        /// </summary>
        private static void GetLineView(NodePoint a, NodePoint b, out bool startIsB, out float2 sign)
        {
            startIsB = false;
            sign = 1f;
            if (!a.SameEnd(b)) return;
            startIsB = MarkingStrokes.StopLineStartsAtB(a.Point, b.Point, a.SideDistance, b.SideDistance);
            // Seen from the start, the end lies towards the sidewalk when the start is not left of it: inwards is the other way.
            float towardsSidewalk = MarkingStrokes.IsLeftOf(a.Point, b.Point) != startIsB ? -1f : 1f;
            sign = new float2(-towardsSidewalk, towardsSidewalk);
        }

        public bool SelectionHasHidden => SelectedParts.Exists(index => Parts[index].Look.Hidden);
        /// <summary>The cut axis of each entry of the selection, in entry order. Valid only when HasSelection.</summary>
        public readonly List<Bezier4x3> SelectionBands = new List<Bezier4x3>();

        // An entry of the selection: its line endpoints and a [from, to] range of its axis, re-resolved against Parts every frame.
        private struct SelectionEntry
        {
            public Entity EdgeA, EdgeB;
            public byte IndexA, IndexB;
            // A stop line and a crosswalk may join the same two points.
            public bool Crosswalk;
            public float2 Range;
            // Index in the MarkingLine buffer, -1 when not found.
            public int Line;
        }

        // Entry 0 plays the single selection's role: look shown, stop line, start marker, offsets.
        private readonly List<SelectionEntry> m_Selection = new List<SelectionEntry>();
        // Valid only when HasSelection.
        private SelectionEntry Main => m_Selection[0];
        private int m_SelLookPart = -1;
        private int m_LastClickLine = -1;
        private float m_LastClickTime;
        // A press on a road point, clicked on release unless dragged first.
        private int m_PressAnchor = -1;
        private float3 m_PressPosition;
        private float m_PressOffset, m_PressBack;
        private Entity m_PressEdge;
        private int m_PressIndex;
        public bool IsDragging { get; private set; }

        public bool IsActive => m_ToolSystem.activeTool == this;

        public int LineCount => SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingLine>(SelectedNode) ? EntityManager.GetBuffer<MarkingLine>(SelectedNode, true).Length : 0;

        private int m_ErrorCount;
        /// <summary>The node Parts, Anchors and FillerShapes were built for, and its hash then.</summary>
        private Entity m_LayoutNode;
        private int m_LayoutHash;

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
            // Those it does not have are ignored.
            if (SelectedNode != Entity.Null) EntityManager.RemoveComponent(SelectedNode, new ComponentTypeSet(ComponentType.ReadWrite<MarkingLine>(), ComponentType.ReadWrite<MarkingSegment>(),
                ComponentType.ReadWrite<MarkingPointOffset>(), ComponentType.ReadWrite<MarkingFiller>(), ComponentType.ReadWrite<MarkingFillerVertex>()));
            Contour.Clear();
            FirstPoint = FirstAnchor = PathStart = -1;
            ClearSelection();
        }

        /// <summary>Applies a change to the look of the selected filler, or of each selected part, so a single-field change keeps the other fields of every part.</summary>
        public void EditSelection(Func<LineLook, LineLook> change)
        {
            if (HasFiller)
            {
                DynamicBuffer<MarkingFiller> fillers = EntityManager.GetBuffer<MarkingFiller>(SelectedNode);
                MarkingFiller filler = fillers[SelectedFiller];
                filler.SetLook(change(filler.Look));
                fillers[SelectedFiller] = filler;
                return;
            }
            if (!HasSelection) return;
            if (SelectionIsCrosswalk)
            {
                // A crosswalk has no segments: its look is the line's.
                DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode);
                MarkingLine line = lines[Main.Line];
                line.SetLook(change(line.Look));
                lines[Main.Line] = line;
                return;
            }
            EditParts((_, look) => change(look));
        }

        /// <summary>
        /// Applies a change to the look of each selected part (given with its index in Parts), in Parts too: the next edit of the frame
        /// reads it. The MarkingSegment entries of each selected line are rewritten from its parts, all of them: a crossing may have moved since they were saved.
        /// </summary>
        private void EditParts(Func<int, LineLook, LineLook> change)
        {
            // Before reading the lines: adding the buffer is a structural change.
            DynamicBuffer<MarkingSegment> segments = EntityManager.HasBuffer<MarkingSegment>(SelectedNode) ? EntityManager.GetBuffer<MarkingSegment>(SelectedNode) : EntityManager.AddBuffer<MarkingSegment>(SelectedNode);
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
            for (int e = 0; e < m_Selection.Count; e++)
            {
                int lineIndex = m_Selection[e].Line;
                // Several entries may share a line (its segments are keyed by its endpoints): rewrite it once.
                if (m_Selection.FindIndex(entry => entry.Line == lineIndex) < e) continue;
                MarkingLine line = lines[lineIndex];
                for (int i = segments.Length - 1; i >= 0; i--)
                {
                    if (segments[i].IsOn(line)) segments.RemoveAt(i);
                }
                for (int index = 0; index < Parts.Count; index++)
                {
                    LinePart part = Parts[index];
                    if (part.Line != lineIndex) continue;
                    if (SelectedParts.Contains(index)) part.Look = change(index, part.Look);
                    Parts[index] = part;
                    segments.Add(MarkingSegment.Create(line, new LookRange { From = part.Range.x, To = part.Range.y, Look = part.Look }));
                }
            }
        }

        private void ClearSelection()
        {
            m_Selection.Clear();
            SelectedParts.Clear();
            SelectionBands.Clear();
            m_SelLookPart = SelectedFiller = -1;
        }

        // Every node change resets the pending clicks.
        private void SelectNode(Entity node)
        {
            SelectedNode = node;
            FirstPoint = FirstAnchor = m_PressAnchor = PathStart = -1;
            IsDragging = false;
            Contour.Clear();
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
            HoveredPoint = HoveredPart = HoveredAnchor = HoveredFiller = -1;
            FillerMode = false;
            Points.Clear();
            Parts.Clear();
            Anchors.Clear();
            FillerShapes.Clear();
            Candidates.Clear();
            ContourCurves.Clear();
            m_LayoutNode = Entity.Null;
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
            SelectedParts.Clear(); // indices into Parts: never left stale if this update throws
            int anchorCount = Anchors.Count;
            Candidates.Clear();
            ContourCurves.Clear();
            HoveredFiller = -1;
            AutoArea.Clear();
            Surface.Clear();
            if (SelectedNode != Entity.Null) MarkingPoints.GetNodePoints(EntityManager, SelectedNode, Points, Surface);
            if (FirstPoint >= Points.Count) FirstPoint = -1;
            // The layout finds every crossing of every pair of lines: too slow for every frame, it is built again only when the node changes.
            int hash = SelectedNode != Entity.Null ? MarkingLayout.GetHash(EntityManager, SelectedNode, Points) : 0;
            if (SelectedNode != m_LayoutNode || hash != m_LayoutHash)
            {
                m_LayoutNode = SelectedNode;
                m_LayoutHash = hash;
                Parts.Clear();
                Anchors.Clear();
                FillerShapes.Clear();
                if (SelectedNode != Entity.Null) MarkingLayout.Build(EntityManager, SelectedNode, Points, Parts, Anchors, FillerShapes);
            }
            if (Anchors.Count != anchorCount) Contour.Clear();
            Keyboard keyboard = Keyboard.current;
            // Not while typing in a panel field: Shift there is for capitals.
            bool hasKeys = keyboard != null && !InputManager.instance.hasInputFieldFocus;
            bool filler = Contour.Count > 0 || (hasKeys && keyboard.altKey.isPressed);
            bool crosswalk = !filler && hasKeys && keyboard.shiftKey.isPressed;
            bool path = !filler && !crosswalk && hasKeys && keyboard.ctrlKey.isPressed;
            if (crosswalk != CrosswalkMode || filler != FillerMode || path != PathMode)
            {
                CrosswalkMode = crosswalk;
                FillerMode = filler;
                PathMode = path;
                FirstPoint = FirstAnchor = m_PressAnchor = -1;
                IsDragging = false;
            }
            if (FirstAnchor >= Anchors.Count) FirstAnchor = -1;
            ResolveSelection();
            if (FillerMode) FindCandidates();
            // The panel's Delete button and Visibility switch, from the keyboard.
            if (hasKeys && keyboard.deleteKey.wasPressedThisFrame) DeleteSelectedLine();
            if (hasKeys && keyboard.hKey.wasPressedThisFrame) ToggleSelectionHidden();

            HoveredNode = Entity.Null;
            HoveredPoint = -1;
            HoveredPart = -1;
            HoveredAnchor = -1;
            bool hasHit = GetRaycastResult(out Entity hitEntity, out RaycastHit hit);
            Cursor = hasHit ? hit.m_HitPosition : (float3?)null;
            Mouse mouse = Mouse.current;
            if (m_PressAnchor >= 0 && UpdateDrag(mouse, hasHit, hit.m_HitPosition)) return;
            if (hasHit)
            {
                float2 position = hit.m_HitPosition.xz;
                if (!CrosswalkMode)
                {
                    HoveredAnchor = FindMarker(position);
                    if (FillerMode && HoveredAnchor < 0 && Contour.Count == 0)
                    {
                        // Off the markers, the area under the pointer: an existing filler there is picked, else the free area is offered.
                        HoveredFiller = PickFiller(position);
                        // Its outline in ContourCurves, as a started contour's: no corner is picked yet.
                        if (HoveredFiller < 0) MarkingContour.FindArea(m_ContourVertices, m_Axes, position, AutoArea, ContourCurves);
                    }
                    if (!FillerMode && HoveredAnchor < 0 && FirstAnchor < 0)
                    {
                        // Lines win, but from closer inside a filler: those around a narrow one would leave nothing of it to click.
                        int inside = PickFiller(position);
                        HoveredPart = FindPart(position, inside >= 0 ? 0.3f : 1f);
                        if (HoveredPart < 0) HoveredFiller = inside;
                    }
                }
                else
                {
                    float best = kPillPickRadius;
                    for (int i = 0; i < Points.Count; i++)
                    {
                        // No crosswalk across the ring of a roundabout.
                        if (MarkingPoints.IsRing(Points[i].Index)) continue;
                        float distance = MathUtils.Distance(CrosswalkPill(Points[i].Point).xz, position, out _);
                        if (distance < best) { best = distance; HoveredPoint = i; }
                    }
                }
                if (HoveredPoint < 0 && HoveredAnchor < 0 && HoveredPart < 0 && HoveredFiller < 0 && AutoArea.Count == 0 && Contour.Count == 0)
                {
                    Entity node = MarkingPoints.GetNode(EntityManager, hitEntity, hit.m_HitPosition);
                    if (node != SelectedNode) HoveredNode = node;
                }
            }

            if (FillerMode) BuildContourCurves();

            // The raw mouse as well: the game masks plain actions while a modifier key is held.
            InputManager input = InputManager.instance;
            bool overWorld = input != null && input.controlOverWorld;
            if (applyAction.WasPressedThisFrame() || (overWorld && mouse != null && mouse.leftButton.wasPressedThisFrame))
            {
                // A road point waits for the release: the press may be the start of a drag. Ring points have no limits: not dragged.
                if (!CrosswalkMode && !FillerMode && HoveredAnchor >= 0 && HoveredAnchor < Points.Count && Points[HoveredAnchor].Limits.x < Points[HoveredAnchor].Limits.y && mouse != null && mouse.leftButton.isPressed)
                {
                    m_PressAnchor = HoveredAnchor;
                    m_PressPosition = hit.m_HitPosition;
                    m_PressEdge = Points[HoveredAnchor].Edge;
                    m_PressIndex = Points[HoveredAnchor].Index;
                    m_PressOffset = Points[HoveredAnchor].Offset;
                    m_PressBack = Points[HoveredAnchor].Back;
                }
                else OnClick();
            }
            else if (secondaryApplyAction.WasPressedThisFrame() || (overWorld && mouse != null && mouse.rightButton.wasPressedThisFrame)) OnBack();
        }

        private void FindCandidates()
        {
            MarkingLayout.GetAxes(Parts, m_Axes);
            m_ContourVertices.Clear();
            for (int i = 0; i < Anchors.Count; i++) m_ContourVertices.Add(MarkingLayout.GetVertex(Points, Anchors, i));
            MarkingContour.GetCandidates(m_ContourVertices, Contour, m_Axes, Candidates);
        }

        /// <summary>The filler under the pointer (index into FillerShapes), the next one down when the selected one is there; -1 if none.</summary>
        private int PickFiller(float2 position)
        {
            return MarkingContour.Pick(FillerShapes.Count, FillerShapes.FindIndex(shape => shape.Index == SelectedFiller), i => MarkingContour.Contains(FillerShapes[i].Polygon, position));
        }

        private void BuildContourCurves()
        {
            if (Contour.Count == 0) return;
            bool closing = HoveredAnchor == Contour[0];
            m_ContourVertices.Clear();
            foreach (int anchor in Contour) m_ContourVertices.Add(MarkingLayout.GetVertex(Points, Anchors, anchor));
            if (HoveredAnchor >= 0 && !closing) m_ContourVertices.Add(MarkingLayout.GetVertex(Points, Anchors, HoveredAnchor));
            MarkingContour.TryGetCurves(m_ContourVertices, m_Axes, closing, ContourCurves, out _);
        }

        private void ResolveSelection()
        {
            if (SelectedFiller >= 0 && !FillerShapes.Exists(shape => shape.Index == SelectedFiller)) SelectedFiller = -1;
            SelectedParts.Clear();
            SelectionBands.Clear();
            if (m_Selection.Count == 0) return;
            bool hasLines = SelectedNode != Entity.Null && EntityManager.HasBuffer<MarkingLine>(SelectedNode);
            DynamicBuffer<MarkingLine> lines = hasLines ? EntityManager.GetBuffer<MarkingLine>(SelectedNode, true) : default;
            for (int e = 0; e < m_Selection.Count; e++)
            {
                SelectionEntry entry = m_Selection[e];
                bool IsEntryLine(int i) => i >= 0 && i < lines.Length && lines[i].IsFrom(entry.EdgeA, entry.IndexA, entry.EdgeB, entry.IndexB) && lines[i].IsCrosswalk == entry.Crosswalk;
                // Last frame's index first: lines only move when one is removed.
                if (!hasLines) entry.Line = -1;
                else if (!IsEntryLine(entry.Line))
                {
                    entry.Line = -1;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (IsEntryLine(i)) { entry.Line = i; break; }
                    }
                }
                int first = SelectedParts.Count, lookPart = -1;
                float from = float.MaxValue;
                for (int i = 0; entry.Line >= 0 && i < Parts.Count; i++)
                {
                    LinePart part = Parts[i];
                    float middle = (part.Range.x + part.Range.y) * 0.5f;
                    if (part.Line != entry.Line || middle < entry.Range.x || middle > entry.Range.y) continue;
                    SelectedParts.Add(i);
                    if (part.Range.x < from)
                    {
                        from = part.Range.x;
                        lookPart = i;
                    }
                }
                if (SelectedParts.Count == first)
                {
                    m_Selection.RemoveAt(e--);
                    continue;
                }
                if (e == 0) m_SelLookPart = lookPart;
                // Follow the parts: a dragged neighbour point moves the crossings, the band and next frame's pick stay on them.
                entry.Range = new float2(Parts[SelectedParts[first]].Range.x, Parts[LastSelected].Range.y);
                m_Selection[e] = entry;
                SelectionBands.Add(MathUtils.Cut(Parts[SelectedParts[first]].Axis, entry.Range));
            }
            if (m_Selection.Count == 0) ClearSelection();
        }

        private int FindMarker(float2 position)
        {
            List<int> among = FillerMode ? Candidates : null;
            int found = MarkingAnchors.Find(Anchors, position, kPointPickRadius, among);
            if (found >= Points.Count && math.distance(Anchors[found].Position.xz, position) > kCrossingPickRadius) found = MarkingAnchors.Find(Anchors.GetRange(0, Points.Count), position, kPointPickRadius, among);
            return found;
        }

        /// <summary>The selectable part (hidden ones included) whose axis is closest to the cursor, within max(halo, its width); -1 if none.</summary>
        private int FindPart(float2 position, float halo)
        {
            int found = -1;
            float best = float.MaxValue;
            for (int i = 0; i < Parts.Count; i++)
            {
                LinePart part = Parts[i];
                float distance = MathUtils.Distance(MathUtils.Cut(part.Axis, part.Range).xz, position, out _);
                float reach = part.Crosswalk ? MarkingStrokes.CrosswalkDepth(part.Look) * 0.5f : part.Look.Width;
                if (distance <= math.max(halo, reach) && distance < best)
                {
                    best = distance;
                    found = i;
                }
            }
            return found;
        }

        private static SelectionEntry EntryOf(MarkingLine line, float2 range) => new SelectionEntry
        {
            EdgeA = line.m_EdgeA, IndexA = line.m_IndexA, EdgeB = line.m_EdgeB, IndexB = line.m_IndexB, Crosswalk = line.IsCrosswalk, Range = range, Line = -1,
        };

        private void Select(int lineIndex, float2 range)
        {
            m_Selection.Clear();
            m_Selection.Add(EntryOf(EntityManager.GetBuffer<MarkingLine>(SelectedNode, true)[lineIndex], range));
            SelectedFiller = -1;
            ResolveSelection();
        }

        /// <summary>
        /// A Ctrl click on a marker. With lines selected, the selection goes on to it from its nearest end that has a way there.
        /// With nothing (or a crosswalk or filler) selected, the first one is the start, kept until a plain click or a right click,
        /// and the next one selects the lines between them.
        /// </summary>
        private void CtrlClickMarker(int marker)
        {
            var starts = new List<int>();
            if (HasSelection && !SelectionIsCrosswalk)
            {
                foreach (SelectionEntry entry in m_Selection)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        float t = entry.Range[side];
                        int end = Anchors.FindIndex(anchor => anchor.Hits.Exists(hit => hit.Line == entry.Line && math.abs(hit.T - t) < 1e-3f));
                        if (end >= 0 && !starts.Contains(end)) starts.Add(end);
                    }
                }
                if (starts.Contains(marker)) return;
                float2 at = Anchors[marker].Position.xz;
                starts.Sort((x, y) => math.distance(Anchors[x].Position.xz, at).CompareTo(math.distance(Anchors[y].Position.xz, at)));
                // Going on from the selection drops a pending start, linked or not.
                PathStart = -1;
            }
            else
            {
                if (HasSelection || HasFiller) ClearSelection();
                if (PathStart < 0 || PathStart >= Anchors.Count) PathStart = marker;
                else if (PathStart == marker) PathStart = -1;
                else starts.Add(PathStart);
            }
            var spans = new List<PathSpan>();
            foreach (int start in starts)
            {
                if (!TryLink(start, marker, spans)) continue;
                AddSpans(spans);
                PathStart = -1;
                break;
            }
        }

        /// <summary>The lines from one marker to another into spans: the one line through both as a plain click would (never a detour the chord costs of the path search could prefer), else the path search.</summary>
        private bool TryLink(int from, int to, List<PathSpan> spans)
        {
            spans.Clear();
            // A node may have fillers and no MarkingLine buffer: no line, no path.
            if (LineCount == 0) return false;
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
            if (MarkingAnchors.TryGetRange(Anchors[from], Anchors[to], out int line, out float2 range) && !lines[line].IsCrosswalk)
            {
                spans.Add(new PathSpan { Line = line, Range = range });
                return true;
            }
            return MarkingAnchors.TryGetPath(Anchors, Points.Count, from, to, l => !lines[l].IsCrosswalk, spans);
        }

        /// <summary>Adds one entry per span of a path (from TryLink, no crosswalks) to the selection; touching entries of a line merge.</summary>
        private void AddSpans(List<PathSpan> spans)
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
            foreach (PathSpan span in spans) AddEntry(EntryOf(lines[span.Line], span.Range));
            SelectedFiller = -1;
            ResolveSelection();
        }

        /// <summary>
        /// Adds an entry to the selection, merged with the entries of its line it touches or overlaps (kept at the first of them),
        /// so a line selected in pieces counts as one.
        /// </summary>
        private void AddEntry(SelectionEntry entry)
        {
            int at = m_Selection.Count;
            for (int i = 0; i < m_Selection.Count; i++)
            {
                SelectionEntry other = m_Selection[i];
                bool sameLine = other.EdgeA == entry.EdgeA && other.IndexA == entry.IndexA && other.EdgeB == entry.EdgeB && other.IndexB == entry.IndexB && other.Crosswalk == entry.Crosswalk;
                if (!sameLine || other.Range.x > entry.Range.y + 1e-3f || entry.Range.x > other.Range.y + 1e-3f) continue;
                entry.Range = new float2(math.min(entry.Range.x, other.Range.x), math.max(entry.Range.y, other.Range.y));
                entry.Line = other.Line;
                m_Selection.RemoveAt(i);
                at = math.min(at, i);
                // The wider range may now touch an entry already passed.
                i = -1;
            }
            m_Selection.Insert(at, entry);
        }

        /// <summary>Adds a part (index in Parts) to the selection, or cuts it out of its entry when selected.</summary>
        private void TogglePart(int part)
        {
            LinePart toggled = Parts[part];
            if (!SelectedParts.Contains(part))
            {
                AddEntry(EntryOf(EntityManager.GetBuffer<MarkingLine>(SelectedNode, true)[toggled.Line], toggled.Range));
                SelectedFiller = -1;
                ResolveSelection();
                return;
            }
            float middle = (toggled.Range.x + toggled.Range.y) * 0.5f;
            int e = m_Selection.FindIndex(entry => entry.Line == toggled.Line && middle >= entry.Range.x && middle <= entry.Range.y);
            if (e < 0) return;
            SelectionEntry before = m_Selection[e], after = before;
            before.Range.y = toggled.Range.x;
            after.Range.x = toggled.Range.y;
            bool Keeps(SelectionEntry piece) => piece.Range.y - piece.Range.x >= 1e-3f;
            m_Selection.RemoveAt(e);
            if (Keeps(after)) m_Selection.Insert(e, after);
            if (Keeps(before)) m_Selection.Insert(e, before);
            if (m_Selection.Count == 0) ClearSelection();
            else ResolveSelection();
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
            float2 delta = (position - m_PressPosition).xz;
            if (!IsDragging && math.length(delta) < kDragThreshold) return true;
            if (!IsDragging)
            {
                IsDragging = true;
                FirstAnchor = -1;
                // Anchors are renumbered as the point moves: a pending Ctrl start would point at another marker.
                PathStart = -1;
            }
            // The road end can be skewed: split the move between its two axes, along the road end and back into the road.
            float2 side = p.Across.xz, back = -MarkingPoints.Flat(p.Point.Direction).xz;
            float det = side.x * back.y - side.y * back.x;
            bool solvable = math.abs(det) > 0.01f;
            float moved = solvable ? (delta.x * back.y - delta.y * back.x) / det : math.dot(delta, side);
            float pulled = solvable ? (side.x * delta.y - side.y * delta.x) / det : 0f;
            // Either on the road end, sliding along it, or back on its own lane border, sliding along that line only: never both.
            float backBy = math.clamp(m_PressBack + pulled, -MarkingPoints.kMaxBack, MarkingPoints.kMaxBack);
            if (math.abs(backBy) < kDragSnap || (m_PressBack == 0f && math.abs(pulled) <= math.abs(moved))) backBy = 0f;
            float offset = backBy != 0f ? 0f : math.clamp(m_PressOffset + moved, p.Limits.x, p.Limits.y);
            if (math.abs(offset) < kDragSnap) offset = 0f;
            SetPointOffset(p.Edge, p.Index, offset, backBy);
            return true;
        }

        private void SetPointOffset(Entity edge, int index, float offset, float back)
        {
            bool has = EntityManager.HasBuffer<MarkingPointOffset>(SelectedNode);
            if (!has && offset == 0f && back == 0f) return;
            DynamicBuffer<MarkingPointOffset> offsets = has ? EntityManager.GetBuffer<MarkingPointOffset>(SelectedNode) : EntityManager.AddBuffer<MarkingPointOffset>(SelectedNode);
            for (int i = offsets.Length - 1; i >= 0; i--)
            {
                if (offsets[i].m_Edge == edge && offsets[i].m_Index == index) offsets.RemoveAt(i);
            }
            if (offset != 0f || back != 0f) offsets.Add(new MarkingPointOffset { m_Edge = edge, m_Index = (byte)index, m_Offset = offset, m_Back = back });
            if (offsets.Length == 0) EntityManager.RemoveComponent<MarkingPointOffset>(SelectedNode);
        }

        private void OnClick()
        {
            // Any plain click forgets the Ctrl start.
            if (!PathMode) PathStart = -1;
            if (FillerMode)
            {
                if (HoveredAnchor >= 0)
                {
                    ClearSelection();
                    // The first corner is only a candidate when it closes the area.
                    if (Contour.Count > 0 && HoveredAnchor == Contour[0]) CreateFiller();
                    else Contour.Add(HoveredAnchor);
                }
                else if (HoveredFiller >= 0)
                {
                    ClearSelection();
                    SelectedFiller = FillerShapes[HoveredFiller].Index;
                }
                else if (AutoArea.Count > 0)
                {
                    ClearSelection();
                    Contour.AddRange(AutoArea);
                    CreateFiller(MarkingContour.ShortestSide(ContourCurves));
                }
                else if (HoveredNode != Entity.Null) SelectNode(HoveredNode);
            }
            else if (!CrosswalkMode)
            {
                if (HoveredAnchor >= 0)
                {
                    if (PathMode) CtrlClickMarker(HoveredAnchor);
                    // A new pair of markers replaces the current selection.
                    else if (FirstAnchor < 0)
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
                        if (ToggleLine(Points[FirstAnchor], Points[HoveredAnchor], false)) SelectLastLine();
                        FirstAnchor = -1;
                    }
                    else FirstAnchor = HoveredAnchor;
                }
                else if (HoveredPart >= 0 && PathMode && !Parts[HoveredPart].Crosswalk && !SelectionIsCrosswalk && !HasFiller)
                {
                    TogglePart(HoveredPart);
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
                else if (HoveredFiller >= 0)
                {
                    ClearSelection();
                    SelectedFiller = FillerShapes[HoveredFiller].Index;
                }
                else if (HoveredNode != Entity.Null) SelectNode(HoveredNode);
            }
            else if (HoveredPoint >= 0)
            {
                // A crosswalk spans one road end: a point of another road starts over from there.
                if (FirstPoint < 0 || !Points[FirstPoint].SameEnd(Points[HoveredPoint])) FirstPoint = HoveredPoint;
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
            if (Contour.Count > 0) Contour.RemoveAt(Contour.Count - 1);
            else if (FirstAnchor >= 0) FirstAnchor = -1;
            else if (PathStart >= 0) PathStart = -1;
            else if (HasSelection || HasFiller) ClearSelection();
            else if (FirstPoint >= 0) FirstPoint = -1;
            else if (SelectedNode != Entity.Null) SelectNode(Entity.Null);
            else Toggle();
        }

        /// <summary>Saves the closed contour with NewFiller and selects it.</summary>
        /// <param name="baseSide">The side its pattern is laid from, the default one when -1.</param>
        private void CreateFiller(int baseSide = -1)
        {
            var corners = new List<MarkingFillerVertex>();
            DynamicBuffer<MarkingLine> lines = LineCount > 0 ? EntityManager.GetBuffer<MarkingLine>(SelectedNode, true) : default;
            bool named = MarkingLayout.CreateVertices(lines, Points, Anchors, Contour, corners);
            Contour.Clear();
            if (!named) return;
            // Both buffers before getting either: adding one moves the other.
            if (!EntityManager.HasBuffer<MarkingFiller>(SelectedNode)) EntityManager.AddBuffer<MarkingFiller>(SelectedNode);
            if (!EntityManager.HasBuffer<MarkingFillerVertex>(SelectedNode)) EntityManager.AddBuffer<MarkingFillerVertex>(SelectedNode);
            DynamicBuffer<MarkingFiller> fillers = EntityManager.GetBuffer<MarkingFiller>(SelectedNode);
            DynamicBuffer<MarkingFillerVertex> vertices = EntityManager.GetBuffer<MarkingFillerVertex>(SelectedNode);
            var filler = new MarkingFiller { m_VertexCount = corners.Count, m_BaseSide = baseSide + 1 };
            filler.SetLook(NewFiller);
            fillers.Add(filler);
            foreach (MarkingFillerVertex corner in corners) vertices.Add(corner);
            SelectedFiller = fillers.Length - 1;
        }

        /// <summary>Shape of the selected filler, null when there is none (or not yet: shapes are built each frame).</summary>
        public FillerShape SelectedShape => HasFiller ? FillerShapes.Find(shape => shape.Index == SelectedFiller) : null;

        /// <summary>Measures the pattern of the selected filler from its next side, or the one before (step -1).</summary>
        public void StepBaseSide(int step)
        {
            FillerShape shape = SelectedShape;
            if (shape == null) return;
            int count = shape.Curves.Count;
            // In the shape too: the next click of the frame starts from it.
            shape.BaseSide = ((shape.BaseSide + step) % count + count) % count;
            DynamicBuffer<MarkingFiller> fillers = EntityManager.GetBuffer<MarkingFiller>(SelectedNode);
            MarkingFiller filler = fillers[SelectedFiller];
            filler.m_BaseSide = shape.BaseSide + 1;
            fillers[SelectedFiller] = filler;
        }

        /// <summary>Selects the whole line added last, from the next frame, once the layout has it.</summary>
        private void SelectLastLine()
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode, true);
            MarkingLine line = lines[lines.Length - 1];
            ClearSelection();
            m_Selection.Add(EntryOf(line, new float2(0f, 1f)));
        }

        /// <summary>Hides the selected line or span, or shows it when part of it is hidden. Crosswalks and fillers have no visibility.</summary>
        public void ToggleSelectionHidden()
        {
            if (!HasSelection || Main.Crosswalk) return;
            bool hidden = !SelectionHasHidden;
            EditSelection(l => { l.Hidden = hidden; return l; });
        }

        public void DeleteSelectedLine()
        {
            if (HasFiller) RemoveFillers((index, _) => index == SelectedFiller);
            else if (SelectionIsWholeLine)
            {
                List<int> indices = m_Selection.ConvertAll(entry => entry.Line);
                // From the highest: RemoveLine shifts the indices after it (and clears the selection, already copied). Whole-line entries of one line merge: no duplicates.
                indices.Sort((x, y) => y.CompareTo(x));
                foreach (int index in indices) RemoveLine(index);
            }
        }

        /// <summary>Removes the fillers of the selected node with a corner that matches (given with the index of its filler), and deselects.</summary>
        private void RemoveFillers(Func<int, MarkingFillerVertex, bool> match)
        {
            if (FillerCount == 0) return;
            DynamicBuffer<MarkingFiller> fillers = EntityManager.GetBuffer<MarkingFiller>(SelectedNode);
            DynamicBuffer<MarkingFillerVertex> vertices = EntityManager.GetBuffer<MarkingFillerVertex>(SelectedNode);
            // From the last one, so that the indices and runs still to visit do not move.
            int start = vertices.Length;
            for (int i = fillers.Length - 1; i >= 0; i--)
            {
                int count = fillers[i].m_VertexCount;
                start -= count;
                bool found = false;
                for (int k = start; k < start + count; k++) found |= match(i, vertices[k]);
                if (!found) continue;
                fillers.RemoveAt(i);
                vertices.RemoveRange(start, count);
            }
            if (fillers.Length == 0)
            {
                EntityManager.RemoveComponent<MarkingFiller>(SelectedNode);
                EntityManager.RemoveComponent<MarkingFillerVertex>(SelectedNode);
            }
            ClearSelection();
        }

        /// <summary>Removes a line of the selected node with the look ranges of its parts, and the fillers with a corner where it crosses another.</summary>
        private void RemoveLine(int index)
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(SelectedNode);
            MarkingLine removed = lines[index];
            // A crosswalk has no segments nor crossings, but may join the same two points as a stop line that has.
            bool crosswalk = removed.IsCrosswalk;
            lines.RemoveAt(index);
            if (lines.Length == 0) EntityManager.RemoveComponent<MarkingLine>(SelectedNode);
            if (!crosswalk && EntityManager.HasBuffer<MarkingSegment>(SelectedNode))
            {
                DynamicBuffer<MarkingSegment> segments = EntityManager.GetBuffer<MarkingSegment>(SelectedNode);
                for (int s = segments.Length - 1; s >= 0; s--)
                {
                    if (segments[s].IsOn(removed)) segments.RemoveAt(s);
                }
                if (segments.Length == 0) EntityManager.RemoveComponent<MarkingSegment>(SelectedNode);
            }
            if (!crosswalk) RemoveFillers((_, corner) => corner.IsCrossingOf(removed));
            ClearSelection();
        }

        /// <summary>
        /// Removes the line (crosswalk or not, as asked) between two points, or draws it with the look set for new ones (NewLook,
        /// NewStopLook or NewCrosswalk); true when it drew one.
        /// </summary>
        private bool ToggleLine(NodePoint a, NodePoint b, bool crosswalk)
        {
            DynamicBuffer<MarkingLine> lines = EntityManager.HasBuffer<MarkingLine>(SelectedNode) ? EntityManager.GetBuffer<MarkingLine>(SelectedNode) : EntityManager.AddBuffer<MarkingLine>(SelectedNode);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Connects(a.Edge, a.Index, b.Edge, b.Index) || lines[i].IsCrosswalk != crosswalk) continue;
                RemoveLine(i);
                return false;
            }

            var line = new MarkingLine { m_EdgeA = a.Edge, m_IndexA = (byte)a.Index, m_EdgeB = b.Edge, m_IndexB = (byte)b.Index };
            bool stopLine = a.SameEnd(b);
            line.SetLook(crosswalk ? NewCrosswalk : stopLine ? NewStopLook : NewLook);
            if (!crosswalk)
            {
                GetLineView(a, b, out bool startIsB, out float2 sign);
                line.Offsets = MarkingStrokes.FromEndView(stopLine ? NewStopOffsets : NewOffsets, startIsB, sign);
            }
            lines.Add(line);
            return true;
        }

        [Preserve]
        public MarkingToolSystem()
        {
        }
    }
}
