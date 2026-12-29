# Offline renders

Draws the mod's bags and addons straight from the repo's assets, without starting the game. Needs Python 3 with
`numpy` and `pillow`, and `VINTAGE_STORY` pointing at the game folder.

```
python tools/render/render.py icon                          # every addon as its inventory icon
python tools/render/render.py ground pouch-sturdy widepouch # lying on the ground, all at one zoom
python tools/render/render.py shape path/to/shape.json      # any shape file
python tools/render/render.py placed sturdy front_span=widepouch upper_left_pouch=pouch-normal
python tools/render/render.py worn frame lower_span=largepack-crate left_pouch=lantern right_pouch=linensack
```

- Tools go after the addon that holds them: `left_strap=toolroll:knife-generic-tinbronze,knife-generic-copper`.
- `-t` makes the background transparent, `--background RRGGBB` picks a colour.
- `-o` output file, `-s` pixels per picture, `--columns` pictures per row.
- `--yaw -90 -45` draws one picture per angle, `--pitch` tilts the view.
- `--overlay ImmersiveBackpacksMeadow` lets that project's shapes win.

Icons use the game's own icon maths. Light, colour and the plain player are approximate, and a
lantern is always the large copper one.
