"""Draw the original 48x32 cavalry atlases for CK3CavalryAnimation.

Run with Python 3 + Pillow. --preview DIR also emits enlarged, looping animation
proofs for checking hoof contacts, spear reach, mounting and shooting.
Coordinates below use a top-left origin, ground is y=28, Unity pivot is (24,3).
"""
import argparse
from math import cos, sin, pi
from pathlib import Path

from PIL import Image, ImageColor, ImageDraw

W, H, N = 48, 32, 8
NAMES = ("horse_idle", "horse_walk", "horse_gallop", "mounted_idle",
         "mounted_walk", "mounted_gallop", "charge", "thrust", "recoil",
         "mount", "horse_hit", "horse_fall", "dismount", "impact", "lower_lance")
# A single pass through each cycle at the intended nominal speed. Locomotion
# in game is tied to ground travel, so actual speeds also vary with terrain.
DURATIONS = (250, 110, 70, 250, 110, 70, 60, 50, 45, 80, 45, 90, 80, 60, 45)
INK, DARK, EDGE = "#1e1924", "#382332", "#54303a"
BAY, RED, RUSSET, FLECK = "#794032", "#a95230", "#c8743a", "#e99e50"
IRON, MAIL, SILVER, WHITE = "#344053", "#66788c", "#aac3c5", "#fff5d9"
OAK, BRONZE, GOLD, LIGHT = "#8c5137", "#bd7537", "#f3b643", "#ffe894"
DEEP, TEAL, CYAN, SKY = "#163449", "#136060", "#279888", "#77d9af"
BLOOD, SCARLET = "#922c31", "#e04f32"
# Keep hue order and the 4x3 arrangement in sync with CK3CavalryRules.Livery.
# Cloak shadow, cloth, fold highlight, pennon/plume shadow and crest.
# Deliberately leave skin, armor, hooves, dust and impact sparks untouched.
LIVERIES = (
    ("scarlet",  "591f31", "ac2934", "ee594b", "8a1f32", "ff7351"),
    ("orange",   "642834", "ce5323", "ff9d3e", "9c3521", "ffb639"),
    ("gold",     "6e3b22", "e7aa26", "fff078", "a66816", "fff18e"),
    ("leaf",     "304227", "719526", "c7e85e", "537522", "e2f787"),
    ("emerald",  "153935", "147545", "41c571", "125f3f", "64e691"),
    ("cyan",     "10374f", "087e9a", "49d8e1", "0c668a", "7ff8eb"),
    ("azure",    "192e5b", "2455b1", "559cf5", "203c92", "6cbefe"),
    ("indigo",   "292559", "44399f", "8b81fc", "373994", "a3adff"),
    ("violet",   "452055", "803aac", "c978f0", "6e319c", "e097ff"),
    ("rose",     "551e42", "b53272", "fa72ab", "992659", "ff9bb6"),
    ("ivory",    "746175", "e3d5b1", "fffdeb", "9f846d", "fffddd"),
    ("sable",    "161523", "312837", "645270", "201926", "706183"),
)
MOUNTED_ROWS = (3, 4, 5, 6, 7, 8, 9, 12, 13, 14)
# A ranged rider uses the normal weapon layer. These six strips share the
# exact horse, helmet, cloak, boots and saddle path of their lancer cousins.
RANGED_ROWS = (3, 4, 5, 8, 9, 12)
RANGED_NAMES = ("bow_idle", "bow_walk", "bow_canter", "bow_hit", "bow_mount", "bow_dismount")
# The horse keeps its own gait during a shot. All three gaits use just five
# distinct shoulder anchors, so draw and release strips can be shared.
SHOULDERS = ((23, 10), (23, 9), (26, 10), (26, 11), (26, 12))
GROUND = 28
# (horizontal offset from shoulder/hip, height above track, folded knee)
# Each pair has distinct leads. The limbs gather under the belly *after* the
# weight-bearing phase, and extend before the hoof meets the ground again.
WALK = ((3, 0, 0), (2, 0, 0), (0, 0, 0), (-2, 0, 0), (-3, 0, 0),
        (-2, 1, 1), (0, 2, 2), (2, 1, 1))
FORE = ((8, 2, 0), (5, 0, 0), (0, 0, 0), (-5, 1, 0), (-6, 2, 2),
        (-3, 4, 4), (1, 4, 4), (6, 3, 2))
HIND = ((-8, 2, 0), (-6, 3, 1), (-1, 4, 1), (3, 3, 1), (6, 2, 0),
        (3, 0, 0), (-1, 0, 0), (-5, 0, 0))
# Seat offsets describe the rider's body independently from the horse. On
# dismount they push up, swing the outside leg over, then absorb the landing.
MOUNT = ((-9,8,1),(-8,7,2),(-6,6,3),(-4,4,3),(-2,1,3),(-1,-1,2),(0,0,1),(0,0,0))
DISMOUNT = ((0,0,0),(0,-1,2),(-1,-1,3),(-3,1,3),(-6,4,2),(-8,7,1),(-9,9,2),(-9,8,0))


class Frame:
    def __init__(self, action, i, ranged=False):
        self.art = Image.new("RGBA", (W, H))
        self.pen = ImageDraw.Draw(self.art)
        self.i, self.action, self.ranged = i, action, ranged
        self.phase = i * pi / 4
        self.riding = 3 <= action <= 9 or action in (12, 13, 14)
        self.run = action in (2, 5, 6, 14)
        self.impact = action == 13
        self.walk = action in (1, 4)
        self.hit = action in (8, 10)
        self.fall = (0, 0, 1, 3, 5, 6, 6, 6)[i] if action == 11 else 0
        self.rear = (0, 2, 4, 3, 2, 1, 0, 0)[i] if self.hit else 0
        self.thrust = (0, -1, -1, 2, 3, 2, 1, 0)[i] if action == 7 else 0
        if self.impact:
            self.rear = (0, 0, 1, 3, 4, 3, 1, 0)[i]
            self.thrust = (3, 3, 2, 1, 0, -1, 0, 0)[i]
        self.x = -(self.rear // 2) + self.thrust // 2
        if self.hit and i == 0:
            self.x -= 1
        self.y = self.fall - self.rear // 2
        if self.run:
            self.y += (-1, 0, 0, 1, 0, 0, -1, -1)[i]
        elif self.walk:
            self.y += (0, 0, -1, -1)[i % 4]
        elif self.impact:
            self.y += (0, 1, 1, 0, 0, 0, 0, 0)[i]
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
        y = 17 + self.y - (self.rear // 2 if front else 0)
        if self.walk:
            dx, lift, bend = WALK[(i + (0 if near else 4) + (0 if front else 2)) % 8]
        elif self.run:
            dx, lift, bend = (FORE if front else HIND)[(i + (0 if near else 1)) % 8]
        elif self.fall:
            # The foreleg folds under the shoulder before the neck drops.
            if front:
                dx, lift, bend = (0, 0, 0, -1, 0, 2, 3, 3)[i], 0, 3
            else:
                dx, lift, bend = -min(6, self.fall + 1), 0, 2
        elif self.rear and front:
            dx, lift, bend = (-1 if near else 1), self.rear + (1 if near else 0), 3
        elif self.impact:
            if front:
                dx, lift, bend = (7, 4, 2, 1, 0, -1, 0, 1)[i], int(i == 0 and near), 0
            else:
                dx, lift, bend = (-7, -5, -3, -2, -1, -1, -2, -2)[i] + (0 if near else 3), 0, 0
        elif self.action == 7 and front:
            dx, lift, bend = 1 + self.thrust, int(i in (2, 5)), 1
        else:
            dx = (1 if near else -2) if front else (-3 if near else 3)
            lift = bend = 0
            if front and near and self.action in (0, 3) and i in (3, 4):
                # One foot rests, then takes the load again.
                lift, bend = 1, 1
        toe = (x + dx, GROUND - lift)
        fetlock = (toe[0] - 1, toe[1] - 2)
        if front:
            elbow = (x - 1 + round(dx * .32), y + 3)
            joint = (x + round(dx * .54) + bend, min(toe[1] - 1, y + 6))
        else:
            # A horse's hock points back while the stifle points forward.
            elbow = (x + 2 + round(dx * .30), y + 3)
            joint = (x - 2 + round(dx * .50) - bend, min(toe[1] - 1, y + 6))
        limb = [(x, y), elbow, joint, fetlock, toe]
        self.stroke(INK, limb, 3)
        self.stroke(BAY if near else DARK, limb[:-1])
        self.stroke(RED if near else EDGE, limb[:2], 3)
        if near:
            self.dots(RUSSET, (joint[0], joint[1] - 1))
            self.stroke(SILVER, [fetlock, (toe[0], toe[1] - 1)])
        self.stroke(INK, [toe, (toe[0] + 1, toe[1])])

    def tail(self):
        x, y = 15 + self.x, 16 + self.y
        swish = round(2 * sin(self.phase))
        tip = (x - (11 if self.run else 6) - swish,
               y + (swish if self.run else min(9, 26 - y) - abs(swish)))
        mid = (x - 5, y + (0 if self.run else 3))
        self.stroke(INK, [(x, y), (x - 3, y - 1), mid, tip], 4)
        self.stroke(EDGE, [(x - 1, y), (x - 4, y), mid, tip], 1)
        self.stroke(DARK, [mid, (tip[0] + 1, tip[1] + 2)], 2)
        self.dots(INK, (tip[0] - 1, tip[1]), (tip[0], tip[1] + 1))

    def horse(self):
        x, y = self.x, self.y
        front = -(self.rear // 2)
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
        if self.hit and self.i == 7:
            nod += 1
        if self.action == 11 and self.i < 4:
            nod += (1, 2, 3, 2)[self.i]
        hx = x + (36 if self.run else 34) + (2 if self.fall >= 3 else 0) + self.thrust
        if self.hit and self.i == 7:
            hx -= 1
        hy = y + (12 if self.run or (self.impact and self.i < 3) else 10) + nod + front + self.fall
        if self.action == 11 and self.i >= 5:
            hy = 23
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
        if not self.fall and not (self.action in (0, 3) and self.i == 6):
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
        mounting, dismounting = self.action == 9, self.action == 12
        changing = mounting or dismounting
        mx, my = 0, 0
        leaning = (3 if self.run else 0) + self.thrust - self.rear // 2
        if changing:
            mx, my, leaning = (MOUNT if mounting else DISMOUNT)[i]
        elif self.action == 14:
            leaning = (2, 2, 2, 3, 3, 3, 4, 4)[i]
        elif self.action == 6:
            leaning = 4
        elif self.impact:
            leaning = (4, 4, 3, 1, -1, -2, -1, 0)[i]
        x, y = 23 + self.x + mx, 14 + self.y + my
        sx, sy = x + leaning, y - 4 + int(leaning > 1)
        # Flying cloak behind the rider. A raised knee finds the stirrup.
        flow = round(sin(self.phase))
        flying = self.run or (self.impact and i < 3)
        tipx = x - (12 if flying else 7)
        tipy = y + (flow - 3 if flying else 2 + flow)
        self.shape(TEAL, (sx,sy-1),(sx-4,sy-1),(tipx,tipy-2),
                   (tipx+2,tipy),(tipx+1,tipy+1),(x-1,y),(x,y-2))
        self.stroke(CYAN, [(sx-1,sy-1),(sx-5,sy),(tipx+1,tipy-2)])
        self.stroke(DEEP, [(sx-1,sy+1),(tipx+3,tipy)])
        if changing:
            # The far leg swings up behind the saddle and plants on the ground.
            if mounting:
                ox, oy = ((3,5),(4,3),(4,1),(3,0),(0,-1),(-2,-1),(1,3),(1,4))[i]
            else:
                ox, oy = ((1,4),(0,2),(-3,-1),(-4,0),(-3,2),(0,5),(3,4),(3,5))[i]
            far_knee = (x + (1 if ox > 0 else -2), y + 1)
            self.stroke(INK, [(x,y), far_knee, (x+ox, y+oy)], 3)
            self.stroke(MAIL, [(x,y), far_knee])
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
        elif dismounting and i == 0:
            boot = (x-1,y+4)
        elif dismounting and i >= 2:
            knee = (x + (3 if i == 6 else 2), y + 2)
            boot = (x+(1,1,2,1,0,-1,-2,-2)[i], min(27, y+6))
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
        if self.ranged:
            self.shoulder = sx, sy
            self.stroke(INK, [(sx-1,sy),(sx,sy+2),(sx+2,sy+2)], 3)
            self.stroke(MAIL, [(sx-1,sy),(sx,sy+2),(sx+2,sy+2)])
            self.dots(LIGHT,(sx-1,sy))
            return
        # Near arm and lance. Keep the horizontal lance above the blaze.
        angle = 0.49 if self.run else 0.73
        lift = 0
        if self.action == 6:
            angle, lift = 0, 4
        elif self.action == 14:
            angle = (0.49, 0.42, 0.31, 0.20, 0.13, 0.06, 0.0, 0.0)[i]
            lift = (0, 1, 1, 2, 3, 3, 4, 4)[i]
        elif self.impact:
            angle = (0.0, -0.05, 0.0, 0.12, 0.33, 0.61, 0.74, 0.73)[i]
            lift = (4, 4, 4, 3, 2, 0, 0, 0)[i]
        elif self.action == 7:
            angle = (0.73,0.60,0.32,0.12,0.02,0.12,0.48,0.73)[i]
            lift = (0,0,1,2,4,3,1,0)[i]
        elif self.hit:
            angle = 0.73 + 0.09 * self.rear
        elif changing:
            angle = ((1.24,1.15,1.08,0.99,0.87,0.75,0.71,0.66) if mounting else
                     (0.73,0.79,0.88,1.0,1.09,1.18,1.19,1.25))[i]
        hand = (sx+3+int(self.thrust > 0 or self.action == 6), sy+3-lift)
        elbow = (sx - 1, sy + 3 - lift // 2)
        self.stroke(INK, [(sx-2,sy),elbow,hand], 3)
        self.stroke(MAIL, [(sx-2,sy),(elbow[0],elbow[1]-1),hand])
        self.dots(LIGHT,(sx-2,sy))

        def shaft(distance, off=0):
            return (hand[0]+round(cos(angle)*distance), hand[1]-round(sin(angle)*distance)+off)

        length = min(17, round((46-hand[0])/cos(angle)), int((hand[1]-2)/sin(angle)) if angle > 0 else 17)
        self.stroke(INK, [shaft(-4),shaft(length-2)], 2)
        self.stroke(BRONZE, [shaft(-4),shaft(length-2)])
        self.stroke(SILVER, [shaft(length-3),shaft(length)], 2)
        if angle < 0.35:
            self.dots(MAIL, shaft(length-2,1))
            self.dots(SILVER, shaft(length-2,-1))
        self.stroke(WHITE, [shaft(length-2),shaft(length)])
        self.dots(LIGHT, hand, shaft(length-4))
        # Small pennon streams above the shaft in motion.
        if lift > 1:
            self.shape(SCARLET, shaft(length-4,0),shaft(length-9,-2+flow),shaft(length-5,-2),edge=BLOOD)
            self.stroke(SCARLET,[shaft(length-5,-1),shaft(length-7,-2+flow)])
        else:
            self.shape(SCARLET, shaft(length-4,1),shaft(length-7,4+flow),shaft(length-6,2),edge=BLOOD)
        if self.impact and i < 4:
            # The thrust has already connected when the game reports a hit.
            # Show a sharp contact flash first and a short recoil, never a
            # second wind-up after the infantryman has left the ground.
            cx, cy = 43, 10
            extent = (2, 3, 4, 5)[i]
            if i < 2:
                self.stroke(LIGHT, [(cx-2,cy),(cx+2,cy)])
                self.stroke(WHITE, [(cx,cy-2),(cx,cy+2)])
            for dx, dy in ((-1,-1),(0,1),(-1,0),(0,-1),(1,-1),(1,1)):
                px = cx + dx * (extent if dx <= 0 else min(3,extent))
                py = cy + dy * (extent + i // 2)
                self.dots(LIGHT if i < 2 else GOLD,(px,py))
                if i < 3:
                    self.dots(WHITE if i == 0 else BRONZE,(px-dx,py-dy))

    def bow(self, shoulder, pose="carry"):
        """A transparent weapons-layer sprite. Facing right, just like the horse."""
        sx, sy = shoulder
        i = self.i
        # A strapped, brass-bound leather quiver with three feathered shafts.
        for j in range(3):
            ax, ay = sx - 11 + j*2, sy - 5 - (j%2)
            self.stroke(INK, [(ax,ay), (sx-6,sy+2)], 2)
            self.stroke(OAK, [(ax,ay), (sx-6,sy+2)])
            self.dots(SILVER, (ax+1,ay+1))
            self.dots(WHITE, (ax,ay), (ax,ay+1))
        self.shape(DARK, (sx-10,sy-1),(sx-6,sy-3),(sx-3,sy+3),(sx-5,sy+4))
        self.stroke(BRONZE, [(sx-9,sy-1),(sx-7,sy-2)])
        self.stroke(OAK, [(sx-7,sy),(sx-5,sy+2)])
        self.dots(GOLD, (sx-9,sy-1), (sx-5,sy+3))

        # Grip extension, elevation, cant and draw length are independent.
        # The off hand takes a shaft from the quiver before nocking it.
        if pose == "draw":
            reach = (7,7,7,8,9,9,10,10)[i]
            rise = (3,2,1,1,0,-1,-1,-1)[i]
            tilt = (2,2,1,1,0,0,0,0)[i]
            pull = (0,0,0,0,1,2,4,6)[i]
        elif pose == "loose":
            reach = (10,11,10,10,9,8,7,7)[i]
            rise = (-1,-1,-1,0,0,1,2,3)[i]
            tilt = (0,0,0,0,1,1,2,2)[i]
            pull = (1,-1,1,0,0,0,0,0)[i]
        else:
            reach = 7 if not self.hit else 7 - self.rear // 3
            rise = (2 if self.run else 3) - self.rear // 2
            tilt = 2
            if self.hit:
                tilt -= self.rear // 2
            elif self.action in (9,12):
                tilt = (0,0,1,1,2,2,2,2)[i if self.action == 9 else N-1-i]
            pull = 0
        x, y = sx + reach, sy + rise
        hand = (x,y)
        nock = (x-3-pull, y-1)
        top, bottom = (x-3+tilt,y-6), (x-3-tilt,y+6)
        # The long, braced arm is behind the string and the drawing arm.
        arm = [(sx+1,sy), (sx+reach//2,sy+(1 if rise >= 1 else 0)), hand]
        self.stroke(INK, arm, 3)
        self.stroke(MAIL, arm)
        self.stroke(SILVER, [arm[1], hand])
        # Recurved tips, horn limbs and a wrapped grip.
        limbs = [top, (x-3+tilt,y-5), (x-1+tilt,y-4), (x+tilt//2,y-2),
                 hand, (x-tilt//2,y+2), (x-1-tilt,y+4), (x-3-tilt,y+5), bottom]
        self.stroke(INK, limbs, 3)
        self.stroke(GOLD, limbs)
        self.dots(LIGHT, top, bottom, limbs[2], limbs[6])
        self.dots(LIGHT, (x-1,y), (x,y))

        if pose == "draw":
            fingers = ((sx-5,sy-3), (sx-4,sy-4))[i] if i < 2 else nock
            elbow = (sx-3,sy+1) if i < 2 or i >= 6 else (sx,sy+2)
        elif pose == "loose":
            fingers = (sx+(-1,-2,-2,-1,0,1,2,2)[i], sy+(-2,-2,-1,0,1,2,2,2)[i])
            elbow = (sx-3 if i < 4 else sx-1, sy+(0 if i < 3 else 3))
        else:
            fingers, elbow = (sx+2,sy+2), (sx-1,sy+3)
        self.stroke(INK, [(sx-1,sy),elbow,fingers], 3)
        self.stroke(MAIL, [(sx-1,sy),elbow,fingers])
        self.dots(SILVER, elbow)
        self.stroke(SILVER, [top,nock,bottom])
        # No detached arrow in a release frame. WorldBox owns the projectile.
        if pose == "draw" and i > 0:
            ax, ay = fingers
            tx, ty = ax + 14, ay + (3 if i == 1 else -1 if i < 5 else 0)
            self.stroke(INK, [(ax,ay),(tx,ty)], 2)
            self.stroke(LIGHT, [(ax,ay),(tx-1,ty)])
            self.dots(WHITE, (tx,ty), (tx-1,ty-1), (ax,ay-1))
            self.dots(SILVER, (tx-1,ty+1), (ax+1,ay-1))
        self.dots(GOLD, fingers)
        return self.art

    def draw(self):
        if self.run or self.action == 11 or self.impact:
            for j in range(6):
                age = (self.i + j * 3) % 8
                if self.action == 11 and (self.i < 3 or self.i >= 7):
                    break
                if self.impact and self.i > 5:
                    break
                dx = (31 if self.impact else 17) - age * 2 - j % 3
                dy = 28 - age // 2 + (j % 3)
                self.dots((221,178,112,196-18*age), (dx,dy), (dx+1,dy))
        self.tail()
        for near in (False, True):
            self.hoof(False, near)
            self.hoof(True, near)
        self.horse()
        if self.riding:
            self.rider()
        return self.art


def dyes_for(block):
    original = block.get_flattened_data() if hasattr(block, "get_flattened_data") else list(block.getdata())
    sources = [ImageColor.getcolor(c,"RGBA") for c in (DEEP, TEAL, CYAN, BLOOD, SCARLET)]
    if not all(c in original for c in sources):
        raise ValueError("Mounted art no longer uses the expected cloth colors")
    for name, *dyes in LIVERIES:
        colors = dict(zip(sources, [ImageColor.getcolor("#"+s,"RGBA") for s in dyes]))
        tinted = Image.new("RGBA", block.size)
        tinted.putdata([colors.get(pixel, pixel) for pixel in original])
        if tinted.getchannel("A").tobytes() != block.getchannel("A").tobytes():
            raise ValueError(f"Livery changed silhouette for {name}")
        yield tinted


def liveries(atlas):
    # Only mounted clips need a recolor. Each pose keeps its original gutter
    # and pivot so a change of employer cannot interrupt an animation.
    w, h = W*N, H*len(MOUNTED_ROWS)
    block = Image.new("RGBA", (w,h))
    for i, row in enumerate(MOUNTED_ROWS):
        block.paste(atlas.crop((0,row*H,w,(row+1)*H)), (0,i*H))
    texture = Image.new("RGBA", (4*w,3*h))
    for slot, tinted in enumerate(dyes_for(block)):
        texture.paste(tinted, ((slot%4)*w, (slot//4)*h))
    return texture


def ranged_atlas(preview):
    """13 rider blocks, then 6 carried strips and 5 pairs of shooting strips."""
    rows = len(RANGED_ROWS)
    w, h = W*N, H*rows
    body = Image.new("RGBA", (w,h))
    texture = Image.new("RGBA", (4*w,4*h))
    riders, overlays, shots = {}, {}, {}

    def checked(sheet, tile, row, col):
        bounds = tile.getbbox()
        if not bounds or min(bounds[0], bounds[1], W-bounds[2], H-bounds[3]) < 1:
            raise ValueError(f"Ranged frame {row}:{col} has no transparent gutter")
        block, strip = divmod(row, rows)
        sheet.paste(tile, (block%4*w + col*W, block//4*h + strip*H))

    start = (len(LIVERIES)+1)*rows
    for row, action in enumerate(RANGED_ROWS):
        unique = set()
        for col in range(N):
            rider = Frame(action,col,True)
            riders[row,col] = rider
            checked(body, rider.draw(), row, col)
            gear = Frame(action,col).bow(rider.shoulder)
            overlays[row,col] = gear
            checked(texture, gear, start+row, col)
            unique.add(Image.alpha_composite(rider.art, gear).tobytes())
        if len(unique) != N:
            raise ValueError(f"Repeated mounted frame in {RANGED_NAMES[row]}")
    texture.paste(body,(0,0))
    for slot, tinted in enumerate(dyes_for(body), start=1):
        texture.paste(tinted, ((slot%4)*w, (slot//4)*h))
    for anchor, shoulder in enumerate(SHOULDERS):
        for phase, pose in enumerate(("draw", "loose")):
            unique = set()
            for col in range(N):
                gear = Frame(3,col).bow(shoulder,pose)
                unique.add(gear.tobytes())
                shots[shoulder,pose,col] = gear
                checked(texture, gear, start+rows+anchor*2+phase, col)
            if len(unique) != N:
                raise ValueError(f"Repeated {pose} frame at {shoulder}")
    anchors = tuple(sorted({riders[row,col].shoulder for row in range(3) for col in range(N)}))
    if anchors != tuple(sorted(SHOULDERS)):
        raise ValueError(f"Bow anchors no longer align with the horse gaits: {anchors}")

    if preview:
        def proof(row, stride, pose=None, col=0):
            rider = riders[row,stride]
            gear = overlays[row,stride] if not pose else shots[rider.shoulder,pose,col]
            art = Image.alpha_composite(rider.art, gear)
            cell = Image.new("RGB",(W,H),"#b6c584")
            cell.paste(art, mask=art)
            return cell

        def gif(name, frames, ms):
            enlarged = [f.resize((W*8,H*8),Image.Resampling.NEAREST) for f in frames]
            enlarged[0].save(preview/(name+".gif"), save_all=True, append_images=enlarged[1:],
                             duration=ms, loop=0)

        contact = Image.new("RGB", (w,H*(rows+2)), "#b6c584")
        for row, name in enumerate(RANGED_NAMES):
            frames = [proof(row,i) for i in range(N)]
            gif(name, frames, DURATIONS[RANGED_ROWS[row]])
            for i, frame in enumerate(frames):
                contact.paste(frame, (i*W,row*H))
        for phase, pose in enumerate(("draw","loose")):
            for i in range(N):
                contact.paste(proof(0,0,pose,i), (i*W,(rows+phase)*H))
        for row, name in enumerate(("bow_shot","bow_shot_walk","bow_shot_canter")):
            frames = []
            durations = [50]*N + [40]*N + [50]*N
            t = 0
            for step, ms in enumerate(durations):
                stride = (t//DURATIONS[RANGED_ROWS[row]])%N
                pose = "draw" if step < N else "loose" if step < 2*N else None
                frames.append(proof(row,stride,pose,step%N))
                t += ms
            gif(name,frames,durations)
        contact.resize((w*4,contact.height*4),Image.Resampling.NEAREST).save(preview/"archery.png")
    return texture


def publish(path, image, check):
    if check:
        with Image.open(path) as current:
            if current.size != image.size or current.convert("RGBA").tobytes() != image.tobytes():
                raise ValueError(f"Run Tools/bake_cavalry.py to update {path.name}")
    else:
        image.save(path)


def bake(preview, check=False):
    unique = set()
    atlas = Image.new("RGBA", (W*N, H*len(NAMES)))
    if preview:
        preview.mkdir(exist_ok=True, parents=True)
    for action, name in enumerate(NAMES):
        frames = []
        for i in range(N):
            cell = Frame(action,i).draw()
            bounds = cell.getbbox()
            if not bounds or min(bounds[0], bounds[1], W - bounds[2], H - bounds[3]) < 1:
                raise ValueError(f"{name} {i} has no transparent gutter")
            pixels = cell.tobytes()
            if pixels in unique:
                raise ValueError(f"{name} {i} duplicates an existing frame")
            unique.add(pixels)
            atlas.paste(cell,(i*W,action*H))
            if preview:
                proof = Image.new("RGB",(W,H),"#b6c584")
                proof.paste(cell, mask=cell)
                frames.append(proof.resize((W*8,H*8),Image.Resampling.NEAREST))
        if preview:
            frames[0].save(preview/(name+".gif"),save_all=True,append_images=frames[1:],duration=DURATIONS[action],loop=0)
    output = Path(__file__).resolve().parents[1]/"Data"/"CK3Cavalry.png"
    publish(output, atlas, check)
    cloth = liveries(atlas)
    publish(output.with_name("CK3Liveries.png"), cloth, check)
    ranged = ranged_atlas(preview)
    publish(output.with_name("CK3RangedCavalry.png"), ranged, check)
    print(f"Ranged cavalry: 624 mounted poses + 128 bow overlays, {ranged.width} x {ranged.height}")
    print(f"{len(LIVERIES)} liveries x {len(MOUNTED_ROWS)*N} mounted poses, {cloth.width} x {cloth.height}")
    print(f"{len(unique)} original frames in {len(NAMES)} clips, {atlas.width} x {atlas.height}")
    if preview:
        proof = Image.new("RGB", atlas.size, "#b6c584")
        proof.paste(atlas, mask=atlas)
        proof.resize((atlas.width*3,atlas.height*3),Image.Resampling.NEAREST).save(preview/"atlas.png")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--preview", type=Path)
    parser.add_argument("--check", action="store_true",
                        help="Verify the bundled atlas without overwriting it")
    args = parser.parse_args()
    bake(args.preview, args.check)
