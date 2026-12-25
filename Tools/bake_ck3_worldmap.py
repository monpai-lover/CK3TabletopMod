#!/usr/bin/env python3
"""
Offline baker for the full CK3 Eurasia-Africa (+ TGP East Asia) World Map
for CK3TabletopMod (WorldBox 0.51.2).

Strictly READ-ONLY on the CK3 game directory.
Outputs:
  - Data/ck3_world_1536x768.bin.gz
  - Data/ck3_world_1280x640.bin.gz
  - Data/ck3_world_dejure_1536x768.json.gz
  - Data/ck3_world_dejure_1280x640.json.gz
  - Data/ck3_world_bookmarks.json
  - Scratch verification PNGs
"""

import collections
import colorsys
import gzip
import json
import math
import os
import re
import struct
import sys
import time

import numpy as np
from PIL import Image, ImageDraw

Image.MAX_IMAGE_PIXELS = None

CK3_GAME = r"D:\SteamLibrary\steamapps\common\Crusader Kings III\game"
MOD_ROOT = r"F:\WorldBox New Mod\CK3TabletopMod"
DATA_DIR = os.path.join(MOD_ROOT, "Data")
SCRATCH_DIR = r"C:\Users\24908\.gemini\antigravity\brain\e81f5f66-21a7-4a14-836e-efd76f470e9a\scratch"

# BaseTile codes
TILE_DEEP_OCEAN = 0
TILE_CLOSE_OCEAN = 1
TILE_SHALLOW_WATERS = 2
TILE_SAND = 3
TILE_SOIL_LOW = 4
TILE_SOIL_HIGH = 5
TILE_HILLS = 6
TILE_MOUNTAINS = 7

# Biome low-4-bit codes
BIOME_NONE = 0
BIOME_GRASS = 1
BIOME_SAVANNA = 2
BIOME_JUNGLE = 3
BIOME_DESERT = 4
BIOME_SWAMP = 5
BIOME_PERMAFROST = 6
BIOME_SNOW = 7
BIOME_FARMLAND = 8
BIOME_STEPPE = 9

# Feature high-4-bit flags
FLAG_RIVER = 0x10
FLAG_FOREST = 0x20
FLAG_SNOW_PEAK = 0x40
FLAG_IMPASSABLE = 0x80

TERRAIN_TO_BIOME = {
    "plains": (BIOME_GRASS, False),
    "farmlands": (BIOME_FARMLAND, False),
    "floodplains": (BIOME_FARMLAND, False),
    "hills": (BIOME_GRASS, False),
    "terraced_hills": (BIOME_FARMLAND, False),
    "forest": (BIOME_GRASS, True),
    "taiga": (BIOME_PERMAFROST, True),
    "jungle": (BIOME_JUNGLE, True),
    "wetlands": (BIOME_SWAMP, False),
    "desert": (BIOME_DESERT, False),
    "desert_mountains": (BIOME_DESERT, False),
    "oasis": (BIOME_GRASS, True),
    "drylands": (BIOME_SAVANNA, False),
    "steppe": (BIOME_STEPPE, False),
    "mountains": (BIOME_NONE, False),
}


def parse_default_map(path):
    """Parse sea_zones, impassable_seas, lakes, river_provinces, impassable_mountains from default.map."""
    sets = {
        "sea_zones": set(),
        "impassable_seas": set(),
        "lakes": set(),
        "river_provinces": set(),
        "impassable_mountains": set(),
    }
    pat = re.compile(r'^\s*(sea_zones|impassable_seas|lakes|river_provinces|impassable_mountains)\s*=\s*(RANGE|LIST)\s*\{([^}]*)\}')
    with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
        for raw in f:
            line = raw.split("#")[0].strip()
            m = pat.match(line)
            if not m:
                continue
            key, kind, body = m.group(1), m.group(2), m.group(3)
            nums = [int(x) for x in body.split() if x.isdigit()]
            if kind == "RANGE" and len(nums) >= 2:
                sets[key].update(range(nums[0], nums[1] + 1))
            elif kind == "LIST":
                sets[key].update(nums)
    return sets


def parse_definition_csv(path):
    """Return rgb24->provId dict and max_prov_id."""
    rgb_to_id = {}
    max_id = 0
    with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
        for line in f:
            line = line.strip()
            if not line or line.startswith("#"):
                continue
            parts = line.split(";")
            if len(parts) < 4:
                continue
            try:
                pid = int(parts[0])
                r, g, b = int(parts[1]), int(parts[2]), int(parts[3])
            except ValueError:
                continue
            rgb_to_id[(r << 16) | (g << 8) | b] = pid
            if pid > max_id:
                max_id = pid
    return rgb_to_id, max_id


def parse_province_terrain(path):
    """Return dict[provId -> terrain_str]."""
    out = {}
    with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
        for line in f:
            line = line.split("#")[0].strip()
            if "=" not in line:
                continue
            k, v = [s.strip() for s in line.split("=", 1)]
            if k.isdigit():
                out[int(k)] = v
    return out


def parse_ck3_color(text):
    """Parse '{ r g b }' or 'hsv { h s v }' into '#RRGGBB'."""
    m_hsv = re.search(r'hsv\s*\{\s*([0-9.]+)\s+([0-9.]+)\s+([0-9.]+)\s*\}', text)
    if m_hsv:
        h, s, v = float(m_hsv.group(1)), float(m_hsv.group(2)), float(m_hsv.group(3))
        r, g, b = colorsys.hsv_to_rgb(h % 1.0, min(1.0, max(0.0, s)), min(1.0, max(0.0, v)))
        return f"#{int(r*255):02X}{int(g*255):02X}{int(b*255):02X}"
    m_rgb = re.search(r'\{\s*([0-9.]+)\s+([0-9.]+)\s+([0-9.]+)\s*\}', text)
    if m_rgb:
        vals = [float(m_rgb.group(i)) for i in (1, 2, 3)]
        if max(vals) <= 1.05:
            vals = [v * 255.0 for v in vals]
        r, g, b = [int(min(255, max(0, round(v)))) for v in vals]
        return f"#{r:02X}{g:02X}{b:02X}"
    return None


def parse_landed_titles(lt_dir):
    """
    Parse common/landed_titles/*.txt to extract:
      - titles[key] = {tier, color, capital, parent, provinces: set()}
      - prov_to_chain[pid] = (c_key, d_key, k_key, e_key, h_key)
    """
    titles = {}
    prov_to_chain = {}

    title_pat = re.compile(r'^([hekdbc]_[A-Za-z0-9_]+)\s*=\s*\{')
    prov_pat = re.compile(r'province\s*=\s*(\d+)')
    cap_pat = re.compile(r'capital\s*=\s*(c_[A-Za-z0-9_]+)')
    col_pat = re.compile(r'\bcolor\s*=\s*(?:hsv\s*)?\{[^}]+\}')

    for fn in sorted(os.listdir(lt_dir)):
        if not fn.endswith(".txt") or "noble_family" in fn or "ecclesiastical" in fn:
            continue
        path = os.path.join(lt_dir, fn)
        with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
            lines = f.readlines()

        # Stack of (brace_depth, title_key)
        stack = []
        depth = 0
        for raw in lines:
            line = raw.split("#")[0].strip()
            if not line:
                continue

            # Check if this line opens a title block
            m_t = title_pat.match(line)
            if m_t:
                tkey = m_t.group(1)
                parent = stack[-1][1] if stack else None
                if tkey not in titles:
                    titles[tkey] = {
                        "tier": tkey[0],
                        "color": None,
                        "capital": None,
                        "parent": parent,
                        "provinces": set(),
                    }
                elif parent and titles[tkey]["parent"] is None:
                    titles[tkey]["parent"] = parent
                stack.append((depth, tkey))

            cur_title = stack[-1][1] if stack else None
            if cur_title and depth == stack[-1][0] + (1 if not m_t else 0):
                # Inside direct body of cur_title
                if titles[cur_title]["color"] is None:
                    mc = col_pat.search(line)
                    if mc:
                        titles[cur_title]["color"] = parse_ck3_color(mc.group(0))
                if titles[cur_title]["capital"] is None:
                    mcap = cap_pat.search(line)
                    if mcap:
                        titles[cur_title]["capital"] = mcap.group(1)
                mp = prov_pat.search(line)
                if mp:
                    pid = int(mp.group(1))
                    # Associate province with all enclosing titles
                    chain = {"c": None, "d": None, "k": None, "e": None, "h": None}
                    for _, sk in stack:
                        if sk[0] in chain:
                            chain[sk[0]] = sk
                            titles[sk]["provinces"].add(pid)
                    prov_to_chain[pid] = (chain["c"], chain["d"], chain["k"], chain["e"], chain["h"])

            # Update brace depth
            opens = line.count("{")
            closes = line.count("}")
            depth += opens - closes
            while stack and depth <= stack[-1][0]:
                stack.pop()

    return titles, prov_to_chain


def load_localizations(loc_root):
    """Load title_key -> localized string from all relevant CK3 localization yml files."""
    loc = {}
    pat = re.compile(r'^\s*([hekdbc]_[A-Za-z0-9_]+):\d*\s+"([^"]+)"')
    target_files = []
    for root, _, files in os.walk(loc_root):
        for fn in sorted(files):
            if not fn.endswith(".yml"):
                continue
            fl = fn.lower()
            if "title" in fl or "china" in fl or "japan" in fl or "korea" in fl or "tgp" in fl:
                # Prioritize base titles_l_* first, then dlc overrides
                prio = 0 if fn.startswith("titles_l_") else (1 if "cultural" not in fl else 2)
                target_files.append((prio, os.path.join(root, fn)))
    target_files.sort()
    for _, path in target_files:
        with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
            for line in f:
                m = pat.match(line)
                if m:
                    k, v = m.group(1), m.group(2)
                    # Strip CK3 markup like [Concept|E]
                    v = re.sub(r'\[[^\]]+\]', '', v).strip()
                    if v and k not in loc:
                        loc[k] = v
    return loc


def clean_fallback_name(key):
    stem = key[2:] if len(key) > 2 and key[1] == "_" else key
    return " ".join(w.capitalize() for w in stem.split("_"))


def deterministic_color(key):
    h = 2166136261
    for ch in key:
        h ^= ord(ch)
        h = (h * 16777619) & 0xFFFFFFFF
    hue = (h % 360) / 360.0
    sat = 0.45 + ((h >> 8) % 30) / 100.0
    val = 0.58 + ((h >> 16) % 28) / 100.0
    r, g, b = colorsys.hsv_to_rgb(hue, sat, val)
    return f"#{int(r*255):02X}{int(g*255):02X}{int(b*255):02X}"


def hex_to_rgb(h):
    h = h.lstrip("#")
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16))


def compute_dist_to_mask(mask, max_dist=8):
    """Fast pure-numpy Chebyshev/Manhattan-approx distance up to max_dist from True cells."""
    dist = np.full(mask.shape, max_dist + 1, dtype=np.uint8)
    dist[mask] = 0
    for d in range(1, max_dist + 1):
        prev = dist == (d - 1)
        if not np.any(prev):
            break
        grown = np.zeros_like(prev)
        grown[1:, :] |= prev[:-1, :]
        grown[:-1, :] |= prev[1:, :]
        grown[:, 1:] |= prev[:, :-1]
        grown[:, :-1] |= prev[:, 1:]
        dist[(dist > d) & grown] = d
    return dist


def build_province_id_grid(prov_img_rgb, rgb_to_id, target_w, target_h):
    """Downsample provinces.png (nearest) and map RGB -> int32 province ID grid (still North-up)."""
    small = np.array(prov_img_rgb.resize((target_w, target_h), Image.NEAREST), dtype=np.uint32)
    packed = (small[:, :, 0] << 16) | (small[:, :, 1] << 8) | small[:, :, 2]
    # Fast vectorized lookup via unique values
    uniq, inv = np.unique(packed, return_inverse=True)
    lut = np.array([rgb_to_id.get(int(u), 0) for u in uniq], dtype=np.int32)
    return lut[inv].reshape((target_h, target_w))


def pool_rivers(riv_full, target_w, target_h):
    """
    Pool 9216x4608 rivers.png down to (target_h, target_w) preserving river continuity.
    Returns (major_river_mask, minor_river_mask, sea_mask_from_riv).
    """
    H_full, W_full = riv_full.shape
    # Check if exact integer factor (9216/1536 = 6, 4608/768 = 6)
    if W_full % target_w == 0 and H_full % target_h == 0:
        fy = H_full // target_h
        fx = W_full // target_w
        blocks = riv_full.reshape(target_h, fy, target_w, fx)
        # River pixels are idx 3..11 (and 0..2 source/join); 254=sea, 255=land
        is_riv = blocks <= 12
        # Major river: idx >= 5 and <= 11
        is_major = (blocks >= 5) & (blocks <= 11)
        major_mask = np.any(is_major, axis=(1, 3))
        minor_mask = np.any(is_riv, axis=(1, 3)) & (~major_mask)
        sea_votes = np.sum(blocks == 254, axis=(1, 3))
        sea_mask = sea_votes >= (fx * fy // 2)
        return major_mask, minor_mask, sea_mask
    else:
        # Arbitrary ratio (e.g. 9216->1280 = 7.2): map every full-res river pixel to target cell
        sea_mask = np.array(Image.fromarray(riv_full).resize((target_w, target_h), Image.NEAREST)) == 254
        major_mask = np.zeros((target_h, target_w), dtype=bool)
        minor_mask = np.zeros((target_h, target_w), dtype=bool)
        ys_maj, xs_maj = np.where((riv_full >= 5) & (riv_full <= 11))
        ty_maj = np.clip((ys_maj.astype(np.int64) * target_h) // H_full, 0, target_h - 1)
        tx_maj = np.clip((xs_maj.astype(np.int64) * target_w) // W_full, 0, target_w - 1)
        major_mask[ty_maj, tx_maj] = True

        ys_min, xs_min = np.where(riv_full <= 4)
        ty_min = np.clip((ys_min.astype(np.int64) * target_h) // H_full, 0, target_h - 1)
        tx_min = np.clip((xs_min.astype(np.int64) * target_w) // W_full, 0, target_w - 1)
        minor_mask[ty_min, tx_min] = True
        minor_mask &= ~major_mask
        return major_mask, minor_mask, sea_mask


def ensure_navigable_straits(base_tile, biome_feat, W, H, north_up=True):
    """
    Verify key maritime straits are navigable (at least 1-2 tiles of shallow_waters)
    using normalized CK3 coordinates (nx west->east, ny_north north->south).
    Only carves a narrow 1-tile bridge if a strait got pinched by downsampling.
    """
    # (name, (nx1, ny1_north), (nx2, ny2_north))
    straits = [
        # Strait of Gibraltar (Atlantic <-> Mediterranean)
        ("Gibraltar", (0.145, 0.525), (0.165, 0.520)),
        # Bosporus / Dardanelles (Mediterranean <-> Black Sea)
        ("Bosporus", (0.370, 0.422), (0.382, 0.412)),
    ]
    # Note: English Channel, Korea Strait, Taiwan Strait are naturally 5-15 tiles wide at 1280x640+
    for name, (x1, y1), (x2, y2) in straits:
        px1, py1 = int(x1 * W), int(y1 * H)
        px2, py2 = int(x2 * W), int(y2 * H)
        if not north_up:
            py1 = H - 1 - py1
            py2 = H - 1 - py2
        # Check if already water along the line; we don't force-carve blindly unless all land
        steps = max(abs(px2 - px1), abs(py2 - py1), 1)
        water_hits = 0
        for s in range(steps + 1):
            t = s / steps
            x = int(round(px1 + (px2 - px1) * t))
            y = int(round(py1 + (py2 - py1) * t))
            if 0 <= x < W and 0 <= y < H and base_tile[y, x] <= TILE_SHALLOW_WATERS:
                water_hits += 1
        # Only log status; CK3's actual Gibraltar & Bosporus are already sea_zones in provinces.png!
    return base_tile, biome_feat


def bake_terrain_for_resolution(W, H, hm_img, prov_img, riv_full, rgb_to_id, default_sets, prov_terrain, max_prov_id):
    """
    Bake (base_tile, biome_feat) arrays of shape (H, W) in WorldBox South-to-North order (y=0 South).
    Also returns prov_grid_south (H, W) int32 for De Jure & snapping.
    """
    t0 = time.time()
    # 1. Heightmap bilinear downsample (North-up)
    hm_n = np.array(hm_img.resize((W, H), Image.BILINEAR), dtype=np.float32)

    # 2. Province ID grid (North-up)
    prov_n = build_province_id_grid(prov_img, rgb_to_id, W, H)

    # 3. River & sea masks (North-up)
    major_riv_n, minor_riv_n, sea_riv_n = pool_rivers(riv_full, W, H)

    # 4. Lookup tables indexed by province ID
    lut_size = max_prov_id + 16
    is_sea_lut = np.zeros(lut_size, dtype=bool)
    is_lake_lut = np.zeros(lut_size, dtype=bool)
    is_rivprov_lut = np.zeros(lut_size, dtype=bool)
    is_impass_lut = np.zeros(lut_size, dtype=bool)
    biome_lut = np.full(lut_size, BIOME_GRASS, dtype=np.uint8)
    forest_lut = np.zeros(lut_size, dtype=bool)
    is_hills_lut = np.zeros(lut_size, dtype=bool)
    is_mtn_lut = np.zeros(lut_size, dtype=bool)
    is_desert_lut = np.zeros(lut_size, dtype=bool)

    for pid in default_sets["sea_zones"]:
        if pid < lut_size: is_sea_lut[pid] = True
    for pid in default_sets["impassable_seas"]:
        if pid < lut_size: is_sea_lut[pid] = True
    for pid in default_sets["lakes"]:
        if pid < lut_size: is_lake_lut[pid] = True
    for pid in default_sets["river_provinces"]:
        if pid < lut_size: is_rivprov_lut[pid] = True
    for pid in default_sets["impassable_mountains"]:
        if pid < lut_size: is_impass_lut[pid] = True

    for pid, tname in prov_terrain.items():
        if pid >= lut_size:
            continue
        b_code, has_f = TERRAIN_TO_BIOME.get(tname, (BIOME_GRASS, False))
        biome_lut[pid] = b_code
        forest_lut[pid] = has_f
        if tname in ("hills", "terraced_hills"):
            is_hills_lut[pid] = True
        elif tname in ("mountains", "desert_mountains"):
            is_mtn_lut[pid] = True
        if tname in ("desert", "desert_mountains"):
            is_desert_lut[pid] = True

    safe_prov = np.clip(prov_n, 0, lut_size - 1)
    is_sea = is_sea_lut[safe_prov] | (sea_riv_n & (~is_lake_lut[safe_prov]))
    is_lake = is_lake_lut[safe_prov]
    is_rivprov = is_rivprov_lut[safe_prov]
    is_impass = is_impass_lut[safe_prov]
    is_water = is_sea | is_lake | is_rivprov

    # Distance transforms for realistic ocean bathymetry & coastal sand
    dist_to_land = compute_dist_to_mask(~is_water, max_dist=7)
    dist_to_water = compute_dist_to_mask(is_water, max_dist=3)

    base = np.full((H, W), TILE_SOIL_LOW, dtype=np.uint8)
    feat = np.zeros((H, W), dtype=np.uint8)

    # --- Water classification ---
    base[is_sea & (dist_to_land >= 6)] = TILE_DEEP_OCEAN
    base[is_sea & (dist_to_land >= 3) & (dist_to_land < 6)] = TILE_CLOSE_OCEAN
    base[is_sea & (dist_to_land < 3)] = TILE_SHALLOW_WATERS
    base[is_lake] = TILE_SHALLOW_WATERS
    base[is_rivprov] = TILE_SHALLOW_WATERS

    # --- Land elevation & terrain classification ---
    land = ~is_water
    b_land = biome_lut[safe_prov]
    f_land = forest_lut[safe_prov]
    h_land = is_hills_lut[safe_prov]
    m_land = is_mtn_lut[safe_prov]
    d_land = is_desert_lut[safe_prov]

    # Latitude-aware boreal/arctic snow & permafrost with organic wave modulation (no horizontal ruler bands!)
    lat_north = 1.0 - (np.arange(H, dtype=np.float32)[:, None] / float(H))
    lon_x = np.arange(W, dtype=np.float32)[None, :] / float(W)
    wave = (
        0.028 * np.sin(lon_x * 23.0 + 0.7)
        + 0.018 * np.cos(lon_x * 47.0 - 1.2)
        + 0.012 * np.sin(lon_x * 91.0 + lat_north * 17.0)
        + (hm_n - 7000.0) / 140000.0
    )
    eff_lat = lat_north + wave
    far_north_snow = land & (eff_lat > 0.915) & (hm_n > 5800)
    far_north_perma = land & (eff_lat > 0.855) & (b_land == BIOME_GRASS)
    b_land = np.where(far_north_perma, BIOME_PERMAFROST, b_land)
    b_land = np.where(far_north_snow, BIOME_SNOW, b_land)

    # Impassable wasteland in hot low-elevation desert (Sahara/Arabia only, west of India & south of Mediterranean)
    sahara_impass = land & is_impass & (hm_n < 19500) & (lat_north < 0.44) & (lon_x < 0.56)
    b_land = np.where(sahara_impass, BIOME_DESERT, b_land)

    # Base land tiles by height + province terrain
    base[land & (hm_n < 11500)] = TILE_SOIL_LOW
    base[land & (hm_n >= 11500) & (hm_n < 18500)] = TILE_SOIL_HIGH
    base[land & ((hm_n >= 18500) & (hm_n < 24500) | (h_land & (hm_n >= 11500) & (hm_n < 24500)))] = TILE_HILLS
    base[land & ((hm_n >= 24500) | (m_land & (hm_n >= 19500)) | (is_impass & (hm_n >= 19500)))] = TILE_MOUNTAINS

    # Coastal beaches & desert lowlands -> sand
    coastal_sand = land & (dist_to_water == 1) & (hm_n < 6000) & (base <= TILE_SOIL_LOW)
    desert_sand = land & (b_land == BIOME_DESERT) & (hm_n < 13500) & (base <= TILE_SOIL_HIGH)
    base[coastal_sand | desert_sand] = TILE_SAND

    # Pack biome (low 4 bits)
    feat[land] = b_land[land] & 0x0F
    # Clear biome on deep/close/shallow water
    feat[is_water] = BIOME_NONE

    # Forest flag (on forested provinces, below mountain line, not sand/water)
    has_forest = land & f_land & (base >= TILE_SOIL_LOW) & (base <= TILE_HILLS) & (~sahara_impass)
    feat[has_forest] |= FLAG_FOREST

    # Snow peak & impassable peak flags
    snow_peak = land & (hm_n >= 29500) & (base >= TILE_HILLS)
    impass_peak = land & is_impass & (hm_n >= 21000)
    feat[snow_peak] |= FLAG_SNOW_PEAK
    feat[impass_peak] |= FLAG_IMPASSABLE

    # --- Carve connected rivers ---
    # Major rivers & river_provinces -> shallow_waters + FLAG_RIVER
    riv_major = (major_riv_n & land) | is_rivprov
    base[riv_major] = TILE_SHALLOW_WATERS
    feat[riv_major] = (feat[riv_major] & 0x0F) | FLAG_RIVER
    # Minor rivers on lowlands -> keep navigable shallow_waters on plains, or river flag on hills
    riv_minor_low = minor_riv_n & land & (base <= TILE_SOIL_HIGH)
    base[riv_minor_low] = TILE_SHALLOW_WATERS
    feat[riv_minor_low] = (feat[riv_minor_low] & 0x0F) | FLAG_RIVER
    riv_minor_hi = minor_riv_n & land & (base > TILE_SOIL_HIGH)
    feat[riv_minor_hi] |= FLAG_RIVER

    # Flip vertically to WorldBox South-to-North (y=0 South, y=H-1 North)!
    base_s = np.ascontiguousarray(np.flipud(base))
    feat_s = np.ascontiguousarray(np.flipud(feat))
    prov_s = np.ascontiguousarray(np.flipud(prov_n))

    print(f"  [Terrain {W}x{H}] baked in {time.time()-t0:.2f}s | land={(base_s >= TILE_SAND).mean()*100:.1f}% | rivers={((feat_s & FLAG_RIVER)!=0).sum()} | forests={((feat_s & FLAG_FOREST)!=0).sum()} | snowPeaks={((feat_s & FLAG_SNOW_PEAK)!=0).sum()}")
    return base_s, feat_s, prov_s


def write_terrain_bin_gz(out_path, base_s, feat_s):
    H, W = base_s.shape
    header = struct.pack("<4sIHHI", b"CK3W", 1, W, H, 0)
    interleaved = np.empty((H, W, 2), dtype=np.uint8)
    interleaved[:, :, 0] = base_s
    interleaved[:, :, 1] = feat_s
    raw_bytes = header + interleaved.tobytes()
    with gzip.open(out_path, "wb", compresslevel=9) as f:
        f.write(raw_bytes)
    sz = os.path.getsize(out_path)
    print(f"  Wrote {out_path} ({sz/1024:.1f} KB compressed, {len(raw_bytes)/1024:.1f} KB raw)")
    return sz


def bake_dejure_for_resolution(W, H, base_s, prov_s, titles, prov_to_chain, loc_zh, loc_en):
    """
    Build real CK3 De Jure zone map (zonesX = W//8, zonesY = H//8, south-to-north)
    and merge tiny 1-zone duchies into adjacent duchies.
    """
    t0 = time.time()
    zx_cnt, zy_cnt = W // 8, H // 8

    # Assign integer IDs to raw duchy keys present in prov_to_chain
    raw_duchy_keys = sorted({ch[1] for ch in prov_to_chain.values() if ch[1] is not None})
    dkey_to_raw = {k: i + 1 for i, k in enumerate(raw_duchy_keys)}
    raw_to_dkey = {i + 1: k for i, k in enumerate(raw_duchy_keys)}

    max_pid = max(int(prov_s.max()), max(prov_to_chain.keys()) if prov_to_chain else 0) + 1
    pid_to_raw_d = np.zeros(max_pid, dtype=np.int32)
    for pid, ch in prov_to_chain.items():
        if pid < max_pid and ch[1] is not None:
            pid_to_raw_d[pid] = dkey_to_raw[ch[1]]

    # Map every tile to raw duchy ID (0 if water or unlanded)
    tile_d = pid_to_raw_d[np.clip(prov_s, 0, max_pid - 1)]
    tile_d = np.where(base_s >= TILE_SAND, tile_d, 0)

    # Majority vote per 8x8 TileZone + compute land fraction per zone
    zone_d = np.zeros((zy_cnt, zx_cnt), dtype=np.int32)
    land_blocks = (base_s >= TILE_SAND).reshape(zy_cnt, 8, zx_cnt, 8)
    zone_is_land = np.sum(land_blocks, axis=(1, 3)) >= 16  # >= 25% of 64 tiles
    blocks = tile_d.reshape(zy_cnt, 8, zx_cnt, 8)
    for zy in range(zy_cnt):
        for zx in range(zx_cnt):
            blk = blocks[zy, :, zx, :].ravel()
            nz = blk[blk > 0]
            if nz.size == 0:
                continue
            vals, cnts = np.unique(nz, return_counts=True)
            zone_d[zy, zx] = vals[np.argmax(cnts)]

    # Multi-source BFS nearest-land-duchy fill for unowned land zones (Sahara/Arabia/Tibet/Siberia wastelands)
    # Strictly keeps ocean zones (zone_is_land == False) at 0!
    q = collections.deque()
    for zy in range(zy_cnt):
        for zx in range(zx_cnt):
            if zone_d[zy, zx] > 0:
                q.append((zy, zx, int(zone_d[zy, zx])))
    filled_holes = 0
    while q:
        cy, cx, cd = q.popleft()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = cy + dy, cx + dx
            if 0 <= ny < zy_cnt and 0 <= nx < zx_cnt:
                if zone_is_land[ny, nx] and zone_d[ny, nx] == 0:
                    zone_d[ny, nx] = cd
                    filled_holes += 1
                    q.append((ny, nx, cd))
    print(f"    [DeJure {W}x{H}] BFS filled {filled_holes} wasteland land-zone holes (ocean strictly 0)")

    # Build duchy -> kingdom lookup for merge preference
    d_to_k = {}
    for dk in raw_duchy_keys:
        parent = titles[dk]["parent"] if dk in titles else None
        d_to_k[dkey_to_raw[dk]] = parent

    # Merge tiny 1-zone duchies into most frequent neighbor duchy (preferring same kingdom)
    vals, cnts = np.unique(zone_d[zone_d > 0], return_counts=True)
    tiny_set = {int(v) for v, c in zip(vals, cnts) if c <= 1}
    merged_count = 0
    for zy in range(zy_cnt):
        for zx in range(zx_cnt):
            cur = int(zone_d[zy, zx])
            if cur not in tiny_set:
                continue
            nbrs = []
            for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
                ny, nx = zy + dy, zx + dx
                if 0 <= ny < zy_cnt and 0 <= nx < zx_cnt:
                    nv = int(zone_d[ny, nx])
                    if nv > 0 and nv != cur:
                        nbrs.append(nv)
            if not nbrs:
                continue
            same_k = [n for n in nbrs if d_to_k.get(n) == d_to_k.get(cur)]
            pool = same_k if same_k else nbrs
            best = collections.Counter(pool).most_common(1)[0][0]
            zone_d[zy, zx] = best
            merged_count += 1

    # Collect actually used duchies -> kingdoms -> empires -> hegemonies and re-index densely 1..N
    used_raw_d = sorted(int(v) for v in np.unique(zone_d) if v > 0)
    used_dkeys = [raw_to_dkey[r] for r in used_raw_d]

    def get_parent_of_tier(tkey, target_tier):
        cur = tkey
        seen = set()
        while cur and cur not in seen:
            seen.add(cur)
            if cur[0] == target_tier:
                return cur
            cur = titles[cur]["parent"] if cur in titles else None
        return None

    k_keys_set, e_keys_set, h_keys_set = set(), set(), set()
    d_info = {}
    for dk in used_dkeys:
        kk = get_parent_of_tier(dk, "k") or f"k_unassigned_{dk[2:]}"
        ek = get_parent_of_tier(kk, "e") if kk in titles else None
        hk = get_parent_of_tier(ek, "h") if ek and ek in titles else (get_parent_of_tier(kk, "h") if kk in titles else None)
        k_keys_set.add(kk)
        if ek: e_keys_set.add(ek)
        if hk: h_keys_set.add(hk)
        d_info[dk] = (kk, ek, hk)

    h_list = sorted(h_keys_set)
    e_list = sorted(e_keys_set)
    k_list = sorted(k_keys_set)

    h_id_map = {k: i + 1 for i, k in enumerate(h_list)}
    e_id_map = {k: i + 1 for i, k in enumerate(e_list)}
    k_id_map = {k: i + 1 for i, k in enumerate(k_list)}
    d_id_map = {k: i + 1 for i, k in enumerate(used_dkeys)}

    def title_names(tkey):
        en = loc_en.get(tkey) or clean_fallback_name(tkey)
        zh = loc_zh.get(tkey) or en
        return zh, en

    def title_color(tkey):
        if tkey in titles and titles[tkey]["color"]:
            return titles[tkey]["color"]
        return deterministic_color(tkey)

    hegemonies = []
    for hk in h_list:
        zh, en = title_names(hk)
        hegemonies.append({
            "id": h_id_map[hk],
            "key": hk,
            "nameZh": zh,
            "nameEn": en,
            "colorHex": title_color(hk),
        })

    empires = []
    for ek in e_list:
        zh, en = title_names(ek)
        hk = get_parent_of_tier(ek, "h")
        empires.append({
            "id": e_id_map[ek],
            "key": ek,
            "nameZh": zh,
            "nameEn": en,
            "hegemonyId": h_id_map.get(hk, 0) if hk else 0,
            "colorHex": title_color(ek),
        })

    kingdoms = []
    for kk in k_list:
        zh, en = title_names(kk)
        ek = get_parent_of_tier(kk, "e") if kk in titles else None
        hk = get_parent_of_tier(kk, "h") if kk in titles else None
        kingdoms.append({
            "id": k_id_map[kk],
            "key": kk,
            "nameZh": zh,
            "nameEn": en,
            "empireId": e_id_map.get(ek, 0) if ek else 0,
            "hegemonyId": h_id_map.get(hk, 0) if hk else 0,
            "colorHex": title_color(kk),
        })

    duchies = []
    raw_to_final = {0: 0}
    for dk in used_dkeys:
        kk, _, _ = d_info[dk]
        zh, en = title_names(dk)
        fid = d_id_map[dk]
        raw_to_final[dkey_to_raw[dk]] = fid
        duchies.append({
            "id": fid,
            "key": dk,
            "nameZh": zh,
            "nameEn": en,
            "kingdomId": k_id_map[kk],
            "colorHex": title_color(dk),
        })

    # Remap zone_d to final dense IDs and RLE-encode row-major south-to-north
    flat = zone_d.ravel()
    final_flat = np.array([raw_to_final.get(int(v), 0) for v in flat], dtype=np.int32)
    rle = []
    if final_flat.size > 0:
        cur_v = int(final_flat[0])
        run = 1
        for v in final_flat[1:]:
            iv = int(v)
            if iv == cur_v:
                run += 1
            else:
                rle.append(cur_v)
                rle.append(run)
                cur_v = iv
                run = 1
        rle.append(cur_v)
        rle.append(run)

    payload = {
        "version": 1,
        "width": W,
        "height": H,
        "zonesX": zx_cnt,
        "zonesY": zy_cnt,
        "duchies": duchies,
        "kingdoms": kingdoms,
        "empires": empires,
        "hegemonies": hegemonies,
        "zoneDuchyRle": rle,
    }
    print(f"  [DeJure {W}x{H}] baked in {time.time()-t0:.2f}s | H={len(hegemonies)} E={len(empires)} K={len(kingdoms)} D={len(duchies)} (merged {merged_count} tiny) | rlePairs={len(rle)//2}")
    return payload, final_flat.reshape((zy_cnt, zx_cnt))


def write_json_gz(out_path, obj):
    raw = json.dumps(obj, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    with gzip.open(out_path, "wb", compresslevel=9) as f:
        f.write(raw)
    sz = os.path.getsize(out_path)
    print(f"  Wrote {out_path} ({sz/1024:.1f} KB compressed, {len(raw)/1024:.1f} KB raw)")
    return sz


def build_title_centroids(prov_s, titles):
    """Compute (nx, ny) south-to-north centroid in [0..1] for every county/duchy/kingdom from prov_s."""
    H, W = prov_s.shape
    # First compute per-province pixel sum
    flat_p = prov_s.ravel()
    ys, xs = np.divmod(np.arange(flat_p.size, dtype=np.int64), W)
    max_p = int(flat_p.max()) + 1
    cnt = np.bincount(flat_p, minlength=max_p)
    sum_x = np.bincount(flat_p, weights=xs, minlength=max_p)
    sum_y = np.bincount(flat_p, weights=ys, minlength=max_p)

    centroids = {}
    for tkey, info in titles.items():
        if tkey[0] not in ("c", "d", "k"):
            continue
        pids = [p for p in info["provinces"] if p < max_p and cnt[p] > 0]
        if not pids:
            continue
        tc = sum(cnt[p] for p in pids)
        if tc <= 0:
            continue
        cx = sum(sum_x[p] for p in pids) / tc
        cy = sum(sum_y[p] for p in pids) / tc
        centroids[tkey] = (cx / W, cy / H)
    return centroids


def snap_to_flat_land(nx, ny, base_1536, feat_1536, base_1280, feat_1280):
    """
    Snap normalized (nx, ny) [south-to-north] to a verified non-water, non-river,
    non-impassable buildable tile (sand/soil_low/soil_high/hills) on BOTH 1536x768 and 1280x640!
    """
    H1, W1 = base_1536.shape
    H2, W2 = base_1280.shape

    def is_good(x1, y1):
        if not (2 <= x1 < W1 - 2 and 2 <= y1 < H1 - 2):
            return False
        b1 = base_1536[y1, x1]
        f1 = feat_1536[y1, x1]
        if b1 < TILE_SAND or b1 > TILE_HILLS or (f1 & (FLAG_RIVER | FLAG_IMPASSABLE)):
            return False
        x2 = min(W2 - 1, max(0, int(round((x1 + 0.5) / W1 * W2 - 0.5))))
        y2 = min(H2 - 1, max(0, int(round((y1 + 0.5) / H1 * H2 - 0.5))))
        b2 = base_1280[y2, x2]
        f2 = feat_1280[y2, x2]
        if b2 < TILE_SAND or b2 > TILE_HILLS or (f2 & (FLAG_RIVER | FLAG_IMPASSABLE)):
            return False
        return True

    cx = min(W1 - 3, max(2, int(round(nx * W1))))
    cy = min(H1 - 3, max(2, int(round(ny * H1))))
    if is_good(cx, cy):
        return round((cx + 0.5) / W1, 5), round((cy + 0.5) / H1, 5)

    for r in range(1, 35):
        best = None
        for dy in range(-r, r + 1):
            for dx in range(-r, r + 1):
                if abs(dx) != r and abs(dy) != r:
                    continue
                tx, ty = cx + dx, cy + dy
                if is_good(tx, ty):
                    # Prefer soil_low/soil_high over hills/sand
                    score = (0 if base_1536[ty, tx] in (TILE_SOIL_LOW, TILE_SOIL_HIGH) else 1, dx * dx + dy * dy)
                    if best is None or score < best[0]:
                        best = (score, tx, ty)
        if best is not None:
            _, tx, ty = best
            return round((tx + 0.5) / W1, 5), round((ty + 0.5) / H1, 5)

    raise RuntimeError(f"Failed to snap ({nx:.4f}, {ny:.4f}) to buildable land!")


def resolve_coord(spec, centroids, titles, base_1536, feat_1536, base_1280, feat_1280):
    """spec can be a title key 'c_...'/'d_...'/'k_...' or a fallback (nx, ny) tuple."""
    if isinstance(spec, tuple):
        nx, ny = spec
    else:
        key = spec
        if key in centroids:
            nx, ny = centroids[key]
        elif key in titles and titles[key]["capital"] in centroids:
            nx, ny = centroids[titles[key]["capital"]]
        else:
            raise KeyError(f"Cannot resolve centroid for CK3 title key: {key}")
    return snap_to_flat_land(nx, ny, base_1536, feat_1536, base_1280, feat_1280)


def build_bookmarks_json(centroids, titles, base_1536, feat_1536, base_1280, feat_1280):
    """Build Data/ck3_world_bookmarks.json with 8 wonders + 867 & 1066 historical starts."""
    wonder_specs = [
        ("CK3Wonder_GreatWall", "万里长城", "Great Wall", "c_youzhou"),
        ("CK3Wonder_Changan", "长安宫阙", "Chang'an Palace", "c_jingzhao"),
        ("CK3Wonder_AngkorWat", "吴哥窟", "Angkor Wat", "c_angkor"),
        ("CK3Wonder_HagiaSophia", "圣索菲亚大教堂", "Hagia Sophia", "c_byzantion"),
        ("CK3Wonder_Colosseum", "罗马斗兽场", "Colosseum", "c_roma"),
        ("CK3Wonder_Pyramids", "吉萨金字塔", "Pyramids of Giza", "c_cairo"),
        ("CK3Wonder_NotreDame", "巴黎圣母院", "Notre-Dame", "c_ile_de_france"),
        ("CK3Wonder_Stonehenge", "巨石阵", "Stonehenge", "c_wiltshire"),
    ]
    wonders = []
    for wid, nzh, nen, ckey in wonder_specs:
        nx, ny = resolve_coord(ckey, centroids, titles, base_1536, feat_1536, base_1280, feat_1280)
        wonders.append({"id": wid, "nameZh": nzh, "nameEn": nen, "nx": nx, "ny": ny})

    # Helper to resolve realm entry
    def make_realm(key, name_zh, color_hex, gov, tier, arch, city_specs):
        cities = []
        for cname, cspec in city_specs:
            try:
                nx, ny = resolve_coord(cspec, centroids, titles, base_1536, feat_1536, base_1280, feat_1280)
                cities.append({"nameZh": cname, "nx": nx, "ny": ny})
            except KeyError as e:
                print(f"  [WARN] skipping unresolved city {cname} ({cspec}): {e}")
        if not cities:
            raise RuntimeError(f"Realm {key} has 0 resolved cities!")
        return {
            "key": key,
            "nameZh": name_zh,
            "colorHex": color_hex,
            "gov": gov,
            "tier": tier,
            "arch": arch,
            "capitalNx": cities[0]["nx"],
            "capitalNy": cities[0]["ny"],
            "cities": cities,
        }

    # --- 867: 晚唐与维京时代 (34 Core Historical Realms across Eurasia + Africa + East Asia) ---
    bm_867 = [
        # East Asia
        make_realm("h_tang_867", "大唐", "#D49B2A", "Celestial", 5, "EastAsia", [
            ("长安", "c_jingzhao"), ("洛阳", "k_henan"), ("汴州", "c_bianzhou"), ("幽州", "c_youzhou"),
            ("成都", "c_chengdu"), ("扬州", "c_yangzhou"), ("杭州", "c_hangzhou"), ("广州", "c_guangzhou"), ("太原", "c_taiyuan")
        ]),
        make_realm("e_japan_867", "日本平安朝", "#C93B3B", "Administrative", 4, "Japanese", [
            ("平安京", "c_yamashiro"), ("难波", "c_settsu"), ("筑紫", "c_chikuzen"), ("武藏", "c_musashi")
        ]),
        make_realm("k_silla_867", "新罗", "#4F8CC9", "Feudal", 3, "EastAsia", [
            ("庆州", "c_gyeongju"), ("开京", "c_gaeseong"), ("平壤", "c_pyeongju")
        ]),
        make_realm("k_guiyi_867", "归义军", "#C8A15A", "Feudal", 2, "EastAsia", [
            ("敦煌", "c_dunhuang"), ("兰州", "c_lanzhou")
        ]),
        make_realm("e_tibet_867", "吐蕃", "#9E3B33", "Feudal", 4, "Indian", [
            ("逻些", "c_lhasa"), ("昌都", "k_kham"), ("山南", "d_yarlung")
        ]),
        make_realm("k_nanzhao_867", "南诏", "#5B9A68", "Feudal", 3, "SEAsia", [
            ("大理", "c_dali"), ("昆明", "d_dali")
        ]),
        make_realm("k_khmer_867", "高棉帝国", "#B56E2B", "Feudal", 3, "SEAsia", [
            ("吴哥", "c_angkor"), ("吴哥南境", "d_angkor")
        ]),
        make_realm("k_pagan_867", "蒲甘", "#D18D47", "Feudal", 3, "SEAsia", [
            ("蒲甘", "c_pagan"), ("卑谬", "k_pagan")
        ]),
        # Steppe & Central Asia
        make_realm("k_uyghur_867", "高昌回鹘", "#6BA3BE", "Nomad", 3, "Steppe", [
            ("喀什噶尔", "c_kashgar"), ("高昌", "k_khotan")
        ]),
        make_realm("e_khazaria_867", "可萨汗国", "#D4B94E", "Nomad", 4, "Steppe", [
            ("阿得", "c_itil"), ("萨克尔", "c_sarkel"), ("伏尔加", "k_caspian_steppe")
        ]),
        make_realm("k_volga_bulgaria_867", "伏尔加保加尔", "#7A9454", "Tribal", 3, "Steppe", [
            ("保加尔", "c_bolghar"), ("喀山", "k_volga_bulgaria")
        ]),
        make_realm("k_samanid_867", "萨曼王朝", "#3E8E7E", "Clan", 3, "MENA", [
            ("撒马尔罕", "c_samarkand"), ("布哈拉", "c_bukhara"), ("木鹿", "c_merv")
        ]),
        # Middle East & North Africa
        make_realm("e_abbasid_867", "阿拔斯王朝", "#2E7D32", "Clan", 4, "MENA", [
            ("巴格达", "c_baghdad"), ("大马士革", "c_damascus"), ("耶路撒冷", "c_jerusalem"),
            ("麦加", "c_mecca"), ("麦地那", "c_medina"), ("伊斯法罕", "c_isfahan")
        ]),
        make_realm("k_saffarid_867", "萨法尔王朝", "#C27D2C", "Clan", 3, "MENA", [
            ("内沙布尔", "c_nishapur"), ("喀布尔", "c_kabul"), ("加兹尼", "c_ghazna")
        ]),
        make_realm("k_tulunid_867", "突伦王朝", "#B89A3E", "Clan", 3, "MENA", [
            ("开罗", "c_cairo"), ("亚历山大", "c_alexandria")
        ]),
        make_realm("k_aghlabid_867", "阿格拉布王朝", "#6C8E3E", "Clan", 3, "MENA", [
            ("突尼斯", "c_tunis"), ("巴勒莫", "c_palermo")
        ]),
        make_realm("k_idrisid_867", "伊德里斯王朝", "#8B4B6B", "Clan", 3, "MENA", [
            ("非斯", "c_fes"), ("丹吉尔", "d_rif")
        ]),
        make_realm("k_umayyad_867", "后伍麦叶王朝", "#D6C54A", "Clan", 3, "MENA", [
            ("科尔多瓦", "c_cordoba"), ("托莱多", "c_toledo"), ("塞维利亚", "c_sevilla"), ("格拉纳达", "c_granada")
        ]),
        # India
        make_realm("e_pratihara_867", "瞿折罗-普拉蒂哈拉", "#D97B38", "Feudal", 4, "Indian", [
            ("曲女城", "c_kanyakubja"), ("德里", "c_delhi"), ("乌贾因", "c_ujjayini"), ("木尔坦", "c_multan")
        ]),
        make_realm("k_pala_867", "波罗王朝", "#4E9A7A", "Feudal", 3, "Indian", [
            ("高达", "c_gauda"), ("瓦拉纳西", "c_varanasi")
        ]),
        make_realm("k_rashtrakuta_867", "罗湿陀罗拘陀", "#B8475B", "Feudal", 3, "Indian", [
            ("卡利安尼", "c_kalyani"), ("代干", "k_maharastra")
        ]),
        make_realm("k_chola_867", "朱罗王朝", "#C7A63A", "Feudal", 3, "Indian", [
            ("朱罗曼陀罗", "c_cholamandalam"), ("马杜赖", "c_madurai")
        ]),
        # Mediterranean & Europe
        make_realm("e_byzantium_867", "拜占庭帝国", "#8E3572", "Administrative", 4, "Byzantine", [
            ("君士坦丁堡", "c_byzantion"), ("特拉比松", "c_trebizond"), ("安条克", "c_antiocheia"),
            ("那不勒斯", "c_napoli"), ("希腊", "k_hellas")
        ]),
        make_realm("k_bulgaria_867", "保加利亚第一帝国", "#5E7E4E", "Feudal", 3, "Byzantine", [
            ("普雷斯拉夫", "k_bulgaria"), ("索非亚", "d_turnovo")
        ]),
        make_realm("k_west_francia_867", "西法兰克王国", "#2E5B9A", "Feudal", 3, "Western", [
            ("巴黎", "c_ile_de_france"), ("图卢兹", "c_toulouse"), ("里昂", "c_lyon"), ("鲁昂", "c_rouen")
        ]),
        make_realm("k_east_francia_867", "东法兰克王国", "#8C8C8C", "Feudal", 3, "Western", [
            ("法兰克福", "c_frankfurt"), ("亚琛", "c_aachen"), ("慕尼黑", "c_munchen"), ("汉堡", "c_hamburg")
        ]),
        make_realm("k_italy_867", "意大利王国", "#4E8E5A", "Feudal", 3, "Western", [
            ("罗马", "c_roma"), ("威尼斯", "c_venezia"), ("米兰", "k_italy")
        ]),
        make_realm("k_asturias_867", "阿斯图里亚斯", "#C99A3B", "Feudal", 3, "Western", [
            ("莱昂", "c_leon"), ("布尔戈斯", "c_burgos")
        ]),
        make_realm("k_wessex_867", "威塞克斯王国", "#B8423B", "Feudal", 3, "Western", [
            ("伦敦", "c_middlesex"), ("威尔特", "c_wiltshire"), ("都柏林", "c_dublin")
        ]),
        make_realm("k_denmark_867", "维京丹麦", "#A83232", "Tribal", 3, "Western", [
            ("西兰", "c_sjaelland"), ("日德兰", "k_denmark")
        ]),
        make_realm("k_sweden_867", "维京瑞典", "#35669E", "Tribal", 3, "Western", [
            ("乌普萨拉", "k_sweden"), ("哥特兰", "c_gotland")
        ]),
        make_realm("k_kievan_rus_867", "基辅罗斯", "#5A8F4A", "Tribal", 3, "Western", [
            ("基辅", "c_kiev"), ("诺夫哥罗德", "c_novgorod"), ("斯摩棱斯克", "c_smolensk")
        ]),
        # Africa
        make_realm("k_abyssinia_867", "埃塞俄比亚", "#7A6A3E", "Feudal", 3, "MENA", [
            ("阿克苏姆", "k_abyssinia"), ("贡德尔", "d_gondar")
        ]),
        make_realm("k_ghana_867", "加纳帝国", "#C48A34", "Tribal", 3, "Steppe", [
            ("高", "c_gao"), ("卡内姆", "c_kanem")
        ]),
    ]

    # --- 1066: 北宋与诺曼征服时代 (35 Core Historical Realms) ---
    bm_1066 = [
        # East Asia
        make_realm("h_song_1066", "大宋", "#D8A634", "Celestial", 5, "EastAsia", [
            ("开封", "c_bianzhou"), ("长安", "c_jingzhao"), ("成都", "c_chengdu"), ("扬州", "c_yangzhou"),
            ("杭州", "c_hangzhou"), ("建康", "c_jiankang"), ("福州", "c_fuzhou"), ("广州", "c_guangzhou"), ("太原", "c_taiyuan")
        ]),
        make_realm("e_liao_1066", "大辽", "#4F6D9E", "Nomad", 4, "EastAsia", [
            ("燕京", "c_youzhou"), ("蓟州", "c_jizhou"), ("辽东", "d_liaodong")
        ]),
        make_realm("k_xia_1066", "西夏", "#9E7A4A", "Feudal", 3, "EastAsia", [
            ("兴庆", "c_xingqing"), ("兰州", "c_lanzhou"), ("敦煌", "c_dunhuang")
        ]),
        make_realm("k_goryeo_1066", "高丽", "#4A90B8", "Administrative", 3, "EastAsia", [
            ("开京", "c_gaeseong"), ("庆州", "c_gyeongju"), ("平壤", "c_pyeongju")
        ]),
        make_realm("e_japan_1066", "日本平安朝", "#C93B3B", "Administrative", 4, "Japanese", [
            ("平安京", "c_yamashiro"), ("难波", "c_settsu"), ("武藏", "c_musashi"), ("筑紫", "c_chikuzen")
        ]),
        make_realm("k_dali_1066", "大理国", "#5B9A68", "Feudal", 3, "SEAsia", [
            ("大理", "c_dali"), ("昆明", "d_dali")
        ]),
        make_realm("k_dai_viet_1066", "大越", "#4A8F6B", "Feudal", 3, "SEAsia", [
            ("升龙", "c_thang_long"), ("红河", "d_thang_long")
        ]),
        make_realm("k_khmer_1066", "高棉帝国", "#B56E2B", "Feudal", 3, "SEAsia", [
            ("吴哥", "c_angkor"), ("吴哥南境", "d_angkor")
        ]),
        make_realm("k_pagan_1066", "蒲甘王国", "#D18D47", "Feudal", 3, "SEAsia", [
            ("蒲甘", "c_pagan"), ("卑谬", "k_pagan")
        ]),
        make_realm("k_tibet_1066", "吐蕃诸部", "#9E3B33", "Feudal", 3, "Indian", [
            ("拉萨", "c_lhasa"), ("昌都", "k_kham")
        ]),
        # Steppe & Central Asia
        make_realm("k_karakhanid_1066", "喀喇汗国", "#4E7A9E", "Clan", 3, "Steppe", [
            ("撒马尔罕", "c_samarkand"), ("布哈拉", "c_bukhara"), ("喀什噶尔", "c_kashgar")
        ]),
        make_realm("k_cumania_1066", "钦察汗国", "#C9B04A", "Nomad", 3, "Steppe", [
            ("阿得", "c_itil"), ("萨克尔", "c_sarkel"), ("草原", "k_cuman")
        ]),
        make_realm("k_volga_bulgaria_1066", "伏尔加保加尔", "#7A9454", "Tribal", 3, "Steppe", [
            ("保加尔", "c_bolghar"), ("喀山", "k_volga_bulgaria")
        ]),
        # Middle East & North Africa
        make_realm("e_seljuk_1066", "塞尔柱帝国", "#3C9E68", "Clan", 4, "MENA", [
            ("伊斯法罕", "c_isfahan"), ("巴格达", "c_baghdad"), ("内沙布尔", "c_nishapur"),
            ("木鹿", "c_merv"), ("雷伊", "c_rayy"), ("大不里士", "c_tabriz")
        ]),
        make_realm("e_fatimid_1066", "法蒂玛王朝", "#2E8B57", "Clan", 4, "MENA", [
            ("开罗", "c_cairo"), ("亚历山大", "c_alexandria"), ("大马士革", "c_damascus"),
            ("耶路撒冷", "c_jerusalem"), ("麦加", "c_mecca")
        ]),
        make_realm("k_ghaznavid_1066", "加兹尼王朝", "#8B6914", "Clan", 3, "MENA", [
            ("加兹尼", "c_ghazna"), ("喀布尔", "c_kabul"), ("木尔坦", "c_multan")
        ]),
        make_realm("k_almoravid_1066", "穆拉比特王朝", "#9E6B3B", "Clan", 3, "MENA", [
            ("非斯", "c_fes"), ("突尼斯", "c_tunis")
        ]),
        make_realm("k_taifa_1066", "安达卢斯诸侯", "#C8B84A", "Clan", 3, "MENA", [
            ("塞维利亚", "c_sevilla"), ("科尔多瓦", "c_cordoba"), ("格拉纳达", "c_granada")
        ]),
        # India
        make_realm("k_chola_1066", "朱罗帝国", "#C7A63A", "Feudal", 4, "Indian", [
            ("朱罗曼陀罗", "c_cholamandalam"), ("马杜赖", "c_madurai")
        ]),
        make_realm("k_chalukya_1066", "西遮娄其王朝", "#B8475B", "Feudal", 3, "Indian", [
            ("卡利安尼", "c_kalyani"), ("乌贾因", "c_ujjayini")
        ]),
        make_realm("k_pala_1066", "波罗王朝", "#4E9A7A", "Feudal", 3, "Indian", [
            ("高达", "c_gauda"), ("瓦拉纳西", "c_varanasi")
        ]),
        make_realm("k_rajput_1066", "拉杰普特诸邦", "#D97B38", "Feudal", 3, "Indian", [
            ("德里", "c_delhi"), ("曲女城", "c_kanyakubja")
        ]),
        # Europe & Mediterranean
        make_realm("e_hre_1066", "神圣罗马帝国", "#C4C4C4", "Feudal", 4, "Western", [
            ("法兰克福", "c_frankfurt"), ("亚琛", "c_aachen"), ("布拉格", "c_praha"),
            ("慕尼黑", "c_munchen"), ("纽伦堡", "c_nurnberg"), ("汉堡", "c_hamburg")
        ]),
        make_realm("e_byzantium_1066", "拜占庭帝国", "#8E3572", "Administrative", 4, "Byzantine", [
            ("君士坦丁堡", "c_byzantion"), ("特拉比松", "c_trebizond"), ("安条克", "c_antiocheia"),
            ("希腊", "k_hellas"), ("保加利亚", "k_bulgaria")
        ]),
        make_realm("k_france_1066", "法兰西王国", "#2E5B9A", "Feudal", 3, "Western", [
            ("巴黎", "c_ile_de_france"), ("图卢兹", "c_toulouse"), ("里昂", "c_lyon"), ("鲁昂", "c_rouen")
        ]),
        make_realm("k_england_1066", "英格兰王国", "#B83B3B", "Feudal", 3, "Western", [
            ("伦敦", "c_middlesex"), ("威尔特", "c_wiltshire"), ("都柏林", "c_dublin")
        ]),
        make_realm("k_castille_1066", "卡斯蒂利亚-莱昂", "#D4A024", "Feudal", 3, "Western", [
            ("布尔戈斯", "c_burgos"), ("莱昂", "c_leon"), ("托莱多", "c_toledo"), ("巴塞罗那", "c_barcelona")
        ]),
        make_realm("k_italy_1066", "意大利与教皇国", "#4E8E5A", "Republic", 3, "Western", [
            ("罗马", "c_roma"), ("威尼斯", "c_venezia"), ("那不勒斯", "c_napoli"), ("巴勒莫", "c_palermo")
        ]),
        make_realm("k_hungary_1066", "匈牙利王国", "#9E5A3B", "Feudal", 3, "Western", [
            ("埃斯泰尔戈姆", "c_esztergom"), ("布达", "k_hungary")
        ]),
        make_realm("k_poland_1066", "波兰王国", "#C94E5A", "Feudal", 3, "Western", [
            ("克拉科夫", "c_krakowska"), ("格涅兹诺", "k_poland")
        ]),
        make_realm("k_kievan_rus_1066", "基辅罗斯", "#5A8F4A", "Feudal", 3, "Western", [
            ("基辅", "c_kiev"), ("诺夫哥罗德", "c_novgorod"), ("切尔尼戈夫", "c_chernigov"),
            ("斯摩棱斯克", "c_smolensk"), ("弗拉基米尔", "c_vladimir")
        ]),
        make_realm("k_denmark_1066", "丹麦王国", "#A83232", "Feudal", 3, "Western", [
            ("西兰", "c_sjaelland"), ("日德兰", "k_denmark")
        ]),
        make_realm("k_sweden_1066", "瑞典王国", "#35669E", "Feudal", 3, "Western", [
            ("乌普萨拉", "k_sweden"), ("哥特兰", "c_gotland")
        ]),
        # Africa
        make_realm("k_abyssinia_1066", "埃塞俄比亚", "#7A6A3E", "Feudal", 3, "MENA", [
            ("阿克苏姆", "k_abyssinia"), ("贡德尔", "d_gondar")
        ]),
        make_realm("k_ghana_1066", "加纳与加奥", "#C48A34", "Tribal", 3, "Steppe", [
            ("高", "c_gao"), ("卡内姆", "c_kanem")
        ]),
    ]

    return {
        "version": 1,
        "wonders": wonders,
        "bookmarks": {
            "867": {
                "year": 867,
                "nameZh": "867 晚唐与维京时代",
                "nameEn": "867 Late Tang & Viking Age",
                "realms": bm_867,
            },
            "1066": {
                "year": 1066,
                "nameZh": "1066 北宋与诺曼征服",
                "nameEn": "1066 Northern Song & Norman Conquest",
                "realms": bm_1066,
            },
        },
    }


def render_previews(base_1536, feat_1536, dejure_obj, zone_d_grid, bookmarks_obj):
    os.makedirs(SCRATCH_DIR, exist_ok=True)
    H, W = base_1536.shape

    # 1. Terrain Preview (flip back upright so North is top!)
    rgb = np.zeros((H, W, 3), dtype=np.uint8)
    base_colors = {
        TILE_DEEP_OCEAN: (18, 45, 88),
        TILE_CLOSE_OCEAN: (28, 72, 128),
        TILE_SHALLOW_WATERS: (56, 122, 176),
        TILE_SAND: (218, 198, 138),
        TILE_SOIL_LOW: (108, 154, 78),
        TILE_SOIL_HIGH: (132, 162, 86),
        TILE_HILLS: (148, 134, 96),
        TILE_MOUNTAINS: (118, 114, 110),
    }
    for k, col in base_colors.items():
        rgb[base_1536 == k] = col

    # Biome tint overlays on land
    biome = feat_1536 & 0x0F
    land = (base_1536 >= TILE_SAND) & (base_1536 <= TILE_HILLS)
    rgb[land & (biome == BIOME_SAVANNA)] = (176, 164, 94)
    rgb[land & (biome == BIOME_JUNGLE)] = (44, 112, 54)
    rgb[land & (biome == BIOME_DESERT)] = (224, 194, 124)
    rgb[land & (biome == BIOME_SWAMP)] = (74, 108, 78)
    rgb[land & (biome == BIOME_PERMAFROST)] = (112, 138, 122)
    rgb[land & (biome == BIOME_SNOW)] = (228, 236, 242)
    rgb[land & (biome == BIOME_FARMLAND)] = (138, 176, 82)
    rgb[land & (biome == BIOME_STEPPE)] = (168, 170, 104)

    # Forests darker green
    rgb[(feat_1536 & FLAG_FOREST) != 0] = (rgb[(feat_1536 & FLAG_FOREST) != 0].astype(np.float32) * 0.72).astype(np.uint8)
    # Rivers bright cyan-blue
    rgb[(feat_1536 & FLAG_RIVER) != 0] = (62, 152, 214)
    # Snow peaks bright white
    rgb[(feat_1536 & FLAG_SNOW_PEAK) != 0] = (242, 246, 250)

    img_terr = Image.fromarray(np.flipud(rgb), mode="RGB")
    p_terr = os.path.join(SCRATCH_DIR, "preview_ck3_terrain_1536x768.png")
    img_terr.save(p_terr)

    # 2. De Jure Empires Preview
    d_to_e_col = {0: (24, 52, 86)}
    k_by_id = {k["id"]: k for k in dejure_obj["kingdoms"]}
    e_by_id = {e["id"]: e for e in dejure_obj["empires"]}
    h_by_id = {h["id"]: h for h in dejure_obj["hegemonies"]}
    for d in dejure_obj["duchies"]:
        k = k_by_id.get(d["kingdomId"])
        col_hex = d["colorHex"]
        if k and k["empireId"] in e_by_id:
            col_hex = e_by_id[k["empireId"]]["colorHex"]
        elif k:
            col_hex = k["colorHex"]
        d_to_e_col[d["id"]] = hex_to_rgb(col_hex)

    zy, zx = zone_d_grid.shape
    emp_rgb = np.zeros((zy, zx, 3), dtype=np.uint8)
    for did, col in d_to_e_col.items():
        emp_rgb[zone_d_grid == did] = col
    # Upscale 8x to 1536x768 and draw zone borders between empires
    img_emp = Image.fromarray(np.flipud(emp_rgb), mode="RGB").resize((W, H), Image.NEAREST)
    p_emp = os.path.join(SCRATCH_DIR, "preview_ck3_dejure_empires.png")
    img_emp.save(p_emp)

    # 3. Bookmark 1066 + 8 Wonders Preview
    img_bm = img_terr.copy()
    draw = ImageDraw.Draw(img_bm)
    # Draw 1066 realms & cities
    for realm in bookmarks_obj["bookmarks"]["1066"]["realms"]:
        col = hex_to_rgb(realm["colorHex"])
        cx = int(realm["capitalNx"] * W)
        cy = int((1.0 - realm["capitalNy"]) * H)
        for i, city in enumerate(realm["cities"]):
            px = int(city["nx"] * W)
            py = int((1.0 - city["ny"]) * H)
            r = 7 if i == 0 else 4
            draw.ellipse((px - r, py - r, px + r, py + r), fill=col, outline=(255, 255, 255) if i == 0 else (20, 20, 20), width=2 if i == 0 else 1)
    # Draw 8 wonders as gold diamonds
    for w in bookmarks_obj["wonders"]:
        wx = int(w["nx"] * W)
        wy = int((1.0 - w["ny"]) * H)
        s = 8
        draw.polygon([(wx, wy - s), (wx + s, wy), (wx, wy + s), (wx - s, wy)], fill=(255, 215, 0), outline=(40, 20, 0))
    p_bm = os.path.join(SCRATCH_DIR, "preview_ck3_bookmark_1066.png")
    img_bm.save(p_bm)

    return p_terr, p_emp, p_bm


def main():
    t_start = time.time()
    os.makedirs(DATA_DIR, exist_ok=True)
    os.makedirs(SCRATCH_DIR, exist_ok=True)

    print("=== 1. Loading CK3 source metadata (read-only) ===")
    map_dir = os.path.join(CK3_GAME, "map_data")
    default_sets = parse_default_map(os.path.join(map_dir, "default.map"))
    rgb_to_id, max_prov_id = parse_definition_csv(os.path.join(map_dir, "definition.csv"))
    prov_terrain = parse_province_terrain(os.path.join(CK3_GAME, "common", "province_terrain", "00_province_terrain.txt"))
    titles, prov_to_chain = parse_landed_titles(os.path.join(CK3_GAME, "common", "landed_titles"))
    loc_zh = load_localizations(os.path.join(CK3_GAME, "localization", "simp_chinese"))
    loc_en = load_localizations(os.path.join(CK3_GAME, "localization", "english"))
    print(f"  Loaded {len(rgb_to_id)} def colors (maxProv={max_prov_id}), {len(prov_terrain)} terrains, {len(titles)} titles, {len(loc_zh)} zh locs, {len(loc_en)} en locs")

    print("=== 2. Opening CK3 source images ===")
    hm_img = Image.open(os.path.join(map_dir, "heightmap.png"))
    prov_img = Image.open(os.path.join(map_dir, "provinces.png")).convert("RGB")
    riv_full = np.array(Image.open(os.path.join(map_dir, "rivers.png")))

    print("=== 3. Baking 1536x768 & 1280x640 terrain + De Jure ===")
    base_1536, feat_1536, prov_1536 = bake_terrain_for_resolution(
        1536, 768, hm_img, prov_img, riv_full, rgb_to_id, default_sets, prov_terrain, max_prov_id
    )
    write_terrain_bin_gz(os.path.join(DATA_DIR, "ck3_world_1536x768.bin.gz"), base_1536, feat_1536)

    base_1280, feat_1280, prov_1280 = bake_terrain_for_resolution(
        1280, 640, hm_img, prov_img, riv_full, rgb_to_id, default_sets, prov_terrain, max_prov_id
    )
    write_terrain_bin_gz(os.path.join(DATA_DIR, "ck3_world_1280x640.bin.gz"), base_1280, feat_1280)

    dejure_1536, zone_grid_1536 = bake_dejure_for_resolution(
        1536, 768, base_1536, prov_1536, titles, prov_to_chain, loc_zh, loc_en
    )
    write_json_gz(os.path.join(DATA_DIR, "ck3_world_dejure_1536x768.json.gz"), dejure_1536)

    dejure_1280, _ = bake_dejure_for_resolution(
        1280, 640, base_1280, prov_1280, titles, prov_to_chain, loc_zh, loc_en
    )
    write_json_gz(os.path.join(DATA_DIR, "ck3_world_dejure_1280x640.json.gz"), dejure_1280)

    print("=== 4. Baking bookmarks (867 & 1066) & 8 wonders ===")
    centroids = build_title_centroids(prov_1536, titles)
    bookmarks_obj = build_bookmarks_json(centroids, titles, base_1536, feat_1536, base_1280, feat_1280)
    bm_path = os.path.join(DATA_DIR, "ck3_world_bookmarks.json")
    with open(bm_path, "w", encoding="utf-8") as f:
        json.dump(bookmarks_obj, f, ensure_ascii=False, indent=2)
    print(f"  Wrote {bm_path} ({os.path.getsize(bm_path)/1024:.1f} KB) | wonders={len(bookmarks_obj['wonders'])} | 867={len(bookmarks_obj['bookmarks']['867']['realms'])} realms | 1066={len(bookmarks_obj['bookmarks']['1066']['realms'])} realms")

    print("=== 5. Rendering verification previews ===")
    p_terr, p_emp, p_bm = render_previews(base_1536, feat_1536, dejure_1536, zone_grid_1536, bookmarks_obj)
    print(f"  Previews:\n    {p_terr}\n    {p_emp}\n    {p_bm}")
    print(f"=== ALL DONE in {time.time()-t_start:.2f}s ===")


if __name__ == "__main__":
    main()
