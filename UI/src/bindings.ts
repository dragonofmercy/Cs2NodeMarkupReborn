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
export const offset$ = bindValue<number>(GROUP, "offset", 0.3); // crosswalks: from the road end
export const offsetAfter$ = bindValue<number>(GROUP, "offsetAfter", 0.3); // crosswalks: space left before the lines leaving them
export const lineWidth$ = bindValue<number>(GROUP, "lineWidth", 0.15); // crosswalks: side lines, space between bands of a double zebra
export const invert$ = bindValue<boolean>(GROUP, "invert", false); // Solid + dashed: dashed line on the other side; Shark teeth: points on the other side
export const startShift$ = bindValue<number>(GROUP, "startShift", 0); // sideways offset of the line's ends, metres
export const endShift$ = bindValue<number>(GROUP, "endShift", 0);
export const startCut$ = bindValue<number>(GROUP, "startCut", 0); // length left undrawn at the line's ends, metres
export const endCut$ = bindValue<number>(GROUP, "endCut", 0);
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
export const setOffset = (value: number) => trigger(GROUP, "setOffset", value);
export const setLineWidth = (value: number) => trigger(GROUP, "setLineWidth", value);
export const setOffsetAfter = (value: number) => trigger(GROUP, "setOffsetAfter", value);
export const setInvert = (invert: boolean) => trigger(GROUP, "setInvert", invert);
/** Gives the tool the look of new crosswalks (undefined: the mod's own), parsed by MarkingUISystem.SetNewCrosswalk. */
export const setNewCrosswalk = (t?: Template) =>
    trigger(GROUP, "setNewCrosswalk", t ? [t.style, t.color, t.width, t.dash, t.gap, t.offset ?? CROSSWALK.offset, t.line ?? CROSSWALK.line, t.after ?? CROSSWALK.after].join("|") : "");
/** The offsets of a line's two ends: sideways (shift) and along it (cut), as MarkingToolSystem.Offsets. */
export type EndOffset = "startShift" | "endShift" | "startCut" | "endCut";
/** Their index in it, step, and range as MarkingUISystem clamps it. */
export const END_OFFSETS: Record<EndOffset, [index: number, step: number, min: number, max: number]> = {
    startShift: [0, 0.05, -10, 10],
    endShift: [1, 0.05, -10, 10],
    startCut: [2, 0.25, 0, 100],
    endCut: [3, 0.25, 0, 100],
};
export const setEndOffset = (key: EndOffset, value: number) => trigger(GROUP, "setEndOffset", END_OFFSETS[key][0], value);
export const createLine = () => trigger(GROUP, "createLine");
export const deleteLine = () => trigger(GROUP, "deleteLine");
export const setPartHidden = (hidden: boolean) => trigger(GROUP, "setPartHidden", hidden);
export const savePresets = (json: string) => trigger(GROUP, "savePresets", json);

// Same order as the LineStyle enum; crosswalks from ZEBRA to the Chessboard (Shark teeth comes after them).
export const STYLES = ["Solid", "Dashed", "Double solid", "Double dashed", "Solid + dashed",
    "Zebra", "Double zebra", "Solid", "Parallel solid lines", "Parallel dashed lines", "Ladder", "Chessboard", "Shark teeth"];
export const ZEBRA = 5;
export const SOLID_DASHED = 4;
export const SHARK_TEETH = 12;
export const isCrosswalk = (style: number) => style >= ZEBRA && style < SHARK_TEETH;

/** A new crosswalk's look, as MarkingStrokes.DefaultCrosswalk. */
export const CROSSWALK = { style: ZEBRA, width: 2, dash: 0.4, gap: 0.6, offset: 0.3, line: 0.15, after: 0.3 };

export type Field = "width" | "dash" | "gap" | "offset" | "line" | "after";

/** The settings a style uses, with their label and wheel step, in form order. */
export const fieldsFor = (style: number): [Field, string, number][] => {
    const offset: [Field, string, number][] = [["offset", "Offset", 0.1], ["after", "Line spacing", 0.1]];
    const sides: [Field, string, number] = ["line", "Line width", 0.05];
    switch (style) {
        case 1: case 3: case 4: return [["width", "Width", 0.05], ["dash", "Dash length", 0.25], ["gap", "Space length", 0.25]];
        case 5: return [["width", "Depth", 0.1], ["dash", "Stripe width", 0.1], ["gap", "Space width", 0.1], ...offset];
        case 6: return [["width", "Band depth", 0.1], ["line", "Between bands", 0.1], ["dash", "Stripe width", 0.1], ["gap", "Space width", 0.1], ...offset];
        case 7: return [["width", "Depth", 0.1], ...offset];
        case 8: return [["width", "Depth", 0.1], sides, ...offset];
        case 9: return [["width", "Depth", 0.1], sides, ["dash", "Dash length", 0.25], ["gap", "Space length", 0.25], ...offset];
        case 10: return [["width", "Depth", 0.1], sides, ["dash", "Rung width", 0.1], ["gap", "Rung space", 0.1], ...offset];
        case 11: return [["width", "Depth", 0.1], ["dash", "Square side", 0.1], ...offset];
        case 12: return [["dash", "Tooth base", 0.1], ["width", "Tooth height", 0.1], ["gap", "Space length", 0.1]];
        default: return [["width", "Width", 0.05]];
    }
};

/** The sizes a template takes when its style changes, as MarkingStrokes.WithStyle does for lines. */
export const sizesFor = (style: number, previous: number, stop: boolean): Partial<Template> =>
    style === SHARK_TEETH && previous !== SHARK_TEETH ? { width: 0.5, dash: 0.5, gap: 0.3 }
        : previous === SHARK_TEETH && style !== SHARK_TEETH ? { width: stop ? 0.4 : 0.2, dash: 1.5, gap: 1.5 }
        : {};

/** The lowest value of each setting, as MarkingUISystem clamps it. */
export const FIELD_MIN: Record<Field, number> = { width: 0.05, dash: 0.1, gap: 0.1, offset: 0, line: 0.05, after: 0 };

export interface Template extends Partial<Record<EndOffset, number>> {
    name: string;
    style: number;
    color: string; // #RRGGBBAA
    width: number;
    dash: number;
    gap: number;
    offset?: number; // crosswalks; templates saved before crosswalk styles have none
    line?: number;
    after?: number; // crosswalks: line spacing
    invert?: boolean; // Solid + dashed, Shark teeth
    isDefault?: boolean; // picking this style in the Marking tab applies the whole template
    stop?: boolean; // for stop lines (across one road end) rather than lines between roads; crosswalks are told by their style
}

export type Group = "line" | "stop" | "crosswalk";

export const groupOf = (t: Template): Group => isCrosswalk(t.style) ? "crosswalk" : t.stop ? "stop" : "line";

/** The templates of one group. */
export const templatesFor = (templates: Template[], group: Group) => templates.filter((t) => groupOf(t) === group);

/** The template marked as the default of a style in a group, if any. */
export const defaultTemplate = (templates: Template[], style: number, group: Group) => templates.find((t) => t.isDefault && t.style === style && groupOf(t) === group);

/**
 * The look a new line starts with, as in the original: Dashed (Solid for a stop line) from its default template;
 * else the first default template of its group; else white, 0.20 wide (0.40 for a stop line).
 */
export const newLineLook = (templates: Template[], stop: boolean): Template => {
    const base = stop ? 0 : 1;
    const group = stop ? "stop" : "line";
    return defaultTemplate(templates, base, group)
        ?? templates.find((t) => t.isDefault && groupOf(t) === group)
        ?? { name: "", style: base, color: "#FFFFFFE6", width: stop ? 0.4 : 0.2, dash: 1.5, gap: 1.5, stop };
};

/** The look a new crosswalk takes, as for lines: the Zebra default template, else the first crosswalk default; none keeps the mod's own. */
export const newCrosswalkLook = (templates: Template[]) =>
    defaultTemplate(templates, ZEBRA, "crosswalk") ?? templates.find((t) => t.isDefault && groupOf(t) === "crosswalk");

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

/** Applies a template to the selection or the new line; a segment takes its trims but not its side offsets. */
export const applyTemplate = (t: Template, segment = false) => {
    setStyle(t.style);
    setColor(t.color);
    setWidth(t.width);
    setDash(t.dash);
    setGap(t.gap);
    setInvert(!!t.invert);
    // Outside stop lines, a template without offsets leaves those set by hand on the line.
    const keys = (Object.keys(END_OFFSETS) as EndOffset[]).filter((key) => !segment || key === "startCut" || key === "endCut");
    if (groupOf(t) === "stop" || keys.some((key) => t[key])) keys.forEach((key) => setEndOffset(key, t[key] ?? 0));
    // Line templates may carry these too: they would only split a line's segments for nothing.
    if (isCrosswalk(t.style) && t.offset !== undefined) setOffset(t.offset);
    if (isCrosswalk(t.style) && t.line !== undefined) setLineWidth(t.line);
    if (isCrosswalk(t.style) && t.after !== undefined) setOffsetAfter(t.after);
};
