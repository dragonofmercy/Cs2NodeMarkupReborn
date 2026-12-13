using System;
using System.IO;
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
        private ValueBinding<float> m_Offset;
        private ValueBinding<float> m_LineWidth;
        private ValueBinding<float> m_OffsetAfter;
        private ValueBinding<bool> m_Invert;
        private ValueBinding<float> m_StartShift;
        private ValueBinding<float> m_EndShift;
        private ValueBinding<float> m_StartCut;
        private ValueBinding<float> m_EndCut;
        private ValueBinding<bool> m_PartSelected;
        private ValueBinding<bool> m_PartHidden;
        private ValueBinding<bool> m_NewLine;
        private ValueBinding<bool> m_WholeLine;
        private ValueBinding<bool> m_StopLine;
        private ValueBinding<bool> m_CrosswalkMode;
        private ValueBinding<string> m_Presets;
        private ValueBinding<int> m_ColorInput;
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
            // Crosswalk settings: only a selected crosswalk has them.
            LineLook crosswalk = MarkingStrokes.DefaultCrosswalk;
            AddBinding(m_Offset = new ValueBinding<float>(kGroup, "offset", crosswalk.Offset));
            AddBinding(m_LineWidth = new ValueBinding<float>(kGroup, "lineWidth", crosswalk.LineWidth));
            AddBinding(m_OffsetAfter = new ValueBinding<float>(kGroup, "offsetAfter", crosswalk.OffsetAfter));
            AddBinding(m_Invert = new ValueBinding<bool>(kGroup, "invert", false));
            AddBinding(m_StartShift = new ValueBinding<float>(kGroup, "startShift", 0f));
            AddBinding(m_EndShift = new ValueBinding<float>(kGroup, "endShift", 0f));
            AddBinding(m_StartCut = new ValueBinding<float>(kGroup, "startCut", 0f));
            AddBinding(m_EndCut = new ValueBinding<float>(kGroup, "endCut", 0f));

            AddBinding(m_PartSelected = new ValueBinding<bool>(kGroup, "partSelected", false));
            AddBinding(m_PartHidden = new ValueBinding<bool>(kGroup, "partHidden", false));
            AddBinding(m_NewLine = new ValueBinding<bool>(kGroup, "newLine", false));
            AddBinding(m_WholeLine = new ValueBinding<bool>(kGroup, "wholeLine", false));
            AddBinding(m_StopLine = new ValueBinding<bool>(kGroup, "stopLine", false));
            AddBinding(m_CrosswalkMode = new ValueBinding<bool>(kGroup, "crosswalkMode", false));

            // Quick colours and style templates, shared by every save: the panel owns the JSON, this side only stores it.
            AddBinding(m_Presets = new ValueBinding<string>(kGroup, "presets", LoadPresets()));
            AddBinding(new TriggerBinding<string>(kGroup, "savePresets", SavePresets));
            AddBinding(m_ColorInput = new ValueBinding<int>(kGroup, "colorInput", 0));

            // Numbers arrive from JavaScript as doubles.
            AddBinding(new TriggerBinding(kGroup, "toggle", () => m_Tool.Toggle()));
            AddBinding(new TriggerBinding(kGroup, "clearNode", () => m_Tool.ClearSelectedNode()));
            AddBinding(new TriggerBinding(kGroup, "toggleHideGame", () => m_Tool.ToggleHideGameMarkings()));
            AddBinding(new TriggerBinding<double>(kGroup, "setStyle", SetStyle));
            AddBinding(new TriggerBinding<string>(kGroup, "setColor", SetColor));
            AddBinding(new TriggerBinding<double>(kGroup, "setWidth", SetWidth));
            AddBinding(new TriggerBinding<double>(kGroup, "setDash", SetDash));
            AddBinding(new TriggerBinding<double>(kGroup, "setGap", SetGap));
            AddBinding(new TriggerBinding<double>(kGroup, "setOffset", SetOffset));
            AddBinding(new TriggerBinding<double>(kGroup, "setLineWidth", SetLineWidth));
            AddBinding(new TriggerBinding<double>(kGroup, "setOffsetAfter", SetOffsetAfter));
            AddBinding(new TriggerBinding<string>(kGroup, "setNewCrosswalk", SetNewCrosswalk));
            AddBinding(new TriggerBinding<bool>(kGroup, "setInvert", invert => { if (!EditPart(l => { l.Invert = invert; return l; })) m_Tool.Invert = invert; }));
            // Index in MarkingToolSystem.Offsets: the two shifts, then the two cuts.
            AddBinding(new TriggerBinding<double, double>(kGroup, "setEndOffset", (index, value) => Guard(() => m_Tool.SetOffset((int)index, index < 2 ? math.clamp((float)value, -10f, 10f) : math.clamp((float)value, 0f, 100f)))));
            AddBinding(new TriggerBinding(kGroup, "deleteLine", () => Guard(() => m_Tool.DeleteSelectedLine())));
            AddBinding(new TriggerBinding(kGroup, "createLine", () => Guard(() => m_Tool.CreateNewLine(m_Tool.Style))));
            AddBinding(new TriggerBinding<bool>(kGroup, "setPartHidden", hidden => Guard(() => m_Tool.EditSelection(l => { l.Hidden = hidden; return l; }))));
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
            m_CrosswalkMode.Update(m_Tool.CrosswalkMode);
            m_ColorInput.Update(Mod.Setting != null ? (int)Mod.Setting.ColorInput : 0);
            bool part = m_Tool.HasSelection;
            LineLook look = part ? m_Tool.SelectedLook : default;
            m_PartSelected.Update(part);
            m_PartHidden.Update(part && m_Tool.SelectionHasHidden);
            m_NewLine.Update(m_Tool.HasNewLine);
            m_WholeLine.Update(m_Tool.SelectionIsWholeLine);
            m_StopLine.Update(m_Tool.IsStopLine);
            m_Style.Update(part ? (int)look.Style : (int)m_Tool.Style);
            m_Color.Update(ToHex(part ? look.Color : m_Tool.Color));
            m_Width.Update(part ? look.Width : m_Tool.Width);
            m_Dash.Update(part ? look.Dash : m_Tool.Dash);
            m_Gap.Update(part ? look.Gap : m_Tool.Gap);
            LineLook crosswalk = part ? look : MarkingStrokes.DefaultCrosswalk;
            m_Offset.Update(crosswalk.Offset);
            m_LineWidth.Update(crosswalk.LineWidth);
            m_OffsetAfter.Update(crosswalk.OffsetAfter);
            m_Invert.Update(part ? look.Invert : m_Tool.Invert);
            float4 offsets = m_Tool.Offsets;
            m_StartShift.Update(offsets.x);
            m_EndShift.Update(offsets.y);
            m_StartCut.Update(offsets.z);
            m_EndCut.Update(offsets.w);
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
            // Crosswalks come from the Shift points, not from a style: a crosswalk keeps crosswalk styles, a line line styles.
            int line = (int)value == (int)LineStyle.SharkTeeth ? (int)value : math.clamp((int)value, 0, (int)LineStyle.Zebra - 1);
            var style = m_Tool.SelectionIsCrosswalk
                ? (LineStyle)math.clamp((int)value, (int)LineStyle.Zebra, (int)LineStyle.ChessBoard)
                : (LineStyle)line;
            // Picking a style paints the whole selection, hidden parts included.
            bool stopLine = m_Tool.IsStopLine;
            if (EditPart(l => { l = MarkingStrokes.WithStyle(l, style, stopLine); l.Hidden = false; return l; })) return;
            LineLook next = MarkingStrokes.WithStyle(new LineLook { Style = m_Tool.Style, Width = m_Tool.Width, Dash = m_Tool.Dash, Gap = m_Tool.Gap }, style, stopLine);
            m_Tool.Style = next.Style;
            m_Tool.Width = next.Width;
            m_Tool.Dash = next.Dash;
            m_Tool.Gap = next.Gap;
        }

        private void SetColor(string hex)
        {
            // #RRGGBB keeps each part's opacity, #RRGGBBAA sets it too.
            if (hex == null || !ColorUtility.TryParseHtmlString(hex, out Color color)) return;
            bool withAlpha = hex.Length == 9;
            Color32 Rgba(byte alpha) => new Color32((byte)math.round(color.r * 255f), (byte)math.round(color.g * 255f), (byte)math.round(color.b * 255f), withAlpha ? (byte)math.round(color.a * 255f) : alpha);
            if (!EditPart(l => { l.Color = Rgba(l.Color.a); return l; })) m_Tool.Color = Rgba(m_Tool.Color.a);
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

        // Crosswalk settings edit the selected crosswalk only.
        private void SetOffset(double value) => EditPart(l => { l.Offset = math.clamp((float)value, 0f, 10f); return l; });
        private void SetOffsetAfter(double value) => EditPart(l => { l.OffsetAfter = math.clamp((float)value, 0f, 10f); return l; });
        private void SetLineWidth(double value) => EditPart(l => { l.LineWidth = math.clamp((float)value, 0.05f, 10f); return l; });

        /// <summary>
        /// The default crosswalk template as "style|#RRGGBBAA|width|dash|gap|offset|line|after" (bindings.ts setNewCrosswalk), "" for none:
        /// new crosswalks and their preview take its look.
        /// </summary>
        private void SetNewCrosswalk(string fields)
        {
            LineLook look = MarkingStrokes.DefaultCrosswalk;
            string[] f = (fields ?? "").Split('|');
            float Number(int i, float min, float max, float fallback) =>
                float.TryParse(f[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? math.clamp(v, min, max) : fallback;
            if (f.Length == 8 && int.TryParse(f[0], out int style))
            {
                look.Style = (LineStyle)math.clamp(style, (int)LineStyle.Zebra, (int)LineStyle.ChessBoard);
                if (ColorUtility.TryParseHtmlString(f[1], out Color color)) look.Color = color;
                look.Width = Number(2, 0.05f, 10f, look.Width);
                look.Dash = Number(3, 0.1f, 20f, look.Dash);
                look.Gap = Number(4, 0.1f, 20f, look.Gap);
                look.Offset = Number(5, 0f, 10f, look.Offset);
                look.LineWidth = Number(6, 0.05f, 10f, look.LineWidth);
                look.OffsetAfter = Number(7, 0f, 10f, look.OffsetAfter);
            }
            m_Tool.NewCrosswalk = look;
        }

        private static string PresetsPath => Path.Combine(Application.persistentDataPath, "ModsSettings", "IMT", "presets.json");

        private static string LoadPresets()
        {
            try { return File.Exists(PresetsPath) ? File.ReadAllText(PresetsPath) : ""; }
            catch (Exception e)
            {
                Mod.log.Warn(e, "Could not read " + PresetsPath);
                return "";
            }
        }

        private void SavePresets(string json)
        {
            if (json == null) return;
            m_Presets.Update(json);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PresetsPath));
                File.WriteAllText(PresetsPath, json);
            }
            catch (Exception e)
            {
                Mod.log.Warn(e, "Could not write " + PresetsPath);
            }
        }

        private static string ToHex(Color32 color)
        {
            return "#" + color.r.ToString("X2") + color.g.ToString("X2") + color.b.ToString("X2") + color.a.ToString("X2");
        }

        [Preserve]
        public MarkingUISystem()
        {
        }
    }
}
