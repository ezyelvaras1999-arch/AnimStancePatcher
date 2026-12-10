#!/usr/bin/env python3
"""Checks that the selector slots the patcher uses (C++) are the records that exist in the ESP (made by make_esp.py).
Usage: python3 tools/check_esp_slots.py <patcher-binary> <AnimStanceLE.esp>"""
import re, struct, subprocess, sys
BIN, ESP = sys.argv[1], sys.argv[2]
b = open(ESP, "rb").read()
recs = {}                                   # (type, local formid) -> {subrecord: data}
def walk(i, end):
    while i < end:
        t = b[i:i + 4]
        if t == b"GRUP":
            sz = struct.unpack_from("<I", b, i + 4)[0]; walk(i + 24, i + sz); i += sz
        else:
            sz, fl, fid = struct.unpack_from("<III", b, i + 4)
            data = b[i + 24:i + 24 + sz]; subs = {}; j = 0
            while j < len(data):
                n = struct.unpack_from("<H", data, j + 4)[0]; subs.setdefault(data[j:j + 4].decode("latin1"), data[j + 6:j + 6 + n]); j += 6 + n
            recs[(t.decode("latin1"), fid & 0xFFFFFF)] = subs; i += 24 + sz
walk(0, len(b))
bad = 0
for n in range(1, 65):
    out = subprocess.run([BIN, "slot", str(n)], capture_output=True, text=True).stdout
    m = re.match(r"effect=0x([0-9A-F]+) spell=0x([0-9A-F]+)", out)
    if not m: print("no slot info for", n); bad += 1; continue
    eff, spl = int(m.group(1), 16), int(m.group(2), 16)
    if ("MGEF", eff) not in recs or ("SPEL", spl) not in recs: print(f"slot {n}: record missing (effect {eff:#x}, spell {spl:#x})"); bad += 1; continue
    efid = struct.unpack("<I", recs[("SPEL", spl)]["EFID"][:4])[0] & 0xFFFFFF
    if efid != eff: print(f"slot {n}: ability {spl:#x} points to effect {efid:#x}, expected {eff:#x}"); bad += 1
r = subprocess.run([BIN, "slot", "65"], capture_output=True)
if r.returncode == 0: print("slot 65 should be refused"); bad += 1
mg = sum(1 for k in recs if k[0] == "MGEF"); sp = sum(1 for k in recs if k[0] == "SPEL")
print(f"ESP has {mg} effects and {sp} abilities; slots 1-64 match the patcher: {'yes' if not bad else 'NO'}")
sys.exit(1 if bad else 0)
