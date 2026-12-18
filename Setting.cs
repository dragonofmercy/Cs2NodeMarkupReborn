using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;
using Game.UI;
using IMT.Systems;

namespace IMT
{
    [FileLocation(nameof(IMT))]
    [SettingsUIGroupOrder(kInterfaceGroup, kKeybindingGroup)]
    [SettingsUIShowGroupName(kInterfaceGroup, kKeybindingGroup)]
    [SettingsUIKeyboardAction(kToggleToolAction, ActionType.Button, usages: new string[] { Usages.kDefaultUsage, Usages.kToolUsage })]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kInterfaceGroup = "Interface";
        public const string kKeybindingGroup = "KeyBinding";
        public const string kToggleToolAction = "ToggleTool";
        public const float kSizeStep = 0.05f, kLengthStep = 0.25f, kAngleStep = 5f;

        public Setting(IMod mod) : base(mod)
        {
        }

        [SettingsUISection(kSection, kInterfaceGroup)]
        public ColorInputMode ColorInput { get; set; } = ColorInputMode.Hex;

        [SettingsUISlider(min = 0.01f, max = 1f, step = 0.01f, unit = Unit.kFloatTwoFractions)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public float SizeStep { get; set; } = kSizeStep;

        [SettingsUISlider(min = 0.01f, max = 5f, step = 0.01f, unit = Unit.kFloatTwoFractions)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public float LengthStep { get; set; } = kLengthStep;

        [SettingsUISlider(min = 1f, max = 45f, step = 1f, unit = Unit.kInteger)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public float AngleStep { get; set; } = kAngleStep;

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
            ColorInput = ColorInputMode.Hex;
            SizeStep = kSizeStep;
            LengthStep = kLengthStep;
            AngleStep = kAngleStep;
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
                { m_Setting.GetOptionGroupLocaleID(Setting.kInterfaceGroup), "Interface" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kKeybindingGroup), "Key bindings" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ColorInput)), "Color input" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ColorInput)), "How the panel edits a color: hexadecimal with an opacity in percent, or red, green, blue and alpha fields (0-255)." },
                { m_Setting.GetEnumValueLocaleID(ColorInputMode.Hex), "Hex + opacity" },
                { m_Setting.GetEnumValueLocaleID(ColorInputMode.Rgba), "RGBA" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.SizeStep)), "Size step" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.SizeStep)), "How much the mouse wheel and the +/- buttons change a width, a spacing or a side offset, in meters." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LengthStep)), "Length step" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LengthStep)), "How much the mouse wheel and the +/- buttons change a dash, a space, an offset or a trim, in meters." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AngleStep)), "Angle step" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AngleStep)), "How much the mouse wheel and the +/- buttons change an angle, in degrees." },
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
