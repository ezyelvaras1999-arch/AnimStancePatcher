#!/usr/bin/env python3
"""AnimStance Patcher - REFERENCE ANALYZER (an executable specification).

It decides, for one or more imported mods, which weapon category each animation replacer belongs to, how mods are numbered,
which selector slot each (mod, weapon) pair gets, and which INI fragment is written. A new implementation (the GUI .exe)
must reach the same decisions for the sample packs in the contract kit (compare with packs/*/expected_plan.json).

It does NOT patch files: the byte-exact text edit is specified by the golden cases in oar/ and dar/.
Usage: python3 reference_analyze.py plan [--used-slots 1,2] [--template "{n}. {name}"] <mod folder>[::<user name>] ...   (mods in import order)
"""
import json, os, re, sys

PLUGIN = "AnimStanceLE.esp"
SLOT_COUNT = 64
CATEGORY_ORDER = ["Unarmed", "OneHandSword", "Dagger", "OneHandAxe", "OneHandMace", "TwoHandSword", "TwoHandAxe", "Bow", "Staff", "Crossbow"]
CATEGORY_LABEL = {"Unarmed": "Unarmed", "OneHandSword": "One-handed sword", "Dagger": "Dagger", "OneHandAxe": "One-handed axe",
                  "OneHandMace": "One-handed mace", "TwoHandSword": "Two-handed sword", "TwoHandAxe": "Battleaxe / warhammer",
                  "Bow": "Bow", "Staff": "Staff", "Crossbow": "Crossbow"}
# OAR config.json  IsEquippedType "Type" values. NOT the game's weapon type: 6 = battleaxe, 10 = warhammer (same AnimStance category).
# 11 = shield, 12-16 = spells, 18 = torch ... are not right-hand weapons and map to nothing.
OAR_TYPE = {0: "Unarmed", 1: "OneHandSword", 2: "Dagger", 3: "OneHandAxe", 4: "OneHandMace", 5: "TwoHandSword",
            6: "TwoHandAxe", 7: "Bow", 8: "Staff", 9: "Crossbow", 10: "TwoHandAxe"}
# DAR _conditions.txt  IsEquippedRightType(N): 0-8 are the vanilla item types; higher values are unverified -> unmapped.
DAR_TYPE = {0: "Unarmed", 1: "OneHandSword", 2: "Dagger", 3: "OneHandAxe", 4: "OneHandMace", 5: "TwoHandSword", 6: "TwoHandAxe", 7: "Bow", 8: "Staff"}

def slot_effect(n): return 0x800 + (n - 1) if n <= 16 else 0x1000 + (n - 17)
def slot_spell(n):  return 0x810 + (n - 1) if n <= 16 else 0x1100 + (n - 17)

def read_text(p):
    with open(p, "rb") as f: return f.read().decode("utf-8-sig")

# ---- naming -----------------------------------------------------------------------------------------------------------
def clean_mod_name(raw):
    """MO2 mod folder / zip file name -> readable name. Drops a leading 'MCO ' marker, a file extension and Nexus '-id-version-timestamp'."""
    n = re.sub(r"\.(zip|7z|rar)$", "", raw, flags=re.I)
    n = re.sub(r"[-_ ]\d{2,}([-_]\d+)+$", "", n)              # Nexus: Name-12345-1-0-1700000000
    n = re.sub(r"^\s*MCO[\s_\-:]+", "", n, flags=re.I)        # the optional "MCO " convention
    return n.strip() or raw

def display_name(user_name, oar_mod_level_names, mod_name):
    """Priority: the user's name > the name inside the OAR mod-level config.json > the cleaned mod / zip name."""
    if user_name: return user_name
    for n in oar_mod_level_names:
        if n and n.strip(): return n.strip()
    return clean_mod_name(mod_name)

# ---- reading one mod ----------------------------------------------------------------------------------------------------
def find_dir(base, parts):
    cur = base
    for p in parts:
        nxt = next((d for d in sorted(os.listdir(cur)) if d.lower() == p.lower() and os.path.isdir(os.path.join(cur, d))), None) if os.path.isdir(cur) else None
        if nxt is None: return None
        cur = os.path.join(cur, nxt)
    return cur

def collect_types(conds, out, negated=False):
    for c in conds or []:
        neg = negated or bool(c.get("negated"))
        if c.get("condition") == "IsEquippedType" and not neg:
            try: v = int(float(c["Type"]["value"]))
            except Exception: continue
            (out["left"] if c.get("Left hand") else out["right"]).append(v)
        for key in ("Conditions", "conditions"):
            if isinstance(c.get(key), list): collect_types(c[key], out, neg)

def classify(right, left, table):
    cats = {table[t] for t in right if t in table}
    if not cats: cats = {table[t] for t in left if t in table}      # a left-hand-only replacer follows the left weapon
    if cats: return sorted(cats, key=CATEGORY_ORDER.index), ""
    seen = sorted(set(right + left))
    return [], ("no weapon type condition" if not seen else f"weapon type(s) {seen} are not a right-hand weapon (shield, spell, torch...)")

def analyze_mod(mod_root, mod_name, user_name=None):
    mod_root = os.path.abspath(mod_root)
    base = mod_root
    if find_dir(base, ["meshes"]) is None and find_dir(base, ["Data", "meshes"]) is not None: base = find_dir(base, ["Data"])
    anims = find_dir(base, ["meshes", "actors", "character", "animations"])
    res = {"modName": mod_name, "replacers": [], "ignored": []}
    mod_level_names = []
    if anims is None: res["displayName"] = display_name(user_name, [], mod_name); return res
    oar = find_dir(anims, ["OpenAnimationReplacer"])
    if oar:
        for oar_mod in sorted(d for d in os.listdir(oar) if os.path.isdir(os.path.join(oar, d))):
            root = os.path.join(oar, oar_mod)
            for folder, dirs, files in os.walk(root):
                dirs.sort()
                low = {f.lower(): f for f in files}
                rel_dir = os.path.relpath(folder, base).replace(os.sep, "/")
                if "config.json" not in low and "user.json" not in low: continue
                if os.path.abspath(folder) == os.path.abspath(root):         # the mod-level config.json: name/author/description, NOT a replacer
                    try: mod_level_names.append(read_text(os.path.join(folder, low["config.json"])) and json.loads(read_text(os.path.join(folder, low["config.json"]))).get("name"))
                    except Exception: pass
                    res["ignored"].append({"path": rel_dir + "/" + low.get("config.json", "config.json"), "reason": "mod-level config (name/author), not a replacer"})
                    continue
                eff = low.get("user.json") or low["config.json"]               # OAR uses user.json INSTEAD of config.json when it exists
                path = rel_dir + "/" + eff
                try: d = json.loads(read_text(os.path.join(folder, eff)))
                except Exception as e:
                    res["replacers"].append({"path": path, "kind": "oar", "status": "unreadable", "reason": str(e)[:60], "categories": []}); continue
                t = {"right": [], "left": []}; collect_types(d.get("conditions", []), t)
                cats, why = classify(t["right"], t["left"], OAR_TYPE)
                res["replacers"].append({"path": path, "kind": "oar", "status": "ok" if cats else "unclassified", "reason": why, "categories": cats})
    dar = find_dir(anims, ["DynamicAnimationReplacer", "_CustomConditions"])
    if dar:
        for folder, dirs, files in os.walk(dar):
            dirs.sort()
            low = {f.lower(): f for f in files}
            if "_conditions.txt" not in low: continue
            path = os.path.relpath(os.path.join(folder, low["_conditions.txt"]), base).replace(os.sep, "/")
            txt = read_text(os.path.join(folder, low["_conditions.txt"]))
            body = "\n".join(l for l in txt.splitlines() if not l.strip().startswith(";"))
            has_or = re.search(r"\bOR\b", re.sub(r'"[^"]*"', '""', body), flags=re.I) is not None
            def types(name):
                out = []
                for m in re.finditer(r"(\bNOT\s+)?" + name + r"\s*\(\s*(\d+)\s*\)", body, flags=re.I):
                    if not m.group(1): out.append(int(m.group(2)))
                return out
            cats, why = classify(types("IsEquippedRightType"), types("IsEquippedLeftType"), DAR_TYPE)
            if cats and has_or: res["replacers"].append({"path": path, "kind": "dar", "status": "refused", "reason": "contains OR: DAR grouping must be edited by hand", "categories": cats})
            else: res["replacers"].append({"path": path, "kind": "dar", "status": "ok" if cats else "unclassified", "reason": why, "categories": cats})
    res["displayName"] = display_name(user_name, mod_level_names, mod_name)
    return res

# ---- numbering, slots, fragments ------------------------------------------------------------------------------------------
def slug(s):
    r = re.sub(r"[^a-z0-9]+", "-", s.lower()).strip("-")
    return r or "style"

def build_plan(mods, used_slots=(1, 2), first_pack_number=1, label_template="{n}. {name}"):
    """mods: [(folder, mod_name, user_name_or_None)] in IMPORT ORDER. Option number = pack number = import order, never reused."""
    used = set(used_slots); number = first_pack_number
    plan = {"plugin": PLUGIN, "labelTemplate": label_template, "packs": []}
    for folder, mod_name, user_name in mods:
        a = analyze_mod(folder, mod_name, user_name)
        patch = [r for r in a["replacers"] if r["status"] == "ok"]
        cats = sorted({c for r in patch for c in r["categories"]}, key=CATEGORY_ORDER.index)
        slots = {}
        for c in cats:                                               # one selector slot per (mod, weapon), lowest free, canonical weapon order
            n = next((i for i in range(1, SLOT_COUNT + 1) if i not in used), None)
            if n is None: raise SystemExit("no free selector slot")
            used.add(n); slots[c] = n
        name = a["displayName"]; label = label_template.format(n=number, name=name)
        reps = []
        for r in patch:
            ss = [slots[c] for c in r["categories"]]
            reps.append({"path": r["path"], "kind": r["kind"], "categories": r["categories"], "slots": ss, "selector": "single" if len(ss) == 1 else "or"})
        frag = ["; AnimStance Patcher fragment. Remove it with the patcher, not by hand.", f"; pack: {number}", f"; name: {name}", f"; plugin: {PLUGIN}"]
        frag += [f"; patched: {r['path']}" for r in reps]
        for c in cats:
            frag += [f"[Category.{c}]", f"Label={CATEGORY_LABEL[c]}", "Style0=Default (MCO)|0", f"Style{slots[c]}={label}|0x{slot_spell(slots[c]):X}"]
        pack = {"number": number, "modName": mod_name, "name": name, "label": label,
                "categories": {c: {"slot": slots[c], "effect": f"0x{slot_effect(slots[c]):X}", "spell": f"0x{slot_spell(slots[c]):X}",
                                   "replacers": sum(1 for r in reps if c in r["categories"])} for c in cats},
                "patch": reps,
                "needsAttention": [{"path": r["path"], "status": r["status"], "reason": r["reason"]} for r in a["replacers"] if r["status"] != "ok"],
                "ignored": a["ignored"],
                "fragment": {"file": f"pack{number:03d}-{slug(name)}.ini", "text": "\n".join(frag) + "\n"} if cats else None}
        plan["packs"].append(pack); number += 1
    return plan

if __name__ == "__main__":
    # plan [--used-slots 1,2] [--template "{n}. {name}"] <mod folder>[::<user name>] ...      (mods in import order)
    args = sys.argv[1:]
    if not args or args[0] != "plan": sys.exit(__doc__)
    args = args[1:]; used = (1, 2); template = "{n}. {name}"; mods = []
    i = 0
    while i < len(args):
        if args[i] == "--used-slots": used = tuple(int(x) for x in args[i + 1].split(",") if x); i += 2
        elif args[i] == "--template": template = args[i + 1]; i += 2
        else:
            folder, _, user = args[i].partition("::"); mods.append((folder, os.path.basename(folder.rstrip("/\\")), user or None)); i += 1
    print(json.dumps(build_plan(mods, used, label_template=template), indent=2, ensure_ascii=False))
