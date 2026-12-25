import os
import re
import time
import numpy as np
from PIL import Image

TERRAIN_DIR = r"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\map\terrain"
OUT_JPG = r"F:\WorldBox New Mod\CK3TabletopMod\Data\CK3Native\macro_colormap_4096x2048.jpg"
PREVIEW_DIR = r"C:\Users\24908\.gemini\antigravity\brain\1d59ec21-66d6-4034-b665-8e252b7e6096\scratch"
os.makedirs(PREVIEW_DIR, exist_ok=True)


def parse_materials(settings_path):
    text = open(settings_path, "r", encoding="utf-8-sig").read()
    # Strip comments
    lines = []
    for ln in text.splitlines():
        idx = ln.find("#")
        if idx >= 0:
            ln = ln[:idx]
        lines.append(ln)
    clean = "\n".join(lines)

    # Extract each inner { ... } block containing diffuse = "..."
    blocks = re.findall(r"\{([^{}]*)\}", clean)
    mats = []
    for b in blocks:
        m_diff = re.search(r'diffuse\s*=\s*"([^"]+)"', b)
        if not m_diff:
            continue
        m_name = re.search(r'name\s*=\s*"([^"]+)"', b)
        mats.append((m_name.group(1) if m_name else f"mat_{len(mats)}", m_diff.group(1)))
    return mats


def fallback_color_by_name(name):
    n = name.lower()
    if "snow" in n or "winter" in n:
        return np.array([0.88, 0.90, 0.92], dtype=np.float32)
    if "beach" in n or "sand" in n:
        return np.array([0.74, 0.64, 0.45], dtype=np.float32)
    if "desert" in n and "rock" not in n and "mountain" not in n and "cliff" not in n:
        return np.array([0.76, 0.65, 0.44], dtype=np.float32)
    if "desert_rock" in n or "desert_mountain" in n or "cliff_desert" in n or "red_desert" in n:
        return np.array([0.62, 0.49, 0.35], dtype=np.float32)
    if "farmland" in n or "wheat" in n or "terraced" in n:
        return np.array([0.48, 0.54, 0.25], dtype=np.float32)
    if "jungle" in n:
        return np.array([0.22, 0.39, 0.16], dtype=np.float32)
    if "forest" in n or "taiga" in n or "pine" in n or "wood" in n:
        return np.array([0.27, 0.41, 0.19], dtype=np.float32)
    if "wetland" in n or "marsh" in n or "swamp" in n or "flood" in n:
        return np.array([0.33, 0.42, 0.27], dtype=np.float32)
    if "steppe" in n or "dryland" in n or "savanna" in n or "drought" in n:
        return np.array([0.55, 0.53, 0.30], dtype=np.float32)
    if "plains" in n or "grass" in n or "meadow" in n or "oasis" in n:
        return np.array([0.39, 0.52, 0.24], dtype=np.float32)
    if "hill" in n:
        return np.array([0.45, 0.48, 0.29], dtype=np.float32)
    if "mountain" in n or "rock" in n or "cliff" in n:
        return np.array([0.49, 0.47, 0.43], dtype=np.float32)
    return np.array([0.44, 0.50, 0.30], dtype=np.float32)


def sample_dds_mean(rel_path, name):
    full = os.path.join(TERRAIN_DIR, rel_path)
    if os.path.exists(full):
        try:
            im = Image.open(full).convert("RGB")
            im = im.resize((64, 64), Image.BILINEAR)
            arr = np.asarray(im, dtype=np.float32) / 255.0
            mean = arr.mean(axis=(0, 1))
            # Lift CK3's physically calibrated low-albedo PBR diffuse slightly into vivid daylight sRGB
            # (keeps true hue & saturation while matching CK3's high sun/exposure look!)
            lifted = np.clip(np.power(np.clip(mean, 0.001, 1.0), 0.78) * 1.15, 0.0, 0.96)
            return lifted.astype(np.float32), True
        except Exception:
            pass
    return fallback_color_by_name(name), False


def main():
    t0 = time.time()
    mats = parse_materials(os.path.join(TERRAIN_DIR, "materials.settings"))
    print(f"Parsed {len(mats)} materials from materials.settings")

    palette = np.zeros((256, 3), dtype=np.float32)
    palette[:] = np.array([0.42, 0.50, 0.28], dtype=np.float32)
    loaded_dds = 0
    for idx, (name, diff) in enumerate(mats):
        if idx >= 256:
            break
        col, ok = sample_dds_mean(diff, name)
        palette[idx] = col
        if ok:
            loaded_dds += 1
        if idx < 18 or "plains" in name or "forest" in name or "beach" in name or "mountain" in name:
            print(f"  [{idx:02d}] {name:24s} ok={ok} rgb=({col[0]:.2f},{col[1]:.2f},{col[2]:.2f})")
    print(f"Loaded real DDS albedos: {loaded_dds}/{len(mats)}")

    W, H = 4096, 2048
    print("Loading detail_index.tga & detail_intensity.tga...")
    idx_im = Image.open(os.path.join(TERRAIN_DIR, "detail_index.tga")).convert("RGBA")
    int_im = Image.open(os.path.join(TERRAIN_DIR, "detail_intensity.tga")).convert("RGBA")
    print(f"  detail_index size={idx_im.size}, detail_intensity size={int_im.size}")

    idx_arr = np.asarray(idx_im.resize((W, H), Image.NEAREST), dtype=np.uint8)
    w_arr = np.asarray(int_im.resize((W, H), Image.BILINEAR), dtype=np.float32) / 255.0

    # Normalize 4-layer splat weights
    w_sum = w_arr.sum(axis=2, keepdims=True)
    # Where all 4 weights are ~0, fall back to layer 0
    zero_mask = (w_sum < 1e-4)
    w_norm = np.where(zero_mask, np.array([1.0, 0.0, 0.0, 0.0], dtype=np.float32), w_arr / np.maximum(w_sum, 1e-4))

    # Composite 4 CK3 material layers
    c0 = palette[idx_arr[:, :, 0]]
    c1 = palette[idx_arr[:, :, 1]]
    c2 = palette[idx_arr[:, :, 2]]
    c3 = palette[idx_arr[:, :, 3]]
    detail_rgb = (
        c0 * w_norm[:, :, 0:1]
        + c1 * w_norm[:, :, 1:2]
        + c2 * w_norm[:, :, 2:3]
        + c3 * w_norm[:, :, 3:4]
    )

    # Load CK3 colormap.dds (macro modulator around 0.5 grey!) and check orientation against detail_index
    cm_im = Image.open(os.path.join(TERRAIN_DIR, "colormap.dds")).convert("RGB")
    print(f"  colormap.dds size={cm_im.size}")
    cm_arr = np.asarray(cm_im.resize((W, H), Image.BILINEAR), dtype=np.float32) / 255.0

    # Verify whether detail_index.tga is north-up or flipped relative to colormap.dds
    # In CK3, detail_index.tga is bottom-up or top-up depending on TGA header; PIL auto-applies TGA origin flag,
    # whereas colormap.dds is top-down (north at y=0). Let's check Sahara/Siberia brightness top vs bottom!
    top_mean = detail_rgb[:H // 4, :, :].mean()
    bot_mean = detail_rgb[3 * H // 4:, :, :].mean()
    cm_top = cm_arr[:H // 4, :, :].mean()
    cm_bot = cm_arr[3 * H // 4:, :, :].mean()
    print(f"  detail top={top_mean:.3f} bot={bot_mean:.3f} | cm top={cm_top:.3f} bot={cm_bot:.3f}")
    # Compare correlation of luminance with normal vs V-flipped detail_rgb
    dlum = detail_rgb.mean(axis=2)
    clum = cm_arr.mean(axis=2)
    corr_norm = float(np.corrcoef(dlum[::8, ::8].ravel(), clum[::8, ::8].ravel())[0, 1])
    corr_flip = float(np.corrcoef(dlum[::-1, :][::8, ::8].ravel(), clum[::8, ::8].ravel())[0, 1])
    print(f"  orientation corr with colormap.dds: normal={corr_norm:.4f}, vflip={corr_flip:.4f}")
    if corr_flip > corr_norm + 0.05:
        print("  -> Flipping detail_rgb vertically to match north-up colormap.dds!")
        detail_rgb = detail_rgb[::-1, :, :].copy()

    # Paradox CK3 Overlay Blend (detail_rgb modulated by macro colormap.dds)
    # Overlay(a, b): b < 0.5 ? 2*a*b : 1 - 2*(1-a)*(1-b)
    overlay = np.where(
        cm_arr < 0.5,
        2.0 * detail_rgb * cm_arr,
        1.0 - 2.0 * (1.0 - detail_rgb) * (1.0 - cm_arr),
    )
    # Blend 72% overlay + 28% pure detail so lush green/gold biome hues stay vibrant and never turn muddy grey!
    final_rgb = np.clip(detail_rgb * 0.28 + overlay * 0.72, 0.0, 1.0)

    # Gentle natural saturation & daylight vibrance polish (matching CK3 real gameplay daylight)
    luma = (final_rgb[:, :, 0] * 0.299 + final_rgb[:, :, 1] * 0.587 + final_rgb[:, :, 2] * 0.114)[:, :, None]
    final_rgb = np.clip(luma + (final_rgb - luma) * 1.18, 0.0, 1.0)

    out_u8 = (final_rgb * 255.0 + 0.5).astype(np.uint8)
    Image.fromarray(out_u8, "RGB").save(OUT_JPG, quality=92, subsampling=0)
    sz = os.path.getsize(OUT_JPG)
    print(f"Saved {OUT_JPG} ({sz/1024:.1f} KB) in {time.time() - t0:.2f}s")
    print(f"  Manchuria crop mean RGB: {out_u8[450:750, 3200:3500].mean((0, 1))}")
    print(f"  Greece crop mean RGB:    {out_u8[750:950, 2200:2400].mean((0, 1))}")

    # Save Manchuria+Korea+Japan preview crop for instant visual check!
    Image.fromarray(out_u8[350:1150, 2900:3900], "RGB").save(os.path.join(PREVIEW_DIR, "preview_true_surface_eastasia.png"))
    Image.fromarray(out_u8[400:1100, 1800:2700], "RGB").save(os.path.join(PREVIEW_DIR, "preview_true_surface_europe.png"))


if __name__ == "__main__":
    main()
