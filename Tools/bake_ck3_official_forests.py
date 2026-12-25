r"""
Bakes 100% official Crusader Kings III tree placements directly from:
  D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\map\map_object_data\generated\tree*generator*.txt
(Exact same data source & coordinate system as d:\CK3\Assets\CK3Map\Editor\CK3DecorationBuilder.cs!)

Writes:
  F:\WorldBox New Mod\CK3TabletopMod\Data\CK3Native\forest_points.bin.gz
Format (matches CK3NativeWorldData.LoadForestPoints):
  uint32 count, followed by `count` x 12-byte records:
  <float32 nx, float32 ny, uint8 species (0..6), uint8 scaleByte (60..165 -> 0.60..1.65), uint16 pad>

Species mapping (exact match to CK3NativeRenderer.TreeIds):
  0 = CK3Tree_Leaf_Single  (tree_leaf_01_single_generator_1, half of tree_leaf_2_high)
  1 = CK3Tree_Leaf_Cluster (tree_leaf_high_generator_1/2/3, tree_leaf_2_high)
  2 = CK3Tree_Pine         (tree_pine_01_a, tree_pine_01_b, tree_pine_impassable_01_a)
  3 = CK3Tree_Palm         (tree_palm_generator_1)
  4 = CK3Tree_Jungle       (tree_jungle_01_c, tree_jungle_01_d)
  5 = CK3Tree_Cypress      (tree_cypress_01_generator_1)
  6 = CK3Tree_Sakura       (tree_sakura_01/02/03, tree_sakura_forest -> authentic Japan sakura ONLY!)
"""
import glob
import gzip
import os
import struct
import time
import numpy as np
from PIL import Image

CK3_GEN_DIR = r"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\map\map_object_data\generated"
OUT_PATH = r"F:\WorldBox New Mod\CK3TabletopMod\Data\CK3Native\forest_points.bin.gz"
SCRATCH_PNG = r"C:\Users\24908\.gemini\antigravity\brain\1d59ec21-66d6-4034-b665-8e252b7e6096\scratch\verify_v9_official_trees.png"

# Exact CK3 map world dimensions (same as provinces.png 9216x4608!)
MAP_W = 9216.0
MAP_H = 4608.0

# Spatial grid cell size on 9216x4608 to deduplicate overlapping multi-pass saplings while preserving
# every single Paradox forest outline, mountain ridge, oasis, and sakura grove cleanly!
# 7.0 CK3 units == 1.167 world units on our 1536x768 map -> crisp, lush, zero messy overlap!
CELL_SIZE_DEFAULT = 7.5
CELL_SIZE_RARE = 4.5  # Preserve dense authentic Japan sakura, Mediterranean cypress, desert palms!


def classify_file(fn):
    low = fn.lower()
    if "sakura" in low:
        return 6, CELL_SIZE_RARE
    if "cypress" in low:
        return 5, CELL_SIZE_RARE
    if "palm" in low:
        return 3, CELL_SIZE_RARE
    if "jungle" in low:
        return 4, CELL_SIZE_DEFAULT
    if "pine" in low:
        return 2, CELL_SIZE_DEFAULT
    if "single" in low:
        return 0, CELL_SIZE_DEFAULT
    if "leaf_2" in low:
        return 0, CELL_SIZE_DEFAULT
    if "leaf" in low:
        return 1, CELL_SIZE_DEFAULT
    return 1, CELL_SIZE_DEFAULT


def parse_generator_file(path):
    """Stream-parse 10-float lines inside transform=\"...\" blocks of a CK3 map_object_data file."""
    xs = []
    zs = []
    scales = []
    inside = False
    with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
        for raw in f:
            line = raw
            if not inside:
                idx = line.find('transform="')
                if idx < 0:
                    continue
                inside = True
                line = line[idx + 11:]
            q = line.find('"')
            last = q >= 0
            if last:
                line = line[:q]
            parts = line.split()
            if len(parts) == 10:
                try:
                    x = float(parts[0])
                    z = float(parts[2])
                    sx = float(parts[7])
                    sy = float(parts[8])
                    sz = float(parts[9])
                    sc = (sx + sy + sz) / 3.0
                    if 0.0 <= x < MAP_W and 0.0 <= z < MAP_H and sc > 0.05:
                        xs.append(x)
                        zs.append(z)
                        scales.append(sc)
                except ValueError:
                    pass
            if last:
                inside = False
    return (
        np.array(xs, dtype=np.float32),
        np.array(zs, dtype=np.float32),
        np.array(scales, dtype=np.float32),
    )


def main():
    t0 = time.time()
    files = sorted(glob.glob(os.path.join(CK3_GEN_DIR, "tree*generator*.txt")))
    print(f"Found {len(files)} official CK3 tree generator files in {CK3_GEN_DIR}")

    # Process rare/distinctive species FIRST so they always win their spatial cell!
    # Order: Sakura(6), Cypress(5), Palm(3), Jungle(4), Pine(2), LeafSingle(0), LeafCluster(1)
    prio_map = {6: 0, 5: 1, 3: 2, 4: 3, 2: 4, 0: 5, 1: 6}
    file_entries = []
    for path in files:
        fn = os.path.basename(path)
        sp, cell = classify_file(fn)
        file_entries.append((prio_map[sp], fn, path, sp, cell))
    file_entries.sort()

    # Global coarse occupancy set (on default 7.5-unit grid) + fine set for rare groves
    occupied_global = set()
    kept_x = []
    kept_y = []
    kept_sp = []
    kept_sc = []
    raw_total = 0
    species_counts = [0] * 7

    for _, fn, path, sp, cell in file_entries:
        xs, zs, scs = parse_generator_file(path)
        raw_total += len(xs)
        if len(xs) == 0:
            continue

        # Deterministic stride/spatial cell filter preserving exact CK3 coordinates!
        gx = np.floor(xs / cell).astype(np.int32)
        gy = np.floor(zs / cell).astype(np.int32)
        local_added = 0
        # For dense leaf/pine/jungle files, use cell occupancy to get clean blue-noise-like spacing
        for i in range(len(xs)):
            key = (int(gx[i]) << 16) | int(gy[i]) if cell == CELL_SIZE_DEFAULT else (int(gx[i]) << 16) | int(gy[i]) | (1 << 30)
            gkey = (int(xs[i] // CELL_SIZE_DEFAULT) << 16) | int(zs[i] // CELL_SIZE_DEFAULT)
            if sp in (6, 5, 3):
                if key in occupied_global:
                    continue
                occupied_global.add(key)
                occupied_global.add(gkey)
            else:
                if gkey in occupied_global:
                    continue
                occupied_global.add(gkey)

            kept_x.append(float(xs[i]) / MAP_W)
            kept_y.append(float(zs[i]) / MAP_H)
            kept_sp.append(sp)
            # Clamp original CK3 scale to [0.65 .. 1.45] encoded as uint8 [65 .. 145]
            sc_b = int(round(max(0.65, min(1.45, float(scs[i]))) * 100.0))
            kept_sc.append(sc_b)
            local_added += 1

        species_counts[sp] += local_added
        print(f"  {fn:44s} -> sp={sp} | raw={len(xs):7d} -> kept={local_added:6d}")

    total_kept = len(kept_x)
    print(f"TOTAL official CK3 trees: raw={raw_total:,} -> kept={total_kept:,} | per-species={species_counts}")

    # Write forest_points.bin.gz (exact binary schema expected by CK3NativeWorldData.LoadForestPoints!)
    buf = bytearray(4 + total_kept * 12)
    struct.pack_into("<I", buf, 0, total_kept)
    off = 4
    for i in range(total_kept):
        struct.pack_into("<ffBBH", buf, off, kept_x[i], kept_y[i], kept_sp[i], kept_sc[i], 0)
        off += 12

    os.makedirs(os.path.dirname(OUT_PATH), exist_ok=True)
    with gzip.open(OUT_PATH, "wb", compresslevel=9) as f:
        f.write(buf)
    print(f"Wrote {OUT_PATH} ({os.path.getsize(OUT_PATH)/1024:.1f} KB, count={total_kept:,}) in {time.time()-t0:.2f}s")

    # Render quick verification preview showing official tree distribution (green=leaf, darkgreen=pine, yellow=palm, cyan=jungle, olive=cypress, pink=sakura ONLY in Japan!)
    W, H = 1536, 768
    img = np.full((H, W, 3), (24, 34, 48), dtype=np.uint8)
    sp_rgb = [
        (88, 178, 68),   # 0 Leaf_Single
        (68, 156, 54),   # 1 Leaf_Cluster
        (36, 108, 64),   # 2 Pine
        (210, 192, 72),  # 3 Palm
        (32, 168, 118),  # 4 Jungle
        (132, 164, 62),  # 5 Cypress
        (255, 112, 168), # 6 Sakura (Japan ONLY!)
    ]
    for i in range(total_kept):
        px = min(W - 1, max(0, int(kept_x[i] * W)))
        py = min(H - 1, max(0, int((1.0 - kept_y[i]) * H)))
        img[py, px] = sp_rgb[kept_sp[i]]
    os.makedirs(os.path.dirname(SCRATCH_PNG), exist_ok=True)
    Image.fromarray(img, mode="RGB").save(SCRATCH_PNG)
    print(f"Saved preview: {SCRATCH_PNG}")


if __name__ == "__main__":
    main()
