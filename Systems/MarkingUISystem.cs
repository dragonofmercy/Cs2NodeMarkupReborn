using System;
using Colossal.UI.Binding;
using Game;
using Game.Input;
using Game.UI;
using IMT.Markings;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace IMT.Systems
{
    /// <summary>Bindings between the tool and the panel (UI/src), group "IMT".</summary>
    public partial class MarkingUISystem : UISystemBase
    {
        public const string kGroup = "IMT";

        public override GameMode gameMode => GameMode.Game;

        private MarkingToolSystem m_Tool;
        private ProxyAction m_ToggleAction;
        private ValueBinding<bool> m_Active;
        private ValueBinding<bool> m_NodeSelected;
        private ValueBinding<int> m_LineCount;
        private ValueBinding<bool> m_HideGame;
        private ValueBinding<int> m_Style;
        private ValueBinding<string> m_Color;
        private ValueBinding<float> m_Width;
        private ValueBinding<float> m_Dash;
        private ValueBinding<float> m_Gap;
        private ValueBinding<bool> m_PartSelected;
        private ValueBinding<bool> m_PartHidden;
        private ValueBinding<bool> m_NewLine;
        private ValueBinding<bool> m_WholeLine;
        private ValueBinding<bool> m_EditMode;
        private int m_ErrorCount;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<MarkingToolSystem>();
            m_ToggleAction = Mod.Setting?.GetAction(Setting.kToggleToolAction);
            if (m_ToggleAction != null) m_ToggleAction.shouldBeEnabled = true;

            AddBinding(m_Active = new ValueBinding<bool>(kGroup, "active", false));
            AddBinding(m_NodeSelected = new ValueBinding<bool>(kGroup, "nodeSelected", false));
            AddBinding(m_LineCount = new ValueBinding<int>(kGroup, "lineCount", 0));
            AddBinding(m_HideGame = new ValueBinding<bool>(kGroup, "hideGame", false));
            AddBinding(m_Style = new ValueBinding<int>(kGroup, "style", (int)m_Tool.Style));
            AddBinding(m_Color = new ValueBinding<string>(kGroup, "color", ToHex(m_Tool.Color)));
            AddBinding(m_Width = new ValueBinding<float>(kGroup, "width", m_Tool.Width));
            AddBinding(m_Dash = new ValueBinding<float>(kGroup, "dash", m_Tool.Dash));
            AddBinding(m_Gap = new ValueBinding<float>(kGroup, "gap", m_Tool.Gap));

            AddBinding(m_PartSelected = new ValueBinding<bool>(kGroup, "partSelected", false));
            AddBinding(m_PartHidden = new ValueBinding<bool>(kGroup, "partHidden", false));
            AddBinding(m_NewLine = new ValueBinding<bool>(kGroup, "newLine", false));
            AddBinding(m_WholeLine = new ValueBinding<bool>(kGroup, "wholeLine", false));
            AddBinding(m_EditMode = new ValueBinding<bool>(kGroup, "editMode", false));

            // Numbers arrive from JavaScript as doubles.
            AddBinding(new TriggerBinding(kGroup, "toggle", () => m_Tool.Toggle()));
            AddBinding(new TriggerBinding(kGroup, "clearNode", () => m_Tool.ClearSelectedNode()));
            AddBinding(new TriggerBinding(kGroup, "toggleHideGame", () => m_Tool.ToggleHideGameMarkings()));
            AddBinding(new TriggerBinding<double>(kGroup, "setStyle", SetStyle));
            AddBinding(new TriggerBinding<string>(kGroup, "setColor", SetColor));
            AddBinding(new TriggerBinding<double>(kGroup, "setWidth", SetWidth));
            AddBinding(new TriggerBinding<double>(kGroup, "setDash", SetDash));
            AddBinding(new TriggerBinding<double>(kGroup, "setGap", SetGap));
            AddBinding(new TriggerBinding(kGroup, "toggleEditMode", () => Guard(() => m_Tool.SetEditMode(!m_Tool.EditMode))));
            // One value for the whole selection, taken from the part shown in the panel.
            AddBinding(new TriggerBinding(kGroup, "deleteLine", () => Guard(() => m_Tool.DeleteSelectedLine())));
            AddBinding(new TriggerBinding(kGroup, "togglePartHidden", () => Guard(() => { bool hidden = !m_Tool.SelectionHasHidden; m_Tool.EditSelection(l => { l.Hidden = hidden; return l; }); })));
        }

        [Preserve]
        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (m_ToggleAction != null && m_ToggleAction.WasPerformedThisFrame()) m_Tool.Toggle();

            // ValueBinding.Update only notifies the UI when the value changed.
            m_Active.Update(m_Tool.IsActive);
            m_NodeSelected.Update(m_Tool.SelectedNode != Unity.Entities.Entity.Null);
            m_LineCount.Update(m_Tool.LineCount);
            m_HideGame.Update(m_Tool.HidesGameMarkings);
            m_EditMode.Update(m_Tool.EditMode);
            bool part = m_Tool.HasSelection;
            LineLook look = part ? m_Tool.SelectedLook : default;
            m_PartSelected.Update(part);
            m_PartHidden.Update(part && m_Tool.SelectionHasHidden);
            m_NewLine.Update(m_Tool.HasNewLine);
            m_WholeLine.Update(m_Tool.SelectionIsWholeLine);
            m_Style.Update(part ? (int)look.Style : (int)m_Tool.Style);
            m_Color.Update(ToHex(part ? look.Color : m_Tool.Color));
            m_Width.Update(part ? look.Width : m_Tool.Width);
            m_Dash.Update(part ? look.Dash : m_Tool.Dash);
            m_Gap.Update(part ? look.Gap : m_Tool.Gap);
        }

        // UI triggers run outside the tool's try/catch: log a few errors, never throw into the UI.
        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                if (m_ErrorCount++ < 3) Mod.log.Error(e);
            }
        }

        // Applies a change to the look of every selected part; returns false when nothing is selected.
        private bool EditPart(Func<LineLook, LineLook> change)
        {
            if (!m_Tool.HasSelection) return false;
            Guard(() => m_Tool.EditSelection(change));
            return true;
        }

        private void SetStyle(double value)
        {
            var style = (LineStyle)math.clamp((int)value, 0, (int)LineStyle.Zebra);
            if (m_Tool.HasNewLine)
            {
                if (style != LineStyle.Zebra) Guard(() => m_Tool.CreateNewLine(style));
                return;
            }
            if (m_Tool.HasSelection)
            {
                // Picking a style paints the whole selection, hidden parts included.
                if (style != LineStyle.Zebra) EditPart(l => { l.Style = style; l.Hidden = false; return l; });
                return;
            }
            // Switching to or from a crosswalk swaps the meaning of the lengths: load that style's defaults.
            if (style == LineStyle.Zebra && m_Tool.Style != LineStyle.Zebra) { m_Tool.Width = 2f; m_Tool.Dash = 0.4f; m_Tool.Gap = 0.6f; }
            else if (style != LineStyle.Zebra && m_Tool.Style == LineStyle.Zebra) { m_Tool.Width = 0.15f; m_Tool.Dash = 1.5f; m_Tool.Gap = 1.5f; }
            m_Tool.Style = style;
        }

        private void SetColor(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color color)) return;
            Color32 Rgb(byte alpha) => new Color32((byte)(color.r * 255f), (byte)(color.g * 255f), (byte)(color.b * 255f), alpha);
            if (!EditPart(l => { l.Color = Rgb(l.Color.a); return l; })) m_Tool.Color = Rgb(m_Tool.Color.a);
        }

        private void SetWidth(double value)
        {
            float width = math.clamp((float)value, 0.05f, 10f);
            if (!EditPart(l => { l.Width = width; return l; })) m_Tool.Width = width;
        }

        private void SetDash(double value)
        {
            float dash = math.clamp((float)value, 0.1f, 20f);
            if (!EditPart(l => { l.Dash = dash; return l; })) m_Tool.Dash = dash;
        }

        private void SetGap(double value)
        {
            float gap = math.clamp((float)value, 0.1f, 20f);
            if (!EditPart(l => { l.Gap = gap; return l; })) m_Tool.Gap = gap;
        }

        private static string ToHex(Color32 color)
        {
            return "#" + color.r.ToString("X2") + color.g.ToString("X2") + color.b.ToString("X2");
        }

        [Preserve]
        public MarkingUISystem()
        {
        }
    }
}
