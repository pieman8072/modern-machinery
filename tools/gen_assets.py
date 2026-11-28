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
        "creativeinventory": {"general": ["*"], "items": ["*"]},
        **transforms(0.5, 0.9, 0.2, (3, 6)),
    }


def part_item(code):
    return {
        "code": code,
        "maxstacksize": 8,
        "shape": {"base": f"{MODID}:item/{code}"},
        "creativeinventory": {"general": ["*"], "items": ["*"]},
        **transforms(1.6, 1.6, 0.6, (0, 2)),
    }


w("itemtypes/excavator.json", machine_item("excavator"))
w("itemtypes/dumptruck.json", machine_item("dumptruck"))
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
])


# ---------------------------------------------------------------- lang
CONTROLS = ("Right-click to climb in, sneak to climb out. W and S drive, A and D steer. "
            "Right-click the engine (the hood of the truck, the engine house at the back of the excavator) to open the "
            "engine bay: coal, charcoal or coke put in its fuel slot is fed into the tank as it empties. You can also "
            "refuel by right-clicking the machine with fuel in your hand. "
            "Sneak + right-click with an empty hand picks the machine up again (the fuel stays in it).")
LANG = {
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
