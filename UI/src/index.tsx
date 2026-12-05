import { ModRegistrar } from "cs2/modding";
import { Launcher, MarkingPanel } from "./Panel";

const register: ModRegistrar = (moduleRegistry) => {
    moduleRegistry.append("GameTopLeft", Launcher);
    moduleRegistry.append("Game", MarkingPanel);
};

// The game only loads IMT.css when the module exports this flag.
export const hasCSS = true;

export default register;
