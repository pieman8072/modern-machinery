"""Generate the assets for Modern Machinery (shapes, textures, entity/item types, recipes, lang, modicon).

Usage: python3 tools/gen_assets.py <repo_root>   (re-run after editing; do not hand-edit the generated files)

Model coordinates in this file are in voxels (16 = one block), centred on the machine:
  x = along the machine, FRONT IS -X (the end the machine drives towards),
  y = up from the ground,
  z = across the machine (+z = the driver's right-hand side... see CLAUDE.md "Orientation").
The shape origin element sits at (8, 0, 8), the centre of the entity, like the vanilla raft.
"""
import json, os, random, struct, sys, zlib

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


# Excavator: 3.25 blocks long (tracks), 2.5 wide; cab front-left, boom front-right.
EXC_DRIVER = (-6, 15, -10)
arm_from = (-34, 8, 2)
bucket = box("Bucket", -42, 0, 0, -28, 9, 12, "steel", faces={"west": "chrome"}, children=rel([
    box("Teeth", -44, 0, 1, -42, 2, 11, "chrome"),
], -42, 0, 0))
arm = box("Arm", -34, 8, 2, -28, 32, 10, "paint", children=rel([bucket], *arm_from))
excavator_elems = [
    box("TrackL", -26, 0, -20, 26, 10, -10, "track", faces={"west": "steel", "east": "steel"}),
    box("TrackR", -26, 0, 10, 26, 10, 20, "track", faces={"west": "steel", "east": "steel"}),
    box("Undercarriage", -18, 3, -10, 18, 9, 10, "steel"),
    box("Turntable", -12, 9, -12, 12, 12, 12, "steel"),
    box("EngineHouse", -2, 12, -18, 24, 26, 18, "paint"),
    box("Counterweight", 24, 12, -18, 29, 24, 18, "hazard"),
    box("Exhaust", 18, 26, 12, 20, 34, 14, "steel"),
    box("CabWall", -4, 13, -18, -2, 26, -2, "steel"),
    *cab_frame("Cab", -18, -2, 12, 38, -18, -2),
    box("Seat", -9, 13, -14, -3, 15, -6, "seat"),
    box("SeatBack", -3, 15, -14, -1, 22, -6, "seat"),
    box("Lever", -12, 13, -9, -11, 20, -8, "chrome"),
    box("BoomFoot", -16, 12, 2, -2, 22, 10, "paint"),
    box("Boom", -30, 22, 2, -12, 30, 10, "paint"),
    box("Cylinder", -24, 16, 4, -10, 19, 8, "chrome"),
    box("LightL", -19, 30, -16, -18, 33, -12, "light"),
    arm,
    hitbox("EngineBox", -1, 12, -19, 30, 27, 19, "EngineAP"),   # right-click the engine house: engine bay
]
dig_anim = [{
    "name": "dig", "code": "dig", "quantityframes": 30, "onActivityStopped": "EaseOut", "onAnimationEnd": "Repeat",
    "keyframes": [
        {"frame": 0, "elements": {"Arm": {"offsetX": 0.0, "offsetY": 0.0}, "Bucket": {"offsetX": 0.0, "offsetY": 0.0}}},
        {"frame": 10, "elements": {"Arm": {"offsetX": -2.0, "offsetY": -7.0}, "Bucket": {"offsetX": -2.0, "offsetY": 0.0}}},
        {"frame": 20, "elements": {"Arm": {"offsetX": 3.0, "offsetY": -4.0}, "Bucket": {"offsetX": 2.0, "offsetY": 1.0}}},
    ],
}]
w("shapes/entity/excavator.json", shape(excavator_elems, [ap("DriverAP", *EXC_DRIVER)], dig_anim))

# Dump truck: 4.5 blocks long, 2.1 wide; cab at the front (-x), tipping bed at the back.
TRK_DRIVER = (-20, 14, -7)


def wheel(name, cx, side):
    z1, z2 = (-17, -10) if side < 0 else (10, 17)
    return box(name, cx - 7, 0, z1, cx + 7, 14, z2, "tire", faces={"up": "track", "down": "track", "west": "track", "east": "track"})


bed_hinge = (36, 14, 0)
bed_parts = [
    None,  # the floor is the Bed element itself
    box("BedSideL", -10, 16, -17, 36, 30, -15, "paint"),
    box("BedSideR", -10, 16, 15, 36, 30, 17, "paint"),
    box("BedFront", -12, 14, -17, -10, 34, 17, "paint"),
    box("BedCanopy", -16, 32, -17, -10, 34, 17, "paint"),
    box("Load", -9, 16, -14, 35, 26, 14, "dirt"),
]
# The Bed element itself is the floor; its children (walls, load heap) are relative to its 'from'.
# rotationOrigin is in the parent's space, like from/to: the rear-bottom edge of the bed is the hinge.
bed = box("Bed", -10, 14, -17, 36, 16, 17, "paint", children=rel(bed_parts[1:], -10, 14, -17),
          rotationOrigin=[float(bed_hinge[0]), float(bed_hinge[1]), float(bed_hinge[2])])
truck_elems = [
    box("Chassis", -34, 8, -10, 36, 13, 10, "steel"),
    wheel("WheelFL", -24, -1), wheel("WheelFR", -24, 1),
    wheel("WheelRL1", 14, -1), wheel("WheelRR1", 14, 1),
    wheel("WheelRL2", 28, -1), wheel("WheelRR2", 28, 1),
    box("Bumper", -38, 6, -15, -36, 11, 15, "hazard"),
    box("Hood", -36, 13, -14, -26, 24, 14, "paint", faces={"west": "steel"}),
    box("HeadlightL", -37, 18, -12, -36, 21, -8, "light"),
    box("HeadlightR", -37, 18, 8, -36, 21, 12, "light"),
    box("Dash", -26, 13, -14, -24, 20, 14, "steel"),
    *cab_frame("Cab", -26, -12, 13, 36, -15, 15),
    box("CabBack", -14, 14, -15, -12, 34, 15, "paint"),
    box("Seat", -22, 14, -12, -16, 16, -2, "seat"),
    box("SeatBack", -16, 16, -12, -14, 22, -2, "seat"),
    box("Exhaust", -12, 24, 13, -10, 40, 15, "steel"),
    box("TipRam", -8, 13, -2, -2, 15, 2, "chrome"),
    bed,
    hitbox("HoodBox", -39, 6, -15, -26, 25, 15, "EngineAP"),     # right-click the hood: engine bay
    hitbox("TailgateBox", 30, 12, -18, 38, 32, 18, "CargoAP"),   # right-click the back: the bed
]
tip_anim = [{
    "name": "tip", "code": "tip", "quantityframes": 40, "onActivityStopped": "EaseOut", "onAnimationEnd": "Hold",
    "keyframes": [
        {"frame": 0, "elements": {"Bed": {"rotationZ": 0.0}}},
        {"frame": 25, "elements": {"Bed": {"rotationZ": -40.0}}},
        {"frame": 39, "elements": {"Bed": {"rotationZ": -40.0}}},
    ],
}]
w("shapes/entity/dumptruck.json", shape(truck_elems, [ap("DriverAP", *TRK_DRIVER)], tip_anim))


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
for t in DOZ_TEX:
    os.makedirs(os.path.join(A, "textures", "entity", "vintagebulldozer"), exist_ok=True)
    with open(os.path.join(DOZ_SRC, t + ".png"), "rb") as fsrc, \
            open(os.path.join(A, "textures", "entity", "vintagebulldozer", t + ".png"), "wb") as fdst:
        fdst.write(fsrc.read())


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
body = [doz_element(e) for e in doz_src["elements"] if e["name"] not in blade_names]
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
doz_shape["textures"] = {t: f"{MODID}:entity/vintagebulldozer/{t}" for t in DOZ_TEX}
w("shapes/entity/bulldozer.json", doz_shape)

# Front loader: 4.0 long on four big wheels, cab in the middle, arms and bucket at the front.
LDR_DRIVER = (4, 16, 0)
bucket_parts = [box("BucketLip", -46, 2, -18, -44, 4, 18, "chrome"), box("BucketBack", -38, 2, -18, -36, 16, 18, "steel")]
loader_elems = [
    tyre("WheelFL", -14, 18, -19, -11), tyre("WheelFR", -14, 18, 11, 19),
    tyre("WheelRL", 20, 18, -19, -11), tyre("WheelRR", 20, 18, 11, 19),
    box("FrontFrame", -26, 8, -10, 2, 16, 10, "paint"),
    box("RearFrame", 2, 8, -11, 34, 18, 11, "paint"),
    box("EngineHood", 14, 18, -10, 34, 28, 10, "paint", faces={"east": "steel"}),
    box("Counterweight", 34, 8, -12, 38, 20, 12, "hazard"),
    box("Exhaust", 24, 28, 6, 26, 38, 8, "steel"),
    *cab_frame("Cab", -6, 14, 16, 42, -11, 11),
    box("Seat", 1, 17, -5, 7, 19, 5, "seat"),
    box("SeatBack", 7, 19, -5, 9, 26, 5, "seat"),
    box("ArmL", -40, 12, -16, -20, 17, -12, "paint"),
    box("ArmR", -40, 12, 12, -20, 17, 16, "paint"),
    box("LiftRam", -30, 16, -3, -12, 19, 3, "chrome"),
    box("Bucket", -44, 0, -19, -36, 3, 19, "steel", children=rel(bucket_parts, -44, 0, -19)),
    hitbox("EngineBox", 14, 16, -11, 39, 29, 11, "EngineAP"),
    hitbox("BucketBox", -47, 0, -20, -35, 17, 20, "CargoAP"),
]
w("shapes/entity/loader.json", shape(loader_elems, [ap("DriverAP", *LDR_DRIVER)], [
    tool_anim("scoop", "Bucket", [(0, {"offsetY": 0.0}), (8, {"offsetY": 2.0, "offsetX": -2.0}),
                                  (16, {"offsetY": 8.0, "offsetX": 1.0}), (24, {"offsetY": 0.0})], hold=False),
]))

# Mobile crane: 5 long on three axles, cab front-left, turret and a long boom pointing up over the front.
CRN_DRIVER = (-26, 16, -8)
boom = [
    box("Boom1", -26, 34, -4, 6, 40, 4, "paint"),
    box("Boom2", -46, 40, -3, -20, 46, 3, "paint"),
    box("Boom3", -62, 46, -3, -40, 51, 3, "paint"),
    box("BoomTip", -66, 44, -2, -60, 52, 2, "steel"),
    box("Cable", -64, 20, -0.5, -63, 44, 0.5, "steel"),
    box("Hook", -66, 14, -2, -61, 20, 2, "hazard"),
]
crane_elems = [
    tyre("Wheel1L", -28, 14, -18, -11), tyre("Wheel1R", -28, 14, 11, 18),
    tyre("Wheel2L", 12, 14, -18, -11), tyre("Wheel2R", 12, 14, 11, 18),
    tyre("Wheel3L", 28, 14, -18, -11), tyre("Wheel3R", 28, 14, 11, 18),
    box("Chassis", -40, 8, -14, 40, 14, 14, "paint"),
    box("Bumper", -42, 6, -15, -40, 12, 15, "hazard"),
    box("Outrigger", 34, 2, -22, 38, 6, 22, "steel"),
    *cab_frame("Cab", -38, -20, 14, 40, -15, -1),
    box("Seat", -30, 15, -12, -24, 17, -4, "seat"),
    box("SeatBack", -24, 17, -12, -22, 24, -4, "seat"),
    box("Turret", -8, 14, -10, 22, 30, 12, "paint", faces={"north": "hazard"}),
    box("TurretRing", -4, 30, -6, 12, 34, 6, "steel"),
    box("Counterweight", 22, 14, -11, 30, 30, 13, "steel"),
    box("BoomRam", -14, 24, -2, -2, 34, 2, "chrome"),
    *boom,
    hitbox("EngineBox", -1, 13, -11, 31, 31, 14, "EngineAP"),
]
w("shapes/entity/crane.json", shape(crane_elems, [ap("DriverAP", *CRN_DRIVER)]))

# Tractor: big back wheels, small front wheels, hood in front, plough behind (+x). "tooldown" lowers the plough.
TRC_DRIVER = (6, 18, 0)
plough_parts = [box("Share1", 38, 0, -14, 42, 4, -10, "chrome"), box("Share2", 38, 0, -2, 42, 4, 2, "chrome"),
                box("Share3", 38, 0, 10, 42, 4, 14, "chrome")]
tractor_elems = [
    tyre("WheelFL", -16, 12, -14, -9), tyre("WheelFR", -16, 12, 9, 14),
    tyre("WheelRL", 10, 22, -17, -10), tyre("WheelRR", 10, 22, 10, 17),
    box("Chassis", -26, 6, -7, 24, 12, 7, "steel"),
    box("Hood", -28, 12, -7, -2, 24, 7, "paint", faces={"west": "steel"}),
    box("HeadlightL", -29, 18, -6, -28, 21, -3, "light"),
    box("HeadlightR", -29, 18, 3, -28, 21, 6, "light"),
    box("Exhaust", -10, 24, -5, -8, 36, -3, "steel"),
    box("Fender L", 0, 22, -18, 20, 24, -9, "paint"),
    box("FenderR", 0, 22, 9, 20, 24, 18, "paint"),
    *cab_frame("Cab", -2, 18, 12, 42, -10, 10),
    box("Seat", 3, 15, -5, 9, 17, 5, "seat"),
    box("SeatBack", 9, 17, -5, 11, 24, 5, "seat"),
    box("Hitch", 24, 8, -3, 32, 12, 3, "steel"),
    box("Plough", 30, 4, -16, 38, 8, 16, "paint", children=rel(plough_parts, 30, 4, -16)),
    hitbox("EngineBox", -30, 10, -8, -1, 26, 8, "EngineAP"),
]
# the "Fender L" typo would break nothing, but keep names tidy
tractor_elems[9]["name"] = "FenderL"
w("shapes/entity/tractor.json", shape(tractor_elems, [ap("DriverAP", *TRC_DRIVER)], [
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
    "exhaust": [-1.2, 2.15, 0.8],   # forward, up, side (blocks) of the exhaust pipe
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
    "exhaust": [0.7, 2.55, 0.9],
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
    "stepProbe": 2.4, "exhaust": [-1.55, 2.4, 0.45],
}
CRANE = {
    "machineType": "crane", "work": "crane",
    "maxSpeed": 0.06, "reverseFactor": 0.5, "turnSpeed": 0.03, "turnInPlace": False,
    "cargoSlots": 0, "craneRange": 14,
    "actionCooldownMs": 700,
    "fuelCapacity": 2400, "idleFuelPerSecond": 0.12, "moveFuelPerSecond": 0.9, "fuelPerAction": 2,
    "stepProbe": 2.8, "exhaust": [1.4, 2.5, -0.5],
}
TRACTOR = {
    "machineType": "tractor", "work": "plough",
    "maxSpeed": 0.09, "reverseFactor": 0.5, "turnSpeed": 0.045, "turnInPlace": False,
    "cargoSlots": 0,
    "ploughReachMin": 1.9, "ploughReachMax": 2.5, "ploughHalfWidth": 1.0, "workIntervalMs": 300,
    "harvestReachMin": 1.8, "harvestReachMax": 3.0,
    "actionCooldownMs": 700,
    "fuelCapacity": 1600, "idleFuelPerSecond": 0.08, "moveFuelPerSecond": 0.6, "fuelPerAction": 1,
    "stepProbe": 1.9, "exhaust": [0.55, 2.25, -0.25],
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
            "Sneak + right-click with an empty hand picks the machine up again (the fuel stays in it).")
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
