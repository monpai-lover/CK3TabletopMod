"""Bake the two original 32px toolbar icons for the CK3 world powers."""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
ink = "#231f2b"
out = Image.new("RGBA", (64,32))
draw = ImageDraw.Draw(out)

def fill(points, color, border=None):
    draw.polygon(points, fill=color, outline=border)

def line(points, color, width=1):
    draw.line(points, fill=color, width=width)

# A folded boundary survey with a river and a vermilion boundary stake.
fill([(1,8),(10,4),(19,7),(28,3),(30,24),(21,28),(12,25),(3,29)], "#b57a41", ink)
fill([(2,8),(10,5),(12,23),(4,27)], "#edbc69")
fill([(11,5),(18,8),(20,25),(13,23)], "#ce954b")
fill([(19,8),(27,5),(29,22),(21,25)], "#ffda88")
line([(2,8),(10,5),(18,8),(27,5)], "#fff2bd")
line([(5,15),(8,13),(13,17),(18,16),(20,17),(24,14),(28,15)], "#866341",2)
line([(4,14),(8,12),(13,16),(18,15),(20,16),(24,13),(28,14)], "#4a948e",2)
line([(4,13),(8,11),(13,15),(18,14)], "#8bceab")
fill([(4,20),(7,16),(10,21)], "#837449")
fill([(6,21),(9,17),(12,21)], "#5e7149")
line([(13,8),(15,13),(14,19),(17,21),(17,24)], "#963033",2)
line([(13,8),(15,13),(14,19),(17,21),(17,24)], "#e3553e")
fill([(19,3),(23,2),(29,4),(26,7),(29,9),(21,11)], "#d44436", ink)
line([(21,4),(25,4),(26,5)], "#ffb552")
line([(20,3),(22,18)], ink,2)
line([(20,2),(22,17)], "#83512a")
draw.rectangle((19,1,21,3), fill="#ffdb71", outline=ink)
line([(20,2),(20,2)], "#ffeb86")

# Horse head, with the same chestnut coat, nose blaze and dark mane as the atlas.
fill([(34,28),(36,21),(35,21),(39,16),(36,17),(40,11),(38,11),(43,7),(46,6),(45,2),
      (49,4),(51,6),(54,2),(55,9),(58,14),(62,18),(62,22),(60,24),(55,23),
      (52,19),(49,18),(48,22),(51,28),(46,30),(39,29)], "#9a492b", ink)
fill([(35,27),(38,21),(36,21),(42,14),(38,16),(42,10),(40,11),(45,7),
      (50,7),(45,12),(43,19),(39,24)], "#452633")
line([(39,18),(43,12),(47,9)], "#734038")
line([(41,23),(45,15),(48,12)], "#713331",2)
fill([(47,10),(50,7),(54,9),(56,14),(58,17),(54,17),(51,15),(47,17)], "#cf6d37")
fill([(45,18),(47,15),(48,18),(46,23),(49,27),(44,28),(42,26)], "#c26431")
line([(51,9),(53,9),(55,13),(59,18)], "#ffce80",2)
line([(53,10),(55,13),(57,17)], "#fff0c7")
line([(46,11),(48,10)], "#f4a549")
fill([(55,19),(59,17),(61,19),(61,22),(58,22)], "#5a3331")
line([(48,7),(47,5)], "#ec8d4b")
line([(50,12),(53,13)], ink,2)
draw.point((52,12),fill="#fffad1")
draw.point((60,19),fill="#120f1d")
line([(45,9),(48,17),(43,22),(38,23)], "#2f201e",2)
line([(47,9),(49,16),(44,21),(39,22)], "#ebb452")
line([(49,17),(56,20),(59,17)], "#f7bb50")
draw.rectangle((47,15,50,18),fill="#ffcd56",outline=ink)
draw.point((48,16),fill="#fffcd8")
out.save(ROOT/"Data"/"CK3Powers.png", optimize=True)
