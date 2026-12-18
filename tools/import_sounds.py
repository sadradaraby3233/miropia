"""Import sounds from a flat sound library into client/sounds, renamed to our layout.

Usage:  python tools/import_sounds.py <source folder> [--dry]

The source is a flat folder of files like dirtstep3.ogg / bonebreak2.ogg. Each
entry below maps a source stem (digits stripped) to a logical name in our tree.
Variants are renumbered 1..n so the resolver's <base><digits> rule finds them.
Nothing is generated; every file is a copy. A file that already exists is never
overwritten -- the sounds the author placed by hand win over the mine.
"""
import os, re, shutil, sys

SURFACES = ["grass", "gravel", "hardwood", "sand", "mud", "snow", "stone", "wood",
            "metal", "marble", "water", "shallow", "leaves", "plank", "linoleum",
            "clay", "ice", "puddle", "rocks", "soil", "lawn", "shortgrass", "swamp",
            "marsh", "wetconcrete", "glass", "plastic", "deck", "tree", "cloth",
            "chair", "fence", "large_rock", "thickforrest", "spring", "deepsand",
            "unstableplank", "weed", "flint", "diamond", "bleacher", "cement",
            "concrete", "dirt", "carpet"]

# (source stem, destination logical name).  A destination ending in "/" means
# tiles-style numbering: files land as <n>.ogg inside that folder.
PICKS = [
    # the body
    ("bonebreak", "player/bonebreak"), ("bonepain", "player/hurt"), ("pain", "player/pain"),
    ("hithead", "player/hithead"), ("bonefix", "player/mend"), ("boneheal_start", "player/mendstart"),
    ("bodymove", "player/bodymove"), ("deathtrans", "player/blackout"), ("land", "player/land"),
    ("drag", "player/drag"), ("dragstart", "player/dragstart"), ("dragstop", "player/dragstop"),
    ("eatapple", "player/eat"), ("eatmeat", "player/eatmeat"), ("drink", "player/drink"),
    ("vomit", "player/vomit"), ("snore", "player/snore"), ("sleepstart", "player/sleep"),
    # the bike
    ("bikecrash", "vehicles/bike/crash2"), ("bikestuck", "vehicles/bike/stuck"),
    ("bikechangetile", "vehicles/bike/changetile"), ("drawbike", "vehicles/bike/draw2"),
    # No per-surface tire loops: bikemove is the sound of the wheels turning
    # whatever is underneath, and changetile announces crossing onto new
    # ground. And no getbike here -- picking a bike up is items/get/bike, the
    # same as picking anything else up.
    # doors and things that open
    ("door", "doors/door"), ("heavydoor", "doors/heavy"), ("interiordoor", "doors/interior"),
    ("openbox", "items/openbox"), ("closewoodbox", "items/closebox"), ("openbag", "items/openbag"),
    # picking up and taking out
    ("get", "items/get"), ("draw", "items/draw"),
    ("getdirt", "items/get/dirt"), ("drawdirt", "items/draw/dirt"),
    ("getstone", "items/get/stone"), ("drawstone", "items/draw/stone"),
    ("getbox", "items/get/box"), ("drawbox", "items/draw/box"),
    ("getbag", "items/get/sack"), ("drawbag", "items/draw/sack"),
    ("getskillet", "items/get/pan"), ("drawskillet", "items/draw/pan"),
    ("getcup", "items/get/mug"), ("drawcup", "items/draw/mug"),
    ("getpaper", "items/get/book"), ("drawpaper", "items/draw/book"),
    ("getbike", "items/get/bike"), ("drawbike", "items/draw/bike"),
    # cooking and fire
    ("fry", "cooking/fry"), ("boiling", "cooking/boil"),
    # No "smoke" here. The library's smoke.ogg is somebody drawing on a cigar,
    # not food catching, and it was imported once on the strength of its name.
    # Food about to burn plays fire/burn, which is a burning sound.
    ("fill_skillet", "cooking/fill"), ("firestart", "fire/start"), ("fireout", "fire/out"),
    ("fireburn", "fire/burn"), ("firelow", "fire/low"), ("firesettle", "fire/settle"),
    # "fire" is the steady burning loop; "fireburn" is what putting fuel on
    # one sounds like, which is a different thing with a confusingly close name.
    ("fire", "fire/loop"),
    # interface
    ("air", "ui/air"), ("notify", "ui/notify"), ("warn", "ui/warn"), ("noitem", "ui/noitem"),
    ("purchased", "ui/purchased"), ("received", "ui/received"), ("timecheck", "ui/timecheck"),
    ("newmotd", "ui/newmotd"), ("online", "ui/online"), ("clipcopy", "ui/clipcopy"),
    ("welcome", "ui/welcome"), ("pingstart", "ui/pingstart"), ("pingstop", "ui/pingstop"),
    ("moved", "ui/moved"), ("onposition", "ui/onposition"), ("item", "ui/item"),
    ("lookon", "ui/lookon"), ("lookoff", "ui/lookoff"), ("messages", "ui/messages"),
    ("speakertest", "ui/speakertest"), ("write", "ui/write"), ("space", "ui/space"),
    # places. Only loops a map could use now; weather has no system yet, so
    # thunder and the big water loops stay in the mine until it does.
    ("night", "ambiences/night"), ("fireplace", "ambiences/fireplace"), ("lake", "ambiences/lake"),
    ("waves", "ambiences/waves"), ("rain", "ambiences/rain"), ("lightrain", "ambiences/lightrain"),
    ("dripping", "ambiences/dripping"), ("windchimes", "ambiences/windchimes"),
    ("raininterior", "ambiences/raininterior"), ("flies", "ambiences/flies"),
]
for s in SURFACES:
    PICKS += [(s + "step", "tiles/" + s + "/"), (s + "land", "tiles/" + s + "/land"),
              (s + "scuff", "tiles/" + s + "/scuff"), (s + "trip", "tiles/" + s + "/trip")]
    # "waterfall" is the ambience, not water's fall sound; skip that one.
    if s != "water": PICKS.append((s + "fall", "tiles/" + s + "/fall"))

def main():
    if len(sys.argv) < 2:
        print(__doc__); sys.exit(2)
    src = sys.argv[1]; dry = "--dry" in sys.argv
    dest_root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "client", "sounds")
    files = os.listdir(src)
    by_stem = {}
    for f in files:
        m = re.match(r"^(.*?)(\d*)\.(ogg|wav|mp3|flac)$", f, re.I)
        if not m: continue
        by_stem.setdefault(m.group(1).lower(), []).append((int(m.group(2) or 0), f))
    copied = 0; total = 0; missing = []
    for stem, logical in PICKS:
        variants = sorted(by_stem.get(stem.lower(), []))
        if not variants:
            missing.append(stem); continue
        for n, (_, fname) in enumerate(variants, 1):
            ext = os.path.splitext(fname)[1].lower()
            if logical.endswith("/"):
                out = os.path.join(dest_root, logical.strip("/"), f"{n}{ext}")
            elif len(variants) == 1:
                out = os.path.join(dest_root, f"{logical}{ext}")
            else:
                out = os.path.join(dest_root, f"{logical}{n}{ext}")
            if os.path.exists(out): continue
            size = os.path.getsize(os.path.join(src, fname)); total += size
            if not dry:
                os.makedirs(os.path.dirname(out), exist_ok=True)
                shutil.copyfile(os.path.join(src, fname), out)
            copied += 1
    print(f"{'would copy' if dry else 'copied'} {copied} files, {total/1e6:.1f} MB")
    if missing: print("not in the source:", ", ".join(missing))

if __name__ == "__main__":
    main()
