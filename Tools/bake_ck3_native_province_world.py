#!/usr/bin/env python3
"""
Offline baker for the full 13,269-province CK3 Native World Engine (CK3NativeEngine).
Strictly READ-ONLY on D:\\SteamLibrary\\steamapps\\common\\Crusader Kings III\\game\\.

Outputs to F:\\WorldBox New Mod\\CK3TabletopMod\\Data\\CK3Native\\:
  1. indirection_4608x2304.bin.gz      (uint16[4608*2304] LE, South-to-North, 100% 13,269 provs)
  2. height_rivers_2048x1024.png       (RGBA PNG, R=height(38 sea), G=rivers, B=coastDepth, A=forest/snow)
  3. macro_colormap_2048x1024.jpg      (CK3 colormap.dds 2048x1024)
  4. flatmap_2048x1024.jpg             (CK3 flatmap_tgp.dds 2048x1024)
  5. provinces_db.json.gz              (13,270 provs + 6-tier dejure + cultures + faiths + CSR adj)
  6. history_1066.json.gz              (1066.9.15 real CK3 realms & direct vassals)
  7. history_867.json.gz               (867.1.1 real CK3 realms & direct vassals)
"""

import collections
import colorsys
import gzip
import json
import os
import re
import struct
import time

import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None

CK3_GAME = r"D:\SteamLibrary\steamapps\common\Crusader Kings III\game"
OUT_DIR = r"F:\WorldBox New Mod\CK3TabletopMod\Data\CK3Native"
SCRATCH_DIR = r"C:\Users\24908\.gemini\antigravity\brain\e81f5f66-21a7-4a14-836e-efd76f470e9a\scratch"

IND_W, IND_H = 9216, 4608
TEX_W, TEX_H = 4096, 2048
FLATMAP_W, FLATMAP_H = 2048, 1024

TERRAIN_ENUM = {
    "plains": 1, "hills": 2, "mountains": 3, "drylands": 4, "forest": 5,
    "desert": 6, "jungle": 7, "taiga": 8, "steppe": 9, "wetlands": 10,
    "desert_mountains": 11, "farmlands": 12, "floodplains": 13, "terraced_hills": 14, "oasis": 15,
}

# Architecture style enum: 0=EastAsia, 1=Japanese, 2=SEAsia, 3=Western, 4=Byzantine, 5=MENA, 6=Indian, 7=Steppe
def infer_arch_from_heritage(heritage, cult_key):
    s = ((heritage or "") + " " + (cult_key or "")).lower()
    if any(k in s for k in ("japonic", "japanese", "yamato", "ryukyu", "ainu")):
        return 1
    if any(k in s for k in ("chinese", "han", "korean", "goryeo", "silla", "baekje", "tangut", "khitan", "jurchen", "bai")):
        return 0
    if any(k in s for k in ("viet", "khmer", "mon", "burm", "tai", "malay", "java", "sunda", "tagalog", "visaya", "austronesian", "kra_dai", "pyu", "cham")):
        return 2
    if any(k in s for k in ("byzantine", "greek", "armenian", "georgian", "caucasian", "vlach", "bulgarian", "serbian")):
        return 4
    if any(k in s for k in ("arabic", "iranian", "persian", "berber", "maghreb", "levant", "egypt", "syriac", "kurdish", "afghan", "east_african", "somali", "ethiop", "nubian")):
        return 5
    if any(k in s for k in ("indo_aryan", "dravidian", "tibetan", "indian", "rajput", "tamil", "bengali", "marathi", "kannada", "telugu", "sinhala", "nepali", "gujarati", "punjabi")):
        return 6
    if any(k in s for k in ("mongolic", "turkic", "steppe", "kipchak", "cuman", "pecheneg", "khazar", "oghuz", "karluk", "uyghur", "kirghiz", "buryat", "oirat", "west_african", "sahel", "akan", "yoruba", "senegambian", "central_african")):
        return 7
    return 3  # Western default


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
    h = (h or "#808080").lstrip("#")
    if len(h) < 6:
        return (128, 128, 128)
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16))


def parse_ck3_color(text):
    m_hsv = re.search(r'hsv\s*\{\s*([0-9.]+)\s+([0-9.]+)\s+([0-9.]+)\s*\}', text)
    if m_hsv:
        h, s, v = float(m_hsv.group(1)), float(m_hsv.group(2)), float(m_hsv.group(3))
        if h > 1.05:
            h /= 360.0
        if s > 1.05:
            s /= 100.0
        if v > 1.05:
            v /= 100.0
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


def clean_fallback(key):
    if not key:
        return ""
    stem = key[2:] if len(key) > 2 and key[1] == "_" else key
    stem = re.sub(r'^(dynn|dynnp)_', '', stem)
    return " ".join(w.capitalize() for w in stem.split("_"))


def parse_default_map(path):
    sets = {k: set() for k in ("sea_zones", "impassable_seas", "lakes", "river_provinces", "impassable_mountains")}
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


def parse_adjacencies_csv(path, max_id):
    edges = []
    with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
        for line in f:
            line = line.strip()
            if not line or line.startswith("#") or line.startswith("From"):
                continue
            parts = line.split(";")
            if len(parts) < 3:
                continue
            try:
                a, b = int(parts[0]), int(parts[1])
            except ValueError:
                continue
            if 0 < a <= max_id and 0 < b <= max_id and a != b:
                edges.append((a, b))
    return edges


def parse_province_terrain(path):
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


def parse_landed_titles(lt_dir):
    titles = {}
    prov_to_chain = {}
    title_pat = re.compile(r"^([hekdbc]_[A-Za-z0-9_\-']+)\s*=\s*\{")
    prov_pat = re.compile(r'province\s*=\s*(\d+)')
    cap_pat = re.compile(r"capital\s*=\s*(c_[A-Za-z0-9_\-']+)")
    col_pat = re.compile(r'\bcolor\s*=\s*(?:hsv\s*)?\{[^}]+\}')

    for fn in sorted(os.listdir(lt_dir)):
        if not fn.endswith(".txt") or "noble_family" in fn or "ecclesiastical" in fn:
            continue
        with open(os.path.join(lt_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            lines = f.readlines()
        stack = []
        depth = 0
        for raw in lines:
            line = raw.split("#")[0].strip()
            if not line:
                continue
            m_t = title_pat.match(line)
            if m_t:
                tkey = m_t.group(1)
                parent = stack[-1][1] if stack else None
                if tkey not in titles:
                    titles[tkey] = {
                        "tier": tkey[0], "color": None, "capital": None,
                        "parent": parent, "provinces": [], "prov_set": set()
                    }
                elif parent and titles[tkey]["parent"] is None:
                    titles[tkey]["parent"] = parent
                stack.append((depth, tkey))

            cur = stack[-1][1] if stack else None
            if cur and depth == stack[-1][0] + (1 if not m_t else 0):
                if titles[cur]["color"] is None:
                    mc = col_pat.search(line)
                    if mc:
                        titles[cur]["color"] = parse_ck3_color(mc.group(0))
                if titles[cur]["capital"] is None:
                    mcap = cap_pat.search(line)
                    if mcap:
                        titles[cur]["capital"] = mcap.group(1)
                mp = prov_pat.search(line)
                if mp:
                    pid = int(mp.group(1))
                    chain = {"c": None, "d": None, "k": None, "e": None, "h": None}
                    for _, sk in stack:
                        if sk[0] in chain:
                            chain[sk[0]] = sk
                            if pid not in titles[sk]["prov_set"]:
                                titles[sk]["prov_set"].add(pid)
                                titles[sk]["provinces"].append(pid)
                    prov_to_chain[pid] = (chain["c"], chain["d"], chain["k"], chain["e"], chain["h"])
            depth += line.count("{") - line.count("}")
            while stack and depth <= stack[-1][0]:
                stack.pop()
    return titles, prov_to_chain


def load_all_localizations(loc_root):
    """Load key -> localized string for titles, cultures, faiths, dynasties, character names."""
    loc = {}
    pat = re.compile(r'^\s*([A-Za-z0-9_-]+):\d*\s+"([^"]+)"')
    files_list = []
    for root, _, files in os.walk(loc_root):
        for fn in sorted(files):
            if not fn.endswith(".yml"):
                continue
            fl = fn.lower()
            # Focus on title, culture, religion, dynasty, character name files
            if any(k in fl for k in ("title", "culture", "religion", "faith", "rite", "dynast", "character_names", "china", "japan", "korea", "tgp", "bookmark")):
                prio = 0 if (fn.startswith("titles_l_") or fn.startswith("dynasty_names")) else (1 if "cultural" not in fl else 2)
                files_list.append((prio, os.path.join(root, fn)))
    files_list.sort()
    for _, path in files_list:
        with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
            for line in f:
                m = pat.match(line)
                if m:
                    k, v = m.group(1), m.group(2)
                    v = re.sub(r'\[[^\]]+\]', '', v).strip()
                    if v and k not in loc:
                        loc[k] = v
    return loc


def parse_cultures(c_dir):
    """Parse common/culture/cultures/*.txt -> {key: (colorHex, heritage)}."""
    out = {}
    if not os.path.isdir(c_dir):
        return out
    key_pat = re.compile(r'^([a-z0-9_]+)\s*=\s*\{')
    her_pat = re.compile(r'heritage\s*=\s*([a-z0-9_]+)')
    col_pat = re.compile(r'\bcolor\s*=\s*(?:hsv\s*)?\{[^}]+\}')
    for fn in sorted(os.listdir(c_dir)):
        if not fn.endswith(".txt"):
            continue
        with open(os.path.join(c_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            cur = None
            depth = 0
            for raw in f:
                line = raw.split("#")[0].strip()
                if not line:
                    continue
                if depth == 0:
                    m = key_pat.match(line)
                    if m:
                        cur = m.group(1)
                        out.setdefault(cur, [None, None])
                elif cur and depth == 1:
                    if out[cur][0] is None:
                        mc = col_pat.search(line)
                        if mc:
                            out[cur][0] = parse_ck3_color(mc.group(0))
                    if out[cur][1] is None:
                        mh = her_pat.search(line)
                        if mh:
                            out[cur][1] = mh.group(1)
                depth += line.count("{") - line.count("}")
                if depth <= 0:
                    depth = 0
                    cur = None
    return out


def parse_faiths(r_root):
    """Parse common/religion/**/*.txt to extract faith_key -> colorHex."""
    out = {}
    if not os.path.isdir(r_root):
        return out
    key_pat = re.compile(r'^([a-z0-9_]+)\s*=\s*\{')
    col_pat = re.compile(r'\bcolor\s*=\s*(?:hsv\s*)?\{[^}]+\}')
    for root, _, files in os.walk(r_root):
        for fn in sorted(files):
            if not fn.endswith(".txt"):
                continue
            with open(os.path.join(root, fn), "r", encoding="utf-8-sig", errors="replace") as f:
                in_faiths = False
                faiths_depth = -1
                cur_faith = None
                depth = 0
                for raw in f:
                    line = raw.split("#")[0].strip()
                    if not line:
                        continue
                    if not in_faiths and re.match(r'^(faiths|rites)\s*=\s*\{', line):
                        in_faiths = True
                        faiths_depth = depth + 1
                    elif in_faiths and depth == faiths_depth:
                        m = key_pat.match(line)
                        if m:
                            cur_faith = m.group(1)
                            out.setdefault(cur_faith, None)
                    elif in_faiths and cur_faith and depth == faiths_depth + 1:
                        if out[cur_faith] is None:
                            mc = col_pat.search(line)
                            if mc:
                                out[cur_faith] = parse_ck3_color(mc.group(0))
                    depth += line.count("{") - line.count("}")
                    if in_faiths and depth < faiths_depth:
                        in_faiths = False
                        cur_faith = None
                    elif cur_faith and depth <= faiths_depth:
                        cur_faith = None
    return out


def parse_province_history(p_dir, target_date=10660915):
    """Parse history/provinces/*.txt -> {pid: (culture, faith, holding)} at target_date."""
    out = {}
    pid_pat = re.compile(r'^(\d+)\s*=\s*\{')
    date_pat = re.compile(r'^(\d+)\.(\d+)\.(\d+)\s*=\s*\{')
    kv_pat = re.compile(r'^(culture|religion|rite|faith|holding)\s*=\s*"?([A-Za-z0-9_\-]+)"?')
    for fn in sorted(os.listdir(p_dir)):
        if not fn.endswith(".txt"):
            continue
        with open(os.path.join(p_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            cur_pid = None
            depth = 0
            cur_date_ok = True
            date_depth = -1
            for raw in f:
                line = raw.split("#")[0].strip()
                if not line:
                    continue
                if depth == 0:
                    mp = pid_pat.match(line)
                    if mp:
                        cur_pid = int(mp.group(1))
                        out.setdefault(cur_pid, [None, None, None])
                elif cur_pid is not None:
                    if depth == 1:
                        md = date_pat.match(line)
                        if md:
                            dt = int(md.group(1)) * 10000 + int(md.group(2)) * 100 + int(md.group(3))
                            cur_date_ok = (dt <= target_date)
                            date_depth = 1
                        else:
                            mk = kv_pat.match(line)
                            if mk:
                                k, v = mk.group(1), mk.group(2)
                                if k == "culture": out[cur_pid][0] = v
                                elif k in ("religion", "rite"): out[cur_pid][1] = v
                                elif k == "holding": out[cur_pid][2] = v
                    elif depth == 2 and date_depth == 1 and cur_date_ok:
                        mk = kv_pat.match(line)
                        if mk:
                            k, v = mk.group(1), mk.group(2)
                            if k == "culture": out[cur_pid][0] = v
                            elif k in ("religion", "rite"): out[cur_pid][1] = v
                            elif k == "holding": out[cur_pid][2] = v
                depth += line.count("{") - line.count("}")
                if depth <= 1 and date_depth == 1:
                    date_depth = -1
                    cur_date_ok = True
                if depth <= 0:
                    depth = 0
                    cur_pid = None
    return out


def parse_dynasties(d_dir):
    """Parse common/dynasties/*.txt -> {dynasty_id_str: name_key}."""
    out = {}
    if not os.path.isdir(d_dir):
        return out
    id_pat = re.compile(r'^([A-Za-z0-9_]+)\s*=\s*\{')
    nm_pat = re.compile(r'^name\s*=\s*"?([A-Za-z0-9_]+)"?')
    for fn in sorted(os.listdir(d_dir)):
        if not fn.endswith(".txt"):
            continue
        with open(os.path.join(d_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            cur = None
            depth = 0
            for raw in f:
                line = raw.split("#")[0].strip()
                if not line:
                    continue
                if depth == 0:
                    m = id_pat.match(line)
                    if m:
                        cur = m.group(1)
                elif cur and depth == 1:
                    mn = nm_pat.match(line)
                    if mn and cur not in out:
                        out[cur] = mn.group(1)
                depth += line.count("{") - line.count("}")
                if depth <= 0:
                    depth = 0
                    cur = None
    return out


def parse_characters(c_dir):
    """Parse history/characters/*.txt -> {char_id_str: (name, dynasty_id, culture, faith)}."""
    out = {}
    id_pat = re.compile(r'^([A-Za-z0-9_]+)\s*=\s*\{')
    kv_pat = re.compile(r'^(name|dynasty|dynasty_house|culture|religion|rite)\s*=\s*"?([^"\s{}]+)"?')
    for fn in sorted(os.listdir(c_dir)):
        if not fn.endswith(".txt"):
            continue
        with open(os.path.join(c_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            cur = None
            depth = 0
            for raw in f:
                line = raw.split("#")[0].strip()
                if not line:
                    continue
                if depth == 0:
                    m = id_pat.match(line)
                    if m:
                        cur = m.group(1)
                        out[cur] = ["", "", "", ""]
                elif cur and depth == 1:
                    mk = kv_pat.match(line)
                    if mk:
                        k, v = mk.group(1), mk.group(2)
                        if k == "name" and not out[cur][0]: out[cur][0] = v
                        elif k == "dynasty" and not out[cur][1]: out[cur][1] = v
                        elif k == "culture" and not out[cur][2]: out[cur][2] = v
                        elif k in ("religion", "rite") and not out[cur][3]: out[cur][3] = v
                depth += line.count("{") - line.count("}")
                if depth <= 0:
                    depth = 0
                    cur = None
    return out


def tokenize_pdx(text):
    tokens = []
    i, n = 0, len(text)
    while i < n:
        c = text[i]
        if c == "#":
            nl = text.find("\n", i)
            if nl < 0: break
            i = nl + 1
        elif c in " \t\r\n":
            i += 1
        elif c in "{}=<>":
            tokens.append(c)
            i += 1
        elif c == '"':
            j = i + 1
            while j < n and text[j] != '"':
                j += 1
            tokens.append(text[i + 1:j])
            i = j + 1
        else:
            j = i
            while j < n and text[j] not in " \t\r\n{}=<>#\"":
                j += 1
            tokens.append(text[i:j])
            i = j
    return tokens


def parse_date_int(tok):
    parts = tok.split(".")
    if len(parts) != 3:
        return None
    try:
        return int(parts[0]) * 10000 + int(parts[1]) * 100 + int(parts[2])
    except ValueError:
        return None


def parse_title_history_for_date(ht_dir, target_date):
    """
    Parse all history/titles/*.txt up to target_date (e.g. 10660915 or 8670101).
    Returns dict[title_key -> {holder, liege, gov, hist_name, hist_color}].
    """
    states = {}

    def skip_val(toks, pos):
        if pos >= len(toks):
            return pos
        if toks[pos] != "{":
            return pos + 1
        depth = 0
        while pos < len(toks):
            if toks[pos] == "{": depth += 1
            elif toks[pos] == "}":
                depth -= 1
                if depth <= 0:
                    return pos + 1
            pos += 1
        return pos

    for fn in sorted(os.listdir(ht_dir)):
        if not fn.endswith(".txt"):
            continue
        with open(os.path.join(ht_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            toks = tokenize_pdx(f.read())
        pos, n = 0, len(toks)
        while pos < n:
            tkey = toks[pos]
            pos += 1
            if pos >= n or toks[pos] != "=":
                continue
            pos += 1
            if not (len(tkey) > 2 and tkey[1] == "_" and tkey[0] in "hekdbc") or pos >= n or toks[pos] != "{":
                pos = skip_val(toks, pos)
                continue
            pos += 1  # consume '{'
            st = states.setdefault(tkey, {
                "holder": "", "holder_d": -1,
                "liege": "", "liege_d": -1,
                "gov": "", "gov_d": -1,
                "hist_name": "", "hist_name_d": -1,
                "hist_color": None, "hist_color_d": -1,
            })
            while pos < n and toks[pos] != "}":
                prop = toks[pos]
                pos += 1
                if pos >= n or toks[pos] != "=":
                    continue
                pos += 1
                dt = parse_date_int(prop)
                if dt is not None and pos < n and toks[pos] == "{":
                    if dt <= target_date:
                        pos += 1  # consume '{'
                        while pos < n and toks[pos] != "}":
                            k = toks[pos]
                            pos += 1
                            if pos >= n or toks[pos] != "=":
                                continue
                            pos += 1
                            if k == "holder" and pos < n and toks[pos] != "{":
                                v = toks[pos]; pos += 1
                                if dt >= st["holder_d"]:
                                    st["holder"] = v; st["holder_d"] = dt
                            elif k == "liege" and pos < n and toks[pos] != "{":
                                v = toks[pos]; pos += 1
                                if dt >= st["liege_d"]:
                                    st["liege"] = v; st["liege_d"] = dt
                            elif k == "government" and pos < n and toks[pos] != "{":
                                v = toks[pos]; pos += 1
                                if dt >= st["gov_d"]:
                                    st["gov"] = v; st["gov_d"] = dt
                            elif k == "effect" and pos < n and toks[pos] == "{":
                                pos += 1
                                edepth = 1
                                while pos < n and edepth > 0:
                                    ek = toks[pos]
                                    if ek == "{": edepth += 1; pos += 1
                                    elif ek == "}": edepth -= 1; pos += 1
                                    elif ek == "set_title_name" and pos + 2 < n and toks[pos + 1] == "=" and toks[pos + 2] != "{":
                                        v = toks[pos + 2]; pos += 3
                                        if dt >= st["hist_name_d"]:
                                            st["hist_name"] = v; st["hist_name_d"] = dt
                                    elif ek == "set_title_color" and pos + 5 < n and toks[pos + 1] == "=" and toks[pos + 2] == "{":
                                        try:
                                            r, g, b = float(toks[pos + 3]), float(toks[pos + 4]), float(toks[pos + 5])
                                            if max(r, g, b) <= 1.05:
                                                r, g, b = r * 255.0, g * 255.0, b * 255.0
                                            hx = f"#{int(min(255,max(0,round(r)))):02X}{int(min(255,max(0,round(g)))):02X}{int(min(255,max(0,round(b)))):02X}"
                                            if dt >= st["hist_color_d"]:
                                                st["hist_color"] = hx; st["hist_color_d"] = dt
                                        except ValueError:
                                            pass
                                        pos = skip_val(toks, pos + 2)
                                    elif ek == "change_government" and pos + 2 < n and toks[pos + 1] == "=" and toks[pos + 2] != "{":
                                        v = toks[pos + 2]; pos += 3
                                        if dt >= st["gov_d"]:
                                            st["gov"] = v; st["gov_d"] = dt
                                    else:
                                        pos += 1
                            else:
                                pos = skip_val(toks, pos)
                        if pos < n and toks[pos] == "}":
                            pos += 1
                    else:
                        pos = skip_val(toks, pos)
                else:
                    pos = skip_val(toks, pos)
            if pos < n and toks[pos] == "}":
                pos += 1
    return states


def map_ck3_gov(gov_str, title_key, arch, tier):
    """Map CK3 government string -> 0=Tribal, 1=Nomad, 2=Feudal, 3=Clan, 4=Republic, 5=Administrative, 6=Celestial."""
    g = (gov_str or "").lower()
    if "celestial" in g or "meritocratic" in g: return 6
    if "administrative" in g or "ritsuryo" in g: return 5
    if "republic" in g: return 4
    if "clan" in g: return 3
    if "nomad" in g: return 1
    if "tribal" in g: return 0
    if "feudal" in g or "soryo" in g: return 2
    # Smart historical fallback by title/arch (Byzantium & Japan are Administrative)
    if title_key in ("e_byzantium", "e_japan"): return 5
    if title_key == "h_china" or (arch == 0 and tier >= 4): return 6
    if arch == 5: return 3
    if arch == 7: return 1
    return 2


def tier_num(tkey):
    return {"b": 0, "c": 1, "d": 2, "k": 3, "e": 4, "h": 5}.get(tkey[0] if tkey else "", 1)


def compute_dist_to_mask(mask, max_dist=16):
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


def build_history_snapshot(date_str, date_int, title_zh, ht_dir, counties, county_idx_by_key, titles, chars, dyns, loc_zh, loc_en, cult_arch_by_id):
    t0 = time.time()
    hist = parse_title_history_for_date(ht_dir, date_int)

    # Map holder -> highest held title (in case a ruler's personal domain county doesn't explicitly set liege)
    holder_best_title = {}
    for tkey, st in hist.items():
        h = st["holder"]
        if not h or h == "0":
            continue
        tn = tier_num(tkey)
        prev = holder_best_title.get(h)
        if prev is None or tn > prev[0]:
            holder_best_title[h] = (tn, tkey)

    def resolve_chain(ckey):
        """Return (top_title, direct_vassal_title) for an owned county."""
        st = hist.get(ckey)
        if not st or not st["holder"] or st["holder"] == "0":
            return None, None
        chain = [ckey]
        cur = ckey
        seen = {ckey}
        while True:
            cst = hist.get(cur)
            nxt = None
            if cst and cst["liege"] and cst["liege"] != "0" and cst["liege"] in hist:
                nxt = cst["liege"]
            elif cst and cst["holder"] and cst["holder"] != "0":
                bt = holder_best_title.get(cst["holder"])
                if bt and bt[1] != cur and tier_num(bt[1]) > tier_num(cur):
                    nxt = bt[1]
            if not nxt or nxt in seen:
                break
            seen.add(nxt)
            chain.append(nxt)
            cur = nxt
        top = chain[-1]
        # Direct vassal: highest title in chain strictly below top whose holder != top's holder
        top_holder = hist.get(top, {}).get("holder", "")
        vassal = top
        for tk in reversed(chain[:-1]):
            if hist.get(tk, {}).get("holder", "") != top_holder:
                vassal = tk
                break
        return top, vassal

    n_counties = len(counties)
    county_top_key = [None] * n_counties
    county_vas_key = [None] * n_counties
    realm_keys_set = set()
    vassal_parent_map = {}

    for ci, cobj in enumerate(counties):
        top, vas = resolve_chain(cobj["key"])
        if top is None:
            continue
        county_top_key[ci] = top
        county_vas_key[ci] = vas
        realm_keys_set.add(top)
        realm_keys_set.add(vas)
        if vas != top:
            vassal_parent_map[vas] = top

    # Count counties per realm key to find capital & sort cleanly
    realm_counties = collections.defaultdict(list)
    for ci in range(n_counties):
        tk = county_top_key[ci]
        vk = county_vas_key[ci]
        if tk: realm_counties[tk].append(ci)
        if vk and vk != tk: realm_counties[vk].append(ci)

    sorted_rkeys = sorted(realm_keys_set, key=lambda k: (-tier_num(k), -len(realm_counties[k]), k))
    rkey_to_id = {k: i for i, k in enumerate(sorted_rkeys)}

    realms = []
    for rid, rkey in enumerate(sorted_rkeys):
        st = hist.get(rkey, {})
        h_id = st.get("holder", "")
        cinfo = chars.get(h_id, ["", "", "", ""])
        # Realm name: prefer historical set_title_name -> official title loc -> fallback
        hname_key = st.get("hist_name", "")
        if hname_key:
            nzh = loc_zh.get(hname_key) or loc_zh.get(rkey) or loc_en.get(hname_key) or clean_fallback(hname_key)
            nen = loc_en.get(hname_key) or loc_en.get(rkey) or clean_fallback(hname_key)
        else:
            nzh = loc_zh.get(rkey) or loc_en.get(rkey) or clean_fallback(rkey)
            nen = loc_en.get(rkey) or clean_fallback(rkey)
        # Ruler & Dynasty names
        r_raw = cinfo[0]
        ruler_zh = loc_zh.get(r_raw) or r_raw or nzh
        dyn_key = dyns.get(cinfo[1], "")
        dynasty_zh = loc_zh.get(dyn_key) or loc_en.get(dyn_key) or clean_fallback(dyn_key) or ""
        # Color: historical color -> landed_titles color -> deterministic
        col = st.get("hist_color") or (titles[rkey]["color"] if rkey in titles and titles[rkey]["color"] else None) or deterministic_color(rkey)
        # Capital county & prov
        cap_c_idx = -1
        if rkey in titles and titles[rkey]["capital"] in county_idx_by_key:
            cap_c_idx = county_idx_by_key[titles[rkey]["capital"]]
        elif rkey in county_idx_by_key:
            cap_c_idx = county_idx_by_key[rkey]
        elif realm_counties[rkey]:
            cap_c_idx = realm_counties[rkey][0]
        cap_prov = counties[cap_c_idx]["capProv"] if cap_c_idx >= 0 else 0
        # Arch from ruler culture or capital county culture
        arch = infer_arch_from_heritage("", cinfo[2]) if cinfo[2] else (cult_arch_by_id[counties[cap_c_idx]["cult"]] if cap_c_idx >= 0 else 3)
        t_lvl = tier_num(rkey)
        gov = map_ck3_gov(st.get("gov", ""), rkey, arch, t_lvl)
        liege_key = vassal_parent_map.get(rkey)
        liege_rid = rkey_to_id[liege_key] if liege_key in rkey_to_id else -1

        realms.append({
            "id": rid,
            "titleKey": rkey,
            "nameZh": nzh,
            "nameEn": nen,
            "rulerZh": ruler_zh,
            "dynastyZh": dynasty_zh,
            "tier": t_lvl,
            "gov": gov,
            "arch": arch,
            "col": col,
            "capProv": cap_prov,
            "capCounty": cap_c_idx,
            "liegeRealmId": liege_rid,
        })

    county_realm = [rkey_to_id[k] if k is not None else -1 for k in county_top_key]
    county_vassal = [rkey_to_id[k] if k is not None else -1 for k in county_vas_key]

    indep_cnt = sum(1 for r in realms if r["liegeRealmId"] == -1)
    owned_c = sum(1 for x in county_realm if x >= 0)
    print(f"  [History {date_str}] built in {time.time()-t0:.2f}s | ownedCounties={owned_c}/{n_counties} | totalRealms={len(realms)} (independent={indep_cnt})")
    return {
        "date": date_str,
        "titleZh": title_zh,
        "countyRealm": county_realm,
        "countyVassal": county_vassal,
        "realms": realms,
    }


def main():
    t_all = time.time()
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(SCRATCH_DIR, exist_ok=True)

    print("=== 1. Parsing CK3 metadata (strictly read-only) ===")
    map_dir = os.path.join(CK3_GAME, "map_data")
    default_sets = parse_default_map(os.path.join(map_dir, "default.map"))
    rgb_to_id, max_prov = parse_definition_csv(os.path.join(map_dir, "definition.csv"))
    adj_csv = parse_adjacencies_csv(os.path.join(map_dir, "adjacencies.csv"), max_prov)
    prov_terrain = parse_province_terrain(os.path.join(CK3_GAME, "common", "province_terrain", "00_province_terrain.txt"))
    titles, prov_to_chain = parse_landed_titles(os.path.join(CK3_GAME, "common", "landed_titles"))
    loc_zh = load_all_localizations(os.path.join(CK3_GAME, "localization", "simp_chinese"))
    loc_en = load_all_localizations(os.path.join(CK3_GAME, "localization", "english"))
    cult_defs = parse_cultures(os.path.join(CK3_GAME, "common", "culture", "cultures"))
    faith_defs = parse_faiths(os.path.join(CK3_GAME, "common", "religion"))
    prov_hist = parse_province_history(os.path.join(CK3_GAME, "history", "provinces"), 10660915)
    dyns = parse_dynasties(os.path.join(CK3_GAME, "common", "dynasties"))
    chars = parse_characters(os.path.join(CK3_GAME, "history", "characters"))
    print(f"  maxProv={max_prov}, titles={len(titles)}, locZh={len(loc_zh)}, cultures={len(cult_defs)}, faiths={len(faith_defs)}, chars={len(chars)}")

    print("=== 2. Decoding full 9216x4608 provinces.png + adjacency + 4608x2304 indirection ===")
    t0 = time.time()
    prov_rgb_full = np.array(Image.open(os.path.join(map_dir, "provinces.png")).convert("RGB"), dtype=np.uint32)
    H_full, W_full, _ = prov_rgb_full.shape
    packed_full = (prov_rgb_full[:, :, 0] << 16) | (prov_rgb_full[:, :, 1] << 8) | prov_rgb_full[:, :, 2]
    uniq_rgb, inv_full = np.unique(packed_full, return_inverse=True)
    lut_rgb = np.array([rgb_to_id.get(int(u), 0) for u in uniq_rgb], dtype=np.uint16)
    prov_full_n = lut_rgb[inv_full].reshape((H_full, W_full))  # North-up

    # Compute exact centroids & pixel counts at full 9216x4608 (flipped to South-to-North for cy!)
    prov_full_s = np.flipud(prov_full_n)
    flat_s = prov_full_s.ravel()
    ys_s, xs_s = np.divmod(np.arange(flat_s.size, dtype=np.int64), W_full)
    px_cnt = np.bincount(flat_s, minlength=max_prov + 1)
    sum_x = np.bincount(flat_s, weights=xs_s, minlength=max_prov + 1)
    sum_y = np.bincount(flat_s, weights=ys_s, minlength=max_prov + 1)
    cx_arr = [round(float(sum_x[i] / px_cnt[i] / W_full), 4) if px_cnt[i] > 0 else 0.0 for i in range(max_prov + 1)]
    cy_arr = [round(float(sum_y[i] / px_cnt[i] / H_full), 4) if px_cnt[i] > 0 else 0.0 for i in range(max_prov + 1)]

    # Build full native 9216x4608 indirection (South-to-North, 100% lossless original provinces.png!)
    ind_s = np.ascontiguousarray(prov_full_s, dtype=np.uint16)
    present_full = set(np.nonzero(px_cnt > 0)[0].tolist()) - {0}
    print(f"  [Indirection {IND_W}x{IND_H}] built in {time.time()-t0:.2f}s | aliveProvs={len(present_full)}/{len(present_full)} (100% lossless)")

    ind_path = os.path.join(OUT_DIR, f"indirection_{IND_W}x{IND_H}.bin.gz")
    with gzip.open(ind_path, "wb", compresslevel=9) as f:
        f.write(ind_s.astype("<u2").tobytes())
    print(f"  Wrote {ind_path} ({os.path.getsize(ind_path)/1048576:.2f} MB)")
    # Remove superseded 4608x2304 indirection if present so deploy stays lean
    old_ind = os.path.join(OUT_DIR, "indirection_4608x2304.bin.gz")
    if os.path.exists(old_ind):
        os.remove(old_ind)

    # Build full CSR adjacency graph from 9216x4608 horizontal/vertical contacts + adjacencies.csv
    t1 = time.time()
    h_diff = prov_full_s[:, :-1] != prov_full_s[:, 1:]
    a1 = prov_full_s[:, :-1][h_diff].astype(np.uint64)
    b1 = prov_full_s[:, 1:][h_diff].astype(np.uint64)
    v_diff = prov_full_s[:-1, :] != prov_full_s[1:, :]
    a2 = prov_full_s[:-1, :][v_diff].astype(np.uint64)
    b2 = prov_full_s[1:, :][v_diff].astype(np.uint64)
    aa = np.concatenate([a1, a2])
    bb = np.concatenate([b1, b2])
    valid_e = (aa > 0) & (bb > 0)
    aa, bb = aa[valid_e], bb[valid_e]
    lo = np.minimum(aa, bb)
    hi = np.maximum(aa, bb)
    packed_edges = np.unique((lo << 16) | hi)

    adj_sets = [set() for _ in range(max_prov + 1)]
    for pe in packed_edges.tolist():
        u = (pe >> 16) & 0xFFFF
        v = pe & 0xFFFF
        adj_sets[u].add(v)
        adj_sets[v].add(u)
    for u, v in adj_csv:
        adj_sets[u].add(v)
        adj_sets[v].add(u)

    adj_off = [0]
    adj_nbr = []
    for pid in range(max_prov + 1):
        nbrs = sorted(adj_sets[pid])
        adj_nbr.extend(nbrs)
        adj_off.append(len(adj_nbr))
    print(f"  [Adjacency CSR] built in {time.time()-t1:.2f}s | directedEdges={len(adj_nbr)} (incl {len(adj_csv)} csv crossings)")

    print(f"=== 3. Baking height_rivers_{TEX_W}x{TEX_H}.png, macro_colormap_{TEX_W}x{TEX_H}.jpg, flatmap ===")
    t2 = time.time()
    hm_n = np.array(Image.open(os.path.join(map_dir, "heightmap.png")).resize((TEX_W, TEX_H), Image.BILINEAR), dtype=np.float32)
    riv_full = np.array(Image.open(os.path.join(map_dir, "rivers.png")))
    prov_tex_n = np.array(Image.fromarray(prov_full_n).resize((TEX_W, TEX_H), Image.NEAREST))

    # Anti-aliased 4K river mask with tapered width intensity (narrow tributaries soft, major rivers rich!)
    riv_weight_full = np.zeros(riv_full.shape, dtype=np.float32)
    riv_weight_full[(riv_full >= 0) & (riv_full <= 2)] = 0.55
    riv_weight_full[(riv_full >= 3) & (riv_full <= 4)] = 0.72
    riv_weight_full[(riv_full >= 5) & (riv_full <= 7)] = 0.88
    riv_weight_full[(riv_full >= 8) & (riv_full <= 12)] = 1.00
    # Bilinear + slight max-preserve downsample to 4096x2048 for silky anti-aliased rivers
    riv_bilin = np.array(Image.fromarray((riv_weight_full * 255.0).astype(np.uint8)).resize((TEX_W, TEX_H), Image.BILINEAR), dtype=np.float32) / 255.0
    ys_r, xs_r = np.where((riv_full >= 3) & (riv_full <= 12))
    riv_max = np.zeros((TEX_H, TEX_W), dtype=np.float32)
    ty_r = np.clip((ys_r.astype(np.int64) * TEX_H) // riv_full.shape[0], 0, TEX_H - 1)
    tx_r = np.clip((xs_r.astype(np.int64) * TEX_W) // riv_full.shape[1], 0, TEX_W - 1)
    np.maximum.at(riv_max, (ty_r, tx_r), riv_weight_full[ys_r, xs_r])
    # Soft 3x3 Gaussian-like smoothing kernel [1 2 1] / 16 to eliminate stair-stepping on river banks
    riv_comb = np.maximum(riv_bilin * 1.15, riv_max * 0.92)
    p = np.pad(riv_comb, 1, mode="edge")
    riv_smooth = (
        p[:-2, :-2] + 2.0 * p[:-2, 1:-1] + p[:-2, 2:]
        + 2.0 * p[1:-1, :-2] + 4.0 * p[1:-1, 1:-1] + 2.0 * p[1:-1, 2:]
        + p[2:, :-2] + 2.0 * p[2:, 1:-1] + p[2:, 2:]
    ) / 16.0
    riv_mask_n = np.clip(np.round(np.maximum(riv_comb * 0.65 + riv_smooth * 0.55, riv_smooth) * 255.0), 0, 255).astype(np.uint8)

    sea_riv_n = np.array(Image.fromarray(riv_full).resize((TEX_W, TEX_H), Image.NEAREST)) == 254
    cat_arr = [0] * (max_prov + 1)
    for pid in default_sets["sea_zones"]:
        if pid <= max_prov: cat_arr[pid] = 1
    for pid in default_sets["lakes"]:
        if pid <= max_prov: cat_arr[pid] = 2
    for pid in default_sets["river_provinces"]:
        if pid <= max_prov: cat_arr[pid] = 3
    for pid in default_sets["impassable_mountains"]:
        if pid <= max_prov: cat_arr[pid] = 4
    for pid in default_sets["impassable_seas"]:
        if pid <= max_prov: cat_arr[pid] = 5
    cat_lut = np.array(cat_arr, dtype=np.uint8)
    cat_tex = cat_lut[np.clip(prov_tex_n, 0, max_prov)]

    # Never drown real land provinces (cat 0/4) painted with rivers.png==254 (e.g. Papua/Bird's Head/Seram/Aru/Maldives!)
    # and preserve off-map decorative islands above CK3 WATERLEVEL (3932 in 16-bit heightmap.png).
    is_inland_water_n = (cat_tex == 2) | (cat_tex == 3)
    is_land_n = (~is_inland_water_n) & (
        (((cat_tex == 0) | (cat_tex == 4)) & ((~sea_riv_n) | (hm_n > 3650.0)))
        | ((cat_tex == 5) & (hm_n > 3932.0))
    )
    is_water_n = ~is_land_n

    # R: height (sea level fixed at 38/255, land 39..255)
    r_ch = np.zeros((TEX_H, TEX_W), dtype=np.uint8)
    land_n = ~is_water_n
    land_norm = np.clip((hm_n - 3700.0) / (46000.0 - 3700.0), 0.0, 1.0)
    r_ch[land_n] = np.clip(np.round(39.0 + land_norm[land_n] * 216.0), 39, 255).astype(np.uint8)
    # Smooth coastal depth gradient (up to 24px at 4K)
    dist_to_land = compute_dist_to_mask(land_n, max_dist=24)
    ocean_depth = np.clip(38.0 - dist_to_land.astype(np.float32) * 1.5, 0.0, 37.0).astype(np.uint8)
    r_ch[is_water_n] = ocean_depth[is_water_n]
    r_ch[is_inland_water_n] = 38

    # G: smooth anti-aliased rivers & inland lakes mask
    g_ch = riv_mask_n.copy()
    g_ch[is_inland_water_n] = 255
    g_ch[is_water_n & (~is_inland_water_n)] = 0

    # B: coastal water depth gradient (0=deep ocean .. 255=shoreline/land)
    b_ch = np.full((TEX_H, TEX_W), 255, dtype=np.uint8)
    b_ch[is_water_n] = np.clip(255 - dist_to_land[is_water_n].astype(np.int32) * 10, 0, 255).astype(np.uint8)

    # A: forest (0..127) / snow peak (128..255)
    terr_arr = [0] * (max_prov + 1)
    for pid, tname in prov_terrain.items():
        if pid <= max_prov:
            terr_arr[pid] = TERRAIN_ENUM.get(tname, 1)
    terr_lut = np.array(terr_arr, dtype=np.uint8)
    terr_tex = terr_lut[np.clip(prov_tex_n, 0, max_prov)]
    a_ch = np.zeros((TEX_H, TEX_W), dtype=np.uint8)
    is_forest_n = land_n & ((terr_tex == 5) | (terr_tex == 7) | (terr_tex == 8))
    a_ch[is_forest_n] = 100
    lat_n = 1.0 - (np.arange(TEX_H, dtype=np.float32)[:, None] / float(TEX_H))
    lon_n = np.arange(TEX_W, dtype=np.float32)[None, :] / float(TEX_W)
    wave_n = 0.024 * np.sin(lon_n * 23.0 + 0.7) + 0.015 * np.cos(lon_n * 47.0 - 1.2)
    snow_score = np.clip((hm_n - 26000.0) / 14000.0, 0.0, 1.0)
    arctic_score = np.clip((lat_n + wave_n - 0.88) / 0.10, 0.0, 1.0)
    snow_comb = np.maximum(snow_score, arctic_score * 0.85)
    is_snow_n = land_n & (snow_comb > 0.05)
    a_ch[is_snow_n] = np.clip(np.round(128.0 + snow_comb[is_snow_n] * 127.0), 128, 255).astype(np.uint8)

    hr_rgba = np.stack([r_ch, g_ch, b_ch, a_ch], axis=-1)
    hr_path = os.path.join(OUT_DIR, f"height_rivers_{TEX_W}x{TEX_H}.png")
    Image.fromarray(hr_rgba, mode="RGBA").save(hr_path, optimize=True)
    print(f"  Wrote {hr_path} ({os.path.getsize(hr_path)/1024:.1f} KB)")

    # 4K Macro colormap (Q90) & 2K flatmap_tgp
    cm_img = Image.open(os.path.join(CK3_GAME, "gfx", "map", "terrain", "colormap.dds")).convert("RGB").resize((TEX_W, TEX_H), Image.LANCZOS)
    cm_path = os.path.join(OUT_DIR, f"macro_colormap_{TEX_W}x{TEX_H}.jpg")
    cm_img.save(cm_path, quality=90, optimize=True)
    print(f"  Wrote {cm_path} ({os.path.getsize(cm_path)/1024:.1f} KB)")

    fm_src = os.path.join(CK3_GAME, "gfx", "map", "terrain", "flat_maps", "flatmap_tgp.dds")
    if not os.path.exists(fm_src):
        fm_src = os.path.join(CK3_GAME, "gfx", "map", "terrain", "flat_maps", "flatmap.dds")
    fm_img = Image.open(fm_src).convert("RGB").resize((FLATMAP_W, FLATMAP_H), Image.LANCZOS)
    fm_path = os.path.join(OUT_DIR, f"flatmap_{FLATMAP_W}x{FLATMAP_H}.jpg")
    fm_img.save(fm_path, quality=92, optimize=True)
    print(f"  Wrote {fm_path} ({os.path.getsize(fm_path)/1024:.1f} KB) in {time.time()-t2:.2f}s")

    # Remove superseded 2K height_rivers & macro_colormap if present
    for old_fn in ("height_rivers_2048x1024.png", "macro_colormap_2048x1024.jpg"):
        old_p = os.path.join(OUT_DIR, old_fn)
        if os.path.exists(old_p):
            os.remove(old_p)

    print("=== 4. Building provinces_db.json.gz (full 6-tier dejure + cultures + faiths) ===")
    # Cultures & Faiths tables
    cult_keys = sorted(set(cult_defs.keys()) | {v[0] for v in prov_hist.values() if v[0]})
    cult_id_map = {k: i for i, k in enumerate(cult_keys)}
    cultures_list = []
    cult_arch_by_id = []
    for i, ck in enumerate(cult_keys):
        cdef = cult_defs.get(ck, [None, None])
        col = cdef[0] or deterministic_color("cult_" + ck)
        arch = infer_arch_from_heritage(cdef[1], ck)
        cult_arch_by_id.append(arch)
        nzh = loc_zh.get(ck) or loc_en.get(ck) or clean_fallback(ck)
        cultures_list.append({"id": i, "key": ck, "nameZh": nzh, "col": col, "arch": arch})

    faith_keys = sorted(set(faith_defs.keys()) | {v[1] for v in prov_hist.values() if v[1]})
    faith_id_map = {k: i for i, k in enumerate(faith_keys)}
    faiths_list = []
    for i, fk in enumerate(faith_keys):
        col = faith_defs.get(fk) or deterministic_color("faith_" + fk)
        nzh = loc_zh.get(fk) or loc_en.get(fk) or clean_fallback(fk)
        faiths_list.append({"id": i, "key": fk, "nameZh": nzh, "col": col})

    # De Jure 6-tier tables (only landed titles with provinces or children)
    def tnames(k):
        en = loc_en.get(k) or clean_fallback(k)
        zh = loc_zh.get(k) or en
        return zh, en

    def tcol(k):
        return (titles[k]["color"] if k in titles and titles[k]["color"] else None) or deterministic_color(k)

    def ancestor_of(k, tier_ch):
        cur = k
        seen = set()
        while cur and cur not in seen:
            seen.add(cur)
            if cur[0] == tier_ch:
                return cur
            cur = titles[cur]["parent"] if cur in titles else None
        return None

    c_keys = sorted(k for k, v in titles.items() if k.startswith("c_") and v["provinces"])
    d_keys = sorted({ancestor_of(k, "d") for k in c_keys if ancestor_of(k, "d")})
    k_keys = sorted({ancestor_of(k, "k") for k in d_keys if ancestor_of(k, "k")})
    e_keys = sorted({ancestor_of(k, "e") for k in k_keys if ancestor_of(k, "e")})
    h_keys = sorted({k for k in titles if k.startswith("h_")})

    c_id = {k: i for i, k in enumerate(c_keys)}
    d_id = {k: i for i, k in enumerate(d_keys)}
    k_id = {k: i for i, k in enumerate(k_keys)}
    e_id = {k: i for i, k in enumerate(e_keys)}
    h_id = {k: i for i, k in enumerate(h_keys)}

    hegemonies_list = [{"id": h_id[k], "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1], "col": tcol(k)} for k in h_keys]
    empires_list = []
    for k in e_keys:
        hk = ancestor_of(k, "h")
        cc = c_id.get(titles[k]["capital"], -1)
        empires_list.append({
            "id": e_id[k], "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "hegId": h_id.get(hk, -1), "capCounty": cc, "col": tcol(k)
        })
    kingdoms_list = []
    for k in k_keys:
        ek = ancestor_of(k, "e")
        hk = ancestor_of(k, "h")
        cc = c_id.get(titles[k]["capital"], -1)
        kingdoms_list.append({
            "id": k_id[k], "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "empId": e_id.get(ek, -1), "hegId": h_id.get(hk, -1), "capCounty": cc, "col": tcol(k)
        })
    duchies_list = []
    for k in d_keys:
        kk = ancestor_of(k, "k")
        cc = c_id.get(titles[k]["capital"], -1)
        duchies_list.append({
            "id": d_id[k], "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "kingId": k_id.get(kk, -1), "capCounty": cc, "col": tcol(k)
        })

    county_of_prov = [-1] * (max_prov + 1)
    counties_list = []
    for k in c_keys:
        ci = c_id[k]
        dk = ancestor_of(k, "d")
        provs = titles[k]["provinces"]
        cap_p = provs[0]
        # Determine county culture & faith from capital province (or first prov with history)
        cu_idx, fa_idx = 0, 0
        for p in provs:
            ph = prov_hist.get(p)
            if ph and ph[0] in cult_id_map:
                cu_idx = cult_id_map[ph[0]]
                if ph[1] in faith_id_map:
                    fa_idx = faith_id_map[ph[1]]
                break
        for p in provs:
            if p <= max_prov:
                county_of_prov[p] = ci
        counties_list.append({
            "id": ci, "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "duchyId": d_id.get(dk, -1), "capProv": cap_p, "col": tcol(k),
            "cult": cu_idx, "faith": fa_idx,
        })

    db_obj = {
        "version": 1,
        "maxProvId": max_prov,
        "indW": IND_W,
        "indH": IND_H,
        "cat": cat_arr,
        "terrain": terr_arr,
        "cx": cx_arr,
        "cy": cy_arr,
        "countyOfProv": county_of_prov,
        "adjOff": adj_off,
        "adjNbr": adj_nbr,
        "counties": counties_list,
        "duchies": duchies_list,
        "kingdoms": kingdoms_list,
        "empires": empires_list,
        "hegemonies": hegemonies_list,
        "cultures": cultures_list,
        "faiths": faiths_list,
    }
    db_path = os.path.join(OUT_DIR, "provinces_db.json.gz")
    with gzip.open(db_path, "wb", compresslevel=9) as f:
        f.write(json.dumps(db_obj, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
    print(f"  Wrote {db_path} ({os.path.getsize(db_path)/1024:.1f} KB) | C={len(counties_list)} D={len(duchies_list)} K={len(kingdoms_list)} E={len(empires_list)} H={len(hegemonies_list)}")

    print("=== 5. Baking 1066.9.15 & 867.1.1 real CK3 historical worlds ===")
    ht_dir = os.path.join(CK3_GAME, "history", "titles")
    hist_1066 = build_history_snapshot("1066.9.15", 10660915, "1066 · 北宋与诺曼征服", ht_dir, counties_list, c_id, titles, chars, dyns, loc_zh, loc_en, cult_arch_by_id)
    h1066_path = os.path.join(OUT_DIR, "history_1066.json.gz")
    with gzip.open(h1066_path, "wb", compresslevel=9) as f:
        f.write(json.dumps(hist_1066, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
    print(f"  Wrote {h1066_path} ({os.path.getsize(h1066_path)/1024:.1f} KB)")

    hist_867 = build_history_snapshot("867.1.1", 8670101, "867 · 晚唐与维京时代", ht_dir, counties_list, c_id, titles, chars, dyns, loc_zh, loc_en, cult_arch_by_id)
    h867_path = os.path.join(OUT_DIR, "history_867.json.gz")
    with gzip.open(h867_path, "wb", compresslevel=9) as f:
        f.write(json.dumps(hist_867, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
    print(f"  Wrote {h867_path} ({os.path.getsize(h867_path)/1024:.1f} KB)")

    print("=== 5b. Baking clustered 3D forest_points.bin.gz (~25,000 trees) ===")
    t_for = time.time()
    rng = np.random.default_rng(10660915)
    # Build city-center exclusion mask on 4096x2048 (North-up) so trees don't clip inside county capitals!
    city_excl = np.zeros((TEX_H, TEX_W), dtype=bool)
    for cobj in counties_list:
        cp = cobj["capProv"]
        if 0 < cp <= max_prov and px_cnt[cp] > 0:
            gx = min(TEX_W - 1, max(0, int(round(cx_arr[cp] * TEX_W))))
            gy = min(TEX_H - 1, max(0, int(round((1.0 - cy_arr[cp]) * TEX_H))))
            y0, y1 = max(0, gy - 4), min(TEX_H, gy + 5)
            x0, x1 = max(0, gx - 4), min(TEX_W, gx + 5)
            city_excl[y0:y1, x0:x1] = True

    # Eligible forest pixels: dry land, not river, not snow peak, not impassable mountain, not city center
    eligible_base = land_n & (g_ch < 40) & (a_ch < 128) & (cat_tex != 4) & (hm_n < 24500.0) & (~city_excl)
    # Cluster probability field (organic groves using multi-freq sine + terrain weights)
    grove = (
        0.5
        + 0.25 * np.sin(lon_n * 190.0 + lat_n * 85.0)
        + 0.25 * np.cos(lon_n * 310.0 - lat_n * 210.0)
    )
    weight = np.zeros((TEX_H, TEX_W), dtype=np.float32)
    weight[eligible_base & (terr_tex == 5)] = 1.00   # forest
    weight[eligible_base & (terr_tex == 7)] = 1.05   # jungle
    weight[eligible_base & (terr_tex == 8)] = 0.90   # taiga
    weight[eligible_base & (terr_tex == 2)] = 0.28   # hills
    weight[eligible_base & (terr_tex == 14)] = 0.25  # terraced_hills
    weight[eligible_base & (terr_tex == 10)] = 0.35  # wetlands
    weight[eligible_base & (terr_tex == 1)] = 0.14   # plains scattered groves
    weight[eligible_base & (terr_tex == 13)] = 0.16  # floodplains
    weight *= (0.35 + 0.95 * np.clip(grove, 0.0, 1.0))

    # Sample ~25,000 trees proportional to weight (clustered!)
    cand_y, cand_x = np.where(weight > 0.12)
    cand_w = weight[cand_y, cand_x]
    probs = cand_w / float(cand_w.sum())
    target_trees = min(25000, cand_y.size)
    chosen_idx = rng.choice(cand_y.size, size=target_trees, replace=False, p=probs)
    sel_y = cand_y[chosen_idx]
    sel_x = cand_x[chosen_idx]

    # Map terrain + latitude -> 7 CK3 tree species (0..6)
    sel_t = terr_tex[sel_y, sel_x]
    sel_lat = 1.0 - (sel_y.astype(np.float32) / float(TEX_H))
    sel_lon = sel_x.astype(np.float32) / float(TEX_W)
    species = np.zeros(target_trees, dtype=np.uint8)
    r_u = rng.random(target_trees)
    for i in range(target_trees):
        tt = int(sel_t[i])
        la = float(sel_lat[i])
        lo = float(sel_lon[i])
        u = float(r_u[i])
        if tt == 7:  # jungle
            species[i] = 4 if u < 0.72 else 3
        elif tt == 8 or la > 0.72:  # taiga / boreal
            species[i] = 2 if u < 0.65 else 3
        elif lo > 0.65 and la < 0.62:  # East Asia / China / Japan
            species[i] = 6 if u < 0.45 else (0 if u < 0.80 else 5)
        elif la < 0.50 and lo < 0.55:  # Mediterranean / MENA
            species[i] = 5 if u < 0.65 else 1
        else:  # Temperate Europe / Steppe / Hills
            species[i] = 0 if u < 0.45 else (1 if u < 0.80 else 2)

    scale_bytes = rng.integers(68, 152, size=target_trees, dtype=np.uint8)
    # Jitter within pixel and flip Y to South-to-North [0..1]
    j_x = (sel_x.astype(np.float32) + rng.random(target_trees).astype(np.float32)) / float(TEX_W)
    j_y = 1.0 - ((sel_y.astype(np.float32) + rng.random(target_trees).astype(np.float32)) / float(TEX_H))

    buf = bytearray(4 + target_trees * 12)
    struct.pack_into("<I", buf, 0, target_trees)
    off = 4
    for i in range(target_trees):
        struct.pack_into("<ffBBH", buf, off, float(j_x[i]), float(j_y[i]), int(species[i]), int(scale_bytes[i]), 0)
        off += 12
    fp_path = os.path.join(OUT_DIR, "forest_points.bin.gz")
    with gzip.open(fp_path, "wb", compresslevel=9) as f:
        f.write(buf)
    print(f"  Wrote {fp_path} ({os.path.getsize(fp_path)/1024:.1f} KB, count={target_trees}) in {time.time()-t_for:.2f}s")

    print("=== 6. Rendering 3 verification preview PNGs ===")
    def render_realm_map(hist_obj, out_png):
        # Build provId -> RGB palette
        pal = np.zeros((max_prov + 1, 3), dtype=np.uint8)
        for pid in range(max_prov + 1):
            c = cat_arr[pid]
            if c in (1, 5): pal[pid] = (20, 44, 78)
            elif c in (2, 3): pal[pid] = (46, 98, 146)
            else: pal[pid] = (72, 68, 62)
        cr = hist_obj["countyRealm"]
        r_cols = [hex_to_rgb(r["col"]) for r in hist_obj["realms"]]
        for pid in range(1, max_prov + 1):
            ci = county_of_prov[pid]
            if ci >= 0 and cr[ci] >= 0:
                pal[pid] = r_cols[cr[ci]]
        # Downsample ind_s (9216x4608) to 1536x768 for clean overview
        small = ind_s[::6, ::6]
        rgb = np.flipud(pal[small])
        Image.fromarray(rgb, mode="RGB").save(out_png)

    p1066 = os.path.join(SCRATCH_DIR, "preview_native_1066.png")
    render_realm_map(hist_1066, p1066)
    p867 = os.path.join(SCRATCH_DIR, "preview_native_867.png")
    render_realm_map(hist_867, p867)

    # High-res county border sharpness zoom-in (side-by-side: Western Europe + China/East Asia from 9216x4608!)
    ind_n = np.flipud(ind_s)
    c_pal = np.zeros((max_prov + 1, 3), dtype=np.uint8)
    for pid in range(max_prov + 1):
        c = cat_arr[pid]
        if c in (1, 5): c_pal[pid] = (22, 48, 82)
        elif c in (2, 3): c_pal[pid] = (52, 108, 158)
        else:
            ci = county_of_prov[pid]
            c_pal[pid] = hex_to_rgb(counties_list[ci]["col"]) if ci >= 0 else (76, 72, 66)

    def make_crop(x0, x1, y0, y1):
        sub = ind_n[y0:y1:2, x0:x1:2]
        img = c_pal[sub].copy()
        # Draw crisp 1px dark borders between different provinces & thicker between counties
        c_sub = np.array(county_of_prov, dtype=np.int32)[sub]
        pb = np.zeros(sub.shape, dtype=bool)
        pb[:, 1:] |= (sub[:, 1:] != sub[:, :-1])
        pb[1:, :] |= (sub[1:, :] != sub[:-1, :])
        cb = np.zeros(sub.shape, dtype=bool)
        cb[:, 1:] |= (c_sub[:, 1:] != c_sub[:, :-1])
        cb[1:, :] |= (c_sub[1:, :] != c_sub[:-1, :])
        img[pb] = (img[pb].astype(np.float32) * 0.72).astype(np.uint8)
        img[cb] = (img[cb].astype(np.float32) * 0.35).astype(np.uint8)
        return img

    crop_eu = make_crop(1200, 3000, 1100, 2500)
    crop_cn = make_crop(6200, 8000, 1300, 2700)
    divider = np.full((700, 8, 3), 240, dtype=np.uint8)
    side_by_side = np.concatenate([crop_eu, divider, crop_cn], axis=1)
    p_zoom = os.path.join(SCRATCH_DIR, "preview_native_counties_china_europe.png")
    Image.fromarray(side_by_side, mode="RGB").save(p_zoom)

    print(f"  Previews:\n    {p1066}\n    {p867}\n    {p_zoom}")
    print(f"=== ALL DONE in {time.time()-t_all:.2f}s ===")


if __name__ == "__main__":
    main()
