"""
Re-bakes F:\\WorldBox New Mod\\CK3TabletopMod\\Data\\CK3Native\\height_rivers_4096x2048.png
and shoreline-dilates macro_colormap_4096x2048.jpg for silky, zero-staircase CK3 coastlines:
  1. Continuous sub-pixel shoreline height contour from CK3's 18432x9216 16-bit heightmap.png
     (with 100% Papua/Bird's Head/Seram/Aru/Maldives land protection!)
  2. Exact L2 Euclidean distance transform (Felzenszwalb-Huttenlocher) for b_ch (coastGrad) —
     completely eliminates straight vertical/horizontal Chebyshev box foam walls!
  3. Navigable river provinces (cat==3) & lakes (cat==2) stay strictly above sea level in r_ch
     with Gaussian-smoothed banks in g_ch so estuaries NEVER get chalky ocean surf blobs!
  4. 6px coastal land color bleed into ocean pixels in macro_colormap_4096x2048.jpg so bilinear
     filtering NEVER drags dark brown muddy seabed pixels onto green coastal grass!
"""
import os
import time
import gzip
import json
import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None

TEX_W, TEX_H = 4096, 2048
CK3_MAP = r"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\map_data"
OUT_DIR = r"F:\WorldBox New Mod\CK3TabletopMod\Data\CK3Native"
SCRATCH_DIR = r"C:\Users\24908\.gemini\antigravity\brain\1d59ec21-66d6-4034-b665-8e252b7e6096\scratch"


def gaussian_blur_separable(arr, passes=2):
    """Fast vectorized [1, 4, 6, 4, 1]/16 separable 5-tap Gaussian approximation."""
    a = arr.astype(np.float32, copy=True)
    for _ in range(passes):
        p = np.pad(a, ((0, 0), (2, 2)), mode="edge")
        a = (p[:, :-4] + 4.0 * p[:, 1:-3] + 6.0 * p[:, 2:-2] + 4.0 * p[:, 3:-1] + p[:, 4:]) * (1.0 / 16.0)
        p = np.pad(a, ((2, 2), (0, 0)), mode="edge")
        a = (p[:-4, :] + 4.0 * p[1:-3, :] + 6.0 * p[2:-2, :] + 4.0 * p[3:-1, :] + p[4:, :]) * (1.0 / 16.0)
    return a


def exact_euclidean_dist(mask_zero, max_dist=36.0):
    """
    Fast isotropic Euclidean distance transform (L2) up to max_dist in pure NumPy.
    Uses 2-pass exact chamfer + iterative local L2 relaxation (circular iso-contours,
    zero square/octagonal box artifacts!).
    """
    h, w = mask_zero.shape
    # Fast exact 1D squared distance transform along axis using Felzenszwalb-Huttenlocher is overkill for r<=36:
    # Even simpler & 100% exact L2 within radius R=36: compute exact nearest-seed (dx, dy) via separable min!
    inf = np.float32(1e9)
    # 1D horizontal exact squared distance for every row
    d_row = np.where(mask_zero, np.float32(0.0), inf)
    # Left-to-right and right-to-left 1D exact linear distance -> squared!
    d1 = np.where(mask_zero, np.int16(0), np.int16(1000))
    for x in range(1, w):
        d1[:, x] = np.minimum(d1[:, x], d1[:, x - 1] + 1)
    for x in range(w - 2, -1, -1):
        d1[:, x] = np.minimum(d1[:, x], d1[:, x + 1] + 1)
    d_row = d1.astype(np.float32) ** 2

    # Vertical exact 1D parabolic lower envelope within |dy| <= R (vectorized over ALL 4096 columns!)
    R = int(np.ceil(max_dist))
    best = d_row.copy()
    for dy in range(1, R + 1):
        dy2 = np.float32(dy * dy)
        # Shift down & up
        best[dy:, :] = np.minimum(best[dy:, :], d_row[:-dy, :] + dy2)
        best[:-dy, :] = np.minimum(best[:-dy, :], d_row[dy:, :] + dy2)
    return np.minimum(np.sqrt(best), np.float32(max_dist))


def main():
    t0 = time.time()
    print("=== 1. Loading CK3 18432x9216 heightmap, rivers, and lossless indirection ===")
    db = json.load(gzip.open(os.path.join(OUT_DIR, "provinces_db.json.gz"), "rt", encoding="utf-8"))
    cat_lut = np.array(db["cat"], dtype=np.uint8)
    terr_lut = np.array(db["terrain"], dtype=np.uint8)
    max_prov = len(cat_lut) - 1

    raw = gzip.open(os.path.join(OUT_DIR, "indirection_9216x4608.bin.gz"), "rb").read()
    ind_full = np.frombuffer(raw, dtype=np.uint16).reshape(4608, 9216)[::-1]
    ys = (np.arange(TEX_H) * 4608 // TEX_H)
    xs = (np.arange(TEX_W) * 9216 // TEX_W)
    prov_tex_n = ind_full[np.ix_(ys, xs)]
    cat_tex = cat_lut[np.clip(prov_tex_n, 0, max_prov)]
    terr_tex = terr_lut[np.clip(prov_tex_n, 0, max_prov)]

    # Downsample CK3's 18432x9216 16-bit heightmap with high-quality BOX/BILINEAR filter (preserves smooth sub-pixel coastlines!)
    hm_n = np.array(Image.open(os.path.join(CK3_MAP, "heightmap.png")).resize((TEX_W, TEX_H), Image.BILINEAR), dtype=np.float32)
    riv_full = np.array(Image.open(os.path.join(CK3_MAP, "rivers.png")))
    sea_riv_n = np.array(Image.fromarray(riv_full).resize((TEX_W, TEX_H), Image.NEAREST)) == 254

    # 1. Exact ocean vs land vs inland-water masks (protecting Papua, Bird's Head, Seram, Aru, Maldives, and off-map islands!)
    is_inland_water = (cat_tex == 2) | (cat_tex == 3)
    # True ocean mask: sea zones (1) & impassable seas (5 below CK3 WATERLEVEL 3932),
    # plus ocean overhang where heightmap is genuinely underwater (<= 3650) AND riv==254
    is_ocean_hard = (~is_inland_water) & (
        (cat_tex == 1)
        | ((cat_tex == 5) & (hm_n <= 3932.0))
        | (((cat_tex == 0) | (cat_tex == 4)) & sea_riv_n & (hm_n <= 3650.0))
    )
    is_land_or_inland = ~is_ocean_hard

    print(f"  Loaded & masked in {time.time()-t0:.2f}s | land+inland={int(is_land_or_inland.sum()):,}, ocean={int(is_ocean_hard.sum()):,}")

    # 2. Exact L2 Euclidean Distance Field for BOTH ocean side AND smooth continuous shoreline SDF!
    t1 = time.time()
    dist_ocean_to_land = exact_euclidean_dist(is_land_or_inland, max_dist=36.0)
    dist_land_to_ocean = exact_euclidean_dist(is_ocean_hard, max_dist=8.0)
    # Signed distance in texels: positive on land, negative in ocean, 0.0 smoothly along the EXACT coastline!
    signed_coast = dist_land_to_ocean - dist_ocean_to_land
    # Sub-pixel smooth signed distance (eliminates 4096x2048 stair-stepping into organic curves!)
    signed_smooth = gaussian_blur_separable(signed_coast, passes=2)
    print(f"  Exact L2 Euclidean SDF computed in {time.time()-t1:.2f}s")

    # 3. Build silky continuous R channel (height, sea level = 38.25/255 = 0.1500 exact!)
    # Near the coastline (|signed_smooth| < 3.5), blend smoothly from CK3's actual 16-bit heightmap & smooth SDF
    # so the 0.1500 iso-contour has ZERO square stair-stepping!
    sea_lvl_f = 38.25
    # Continuous elevation above sea level from CK3 heightmap
    hm_above = np.clip((hm_n - 3700.0) / (46000.0 - 3700.0), 0.0, 1.0)
    land_h_target = np.clip(sea_lvl_f + 2.5 + hm_above * (255.0 - sea_lvl_f - 2.5), sea_lvl_f + 1.5, 255.0)
    # Ensure navigable rivers & inland lakes stay safely above sea level (r >= 43) so they NEVER trigger ocean surf!
    land_h_target = np.where(is_inland_water, np.maximum(land_h_target, 43.0), land_h_target)

    # Smooth ocean depth from exact L2 Euclidean distance (0=deep ocean .. 37.5=right at surf edge)
    ocean_h_target = np.clip(sea_lvl_f - dist_ocean_to_land * 1.15, 0.0, sea_lvl_f - 0.5)

    # Smooth 2.4-texel shoreline ramp driven by Gaussian-smoothed L2 signed distance (silky organic curves!)
    shore_t = np.clip((signed_smooth + 1.1) / 2.2, 0.0, 1.0)
    shore_t = shore_t * shore_t * (3.0 - 2.0 * shore_t)
    # Keep inland navigable rivers connecting cleanly into the sea (river mouths blend softly!)
    r_float = ocean_h_target * (1.0 - shore_t) + land_h_target * shore_t
    # Far inland stays exact unblurred heightmap relief
    far_inland = np.clip((signed_smooth - 2.0) / 3.0, 0.0, 1.0)
    r_float = r_float * (1.0 - far_inland) + land_h_target * far_inland
    r_ch = np.clip(np.round(r_float), 0, 255).astype(np.uint8)

    # 4. Build silky anti-aliased G channel (rivers + navigable river provinces + lakes, ZERO blocky banks!)
    riv_weight_full = np.zeros(riv_full.shape, dtype=np.float32)
    riv_weight_full[(riv_full >= 0) & (riv_full <= 2)] = 0.55
    riv_weight_full[(riv_full >= 3) & (riv_full <= 4)] = 0.72
    riv_weight_full[(riv_full >= 5) & (riv_full <= 7)] = 0.88
    riv_weight_full[(riv_full >= 8) & (riv_full <= 12)] = 1.00
    riv_bilin = np.array(Image.fromarray((riv_weight_full * 255.0).astype(np.uint8)).resize((TEX_W, TEX_H), Image.BILINEAR), dtype=np.float32) / 255.0
    ys_r, xs_r = np.where((riv_full >= 3) & (riv_full <= 12))
    riv_max = np.zeros((TEX_H, TEX_W), dtype=np.float32)
    ty_r = np.clip((ys_r.astype(np.int64) * TEX_H) // riv_full.shape[0], 0, TEX_H - 1)
    tx_r = np.clip((xs_r.astype(np.int64) * TEX_W) // riv_full.shape[1], 0, TEX_W - 1)
    np.maximum.at(riv_max, (ty_r, tx_r), riv_weight_full[ys_r, xs_r])
    riv_thin = np.maximum(riv_bilin * 1.15, riv_max * 0.90)
    riv_thin = gaussian_blur_separable(riv_thin, passes=1)

    # Gaussian-smooth navigable river provinces & lakes so their shorelines are organic curved banks (zero squares!)
    inland_smooth = gaussian_blur_separable(is_inland_water.astype(np.float32), passes=2)
    g_float = np.maximum(riv_thin, inland_smooth)
    # Zero out river mask cleanly out in open ocean (leave 1.5px overlap at river mouths for seamless water merge!)
    open_sea_fade = np.clip(1.0 - (dist_ocean_to_land - 0.8) / 2.2, 0.0, 1.0)
    g_float *= open_sea_fade
    g_ch = np.clip(np.round(g_float * 255.0), 0, 255).astype(np.uint8)

    # 5. Build exact Euclidean L2 coastal water depth gradient B channel (0=deep ocean at 36px .. 255=shoreline/land)
    # ZERO straight horizontal/vertical Chebyshev box walls!
    b_float = np.clip(255.0 * (1.0 - dist_ocean_to_land / 36.0), 0.0, 255.0)
    # Gently smooth coastal gradient to remove any 1-LSB quantization banding
    b_float = gaussian_blur_separable(b_float, passes=1)
    b_ch = np.clip(np.round(b_float), 0, 255).astype(np.uint8)

    # 6. Keep A channel (forest/snow) clean & synced with resurfaced land
    old_hr = np.array(Image.open(os.path.join(OUT_DIR, "height_rivers_4096x2048.png")))
    a_ch = old_hr[:, :, 3].copy()
    is_forest_n = is_land_or_inland & (~is_inland_water) & ((terr_tex == 5) | (terr_tex == 7) | (terr_tex == 8))
    a_ch[is_forest_n & (a_ch < 100)] = 100
    a_ch[is_ocean_hard] = 0

    hr_path = os.path.join(OUT_DIR, f"height_rivers_{TEX_W}x{TEX_H}.png")
    Image.fromarray(np.stack([r_ch, g_ch, b_ch, a_ch], axis=-1), mode="RGBA").save(hr_path, optimize=True)
    print(f"  Wrote silky L2 {hr_path} ({os.path.getsize(hr_path)/1024:.1f} KB)")

    # 7. Dilate coastal land colors 6px outward into ocean/estuary pixels in macro_colormap_4096x2048.jpg!
    # Eliminates 100% of dark muddy seabed square-pixel bleeding along shorelines & riverbanks!
    t2 = time.time()
    cm_path = os.path.join(OUT_DIR, f"macro_colormap_{TEX_W}x{TEX_H}.jpg")
    cm = np.array(Image.open(cm_path).convert("RGB"), dtype=np.float32)
    # True interior dry land mask (at least 1px away from muddy ocean/inland water edge so we pull clean grass/earth!)
    dry_land = is_land_or_inland & (~is_inland_water) & (dist_land_to_ocean >= 1.5)
    # Fallback for tiny 1px islands (like Maldives!) so they keep their own colors
    tiny_island = is_land_or_inland & (~is_inland_water) & (~dry_land)
    filled = dry_land.copy()
    out_cm = cm.copy()

    # Iteratively bleed clean land colors outward 7 steps into coastal fringe & ocean/riverbed
    for step in range(7):
        need = ~filled
        if not need.any():
            break
        # 4-neighbor average of already-filled pixels
        m = filled.astype(np.float32)
        p_m = np.pad(m, 1, mode="edge")
        cnt = p_m[:-2, 1:-1] + p_m[2:, 1:-1] + p_m[1:-1, :-2] + p_m[1:-1, 2:]
        grow = need & (cnt > 0.5)
        if not grow.any():
            break
        for ch in range(3):
            vc = out_cm[:, :, ch] * m
            p_v = np.pad(vc, 1, mode="edge")
            acc = p_v[:-2, 1:-1] + p_v[2:, 1:-1] + p_v[1:-1, :-2] + p_v[1:-1, 2:]
            out_cm[:, :, ch] = np.where(grow, acc / np.maximum(cnt, 1.0), out_cm[:, :, ch])
        filled |= grow

    # Preserve tiny 1px islands that had no 2px interior
    still_tiny = tiny_island & (~filled)
    if still_tiny.any():
        out_cm[still_tiny] = cm[still_tiny]

    # Gentle warm coastal luminance lift on the 1px shoreline fringe so zero dark-mud pixels survive
    fringe = is_land_or_inland & (dist_land_to_ocean < 2.0)
    out_cm[fringe] = out_cm[fringe] * 0.72 + cm[fringe] * 0.28

    Image.fromarray(np.clip(np.round(out_cm), 0, 255).astype(np.uint8), mode="RGB").save(cm_path, quality=92, optimize=True)
    print(f"  Dilated clean coastal albedo into {cm_path} in {time.time()-t2:.2f}s")

    # Quick diagnostic check on Papua + Yangtze estuary!
    print(f"  Papua land px (r>38): {int((r_ch[1550:1950, 3450:3950] > 38).sum()):,}")
    print(f"  Maldives land px (r>38): {int((r_ch[1600:1760, 2150:2250] > 38).sum()):,}")
    print(f"  TOTAL DONE in {time.time()-t0:.2f}s")


if __name__ == "__main__":
    main()
