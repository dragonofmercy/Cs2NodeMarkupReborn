using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using IMT.Systems;

namespace IMT
{
    public class Mod : IMod
    {
        public static ILog log = LogManager.GetLogger($"{nameof(IMT)}.{nameof(Mod)}").SetShowsErrorsInUI(false);
        public static Setting Setting { get; private set; }

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));

            Setting = new Setting(this);
            Setting.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Setting));
            // Must run before any GetAction(): the actions come from the binding properties.
            Setting.RegisterKeyBindings();
            AssetDatabase.global.LoadSettings(nameof(IMT), Setting, new Setting(this));

            updateSystem.UpdateAt<MarkingToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<MarkingRenderSystem>(SystemUpdatePhase.Rendering);
            // After the game's own lane hiding (Modification5), so our tag has the last word before rendering.
            updateSystem.UpdateAt<GameMarkingHideSystem>(SystemUpdatePhase.ModificationEnd);
            updateSystem.UpdateAt<EdgeRemapSystem>(SystemUpdatePhase.ModificationEnd);
            updateSystem.UpdateAt<MarkingUISystem>(SystemUpdatePhase.UIUpdate);
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
            if (Setting != null)
            {
                Setting.UnregisterInOptionsUI();
                Setting = null;
            }
        }
    }
}
