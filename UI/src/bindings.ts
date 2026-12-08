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
export const togglePartHidden = () => trigger(GROUP, "togglePartHidden");

// Same order as the LineStyle enum.
export const STYLES = ["Solid", "Dashed", "Double solid", "Double dashed", "Solid + dashed", "Crosswalk"];
export const ZEBRA = 5;
export const COLORS = ["#FFFFFF", "#FFD21E", "#FF5A3C", "#3C9BFF", "#46D264"];
