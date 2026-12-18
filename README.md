# Intersection Marking Tool Reborn

[![Donate](https://img.shields.io/badge/Donate-Ko--fi-FF5E5B?logo=kofi&logoColor=white)](https://ko-fi.com/dragonofmercy)

Draw your own road markings at intersections: lane lines, stop lines and crosswalks, in the style and colour you want. The markings are saved with the city.

This is a port of [NodeMarkup](https://github.com/MacSergey/NodeMarkup), the Cities: Skylines mod by MacSergey, rebuilt for the second game.

![IMT in game](.github/screenshot.jpg)

## Features

- Lines between any two lane borders of an intersection: solid, dashed, double solid, double dashed, solid and dashed, shark teeth. The dashed line or the teeth can go on either side.
- Each end of a line can be moved sideways from its road point, to start on either side of a double line, and a line or any of its segments can be drawn shorter at each end.
- Crosswalks across a road end: zebra, double zebra, solid, parallel solid or dashed lines, ladder, chessboard, with their depth, stripes and offset from the road. Lines starting or ending in a crosswalk stop at its border.
- Stop lines across a road end, in the same styles. Shark teeth point at the arriving cars there.
- Fillers: areas painted solid or with stripes, chevrons or a grid, with their width, spacing, angle and inset from the border. An area closed by lines can be filled in one click. Their sides follow the lines and the road ends, and move with them.
- Style, colour, opacity and sizes for each line, and for each segment of a line between two crossings, which can also be hidden.
- Road points on every lane border, and at the kerb past a parking lane. A thin blue line on each road end shows the driving lanes. Road points can be dragged along their road end, or along their own lane line, back into the road or out into the intersection, and their lines follow.
- Roundabouts: points on every lane border of the ring, in rows on each road's axis and between roads. A line between two rows follows the ring.
- Quick colours and style templates, shared by every city. Line and stop line templates also hold the side offset and the trim of both ends.
- The game's own markings of an intersection (lane lines, crosswalks, stop and yield lines of the roads reaching it) can be hidden so they do not show under yours.
- Markings are decals, projected on the road with the game's decal shader like its own markings, under vehicles.

Not there yet compared to NodeMarkup: raised fillers (grass, pavement...), copy/paste between intersections, markings along a road segment and slanted shark teeth.

## How to use

Press Ctrl+L or the button at the top left to open the tool, then click an intersection (three roads or more, a roundabout, or two roads of different types).

- Click two road points with no line between them to draw one. It is selected whole, ready to be edited in the panel.
- Click two markers on an existing line to select the segments between them. A click on a segment selects it alone, a double click selects its whole line. The panel edits the selection, and "Delete line" removes the line when all of it is selected. The Delete key does the same, and H hides the selection or shows it again.
- Ctrl + click two markers to select the lines between them, following lines that meet end to end; Ctrl may be released between the two clicks. With lines already selected, a Ctrl + click on a marker extends the selection to it from its nearest end. Right click or a plain click drops the pending start. Ctrl + click on a segment adds it to the selection or removes it. Side offset and End trim are not available on such a selection.
- "Side offset" moves the two ends of a whole line sideways, and "End trim" draws a line or a segment shorter at each end. The first value is for the start, shown by the orange marker, the second for the other end.
- Hold Shift to show the crosswalk points. Two points of the same road end create or delete a crosswalk. Click a crosswalk to edit it in the panel.
- Hold Alt to fill an area: the area under the pointer, closed by lines, road ends and kerbs, is shown and a click fills it, its pattern laid from its shortest side. For another outline, click its corners (road points and line crossings) one after the other, then the first one again. Right click removes the last corner. Click inside a filler to edit it in the panel; where several overlap the newest is on top, and clicking again takes the one below. "Rails" picks the two sides chevrons run between, and "Base side" the side the angle of stripes and grids is measured from: they are shown in orange.
- Drag a road point to slide it along its road end, or up to 10 m along its lane line, back into the road or out into the intersection (where the game starts its lines on a skewed road end). It snaps back near its lane border and near the road end.
- The "Templates" button of the Marking tab applies a saved style to the selection. A template marked as default in the Styles tab is used for new markings of its type, and when its style is picked in the panel.
- The first square of the "Color" row opens a colour picker, for a colour of its own. The next ones are the quick colours.
- The Colors and Styles tabs edit the quick colours (typed, or chosen in the colour picker) and the style templates, stored in `ModsSettings/IMT/presets.json`.

Right click steps back.

## AI disclaimer

This mod is developed with the help of [Claude Code](https://claude.com/claude-code), an AI coding assistant. I decide what gets built and review the changes, and every feature is tested by hand by me before it is released.

## Support

If this mod helps you build better intersections, you can buy me a coffee :)

<a href="https://ko-fi.com/dragonofmercy"><img src="https://cdn.ko-fi.com/cdn/kofi2.png?v=3" alt="Donate" width="160"></a>
