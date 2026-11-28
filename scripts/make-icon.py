"""Regenerate the committed Windows icon. Development dependency: Pillow."""
from pathlib import Path
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parent.parent
image = Image.new("RGBA", (1024, 1024))
draw = ImageDraw.Draw(image)
def rect(box, radius, fill):
    draw.rounded_rectangle(tuple(v * 4 for v in box), radius=radius * 4, fill=fill)
def circle(box, fill):
    draw.ellipse(tuple(v * 4 for v in box), fill=fill)
dark, mint = "#171e2d", "#8adfc5"
rect((0, 0, 255, 255), 56, dark)
rect((31, 70, 225, 210), 29, mint)
rect((85, 45, 171, 90), 12, mint)
circle((80, 92, 176, 188), dark)
circle((103, 115, 153, 165), mint)
circle((185, 89, 199, 103), dark)
image.save(root / "assets" / "CameraDock.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
