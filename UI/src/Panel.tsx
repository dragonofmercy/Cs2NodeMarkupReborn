import * as React from "react";
import { useValue } from "cs2/api";
import { Button, FloatingButton, Panel } from "cs2/ui";
import * as b from "./bindings";
import icon from "./icon.svg";
import s from "./panel.module.scss";

export const Launcher = () => {
    const active = useValue(b.active$);
    return <FloatingButton src={icon} selected={active} onSelect={b.toggle} tooltipLabel="Intersection Marking Tool (Ctrl+L)" />;
};

interface StepperProps {
    label: string;
    value: number;
    step: number;
    onChange: (value: number) => void;
}

const Stepper = ({ label, value, step, onChange }: StepperProps) => (
    <div className={s.row}>
        <div className={s.label}>{label}</div>
        <Button variant="flat" className={s.step} onSelect={() => onChange(Math.round((value - step) * 100) / 100)}>-</Button>
        <div className={s.value}>{value.toFixed(2)} m</div>
        <Button variant="flat" className={s.step} onSelect={() => onChange(Math.round((value + step) * 100) / 100)}>+</Button>
    </div>
);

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
    const editMode = useValue(b.editMode$);
    const partSelected = useValue(b.partSelected$);
    const partHidden = useValue(b.partHidden$);
    const newLine = useValue(b.newLine$);
    const wholeLine = useValue(b.wholeLine$);
    if (!active) return null;

    const zebra = style === b.ZEBRA;
    const dashed = zebra || style === 1 || style === 3 || style === 4;
    return (
        <Panel className={s.panel} header="Intersection Marking Tool" onClose={b.toggle}>
            <div className={s.hint}>
                {nodeSelected
                    ? (editMode
                        ? "Click two markers on one line to select the segments between them, or click a segment. Two road points with no line between them: pick a style to draw one. Right click steps back."
                        : "Click two points to draw a line, click the same two again to remove it. Hold Shift on two points of one road for a crosswalk. Right click steps back.")
                    : "Click an intersection to mark it."}
            </div>
            {nodeSelected && (
                <div className={s.row}>
                    <div className={s.label}>Edit mode</div>
                    <Button variant="flat" className={s.choice} selected={editMode} onSelect={b.toggleEditMode}>{editMode ? "On" : "Off"}</Button>
                </div>
            )}
            <div className={s.section}>{newLine ? "New line: pick its style" : partSelected ? "Selected segments" : "Style of the next line"}</div>
            <div className={s.wrap}>
                {b.STYLES.map((name, index) => ((partSelected || newLine) && index === b.ZEBRA) ? null : (
                    <Button key={name} variant="flat" className={s.choice} selected={style === index} onSelect={() => b.setStyle(index)}>{name}</Button>
                ))}
            </div>
            {partSelected && (
                <div className={s.row}>
                    <Button variant="flat" className={s.choice} onSelect={b.togglePartHidden}>{partHidden ? "Show" : "Hide"}</Button>
                    {wholeLine && <Button variant="flat" className={s.choice} onSelect={b.deleteLine}>Delete line</Button>}
                </div>
            )}
            <div className={s.wrap}>
                {b.COLORS.map((hex) => (
                    <Button key={hex} variant="flat" className={s.swatch + (color.toUpperCase() === hex ? " " + s.swatchSelected : "")} style={{ backgroundColor: hex }} onSelect={() => b.setColor(hex)} />
                ))}
            </div>
            <Stepper label={zebra ? "Depth" : "Width"} value={width} step={zebra ? 0.25 : 0.05} onChange={b.setWidth} />
            {dashed && <Stepper label={zebra ? "Stripe" : "Dash"} value={dash} step={zebra ? 0.1 : 0.25} onChange={b.setDash} />}
            {dashed && <Stepper label={zebra ? "Space" : "Gap"} value={gap} step={zebra ? 0.1 : 0.25} onChange={b.setGap} />}
            {nodeSelected && (
                <div className={s.row}>
                    <div className={s.label}>{lineCount} marking(s) here</div>
                    <Button variant="flat" className={s.choice} disabled={lineCount === 0} onSelect={b.clearNode}>Clear</Button>
                </div>
            )}
            {nodeSelected && (
                <div className={s.row}>
                    <div className={s.label}>Game markings here</div>
                    <Button variant="flat" className={s.choice} selected={hideGame} onSelect={b.toggleHideGame}>{hideGame ? "Hidden" : "Hide"}</Button>
                </div>
            )}
        </Panel>
    );
};
