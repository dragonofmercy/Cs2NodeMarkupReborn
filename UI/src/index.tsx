import { ModRegistrar } from "cs2/modding";
import { Launcher, MarkingPanel, setGameModules } from "./Panel";

const register: ModRegistrar = (moduleRegistry) => {
    // Not part of the modding API: the panel falls back to plain buttons when the game moves them.
    const get = (path: string, name: string) => {
        try { return moduleRegistry.get(path, name); } catch { return undefined; }
    };
    setGameModules(get("game-ui/common/input/dropdown/items/dropdown-item.tsx", "DropdownItem"), get("game-ui/menu/themes/dropdown.module.scss", "classes"));
    moduleRegistry.append("GameTopLeft", Launcher);
    moduleRegistry.append("Game", MarkingPanel);
};

// The game only loads IMT.css when the module exports this flag.
export const hasCSS = true;

export default register;
