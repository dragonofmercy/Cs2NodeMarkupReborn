// Mirror of Systems/MarkingUISystem.cs (group "IMT").
import { bindValue, trigger } from "cs2/api";

const GROUP = "IMT";

export const active$ = bindValue<boolean>(GROUP, "active", false);
export const nodeSelected$ = bindValue<boolean>(GROUP, "nodeSelected", false);
export const lineCount$ = bindValue<number>(GROUP, "lineCount", 0);
export const hideGame$ = bindValue<boolean>(GROUP, "hideGame", false);
export const style$ = bindValue<number>(GROUP, "style", 0);
export const color$ = bindValue<string>(GROUP, "color", "#A7A5A3FF"); // #RRGGBBAA
export const width$ = bindValue<number>(GROUP, "width", 0.2);
export const dash$ = bindValue<number>(GROUP, "dash", 1.5);
export const gap$ = bindValue<number>(GROUP, "gap", 1.5);
export const offset$ = bindValue<number>(GROUP, "offset", 0.3); // crosswalks: from the road end; fillers: inset
export const offsetAfter$ = bindValue<number>(GROUP, "offsetAfter", 0.3); // crosswalks: space left before the lines leaving them
export const lineWidth$ = bindValue<number>(GROUP, "lineWidth", 0.15); // crosswalks: side lines, space between bands of a double zebra
export const angle$ = bindValue<number>(GROUP, "angle", 0); // fillers: of the pattern, degrees
export const invert$ = bindValue<boolean>(GROUP, "invert", false); // Solid + dashed: dashed line on the other side; Shark teeth: points on the other side; Stripe: leaning the other way; Chevron: turned around
export const startShift$ = bindValue<number>(GROUP, "startShift", 0); // sideways offset of the line's ends, metres
export const endShift$ = bindValue<number>(GROUP, "endShift", 0);
export const startCut$ = bindValue<number>(GROUP, "startCut", 0); // length left undrawn at the line's ends, metres
export const endCut$ = bindValue<number>(GROUP, "endCut", 0);
export const crosswalkMode$ = bindValue<boolean>(GROUP, "crosswalkMode", false);
export const baseSide$ = bindValue<string>(GROUP, "baseSide", ""); // selected filler: the side its pattern is measured from, as "2 / 4"
export const fillerMode$ = bindValue<boolean>(GROUP, "fillerMode", false);
export const partSelected$ = bindValue<boolean>(GROUP, "partSelected", false); // a filler too
export const partHidden$ = bindValue<boolean>(GROUP, "partHidden", false);
export const wholeLine$ = bindValue<boolean>(GROUP, "wholeLine", false); // true for a filler
export const multiSelection$ = bindValue<boolean>(GROUP, "multiSelection", false);
export const stopLine$ = bindValue<boolean>(GROUP, "stopLine", false); // selection across one road end
/** Mouse wheel and +/- steps from the mod settings: sizes (widths, spacing, side offsets), lengths (dashes, spaces, offsets, trims), angles. */
export const sizeStep$ = bindValue<number>(GROUP, "sizeStep", 0.05);
export const lengthStep$ = bindValue<number>(GROUP, "lengthStep", 0.25);
export const angleStep$ = bindValue<number>(GROUP, "angleStep", 5);
export type StepKind = "size" | "length" | "angle";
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
export const setAngle = (value: number) => trigger(GROUP, "setAngle", value);
/** The next side of the selected filler, or the one before (-1). */
export const stepBaseSide = (step: 1 | -1) => trigger(GROUP, "stepBaseSide", step);
/** A template as MarkingUISystem.ParseNewLook reads it, "" for the mod's own look. */
const newLookFields = (t?: Template) =>
    t ? [t.style, t.color, t.width, t.dash, t.gap, offsetOf(t), lineOf(t), t.after ?? CROSSWALK.after, angleOf(t), t.invert ? 1 : 0,
        t.startShift ?? 0, t.endShift ?? 0, t.startCut ?? 0, t.endCut ?? 0].join("|") : "";
/** Gives the tool the look of new lines (or stop lines), of new crosswalks, or of new fillers. */
export const setNewLine = (stop: boolean, t?: Template) => trigger(GROUP, "setNewLine", stop, newLookFields(t));
export const setNewCrosswalk = (t?: Template) => trigger(GROUP, "setNewCrosswalk", newLookFields(t));
export const setNewFiller = (t?: Template) => trigger(GROUP, "setNewFiller", newLookFields(t));
/** The offsets of a line's two ends: sideways (shift) and along it (cut), as MarkingToolSystem.Offsets. */
export type EndOffset = "startShift" | "endShift" | "startCut" | "endCut";
/** Their index in it, step kind, and range as MarkingUISystem clamps it. */
export const END_OFFSETS: Record<EndOffset, [index: number, step: StepKind, min: number, max: number]> = {
    startShift: [0, "size", -10, 10],
    endShift: [1, "size", -10, 10],
    startCut: [2, "length", 0, 100],
    endCut: [3, "length", 0, 100],
};
export const setEndOffset = (key: EndOffset, value: number) => trigger(GROUP, "setEndOffset", END_OFFSETS[key][0], value);
export const deleteLine = () => trigger(GROUP, "deleteLine");
export const setPartHidden = (hidden: boolean) => trigger(GROUP, "setPartHidden", hidden);
export const savePresets = (json: string) => trigger(GROUP, "savePresets", json);

// Same order as the LineStyle enum; crosswalks from ZEBRA to the Chessboard, then Shark teeth, then the fillers.
export const STYLES = ["Solid", "Dashed", "Double solid", "Double dashed", "Solid + dashed",
    "Zebra", "Double zebra", "Solid", "Parallel solid lines", "Parallel dashed lines", "Ladder", "Chessboard", "Shark teeth",
    "Solid", "Stripe", "Chevron", "Grid"];
export const ZEBRA = 5;
export const SOLID = 0;
export const DOUBLE_SOLID = 2;
export const SOLID_DASHED = 4;
export const SHARK_TEETH = 12;
export const FILLER_SOLID = 13;
export const FILLER_STRIPE = 14;
export const FILLER_CHEVRON = 15;
export const isCrosswalk = (style: number) => style >= ZEBRA && style < SHARK_TEETH;
export const isFiller = (style: number) => style >= FILLER_SOLID;

/** A new crosswalk's look, as MarkingStrokes.DefaultCrosswalk. */
export const CROSSWALK = { style: ZEBRA, width: 2, dash: 0.4, gap: 0.6, offset: 0.3, line: 0.15, after: 0.3 };

/** Double solid, Double dashed and Solid + dashed: two lines, "line" apart (MarkingStrokes.IsDouble). */
export const isDouble = (style: number) => style >= DOUBLE_SOLID && style <= SOLID_DASHED;
/** A double line's spacing, as MarkingStrokes.kDoubleSpacing. */
export const DOUBLE_SPACING = 0.16;

/** The sizes of each filler style, as MarkingStrokes.DefaultFiller. */
export const FILLER_SIZES: Record<number, { width: number; gap: number; angle: number }> = {
    13: { width: 0.5, gap: 1, angle: 45 },
    14: { width: 0.5, gap: 1, angle: 45 },
    15: { width: 0.5, gap: 1, angle: 90 },
    16: { width: 0.15, gap: 0.75, angle: 45 },
};

export type Field = "width" | "dash" | "gap" | "offset" | "line" | "after" | "angle";

/** Which settings step each field takes. */
export const FIELD_STEP: Record<Field, StepKind> = { width: "size", line: "size", dash: "length", gap: "length", offset: "length", after: "length", angle: "angle" };

/** Solid + dashed, Shark teeth, Stripe and Chevron. */
export const hasInvert = (style: number) => [SOLID_DASHED, SHARK_TEETH, FILLER_STRIPE, FILLER_CHEVRON].includes(style);

/** The settings a style uses, with their label, in form order. */
export const fieldsFor = (style: number): [Field, string][] => {
    const offset: [Field, string][] = [["offset", "Offset"], ["after", "Line spacing"]];
    const sides: [Field, string] = ["line", "Line width"];
    switch (style) {
        case 1: return [["width", "Width"], ["dash", "Dash length"], ["gap", "Space length"]];
        case 2: return [["width", "Width"], ["line", "Spacing"]];
        case 3: case 4: return [["width", "Width"], ["line", "Spacing"], ["dash", "Dash length"], ["gap", "Space length"]];
        case 5: return [["width", "Depth"], ["dash", "Stripe width"], ["gap", "Space width"], ...offset];
        case 6: return [["width", "Band depth"], ["line", "Between bands"], ["dash", "Stripe width"], ["gap", "Space width"], ...offset];
        case 7: return [["width", "Depth"], ...offset];
        case 8: return [["width", "Depth"], sides, ...offset];
        case 9: return [["width", "Depth"], sides, ["dash", "Dash length"], ["gap", "Space length"], ...offset];
        case 10: return [["width", "Depth"], sides, ["dash", "Rung width"], ["gap", "Rung space"], ...offset];
        case 11: return [["width", "Depth"], ["dash", "Square side"], ...offset];
        case 12: return [["dash", "Tooth base"], ["width", "Tooth height"], ["gap", "Space length"]];
        case 13: return [["offset", "Inset"]];
        case 14: case 15: case 16: return [["width", "Width"], ["gap", "Space width"], ["angle", "Angle"], ["offset", "Inset"]];
        default: return [["width", "Width"]];
    }
};

/** The usual sizes of a line, as MarkingStrokes.DefaultLine. */
export const lineSizes = (stop: boolean) => ({ width: stop ? 0.4 : 0.2, dash: 1.5, gap: 1.5 });

/** The sizes a template takes when its style changes, as MarkingStrokes.WithStyle does for lines and fillers. */
export const sizesFor = (style: number, previous: number, stop: boolean): Partial<Template> =>
    isFiller(style) && style !== previous ? FILLER_SIZES[style]
        : isDouble(style) && !isDouble(previous) ? { line: DOUBLE_SPACING, ...sizesFor(SOLID, previous, stop) }
        : (style === SHARK_TEETH) === (previous === SHARK_TEETH) ? {}
        : style === SHARK_TEETH ? { width: 0.5, dash: 0.5, gap: 0.3 }
        : lineSizes(stop);

const FIELD_RANGE: Record<Field, [number, number]> = { width: [0.05, 10], dash: [0.1, 20], gap: [0.1, 20], offset: [0, 10], line: [0.05, 10], after: [0, 10], angle: [-90, 90] };

/** A setting held within the range MarkingUISystem clamps it to (ClampAngle: a chevron's arms open from 30 to 150 degrees). */
export const clampField = (field: Field, style: number, value: number) => {
    const [min, max] = field === "angle" && style === FILLER_CHEVRON ? [30, 150] : FIELD_RANGE[field];
    return Math.min(max, Math.max(min, value));
};

export interface Template extends Partial<Record<EndOffset, number>> {
    name: string;
    style: number;
    color: string; // #RRGGBBAA
    width: number;
    dash: number;
    gap: number;
    offset?: number; // crosswalks, fillers (inset); templates saved before crosswalk styles have none
    line?: number; // crosswalks: side lines; double lines: spacing
    after?: number; // crosswalks: line spacing
    angle?: number; // fillers
    invert?: boolean; // Solid + dashed, Shark teeth, Stripe, Chevron
    isDefault?: boolean; // picking this style in the Marking tab applies the whole template
    stop?: boolean; // for stop lines (across one road end) rather than lines between roads; crosswalks and fillers are told by their style
}

/** A template's offset and angle, or the mod's own when it has none. */
export const offsetOf = (t: Template) => t.offset ?? (isFiller(t.style) ? 0 : CROSSWALK.offset);
export const lineOf = (t: Template) => t.line ?? (isDouble(t.style) ? DOUBLE_SPACING : CROSSWALK.line);
export const angleOf = (t: Template) => t.angle ?? FILLER_SIZES[t.style]?.angle ?? 0;

export type Group = "line" | "stop" | "crosswalk" | "filler";

export const GROUP_NAMES: Record<Group, string> = { line: "Line", stop: "Stop line", crosswalk: "Crosswalk", filler: "Filler" };

export const groupOf = (t: Pick<Template, "style" | "stop">): Group => isCrosswalk(t.style) ? "crosswalk" : isFiller(t.style) ? "filler" : t.stop ? "stop" : "line";

/** The templates of one group. */
export const templatesFor = (templates: Template[], group: Group) => templates.filter((t) => groupOf(t) === group);

/** The template marked as the default of a style in a group, if any. */
export const defaultTemplate = (templates: Template[], style: number, group: Group) => templates.find((t) => t.isDefault && t.style === style && groupOf(t) === group);

/** The default template a new marking takes: the one of its base style, else the first of its group; none keeps the mod's own look. */
export const newLook = (templates: Template[], base: number, group: Group) =>
    defaultTemplate(templates, base, group) ?? templates.find((t) => t.isDefault && groupOf(t) === group);

export interface NamedColor {
    name: string;
    color: string; // #RRGGBBAA
}

export interface Presets {
    colors: NamedColor[];
    templates: Template[];
    broken?: boolean; // the file does not parse: never save over it
}

export const DEFAULT_COLORS: NamedColor[] = [{ name: "White", color: "#A7A5A3FF" }, { name: "Yellow", color: "#B69138FF" }];

export const parsePresets = (json: string): Presets => {
    if (!json) return { colors: DEFAULT_COLORS, templates: [] };
    try {
        const p = JSON.parse(json);
        // Files saved before colours had names hold bare "#RRGGBBAA" strings.
        const colors = Array.isArray(p.colors)
            ? p.colors.map((c: string | NamedColor, i: number) => typeof c === "string" ? { name: "Color " + (i + 1), color: c } : c)
                .filter((c: NamedColor) => typeof c?.color === "string")
            : DEFAULT_COLORS;
        // A hand edit can leave null or Infinity (saved as null): drop what would crash the panel.
        const templates = Array.isArray(p.templates)
            ? p.templates.filter((t: Template) => typeof t?.color === "string" && Number.isInteger(t.style) && [t.width, t.dash, t.gap].every(Number.isFinite))
            : [];
        return { colors, templates };
    } catch {
        return { colors: DEFAULT_COLORS, templates: [], broken: true };
    }
};

/** Applies a template to the selection; a segment takes its trims but not its side offsets. */
export const applyTemplate = (t: Template, segment = false) => {
    setStyle(t.style);
    setColor(t.color);
    setWidth(t.width);
    setDash(t.dash);
    setGap(t.gap);
    setInvert(!!t.invert);
    // Outside stop lines, a template without offsets leaves those set by hand on the line. Crosswalk and filler templates have none
    // to give: one made from a shifted crosswalk keeps the shift, unseen in its form.
    const keys = isCrosswalk(t.style) || isFiller(t.style) ? []
        : (Object.keys(END_OFFSETS) as EndOffset[]).filter((key) => !segment || key === "startCut" || key === "endCut");
    if (groupOf(t) === "stop" || keys.some((key) => t[key])) keys.forEach((key) => setEndOffset(key, t[key] ?? 0));
    // Line templates may carry these too: they would only split a line's segments for nothing.
    if (isCrosswalk(t.style) && t.offset !== undefined) setOffset(t.offset);
    if (isCrosswalk(t.style) && t.line !== undefined) setLineWidth(t.line);
    if (isDouble(t.style)) setLineWidth(lineOf(t));
    if (isCrosswalk(t.style) && t.after !== undefined) setOffsetAfter(t.after);
    if (isFiller(t.style)) {
        setOffset(offsetOf(t));
        setAngle(angleOf(t));
    }
};
