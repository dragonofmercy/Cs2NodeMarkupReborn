// Mirror of Systems/MarkingUISystem.cs (group "IMT").
import { bindValue, trigger } from "cs2/api";

const GROUP = "IMT";

export const active$ = bindValue<boolean>(GROUP, "active", false);
export const nodeSelected$ = bindValue<boolean>(GROUP, "nodeSelected", false);
export const lineCount$ = bindValue<number>(GROUP, "lineCount", 0);
export const hideGame$ = bindValue<boolean>(GROUP, "hideGame", false);
export const style$ = bindValue<number>(GROUP, "style", 1);
export const color$ = bindValue<string>(GROUP, "color", "#FFFFFFE6"); // #RRGGBBAA
export const width$ = bindValue<number>(GROUP, "width", 0.15);
export const dash$ = bindValue<number>(GROUP, "dash", 1.5);
export const gap$ = bindValue<number>(GROUP, "gap", 1.5);
export const crosswalkMode$ = bindValue<boolean>(GROUP, "crosswalkMode", false);
export const partSelected$ = bindValue<boolean>(GROUP, "partSelected", false);
export const partHidden$ = bindValue<boolean>(GROUP, "partHidden", false);
export const newLine$ = bindValue<boolean>(GROUP, "newLine", false);
export const wholeLine$ = bindValue<boolean>(GROUP, "wholeLine", false);
export const stopLine$ = bindValue<boolean>(GROUP, "stopLine", false); // selection or new line across one road end
export const colorInput$ = bindValue<number>(GROUP, "colorInput", 0); // ColorInputMode: 0 hex + opacity, 1 RGBA
export const presets$ = bindValue<string>(GROUP, "presets", ""); // JSON of Presets, "" before the first save

export const toggle = () => trigger(GROUP, "toggle");
export const clearNode = () => trigger(GROUP, "clearNode");
export const toggleHideGame = () => trigger(GROUP, "toggleHideGame");
export const setStyle = (style: number) => trigger(GROUP, "setStyle", style);
export const setColor = (hex: string) => trigger(GROUP, "setColor", hex);
export const setWidth = (value: number) => trigger(GROUP, "setWidth", value);
export const setDash = (value: number) => trigger(GROUP, "setDash", value);
export const setGap = (value: number) => trigger(GROUP, "setGap", value);
export const createLine = () => trigger(GROUP, "createLine");
export const deleteLine = () => trigger(GROUP, "deleteLine");
export const setPartHidden = (hidden: boolean) => trigger(GROUP, "setPartHidden", hidden);
export const savePresets = (json: string) => trigger(GROUP, "savePresets", json);

// Same order as the LineStyle enum.
export const STYLES = ["Solid", "Dashed", "Double solid", "Double dashed", "Solid + dashed", "Crosswalk"];
export const ZEBRA = 5;

export interface Template {
    name: string;
    style: number;
    color: string; // #RRGGBBAA
    width: number;
    dash: number;
    gap: number;
    isDefault?: boolean; // picking this style in the Marking tab applies the whole template
    stop?: boolean; // for stop lines (across one road end) rather than lines between roads
}

/** The templates of one group: stop lines or the other lines. */
export const templatesFor = (templates: Template[], stop: boolean) => templates.filter((t) => !!t.stop === stop);

/** The template marked as the default of a style in a group, if any. */
export const defaultTemplate = (templates: Template[], style: number, stop: boolean) => templates.find((t) => t.isDefault && t.style === style && !!t.stop === stop);

/**
 * The look a new line starts with, as in the original: Dashed (Solid for a stop line) from its default template;
 * else the first default template of its group; else white, 0.20 wide (0.40 for a stop line).
 */
export const newLineLook = (templates: Template[], stop: boolean): Template => {
    const base = stop ? 0 : 1;
    return defaultTemplate(templates, base, stop)
        ?? templates.find((t) => t.isDefault && !!t.stop === stop)
        ?? { name: "", style: base, color: "#FFFFFFE6", width: stop ? 0.4 : 0.2, dash: 1.5, gap: 1.5, stop };
};

export interface NamedColor {
    name: string;
    color: string; // #RRGGBBAA
}

export interface Presets {
    colors: NamedColor[];
    templates: Template[];
}

export const DEFAULT_COLORS: NamedColor[] = [{ name: "White", color: "#FFFFFFE6" }, { name: "Yellow", color: "#FFD21EE6" }];

export const parsePresets = (json: string): Presets => {
    try {
        const p = JSON.parse(json);
        // Files saved before colours had names hold bare "#RRGGBBAA" strings.
        const colors = Array.isArray(p.colors)
            ? p.colors.map((c: string | NamedColor, i: number) => typeof c === "string" ? { name: "Color " + (i + 1), color: c } : c)
            : DEFAULT_COLORS;
        return { colors, templates: Array.isArray(p.templates) ? p.templates : [] };
    } catch {
        return { colors: DEFAULT_COLORS, templates: [] };
    }
};

export const applyTemplate = (t: Template) => {
    setStyle(t.style);
    setColor(t.color);
    setWidth(t.width);
    setDash(t.dash);
    setGap(t.gap);
};
