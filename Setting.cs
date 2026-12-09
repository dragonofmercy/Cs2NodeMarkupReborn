using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;
using IMT.Systems;

namespace IMT
{
    [FileLocation(nameof(IMT))]
    [SettingsUIGroupOrder(kRenderingGroup, kInterfaceGroup, kKeybindingGroup)]
    [SettingsUIShowGroupName(kRenderingGroup, kInterfaceGroup, kKeybindingGroup)]
    [SettingsUIKeyboardAction(kToggleToolAction, ActionType.Button, usages: new string[] { Usages.kDefaultUsage, Usages.kToolUsage })]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kRenderingGroup = "Rendering";
        public const string kInterfaceGroup = "Interface";
        public const string kKeybindingGroup = "KeyBinding";
        public const string kToggleToolAction = "ToggleTool";

        public Setting(IMod mod) : base(mod)
        {
        }

        [SettingsUISection(kSection, kRenderingGroup)]
        public RenderMode RenderMode { get; set; } = RenderMode.Decal;

        [SettingsUISection(kSection, kInterfaceGroup)]
        public ColorInputMode ColorInput { get; set; } = ColorInputMode.Hex;

        [SettingsUIKeyboardBinding(BindingKeyboard.L, kToggleToolAction, ctrl: true)]
        [SettingsUISection(kSection, kKeybindingGroup)]
        public ProxyBinding ToggleToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindingGroup)]
        public bool ResetBindings
        {
            set { ResetKeyBindings(); }
        }

        public override void SetDefaults()
        {
            RenderMode = RenderMode.Decal;
            ColorInput = ColorInputMode.Hex;
        }
    }

    /// <summary>How the panel edits a colour. Same order as COLOR_INPUT in UI/src/bindings.ts.</summary>
    public enum ColorInputMode
    {
        Hex,
        Rgba,
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;

        public LocaleEN(Setting setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Intersection Marking Tool" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Main" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kRenderingGroup), "Rendering" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kInterfaceGroup), "Interface" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kKeybindingGroup), "Key bindings" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ColorInput)), "Color input" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ColorInput)), "How the panel edits a color: hexadecimal with an opacity in percent, or red, green, blue and alpha fields (0-255)." },
                { m_Setting.GetEnumValueLocaleID(ColorInputMode.Hex), "Hex + opacity" },
                { m_Setting.GetEnumValueLocaleID(ColorInputMode.Rgba), "RGBA" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RenderMode)), "Marking rendering" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RenderMode)), "Decal: projected on the road like the game's own markings, under vehicles. Overlay: always visible, unlit, drawn over vehicles. Applies immediately." },
                { m_Setting.GetEnumValueLocaleID(RenderMode.Decal), "Decal" },
                { m_Setting.GetEnumValueLocaleID(RenderMode.Overlay), "Overlay" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ToggleToolBinding)), "Open the marking tool" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ToggleToolBinding)), "Opens or closes the intersection marking tool." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ResetBindings)), "Reset key bindings" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ResetBindings)), "Reset all key bindings of the mod." },
                { m_Setting.GetBindingKeyLocaleID(Setting.kToggleToolAction), "Open the marking tool" },
                { m_Setting.GetBindingMapLocaleID(), "Intersection Marking Tool" },
            };
        }

        public void Unload()
        {
        }
    }
}
