"""Rebuild the progress font and icons from a local GTCEu jar and GTL item textures."""
import argparse
from io import BytesIO
import json
from pathlib import Path
from zipfile import ZipFile

from fontTools import subset
from PIL import GifImagePlugin, Image


GTCEU = {
    "ULV": "vacuum_tube", "LV": "microchip_processor", "MV": "micro_processor",
    "HV": "nano_processor", "EV": "quantum_processor", "IV": "crystal_processor",
    "LuV": "wetware_processor", "ZPM": "wetware_processor_assembly",
    "UV": "wetware_processor_computer", "UHV": "wetware_processor_mainframe",
}
GTL = {
    "UEV": "cosmic_processor", "UIV": "supracausal_processor",
    "UMV": "supracausal_assembly", "UXV": "supracausal_computer",
}
PROJECT = Path(__file__).resolve().parents[1] / "Plain Craft Launcher 2"


def frames(sheet, animation):
    size = sheet.width
    assert size == 16 and sheet.height % size == 0
    tiles = [sheet.crop((0, y, size, y + size)) for y in range(0, sheet.height, size)]
    default = animation.get("frametime", 1)
    sequence = [(f, default) if isinstance(f, int) else (f["index"], f.get("time", default))
                for f in animation.get("frames", range(len(tiles)))]
    for i, (index, ticks) in enumerate(sequence):
        tile = tiles[index]
        if not animation.get("interpolate"):
            yield tile, 50 * ticks
            continue
        following = tiles[sequence[(i + 1) % len(sequence)][0]]
        for tick in range(ticks):
            blended = Image.blend(tile, following, tick / ticks)
            blended.putalpha(tile.getchannel("A"))
            yield blended, 50


def indexed(tile):
    # Reserve index zero for transparency. No dithering or resampling of pixel art.
    colors = {(0, 0, 0, 0): 0}
    pixels = []
    for r, g, b, a in tile.get_flattened_data():
        rgba = (r, g, b, 255) if a >= 128 else (0, 0, 0, 0)
        pixels.append(colors.setdefault(rgba, len(colors)))
    result = Image.new("P", tile.size)
    result.putpalette([v for color in colors for v in color[:3]])
    result.putdata(pixels)
    return result


def icon(dest, tier, png, metadata):
    sheet = Image.open(BytesIO(png)).convert("RGBA")
    if not metadata:
        assert sheet.size == (16, 16)
        sheet.save(dest / f"circuit_{tier}.png")
        return
    # WPF exposes raw GIF frames, not composited images. Encode whole frames, never deltas.
    path = dest / f"circuit_{tier}.gif"
    with path.open("wb") as output:
        for i, (tile, delay) in enumerate(frames(sheet, json.loads(metadata)["animation"])):
            frame = indexed(tile)
            if i == 0:
                header, _ = GifImagePlugin.getheader(frame, info={"loop": 0, "transparency": 0})
                output.writelines(header)
            output.writelines(GifImagePlugin.getdata(frame, duration=delay, disposal=2,
                                                     transparency=0, include_color_table=i > 0))
        output.write(b";")
    with Image.open(path) as gif:
        assert gif.n_frames == i + 1
        for i, (tile, delay) in enumerate(frames(sheet, json.loads(metadata)["animation"])):
            gif.seek(i)
            assert gif.info["duration"] == delay
            assert gif.tile[0].extents == (0, 0, 16, 16)
            gif.load()
        print(tier, gif.n_frames, "frames")


def font(source, dest):
    text = "".join(chr(n) for n in range(32, 127))
    for file in ("Modules/DstAchievements.vb", "Controls/Achievements.xaml", "Controls/AchievementViewport.vb"):
        text += (PROJECT / file).read_text(encoding="utf-8-sig")
    options = subset.Options()
    options.name_IDs = ["*"]
    face = subset.load_font(source, options)
    glyphs = subset.Subsetter(options=options)
    glyphs.populate(text=text)
    glyphs.subset(face)
    missing = {c for c in text if c.isprintable() and ord(c) not in face.getBestCmap()}
    if missing:
        raise ValueError(f"Missing glyphs: {missing}")
    subset.save_font(face, dest / "MinecraftAE.ttf", options)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("gtceu_jar", "gtl_items", "font_file", "output_dir"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    args.output_dir.mkdir(exist_ok=True, parents=True)
    with ZipFile(args.gtceu_jar) as jar:
        for tier, name in GTCEU.items():
            source = f"assets/gtceu/textures/item/{name}.png"
            meta = source + ".mcmeta"
            icon(args.output_dir, tier, jar.read(source), jar.read(meta) if meta in jar.NameToInfo else None)
    for tier, name in GTL.items():
        icon(args.output_dir, tier, (args.gtl_items / f"{name}.png").read_bytes(),
             (args.gtl_items / f"{name}.png.mcmeta").read_bytes())
    font(args.font_file, args.output_dir)
