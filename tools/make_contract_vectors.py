#!/usr/bin/env python3
"""Builds the AnimStance contract kit (golden files for any Patcher implementation).
Usage: python3 tools/make_contract_vectors.py <patcher-host-binary> <repo-root> <output-dir>
The patch cases are produced by the verified C++ implementation; the plan cases by tools/reference_analyze.py."""
import json, os, random, shutil, subprocess, sys
BIN, ROOT, OUT = (os.path.abspath(a) for a in sys.argv[1:4])
sys.path.insert(0, os.path.join(ROOT, "tools"))
import reference_analyze as ref
PLUGIN = "AnimStanceLE.esp"
if os.path.exists(OUT): shutil.rmtree(OUT)
os.makedirs(OUT)
def w(path, data, mode=None):                      # always bytes: golden files must be byte-exact
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f: f.write(data if isinstance(data, bytes) else data.encode("utf-8"))
def cli(kind, effect, src, remove=False):
    out = src + ".out"
    r = subprocess.run([BIN, "patch-file", "--type", kind, "--effect", effect] + (["--remove"] if remove else []) + [src, out], capture_output=True)
    data = open(out, "rb").read() if r.returncode == 0 and os.path.exists(out) else None
    if os.path.exists(out): os.remove(out)
    return r.returncode, data

# ------------------------------------------------------------------------------------------------------------ slots + enums
w(os.path.join(OUT, "slots.json"), json.dumps({
    "note": "Selector pool of AnimStanceLE.esp. A style uses ONE slot. Conditions refer to the EFFECT (plugin name + formID without leading zeros); the player receives the SPELL (ability).",
    "formula": "slot 1-16: effect=0x800+n-1, spell=0x810+n-1;  slot 17-64: effect=0x1000+(n-17), spell=0x1100+(n-17)",
    "discoverFromEsp": "Do not hard-code the pool size: parse AnimStanceLE.esp (MGEF/SPEL records; SPEL.EFID points to its MGEF; EDID 'ASL_Unarmed_Sel<n>_*' or 'ASL_Slot<n>_*' gives n).",
    "slots": [{"slot": n, "effect": f"0x{ref.slot_effect(n):X}", "spell": f"0x{ref.slot_spell(n):X}"} for n in range(1, ref.SLOT_COUNT + 1)]}, indent=2), "w")
w(os.path.join(OUT, "weapon_enums.json"), json.dumps({
    "categories": [{"id": c, "label": ref.CATEGORY_LABEL[c]} for c in ref.CATEGORY_ORDER],
    "gameWeaponType_to_category": {"note": "what the in-game plugin reads from the weapon in the right hand (TESObjectWEAP type). NOT used inside config.json files.",
        "map": {"0": "Unarmed", "1": "OneHandSword", "2": "Dagger", "3": "OneHandAxe", "4": "OneHandMace", "5": "TwoHandSword", "6": "TwoHandAxe", "7": "Bow", "8": "Staff", "9": "Crossbow"}},
    "oar_IsEquippedType_to_category": {"note": "values of \"Type\" in OAR config.json. 6=battleaxe and 10=warhammer both map to TwoHandAxe. 11 shield, 12-16 spells, 18 torch map to nothing (not a right-hand weapon). Confidence: from OAR documentation summaries; confirm against OAR's own source before release and keep the table editable.",
        "map": {str(k): v for k, v in ref.OAR_TYPE.items()}},
    "dar_IsEquippedRightType_to_category": {"note": "0-8 are the vanilla item types. Values above 8 are UNVERIFIED and map to nothing until checked.", "map": {str(k): v for k, v in ref.DAR_TYPE.items()}}}, indent=2), "w")

# ------------------------------------------------------------------------------------------------------------ OAR golden cases
SEL = lambda eff, plugin="AnimStanceLE.esp": {"condition": "HasMagicEffect", "requiredVersion": "1.0.0.0", "Magic effect": {"pluginName": plugin, "formID": eff}, "Active effects only": False}
typical = json.dumps({"name": "Pack", "priority": 5, "conditions": [{"condition": "IsEquippedType", "requiredVersion": "1.0.0.0", "Type": {"value": 1.0}}]}, indent=4) + "\n"
cases = {
 "typical_4space": typical,
 "typical_already_patched_other_slot": json.dumps({"name": "Pack", "conditions": [{"condition": "IsActorBase"}, SEL("800")]}, indent=4),
 "already_patched_0x_prefix_lowercase_plugin": json.dumps({"conditions": [SEL("0x00000801", "animstancele.ESP")]}, indent=2),
 "empty_conditions_array": '{\n    "name": "x",\n    "conditions": []\n}',
 "no_conditions_key": '{\n    "name": "x",\n    "priority": 1\n}',
 "no_conditions_key_conditions_not_first": '{\n    "name": "x",\n    "interruptible": true\n}\n',
 "empty_object": "{}",
 "crlf": typical.replace("\n", "\r\n"),
 "tabs": '{\n\t"conditions": [\n\t\t{\n\t\t\t"condition": "X"\n\t\t}\n\t]\n}',
 "minified": '{"name":"m","conditions":[{"condition":"X"},{"condition":"Y"}]}',
 "minified_empty": '{"conditions":[]}',
 "bom": "\ufeff" + '{"conditions":[]}',
 "word_conditions_in_other_places": '{"name":"conditions","x":{"conditions":[{"condition":"N"}]},"conditions":[{"condition":"Y"}]}',
 "braces_and_quotes_in_strings": '{"name":"a ] } { [ \\" b","conditions":[{"condition":"X","note":"]}"}]}',
 "pack_has_its_own_hasmagiceffect": json.dumps({"conditions": [{"condition": "HasMagicEffect", "Magic effect": {"pluginName": "Other.esp", "formID": "800"}}]}),
 "our_plugin_only_inside_or_group_is_not_ours": json.dumps({"conditions": [{"condition": "OR", "Conditions": [SEL("800")]}]}),
 "unicode_values": json.dumps({"name": "Pãcôte 日本語", "conditions": [{"condition": "X"}]}, ensure_ascii=False, indent=4),
 "overrideAnimationsFolder_kept": json.dumps({"name": "x", "overrideAnimationsFolder": "Other/Folder", "conditions": [{"condition": "X"}]}, indent=4),
}
refused_oar = {"refused_not_json": "this is not json", "refused_array_root": "[1, 2]", "refused_conditions_not_array": '{"conditions": 5}'}
for name, text in cases.items():
    d = os.path.join(OUT, "oar", name); w(os.path.join(d, "input.json"), text.encode("utf-8"))
    rc, out = cli("oar", "0x802", os.path.join(d, "input.json")); assert rc == 0, name
    w(os.path.join(d, "expected_add.json"), out)
    has_ours = ("AnimStanceLE" in text or "animstancele" in text.lower()) and "Other.esp" not in text and name != "our_plugin_only_inside_or_group_is_not_ours"
    if has_ours:
        rc, rem = cli("oar", "0x802", os.path.join(d, "input.json"), remove=True); assert rc == 0
        w(os.path.join(d, "expected_remove.json"), rem)
    try: parsed = json.loads(text.encode("utf-8").decode("utf-8-sig")); nonempty = isinstance(parsed.get("conditions"), list) and len(parsed["conditions"]) > 0
    except Exception: nonempty = False
    # exact: the file already had conditions, so removing our block must give back the very same bytes.
    # semantic: adding CREATED structure ("conditions": [] / the key itself), so removing must give equivalent JSON (missing key == empty array).
    mode = False if has_ours else ("exact" if nonempty else "semantic")
    w(os.path.join(d, "case.json"), json.dumps({"effect": "0x802", "plugin": PLUGIN, "roundTrip": mode}, indent=2), "w")
for name, text in refused_oar.items():
    d = os.path.join(OUT, "oar", name); w(os.path.join(d, "input.json"), text.encode()); w(os.path.join(d, "case.json"), json.dumps({"effect": "0x802", "refused": True}), "w")

# random shapes (fixed seed): formatting variety the wild is full of
rnd = random.Random(20250101)
def rtext(): return rnd.choice(["Left hand", "name", "ok", "a ] b", "} {", 'quote " inside', "back\\slash", "ünï", "conditions", "x,y", "[1,2]", "", "日本語"])
def rcond(depth=0):
    c = {"condition": rnd.choice(["IsEquippedType", "IsActorBase", "HasMagicEffect", "IsInFaction", "Random", "CompareValues"]), "requiredVersion": "1.0.0.0"}
    if rnd.random() < .5: c["Type"] = {"value": float(rnd.randint(0, 10))}
    if rnd.random() < .4: c["Left hand"] = rnd.random() < .3
    if rnd.random() < .3: c["Magic effect"] = {"pluginName": rnd.choice(["Other.esp", "Skyrim.esm"]), "formID": rnd.choice(["800", "0x00000801", "ABC"])}
    if rnd.random() < .4: c["note"] = rtext()
    if depth < 2 and rnd.random() < .3: c = {"condition": rnd.choice(["OR", "AND"]), "Conditions": [rcond(depth + 1) for _ in range(rnd.randint(0, 3))]}
    if rnd.random() < .2: c["negated"] = True
    return c
for i in range(40):
    o = {}; keys = ["name", "description", "priority", "conditions", "interruptible", "tags"]; rnd.shuffle(keys)
    for k in keys:
        if k == "conditions":
            if rnd.random() < .12: continue
            o[k] = [rcond() for _ in range(rnd.choice([0, 0, 1, 2, 3, 6]))]
        elif k == "name": o[k] = rtext()
        elif k == "description": o[k] = rtext() + " conditions ["
        elif k == "priority": o[k] = rnd.randint(0, 99999999)
        elif k == "tags": o[k] = [rtext() for _ in range(rnd.randint(0, 3))]
        elif rnd.random() < .6: o[k] = rnd.random() < .5
    kw = rnd.choice([dict(indent=4), dict(indent=2), dict(indent="\t"), dict(indent=None), dict(indent=None, separators=(",", ":")), dict(indent=1)])
    text = json.dumps(o, ensure_ascii=rnd.random() < .5, **kw)
    if rnd.random() < .3: text = text.replace("\n", "\r\n")
    raw = text.encode("utf-8")
    if rnd.random() < .15: raw = b"\xef\xbb\xbf" + raw
    d = os.path.join(OUT, "oar", f"random_{i:02d}"); w(os.path.join(d, "input.json"), raw)
    rc, out = cli("oar", "0x802", os.path.join(d, "input.json")); assert rc == 0
    w(os.path.join(d, "expected_add.json"), out)
    ne = isinstance(o.get("conditions"), list) and len(o["conditions"]) > 0
    w(os.path.join(d, "case.json"), json.dumps({"effect": "0x802", "plugin": PLUGIN, "roundTrip": "exact" if ne else "semantic"}), "w")

# real configs you validated in the game: the original (our condition removed, bytes untouched) and the shipped patched file
src = os.path.join(ROOT, "Data/meshes/actors/character/animations/OpenAnimationReplacer")
for folder, _, files in sorted(os.walk(src)):
    for f in sorted(files):
        if f != "config.json": continue
        full = os.path.join(folder, f); rel = os.path.relpath(full, src).replace(os.sep, "/")
        txt = open(full, "rb").read().decode("utf-8-sig")
        eff = None
        for c in json.loads(txt).get("conditions", []):
            if c.get("condition") == "HasMagicEffect" and str(c.get("Magic effect", {}).get("pluginName", "")).lower() == PLUGIN.lower():
                eff = int(c["Magic effect"]["formID"], 16)
        if eff is None: continue
        d = os.path.join(OUT, "real", rel.replace("/", "__").replace(" ", "_")[:-len("__config.json")])
        rc, orig = cli("oar", hex(eff), full, remove=True); assert rc == 0
        w(os.path.join(d, "input.json"), orig); w(os.path.join(d, "expected_add.json"), open(full, "rb").read())
        w(os.path.join(d, "case.json"), json.dumps({"effect": hex(eff), "plugin": PLUGIN, "source": rel, "roundTrip": "exact"}), "w")

# ------------------------------------------------------------------------------------------------------------ DAR golden cases
dar = {
 "typical": 'IsEquippedRightType(0) AND\nIsInFaction("Skyrim.esm"|0x1234)\n',
 "single_line_no_newline": "IsEquippedRightType(1)",
 "empty_file": "", "only_comment": "; nothing here\n",
 "comments_first": "; author: x\nIsEquippedRightType(5) AND\nIsActorBase(\"Skyrim.esm\"|0x7)\n",
 "crlf": "IsEquippedRightType(1) AND\r\nIsActorBase(\"Skyrim.esm\"|0x7)\r\n",
 "bom": "\ufeffIsEquippedRightType(1)\n",
 "or_inside_a_comment_is_fine": "; this OR that\nIsEquippedRightType(1)\n",
 "other_plugin_hasmagiceffect_untouched": 'HasMagicEffect("Other.esp"|0x801) AND\nIsEquippedRightType(1)\n',
 "already_patched_other_slot": 'HasMagicEffect("AnimStanceLE.esp"|0x800) AND\nIsEquippedRightType(1)\n',
 "already_patched_inline_odd_spacing": 'IsEquippedRightType(1) AND HasMagicEffect( "animstancele.esp" | 0x00000801 ) AND IsActorBase("a"|0x1)\n',
}
dar_refused = {"refused_or_at_top_level": "IsEquippedRightType(1) OR IsEquippedRightType(2)\n"}
for name, text in dar.items():
    d = os.path.join(OUT, "dar", name); w(os.path.join(d, "input.txt"), text.encode("utf-8"))
    rc, out = cli("dar", "0x802", os.path.join(d, "input.txt")); assert rc == 0, name
    w(os.path.join(d, "expected_add.txt"), out)
    has_ours = "animstancele" in text.lower() and "Other.esp" not in text
    if has_ours:
        rc, rem = cli("dar", "0x802", os.path.join(d, "input.txt"), remove=True); assert rc == 0
        w(os.path.join(d, "expected_remove.txt"), rem)
    w(os.path.join(d, "case.json"), json.dumps({"effect": "0x802", "plugin": PLUGIN, "roundTrip": False if has_ours else "exact"}), "w")
for name, text in dar_refused.items():
    d = os.path.join(OUT, "dar", name); w(os.path.join(d, "input.txt"), text.encode()); w(os.path.join(d, "case.json"), json.dumps({"effect": "0x802", "refused": True}), "w")

# ------------------------------------------------------------------------------------------------------------ sample packs
def ctype(t, left=False, neg=False):
    c = {"condition": "IsEquippedType", "requiredVersion": "1.0.0.0", "Type": {"value": float(t)}}
    if left: c["Left hand"] = True
    if neg: c["negated"] = True
    return c
def rep(folder, rel, conds, extra=None, name="user.json"):
    d = {"name": rel.split("/")[-1], "priority": 100, "conditions": conds}; d.update(extra or {})
    w(os.path.join(folder, rel, name), json.dumps(d, indent=4)); w(os.path.join(folder, rel, "anim.hkx"), b"HKX")
def oar_root(pack, oar_name): return os.path.join(OUT, "packs", pack, "meshes/actors/character/animations/OpenAnimationReplacer", oar_name)
f = oar_root("FHIS_like", "FHIS")
w(os.path.join(f, "config.json"), json.dumps({"name": "FHIS Sample", "author": "someone", "description": "mod-level config: NOT a replacer"}, indent=4))
for k, (cat, t) in enumerate([("sword", 1), ("dagger", 2), ("axe", 3), ("mace", 4), ("greatsword", 5), ("battleaxe", 6), ("warhammer", 10), ("bow", 7)]):
    rep(f, f"{cat}/attack", [ctype(t)], name="config.json")
rep(f, "sword/power", [ctype(1), {"condition": "IsActorBase"}], name="config.json")          # special attacks: another sub-folder of the same weapon
rep(f, "sword/dir_forward", [ctype(1)], name="config.json"); rep(f, "sword/dir_back", [ctype(1)], name="config.json")
rep(f, "idle", [{"condition": "IsActorBase"}], name="config.json")                            # no weapon condition -> needs attention
rep(f, "block_shield", [ctype(11)], name="config.json")                                       # shield only -> not a right-hand weapon
rep(f, "dual_sword", [ctype(1), ctype(1, left=True)], name="config.json")                     # dual wield follows the RIGHT hand weapon
rep(f, "negated_sword", [ctype(1, neg=True), ctype(2)], name="config.json")                   # a NOT condition says nothing -> dagger only
rep(f, "sword_or_dagger", [{"condition": "OR", "requiredVersion": "1.0.0.0", "Conditions": [ctype(1), ctype(2)]}], name="config.json")   # two weapons -> OR of two selectors
rep(f, "edited_in_game", [ctype(5)], name="config.json")                                      # OAR UI edited it: user.json wins over config.json
w(os.path.join(f, "edited_in_game", "user.json"), json.dumps({"name": "edited", "conditions": [ctype(7)]}, indent=4))
m = oar_root("MCO Moveset Two", "MovesetTwo")
w(os.path.join(m, "config.json"), json.dumps({"name": "", "author": "a"}))
rep(m, "1000/sword", [ctype(1)], name="config.json"); rep(m, "1001/dagger", [ctype(2)], name="config.json")
g = oar_root("Great Weapons Pack-12345-1-0-1700000000", "GreatPack")
rep(g, "greatsword", [ctype(5)], name="config.json"); rep(g, "battleaxe", [ctype(6)], name="config.json"); rep(g, "warhammer", [ctype(10)], name="config.json")
dd = os.path.join(OUT, "packs", "Old DAR Pack", "meshes/actors/character/animations/DynamicAnimationReplacer/_CustomConditions")
for num, body in (("10001", 'IsEquippedRightType(1) AND\nIsActorBase("Skyrim.esm"|0x7)\n'), ("10002", "IsEquippedRightType(2)\n"),
                  ("10003", "IsEquippedRightType(1) OR IsEquippedRightType(2)\n"), ("10004", 'IsActorBase("Skyrim.esm"|0x7)\n'),
                  ("10005", "NOT IsEquippedRightType(3) AND IsEquippedRightType(4)\n")):
    w(os.path.join(dd, num, "_conditions.txt"), body); w(os.path.join(dd, num, "a.hkx"), b"HKX")

# ------------------------------------------------------------------------------------------------------------ plans (the reference analyzer decides)
scenarios = {
 "three_oar_mods_in_order": {"usedSlots": [1, 2], "mods": [{"folder": "FHIS_like"}, {"folder": "MCO Moveset Two"}, {"folder": "Great Weapons Pack-12345-1-0-1700000000"}]},
 "user_names_and_template": {"usedSlots": [1, 2], "template": "Option {n} - {name}", "mods": [{"folder": "MCO Moveset Two", "userName": "Meu Moveset"}, {"folder": "FHIS_like", "userName": "FHIS"}]},
 "dar_pack": {"usedSlots": [1, 2, 3], "mods": [{"folder": "Old DAR Pack"}]},
}
for name, sc in scenarios.items():
    mods = [(os.path.join(OUT, "packs", m["folder"]), m["folder"], m.get("userName")) for m in sc["mods"]]
    plan = ref.build_plan(mods, tuple(sc["usedSlots"]), label_template=sc.get("template", "{n}. {name}"))
    d = os.path.join(OUT, "plans", name); w(os.path.join(d, "scenario.json"), json.dumps(sc, indent=2), "w"); w(os.path.join(d, "expected_plan.json"), json.dumps(plan, indent=2, ensure_ascii=False), "w")

# ------------------------------------------------------------------------------------------------------------ fragments + merged view
base = "[General]\nPlugin=AnimStanceLE.esp\n[Category.Unarmed]\nLabel=Unarmed\nStyle1=Default (MCO)|0\nStyle2=Unarmed Moveset|0x810\nStyle3=Brawler (For Honor)|0x811\n"
frag_cases = {
 "adds_to_existing_category": ["[Category.Unarmed]\nLabel=Unarmed\nStyle0=Default (MCO)|0\nStyle4=Mine|0x813\n"],
 "new_category_default_not_duplicated": ["[Category.Dagger]\nLabel=Dagger\nStyle0=Default (MCO)|0\nStyle5=D1|0x814\n", "[Category.Dagger]\nLabel=Dagger\nStyle0=Default (MCO)|0\nStyle6=D2|0x815\n"],
 "same_selector_twice_refused": ["[Category.Dagger]\nStyle0=Default (MCO)|0\nStyle1=X|0x810\nStyle2=Y|0x816\n"],
}
for name, frs in frag_cases.items():
    d = os.path.join(OUT, "fragments", name); w(os.path.join(d, "base.ini"), base, "w")
    for i, t in enumerate(frs): w(os.path.join(d, "out/SKSE/Plugins/AnimStance.d", f"f{i + 1}.ini"), t, "w")
    r = subprocess.run([BIN, "list", "--ini", os.path.join(d, "base.ini"), "--out", os.path.join(d, "out")], capture_output=True, text=True)
    w(os.path.join(d, "expected_list.txt"), r.stdout.replace(os.path.join(d, "out"), "<out>"), "w")

shutil.copy(os.path.join(ROOT, "tools/reference_analyze.py"), OUT); shutil.copy(os.path.join(ROOT, "tools/run_golden.py"), OUT)
os.makedirs(os.path.join(OUT, "reference_cpp"))
for f in ("patch.h", "patch.cpp", "core.h", "core.cpp"): shutil.copy(os.path.join(ROOT, "plugin/src", f), os.path.join(OUT, "reference_cpp", f))
w(os.path.join(OUT, "README.md"), """# AnimStance contract kit v1

Golden files that any AnimStance Patcher implementation must reproduce. Produced by the verified C++ reference
(reference_cpp/) and by the executable specification reference_analyze.py.

| Folder / file | What it pins down | Compared |
|---|---|---|
| oar/ (61 cases) | add / remove the selector in an OAR config.json | byte-exact (round trip: exact, or equivalent JSON where adding created structure) |
| real/ (10 files) | the configs validated in the game, original -> patched | byte-exact |
| dar/ (12 cases) | the DAR _conditions.txt line, OR refusal | byte-exact; `refused` = exit code 3, nothing written |
| fragments/ | AnimStance.d/*.ini merge rules (what the game will list) | expected_list.txt |
| packs/ + plans/ | sample mods (multi-weapon, sub-folders, OR, user.json, mod-level config, DAR) and the decisions about them | JSON-equal to expected_plan.json |
| slots.json, weapon_enums.json | selector pool and the THREE different weapon-number tables | data |
| reference_analyze.py | executable specification of classification / numbering / slots / fragments | run it |
| run_golden.py | the gate | `python3 run_golden.py --patch-cli <exe> --plan-cli "<cmd>"` |

Your program (or a small companion CLI that shares its core) must expose:

    <exe> patch-file --type oar|dar --effect 0x802 [--plugin AnimStanceLE.esp] [--remove] <input> <output>     (exit 3 = refused)
    <cmd> plan [--used-slots 1,2] [--template "{n}. {name}"] <mod folder>[::<user name>] ...                      (JSON on stdout)

Do not parse and re-serialise the JSON to patch it: that reformats the author's file. Edit the text (see reference_cpp/patch.cpp).
""")
print("kit written:", OUT, "| oar cases:", len(os.listdir(os.path.join(OUT, "oar"))), "| real:", len(os.listdir(os.path.join(OUT, "real"))), "| dar:", len(os.listdir(os.path.join(OUT, "dar"))))
