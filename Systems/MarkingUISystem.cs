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
        private ValueBinding<float> m_Angle;
        private ValueBinding<string> m_BaseSide;
        private ValueBinding<bool> m_Invert;
        private ValueBinding<float> m_StartShift;
        private ValueBinding<float> m_EndShift;
        private ValueBinding<float> m_StartCut;
        private ValueBinding<float> m_EndCut;
        private ValueBinding<bool> m_PartSelected;
        private ValueBinding<bool> m_PartHidden;
        private ValueBinding<bool> m_WholeLine;
        private ValueBinding<bool> m_StopLine;
        private ValueBinding<bool> m_MultiSelection;
        private ValueBinding<bool> m_CrosswalkMode;
        private ValueBinding<bool> m_FillerMode;
        private ValueBinding<string> m_Presets;
        private ValueBinding<int> m_ColorInput;
        private ValueBinding<float> m_SizeStep;
        private ValueBinding<float> m_LengthStep;
        private ValueBinding<float> m_AngleStep;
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
            AddBinding(m_Style = new ValueBinding<int>(kGroup, "style", (int)m_Tool.NewLook.Style));
            AddBinding(m_Color = new ValueBinding<string>(kGroup, "color", ToHex(m_Tool.NewLook.Color)));
            AddBinding(m_Width = new ValueBinding<float>(kGroup, "width", m_Tool.NewLook.Width));
            AddBinding(m_Dash = new ValueBinding<float>(kGroup, "dash", m_Tool.NewLook.Dash));
            AddBinding(m_Gap = new ValueBinding<float>(kGroup, "gap", m_Tool.NewLook.Gap));
            // Crosswalk and filler settings: only a selected one has them.
            LineLook crosswalk = MarkingStrokes.DefaultCrosswalk;
            AddBinding(m_Offset = new ValueBinding<float>(kGroup, "offset", crosswalk.Offset));
            AddBinding(m_LineWidth = new ValueBinding<float>(kGroup, "lineWidth", crosswalk.LineWidth));
            AddBinding(m_OffsetAfter = new ValueBinding<float>(kGroup, "offsetAfter", crosswalk.OffsetAfter));
            AddBinding(m_Angle = new ValueBinding<float>(kGroup, "angle", 0f));
            AddBinding(m_BaseSide = new ValueBinding<string>(kGroup, "baseSide", ""));
            AddBinding(m_Invert = new ValueBinding<bool>(kGroup, "invert", false));
            AddBinding(m_StartShift = new ValueBinding<float>(kGroup, "startShift", 0f));
            AddBinding(m_EndShift = new ValueBinding<float>(kGroup, "endShift", 0f));
            AddBinding(m_StartCut = new ValueBinding<float>(kGroup, "startCut", 0f));
            AddBinding(m_EndCut = new ValueBinding<float>(kGroup, "endCut", 0f));

            AddBinding(m_PartSelected = new ValueBinding<bool>(kGroup, "partSelected", false));
            AddBinding(m_PartHidden = new ValueBinding<bool>(kGroup, "partHidden", false));
            AddBinding(m_WholeLine = new ValueBinding<bool>(kGroup, "wholeLine", false));
            AddBinding(m_StopLine = new ValueBinding<bool>(kGroup, "stopLine", false));
            AddBinding(m_MultiSelection = new ValueBinding<bool>(kGroup, "multiSelection", false));
            AddBinding(m_CrosswalkMode = new ValueBinding<bool>(kGroup, "crosswalkMode", false));
            AddBinding(m_FillerMode = new ValueBinding<bool>(kGroup, "fillerMode", false));

            // Quick colours and style templates, shared by every save: the panel owns the JSON, this side only stores it.
            AddBinding(m_Presets = new ValueBinding<string>(kGroup, "presets", LoadPresets()));
            AddBinding(new TriggerBinding<string>(kGroup, "savePresets", SavePresets));
            AddBinding(m_ColorInput = new ValueBinding<int>(kGroup, "colorInput", 0));
            AddBinding(m_SizeStep = new ValueBinding<float>(kGroup, "sizeStep", Setting.kSizeStep));
            AddBinding(m_LengthStep = new ValueBinding<float>(kGroup, "lengthStep", Setting.kLengthStep));
            AddBinding(m_AngleStep = new ValueBinding<float>(kGroup, "angleStep", Setting.kAngleStep));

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
            AddBinding(new TriggerBinding<double>(kGroup, "setAngle", SetAngle));
            AddBinding(new TriggerBinding<double>(kGroup, "stepBaseSide", step => Guard(() => m_Tool.StepBaseSide((int)step))));
            AddBinding(new TriggerBinding<bool, string>(kGroup, "setNewLine", SetNewLine));
            AddBinding(new TriggerBinding<string>(kGroup, "setNewCrosswalk", fields => m_Tool.NewCrosswalk = ParseNewLook(fields, MarkingStrokes.DefaultCrosswalk, MarkingStrokes.IsCrosswalk, out _)));
            AddBinding(new TriggerBinding<string>(kGroup, "setNewFiller", fields => m_Tool.NewFiller = ParseNewLook(fields, MarkingStrokes.DefaultFiller(LineStyle.FillerStripe), MarkingStrokes.IsFiller, out _)));
            AddBinding(new TriggerBinding<bool>(kGroup, "setInvert", invert => EditLook(l => { l.Invert = invert; return l; })));
            // Index in MarkingToolSystem.Offsets: the two shifts, then the two cuts.
            AddBinding(new TriggerBinding<double, double>(kGroup, "setEndOffset", (index, value) => Guard(() => m_Tool.SetOffset((int)index, ClampOffset((int)index, (float)value)))));
            AddBinding(new TriggerBinding(kGroup, "deleteLine", () => Guard(() => m_Tool.DeleteSelectedLine())));
            AddBinding(new TriggerBinding<bool>(kGroup, "setPartHidden", hidden => EditLook(l => { l.Hidden = hidden; return l; })));
        }

        [Preserve]
        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (m_ToggleAction != null && m_ToggleAction.WasPerformedThisFrame()) m_Tool.Toggle();

            // ValueBinding.Update only notifies the UI when the value changed.
            m_Active.Update(m_Tool.IsActive);
            m_NodeSelected.Update(m_Tool.SelectedNode != Unity.Entities.Entity.Null);
            m_LineCount.Update(m_Tool.LineCount + m_Tool.FillerCount);
            m_HideGame.Update(m_Tool.HidesGameMarkings);
            m_CrosswalkMode.Update(m_Tool.CrosswalkMode);
            m_FillerMode.Update(m_Tool.FillerMode);
            m_ColorInput.Update(Mod.Setting != null ? (int)Mod.Setting.ColorInput : 0);
            m_SizeStep.Update(Mod.Setting?.SizeStep ?? Setting.kSizeStep);
            m_LengthStep.Update(Mod.Setting?.LengthStep ?? Setting.kLengthStep);
            m_AngleStep.Update(Mod.Setting?.AngleStep ?? Setting.kAngleStep);
            bool part = PartOrFiller;
            LineLook look = part ? m_Tool.SelectedLook : m_Tool.NewLook;
            m_PartSelected.Update(part);
            m_PartHidden.Update(part && m_Tool.SelectionHasHidden);
            m_WholeLine.Update(m_Tool.SelectionIsWholeLine || m_Tool.HasFiller);
            m_StopLine.Update(m_Tool.IsStopLine);
            m_MultiSelection.Update(m_Tool.IsMultiSelection);
            m_Style.Update((int)look.Style);
            m_Color.Update(ToHex(look.Color));
            m_Width.Update(look.Width);
            m_Dash.Update(look.Dash);
            m_Gap.Update(look.Gap);
            // New lines show the crosswalk fields of a new crosswalk, but a double line's own spacing.
            LineLook extra = part || MarkingStrokes.IsDouble(look.Style) ? look : MarkingStrokes.DefaultCrosswalk;
            m_Offset.Update(extra.Offset);
            m_LineWidth.Update(extra.LineWidth);
            m_OffsetAfter.Update(extra.OffsetAfter);
            m_Angle.Update(look.Angle);
            FillerShape shape = m_Tool.SelectedShape;
            m_BaseSide.Update(shape != null ? shape.BaseSide + 1 + " / " + shape.Curves.Count : "");
            m_Invert.Update(look.Invert);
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

        private bool PartOrFiller => m_Tool.HasSelection || m_Tool.HasFiller;

        /// <summary>Applies a change to the look of every selected part or of the selected filler.</summary>
        private void EditLook(Func<LineLook, LineLook> change) => Guard(() => m_Tool.EditSelection(change));

        private void SetStyle(double value)
        {
            // Crosswalks and fillers come from the Shift and Alt points, not from a style: each family keeps its own styles.
            var style = (LineStyle)(int)value;
            if (!Enum.IsDefined(typeof(LineStyle), style) || MarkingStrokes.IsCrosswalk(style) != m_Tool.SelectionIsCrosswalk || MarkingStrokes.IsFiller(style) != m_Tool.HasFiller) return;
            bool stopLine = m_Tool.IsStopLine;
            // Picking a style paints the whole selection, hidden parts included.
            EditLook(l => { l = MarkingStrokes.WithStyle(l, style, stopLine); l.Hidden = false; return l; });
        }

        private void SetColor(string hex)
        {
            // #RRGGBB keeps each part's opacity, #RRGGBBAA sets it too.
            if (hex == null || !ColorUtility.TryParseHtmlString(hex, out Color color)) return;
            bool withAlpha = hex.Length == 9;
            Color32 Rgba(byte alpha) => new Color32((byte)math.round(color.r * 255f), (byte)math.round(color.g * 255f), (byte)math.round(color.b * 255f), withAlpha ? (byte)math.round(color.a * 255f) : alpha);
            EditLook(l => { l.Color = Rgba(l.Color.a); return l; });
        }

        private void SetWidth(double value)
        {
            float width = math.clamp((float)value, 0.05f, 10f);
            EditLook(l => { l.Width = width; return l; });
        }

        private void SetDash(double value)
        {
            float dash = math.clamp((float)value, 0.1f, 20f);
            EditLook(l => { l.Dash = dash; return l; });
        }

        private void SetGap(double value)
        {
            float gap = math.clamp((float)value, 0.1f, 20f);
            EditLook(l => { l.Gap = gap; return l; });
        }

        private void SetOffset(double value) => EditLook(l => { l.Offset = math.clamp((float)value, 0f, 10f); return l; });
        private void SetOffsetAfter(double value) => EditLook(l => { l.OffsetAfter = math.clamp((float)value, 0f, 10f); return l; });
        private void SetLineWidth(double value) => EditLook(l => { l.LineWidth = math.clamp((float)value, 0.05f, 10f); return l; });
        private void SetAngle(double value) => EditLook(l => { l.Angle = ClampAngle(l.Style, (float)value); return l; });

        // Between the two arms of a chevron, else from the side the pattern is laid on.
        private static float ClampAngle(LineStyle style, float angle) => style == LineStyle.FillerChevron ? math.clamp(angle, 30f, 150f) : math.clamp(angle, -90f, 90f);

        private static float ClampOffset(int index, float value) => index < 2 ? math.clamp(value, -10f, 10f) : math.clamp(value, 0f, 100f);

        /// <summary>The look and offsets of new lines, or of new stop lines; fields as ParseNewLook.</summary>
        private void SetNewLine(bool stopLine, string fields)
        {
            LineLook look = ParseNewLook(fields, MarkingStrokes.DefaultLine(stopLine), style => !MarkingStrokes.IsCrosswalk(style) && !MarkingStrokes.IsFiller(style), out float4 offsets);
            if (stopLine) { m_Tool.NewStopLook = look; m_Tool.NewStopOffsets = offsets; }
            else { m_Tool.NewLook = look; m_Tool.NewOffsets = offsets; }
        }

        /// <summary>
        /// A default template as "style|#RRGGBBAA|width|dash|gap|offset|line|after|angle|invert|startShift|endShift|startCut|endCut"
        /// (bindings.ts newLookFields): new lines, crosswalks or fillers, and the crosswalk preview, take its look.
        /// "" for none, or a style outside the family, gives the mod's own. The offsets are for lines, as MarkingToolSystem.Offsets.
        /// </summary>
        private static LineLook ParseNewLook(string fields, LineLook look, Func<LineStyle, bool> inFamily, out float4 offsets)
        {
            offsets = float4.zero;
            string[] f = (fields ?? "").Split('|');
            float Number(int i, float min, float max, float fallback) =>
                float.TryParse(f[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? math.clamp(v, min, max) : fallback;
            if (f.Length != 14 || !int.TryParse(f[0], out int style) || !Enum.IsDefined(typeof(LineStyle), (LineStyle)style) || !inFamily((LineStyle)style)) return look;
            look.Style = (LineStyle)style;
            if (ColorUtility.TryParseHtmlString(f[1], out Color color)) look.Color = color;
            look.Width = Number(2, 0.05f, 10f, look.Width);
            look.Dash = Number(3, 0.1f, 20f, look.Dash);
            look.Gap = Number(4, 0.1f, 20f, look.Gap);
            // The panel fills these for every template: lines have none, but a double line's spacing.
            if (MarkingStrokes.IsDouble(look.Style)) look.LineWidth = Number(6, 0.05f, 10f, look.LineWidth);
            if (MarkingStrokes.IsCrosswalk(look.Style) || MarkingStrokes.IsFiller(look.Style))
            {
                look.Offset = Number(5, 0f, 10f, look.Offset);
                look.LineWidth = Number(6, 0.05f, 10f, look.LineWidth);
                look.OffsetAfter = Number(7, 0f, 10f, look.OffsetAfter);
                look.Angle = ClampAngle(look.Style, Number(8, -90f, 150f, look.Angle));
            }
            look.Invert = f[9] == "1";
            for (int i = 0; i < 4; i++) offsets[i] = ClampOffset(i, Number(10 + i, -10f, 100f, 0f));
            return look;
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
                // Through a temporary file: a crash mid-write must not leave a truncated presets.json.
                string tmp = PresetsPath + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(PresetsPath)) File.Replace(tmp, PresetsPath, null);
                else File.Move(tmp, PresetsPath);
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
