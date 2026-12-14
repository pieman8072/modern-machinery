"""Generate the assets for Modern Machinery (shapes, textures, entity/item types, recipes, lang, modicon).

Usage: python3 tools/gen_assets.py <repo_root>   (re-run after editing; do not hand-edit the generated files)

Model coordinates in this file are in voxels (16 = one block), centred on the machine:
  x = along the machine, FRONT IS -X (the end the machine drives towards),
  y = up from the ground,
  z = across the machine (+z = the driver's right-hand side... see CLAUDE.md "Orientation").
The shape origin element sits at (8, 0, 8), the centre of the entity, like the vanilla raft.
"""
import json, math, os, random, struct, sys, zlib

ROOT = sys.argv[1]
MODID = "modernmachinery"
A = os.path.join(ROOT, "assets", MODID)


def w(path, obj):
    full = os.path.join(A, path)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "w", encoding="utf-8") as f:
        json.dump(obj, f, indent=2, ensure_ascii=False)
        f.write("\n")


# ---------------------------------------------------------------- textures
def png_bytes(pixels):
    h = len(pixels); wd = len(pixels[0])
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in pixels)

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", wd, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def png(path, pixels):
    full = os.path.join(A, "textures", path)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "wb") as f:
        f.write(png_bytes(pixels))


def clamp(v):
    return max(0, min(255, int(v)))


rng = random.Random(7)


def tex(fn, size=16):
    return [[fn(x, y) for x in range(size)] for y in range(size)]


def noisy(r, g, b, n=10, rim=0):
    def f(x, y):
        d = rng.randint(-n, n)
        e = rim if x in (0, 15) or y in (0, 15) else 0
        return (clamp(r + d + e), clamp(g + d + e), clamp(b + d * 0.6 + e), 255)
    return f


TEX = {
    # construction-machine yellow paint, slightly worn
    "paint": noisy(226, 170, 32, 9, -18),
    # dark painted steel (frame, undercarriage)
    "steel": noisy(58, 60, 64, 7, 10),
    # bare / polished steel (cylinders, bucket teeth)
    "chrome": lambda x, y: (clamp(185 + 40 * ((x + y) % 7 == 0) + rng.randint(-8, 8)),) * 3 + (255,),
    # rubber tread: dark with raised bars every 4 px
    "track": lambda x, y: (clamp((44 if y % 4 in (0, 1) else 24) + rng.randint(-4, 4)),) * 3 + (255,),
    # tyre side: black ring around a grey hub
    "tire": lambda x, y: ((clamp(120 + rng.randint(-6, 6)),) * 3 + (255,)
                          if (x - 7.5) ** 2 + (y - 7.5) ** 2 < 12 else (clamp(26 + rng.randint(-4, 4)),) * 3 + (255,)),
    # seat cushion
    "seat": noisy(70, 44, 30, 6),
    # black / yellow hazard stripes (counterweight, bumper)
    "hazard": lambda x, y: ((230, 175, 30, 255) if ((x + y) // 4) % 2 == 0 else (30, 30, 30, 255)),
    # soil heap in the truck bed
    "dirt": noisy(110, 78, 50, 16),
    # cab glass / lights
    "light": lambda x, y: (clamp(250 - 4 * abs(x - 8)), clamp(240 - 4 * abs(y - 8)), 170, 255),
}
for name, fn in TEX.items():
    png(f"entity/machine/{name}.png", tex(fn))

SHAPE_TEX = {k: f"{MODID}:entity/machine/{k}" for k in TEX}


# ---------------------------------------------------------------- shapes
def face_uv(wd, ht):
    return [0.0, 0.0, float(min(16, max(1, wd))), float(min(16, max(1, ht)))]


def box(name, x1, y1, z1, x2, y2, z2, t, faces=None, children=None, rot=None, **extra):
    """Element in machine coordinates (relative to the origin element)."""
    sx, sy, sz = x2 - x1, y2 - y1, z2 - z1
    dims = {"north": (sx, sy), "south": (sx, sy), "east": (sz, sy), "west": (sz, sy), "up": (sx, sz), "down": (sx, sz)}
    tf = faces or {}
    el = {
        "name": name,
        "from": [float(x1), float(y1), float(z1)],
        "to": [float(x2), float(y2), float(z2)],
        "faces": {f: {"texture": "#" + tf.get(f, t), "uv": face_uv(*d)} for f, d in dims.items()},
    }
    if rot:
        el.update(rot)
    el.update(extra)
    if children:
        el["children"] = children
    return el


def rel(children, ox, oy, oz):
    """Shift child elements so they are relative to a parent whose 'from' is (ox, oy, oz)."""
    out = []
    for c in children:
        c = json.loads(json.dumps(c))
        c["from"] = [c["from"][0] - ox, c["from"][1] - oy, c["from"][2] - oz]
        c["to"] = [c["to"][0] - ox, c["to"][1] - oy, c["to"][2] - oz]
        if "rotationOrigin" in c:
            r = c["rotationOrigin"]
            c["rotationOrigin"] = [r[0] - ox, r[1] - oy, r[2] - oz]
        out.append(c)
    return out


def ap(code, x, y, z, ry=0.0):
    return {"code": code, "posX": str(float(x)), "posY": str(float(y)), "posZ": str(float(z)),
            "rotationX": "0.0", "rotationY": str(float(ry)), "rotationZ": "0.0"}


def hitbox(name, x1, y1, z1, x2, y2, z2, ap_code):
    """Invisible element whose size is a clickable selection box (EntityBehaviorSelectionBoxes) for ap_code."""
    return {"name": name, "from": [float(x1), float(y1), float(z1)], "to": [float(x2), float(y2), float(z2)],
            "faces": {}, "attachmentpoints": [ap(ap_code, 0, 0, 0)]}


def shape(elements, aps, animations=None):
    root = {
        "name": "origin",
        "from": [8.0, 0.0, 8.0], "to": [8.0, 0.0, 8.0],
        "rotationOrigin": [8.0, 0.0, 8.0],
        "faces": {},
        "attachmentpoints": aps,
        "children": elements,
    }
    s = {"textureWidth": 16, "textureHeight": 16, "textureSizes": {}, "textures": dict(SHAPE_TEX), "elements": [root]}
    if animations:
        s["animations"] = animations
    return s


def cab_frame(prefix, x1, x2, y1, y2, z1, z2, t="paint"):
    """Open cab: floor, roof and four corner posts, so the driver stays visible."""
    p = 2
    return [
        box(prefix + "Floor", x1, y1, z1, x2, y1 + 1, z2, "steel"),
        box(prefix + "Roof", x1 - 1, y2 - 2, z1 - 1, x2 + 1, y2, z2 + 1, t),
        box(prefix + "PostFL", x1, y1, z1, x1 + p, y2 - 2, z1 + p, t),
        box(prefix + "PostFR", x1, y1, z2 - p, x1 + p, y2 - 2, z2, t),
        box(prefix + "PostBL", x2 - p, y1, z1, x2, y2 - 2, z1 + p, t),
        box(prefix + "PostBR", x2 - p, y1, z2 - p, x2, y2 - 2, z2, t),
    ]


# ---------------------------------------------------------------- vintage-style models (1.4.0)
# All machines share the look of the user's vintage bulldozer (art/vintage-bulldozer): its six textures and its kind of
# detail (crawler tracks with grousers and road wheels, louvred hoods with radiator grilles, roll-over frames with a
# canopy, wooden seats with levers, exhaust stacks with a flap, rust patches). Coordinates are machine voxels as above
# (front -x, up +y, side +z), centred on the machine. No glass in front of the driver: the glass texture isn't
# see-through, so it is only used for lamps.
# Textures: our own 32x32 pixel art (tools/vintage_textures.py) in textures/entity/vintage/. The user's original
# bulldozer textures stay in art/vintage-bulldozer/ (not shipped).
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vintage_textures  # noqa: E402
# Repainting / wood (1.6.0): every paint colour and wood is declared in the entity's client textures so it is in
# the entity atlas; EntityMachine.GetTextureSource maps "paint"/"wood" to the machine's own choice.
PAINT_COLORS = list(vintage_textures.PAINTS)
import amuse_textures  # noqa: E402
# Looks (1.7.0): "pixel" = our pixel art, "real" = the user's Amuse textures (entity/realistic/, keys real-*).
REAL_TEX = amuse_textures.write_textures(os.path.join(ROOT, "art", "amuse"),
                                         os.path.join(A, "textures", "entity", "realistic"))
WOOD_TYPES = ["oak", "acacia", "aged", "baldcypress", "birch", "ebony", "kapok", "larch", "maple", "pine",
              "purpleheart", "redwood", "walnut"]
VINTAGE_TEX = vintage_textures.write_textures(os.path.join(A, "textures", "entity", "vintage"))
VT = {t: f"{MODID}:entity/vintage/{t}" for t in VINTAGE_TEX}
VT["dirt"] = f"{MODID}:entity/machine/dirt"
VT["wood"] = "game:block/wood/planks/oak1"   # the game's own oak planks for seats and wooden parts (user's choice)


def vshape(elements, aps, animations=None):
    s = shape(elements, aps, animations)
    s["textures"] = dict(VT)
    return s


def rot45(name, cx, cy, size, z1, z2, t):
    """A square turned 45 degrees about the side axis: hubs, idlers, the round ends of tracks."""
    return box(name, cx - size / 2, cy - size / 2, z1, cx + size / 2, cy + size / 2, z2, t,
               rotationZ=45, rotationOrigin=[cx, cy, (z1 + z2) / 2])


def outer(z1, z2, out, depth=0.8):
    """z range of a thin plate on the outer face of a part spanning z1..z2 (out = -1 for the -z side, +1 for +z)."""
    return (z1 - depth, z1) if out < 0 else (z2, z2 + depth)


def crawler(p, x1, x2, z1, z2, h, out):
    """A crawler track: rubber belt with rounded ends, steel grousers, road wheels, idler, sprocket, guard, fender."""
    els = [box(p + "Belt", x1 + h / 2, 1, z1, x2 - h / 2, h - 1, z2, "rubber")]
    s = (h - 1.5) / 1.414
    els += [rot45(p + "FrontEnd", x1 + h / 2, h / 2, s, z1, z2, "rubber"),
            rot45(p + "RearEnd", x2 - h / 2, h / 2, s, z1, z2, "rubber")]
    n = max(3, int((x2 - x1 - h) / 5))
    for k in range(n):
        xs = x1 + h / 2 + 1 + k * (x2 - x1 - h - 2) / max(1, n - 1) - 0.8
        els.append(box(f"{p}GrouserTop{k}", xs, h - 1, z1, xs + 1.6, h - 0.2, z2, "steel"))
        els.append(box(f"{p}GrouserBot{k}", xs, 0.2, z1, xs + 1.6, 1, z2, "steel"))
    o1, o2 = outer(z1, z2, out)
    nw = max(3, int((x2 - x1 - 2 * h) / 7) + 1)
    for k in range(nw):
        xc = x1 + h + k * (x2 - x1 - 2 * h) / max(1, nw - 1)
        els.append(box(f"{p}RoadWheel{k}", xc - 2, 1.5, o1, xc + 2, 5.5, o2, "steel"))
    els += [rot45(p + "Idler", x1 + h / 2, h / 2, 3.6, o1, o2, "steel"),
            rot45(p + "Sprocket", x2 - h / 2, h / 2, 4.2, o1, o2, "steel"),
            box(p + "Guard", x1 + h / 2 + 2, h * 0.62, o1, x2 - h / 2 - 2, h * 0.62 + 1.4, o2, "rust"),
            box(p + "Fender", x1 + h / 2 - 1, h, z1 - 0.3, x2 - h / 2 + 1, h + 0.8, z2 + 0.3, "paint")]
    return els


def vtyre(p, cx, d, z1, z2, out):
    """A big tyre: two crossed rubber blocks (round-ish), a steel hub and a rusty hub cap on the outer face."""
    a = d * 0.6
    o1, o2 = outer(z1, z2, out, 0.6)
    return [box(p + "Tread", cx - d / 2, (d - a) / 2, z1, cx + d / 2, (d + a) / 2, z2, "rubber"),
            box(p + "Wall", cx - a / 2, 0, z1, cx + a / 2, d, z2, "rubber"),
            box(p + "Hub", cx - d * 0.22, d / 2 - d * 0.22, o1, cx + d * 0.22, d / 2 + d * 0.22, o2, "steel"),
            rot45(p + "Cap", cx, d / 2, d * 0.2, *outer(o1, o2, out, 0.4), "rust")]


def vhood(p, x1, x2, y1, y2, z1, z2, grille_side):
    """Engine hood: body, bevelled top edges, grille with bars on one end (-1 = -x end, +1 = +x end), side louvres,
    radiator cap and a rust patch."""
    els = [box(p + "Body", x1, y1, z1, x2, y2, z2, "paint"),
           box(p + "BevelL", x1, y2 - 1.2, z1, x2, y2 + 0.5, z1 + 1.6, "paint"),
           box(p + "BevelR", x1, y2 - 1.2, z2 - 1.6, x2, y2 + 0.5, z2, "paint")]
    gx1, gx2 = (x1 - 0.8, x1) if grille_side < 0 else (x2, x2 + 0.8)
    els.append(box(p + "Grille", gx1, y1 + 1, z1 + 2, gx2, y2 - 1.5, z2 - 2, "steel"))
    bx1, bx2 = (gx1 - 0.5, gx1) if grille_side < 0 else (gx2, gx2 + 0.5)
    for k in range(5):
        yb = y1 + 2 + k * (y2 - y1 - 4.5) / 4
        els.append(box(f"{p}GrilleBar{k}", bx1, yb, z1 + 2, bx2, yb + 0.9, z2 - 2, "steel"))
    lx1, lx2 = (x1 + 2, x1 + (x2 - x1) * 0.6) if grille_side < 0 else (x1 + (x2 - x1) * 0.4, x2 - 2)
    for k in range(3):
        yl = y1 + 2.5 + k * 2.4
        els.append(box(f"{p}LouvreL{k}", lx1, yl, z1 - 0.45, lx2, yl + 0.9, z1, "steel"))
        els.append(box(f"{p}LouvreR{k}", lx1, yl, z2, lx2, yl + 0.9, z2 + 0.45, "steel"))
    cx = x1 + 3 if grille_side < 0 else x2 - 3
    els += [box(p + "RadiatorCap", cx - 1.2, y2, (z1 + z2) / 2 - 1.2, cx + 1.2, y2 + 1.2, (z1 + z2) / 2 + 1.2, "steel"),
            box(p + "Rust", x1 + (x2 - x1) * 0.35, y2, z1 + 2.5, x1 + (x2 - x1) * 0.6, y2 + 0.15, z1 + 6.5, "rust")]
    return els


def rops(p, x1, x2, z1, z2, y1, y2, lamps=True):
    """Roll-over frame: four posts, front and rear beams, canopy roof, work lamps on the front corners."""
    q = 1.8
    els = [box(p + "PostFL", x1, y1, z1, x1 + q, y2, z1 + q, "paint"),
           box(p + "PostFR", x1, y1, z2 - q, x1 + q, y2, z2, "paint"),
           box(p + "PostRL", x2 - q, y1, z1, x2, y2, z1 + q, "paint"),
           box(p + "PostRR", x2 - q, y1, z2 - q, x2, y2, z2, "paint"),
           box(p + "BeamFront", x1, y2 - 1.8, z1, x1 + q, y2, z2, "paint"),
           box(p + "BeamRear", x2 - q, y2 - 1.8, z1, x2, y2, z2, "paint"),
           box(p + "Roof", x1 - 1.2, y2, z1 - 1.2, x2 + 1.2, y2 + 2.4, z2 + 1.2, "paint"),
           box(p + "RoofRust", x1 + 2, y2 + 2.4, z1 + 3, x1 + 7, y2 + 2.55, z1 + 8, "rust")]
    if lamps:
        els += [box(p + "LampL", x1 - 0.6, y2 + 2.4, z1 + 0.6, x1 + 2.4, y2 + 4.2, z1 + 3.6, "glass"),
                box(p + "LampR", x1 - 0.6, y2 + 2.4, z2 - 3.6, x1 + 2.4, y2 + 4.2, z2 - 0.6, "glass")]
    return els


def vseat(p, ax, ay, az, levers=True):
    """Seat whose cushion top is at the driver's attachment point (ax, ay, az); back towards +x; two levers in front."""
    by = ay - 5.7
    els = [box(p + "Base", ax - 3, by, az - 3.6, ax + 3, by + 3.6, az + 3.6, "steel"),
           box(p + "Cushion", ax - 3.6, by + 3.6, az - 5, ax + 3.6, ay, az + 5, "wood"),
           box(p + "Back", ax + 3, ay, az - 5, ax + 4.8, ay + 8.5, az + 5, "wood")]
    if levers:
        for side, dz in (("L", -3.2), ("R", 3.2)):
            lx = ax - 7
            els += [box(p + "Lever" + side, lx - 0.5, by, az + dz - 0.5, lx + 0.5, by + 10, az + dz + 0.5, "steel",
                        rotationZ=20, rotationOrigin=[lx, by, az + dz]),
                    box(p + "Knob" + side, lx - 0.8, by + 9.4, az + dz - 0.8, lx + 0.8, by + 11, az + dz + 0.8, "wood",
                        rotationZ=20, rotationOrigin=[lx, by, az + dz])]
    return els


def vexhaust(p, x, z, y1, y2):
    """Exhaust stack with lip and a rusty rain flap. Returns (elements, smoke point in blocks [forward, up, side])."""
    els = [box(p + "Stack", x - 1.2, y1, z - 1.2, x + 1.2, y2, z + 1.2, "steel"),
           box(p + "Lip", x - 1.5, y2, z - 1.5, x + 1.5, y2 + 0.9, z + 1.5, "steel"),
           box(p + "Flap", x - 1.5, y2 + 0.9, z - 1.5, x + 1.5, y2 + 1.2, z + 1.5, "rust",
               rotationZ=-18, rotationOrigin=[x + 1.5, y2 + 0.9, z])]
    return els, [round(-x / 16, 3), round((y2 + 1.5) / 16, 3), round(z / 16, 3)]


def precleaner(p, x, z, y):
    """Air pre-cleaner bowl on the hood."""
    return [box(p + "Bowl", x - 1.4, y, z - 1.4, x + 1.4, y + 4, z + 1.4, "steel"),
            box(p + "Cap", x - 1.8, y + 4, z - 1.8, x + 1.8, y + 4.8, z + 1.8, "rust")]


# --- Excavator: 3.25 blocks long on tracks, 2.5 wide; cab front-left, boom front-right. -----------------------------
EXC_DRIVER = (-8, 18.7, -10)
exc_exhaust, EXC_EXHAUST = vexhaust("Exhaust", 16, 12, 26, 36)
bucket_children = [
    box("BucketBack", -30, 1, 0.5, -28, 9, 11.5, "rust"),
    box("BucketSideL", -42, 0, -0.5, -28, 9, 0.5, "paint"),
    box("BucketSideR", -42, 0, 11.5, -28, 9, 12.5, "paint"),
    box("BucketLip", -43, 0, 0, -41, 2, 12, "steel"),
] + [box(f"Tooth{k}", -45, 0, 0.8 + k * 2.8, -43, 1.6, 2.4 + k * 2.8, "steel") for k in range(4)]
bucket = box("Bucket", -42, 0, 0, -28, 1.5, 12, "steel", children=rel(bucket_children, -42, 0, 0))
arm_children = [box("ArmCylinder", -27, 18, 4.5, -25.5, 32, 7.5, "steel"),
                box("ArmRust", -34.2, 20, 3, -34, 26, 8, "rust"),
                bucket]
arm = box("Arm", -34, 8, 2, -28, 32, 10, "paint", children=rel(arm_children, -34, 8, 2))
excavator_elems = (
    crawler("TrackL", -26, 26, -20, -10, 10, -1) + crawler("TrackR", -26, 26, 10, 20, 10, 1) + [
        box("Undercarriage", -18, 3, -10, 18, 9, 10, "steel"),
        box("Turntable", -12, 9, -12, 12, 12, 12, "steel"),
        box("TurntableRing", -13, 11, -13, 13, 12, 13, "rust"),
    ] + vhood("Engine", -2, 24, 12, 26, -18, 18, +1) + [
        box("Counterweight", 24.8, 12, -18, 30, 24, 18, "paint"),
        box("CounterweightRust", 30, 14, -12, 30.15, 20, -4, "rust"),
        box("Deck", -18, 12, -18, -2, 13, -2, "steel"),
        box("CabWall", -4, 13, -18, -2, 26, -2, "paint"),
        box("Dash", -18, 13, -17, -15, 20, -3, "paint"),
    ] + rops("Cab", -18, -2, -18, -2, 13, 38) + vseat("Seat", *EXC_DRIVER) + exc_exhaust
    + precleaner("Precleaner", 6, -10, 26) + [
        box("BoomFoot", -16, 12, 2, -2, 22, 10, "paint"),
        box("Boom", -30, 22, 2, -12, 30, 10, "paint"),
        box("BoomRust", -26, 30, 3, -20, 30.15, 8, "rust"),
        box("BoomCylinder", -24, 15, 4, -10, 18, 8, "steel"),
        box("BoomRod", -28, 15.5, 5, -24, 17.5, 7, "steel"),
        box("BoomPin", -32, 26, 1, -28, 30, 11, "steel"),
        arm,
        hitbox("EngineBox", -1, 12, -19, 31, 27, 19, "EngineAP"),
    ])
dig_anim = [{
    "name": "dig", "code": "dig", "quantityframes": 30, "onActivityStopped": "EaseOut", "onAnimationEnd": "Repeat",
    "keyframes": [
        {"frame": 0, "elements": {"Arm": {"offsetX": 0.0, "offsetY": 0.0}, "Bucket": {"offsetX": 0.0, "offsetY": 0.0}}},
        {"frame": 10, "elements": {"Arm": {"offsetX": -2.0, "offsetY": -7.0}, "Bucket": {"offsetX": -2.0, "offsetY": 0.0}}},
        {"frame": 20, "elements": {"Arm": {"offsetX": 3.0, "offsetY": -4.0}, "Bucket": {"offsetX": 2.0, "offsetY": 1.0}}},
    ],
}]
w("shapes/entity/excavator.json", vshape(excavator_elems, [ap("DriverAP", *EXC_DRIVER)], dig_anim))

# --- Dump truck: 4.5 blocks long, 2.1 wide; hood and cab at the front (-x), tipping bed at the back. ---------------
TRK_DRIVER = (-17, 19.7, -7)
trk_exhaust, TRK_EXHAUST = vexhaust("Exhaust", -14, 18.2, 20, 40)   # outside the cab, clear of the tipping bed
bed_hinge = (36, 14, 0)
bed_parts = [
    box("BedSideL", -10, 16, -17, 36, 30, -15, "paint"),
    box("BedSideR", -10, 16, 15, 36, 30, 17, "paint"),
    box("BedFront", -12, 14, -17, -10, 34, 17, "paint"),
    box("BedCanopy", -16, 32, -17, -10, 34, 17, "paint"),
    box("BedRail L", -10, 29, -17.6, 36, 30.6, -14.4, "steel"),
    box("BedRailR", -10, 29, 14.4, 36, 30.6, 17.6, "steel"),
    box("BedRustL", 10, 18, -17.15, 20, 24, -17, "rust"),
    box("BedRustR", -2, 20, 17, 6, 27, 17.15, "rust"),
    box("Load", -9, 16, -14, 35, 26, 14, "dirt"),
] + [box(f"BedRibL{k}", -4 + k * 12, 16, -17.8, -2.6 + k * 12, 29, -17, "steel") for k in range(4)] \
  + [box(f"BedRibR{k}", -4 + k * 12, 16, 17, -2.6 + k * 12, 29, 17.8, "steel") for k in range(4)]
bed_parts[4]["name"] = "BedRailL"
bed = box("Bed", -10, 14, -17, 36, 16, 17, "steel", children=rel(bed_parts, -10, 14, -17),
          rotationOrigin=[float(bed_hinge[0]), float(bed_hinge[1]), float(bed_hinge[2])])
truck_elems = ([
    box("Chassis", -34, 8, -10, 36, 13, 10, "steel"),
    box("ChassisRust", 0, 8, -10.15, 12, 12, -10, "rust"),
    box("Bumper", -39, 6, -15, -36, 11, 15, "steel"),
    box("BumperRust", -39.15, 7, 4, -39, 10, 11, "rust"),
] + vtyre("WheelFL", -24, 14, -17, -10, -1) + vtyre("WheelFR", -24, 14, 10, 17, 1)
  + vtyre("WheelRL1", 14, 14, -17, -10, -1) + vtyre("WheelRR1", 14, 14, 10, 17, 1)
  + vtyre("WheelRL2", 28, 14, -17, -10, -1) + vtyre("WheelRR2", 28, 14, 10, 17, 1)
  + vhood("Hood", -36, -24, 12, 24, -12, 12, -1) + [
    box("FenderFL", -32, 15, -17.5, -16, 16.5, -10, "paint"),
    box("FenderFR", -32, 15, 10, -16, 16.5, 17.5, "paint"),
    box("HeadlightL", -34, 16.5, -16, -31, 19.5, -13, "glass"),
    box("HeadlightR", -34, 16.5, 13, -31, 19.5, 16, "glass"),
    box("CabFloor", -24, 13, -15, -10, 14, 15, "steel"),
    box("CabBack", -12, 14, -15, -10, 36, 15, "paint"),
    box("DoorL", -24, 14, -15.5, -12, 24, -14.5, "paint"),
    box("DoorR", -24, 14, 14.5, -12, 24, 15.5, "paint"),
    box("DoorRust", -20, 16, -15.65, -16, 20, -15.5, "rust"),
    box("PostFL", -24, 24, -15, -22.2, 34, -13.2, "paint"),
    box("PostFR", -24, 24, 13.2, -22.2, 34, 15, "paint"),
    box("CabRoof", -25.2, 34, -16.2, -8.8, 36.4, 16.2, "paint"),
    box("Dash", -24, 14, -14, -22, 21, 14, "paint"),
    box("SteeringColumn", -23, 14, -7.5, -21.6, 23, -6.5, "steel", rotationZ=-25, rotationOrigin=[-22, 14, -7]),
    box("SteeringWheel", -24.5, 22, -10.5, -23.5, 23, -3.5, "wood", rotationZ=-25, rotationOrigin=[-22, 14, -7]),
    box("TipRam", -8, 13, -2, -2, 15, 2, "steel"),
] + vseat("Seat", *TRK_DRIVER, levers=False) + trk_exhaust + [
    bed,
    hitbox("HoodBox", -40, 6, -13, -24, 26, 13, "EngineAP"),
    hitbox("TailgateBox", 30, 12, -18, 38, 32, 18, "CargoAP"),
])
tip_anim = [{
    "name": "tip", "code": "tip", "quantityframes": 40, "onActivityStopped": "EaseOut", "onAnimationEnd": "Hold",
    "keyframes": [
        {"frame": 0, "elements": {"Bed": {"rotationZ": 0.0}}},
        {"frame": 25, "elements": {"Bed": {"rotationZ": -40.0}}},
        {"frame": 39, "elements": {"Bed": {"rotationZ": -40.0}}},
    ],
}]
w("shapes/entity/dumptruck.json", vshape(truck_elems, [ap("DriverAP", *TRK_DRIVER)], tip_anim))


# ---------------------------------------------------------------- more machines (1.2.0)
def tyre(name, cx, d, z1, z2):
    """A wheel of diameter d voxels centred at x = cx, standing on the ground, from z1 to z2."""
    return box(name, cx - d / 2, 0, z1, cx + d / 2, d, z2, "tire",
               faces={"up": "track", "down": "track", "west": "track", "east": "track"})


def tool_anim(code, element, frames, hold=True):
    """Simple keyframed animation moving one element; frames = [(frame, {prop: value}), ...]."""
    return {"name": code, "code": code, "quantityframes": frames[-1][0] + 1,
            "onActivityStopped": "EaseOut", "onAnimationEnd": "Hold" if hold else "Repeat",
            "keyframes": [{"frame": f, "elements": {element: props}} for f, props in frames]}


# Bulldozer: the user's detailed vintage bulldozer model (art/vintage-bulldozer, made as a 1-block shape with the
# blade facing north, -z), converted to a full-size machine: scaled by DOZ_SCALE about the block centre and turned a
# quarter turn so the blade faces the machine's front (-x). Mapping of model (x, y, z) to machine voxels:
#   mx = (z - 8) * S,  my = y * S,  mz = -(x - 8) * S
# Element rotations follow the turn: rotationX (about +x, which becomes -z) -> rotationZ = -angle, rotationZ (about +z,
# which becomes +x) -> rotationX = angle. Faces: north->west, south->east, east->north, west->south.
# The blade parts are grouped under a "Blade" element, raised by DOZ_BLADE_LIFT; "tooldown" lowers it to the ground.
DOZ_SRC = os.path.join(ROOT, "art", "vintage-bulldozer")
DOZ_SCALE = 3.0
DOZ_BLADE_LIFT = 4.0          # voxels the blade is raised when not working
DOZ_TEX = ["paint", "rust", "steel", "rubber", "wood", "glass"]
def doz_point(x, y, z):
    return ((z - 8) * DOZ_SCALE, y * DOZ_SCALE, -(x - 8) * DOZ_SCALE)


DOZ_FACE = {"north": "west", "south": "east", "east": "north", "west": "south", "up": "up", "down": "down"}


def doz_element(e, rel_to=(0.0, 0.0, 0.0)):
    p1, p2 = doz_point(*e["from"]), doz_point(*e["to"])
    lo = [min(p1[i], p2[i]) - rel_to[i] for i in range(3)]
    hi = [max(p1[i], p2[i]) - rel_to[i] for i in range(3)]
    out = {"name": e["name"], "from": [round(v, 4) for v in lo], "to": [round(v, 4) for v in hi],
           "faces": {DOZ_FACE[k]: v for k, v in e.get("faces", {}).items()}}
    if "rotationOrigin" in e:
        o = doz_point(*e["rotationOrigin"])
        out["rotationOrigin"] = [round(o[i] - rel_to[i], 4) for i in range(3)]
    if e.get("rotationX"):
        out["rotationZ"] = -e["rotationX"]
    if e.get("rotationZ"):
        out["rotationX"] = e["rotationZ"]
    if e.get("rotationY"):
        out["rotationY"] = e["rotationY"]
    return out


with open(os.path.join(DOZ_SRC, "bulldozer.json"), encoding="utf-8") as f:
    doz_src = json.load(f)
by_name = {e["name"]: e for e in doz_src["elements"]}
# everything that moves with the blade (the model calls some of them cutting_edge, spill_guard, lift_rod_*)
DOZ_BLADE_PARTS = ("blade_", "push_arm_", "cutting_edge", "spill_guard", "lift_rod_")
blade_names = [e["name"] for e in doz_src["elements"] if e["name"].startswith(DOZ_BLADE_PARTS)]
# The windscreen pane is left out: the glass texture isn't see-through and the pane sits right in front of the
# driver's eyes, so it would block the view forward. Its frame (ROPS posts and beams) stays.
DOZ_SKIP = ("windscreen",)
body = [doz_element(e) for e in doz_src["elements"] if e["name"] not in blade_names and e["name"] not in DOZ_SKIP]
# Blade group: an empty element at the blade's lowest front corner, raised; its parts are children relative to it.
blade_pts = [doz_point(*by_name[n][k]) for n in blade_names for k in ("from", "to")]
blade_at = (min(p[0] for p in blade_pts), min(p[1] for p in blade_pts) + DOZ_BLADE_LIFT, min(p[2] for p in blade_pts))
blade_group = {"name": "Blade", "from": list(blade_at), "to": list(blade_at), "faces": {},
               "children": [doz_element(by_name[n], rel_to=(blade_at[0], blade_at[1] - DOZ_BLADE_LIFT, blade_at[2]))
                            for n in blade_names]}
# (children are relative to the un-raised corner, so the whole group sits DOZ_BLADE_LIFT higher than modelled)


def doz_bbox(*names):
    pts = [doz_point(*by_name[n][k]) for n in names for k in ("from", "to")]
    return [min(p[i] for p in pts) for i in range(3)], [max(p[i] for p in pts) for i in range(3)]


seat_lo, seat_hi = doz_bbox("seat_cushion")
DOZ_DRIVER = ((seat_lo[0] + seat_hi[0]) / 2, seat_hi[1], (seat_lo[2] + seat_hi[2]) / 2)
hood_lo, hood_hi = doz_bbox("engine_hood", "hood_bevel_L", "hood_bevel_R", "grille")
ex_lo, ex_hi = doz_bbox("exhaust_lip")
# exhaust smoke point in blocks: forward = -x, up = y, side = +z
DOZ_EXHAUST = [round(-(ex_lo[0] + ex_hi[0]) / 2 / 16, 3), round(ex_hi[1] / 16, 3), round((ex_lo[2] + ex_hi[2]) / 2 / 16, 3)]
all_lo, all_hi = doz_bbox(*by_name.keys())
DOZ_SIZE = [(all_hi[i] - all_lo[i]) / 16 for i in range(3)]      # blocks: length, height, width
DOZ_FRONT = -all_lo[0] / 16                                        # blocks from the centre to the blade's front edge

doz_shape = shape(body + [blade_group, hitbox("EngineBox", hood_lo[0] - 1, hood_lo[1] - 1, hood_lo[2] - 1,
                                              hood_hi[0] + 1, hood_hi[1] + 1, hood_hi[2] + 1, "EngineAP")],
                  [ap("DriverAP", *DOZ_DRIVER)],
                  [tool_anim("tooldown", "Blade", [(0, {"offsetY": 0.0}), (10, {"offsetY": -DOZ_BLADE_LIFT}),
                                                   (19, {"offsetY": -DOZ_BLADE_LIFT})])])
doz_shape["textures"] = dict(VT)
w("shapes/entity/bulldozer.json", doz_shape)

# --- Front loader: 4.0 long on four big tyres, cab in the middle, engine at the back, arms and bucket in front. -----
LDR_DRIVER = (4, 21.7, 0)
ldr_exhaust, LDR_EXHAUST = vexhaust("Exhaust", 24, 6, 28, 38)
# Loader front: arms pivot on a tower in front of the cab (LDR_PIVOT) and slope down to the back of the bucket
# (LDR_BUCKET_PIN). Arms, cylinders and bucket are children of "LoaderArms", which the "scoop" animation swings up
# about the pivot (rotationZ < 0 lifts the -x end, the same convention as the truck's tipping bed).
LDR_PIVOT = (-8.5, 26.0)
LDR_BUCKET_PIN = (-35.0, 8.0)


def beam(name, p1, p2, half, z1, z2, t):
    """A bar from p1 to p2 (x, y in the side view), as a box along -x from p1 turned about p1."""
    dx, dy = p2[0] - p1[0], p2[1] - p1[1]
    length = math.hypot(dx, dy)
    # box runs from p1 towards -x; turning it by +a drops its far end (standard rotation, +x towards +y)
    a = -math.degrees(math.atan2(dy, -dx))
    return box(name, p1[0] - length, p1[1] - half, z1, p1[0], p1[1] + half, z2, t,
               rotationZ=round(a, 2), rotationOrigin=[p1[0], p1[1], (z1 + z2) / 2])


bucket_parts = [
    box("BucketBack", -36, 1.5, -19, -34, 16, 19, "rust"),
    box("BucketSpill", -38, 16, -19, -33, 17.5, 19, "steel"),
    box("BucketSideLowL", -46, 0, -19.6, -34, 6, -19, "paint"),
    box("BucketSideUpL", -41, 6, -19.6, -34, 14, -19, "paint"),
    box("BucketSideLowR", -46, 0, 19, -34, 6, 19.6, "paint"),
    box("BucketSideUpR", -41, 6, 19, -34, 14, 19.6, "paint"),
    box("BucketLip", -47, 0, -19, -45, 1.8, 19, "steel"),
    box("BucketPin", -37, 6.5, -11, -33, 9.5, 11, "steel"),
] + [box(f"Tooth{k}", -49, 0, -17 + k * 6, -47, 1.4, -15 + k * 6, "steel") for k in range(6)]
bucket_el = box("Bucket", -46, 0, -19, -34, 1.5, 19, "steel", children=rel(bucket_parts, -46, 0, -19))
mid = (LDR_PIVOT[0] + (LDR_BUCKET_PIN[0] - LDR_PIVOT[0]) * 0.45, LDR_PIVOT[1] + (LDR_BUCKET_PIN[1] - LDR_PIVOT[1]) * 0.45)
arm_parts = [
    beam("ArmL", LDR_PIVOT, LDR_BUCKET_PIN, 1.8, -10.4, -8, "paint"),
    beam("ArmR", LDR_PIVOT, LDR_BUCKET_PIN, 1.8, 8, 10.4, "paint"),
    box("ArmCrossTube", mid[0] - 1.5, mid[1] - 1.5, -8, mid[0] + 1.5, mid[1] + 1.5, 8, "steel"),
    beam("LiftCylL", (-9, 15), mid, 1.3, -11.6, -10.4, "steel"),
    beam("LiftCylR", (-9, 15), mid, 1.3, 10.4, 11.6, "steel"),
    beam("TiltRam", (-7.5, 31), (-35.5, 16.8), 1.2, -1.2, 1.2, "steel"),
    bucket_el,
]
loader_arms = {"name": "LoaderArms", "from": [LDR_PIVOT[0], LDR_PIVOT[1], 0.0], "to": [LDR_PIVOT[0], LDR_PIVOT[1], 0.0],
               "faces": {}, "rotationOrigin": [LDR_PIVOT[0], LDR_PIVOT[1], 0.0],
               "children": rel(arm_parts, LDR_PIVOT[0], LDR_PIVOT[1], 0.0)}
loader_elems = (
    vtyre("WheelFL", -14, 18, -19, -11, -1) + vtyre("WheelFR", -14, 18, 11, 19, 1)
    + vtyre("WheelRL", 20, 18, -19, -11, -1) + vtyre("WheelRR", 20, 18, 11, 19, 1) + [
        box("FrontFrame", -26, 8, -8, 2, 16, 8, "paint"),
        box("Pivot", 0, 9, -3, 4, 15, 3, "steel"),
        box("RearFrame", 2, 8, -11, 34, 16, 11, "paint"),
        box("FrameRust", 8, 9, -11.15, 16, 14, -11, "rust"),
        box("Tower", -11.5, 14, -11, -6.2, 28, 11, "paint"),
        box("TowerPin", -10, 24.5, -12, -7, 27.5, 12, "steel"),
        box("FenderFL", -22, 18, -20, -6, 19.5, -11, "paint"),
        box("FenderFR", -22, 18, 11, -6, 19.5, 20, "paint"),
        box("FenderRL", 12, 18, -20, 28, 19.5, -10, "paint"),
        box("FenderRR", 12, 18, 10, 28, 19.5, 20, "paint"),
    ] + vhood("Engine", 14, 34, 16, 28, -10, 10, +1) + [
        box("Counterweight", 34.8, 8, -12, 38, 18, 12, "steel"),
        box("CounterweightRust", 38, 10, -6, 38.15, 15, 3, "rust"),
        box("Deck", -6, 15, -11, 14, 16, 11, "steel"),
        box("Dash", -6, 16, -9, -3.5, 22, 9, "paint"),
    ] + rops("Cab", -6, 14, -11, 11, 16, 42) + vseat("Seat", *LDR_DRIVER) + ldr_exhaust
    + precleaner("Precleaner", 18, -5, 28) + [
        loader_arms,
        hitbox("EngineBox", 14, 16, -11, 39, 29, 11, "EngineAP"),
        hitbox("BucketBox", -49, 0, -20, -33, 18, 20, "CargoAP"),
    ])
w("shapes/entity/loader.json", vshape(loader_elems, [ap("DriverAP", *LDR_DRIVER)], [
    tool_anim("scoop", "LoaderArms", [(0, {"rotationZ": 0.0}), (8, {"rotationZ": 4.0}),
                                      (16, {"rotationZ": -22.0}), (24, {"rotationZ": 0.0})], hold=False),
]))

# --- Mobile crane: 5 long on three axles, cab front-left, turret and a lattice-braced boom over the front. ---------
CRN_DRIVER = (-27, 19.7, -8)
crn_exhaust, CRN_EXHAUST = vexhaust("Exhaust", 14, -8, 30, 40)
boom = [
    box("Boom1", -26, 34, -4, 6, 40, 4, "paint"),
    box("Boom2", -46, 40, -3, -20, 46, 3, "paint"),
    box("Boom3", -62, 46, -3, -40, 51, 3, "paint"),
    box("BoomRust", -40, 46, -3.15, -32, 45, -3, "rust"),
    box("BoomTip", -66, 44, -2, -60, 52, 2, "steel"),
    box("Sheave", -66, 46, -1, -62, 50, 1, "rust"),
    box("Cable", -64, 20, -0.5, -63, 44, 0.5, "steel"),
    box("HookBlock", -66, 17, -2, -61, 21, 2, "steel"),
    box("Hook", -64.5, 13, -0.8, -62.5, 17, 0.8, "rust"),
] + [box(f"Brace{k}", -22 - k * 10, 38 + k * 3, -4.6, -12 - k * 10, 39 + k * 3, -4, "steel",
         rotationZ=-35, rotationOrigin=[-17 - k * 10, 38.5 + k * 3, -4.3]) for k in range(4)] \
  + [box(f"BraceR{k}", -22 - k * 10, 38 + k * 3, 4, -12 - k * 10, 39 + k * 3, 4.6, "steel",
         rotationZ=-35, rotationOrigin=[-17 - k * 10, 38.5 + k * 3, 4.3]) for k in range(4)]
crane_elems = (
    vtyre("Wheel1L", -28, 14, -18, -11, -1) + vtyre("Wheel1R", -28, 14, 11, 18, 1)
    + vtyre("Wheel2L", 12, 14, -18, -11, -1) + vtyre("Wheel2R", 12, 14, 11, 18, 1)
    + vtyre("Wheel3L", 28, 14, -18, -11, -1) + vtyre("Wheel3R", 28, 14, 11, 18, 1) + [
        box("Chassis", -40, 8, -14, 40, 14, 14, "paint"),
        box("ChassisRust", -10, 9, -14.15, 0, 13, -14, "rust"),
        box("Bumper", -43, 6, -15, -40, 12, 15, "steel"),
        box("Outrigger", 34, 2, -22, 38, 6, 22, "steel"),
        box("OutriggerPadL", 33, 0, -24, 39, 2, -20, "rust"),
        box("OutriggerPadR", 33, 0, 20, 39, 2, 24, "rust"),
        box("CabFloor", -38, 14, -15, -20, 15, -1, "steel"),
        box("CabBack", -22, 15, -15, -20, 38, -1, "paint"),
        box("CabSide", -38, 15, -15.5, -22, 24, -14.5, "paint"),
        box("Dash", -38, 15, -14, -35.5, 22, -2, "paint"),
        box("HeadlightL", -43, 13, -14, -41, 16, -10, "glass"),
        box("HeadlightR", -43, 13, 10, -41, 16, 14, "glass"),
    ] + rops("Cab", -38, -20, -15, -1, 15, 40, lamps=False) + vseat("Seat", *CRN_DRIVER) + [
        box("Turret", -8, 14, -10, 22, 30, 12, "paint"),
        box("TurretRust", 4, 30, -6, 12, 30.15, 2, "rust"),
    ] + [box(f"TurretLouvre{k}", 2, 18 + k * 3, 12, 18, 19 + k * 3, 12.5, "steel") for k in range(3)] + [
        box("TurretRing", -4, 30, -6, 12, 34, 6, "steel"),
        box("Counterweight", 22, 14, -11, 30, 30, 13, "steel"),
        box("CounterweightRust", 30, 18, -6, 30.15, 26, 4, "rust"),
        box("BoomRam", -14, 24, -2, -2, 34, 2, "steel"),
    ] + crn_exhaust + boom + [
        hitbox("EngineBox", -1, 13, -11, 31, 31, 14, "EngineAP"),
    ])
w("shapes/entity/crane.json", vshape(crane_elems, [ap("DriverAP", *CRN_DRIVER)]))

# --- Tractor: big back tyres, small front tyres, narrow hood in front, plough behind (+x). -------------------------
TRC_DRIVER = (7, 19.2, 0)
trc_exhaust, TRC_EXHAUST = vexhaust("Exhaust", -10, -4, 24, 38)
plough_parts = [box("PloughBeam", 30, 6, -16, 34, 9, 16, "rust")] + \
               [box(f"Share{k}", 34, 0, -14 + k * 12, 39, 4, -10 + k * 12, "steel") for k in range(3)] + \
               [box(f"Shank{k}", 33, 2, -13 + k * 12, 35, 7, -11 + k * 12, "steel") for k in range(3)]
tractor_elems = (
    vtyre("WheelFL", -16, 12, -14, -9, -1) + vtyre("WheelFR", -16, 12, 9, 14, 1)
    + vtyre("WheelRL", 10, 22, -17, -10, -1) + vtyre("WheelRR", 10, 22, 10, 17, 1) + [
        box("Chassis", -26, 6, -7, 24, 12, 7, "steel"),
        box("FrontAxle", -18, 4, -9, -14, 8, 9, "steel"),
    ] + vhood("Hood", -29, -2, 12, 24, -7, 7, -1) + [
        box("HeadlightL", -27, 18, -8.5, -24, 21, -7, "glass"),
        box("HeadlightR", -27, 18, 7, -24, 21, 8.5, "glass"),
        box("FenderL", 0, 22, -18, 20, 23.5, -9, "paint"),
        box("FenderR", 0, 22, 9, 20, 23.5, 18, "paint"),
        box("FenderRust", 6, 23.5, -16, 12, 23.65, -12, "rust"),
        box("Platform", -2, 12, -9, 18, 13.5, 9, "steel"),
        box("SteeringColumn", -2.5, 13.5, -0.7, -1.1, 23, 0.7, "steel", rotationZ=-25, rotationOrigin=[-1.8, 13.5, 0]),
        box("SteeringWheel", -4, 22, -3.5, -3, 23, 3.5, "wood", rotationZ=-25, rotationOrigin=[-1.8, 13.5, 0]),
    ] + rops("Cab", -2, 18, -10, 10, 13.5, 42) + vseat("Seat", *TRC_DRIVER, levers=False) + trc_exhaust
    + precleaner("Precleaner", -18, 4, 24) + [
        box("Hitch", 24, 8, -3, 32, 12, 3, "steel"),
        box("Plough", 30, 4, -16, 38, 6, 16, "paint", children=rel(plough_parts, 30, 4, -16)),
        hitbox("EngineBox", -30, 10, -8, -1, 26, 8, "EngineAP"),
    ])
w("shapes/entity/tractor.json", vshape(tractor_elems, [ap("DriverAP", *TRC_DRIVER)], [
    tool_anim("tooldown", "Plough", [(0, {"offsetY": 0.0}), (10, {"offsetY": -5.0}), (19, {"offsetY": -5.0})]),
]))


# Component item shapes (simple, centred on a 16-voxel block)
def item_shape(elems):
    return {"textureWidth": 16, "textureHeight": 16, "textureSizes": {}, "textures": dict(SHAPE_TEX), "elements": elems}


w("shapes/item/engine.json", item_shape([
    box("Block", 3, 0, 4, 13, 8, 12, "steel"),
    box("Head", 4, 8, 5, 12, 11, 11, "paint"),
    box("Pipe", 11, 8, 6, 12, 14, 8, "chrome"),
    box("Pulley", 1, 2, 6, 3, 6, 10, "chrome"),
]))
w("shapes/item/hydraulicram.json", item_shape([
    box("Barrel", 2, 0, 6, 10, 3, 9, "paint"),
    box("Rod", 10, 0.5, 6.5, 15, 2.5, 8.5, "chrome"),
]))
w("shapes/item/track.json", item_shape([
    box("Belt", 1, 0, 4, 15, 4, 12, "track", faces={"west": "steel", "east": "steel"}),
]))
w("shapes/item/wheel.json", item_shape([
    box("Tyre", 2, 0, 5, 14, 3, 11, "track", faces={"up": "tire", "down": "tire"}),
]))


# ---------------------------------------------------------------- entities
MOUNT_ANIMS = {"idle": "sitflooridle", "ready": "sitflooridle", "forwards": "sitflooridle", "backwards": "sitflooridle"}


def entity(code, attrs, hitbox_size, boxes, eye, anims, selboxes):
    beh_common = [{"code": "repulseagents"}, {"code": "passivephysicsmultibox"}, {"code": "selectionboxes"}]
    return {
        "code": code,
        "class": f"{MODID}.Machine",
        "tags": ["inanimate", "vehicle"],
        "weight": 4000,
        "attributes": {
            **attrs,
            "shouldSwivelFromMotion": False,
            "speedMultiplier": 1,
            "swimmingOffsetY": 0.2,
            "requiresPaddlingTool": False,
            "rightClickPickup": False,
            "mountAnimations": MOUNT_ANIMS,
        },
        "hitboxSize": hitbox_size,
        "behaviorConfigs": {
            "passivephysicsmultibox": {"collisionBoxes": boxes, "groundDragFactor": 1, "airDragFallingFactor": 0.5,
                                       "gravityFactor": 1.0},
            "selectionboxes": {"selectionBoxes": selboxes},
            "creaturecarrier": {"seats": [{"apName": "DriverAP", "controllable": True, "bodyYawLimit": None,
                                           "eyeHeight": eye}]},
        },
        "client": {
            "size": 1,
            "renderer": "Shape",
            "shape": {"base": f"{MODID}:entity/{code}"},
            "textures": {**{f"paint-{c}": {"base": f"{MODID}:entity/vintage/paint-{c}"} for c in PAINT_COLORS},
                         **{f"wood-{w}": {"base": f"game:block/wood/planks/{w}1"} for w in WOOD_TYPES},
                         **{f"real-{t}": {"base": f"{MODID}:entity/realistic/{t}"} for t in REAL_TEX}},
            "animations": anims,
            "behaviors": beh_common[:] + [{"code": "interpolateposition"}, {"code": "creaturecarrier"}],
        },
        "server": {"behaviors": beh_common[:] + [{"code": "creaturecarrier"}]},
        "sounds": {},
    }


# Collision boxes are in world axes at yaw 0, where the machine faces +z (see CLAUDE.md "Orientation").
EXCAVATOR = {
    "machineType": "excavator",
    "work": "dig",
    "maxSpeed": 0.045,          # blocks per 1/60 s: about 2.7 blocks per second
    "reverseFactor": 0.6,
    "turnSpeed": 0.032,         # radians per frame-step: about 1 radian per second
    "turnInPlace": True,        # tracks: spins on the spot
    "cargoSlots": 0,
    "canDig": True,
    "digReachMin": 2.2, "digReachMax": 3.4,  # blocks in front of the centre that the bucket reaches
    "maxBlocksPerDig": 6,
    "digDepth": 3,             # layers below the ground the bucket reaches
    "actionCooldownMs": 900,
    "fuelCapacity": 1800, "idleFuelPerSecond": 0.15, "moveFuelPerSecond": 1.0, "fuelPerAction": 3,
    "stepProbe": 2.0,
    "exhaust": EXC_EXHAUST,   # forward, up, side (blocks) of the exhaust pipe, from the model
}
DUMPTRUCK = {
    "machineType": "dumptruck",
    "work": "dump",
    "acceptsLoads": True,       # excavators, bulldozers and loaders unload into it
    "maxSpeed": 0.10,           # about 6 blocks per second
    "reverseFactor": 0.4,
    "turnSpeed": 0.04,
    "turnInPlace": False,       # wheels: steers only while rolling
    "cargoSlots": 24,
    "canDig": False,
    "dumpDistance": 3.0,
    "actionCooldownMs": 2500,
    "fuelCapacity": 2400, "idleFuelPerSecond": 0.1, "moveFuelPerSecond": 0.8, "fuelPerAction": 1,
    "stepProbe": 2.6,
    "exhaust": TRK_EXHAUST,
}
w("entities/excavator.json", entity(
    "excavator", EXCAVATOR, {"x": 3.0, "y": 2.4, "z": 3.0},
    [{"x1": -1.25, "y1": 0, "z1": 0, "x2": 1.25, "y2": 1.6, "z2": 1.65},
     {"x1": -1.25, "y1": 0, "z1": -1.8, "x2": 1.25, "y2": 1.6, "z2": 0}],
    1.15, [{"code": "dig", "animation": "dig", "animationSpeed": 1.5, "easeInSpeed": 6, "easeOutSpeed": 6}],
    ["EngineAP"]))
w("entities/dumptruck.json", entity(
    "dumptruck", DUMPTRUCK, {"x": 3.0, "y": 2.2, "z": 3.0},
    [{"x1": -1.05, "y1": 0, "z1": 0, "x2": 1.05, "y2": 1.5, "z2": 2.3},
     {"x1": -1.05, "y1": 0, "z1": -2.3, "x2": 1.05, "y2": 1.5, "z2": 0}],
    1.1, [{"code": "tip", "animation": "tip", "animationSpeed": 1, "easeInSpeed": 3, "easeOutSpeed": 2}],
    ["EngineAP", "CargoAP"]))


def boxes(half_w, half_l, h):
    """Two collision boxes (front and back half) at yaw 0, where the machine faces +z."""
    return [{"x1": -half_w, "y1": 0, "z1": 0, "x2": half_w, "y2": h, "z2": half_l},
            {"x1": -half_w, "y1": 0, "z1": -half_l, "x2": half_w, "y2": h, "z2": 0}]


TOOLDOWN = [{"code": "tooldown", "animation": "tooldown", "animationSpeed": 1, "easeInSpeed": 4, "easeOutSpeed": 3}]
BULLDOZER = {
    "machineType": "bulldozer", "work": "blade",
    "maxSpeed": 0.04, "reverseFactor": 0.7, "turnSpeed": 0.03, "turnInPlace": True,
    "cargoSlots": 0,
    # blocks: where the blade cuts, just ahead of the model's blade; as wide as the blade
    "bladeReachMin": round(DOZ_FRONT + 0.2, 2), "bladeReachMax": round(DOZ_FRONT + 0.8, 2),
    "bladeHalfWidth": round(DOZ_SIZE[2] / 2 - 0.1, 2),
    "maxBlocksPerCut": 5, "workIntervalMs": 400,
    "actionCooldownMs": 500,
    "fuelCapacity": 2000, "idleFuelPerSecond": 0.15, "moveFuelPerSecond": 1.2, "fuelPerAction": 1,
    "stepProbe": round(DOZ_FRONT + 0.4, 2), "exhaust": DOZ_EXHAUST,
}
LOADER = {
    "machineType": "loader", "work": "loader",
    "maxSpeed": 0.08, "reverseFactor": 0.6, "turnSpeed": 0.04, "turnInPlace": False,
    "cargoSlots": 6,            # the bucket
    "digReachMin": 2.2, "digReachMax": 3.0, "maxBlocksPerDig": 6, "unloadRange": 6,
    "actionCooldownMs": 900,
    "fuelCapacity": 2000, "idleFuelPerSecond": 0.12, "moveFuelPerSecond": 0.9, "fuelPerAction": 2,
    "stepProbe": 2.4, "exhaust": LDR_EXHAUST,
}
CRANE = {
    "machineType": "crane", "work": "crane",
    "maxSpeed": 0.06, "reverseFactor": 0.5, "turnSpeed": 0.03, "turnInPlace": False,
    "cargoSlots": 0, "craneRange": 14,
    "actionCooldownMs": 700,
    "fuelCapacity": 2400, "idleFuelPerSecond": 0.12, "moveFuelPerSecond": 0.9, "fuelPerAction": 2,
    "stepProbe": 2.8, "exhaust": CRN_EXHAUST,
}
TRACTOR = {
    "machineType": "tractor", "work": "plough",
    "maxSpeed": 0.09, "reverseFactor": 0.5, "turnSpeed": 0.045, "turnInPlace": False,
    "cargoSlots": 0,
    "ploughReachMin": 1.9, "ploughReachMax": 2.5, "ploughHalfWidth": 1.0, "workIntervalMs": 300,
    "harvestReachMin": 1.8, "harvestReachMax": 3.0,
    "actionCooldownMs": 700,
    "fuelCapacity": 1600, "idleFuelPerSecond": 0.08, "moveFuelPerSecond": 0.6, "fuelPerAction": 1,
    "stepProbe": 1.9, "exhaust": TRC_EXHAUST,
}
w("entities/bulldozer.json", entity("bulldozer", BULLDOZER,
                                     {"x": round(max(DOZ_SIZE[0], DOZ_SIZE[2]), 2), "y": round(DOZ_SIZE[1], 2),
                                      "z": round(max(DOZ_SIZE[0], DOZ_SIZE[2]), 2)},
                                     boxes(round(DOZ_SIZE[2] / 2 - 0.05, 2), round(DOZ_SIZE[0] / 2 - 0.05, 2), 2.0),
                                     1.2, TOOLDOWN, ["EngineAP"]))
w("entities/loader.json", entity("loader", LOADER, {"x": 3.0, "y": 2.6, "z": 3.0},
                                  boxes(1.2, 2.0, 1.7), 1.2,
                                  [{"code": "scoop", "animation": "scoop", "animationSpeed": 1.4, "easeInSpeed": 6, "easeOutSpeed": 6}],
                                  ["EngineAP", "CargoAP"]))
w("entities/crane.json", entity("crane", CRANE, {"x": 3.0, "y": 2.6, "z": 3.0},
                                 boxes(1.1, 2.5, 1.9), 1.2, [], ["EngineAP"]))
w("entities/tractor.json", entity("tractor", TRACTOR, {"x": 2.4, "y": 2.5, "z": 2.4},
                                   boxes(1.05, 1.7, 1.5), 1.25, TOOLDOWN, ["EngineAP"]))


# ---------------------------------------------------------------- items
def transforms(scale_gui, scale_ground, scale_hand, gui_shift=(0, 0)):
    return {
        # Inventory icons are drawn upside down without the z half-turn (vanilla boat.json does the same).
        "guiTransform": {"rotate": False, "translation": {"x": gui_shift[0], "y": gui_shift[1], "z": 0},
                         "rotation": {"x": -32, "y": -35, "z": -180}, "origin": {"x": 0.5, "y": 0.0, "z": 0.5},
                         "scale": scale_gui},
        "groundTransform": {"translation": {"x": 0, "y": 0, "z": 0}, "rotation": {"x": 0, "y": 0, "z": 0},
                            "origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": scale_ground},
        "tpHandTransform": {"translation": {"x": -0.9, "y": -0.3, "z": -0.6}, "rotation": {"x": 0, "y": 0, "z": 0},
                            "origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": scale_hand},
        "fpHandTransform": {"translation": {"x": 0, "y": 0.1, "z": 0}, "rotation": {"x": 10, "y": -60, "z": 0},
                            "origin": {"x": 0.5, "y": 0.3, "z": 0.5}, "scale": scale_hand * 2},
    }


def machine_item(code):
    return {
        "code": code,
        "class": f"{MODID}.MachineItem",
        "maxstacksize": 1,
        "attributes": {
            "entityCode": f"{MODID}:{code}",
            "handbook": {"extraSections": [{"title": f"{MODID}:handbook-{code}-title", "text": f"{MODID}:handbook-{code}-text"}]},
        },
        "shape": {"base": f"{MODID}:entity/{code}"},
        "creativeinventory": {"general": ["*"], "modernmachinery": ["*"]},
        **transforms(0.5, 0.9, 0.2, (3, 6)),
    }


def part_item(code):
    return {
        "code": code,
        "maxstacksize": 8,
        "shape": {"base": f"{MODID}:item/{code}"},
        "creativeinventory": {"general": ["*"], "modernmachinery": ["*"]},
        **transforms(1.6, 1.6, 0.6, (0, 2)),
    }


w("itemtypes/excavator.json", machine_item("excavator"))
w("itemtypes/dumptruck.json", machine_item("dumptruck"))
for m in ("bulldozer", "loader", "crane", "tractor"):
    w(f"itemtypes/{m}.json", machine_item(m))
for p in ("engine", "hydraulicram", "track", "wheel"):
    w(f"itemtypes/{p}.json", part_item(p))


# ---------------------------------------------------------------- recipes (late game: steel)
def grid(pattern, ingredients, output, qty=1):
    return {"ingredientPattern": ",".join(pattern), "ingredients": ingredients, "width": len(pattern[0]),
            "height": len(pattern), "output": {"type": "item", "code": output, "quantity": qty}}


def item(code, q=1):
    return {"type": "item", "code": code, "quantity": q}


STEEL_PLATE = item("game:metalplate-steel")
STEEL_INGOT = item("game:ingot-steel")
IRON_PLATE = item("game:metalplate-iron")
GEAR = item("game:gear-rusty")
CHAIN = item("game:metalchain-iron")
LEATHER = item("game:leather-normal-plain")
w("recipes/grid/machinery.json", [
    grid(["PIP", "GIG", "PCP"], {"P": STEEL_PLATE, "I": STEEL_INGOT, "G": GEAR, "C": CHAIN}, f"{MODID}:engine"),
    grid(["I", "L", "I"], {"I": STEEL_INGOT, "L": LEATHER}, f"{MODID}:hydraulicram", 2),
    grid(["CCC", "PGP", "CCC"], {"C": CHAIN, "P": IRON_PLATE, "G": GEAR}, f"{MODID}:track"),
    grid([" L ", "LPL", " L "], {"L": LEATHER, "P": IRON_PLATE}, f"{MODID}:wheel", 2),
    grid(["HPH", "PEP", "TPT"], {"H": item(f"{MODID}:hydraulicram"), "P": STEEL_PLATE, "E": item(f"{MODID}:engine"),
                                 "T": item(f"{MODID}:track")}, f"{MODID}:excavator"),
    grid(["PPP", "HEP", "WWW"], {"P": STEEL_PLATE, "H": item(f"{MODID}:hydraulicram"), "E": item(f"{MODID}:engine"),
                                 "W": item(f"{MODID}:wheel")}, f"{MODID}:dumptruck"),
    grid(["PPP", "HEH", "TPT"], {"H": item(f"{MODID}:hydraulicram"), "P": STEEL_PLATE, "E": item(f"{MODID}:engine"),
                                 "T": item(f"{MODID}:track")}, f"{MODID}:bulldozer"),
    grid(["HPH", "PEP", "WPW"], {"H": item(f"{MODID}:hydraulicram"), "P": STEEL_PLATE, "E": item(f"{MODID}:engine"),
                                 "W": item(f"{MODID}:wheel")}, f"{MODID}:loader"),
    grid(["CI ", "HEP", "WWW"], {"C": CHAIN, "I": STEEL_INGOT, "H": item(f"{MODID}:hydraulicram"),
                                 "E": item(f"{MODID}:engine"), "P": STEEL_PLATE, "W": item(f"{MODID}:wheel")}, f"{MODID}:crane"),
    grid([" E ", "WPW"], {"E": item(f"{MODID}:engine"), "P": IRON_PLATE, "W": item(f"{MODID}:wheel")}, f"{MODID}:tractor"),
])


# ---------------------------------------------------------------- lang
CONTROLS = ("Right-click to climb in, sneak to climb out. W and S drive, A and D steer. "
            "Right-click the engine (the hood, or the engine house at the back of the excavator) to open the "
            "engine bay: coal, charcoal or coke put in its fuel slot is fed into the tank as it empties. You can also "
            "refuel by right-clicking the machine with fuel in your hand. "
            "Sneak + right-click with an empty hand picks the machine up again (the fuel stays in it). "
            "Right-click it with a bucket or jug of dye to repaint it (uses 1 litre), or with 2 planks to change "
            "the wood of the seat and wooden parts. The Look button in the engine bay switches between the pixel-art "
            "and the realistic textures.")
LANG = {
    # creative inventory tab (the game looks tab names up as game:tabname-<tab code>)
    "game:tabname-modernmachinery": "Modern Machinery",
    "item-excavator": "Excavator",
    "item-dumptruck": "Dump truck",
    "item-engine": "Diesel engine",
    "item-hydraulicram": "Hydraulic ram",
    "item-track": "Crawler track",
    "item-wheel": "Heavy wheel",
    "item-creature-excavator": "Excavator",
    "item-creature-dumptruck": "Dump truck",
    "itemdesc-excavator": "A tracked digger. Right-click the ground to set it down.",
    "itemdesc-dumptruck": "A tipper truck for hauling dirt, sand and gravel. Right-click the ground to set it down.",
    "itemdesc-engine": "The heart of every machine.",
    "itemdesc-hydraulicram": "Pushes the boom, the arm and the tipping bed.",
    "itemdesc-track": "A steel-linked crawler track.",
    "itemdesc-wheel": "A big wheel with a leather tyre.",
    "handbook-excavator-title": "Driving the excavator",
    "handbook-excavator-text": (CONTROLS + "\n\nPress Jump to dig with the bucket. Each scoop takes up to 6 blocks of soil, gravel, "
                                "sand, clay, snow or plants from the two blocks in front of the machine: first anything sticking up "
                                "above the ground, then one layer deeper with every press, down to 3 blocks below the ground. "
                                "Hold Sprint (Ctrl) while pressing Jump to only level the ground, without digging holes. "
                                "(Sneak climbs out, so it can't be used for digging.)\n\nThe dirt goes straight into the nearest dump truck within 8 blocks. "
                                "With no truck nearby it is dropped in front of the bucket. Every scoop uses a little fuel, and "
                                "the excavator never digs inside land claims you can't build in."),
    "handbook-dumptruck-title": "Driving the dump truck",
    "handbook-dumptruck-text": (CONTROLS + "\n\nThe bed holds 24 stacks. Park it next to a working excavator and it fills "
                                "itself. Right-click the back of the truck to open the bed and take things out or put them in, "
                                "or hold Ctrl and right-click the truck with a stack to throw it in quickly.\n\n"
                                "Stop the truck and press Jump to tip the bed: everything in it is dumped behind the truck."),
    "item-bulldozer": "Bulldozer",
    "item-loader": "Front loader",
    "item-crane": "Mobile crane",
    "item-tractor": "Tractor",
    "item-creature-bulldozer": "Bulldozer",
    "item-creature-loader": "Front loader",
    "item-creature-crane": "Mobile crane",
    "item-creature-tractor": "Tractor",
    "itemdesc-bulldozer": "A tracked dozer with a big blade for levelling ground. Right-click the ground to set it down.",
    "itemdesc-loader": "A wheeled loader that scoops up loose dirt and dropped items. Right-click the ground to set it down.",
    "itemdesc-crane": "A truck crane that lifts whole blocks and sets them down up to 14 blocks away. Right-click the ground to set it down.",
    "itemdesc-tractor": "A farm tractor that ploughs soil into farmland and harvests ripe crops. Right-click the ground to set it down.",
    "handbook-bulldozer-title": "Driving the bulldozer",
    "handbook-bulldozer-text": (CONTROLS + "\n\nPress Jump to lower or raise the blade. With the blade down, driving forwards "
                                "scrapes away soil, gravel, sand, snow and plants in front of the blade, at ground level and one "
                                "block up, so hills are flattened as you push through them. Hold Sprint (Ctrl) while driving with "
                                "the blade down to cut one layer below the ground instead.\n\nThe dirt goes into the nearest "
                                "dump truck within 8 blocks, or is dropped in front of the blade. Every cut uses a little fuel."),
    "handbook-loader-title": "Driving the front loader",
    "handbook-loader-text": (CONTROLS + "\n\nPress Jump to scoop: the bucket picks up dropped items and up to 6 blocks of "
                             "soil, gravel, sand, snow or plants in front of it, at ground level and one block up. The bucket "
                             "holds 6 stacks; right-click the bucket to see what's in it.\n\nHold Sprint (Ctrl) and press Jump "
                             "to empty the bucket into the nearest dump truck within 6 blocks of the bucket, or onto the ground "
                             "if there's no truck. Pressing Jump with nothing to scoop empties it too."),
    "handbook-crane-title": "Driving the mobile crane",
    "handbook-crane-text": (CONTROLS + "\n\nLook at a block and press Jump to lift it onto the hook. Look at where you want "
                            "it and press Jump again to set it down (on the side of the block you're looking at). The crane "
                            "reaches 14 blocks and moves the block exactly as it was. It can't lift liquids, bedrock or blocks "
                            "that hold things (chests, barrels, doors and the like), and never works in land claims you can't "
                            "build in."),
    "handbook-tractor-title": "Driving the tractor",
    "handbook-tractor-text": (CONTROLS + "\n\nPress Jump to lower or raise the plough. With the plough down, driving tills "
                              "a strip three blocks wide behind the tractor: soil becomes farmland, just like with a hoe, and "
                              "tall grass on top is cleared. Hold Sprint (Ctrl) and press Jump to harvest the ripe crops in front "
                              "of the tractor; the harvest goes into a dump truck within 8 blocks, or onto the ground."),
    "info-blade-down": "Blade: lowered",
    "info-blade-up": "Blade: raised (Jump to lower)",
    "info-plough-down": "Plough: lowered",
    "info-plough-up": "Plough: raised (Jump to lower)",
    "info-hook": "On the hook: {0}",
    "info-hook-empty": "Hook: empty",
    "info-bucket": "Bucket: {0} / {1} stacks ({2} items)",
    "nothingtoharvest": "No ripe crops in front of the tractor.",
    "nothingtoscoop": "Nothing the bucket can scoop here.",
    "bucketfull": "The bucket is full. Sprint + Jump empties it.",
    "bucketempty": "The bucket is empty.",
    "cranenotarget": "Look at a block within 14 blocks.",
    "cranecantlift": "The crane can't lift that block.",
    "cranecantplace": "There's no room to set the block down there.",
    "info-fuel": "Fuel: {0} / {1} s",
    "info-cargo": "Load: {0} / {1} stacks ({2} items)",
    "info-nodriver": "Empty. Right-click to climb in.",
    "heldinfo-fuel": "Fuel in the tank: {0} s",
    "nofuel": "Out of fuel. Right-click the machine with coal, charcoal or coke.",
    "tankfull": "The tank is full.",
    "refuelled": "Refuelled: {0} / {1} s",
    "notfuel": "That doesn't burn hot enough to run an engine. Use coal, charcoal or coke.",
    "nothingtodig": "Nothing the bucket can dig here.",
    "stoptotip": "Stop the truck before tipping the bed.",
    "bedempty": "The bed is empty.",
    "bedfull": "The bed is full.",
    "cantpickup": "Empty the machine and get everyone out before picking it up.",
    "loaded": "Loaded {0} into the truck.",
    "help-mount": "Climb in",
    "help-refuel": "Refuel",
    "help-load": "Throw the stack in the bed",
    "help-pickup": "Pick the machine up",
    "help-openengine": "Open the engine",
    "help-opencargo": "Open the bed",
    "dlg-engine-title": "Engine",
    "dlg-fuelslot": "Fuel: coal, charcoal or coke",
    "dlg-tank": "Tank: {0} / {1} s",
    "dlg-cargo-title": "Load",
    "repainted": "Repainted {0}.",
    "alreadypainted": "It's already painted {0}.",
    "needdye": "You need at least 1 litre of dye to repaint a machine.",
    "rewooded": "The wooden parts are now {0}.",
    "alreadywood": "The wooden parts are already {0}.",
    "needplanks": "You need 2 planks to redo the wooden parts.",
    "info-looks": "Paint: {0}, wood: {1}, look: {2}",
    "heldinfo-looks": "Paint: {0}, wood: {1}, look: {2}",
    "help-repaint": "Repaint",
    "help-rewood": "Change the wood",
    "dlg-look": "Look: {0}",
    "dlg-changelook": "Change look",
    "look-pixel": "pixel art",
    "look-real": "realistic",
    **{f"paint-{c}": {"gray": "grey", "woad": "woad blue"}.get(c, c) for c in PAINT_COLORS},
    **{f"wood-{w}": {"baldcypress": "bald cypress"}.get(w, w) for w in WOOD_TYPES},
}
w("lang/en.json", LANG)


# ---------------------------------------------------------------- mod icon (64x64): a yellow excavator on blue
def icon(x, y):
    sky = (60, 110, 170, 255)
    if y > 52:
        return (90, 64, 40, 255)                       # ground
    if 40 <= y <= 52 and 8 <= x <= 44:
        return (32, 32, 32, 255) if (x + y) % 4 else (60, 60, 60, 255)   # tracks
    if 24 <= y < 40 and 14 <= x <= 40:
        return (226, 170, 32, 255)                     # body
    if 14 <= y < 24 and 14 <= x <= 26:
        return (226, 170, 32, 255) if x in (14, 15, 25, 26) or y < 16 else (150, 200, 230, 255)   # cab
    if 18 <= y <= 24 and 36 <= x <= 52 and abs((y - 18) - (52 - x) * 0.35) < 3.5:
        return (226, 170, 32, 255)                     # boom
    if 18 <= y <= 44 and 50 <= x <= 54:
        return (226, 170, 32, 255)                     # arm
    if 42 <= y <= 50 and 48 <= x <= 60:
        return (58, 60, 64, 255)                       # bucket
    return sky


with open(os.path.join(ROOT, "modicon.png"), "wb") as f:
    f.write(png_bytes([[icon(x, y) for x in range(64)] for y in range(64)]))

print("Assets written to", A)
