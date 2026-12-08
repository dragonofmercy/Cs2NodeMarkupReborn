import * as React from "react";
import { useValue } from "cs2/api";
import { Button, Dropdown, DropdownToggle, FloatingButton, Panel } from "cs2/ui";
import * as b from "./bindings";
import icon from "./icon.svg";
import s from "./panel.module.scss";

// Game modules outside the modding API, set at registration (see index.tsx); undefined when the game moved them.
let DropdownItem: any;
let dropdownTheme: any;
export const setGameModules = (item: any, theme: any) => {
    DropdownItem = item;
    dropdownTheme = theme;
};

export const Launcher = () => {
    const active = useValue(b.active$);
    return <FloatingButton src={icon} selected={active} onSelect={b.toggle} tooltipLabel="Intersection Marking Tool (Ctrl+L)" />;
};

const Row = ({ label, children }: { label: string; children: React.ReactNode }) => (
    <div className={s.row}>
        <div className={s.label}>{label}</div>
        <div className={s.control}>{children}</div>
    </div>
);

interface NumberInputProps {
    value: number;
    step: number;
    decimals: number;
    className: string;
    onChange: (value: number) => void;
}

/** Text field committed on Enter or blur; the mouse wheel steps it. */
const NumberInput = ({ value, step, decimals, className, onChange }: NumberInputProps) => {
    const shown = value.toFixed(decimals);
    const [text, setText] = React.useState(shown);
    React.useEffect(() => setText(shown), [shown]);
    const commit = () => {
        const parsed = parseFloat(text.replace(",", "."));
        if (isNaN(parsed)) setText(shown);
        else onChange(parsed);
    };
    return (
        <input
            type="text"
            className={className}
            value={text}
            onChange={(e) => setText(e.target.value)}
            onBlur={commit}
            onKeyDown={(e) => { if (e.key === "Enter") commit(); }}
            onWheel={(e) => onChange(Math.round((value + (e.deltaY < 0 ? step : -step)) * 1000) / 1000)}
        />
    );
};

const Stepper = ({ value, step, onChange }: { value: number; step: number; onChange: (value: number) => void }) => {
    const nudge = (delta: number) => onChange(Math.round((value + delta) * 100) / 100);
    return (
        <>
            <Button variant="flat" className={s.step} onSelect={() => nudge(-step)}>-</Button>
            <NumberInput value={value} step={step} decimals={2} className={s.number} onChange={onChange} />
            <Button variant="flat" className={s.step} onSelect={() => nudge(step)}>+</Button>
        </>
    );
};

const toByte = (hex: string, at: number) => parseInt(hex.substr(at, 2), 16);
const byteHex = (value: number) => Math.max(0, Math.min(255, Math.round(value))).toString(16).padStart(2, "0").toUpperCase();

/** R, G, B, A fields (0-255), a preview, and the quick colours (which keep the opacity). */
const ColorEditor = ({ color }: { color: string }) => {
    const channels = [1, 3, 5, 7].map((at) => toByte(color, at));
    const setChannel = (index: number, value: number) => {
        const next = channels.slice();
        next[index] = value;
        b.setColor("#" + next.map(byteHex).join(""));
    };
    return (
        <>
            <Row label="Color">
                {["R", "G", "B", "A"].map((name, index) => (
                    <React.Fragment key={name}>
                        <div className={s.channel}>{name}</div>
                        <NumberInput value={channels[index]} step={5} decimals={0} className={s.byte} onChange={(v) => setChannel(index, v)} />
                    </React.Fragment>
                ))}
                <div className={s.preview} style={{ backgroundColor: color.substr(0, 7) }} />
            </Row>
            <Row label="">
                {b.COLORS.map((hex) => (
                    <Button key={hex} variant="flat" className={s.swatch + (color.substr(0, 7).toUpperCase() === hex ? " " + s.swatchSelected : "")} style={{ backgroundColor: hex }} onSelect={() => b.setColor(hex)} />
                ))}
            </Row>
        </>
    );
};

const StyleDropdown = ({ style }: { style: number }) => {
    const choices = b.STYLES.map((name, index) => ({ name, index })).filter((c) => c.index !== b.ZEBRA);
    const content = choices.map((c) => DropdownItem
        ? <DropdownItem key={c.index} theme={dropdownTheme} value={c.index} selected={style === c.index} closeOnSelect={true} onChange={() => b.setStyle(c.index)}>{c.name}</DropdownItem>
        : <Button key={c.index} variant="flat" className={s.item} selected={style === c.index} onSelect={() => b.setStyle(c.index)}>{c.name}</Button>);
    return (
        <Dropdown theme={dropdownTheme} content={content}>
            <DropdownToggle className={s.dropdown}>{b.STYLES[style] ?? ""}</DropdownToggle>
        </Dropdown>
    );
};

export const MarkingPanel = () => {
    const active = useValue(b.active$);
    const nodeSelected = useValue(b.nodeSelected$);
    const lineCount = useValue(b.lineCount$);
    const hideGame = useValue(b.hideGame$);
    const style = useValue(b.style$);
    const color = useValue(b.color$);
    const width = useValue(b.width$);
    const dash = useValue(b.dash$);
    const gap = useValue(b.gap$);
    const crosswalkMode = useValue(b.crosswalkMode$);
    const partSelected = useValue(b.partSelected$);
    const partHidden = useValue(b.partHidden$);
    const newLine = useValue(b.newLine$);
    const wholeLine = useValue(b.wholeLine$);
    if (!active) return null;

    const dashed = style === 1 || style === 3 || style === 4;
    const editing = partSelected || newLine;
    const hint = !nodeSelected
        ? "Click an intersection to mark it."
        : crosswalkMode
            ? "Select a point to create or delete a crosswalk."
            : newLine
                ? "Set the new line up, then Create line. Right click cancels."
                : "Click two markers on one line to select the segments between them, a segment to select it, or double click it for the whole line. Two road points with no line between them start a new line. Hold Shift for crosswalks. Right click steps back.";
    return (
        <Panel className={s.panel} header="Intersection Marking Tool" onClose={b.toggle}>
            {nodeSelected && (
                <div className={s.bar}>
                    <Button variant="flat" className={s.action} selected={hideGame} onSelect={b.toggleHideGame}>Hide game markings</Button>
                    <Button variant="flat" className={s.action} disabled={lineCount === 0} onSelect={b.clearNode}>Clear all ({lineCount})</Button>
                </div>
            )}
            {editing && (
                <div className={s.block}>
                    <div className={s.section}>{newLine ? "New line" : "Selected segments"}</div>
                    <Row label="Style"><StyleDropdown style={style} /></Row>
                    <ColorEditor color={color} />
                    <Row label="Width"><Stepper value={width} step={0.05} onChange={b.setWidth} /></Row>
                    {dashed && <Row label="Dash length"><Stepper value={dash} step={0.25} onChange={b.setDash} /></Row>}
                    {dashed && <Row label="Space length"><Stepper value={gap} step={0.25} onChange={b.setGap} /></Row>}
                    {partSelected && (
                        <Row label="Visible">
                            <Button variant="flat" className={s.check + (partHidden ? "" : " " + s.checked)} onSelect={b.togglePartHidden}>{partHidden ? "" : "✓"}</Button>
                        </Row>
                    )}
                    <div className={s.actions}>
                        {newLine && <Button variant="flat" className={s.action} onSelect={b.createLine}>Create line</Button>}
                        {partSelected && wholeLine && <Button variant="flat" className={s.action} onSelect={b.deleteLine}>Delete line</Button>}
                    </div>
                </div>
            )}
            <div className={s.hint}>{hint}</div>
        </Panel>
    );
};
