import * as React from "react";
import { useValue } from "cs2/api";
import { Button, Dropdown, DropdownToggle, FloatingButton, Scrollable, Tooltip } from "cs2/ui";
import * as b from "./bindings";
import icon from "./icon.svg";
import eyeOff from "./eye-off.svg";
import trash from "./trash.svg";
import close from "./close.svg";
import star from "./star.svg";
import styleSolid from "./styles/solid.svg";
import styleDashed from "./styles/dashed.svg";
import styleDoubleSolid from "./styles/double-solid.svg";
import styleDoubleDashed from "./styles/double-dashed.svg";
import styleSolidDashed from "./styles/solid-dashed.svg";
import styleSharkTeeth from "./styles/shark-teeth.svg";
import crosswalkZebra from "./styles/crosswalk-zebra.svg";
import crosswalkDoubleZebra from "./styles/crosswalk-double-zebra.svg";
import crosswalkSolid from "./styles/crosswalk-solid.svg";
import crosswalkParallelSolid from "./styles/crosswalk-parallel-solid.svg";
import crosswalkParallelDashed from "./styles/crosswalk-parallel-dashed.svg";
import crosswalkLadder from "./styles/crosswalk-ladder.svg";
import crosswalkChessboard from "./styles/crosswalk-chessboard.svg";
import fillerSolid from "./styles/filler-solid.svg";
import fillerStripe from "./styles/filler-stripe.svg";
import fillerChevron from "./styles/filler-chevron.svg";
import fillerGrid from "./styles/filler-grid.svg";
import s from "./panel.module.scss";

// Game modules outside the modding API, set at registration (see index.tsx); undefined when the game moved them.
let DropdownItem: any;
let dropdownTheme: any;
let hsvaToRgba: any;
let rgbaToHsva: any;
export const setGameModules = (modules: Record<"DropdownItem" | "dropdownTheme" | "hsvaToRgba" | "rgbaToHsva", any>) => {
    ({ DropdownItem, dropdownTheme, hsvaToRgba, rgbaToHsva } = modules);
};

export const Launcher = () => {
    const active = useValue(b.active$);
    return <FloatingButton src={icon} selected={active} onSelect={b.toggle} tooltipLabel="Intersection Marking Tool (Ctrl+L)" />;
};

const cx = (...names: (string | false | undefined)[]) => names.filter(Boolean).join(" ");

const Row = ({ label, tooltip, children }: { label: string; tooltip?: string; children: React.ReactNode }) => (
    <div className={s.row}>
        {tooltip ? <Tooltip tooltip={tooltip}><div className={s.rowLabel}>{label}</div></Tooltip> : <div className={s.rowLabel}>{label}</div>}
        <div className={s.rowControl}>{children}</div>
    </div>
);

// The panel's mounted fields: Gameface has no Tab navigation of its own.
const fields = new Set<HTMLInputElement>();

/** Focuses the next field on screen (previous with Shift), in reading order, and selects its text. */
const focusNext = (from: HTMLInputElement, back: boolean) => {
    const order = Array.from(fields).map((el) => ({ el, rect: el.getBoundingClientRect() }));
    order.sort((x, y) => Math.abs(x.rect.top - y.rect.top) > 4 ? x.rect.top - y.rect.top : x.rect.left - y.rect.left);
    const index = order.findIndex((x) => x.el === from);
    const next = order[(index + (back ? order.length - 1 : 1)) % order.length]?.el;
    if (!next || next === from) return;
    next.focus();
    next.select();
};

/** Text field committed on Enter or blur; Tab moves to the next field, a double click selects the text. */
const TextInput = ({ value, className, accept, onCommit, onWheel }: { value: string; className: string; accept?: RegExp; onCommit: (text: string) => void; onWheel?: (up: boolean) => void }) => {
    const [text, setText] = React.useState(value);
    React.useEffect(() => setText(value), [value]);
    const ref = React.useRef<HTMLInputElement>(null);
    React.useEffect(() => {
        const el = ref.current;
        if (!el) return;
        fields.add(el);
        return () => { fields.delete(el); };
    }, []);
    return (
        <input
            ref={ref}
            type="text"
            className={className}
            value={text}
            onChange={(e) => { if (!accept || accept.test(e.target.value)) setText(e.target.value); }}
            onBlur={() => onCommit(text)}
            onKeyDown={(e) => {
                if (e.key === "Enter") onCommit(text);
                else if (e.key === "Tab") {
                    e.preventDefault();
                    focusNext(e.currentTarget, e.shiftKey);
                }
            }}
            onDoubleClick={(e) => e.currentTarget.select()}
            onWheel={onWheel && ((e) => onWheel(e.deltaY < 0))}
        />
    );
};

/** Number field; the mouse wheel steps it. */
const NumberInput = ({ value, step, decimals, className, onChange }: { value: number; step: number; decimals: number; className: string; onChange: (value: number) => void }) => {
    const shown = value.toFixed(decimals);
    return (
        <TextInput
            value={shown}
            className={className}
            accept={decimals > 0 ? /^-?\d*[.,]?\d*$/ : /^-?\d*$/}
            onCommit={(text) => {
                const parsed = parseFloat(text.replace(",", "."));
                if (Number.isFinite(parsed) && parsed.toFixed(decimals) !== shown) onChange(parsed);
            }}
            onWheel={(up) => onChange(Math.round((value + (up ? step : -step)) * 1000) / 1000)}
        />
    );
};

const Stepper = ({ value, step, onChange }: { value: number; step: number; onChange: (value: number) => void }) => {
    const nudge = (delta: number) => onChange(Math.round((value + delta) * 100) / 100);
    return (
        <div className={s.numberInput}>
            <Button variant="flat" className={s.buttonAddon} onSelect={() => nudge(-step)}>-</Button>
            <NumberInput value={value} step={step} decimals={2} className={s.numberInputValue} onChange={onChange} />
            <Button variant="flat" className={s.buttonAddon} onSelect={() => nudge(step)}>+</Button>
        </div>
    );
};

const toByte = (hex: string, at: number) => parseInt(hex.substr(at, 2), 16);
const byteHex = (value: number) => Math.max(0, Math.min(255, Math.round(value))).toString(16).padStart(2, "0").toUpperCase();
const sameColor = (a: string, b: string) => a.toUpperCase() === b.toUpperCase();

/** The quick colours: picking one sets colour and opacity. */
const Swatches = ({ color, colors, onPick }: { color: string; colors: b.NamedColor[]; onPick: (hex: string) => void }) => (
    <div className={s.swatches}>
        {colors.map((c, index) => (
            <Tooltip key={index} tooltip={c.name}>
                <Button variant="flat" className={cx(s.swatch, sameColor(color, c.color) && s.swatchActive)} onSelect={() => onPick(c.color)}>
                    <div className={s.swatchColor} style={{ backgroundColor: c.color.substr(0, 7) }} />
                </Button>
            </Tooltip>
        ))}
    </div>
);

/** R, G, B, A fields (0-255) and a preview. */
const RgbaEditor = ({ color, onChange }: { color: string; onChange: (hex: string) => void }) => {
    const channels = [1, 3, 5, 7].map((at) => toByte(color, at));
    const setChannel = (index: number, value: number) => {
        const next = channels.slice();
        next[index] = value;
        onChange("#" + next.map(byteHex).join(""));
    };
    return (
        <div className={s.colorInput}>
            {["R", "G", "B", "A"].map((name, index) => (
                <React.Fragment key={name}>
                    <div className={s.colorInputLabel}>{name}</div>
                    <NumberInput value={channels[index]} step={5} decimals={0} className={cx(s.input, s.colorInputChannel)} onChange={(v) => setChannel(index, v)} />
                </React.Fragment>
                ))}
            <div className={s.colorPreview} style={{ backgroundColor: color.substr(0, 7) }} />
        </div>
    );
};

/** A preview, the colour as #RRGGBB and its opacity in percent; reports #RRGGBBAA. */
const HexEditor = ({ color, onChange }: { color: string; onChange: (hex: string) => void }) => {
    const rgb = color.substr(0, 7).toUpperCase();
    const opacity = Math.round(toByte(color, 7) / 2.55);
    return (
        <div className={s.colorInput}>
            <div className={s.colorPreview} style={{ backgroundColor: rgb }} />
            <TextInput
                value={rgb}
                className={cx(s.input, s.colorInputHex)}
                onCommit={(text) => {
                    const hex = text.trim().replace(/^#?/, "#").toUpperCase();
                    if (/^#[0-9A-F]{6}$/.test(hex) && hex !== rgb) onChange(hex + color.substr(7, 2));
                }}
            />
            <div className={s.colorInputLabel}>Opacity</div>
            <NumberInput value={opacity} step={5} decimals={0} className={cx(s.input, s.colorInputOpacity)} onChange={(v) => onChange(rgb + byteHex(Math.max(0, Math.min(100, v)) * 2.55))} />
            <div className={s.colorInputLabel}>%</div>
        </div>
    );
};

/** A colour of the game's UI code, all from 0 to 1. */
interface Hsva { h: number; s: number; v: number; a: number }

const toHsva = (hex: string): Hsva => rgbaToHsva({ r: toByte(hex, 1) / 255, g: toByte(hex, 3) / 255, b: toByte(hex, 5) / 255, a: toByte(hex, 7) / 255 });
const toHex = (color: Hsva) => {
    const { r, g, b, a } = hsvaToRgba(color);
    return "#" + [r, g, b, a].map((x) => byteHex(x * 255)).join("");
};

const clamp01 = (x: number) => Math.max(0, Math.min(1, x));

/** Leaves the focused field, which commits its text. */
const blurField = () => { if (document.activeElement instanceof HTMLElement) document.activeElement.blur(); };

/** An area with a thumb at (x, y), from 0 to 1 right and up; reports where the mouse drags it. */
const DragArea = ({ className, style, x, y, thumb, onDrag, children }: { className: string; style?: React.CSSProperties; x: number; y: number; thumb: string; onDrag: (x: number, y: number) => void; children?: React.ReactNode }) => {
    const start = (e: React.MouseEvent<HTMLDivElement>) => {
        if (e.button !== 0) return;
        e.preventDefault();
        blurField();
        const rect = e.currentTarget.getBoundingClientRect();
        const move = (m: { clientX: number; clientY: number }) => onDrag(clamp01((m.clientX - rect.left) / rect.width), clamp01(1 - (m.clientY - rect.top) / rect.height));
        const stop = () => {
            document.removeEventListener("mousemove", move);
            document.removeEventListener("mouseup", stop);
        };
        document.addEventListener("mousemove", move);
        document.addEventListener("mouseup", stop);
        move(e);
    };
    return (
        <div className={className} style={style} onMouseDown={start}>
            {children}
            <div className={s.pickerThumb} style={{ left: x * 100 + "%", top: (1 - y) * 100 + "%", backgroundColor: thumb }} />
        </div>
    );
};

/** The saturation and value square, then the hue and opacity bars. */
const HsvaPicker = ({ color, onChange }: { color: Hsva; onChange: (color: Hsva) => void }) => {
    const hue = toHex({ h: color.h, s: 1, v: 1, a: 1 }).substr(0, 7);
    const rgb = toHex(color).substr(0, 7);
    const clear = "rgba(" + [1, 3, 5].map((at) => toByte(rgb, at)).join(",") + ",0)";
    return (
        <div className={s.picker}>
            <DragArea className={s.pickerSquare} style={{ backgroundColor: hue }} x={color.s} y={color.v} thumb={rgb} onDrag={(x, y) => onChange({ ...color, s: x, v: y })}>
                <div className={s.pickerWhite} />
                <div className={s.pickerBlack} />
            </DragArea>
            <DragArea className={cx(s.pickerBar, s.pickerHue)} x={0.5} y={color.h} thumb={hue} onDrag={(_, y) => onChange({ ...color, h: y })} />
            <DragArea className={s.pickerBar} style={{ backgroundImage: "linear-gradient(to top, " + clear + ", " + rgb + ")" }} x={0.5} y={color.a} thumb={rgb} onDrag={(_, y) => onChange({ ...color, a: y })} />
        </div>
    );
};

/** The picker, and under it the fields chosen in the mod settings. */
const ColorRows = ({ label, color, onChange }: { label: string; color: string; onChange: (hex: string) => void }) => {
    const Editor = useValue(b.colorInput$) === 1 ? RgbaEditor : HexEditor;
    // The picker's own colour: the saved one has no hue once it is grey, nor saturation once it is black.
    const [hsva, setHsva] = React.useState<Hsva>();
    React.useEffect(() => setHsva((x) => x && sameColor(toHex(x), color) ? x : undefined), [color]);
    const shown = hsva ? toHex(hsva) : color;
    // Reported when the mouse is released: each report writes the presets file, or edits the selection.
    const report = React.useRef(() => {});
    report.current = () => { if (!sameColor(shown, color)) onChange(shown); };
    React.useEffect(() => {
        const release = () => report.current();
        document.addEventListener("mouseup", release);
        return () => document.removeEventListener("mouseup", release);
    }, []);
    return (
        <>
            {hsvaToRgba && rgbaToHsva && <Row label=""><HsvaPicker color={hsva ?? toHsva(color)} onChange={setHsva} /></Row>}
            <Row label={label}><Editor color={shown} onChange={onChange} /></Row>
        </>
    );
};

/** The current colour, which opens the picker under the row, then the quick colours. */
const ColorPickerRow = ({ color, colors, onPick }: { color: string; colors: b.NamedColor[]; onPick: (hex: string) => void }) => {
    const [open, setOpen] = React.useState(false);
    const ref = React.useRef<HTMLDivElement>(null);
    React.useEffect(() => {
        if (!open) return;
        const closeOutside = (e: MouseEvent) => {
            const rect = ref.current?.getBoundingClientRect();
            if (!rect || (e.clientX >= rect.left && e.clientX <= rect.right && e.clientY >= rect.top && e.clientY <= rect.bottom)) return;
            blurField(); // Before the fields go: a removed field does not commit its text.
            setOpen(false);
        };
        document.addEventListener("mousedown", closeOutside);
        return () => document.removeEventListener("mousedown", closeOutside);
    }, [open]);
    return (
        <div ref={ref}>
            <Row label="Color">
                <Tooltip tooltip="Pick a color">
                    <Button variant="flat" className={cx(s.swatch, open && s.swatchActive)} onSelect={() => setOpen(!open)}>
                        <div className={s.swatchColor} style={{ backgroundColor: color.substr(0, 7) }} />
                    </Button>
                </Tooltip>
                <div className={s.swatchSeparator} />
                <Swatches color={color} colors={colors} onPick={(hex) => { setOpen(false); onPick(hex); }} />
            </Row>
            {open && <ColorRows label="" color={color} onChange={onPick} />}
        </div>
    );
};

const Item = ({ selected, onSelect, children }: { selected: boolean; onSelect: () => void; children: React.ReactNode }) => DropdownItem
    ? <DropdownItem theme={dropdownTheme} className={s.selectItem} value={children} selected={selected} closeOnSelect={true} onChange={onSelect} onToggleSelected={onSelect}>{children}</DropdownItem>
    : <Button variant="flat" className={s.selectItem} selected={selected} onSelect={onSelect}>{children}</Button>;

/** The styles of the same family as the current one: line, crosswalk or filler. */
const StyleDropdown = ({ style, onStyle }: { style: number; onStyle: (style: number) => void }) => (
    <Dropdown theme={dropdownTheme} content={b.STYLES.map((name, index) => b.groupOf({ style: index }) !== b.groupOf({ style }) ? null : (
        <Item key={index} selected={style === index} onSelect={() => onStyle(index)}>{name}</Item>
    ))}>
        <DropdownToggle className={s.select}>{b.STYLES[style] ?? ""}</DropdownToggle>
    </Dropdown>
);

/** The button that lists the saved templates: picking one copies its look to the form and the selection. */
const TemplateMenu = ({ templates, segment }: { templates: b.Template[]; segment: boolean }) => (
    <Dropdown theme={dropdownTheme} content={templates.map((t, index) => <Item key={index} selected={false} onSelect={() => b.applyTemplate(t, segment)}>{t.name}</Item>)}>
        <DropdownToggle className={cx(s.select, s.templateMenu)}>Templates</DropdownToggle>
    </Dropdown>
);

/** The wheel and +/- steps set in the mod settings, by kind. */
const useSteps = (): Record<b.StepKind, number> => ({ size: useValue(b.sizeStep$), length: useValue(b.lengthStep$), angle: useValue(b.angleStep$) });

/** One stepper per setting the style uses. */
const StyleFields = ({ style, values, onChange }: { style: number; values: Record<b.Field, number>; onChange: (field: b.Field, value: number) => void }) => {
    const steps = useSteps();
    return (
        <>
            {b.fieldsFor(style).map(([field, label]) => (
                <Row key={field} label={label}><Stepper value={values[field]} step={steps[b.FIELD_STEP[field]]} onChange={(v) => onChange(field, b.clampField(field, style, v))} /></Row>
            ))}
        </>
    );
};

/** A two-way switch: the first label is the "true" side. */
const Switch = ({ value, labels, onChange }: { value: boolean; labels: [string, string]; onChange: (value: boolean) => void }) => (
    <div className={s.toggle}>
        <Button variant="flat" className={cx(s.toggleOption, value && s.toggleOptionActive)} onSelect={() => onChange(true)}>{labels[0]}</Button>
        <Button variant="flat" className={cx(s.toggleOption, !value && s.toggleOptionActive)} onSelect={() => onChange(false)}>{labels[1]}</Button>
    </div>
);

/** Which side the dashed line or the points are on, which way the stripes lean or the chevrons point. */
const InvertRow = ({ style, invert, onInvert }: { style: number; invert: boolean; onInvert: (invert: boolean) => void }) => !b.hasInvert(style) ? null : (
    <Row label="Invert"><Switch value={!invert} labels={["No", "Yes"]} onChange={(no) => onInvert(!no)} /></Row>
);

/** What a filler's pattern is measured from, its own so not in templates: one side, or for chevrons the two they run between (orange on the road). */
const BaseSideRow = ({ style }: { style: number }) => {
    const side = useValue(b.baseSide$);
    return (
        <Row label={style === b.FILLER_CHEVRON ? "Rails" : "Base side"}>
            <div className={s.numberInput}>
                <Button variant="flat" className={s.buttonAddon} onSelect={() => b.stepBaseSide(-1)}>{"<"}</Button>
                <div className={s.numberInputValue}>{side}</div>
                <Button variant="flat" className={s.buttonAddon} onSelect={() => b.stepBaseSide(1)}>{">"}</Button>
            </div>
        </Row>
    );
};

/** Offsets of a line's two ends, start then end: across the line (not for segments), then along it (not for crosswalks: the line is drawn shorter, its points stay). */
const OffsetRows = ({ values, segment, crosswalk, onChange }: { values: Partial<Record<b.EndOffset, number>>; segment?: boolean; crosswalk?: boolean; onChange: (key: b.EndOffset, value: number) => void }) => {
    const steps = useSteps();
    const stepper = (key: b.EndOffset) => {
        const [, kind, min, max] = b.END_OFFSETS[key];
        return <Stepper value={values[key] ?? 0} step={steps[kind]} onChange={(v) => onChange(key, Math.max(min, Math.min(max, v)))} />;
    };
    return (
        <>
            {!segment && <Row label="Side offset" tooltip="Moves the start, then the end, to the right. On a stop line or a crosswalk, positive shortens it and negative widens it. The start is the first point picked, or the sidewalk end of a stop line or a crosswalk: the orange marker on the road.">{stepper("startShift")}<div className={s.gap} />{stepper("endShift")}</Row>}
            {!crosswalk && <Row label="End trim" tooltip="Draws the line shorter at its start, then at its end.">{stepper("startCut")}<div className={s.gap} />{stepper("endCut")}</Row>}
        </>
    );
};

const SETTERS: Record<b.Field, (value: number) => void> = { width: b.setWidth, dash: b.setDash, gap: b.setGap, offset: b.setOffset, line: b.setLineWidth, after: b.setOffsetAfter, angle: b.setAngle };

/** The look shown in the Marking tab (selection, else the next line), as the bindings give it. */
const useLook = () => ({
    style: useValue(b.style$),
    color: useValue(b.color$),
    width: useValue(b.width$),
    dash: useValue(b.dash$),
    gap: useValue(b.gap$),
    offset: useValue(b.offset$),
    after: useValue(b.offsetAfter$),
    line: useValue(b.lineWidth$),
    angle: useValue(b.angle$),
    invert: useValue(b.invert$),
    startShift: useValue(b.startShift$),
    endShift: useValue(b.endShift$),
    startCut: useValue(b.startCut$),
    endCut: useValue(b.endCut$),
});

type Tab = "marking" | "colors" | "styles";

const MarkingTab = ({ presets }: { presets: b.Presets }) => {
    const look = useLook();
    const partSelected = useValue(b.partSelected$);
    const partHidden = useValue(b.partHidden$);
    const wholeLine = useValue(b.wholeLine$);
    const stop = useValue(b.stopLine$);
    const multi = useValue(b.multiSelection$);
    const segment = !wholeLine;
    if (!partSelected) return null;
    const group = b.groupOf({ style: look.style, stop });
    const line = group === "line" || group === "stop";
    const templates = b.templatesFor(presets.templates, group);
    return (
        <div className={s.section}>
            <div className={cx(s.row, s.formHeader)}>
                <div className={s.formTitle}>{b.GROUP_NAMES[group]}</div>
                {templates.length > 0 && <TemplateMenu templates={templates} segment={segment} />}
            </div>
            <Row label="Style"><StyleDropdown style={look.style} onStyle={(v) => { const t = b.defaultTemplate(presets.templates, v, group); if (t) b.applyTemplate(t, segment); else b.setStyle(v); }} /></Row>
            <ColorPickerRow color={look.color} colors={presets.colors} onPick={b.setColor} />
            <StyleFields style={look.style} values={look} onChange={(field, v) => SETTERS[field](v)} />
            {group === "filler" && look.style !== b.FILLER_SOLID && <BaseSideRow style={look.style} />}
            <InvertRow style={look.style} invert={look.invert} onInvert={b.setInvert} />
            {line && (
                <>
                    {!multi && <OffsetRows values={look} segment={segment} onChange={b.setEndOffset} />}
                    <Row label="Visibility"><Switch value={!partHidden} labels={["Visible", "Hidden"]} onChange={(visible) => b.setPartHidden(!visible)} /></Row>
                </>
            )}
            {group === "crosswalk" && <OffsetRows values={look} crosswalk onChange={b.setEndOffset} />}
            {wholeLine && <Row label=""><Button variant="flat" className={cx(s.button, s.buttonFill)} onSelect={b.deleteLine}>{group === "crosswalk" ? "Delete crosswalk" : group === "filler" ? "Delete filler" : "Delete line"}</Button></Row>}
        </div>
    );
};

/** The left column of the Colors and Styles tabs: names in a scrolling frame, then the add button. */
const NameList = ({ names, icons, starred, selected, onSelect, addLabel, onAdd }: { names: string[]; icons?: React.ReactNode[]; starred?: boolean[]; selected: number; onSelect: (index: number) => void; addLabel: string; onAdd: () => void }) => (
    <div className={s.listColumn}>
        <div className={s.list}>
            <Scrollable vertical trackVisibility="always" className={s.listScroll}>
                {names.map((name, index) => (
                    <div key={index} className={cx(s.listItem, index === selected && s.listItemActive)} onClick={() => onSelect(index)}>
                        {icons?.[index]}
                        <div className={s.listItemName}>{name}</div>
                        {starred?.[index] && <img className={s.listItemStar} src={star} />}
                    </div>
                ))}
            </Scrollable>
        </div>
        <Button variant="flat" className={cx(s.button, s.listAdd)} onSelect={onAdd}>{addLabel}</Button>
    </div>
);

// Same order as b.STYLES.
const STYLE_ICONS = [styleSolid, styleDashed, styleDoubleSolid, styleDoubleDashed, styleSolidDashed,
    crosswalkZebra, crosswalkDoubleZebra, crosswalkSolid, crosswalkParallelSolid, crosswalkParallelDashed, crosswalkLadder, crosswalkChessboard, styleSharkTeeth,
    fillerSolid, fillerStripe, fillerChevron, fillerGrid];

/**
 * A round badge with the style's lines in its colour, like the original's style icons: the SVG (across the road, upright) is a
 * mask the colour shows through, turned for lines along the road.
 */
const StyleIcon = ({ style, color, turned }: { style: number; color: string; turned: boolean }) => (
    <div className={s.styleIcon}>
        <div className={cx(s.styleIconLines, turned && s.styleIconTurned)} style={{ backgroundColor: color.substr(0, 7), maskImage: "url(" + (STYLE_ICONS[style] ?? styleSolid) + ")" }} />
    </div>
);

const ColorsTab = ({ presets, save }: { presets: b.Presets; save: (p: b.Presets) => void }) => {
    const [current, setCurrent] = React.useState(-1); // No form until a name or add is clicked; the tab remounts on each visit.
    const colors = presets.colors;
    const setColors = (next: b.NamedColor[]) => save({ ...presets, colors: next });
    const selected = Math.min(current, colors.length - 1);
    const c = selected >= 0 ? colors[selected] : undefined;
    const edit = (change: Partial<b.NamedColor>) => setColors(colors.map((x, i) => i === selected ? { ...x, ...change } : x));
    const add = () => {
        setColors([...colors, { name: "Color " + (colors.length + 1), color: "#A7A5A3FF" }]);
        setCurrent(colors.length);
    };
    return (
        <div className={s.master}>
            <NameList names={colors.map((x) => x.name)} selected={selected} onSelect={setCurrent} addLabel="+ Add color" onAdd={add} />
            <div className={s.detail}>
                {c && (
                    <>
                        <Row label="Name"><TextInput value={c.name} className={cx(s.input, s.inputFill)} onCommit={(name) => { if (name.trim() && name !== c.name) edit({ name: name.trim() }); }} /></Row>
                        <ColorRows key={selected} label="Color" color={c.color} onChange={(color) => edit({ color })} />
                        {colors.length > 1 && <Row label=""><Button variant="flat" className={cx(s.button, s.buttonFill)} onSelect={() => setColors(colors.filter((_, i) => i !== selected))}>Delete</Button></Row>}
                    </>
                )}
            </div>
        </div>
    );
};

const StylesTab = ({ presets, save }: { presets: b.Presets; save: (p: b.Presets) => void }) => {
    const [current, setCurrent] = React.useState(-1); // No form until a name or add is clicked; the tab remounts on each visit.
    const look = useLook();
    const stop = useValue(b.stopLine$);
    const templates = presets.templates;
    const setTemplates = (next: b.Template[]) => save({ ...presets, templates: next });
    const selected = Math.min(current, templates.length - 1);
    const t = selected >= 0 ? templates[selected] : undefined;
    const edit = (change: Partial<b.Template>) => {
        const next = { ...templates[selected], ...change };
        // One default per style and group: this one takes over from any other default of its style.
        setTemplates(templates.map((x, i) => i === selected ? next : next.isDefault && x.style === next.style && b.groupOf(x) === b.groupOf(next) ? { ...x, isDefault: false } : x));
    };
    // Changing group starts from that group's base look: line, crosswalk and filler styles do not mix.
    const setGroup = (t: b.Template, group: b.Group) => {
        if (group === b.groupOf(t)) return;
        if (group === "crosswalk") edit({ ...b.CROSSWALK, stop: false, isDefault: false });
        else if (group === "filler") edit({ style: b.FILLER_STRIPE, ...b.FILLER_SIZES[b.FILLER_STRIPE], offset: 0, stop: false, isDefault: false });
        else if (b.isCrosswalk(t.style) || b.isFiller(t.style)) edit({ stop: group === "stop", style: b.SOLID, ...b.lineSizes(group === "stop"), isDefault: false });
        else edit({ stop: group === "stop" });
    };
    const add = () => {
        // A new template starts from the look shown in the Marking tab.
        setTemplates([...templates, { name: "Style " + (templates.length + 1), ...look, stop }]);
        setCurrent(templates.length);
    };
    const remove = (index: number) => setTemplates(templates.filter((_, i) => i !== index));
    return (
        <div className={s.master}>
            <NameList names={templates.map((x) => x.name)} icons={templates.map((x) => <StyleIcon style={x.style} color={x.color} turned={b.groupOf(x) === "line"} />)} starred={templates.map((x) => !!x.isDefault)} selected={selected} onSelect={setCurrent} addLabel="+ Add style" onAdd={add} />
            <div className={s.detail}>
                {t && (
                    <>
                        <Row label="Type">
                            <div className={cx(s.toggle, s.toggleFill)}>
                                {(Object.keys(b.GROUP_NAMES) as b.Group[]).map((group) => (
                                    <Button key={group} variant="flat" className={cx(s.toggleOption, b.groupOf(t) === group && s.toggleOptionActive)} onSelect={() => setGroup(t, group)}>{b.GROUP_NAMES[group]}</Button>
                                ))}
                            </div>
                        </Row>
                        <Row label="Name"><TextInput value={t.name} className={cx(s.input, s.inputFill)} onCommit={(name) => { if (name.trim() && name !== t.name) edit({ name: name.trim() }); }} /></Row>
                        <Row label="Style"><StyleDropdown style={t.style} onStyle={(v) => edit({ style: v, ...b.sizesFor(v, t.style, !!t.stop) })} /></Row>
                        <ColorPickerRow key={selected} color={t.color} colors={presets.colors} onPick={(v) => edit({ color: v })} />
                        <StyleFields style={t.style} values={{ width: t.width, dash: t.dash, gap: t.gap, offset: b.offsetOf(t), angle: b.angleOf(t), line: b.lineOf(t), after: t.after ?? b.CROSSWALK.after }} onChange={(field, v) => edit({ [field]: v })} />
                        <InvertRow style={t.style} invert={!!t.invert} onInvert={(invert) => edit({ invert })} />
                        {!b.isCrosswalk(t.style) && !b.isFiller(t.style) && <OffsetRows values={t} onChange={(key, v) => edit({ [key]: v })} />}
                        <Row label="Default" tooltip="Used for new markings, and applied whole when its style is picked in the Marking tab.">
                            <Switch value={!!t.isDefault} labels={["Yes", "No"]} onChange={(isDefault) => edit({ isDefault })} />
                        </Row>
                        <Row label=""><Button variant="flat" className={cx(s.button, s.buttonFill)} onSelect={() => remove(selected)}>Remove</Button></Row>
                    </>
                )}
            </div>
        </div>
    );
};

/** What the mouse and keys do in each mode of the tool: [gesture, effect]. */
const HELP: Record<"start" | "crosswalk" | "filler" | "marking", [string, string][]> = {
    start: [["Click", "Choose an intersection"]],
    crosswalk: [["Click 2 points", "Add or remove a crosswalk"]],
    filler: [
        ["Click inside", "Fill the area"],
        ["Click", "Add a corner"],
        ["First corner", "Close the area"],
        ["Right click", "Remove the last corner"],
    ],
    marking: [
        ["Click 2 points", "Draw a line, or select between them"],
        ["Click", "Select a marking"],
        ["Double click", "Select the whole line"],
        ["Ctrl + points", "Select along lines"],
        ["Ctrl + click", "Add or remove a part"],
        ["Drag a point", "Move it"],
        ["Delete / H", "Delete or hide the selection"],
        ["Hold Shift", "Crosswalks"],
        ["Hold Alt", "Fill an area"],
        ["Right click", "Go back"],
    ],
};

const Help = ({ rows }: { rows: [string, string][] }) => (
    <>
        {rows.map(([gesture, effect]) => (
            <div key={gesture} className={s.helpRow}>
                <div className={s.helpGesture}>{gesture}</div>
                <div className={s.helpEffect}>{effect}</div>
            </div>
        ))}
    </>
);

export const MarkingPanel = () => {
    const active = useValue(b.active$);
    const nodeSelected = useValue(b.nodeSelected$);
    const crosswalkMode = useValue(b.crosswalkMode$);
    const fillerMode = useValue(b.fillerMode$);
    const lineCount = useValue(b.lineCount$);
    const hideGame = useValue(b.hideGame$);
    const raw = useValue(b.presets$);
    const presets = React.useMemo(() => b.parsePresets(raw), [raw]);
    const [tab, setTab] = React.useState<Tab>("marking");
    // Closing the tool goes back to the first tab, for the next time it opens.
    React.useEffect(() => {
        if (!active) setTab("marking");
    }, [active]);
    // New lines, crosswalks (and their preview while Shift is held) and fillers take their default template: the tool keeps a copy.
    React.useEffect(() => {
        b.setNewLine(false, b.newLook(presets.templates, b.SOLID, "line"));
        b.setNewLine(true, b.newLook(presets.templates, b.SOLID, "stop"));
        b.setNewCrosswalk(b.newLook(presets.templates, b.ZEBRA, "crosswalk"));
        b.setNewFiller(b.newLook(presets.templates, b.FILLER_STRIPE, "filler"));
    }, [raw]);
    if (!active) return null;

    // Rounded: the look comes from C# floats, 0.35 arrives as 0.3499999940395355.
    // A presets.json that does not parse (hand edit) is left as is rather than replaced by the defaults.
    const save = (p: b.Presets) => !presets.broken && b.savePresets(JSON.stringify(p, (_, v) => typeof v === "number" ? Math.round(v * 1000) / 1000 : v, 2));
    const hint = tab === "colors"
        ? "Quick colors of the Marking tab, shared by all your cities."
        : tab === "styles"
            ? "Templates of the Marking tab, shared by all your cities. A new one copies the current look."
            : <Help rows={!nodeSelected ? HELP.start : crosswalkMode ? HELP.crosswalk : fillerMode ? HELP.filler : HELP.marking} />;
    const tabs: [Tab, string][] = [["marking", "Marking"], ["colors", "Colors"], ["styles", "Styles"]];
    const header = (
        <div className={s.header}>
            <div className={s.headerTitle}>IMT Reborn</div>
            {nodeSelected && (
                <>
                    <Tooltip tooltip="Hide game markings"><Button variant="icon" src={eyeOff} className={cx(s.iconButton, hideGame && s.iconButtonActive)} selected={hideGame} onSelect={b.toggleHideGame} /></Tooltip>
                    <Tooltip tooltip={"Clear all (" + lineCount + ")"}><Button variant="icon" src={trash} className={s.iconButton} disabled={lineCount === 0} onSelect={b.clearNode} /></Tooltip>
                </>
            )}
            <Tooltip tooltip="Close"><Button variant="icon" src={close} className={s.iconButton} onSelect={b.toggle} /></Tooltip>
        </div>
    );
    return (
        // Our own frame rather than the game's Panel: its header has no room for buttons.
        <div className={cx(s.panel, tab !== "marking" && s.panelWide)}>
            {header}
            <div className={s.tabs}>
                {tabs.map(([id, label]) => (
                    <Button key={id} variant="flat" className={cx(s.tab, tab === id && s.tabActive)} onSelect={() => setTab(id)}>{label}</Button>
                ))}
            </div>
            {tab === "marking" && <MarkingTab presets={presets} />}
            {tab === "colors" && <ColorsTab presets={presets} save={save} />}
            {tab === "styles" && <StylesTab presets={presets} save={save} />}
            <div className={s.hint}>{hint}</div>
            {/* Loads the style masks up front: a mask still loading shows its badge as a plain square. */}
            {STYLE_ICONS.map((src) => <img key={src} src={src} className={s.preload} />)}
        </div>
    );
};
