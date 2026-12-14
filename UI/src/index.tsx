import { ModRegistrar } from "cs2/modding";
import { Launcher, MarkingPanel, setGameModules } from "./Panel";

const register: ModRegistrar = (moduleRegistry) => {
    // Not part of the modding API: the panel falls back to plain buttons, and to no colour sliders, when the game moves them.
    const get = (path: string, name: string) => {
        try { return moduleRegistry.get(path, name); } catch { return undefined; }
    };
    setGameModules({
        DropdownItem: get("game-ui/common/input/dropdown/items/dropdown-item.tsx", "DropdownItem"),
        dropdownTheme: get("game-ui/menu/themes/dropdown.module.scss", "classes"),
        HsvSliders: get("game-ui/common/input/color-picker/component-input/component-inputs.tsx", "HsvComponentInputs"),
        hsvaToRgba: get("game-ui/common/color.ts", "hsvaToRgba"),
        rgbaToHsva: get("game-ui/common/color.ts", "rgbaToHsva"),
    });
    moduleRegistry.append("GameTopLeft", Launcher);
    moduleRegistry.append("Game", MarkingPanel);
};

// The game only loads IMT.css when the module exports this flag.
export const hasCSS = true;

export default register;
