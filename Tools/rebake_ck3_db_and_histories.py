r"""
Fast targeted re-baker for CK3TabletopMod's Data/CK3Native JSON databases:
  - provinces_db.json.gz
  - history_1066.json.gz
  - history_867.json.gz

Preserves all heavy raster/binary assets untouched:
  - indirection_9216x4608.bin.gz
  - height_rivers_4096x2048.png   (L2 Euclidean SDF smooth coasts & resurfaced Papua/Maldives)
  - macro_colormap_4096x2048.jpg  (105-material composited CK3 terrain albedo + coastal dilation)
  - flatmap_2048x1024.jpg
  - watercolor_2048x1024.jpg
  - forest_points.bin.gz

Fixes baked in:
  1. Allows hyphens & apostrophes ([A-Za-z0-9_\-']+) in landed_titles -> recovers all ~410
     missing playable land provinces (e.g. c_al-gharbiya, c_al-iskandariya, c_al-alamein,
     c_al-fayyum, c_al-quds, c_al-aqaba, c_al-karak, c_al-ula, d_al-jazira, etc.) so ZERO
     playable counties appear as false wastelands!
  2. Parses history/provinces/*.txt chronologically (max-date tracking) at BOTH 1066.9.15 and
     867.1.1 -> bakes era-specific countyCulture & countyFaith arrays into each history snapshot,
     with union of all 867+1066 cultures & faiths in provinces_db.json.gz!
  3. Parses de_jure_liege and set_de_jure_liege_title chronologically at BOTH 1066.9.15 and
     867.1.1 -> bakes era-specific countyDuchy, duchyKing, kingEmp arrays into each snapshot!
"""
import collections
import gzip
import json
import os
import re
import sys
import time

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPT_DIR)
import bake_ck3_native_province_world as base

CK3_GAME = base.CK3_GAME
OUT_DIR = base.OUT_DIR


def parse_province_history_chrono(p_dir, target_date):
    """Parse history/provinces/*.txt chronologically up to target_date -> {pid: (culture, faith, holding)}."""
    # Store [cult, cult_d, faith, faith_d, holding, holding_d]
    raw_state = {}
    pid_pat = re.compile(r"^(\d+)\s*=\s*\{")
    date_pat = re.compile(r"^(\d+)\.(\d+)\.(\d+)\s*=\s*\{")
    kv_pat = re.compile(r'^(culture|religion|rite|faith|holding)\s*=\s*"?([A-Za-z0-9_\-]+)"?')

    for fn in sorted(os.listdir(p_dir)):
        if not fn.endswith(".txt"):
            continue
        with open(os.path.join(p_dir, fn), "r", encoding="utf-8-sig", errors="replace") as f:
            cur_pid = None
            depth = 0
            cur_dt = -1
            date_depth = -1
            for raw in f:
                line = raw.split("#")[0].strip()
                if not line:
                    continue
                if depth == 0:
                    mp = pid_pat.match(line)
                    if mp:
                        cur_pid = int(mp.group(1))
                        raw_state.setdefault(cur_pid, [None, -1, None, -1, None, -1])
                elif cur_pid is not None:
                    st = raw_state[cur_pid]
                    if depth == 1:
                        md = date_pat.match(line)
                        if md:
                            cur_dt = int(md.group(1)) * 10000 + int(md.group(2)) * 100 + int(md.group(3))
                            date_depth = 1
                        else:
                            mk = kv_pat.match(line)
                            if mk:
                                k, v = mk.group(1), mk.group(2)
                                if k == "culture" and 0 >= st[1]:
                                    st[0], st[1] = v, 0
                                elif k in ("religion", "rite", "faith") and 0 >= st[3]:
                                    st[2], st[3] = v, 0
                                elif k == "holding" and 0 >= st[5]:
                                    st[4], st[5] = v, 0
                    elif depth == 2 and date_depth == 1 and cur_dt <= target_date:
                        mk = kv_pat.match(line)
                        if mk:
                            k, v = mk.group(1), mk.group(2)
                            if k == "culture" and cur_dt >= st[1]:
                                st[0], st[1] = v, cur_dt
                            elif k in ("religion", "rite", "faith") and cur_dt >= st[3]:
                                st[2], st[3] = v, cur_dt
                            elif k == "holding" and cur_dt >= st[5]:
                                st[4], st[5] = v, cur_dt
                depth += line.count("{") - line.count("}")
                if depth <= 1 and date_depth == 1:
                    date_depth = -1
                    cur_dt = -1
                if depth <= 0:
                    depth = 0
                    cur_pid = None
    return {pid: (v[0], v[2], v[4]) for pid, v in raw_state.items()}


def parse_title_history_with_dejure(ht_dir, target_date):
    """
    Parse all history/titles/*.txt up to target_date.
    Extends base parser to ALSO capture historical `de_jure_liege` and `set_de_jure_liege_title`!
    """
    states = {}

    def skip_val(toks, pos):
        if pos >= len(toks):
            return pos
        if toks[pos] != "{":
            return pos + 1
        depth = 0
        while pos < len(toks):
            if toks[pos] == "{":
                depth += 1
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
            toks = base.tokenize_pdx(f.read())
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
                "dejure": "", "dejure_d": -1,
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
                dt = base.parse_date_int(prop)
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
                            elif k == "de_jure_liege" and pos < n and toks[pos] != "{":
                                v = toks[pos]; pos += 1
                                if dt >= st["dejure_d"]:
                                    st["dejure"] = v; st["dejure_d"] = dt
                            elif k == "government" and pos < n and toks[pos] != "{":
                                v = toks[pos]; pos += 1
                                if dt >= st["gov_d"]:
                                    st["gov"] = v; st["gov_d"] = dt
                            elif k == "effect" and pos < n and toks[pos] == "{":
                                pos += 1
                                edepth = 1
                                while pos < n and edepth > 0:
                                    ek = toks[pos]
                                    if ek == "{":
                                        edepth += 1; pos += 1
                                    elif ek == "}":
                                        edepth -= 1; pos += 1
                                    elif ek == "set_title_name" and pos + 2 < n and toks[pos + 1] == "=" and toks[pos + 2] != "{":
                                        v = toks[pos + 2]; pos += 3
                                        if dt >= st["hist_name_d"]:
                                            st["hist_name"] = v; st["hist_name_d"] = dt
                                    elif ek == "set_de_jure_liege_title" and pos + 2 < n and toks[pos + 1] == "=" and toks[pos + 2] != "{":
                                        v = toks[pos + 2]; pos += 3
                                        if v.startswith("title:"):
                                            v = v[6:]
                                        if dt >= st["dejure_d"]:
                                            st["dejure"] = v; st["dejure_d"] = dt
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


def resolve_county_culture_faith(counties_list, titles, prov_hist, cult_id_map, faith_id_map, fallback_cult=None, fallback_faith=None):
    """Resolve per-county culture & faith arrays with smart fallback (within county -> fallback -> duchy sibling)."""
    n = len(counties_list)
    c_cult = [-1] * n
    c_faith = [-1] * n
    for ci, cobj in enumerate(counties_list):
        provs = titles[cobj["key"]]["provinces"]
        cu, fa = -1, -1
        for p in provs:
            ph = prov_hist.get(p)
            if not ph:
                continue
            if cu < 0 and ph[0] in cult_id_map:
                cu = cult_id_map[ph[0]]
            if fa < 0 and ph[1] in faith_id_map:
                fa = faith_id_map[ph[1]]
            if cu >= 0 and fa >= 0:
                break
        if cu < 0 and fallback_cult is not None:
            cu = fallback_cult[ci]
        if fa < 0 and fallback_faith is not None:
            fa = fallback_faith[ci]
        c_cult[ci] = cu
        c_faith[ci] = fa

    # Fill any remaining -1 from same-duchy counties so zero counties fall back to id 0 arbitrarily
    duchy_cult = {}
    duchy_faith = {}
    for ci, cobj in enumerate(counties_list):
        d = cobj["duchyId"]
        if d >= 0:
            if c_cult[ci] >= 0 and d not in duchy_cult:
                duchy_cult[d] = c_cult[ci]
            if c_faith[ci] >= 0 and d not in duchy_faith:
                duchy_faith[d] = c_faith[ci]
    for ci, cobj in enumerate(counties_list):
        d = cobj["duchyId"]
        if c_cult[ci] < 0:
            c_cult[ci] = duchy_cult.get(d, 0)
        if c_faith[ci] < 0:
            c_faith[ci] = duchy_faith.get(d, 0)
    return c_cult, c_faith


def build_era_snapshot(
    date_str, date_int, title_zh, ht_dir,
    counties_list, duchies_list, kingdoms_list,
    c_id, d_id, k_id, e_id,
    titles, chars, dyns, loc_zh, loc_en,
    cult_arch_by_id, era_cult, era_faith
):
    t0 = time.time()
    hist = parse_title_history_with_dejure(ht_dir, date_int)

    holder_best_title = {}
    for tkey, st in hist.items():
        h = st["holder"]
        if not h or h == "0":
            continue
        tn = base.tier_num(tkey)
        prev = holder_best_title.get(h)
        if prev is None or tn > prev[0]:
            holder_best_title[h] = (tn, tkey)

    def resolve_full_feudal_chain(ckey):
        """Return distinct-holder feudal title chain from top independent liege down to immediate county ruler:
        [topLiegeTitle, directVassalTitle, subVassalTitle, ..., immediateHolderTitle]."""
        st = hist.get(ckey)
        if not st or not st["holder"] or st["holder"] == "0":
            return []
        raw = [ckey]
        cur = ckey
        seen = {ckey}
        while True:
            cst = hist.get(cur)
            nxt = None
            if cst and cst["liege"] and cst["liege"] != "0" and cst["liege"] in hist:
                nxt = cst["liege"]
            elif cst and cst["holder"] and cst["holder"] != "0":
                bt = holder_best_title.get(cst["holder"])
                if bt and bt[1] != cur and base.tier_num(bt[1]) > base.tier_num(cur):
                    nxt = bt[1]
            if not nxt or nxt in seen:
                break
            seen.add(nxt)
            raw.append(nxt)
            cur = nxt

        # Collapse consecutive titles held by the SAME character (keep that ruler's highest title in the chain)
        raw.reverse()  # top -> bottom
        chain = []
        last_h = None
        for tk in raw:
            h = hist.get(tk, {}).get("holder", "")
            if h != last_h:
                chain.append(tk)
                last_h = h
        return chain

    n_counties = len(counties_list)
    county_top_key = [None] * n_counties
    county_vas_key = [None] * n_counties
    county_holder_key = [None] * n_counties
    realm_keys_set = set()
    vassal_parent_map = {}
    realm_counties = collections.defaultdict(list)
    depth_counts = collections.Counter()

    for ci, cobj in enumerate(counties_list):
        chain = resolve_full_feudal_chain(cobj["key"])
        if not chain:
            continue
        depth_counts[len(chain)] += 1
        top = chain[0]
        vas = chain[1] if len(chain) >= 2 else top
        holder_t = chain[-1]
        county_top_key[ci] = top
        county_vas_key[ci] = vas
        county_holder_key[ci] = holder_t

        for idx_k, tk in enumerate(chain):
            realm_keys_set.add(tk)
            realm_counties[tk].append(ci)
            if idx_k > 0:
                vassal_parent_map[tk] = chain[idx_k - 1]

    sorted_rkeys = sorted(realm_keys_set, key=lambda k: (-base.tier_num(k), -len(realm_counties[k]), k))
    rkey_to_id = {k: i for i, k in enumerate(sorted_rkeys)}

    realms = []
    for rid, rkey in enumerate(sorted_rkeys):
        st = hist.get(rkey, {})
        h_id = st.get("holder", "")
        cinfo = chars.get(h_id, ["", "", "", ""])
        hname_key = st.get("hist_name", "")
        if hname_key:
            nzh = loc_zh.get(hname_key) or loc_zh.get(rkey) or loc_en.get(hname_key) or base.clean_fallback(hname_key)
            nen = loc_en.get(hname_key) or loc_en.get(rkey) or base.clean_fallback(hname_key)
        else:
            nzh = loc_zh.get(rkey) or loc_en.get(rkey) or base.clean_fallback(rkey)
            nen = loc_en.get(rkey) or base.clean_fallback(rkey)
        r_raw = cinfo[0]
        ruler_zh = loc_zh.get(r_raw) or r_raw or nzh
        dyn_key = dyns.get(cinfo[1], "")
        dynasty_zh = loc_zh.get(dyn_key) or loc_en.get(dyn_key) or base.clean_fallback(dyn_key) or ""
        col = st.get("hist_color") or (titles[rkey]["color"] if rkey in titles and titles[rkey]["color"] else None) or base.deterministic_color(rkey)
        cap_c_idx = -1
        if rkey in titles and titles[rkey]["capital"] in c_id:
            cap_c_idx = c_id[titles[rkey]["capital"]]
        elif rkey in c_id:
            cap_c_idx = c_id[rkey]
        elif realm_counties[rkey]:
            cap_c_idx = realm_counties[rkey][0]
        cap_prov = counties_list[cap_c_idx]["capProv"] if cap_c_idx >= 0 else 0
        arch = base.infer_arch_from_heritage("", cinfo[2]) if cinfo[2] else (cult_arch_by_id[era_cult[cap_c_idx]] if cap_c_idx >= 0 else 3)
        t_lvl = base.tier_num(rkey)
        gov = base.map_ck3_gov(st.get("gov", ""), rkey, arch, t_lvl)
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
    county_holder = [rkey_to_id[k] if k is not None else -1 for k in county_holder_key]

    # Era-specific De Jure overrides (county->duchy, duchy->kingdom, kingdom->empire)
    county_duchy = [c["duchyId"] for c in counties_list]
    for ci, cobj in enumerate(counties_list):
        dj = hist.get(cobj["key"], {}).get("dejure", "")
        if dj and dj in d_id:
            county_duchy[ci] = d_id[dj]

    duchy_king = [d["kingId"] for d in duchies_list]
    for di, dobj in enumerate(duchies_list):
        dj = hist.get(dobj["key"], {}).get("dejure", "")
        if dj == "0":
            duchy_king[di] = -1
        elif dj and dj in k_id:
            duchy_king[di] = k_id[dj]

    king_emp = [k["empId"] for k in kingdoms_list]
    for ki, kobj in enumerate(kingdoms_list):
        dj = hist.get(kobj["key"], {}).get("dejure", "")
        if dj == "0":
            king_emp[ki] = -1
        elif dj and dj in e_id:
            king_emp[ki] = e_id[dj]

    indep_cnt = sum(1 for r in realms if r["liegeRealmId"] == -1)
    owned_c = sum(1 for x in county_realm if x >= 0)
    unowned_c = [counties_list[i]["key"] for i, x in enumerate(county_realm) if x < 0]
    print(f"  [History {date_str}] built in {time.time()-t0:.2f}s | owned={owned_c}/{n_counties} | realms={len(realms)} (indep={indep_cnt}) | depths={dict(sorted(depth_counts.items()))}")
    return {
        "date": date_str,
        "titleZh": title_zh,
        "countyRealm": county_realm,
        "countyVassal": county_vassal,
        "countyHolder": county_holder,
        "countyCulture": era_cult,
        "countyFaith": era_faith,
        "countyDuchy": county_duchy,
        "duchyKing": duchy_king,
        "kingEmp": king_emp,
        "realms": realms,
    }


def main():
    t_all = time.time()
    db_path = os.path.join(OUT_DIR, "provinces_db.json.gz")
    print(f"=== Loading existing geometry (cx/cy/cat/terrain/adjOff/adjNbr) from {db_path} ===")
    with gzip.open(db_path, "rt", encoding="utf-8") as f:
        old_db = json.load(f)

    max_prov = old_db["maxProvId"]
    cat_arr = old_db["cat"]
    old_cop = old_db["countyOfProv"]
    old_missing_land = sum(1 for p in range(1, max_prov + 1) if cat_arr[p] == 0 and old_cop[p] < 0)
    print(f"  OLD provinces_db: counties={len(old_db['counties'])}, cat==0 missing countyOfProv={old_missing_land}")

    print("=== Parsing CK3 landed_titles (with hyphens & apostrophes!), localizations, cultures, faiths & 867+1066 province histories ===")
    titles, prov_to_chain = base.parse_landed_titles(os.path.join(CK3_GAME, "common", "landed_titles"))
    loc_zh = base.load_all_localizations(os.path.join(CK3_GAME, "localization", "simp_chinese"))
    loc_en = base.load_all_localizations(os.path.join(CK3_GAME, "localization", "english"))
    cult_defs = base.parse_cultures(os.path.join(CK3_GAME, "common", "culture", "cultures"))
    faith_defs = base.parse_faiths(os.path.join(CK3_GAME, "common", "religion"))
    ph_dir = os.path.join(CK3_GAME, "history", "provinces")
    prov_hist_1066 = parse_province_history_chrono(ph_dir, 10660915)
    prov_hist_867 = parse_province_history_chrono(ph_dir, 8670101)
    dyns = base.parse_dynasties(os.path.join(CK3_GAME, "common", "dynasties"))
    chars = base.parse_characters(os.path.join(CK3_GAME, "history", "characters"))

    # Union of all cultures & faiths across BOTH 867 and 1066!
    cult_keys = sorted(
        set(cult_defs.keys())
        | {v[0] for v in prov_hist_1066.values() if v[0]}
        | {v[0] for v in prov_hist_867.values() if v[0]}
    )
    cult_id_map = {k: i for i, k in enumerate(cult_keys)}
    cultures_list = []
    cult_arch_by_id = []
    for i, ck in enumerate(cult_keys):
        cdef = cult_defs.get(ck, [None, None])
        col = cdef[0] or base.deterministic_color("cult_" + ck)
        arch = base.infer_arch_from_heritage(cdef[1], ck)
        cult_arch_by_id.append(arch)
        nzh = loc_zh.get(ck) or loc_en.get(ck) or base.clean_fallback(ck)
        nen = loc_en.get(ck) or base.clean_fallback(ck)
        cultures_list.append({"id": i, "key": ck, "nameZh": nzh, "nameEn": nen, "col": col, "arch": arch})

    faith_keys = sorted(
        set(faith_defs.keys())
        | {v[1] for v in prov_hist_1066.values() if v[1]}
        | {v[1] for v in prov_hist_867.values() if v[1]}
    )
    faith_id_map = {k: i for i, k in enumerate(faith_keys)}
    faiths_list = []
    for i, fk in enumerate(faith_keys):
        col = faith_defs.get(fk) or base.deterministic_color("faith_" + fk)
        nzh = loc_zh.get(fk) or loc_en.get(fk) or base.clean_fallback(fk)
        nen = loc_en.get(fk) or base.clean_fallback(fk)
        faiths_list.append({"id": i, "key": fk, "nameZh": nzh, "nameEn": nen, "col": col})

    def tnames(k):
        en = loc_en.get(k) or base.clean_fallback(k)
        zh = loc_zh.get(k) or en
        return zh, en

    def tcol(k):
        return (titles[k]["color"] if k in titles and titles[k]["color"] else None) or base.deterministic_color(k)

    def ancestor_of(k, tier_ch):
        cur = k
        seen = set()
        while cur and cur not in seen:
            seen.add(cur)
            if cur[0] == tier_ch:
                return cur
            cur = titles[cur]["parent"] if cur in titles else None
        return None

    # Include ALL landed titles (plus any historical de_jure target duchies/kingdoms/empires from history/titles!)
    c_keys = sorted(k for k, v in titles.items() if k.startswith("c_") and v["provinces"])
    d_keys = sorted({ancestor_of(k, "d") for k in c_keys if ancestor_of(k, "d")} | {k for k in titles if k.startswith("d_") and titles[k]["provinces"]})
    k_keys = sorted({ancestor_of(k, "k") for k in d_keys if ancestor_of(k, "k")} | {k for k in titles if k.startswith("k_")})
    e_keys = sorted({ancestor_of(k, "e") for k in k_keys if ancestor_of(k, "e")} | {k for k in titles if k.startswith("e_")})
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
            "hegId": h_id.get(hk, -1), "capCounty": cc, "col": tcol(k),
        })
    kingdoms_list = []
    for k in k_keys:
        ek = ancestor_of(k, "e")
        hk = ancestor_of(k, "h")
        cc = c_id.get(titles[k]["capital"], -1)
        kingdoms_list.append({
            "id": k_id[k], "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "empId": e_id.get(ek, -1), "hegId": h_id.get(hk, -1), "capCounty": cc, "col": tcol(k),
        })
    duchies_list = []
    for k in d_keys:
        kk = ancestor_of(k, "k")
        cc = c_id.get(titles[k]["capital"], -1)
        duchies_list.append({
            "id": d_id[k], "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "kingId": k_id.get(kk, -1), "capCounty": cc, "col": tcol(k),
        })

    county_of_prov = [-1] * (max_prov + 1)
    counties_list = []
    for k in c_keys:
        ci = c_id[k]
        dk = ancestor_of(k, "d")
        provs = titles[k]["provinces"]
        cap_p = provs[0]
        for p in provs:
            if p <= max_prov:
                county_of_prov[p] = ci
        counties_list.append({
            "id": ci, "key": k, "nameZh": tnames(k)[0], "nameEn": tnames(k)[1],
            "duchyId": d_id.get(dk, -1), "capProv": cap_p, "col": tcol(k),
            "cult": 0, "faith": 0,
        })

    cult_1066, faith_1066 = resolve_county_culture_faith(counties_list, titles, prov_hist_1066, cult_id_map, faith_id_map)
    cult_867, faith_867 = resolve_county_culture_faith(counties_list, titles, prov_hist_867, cult_id_map, faith_id_map, cult_1066, faith_1066)
    for ci in range(len(counties_list)):
        counties_list[ci]["cult"] = cult_1066[ci]
        counties_list[ci]["faith"] = faith_1066[ci]

    new_missing_land = [p for p in range(1, max_prov + 1) if cat_arr[p] == 0 and county_of_prov[p] < 0]
    print(f"  NEW provinces_db: counties={len(counties_list)} (+{len(counties_list)-len(old_db['counties'])}), cat==0 missing countyOfProv={len(new_missing_land)} (was {old_missing_land}!)")
    if new_missing_land:
        print(f"    remaining cat==0 without county (likely uninhabited islands/wastelands): {new_missing_land[:15]}")

    # Verify Egypt Nile Delta provinces 6047..6055!
    print("  Egypt Nile Delta check (6047..6055):")
    for pid in range(6047, 6056):
        ci = county_of_prov[pid]
        cname = f"{counties_list[ci]['key']} ({counties_list[ci]['nameZh']})" if ci >= 0 else "UNMAPPED!"
        print(f"    prov #{pid} -> county #{ci} {cname}")

    old_db["countyOfProv"] = county_of_prov
    old_db["counties"] = counties_list
    old_db["duchies"] = duchies_list
    old_db["kingdoms"] = kingdoms_list
    old_db["empires"] = empires_list
    old_db["hegemonies"] = hegemonies_list
    old_db["cultures"] = cultures_list
    old_db["faiths"] = faiths_list

    with gzip.open(db_path, "wb", compresslevel=9) as f:
        f.write(json.dumps(old_db, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
    print(f"  Wrote {db_path} ({os.path.getsize(db_path)/1024:.1f} KB)")

    print("=== Baking era-aware 1066.9.15 & 867.1.1 histories (with Culture, Faith & De Jure shifts!) ===")
    ht_dir = os.path.join(CK3_GAME, "history", "titles")
    hist_1066 = build_era_snapshot(
        "1066.9.15", 10660915, "1066 · 北宋与诺曼征服", ht_dir,
        counties_list, duchies_list, kingdoms_list, c_id, d_id, k_id, e_id,
        titles, chars, dyns, loc_zh, loc_en, cult_arch_by_id, cult_1066, faith_1066
    )
    hist_867 = build_era_snapshot(
        "867.1.1", 8670101, "867 · 晚唐与维京时代", ht_dir,
        counties_list, duchies_list, kingdoms_list, c_id, d_id, k_id, e_id,
        titles, chars, dyns, loc_zh, loc_en, cult_arch_by_id, cult_867, faith_867
    )

    # Diagnostic diff between 867 and 1066!
    diff_cult = sum(1 for a, b in zip(hist_867["countyCulture"], hist_1066["countyCulture"]) if a != b)
    diff_faith = sum(1 for a, b in zip(hist_867["countyFaith"], hist_1066["countyFaith"]) if a != b)
    diff_cd = sum(1 for a, b in zip(hist_867["countyDuchy"], hist_1066["countyDuchy"]) if a != b)
    diff_dk = sum(1 for a, b in zip(hist_867["duchyKing"], hist_1066["duchyKing"]) if a != b)
    diff_ke = sum(1 for a, b in zip(hist_867["kingEmp"], hist_1066["kingEmp"]) if a != b)
    print(f"  867 vs 1066 DIFFS: Culture={diff_cult} counties, Faith={diff_faith} counties, DeJure(C->D={diff_cd}, D->K={diff_dk}, K->E={diff_ke})")

    # Check Egypt Nile Delta owner in 1066!
    for pid in (6047, 6048, 6050, 6055):
        ci = county_of_prov[pid]
        if ci >= 0:
            r1066 = hist_1066["countyRealm"][ci]
            r867 = hist_867["countyRealm"][ci]
            rn1066 = hist_1066["realms"][r1066]["nameZh"] if r1066 >= 0 else "UNOWNED"
            rn867 = hist_867["realms"][r867]["nameZh"] if r867 >= 0 else "UNOWNED"
            f1066 = faiths_list[hist_1066["countyFaith"][ci]]["nameZh"]
            f867 = faiths_list[hist_867["countyFaith"][ci]]["nameZh"]
            print(f"    Egypt check prov #{pid} ({counties_list[ci]['nameZh']}): 1066={rn1066}/{f1066} | 867={rn867}/{f867}")

    h1066_path = os.path.join(OUT_DIR, "history_1066.json.gz")
    with gzip.open(h1066_path, "wb", compresslevel=9) as f:
        f.write(json.dumps(hist_1066, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
    print(f"  Wrote {h1066_path} ({os.path.getsize(h1066_path)/1024:.1f} KB)")

    h867_path = os.path.join(OUT_DIR, "history_867.json.gz")
    with gzip.open(h867_path, "wb", compresslevel=9) as f:
        f.write(json.dumps(hist_867, ensure_ascii=False, separators=(",", ":")).encode("utf-8"))
    print(f"  Wrote {h867_path} ({os.path.getsize(h867_path)/1024:.1f} KB)")
    print(f"=== REBAKE DONE in {time.time()-t_all:.2f}s ===")


if __name__ == "__main__":
    main()
