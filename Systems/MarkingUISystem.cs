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

            // Numbers arrive from JavaScript as doubles.
            AddBinding(new TriggerBinding(kGroup, "toggle", () => m_Tool.Toggle()));
            AddBinding(new TriggerBinding(kGroup, "clearNode", () => m_Tool.ClearSelectedNode()));
            AddBinding(new TriggerBinding(kGroup, "toggleHideGame", () => m_Tool.ToggleHideGameMarkings()));
            AddBinding(new TriggerBinding<double>(kGroup, "setStyle", SetStyle));
            AddBinding(new TriggerBinding<string>(kGroup, "setColor", SetColor));
            AddBinding(new TriggerBinding<double>(kGroup, "setWidth", value => m_Tool.Width = math.clamp((float)value, 0.05f, 10f)));
            AddBinding(new TriggerBinding<double>(kGroup, "setDash", value => m_Tool.Dash = math.clamp((float)value, 0.1f, 20f)));
            AddBinding(new TriggerBinding<double>(kGroup, "setGap", value => m_Tool.Gap = math.clamp((float)value, 0.1f, 20f)));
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
            m_Style.Update((int)m_Tool.Style);
            m_Color.Update(ToHex(m_Tool.Color));
            m_Width.Update(m_Tool.Width);
            m_Dash.Update(m_Tool.Dash);
            m_Gap.Update(m_Tool.Gap);
        }

        private void SetStyle(double value)
        {
            var style = (LineStyle)math.clamp((int)value, 0, (int)LineStyle.Zebra);
            // Switching to or from a crosswalk swaps the meaning of the lengths: load that style's defaults.
            if (style == LineStyle.Zebra && m_Tool.Style != LineStyle.Zebra) { m_Tool.Width = 2f; m_Tool.Dash = 0.4f; m_Tool.Gap = 0.6f; }
            else if (style != LineStyle.Zebra && m_Tool.Style == LineStyle.Zebra) { m_Tool.Width = 0.15f; m_Tool.Dash = 1.5f; m_Tool.Gap = 1.5f; }
            m_Tool.Style = style;
        }

        private void SetColor(string hex)
        {
            if (ColorUtility.TryParseHtmlString(hex, out Color color)) m_Tool.Color = new Color32((byte)(color.r * 255f), (byte)(color.g * 255f), (byte)(color.b * 255f), m_Tool.Color.a);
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
