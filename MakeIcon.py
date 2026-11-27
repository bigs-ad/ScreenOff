"""Render the taskbar artwork and its optically simplified notification sizes."""
from pathlib import Path
from PIL import Image, ImageDraw

def frame(size):
    ink, mint, moon = "#222B2C", "#99E7CC", "#F2FFE9"
    im = Image.new("RGBA", (256, 256))
    p = ImageDraw.Draw(im)
    p.rounded_rectangle((4, 4, 251, 251), radius=58, fill=ink)
    small = size <= 24
    p.rounded_rectangle((29, 47, 226, 183), radius=22, fill=mint)
    pad = 16 if small else 12
    p.rounded_rectangle((29+pad, 47+pad, 226-pad, 183-pad), radius=12, fill=ink)
    p.rectangle((121, 178, 135, 204), fill=mint)
    p.rounded_rectangle((83, 199, 172, 211), radius=6, fill=mint)
    p.ellipse((91, 79, 158, 146), fill=moon)
    p.ellipse((111, 67, 172, 127), fill=ink)
    if not small:
        p.polygon([(171, 84),(174, 91),(181, 94),(174, 97),(171, 104),(168, 97),(161, 94),(168, 91)], fill=mint)
    return im.resize((size, size), Image.Resampling.LANCZOS)

if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [frame(s) for s in sizes]
    frames[-1].save(Path(__file__).with_name("ScreenOff.ico"), sizes=[(s,s) for s in sizes],
                    append_images=frames[:-1], bitmap_format="bmp")
