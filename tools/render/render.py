"""Renders the mod's bags and addons without the game. See README.md."""
import argparse
import json
import math
import os
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image

REPO = Path(__file__).resolve().parents[2]
MOD = "immersivemodularbackpacks"
GAME = Path(os.environ.get("VINTAGE_STORY") or Path(os.environ.get("APPDATA", "")) / "Vintagestory") / "assets"
OWN = REPO / "ImmersiveBackpacks" / "assets"
roots = [OWN]  # searched in order, overlays first


# ---- assets ----

def split(path, domain="game"):
    return path.split(":", 1) if ":" in path else (domain, path)


def find(kind, path, ext, domain="game"):
    domain, path = split(path, domain)
    folders = [root / domain for root in roots]
    if domain == "game":
        folders += [GAME / d for d in ("game", "survival", "creative")]
    return next((f for f in (d / kind / (path + ext) for d in folders) if f.is_file()), None)


def load(path):
    """Reads JSON, or the looser JSON5 of vanilla's itemtypes."""
    text = Path(path).read_text(encoding="utf-8-sig")
    try:
        return json.loads(text)
    except json.JSONDecodeError:
        token = re.compile(r'"(?:\\.|[^"\\])*"|\'[^\'\n]*\'|//[^\n]*|/\*.*?\*/|[A-Za-z_]\w*|,(?=(?:\s|//[^\n]*|/\*.*?\*/)*[}\]])|(?<![\w.])\.\d', re.S)

        def strict(match):
            word = match[0]
            if word[0] == '"' or word in ("true", "false", "null"):
                return word
            if word[0] == "'":
                return json.dumps(word[1:-1])
            return "0" + word if word[0] == "." else "" if word[0] in "/," else f'"{word}"'

        return json.loads(token.sub(strict, text), strict=False)


def shape(path, domain="game"):
    file = find("shapes", path, ".json", domain)
    return load(file) if file else sys.exit(f"No shape {path}")


textures = {}


def texture(path):
    if path not in textures:
        file = find("textures", path, ".png")
        if not file:
            print(f"Missing texture {path}", file=sys.stderr)
        textures[path] = (np.asarray(Image.open(file).convert("RGBA")) if file
                          else np.full((1, 1, 4), (255, 0, 255, 255), np.uint8))
    return textures[path]


# ---- matrices, in 1/16 block units ----

def move(v):
    m = np.eye(4)
    m[:3, 3] = v
    return m


def scaling(s):
    return np.diag([s, s, s, 1.0])


def rotation(degrees):
    m = np.eye(4)
    for axis, angle in enumerate(degrees):
        c, s = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        a, b = (axis + 1) % 3, (axis + 2) % 3
        r = np.eye(4)
        r[a, a] = r[b, b] = c
        r[b, a], r[a, b] = s, -s
        m = m @ r
    return m


def xyz(config, key, default=0.0):
    return np.array([(config.get(key) or {}).get(a, default) for a in "xyz"], float)


def transform(config):
    """AttachmentTransform.ToMatrix"""
    if not config:
        return np.eye(4)
    origin = xyz(config, "origin") * 16
    return (move(origin) @ rotation(xyz(config, "rotation")) @ scaling(config.get("scale", 1))
            @ move(xyz(config, "translation") * 16 - origin))


def element_matrix(e, parent):
    origin = np.array(e.get("rotationOrigin") or (0, 0, 0), float)
    around = move(origin) @ rotation([e.get("rotation" + a) or 0 for a in "XYZ"]) @ move(-origin)
    return parent @ around @ move(e["from"])


# ---- shapes to textured quads: (corners, uvs, texture) ----

CORNERS = {
    "north": "110 010 000 100", "south": "011 111 101 001", "east": "111 110 100 101",
    "west": "010 011 001 000", "up": "010 110 111 011", "down": "001 101 100 000",
}


def walk(elements, parent):
    for e in elements or []:
        m = element_matrix(e, parent)
        yield e, m, parent
        yield from walk(e.get("children"), m)


def quads(s, m=np.eye(4)):
    out = []
    sizes, default = s.get("textureSizes") or {}, (s.get("textureWidth", 16), s.get("textureHeight", 16))
    for e, em, _ in walk(s["elements"], m):
        size = np.subtract(e["to"], e["from"])
        for name, face in (e.get("faces") or {}).items():
            code = (face.get("texture") or "").lstrip("#")
            if not code or code == "null" or face.get("enabled") is False:
                continue
            corners = np.array([[*(size * [int(c) for c in corner]), 1] for corner in CORNERS[name].split()])
            w, h = sizes.get(code, default)
            u1, v1, u2, v2 = face.get("uv") or (0, 0, 16, 16)
            uv = [(u1 / w, v1 / h), (u2 / w, v1 / h), (u2 / w, v2 / h), (u1 / w, v2 / h)]
            turn = int(face.get("rotation") or 0) // 90 % 4
            out.append(((corners @ em.T)[:, :3], uv[-turn:] + uv[:-turn],
                        texture((s.get("textures") or {}).get(code, "unknown:" + code))))
    return out


def slots(s, m=np.eye(4)):
    """Where each slot_<code> marker puts its addon: at the marker's pivot, turned like the marker."""
    out = {}
    for e, em, parent in walk(s["elements"], m):
        if e["name"].startswith("slot_"):
            pivot = e.get("rotationOrigin") or np.add(e["from"], e["to"]) / 2
            at = em.copy()
            at[:3, 3] = (parent @ [*pivot, 1])[:3]
            out[e["name"][5:]] = at
    return out


# ---- items and bags ----

def matching(patterns, code):
    def fits(pattern):
        regex = pattern[1:] if pattern[0] == "@" else re.escape(pattern).replace(r"\*", ".*")
        return re.fullmatch(regex, code)
    return next((v for k, v in patterns.items() if fits(k)), None)


def by_type(config, key, code):
    config = {k.lower(): v for k, v in config.items()}
    return config.get(key.lower()) or matching(config.get(key.lower() + "bytype", {}), code)


def own_items():
    for file in sorted((OWN / MOD / "itemtypes").glob("*.json")):
        item = load(file)
        codes = [item["code"]]
        for group in item.get("variantgroups", []):
            codes = [f"{c}-{state}" for c in codes for state in group["states"]]
        for code in codes:
            yield code, item


def patched(name):
    return load(OWN / MOD / "patches" / (name + ".json"))


def vanilla_items():
    """Vanilla itemtypes we make attachable, with our patches applied to their attributes."""
    files = {}
    for patch in patched("attachable-items") + patched("tool-categories"):
        if patch["path"].startswith("/attributes"):
            files.setdefault(patch["file"], []).append(patch)
    for name, patches in files.items():
        path = GAME / "survival" / split(name)[1]
        if not path.is_file():
            continue
        config = load(path)
        attributes = config.setdefault("attributes", {})
        for patch in patches:
            keys = patch["path"].split("/")[2:]
            if patch["path"].startswith("/attributesByType"):
                attributes.setdefault(keys[1] + "ByType", {})[keys[0]] = patch["value"]
            else:
                attributes.update({keys[0]: patch["value"]} if keys else patch["value"])
        yield config


def variant(config, code):
    """The variant parts of a code, or None if it isn't one of this itemtype's."""
    groups = next((v for k, v in config.items() if k.lower() == "variantgroups"), [])
    regex, names = re.escape(config["code"]), []
    for i, group in enumerate(groups):
        names.append(group.get("code") or str(i))
        states = "|".join(re.escape(x) for x in group.get("states", []))
        regex += f"-({states})" if states else "-([^-]+)"
    match = re.fullmatch(regex, code)
    return dict(zip(names, match.groups())) if match else None


def item(code):
    """Shape and attributes of an addon or tool, ours or a vanilla one we patch."""
    code = "lantern-large-up" if code == "lantern" else code
    configs = [config for own, config in own_items() if own == code] or vanilla_items()
    for config in configs:
        parts = variant(config, code)
        if parts is None:
            continue

        def fill(text):
            return re.sub(r"\{(\w+)\}", lambda m: parts.get(m[1], m[0]), text)

        attributes = config["attributes"]
        attachment = by_type(attributes, "immersiveBackpackAttachment", code) or {}
        own_shape = (attachment.get("attachedShape") or by_type(config, "shape", code) or {}).get("base")
        if not own_shape:
            sys.exit(f"{code} has no single shape file to render")
        return {
            "code": code,
            "shape": fill(own_shape),
            "textures": {k: fill(v["base"]) for k, v in (by_type(config, "textures", code) or {}).items() if "base" in v},
            "gui": by_type(config, "guiTransform", code),
            "ground": by_type(attributes, "groundStorageTransform", code),
            "attachment": attachment,
            "attached": by_type(attributes, "immersiveAttachedTransform", code),
        }
    sys.exit(f"Unknown addon or tool {code}. Ours are: {', '.join(c for c, _ in own_items())}")


def item_shape(it, base=None):
    s = shape(base or it["shape"])
    s["textures"] = {**(s.get("textures") or {}), **it["textures"]}
    return s


def points(bag):
    if bag == "frame":
        config = load(OWN / MOD / "itemtypes" / "backpack-frame.json")["attributes"]["immersiveBackpack"]
    else:
        variants = next(p["value"] for p in patched("vanilla-backpack") if p["path"].endswith("immersiveBackpackByType"))
        config = matching(variants, "backpack-" + bag)
    return {p["code"]: p for p in config["attachmentPoints"]}


def addon(point, slot, code, context):
    """An addon at a point, with the tools listed after its code: toolroll:knife-generic-copper,shears-copper"""
    code, _, tools = code.partition(":")
    it = item(code)
    attachment, tags = it["attachment"], point.get("tags", [])
    local = transform(attachment.get(context)) @ transform(it["attached"])
    for axis in point.get("mirror", []):
        flip = np.eye(4)
        flip["xyz".index(axis), "xyz".index(axis)] = -1
        local = flip @ local @ flip
    by_tag = attachment.get("attachedShapeByPointTag", {})
    s = item_shape(it, next((by_tag[t]["base"] for t in tags if t in by_tag), None))
    origin = np.array(attachment.get("origin") or (0.5, 0, 0.5)) * 16
    m = slot @ transform(point.get(context)) @ local @ move(-origin)
    out = quads(s, m)
    hangers = by_type(attachment, "hangerByPointTag", it["code"]) or {}
    out += [q for t in tags if t in hangers for q in quads(shape(hangers[t]["base"]), m)]

    if tools:
        at = slots(s, m)
        turn = transform(attachment.get("toolTransform"))
        for tag in tags:
            turn = turn @ transform(attachment.get("toolTransformByPointTag", {}).get(tag))
        for i, tool in enumerate(tools.split(",")):
            if f"tool_{i}" not in at:
                sys.exit(f"{code} holds {i} tools, no room for {tool}")
            out += addon({}, at[f"tool_{i}"] @ turn, tool, context)
    return out


def bag_quads(bag, addons, context, m=np.eye(4)):
    s = shape((f"{MOD}:" if bag == "frame" else "") + f"item/bag/backpack-{bag}" + ("-attached" if context == "worn" else ""))
    known, at, out = points(bag), slots(s, m), quads(s, m)
    for code, name in addons:
        if code not in known:
            sys.exit(f"The {bag} bag has no point {code}. It has: {', '.join(known)}")
        out += addon(known[code], at[code], name, context)
    return out


def worn_quads(bag, addons):
    player = shape("entity/humanoid/seraph-faceless")
    player["textures"] = {"seraph": "entity/humanoid/seraphskinparts/body/skin5"}
    torso = next(m for e, m, _ in walk(player["elements"], np.eye(4)) if e["name"] == "UpperTorso")
    return quads(player) + bag_quads(bag, addons, "worn", torso)


# ---- drawing ----

def draw(qs, view, size, background, smooth=2):
    """Draws quads through a matrix straight into pixels: x right, y down, larger z nearer."""
    view = scaling(smooth) @ view
    width = height = size * smooth
    image, depth = np.zeros((height, width, 4)), np.full((height, width), -np.inf)
    for corners, uvs, tex in qs:
        normal = np.cross(corners[1] - corners[0], corners[3] - corners[0])
        length = np.linalg.norm(normal)
        light = 0.62 + 0.38 * abs((normal / length if length > 1e-9 else np.array((0, 1, 0))) @ (0.35, 0.85, 0.4))
        p = corners @ view[:3, :3].T + view[:3, 3]
        for tri in ((0, 1, 2), (0, 2, 3)):
            a, b, c = p[list(tri)]
            area = (b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1])
            if abs(area) < 1e-6:
                continue
            x1, y1 = np.maximum(np.floor(np.minimum(np.minimum(a, b), c)[:2]).astype(int), 0)
            x2, y2 = np.minimum(np.ceil(np.maximum(np.maximum(a, b), c)[:2]).astype(int) + 1, (width, height))
            if x2 <= x1 or y2 <= y1:
                continue
            x, y = np.meshgrid(np.arange(x1, x2) + 0.5, np.arange(y1, y2) + 0.5)
            wb = ((x - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (y - a[1])) / area
            wc = ((b[0] - a[0]) * (y - a[1]) - (x - a[0]) * (b[1] - a[1])) / area
            wa = 1 - wb - wc
            z = wa * a[2] + wb * b[2] + wc * c[2]
            u, v = (wa * uvs[tri[0]][i] + wb * uvs[tri[1]][i] + wc * uvs[tri[2]][i] for i in (0, 1))
            h, w = tex.shape[:2]
            colour = tex[np.clip((v * h).astype(int), 0, h - 1), np.clip((u * w).astype(int), 0, w - 1)]
            area_z = depth[y1:y2, x1:x2]
            hit = (np.minimum(np.minimum(wa, wb), wc) >= -1e-4) & (colour[..., 3] > 40) & (z > area_z)
            area_z[hit] = z[hit]
            image[y1:y2, x1:x2][hit] = np.append(np.full(3, light), 1) * colour[hit] * (1, 1, 1, 0) + (0, 0, 0, 255)

    # Average premultiplied colours, so smoothed edges don't pick up the background.
    small = image.reshape(height // smooth, smooth, width // smooth, smooth, 4).mean((1, 3))
    alpha = small[..., 3:] / 255
    if background is None:
        small[..., :3] /= np.maximum(alpha, 1e-6)
    else:
        small[..., :3] += (1 - alpha) * background
        small[..., 3] = 255
    return Image.fromarray(np.clip(small.round(), 0, 255).astype(np.uint8), "RGBA")


def camera(qs, yaw, pitch, size, span=None):
    """Turns the model and fits it, or `span` units of it, into the picture."""
    turn = np.diag([1, -1, 1, 1.0]) @ rotation((pitch, 0, 0)) @ rotation((0, yaw, 0))
    p = np.concatenate([q[0] for q in qs]) @ turn[:3, :3].T
    low, high = p.min(0), p.max(0)
    zoom = size / (span or 1.08 * (high - low)[:2].max())
    middle = (low + high) / 2
    return move((size / 2, size / 2, 0)) @ scaling(zoom) @ move((-middle[0], -middle[1], 0)) @ turn


def icon_view(gui, size):
    """InventoryItemRenderer.RenderItemstackToGui, for an item in a 48 px slot."""
    k, px = size / 48, 25.6 * size / 48
    origin = xyz(gui, "origin", 0.5)
    return (move((size / 2 - 3, size / 2 - 1, 0)) @ move(origin * (1, 1, px) + xyz(gui, "translation") * k)
            @ scaling(px * gui.get("scale", 1)) @ rotation(xyz(gui, "rotation")) @ move(-origin) @ scaling(1 / 16))


# ---- command line ----

def pair(text):
    code, _, name = text.partition("=")
    return (code, name) if name else sys.exit(f"Write addons as point=item, not {text}")


def grid(pictures, columns):
    columns = min(columns, len(pictures))
    w, h = pictures[0].size
    out = Image.new("RGBA", (columns * w, -(-len(pictures) // columns) * h))
    for i, picture in enumerate(pictures):
        out.paste(picture, (i % columns * w, i // columns * h))
    return out


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("icon", "ground", "shape", "placed", "worn"))
    parser.add_argument("what", nargs="*", help="item codes; shape files; or a bag followed by point=item")
    parser.add_argument("-o", "--out", default="render.png")
    parser.add_argument("-s", "--size", type=int, default=480, help="pixels per picture")
    parser.add_argument("-t", "--transparent", action="store_true", help="no background")
    parser.add_argument("--background", default="788078", help="background colour, RRGGBB")
    parser.add_argument("--yaw", type=float, nargs="*", help="one picture per angle")
    parser.add_argument("--pitch", type=float, default=20)
    parser.add_argument("--columns", type=int, default=6)
    parser.add_argument("--overlay", action="append", default=[], metavar="ADDON",
                        help="project whose assets win over the mod's, e.g. ImmersiveBackpacksMeadow")
    args = parser.parse_args()
    if not GAME.is_dir():
        sys.exit("Set VINTAGE_STORY to the game folder.")
    roots[:0] = [REPO / name / "assets" for name in args.overlay]
    background = None if args.transparent else [int(args.background.lstrip("#")[i:i + 2], 16) for i in (0, 2, 4)]
    size = args.size

    if args.mode in ("placed", "worn"):
        bags = ("normal", "sturdy", "frame")
        if not args.what or args.what[0] not in bags:
            sys.exit(f"Name a bag first: {', '.join(bags)}")
        bag, addons = args.what[0], [pair(a) for a in args.what[1:]]
        models = [worn_quads(bag, addons) if args.mode == "worn" else bag_quads(bag, addons, "placed")]
    elif args.mode == "shape":
        models = [quads(load(path)) for path in args.what] or sys.exit("Name a shape file")
    else:
        codes = args.what or [code for code, _ in own_items() if not code.startswith("backpack")]
        items = [item(code) for code in codes]
        models = [quads(item_shape(it), scaling((it["ground"] or {}).get("scale", 1)) if args.mode == "ground"
                        else np.eye(4)) for it in items]

    if args.mode == "icon":
        no_icon = [code for code in codes if code not in dict(own_items())]
        if no_icon:
            sys.exit(f"Only the mod's own items have an icon here, not {', '.join(no_icon)}")
        jobs = [(m, icon_view(it["gui"], size)) for m, it in zip(models, items)]
    else:
        angles = args.yaw or ([-90, -135, -45] if args.mode == "worn" else [-30])
        jobs = [(m, camera(m, yaw, args.pitch, size, 18 if args.mode == "ground" else None)) for m in models for yaw in angles]

    grid([draw(q, view, size, background) for q, view in jobs], args.columns).save(args.out)
    print(f"Wrote {args.out}")


if __name__ == "__main__":
    main()
