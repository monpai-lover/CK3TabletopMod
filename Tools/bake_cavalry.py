"""Draw the original 48x32 cavalry atlas for CK3CavalryRenderer.

Run with Python 3 + Pillow. --preview DIR also emits enlarged, looping animation
proofs for checking hoof contacts, spear reach, mounting and camera mirroring.
Coordinates below use a top-left origin, ground is y=28, Unity pivot is (24,3).
"""
import argparse
from math import cos, sin, pi
from pathlib import Path

from PIL import Image, ImageDraw

W, H, N = 48, 32, 8
NAMES = ("horse_idle", "horse_walk", "horse_gallop", "mounted_idle",
         "mounted_walk", "mounted_gallop", "charge", "thrust", "recoil",
         "mount", "horse_hit", "horse_fall")
INK, DARK, EDGE = "#1e1924", "#382332", "#54303a"
BAY, RED, RUSSET, FLECK = "#794032", "#a95230", "#c8743a", "#e99e50"
IRON, MAIL, SILVER, WHITE = "#344053", "#66788c", "#aac3c5", "#fff5d9"
OAK, BRONZE, GOLD, LIGHT = "#8c5137", "#bd7537", "#f3b643", "#ffe894"
DEEP, TEAL, CYAN, SKY = "#163449", "#136060", "#279888", "#77d9af"
BLOOD, SCARLET = "#922c31", "#e04f32"
GROUND = 28
# (horizontal offset from shoulder/hip, height above track, folded knee)
# Each pair has distinct leads. The limbs gather under the belly *after* the
# weight-bearing phase, and extend before the hoof meets the ground again.
WALK = ((3, 0, 0), (2, 0, 0), (0, 0, 0), (-2, 0, 0), (-3, 0, 0),
        (-2, 1, 1), (0, 2, 2), (2, 1, 1))
FORE = ((7, 2, 0), (4, 0, 0), (0, 0, 0), (-5, 1, 0), (-6, 3, 1),
        (-3, 4, 4), (1, 5, 4), (5, 4, 2))
HIND = ((-8, 2, 1), (-6, 3, 2), (-2, 4, 2), (3, 3, 2), (5, 1, 0),
        (2, 0, 0), (-2, 0, 0), (-6, 0, 0))


class Frame:
    def __init__(self, action, i):
        self.art = Image.new("RGBA", (W, H))
        self.pen = ImageDraw.Draw(self.art)
        self.i, self.action = i, action
        self.phase = i * pi / 4
        self.riding = 3 <= action <= 9
        self.run = action in (2, 5, 6)
        self.walk = action in (1, 4)
        self.hit = action in (8, 10)
        self.fall = (0, 0, 1, 3, 5, 6, 6, 6)[i] if action == 11 else 0
        self.rear = (0, 2, 4, 3, 2, 1, 0, 0)[i] if self.hit else 0
        self.thrust = (0, -1, -1, 2, 3, 2, 1, 0)[i] if action == 7 else 0
        self.x = -(self.rear // 2) + self.thrust // 2
        self.y = self.fall - self.rear // 2
        if self.run:
            self.y += (-1, 0, 1, 1, 0, 0, 0, -1)[i]
        elif self.walk:
            self.y += (0, 0, -1, -1)[i % 4]
        elif self.hit or self.thrust:
            self.y += self.thrust // 2
        elif action in (0, 3):
            self.y -= int(i in (3, 4))

    def dots(self, col, *pts):
        self.pen.point(pts, fill=col)

    def stroke(self, col, pts, width=1):
        self.pen.line(pts, fill=col, width=width, joint="curve")

    def shape(self, col, *pts, edge=INK):
        self.pen.polygon(pts, fill=col, outline=edge)

    def hoof(self, front, near):
        i = self.i
        x = self.x + (29 if front else 17) + (1 if near else -1)
        y = 18 + self.y + (0 if front else 1)
        if self.walk:
            dx, lift, bend = WALK[(i + (0 if near else 4) + (0 if front else 2)) % 8]
        elif self.run:
            dx, lift, bend = (FORE if front else HIND)[(i + (0 if near else 1)) % 8]
        elif self.fall:
            dx, lift, bend = ((6, 0, 2) if front else (-5, 0, 2))
        elif self.rear and front:
            dx, lift, bend = (-1 if near else 1), self.rear + (1 if near else 0), 2
        elif self.action == 7 and front:
            dx, lift, bend = 1 + self.thrust, int(i in (2, 5)), 1
        else:
            dx, lift, bend = ((1 if near else -2) if front else (-2 if near else 2)), 0, 0
            if front and near and self.action in (0, 3):
                lift = (0, 0, 1, 2, 2, 1, 0, 0)[i]
                dx -= lift
                bend = lift
        toe = (x + dx, GROUND - lift)
        fetlock = (toe[0] - 1, toe[1] - 2)
        knee = (x + round(dx * 0.48) + (bend if front else -1 - bend),
                min(toe[1] - 2, y + (4 if front else 5)))
        limb = [(x, y), (x if front else x + 2, y + 2), knee, fetlock, toe]
        self.stroke(INK, limb, 3)
        self.stroke(BAY if near else EDGE, limb[:-1], 1)
        self.stroke(RED if near else EDGE, limb[:2], 3)
        if near:
            self.dots(RUSSET, (knee[0] + 1, knee[1] - 1))
            self.stroke(SILVER, [fetlock, (toe[0], toe[1] - 1)])
        self.stroke(INK, [toe, (toe[0] + 1, toe[1])], 1)

    def tail(self):
        x, y = 15 + self.x, 16 + self.y
        swish = round(2 * sin(self.phase))
        tip = (x - (11 if self.run else 6) - swish,
               y + (swish if self.run else min(9, 28 - y) - abs(swish)))
        mid = (x - 5, y + (0 if self.run else 3))
        self.stroke(INK, [(x, y), (x - 3, y - 1), mid, tip], 4)
        self.stroke(EDGE, [(x - 1, y), (x - 4, y), mid, tip], 1)
        self.stroke(DARK, [mid, (tip[0] + 1, tip[1] + 2)], 2)
        self.dots(INK, (tip[0] - 1, tip[1]), (tip[0], tip[1] + 1))

    def horse(self):
        x, y = self.x, self.y
        front = -self.rear // 2
        self.shape(BAY, (x+12, y+18), (x+14, y+15), (x+18, y+14),
                   (x+23, y+15), (x+30, y+14+front), (x+33, y+16+front),
                   (x+32, y+20+front), (x+29, y+22+front), (x+26, y+22+front),
                   (x+21, y+21), (x+17, y+22), (x+13, y+21))
        self.pen.ellipse((x+13, y+15, x+20, y+21), RED)
        self.pen.ellipse((x+27, y+14+front, x+32, y+20+front), RED)
        self.stroke(RUSSET, [(x+14,y+18), (x+15,y+16), (x+19,y+16), (x+21,y+17)], 2)
        self.stroke(FLECK, [(x+16,y+15), (x+18,y+15)])
        self.stroke(RUSSET, [(x+28,y+15+front), (x+31,y+16+front), (x+31,y+18+front)])
        self.stroke(BAY, [(x+13,y+20), (x+15,y+20), (x+18,y+18)])
        self.stroke(RED, [(x+19,y+16), (x+26,y+16+front)], 3)
        self.stroke(EDGE, [(x+19,y+20), (x+23,y+21), (x+27,y+21+front)])
        # Neck, crest, ears and blaze.
        nod = round(sin(self.phase)) if self.walk or self.run else int(self.i in (5, 6))
        hx = x + (36 if self.run else 34) + (2 if self.fall >= 3 else 0) + self.thrust
        hy = y + (12 if self.run else 10) + nod + front + self.fall
        if self.action == 11 and self.i >= 5:
            hy = 24
        self.shape(RED, (x+25,y+16+front), (hx-3,hy), (hx+1,hy-1),
                   (hx+2,hy+2), (x+32,y+19+front), (x+28,y+18+front), edge=None)
        self.stroke(INK, [(x+32,y+18+front), (hx+2,hy+2)], 1)
        self.stroke(RUSSET, [(x+29,y+16+front), (hx-1,hy+1), (hx+1,hy)], 2)
        self.shape(DARK, (x+24,y+14+front), (hx-4,hy-1), (hx,hy-2),
                   (hx-1,hy+1), (x+27,y+16+front), (x+27,y+14+front))
        self.stroke(EDGE, [(hx-1,hy-1), (hx-4,hy), (x+27,y+13+front)])
        if self.run:
            self.stroke(INK, [(hx-1,hy-2), (hx-5,hy-2), (hx-7,hy-1)])
        self.shape(RED, (hx-2,hy), (hx-2,hy-3), (hx,hy-1),
                   (hx+2,hy-2), (hx+2,hy), (hx+5,hy+3), (hx+4,hy+5),
                   (hx+1,hy+4), (hx-1,hy+2))
        self.stroke(FLECK, [(hx+2,hy+1), (hx+4,hy+3)])
        self.stroke(DARK, [(hx+3,hy+4), (hx+4,hy+4)])
        self.dots(INK, (hx+1,hy+1))
        if not self.fall:
            self.dots(WHITE, (hx,hy+1))
        if self.riding:
            self.stroke(OAK, [(hx-1,hy), (hx,hy+3), (hx+2,hy+4)])
            self.dots(GOLD, (hx-1,hy), (hx+2,hy+4))
            self.stroke(DARK, [(hx+2,hy+4), (x+31,y+17+front), (x+25,y+13)])
            self.stroke(BRONZE, [(x+27,y+15+front), (x+30,y+19+front), (x+32,y+18+front)])
            self.dots(LIGHT, (x+30,y+19+front))
            self.shape(TEAL, (x+17,y+14),(x+27,y+14),(x+26,y+20),(x+22,y+22),(x+17,y+20))
            self.stroke(GOLD, [(x+18,y+19),(x+22,y+21),(x+25,y+19)])
            self.stroke(CYAN, [(x+18,y+16), (x+25,y+16)])
            self.stroke(DARK, [(x+18,y+14),(x+23,y+15),(x+27,y+13)], 2)

    def rider(self):
        i = self.i
        mounting = self.action == 9
        mx = (-9, -7, -5, -3, -2, -1, 0, 0)[i] if mounting else 0
        my = (8, 7, 6, 4, 1, -1, 0, 0)[i] if mounting else 0
        x, y = 23 + self.x + mx, 14 + self.y + my
        leaning = (3 if self.run else 0) + self.thrust - self.rear // 2
        if mounting and i < 6:
            leaning = 2
        sx, sy = x + leaning, y - 4 + int(leaning > 1)
        # Flying cloak behind the rider. A raised knee finds the stirrup.
        flow = round(sin(self.phase))
        tipx = x - (12 if self.run else 7)
        tipy = y + (flow - 3 if self.run else 2 + flow)
        self.shape(TEAL, (sx,sy-1),(sx-4,sy-1),(tipx,tipy-2),
                   (tipx+2,tipy),(tipx+1,tipy+1),(x-1,y),(x,y-2))
        self.stroke(CYAN, [(sx-1,sy-1),(sx-5,sy),(tipx+1,tipy-2)])
        self.stroke(DEEP, [(sx-1,sy+1),(tipx+3,tipy)])
        if mounting and i < 5:
            self.stroke(INK, [(x,y), (x+4,y+1), (x+4,y+5-i)], 3)
            self.stroke(MAIL, [(x+1,y), (x+4,y+1)])
        # Breastplate and sword belt.
        self.shape(IRON, (x-2,y+1),(sx-3,sy-1),(sx,sy-2),(sx+3,sy),
                   (x+2,y+1))
        self.stroke(MAIL, [(sx,sy-1), (sx+1,sy+1), (x+1,y-1)], 2)
        self.stroke(GOLD, [(x-2,y), (x+1,y)])
        knee = (x+2,y+2)
        boot = (x+1, min(27,y+5))
        if mounting and i < 5:
            knee = (x+1,y+2)
            boot = (x-1, min(27, y+6))
        self.stroke(INK, [(x-1,y+1),knee,boot], 3)
        self.stroke(MAIL, [(x-1,y+1),knee])
        self.dots(SILVER, knee)
        self.stroke(DARK, [boot,(boot[0]+1,boot[1])])
        self.dots(GOLD, (boot[0]+1,boot[1]+1))
        # Plumed cap, brass cheek guard and shadowed eye slit.
        cx, cy = sx+1, sy-4
        self.stroke(BLOOD, [(cx-1,cy-1),(cx-3,cy-2),(cx-6,cy-1+flow)], 2)
        self.stroke(SCARLET, [(cx-1,cy-2),(cx-4,cy-2),(cx-5,cy-1+flow)])
        self.shape(IRON, (cx-3,cy+2),(cx-3,cy-1),(cx-1,cy-3),(cx+1,cy-2),
                   (cx+2,cy-1),(cx+2,cy+2),(cx,cy+3))
        self.stroke(MAIL, [(cx-2,cy-1),(cx-1,cy-2),(cx+1,cy-1)])
        self.stroke(GOLD, [(cx-3,cy), (cx+2,cy)])
        self.stroke(LIGHT, [(cx,cy), (cx+1,cy)])
        self.stroke(INK, [(cx,cy+1),(cx+2,cy+1)])
        self.dots(SILVER,(cx+1,cy+1))
        self.stroke(BRONZE,[(cx-1,cy+1),(cx-1,cy+2)])
        self.dots(RUSSET,(cx+1,cy+2))
        # Near arm and lance. Contact comes just after the wind-up.
        hand = (sx+3+(1 if self.thrust > 0 else 0), sy+3)
        self.stroke(INK, [(sx-2,sy),(sx-1,sy+3),hand], 3)
        self.stroke(MAIL, [(sx-2,sy),(sx-1,sy+2),hand])
        self.dots(LIGHT,(sx-2,sy))
        if mounting and i < 6:
            self.stroke(OAK, [hand, (self.x+23,self.y+14)])
            return
        angle = 0.0 if self.action == 6 else (0.43 if self.run else 0.73)
        if self.action == 7:
            angle = (0.73,0.60,0.22,0.06,0.0,0.10,0.48,0.73)[i]
        if self.hit:
            angle = 0.73 + 0.09 * self.rear
        if mounting and i == 6:
            angle = 0.58

        def shaft(distance, off=0):
            return (hand[0]+round(cos(angle)*distance), hand[1]-round(sin(angle)*distance)+off)

        length = min(17, round((46-hand[0])/cos(angle)), int((hand[1]-1)/sin(angle)) if angle else 17)
        self.stroke(INK, [shaft(-4),shaft(length-2)], 2)
        self.stroke(BRONZE, [shaft(-4),shaft(length-2)])
        self.stroke(SILVER, [shaft(length-3),shaft(length)], 2)
        self.stroke(WHITE, [shaft(length-2),shaft(length)])
        self.dots(LIGHT, hand, shaft(length-4))
        self.shape(SCARLET, shaft(length-4,1),shaft(length-7,4+flow),shaft(length-6,2),edge=BLOOD)

    def draw(self):
        if self.run or self.action == 11:
            for j in range(6):
                age = (self.i + j * 3) % 8
                if self.action == 11 and (self.i < 3 or self.i >= 7):
                    break
                dx = 17 - age * 2 - j % 3
                dy = 29 - age // 2 + (j % 3)
                self.dots((221,178,112,196-18*age), (dx,dy), (dx+1,dy))
        self.tail()
        for near in (False, True):
            self.hoof(False, near)
            self.hoof(True, near)
        self.horse()
        if self.riding:
            self.rider()
        return self.art


def bake(preview):
    atlas = Image.new("RGBA", (W*N, H*len(NAMES)))
    if preview:
        preview.mkdir(exist_ok=True, parents=True)
    for action, name in enumerate(NAMES):
        frames = []
        for i in range(N):
            cell = Frame(action,i).draw()
            atlas.paste(cell,(i*W,action*H))
            if preview:
                proof = Image.new("RGB",(W,H),"#b6c584")
                proof.paste(cell, mask=cell)
                frames.append(proof.resize((W*8,H*8),Image.Resampling.NEAREST))
        if preview:
            frames[0].save(preview/(name+".gif"),save_all=True,append_images=frames[1:],duration=120,loop=0)
    output = Path(__file__).resolve().parents[1]/"Data"/"CK3Cavalry.png"
    atlas.save(output)
    if preview:
        proof = Image.new("RGB", atlas.size, "#b6c584")
        proof.paste(atlas, mask=atlas)
        proof.resize((atlas.width*3,atlas.height*3),Image.Resampling.NEAREST).save(preview/"atlas.png")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--preview", type=Path)
    bake(parser.parse_args().preview)
