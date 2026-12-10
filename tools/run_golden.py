#!/usr/bin/env python3
"""Compatibility gate for any AnimStance Patcher implementation.

  python3 run_golden.py --patch-cli <exe> [--plan-cli "<command>"]

--patch-cli must support:   <exe> patch-file --type oar|dar --effect 0x802 [--plugin P] [--remove] <input> <output>
                            exit 0 and write the file; exit 3 = refused (nothing written).
--plan-cli  must support:   <command> plan [--used-slots 1,2] [--template T] <mod folder>[::<user name>] ...   -> JSON on stdout
Exit code 0 only if every case passes. Byte-exact for the patch cases; JSON-equal for the plan cases."""
import json, os, shlex, subprocess, sys, tempfile
ROOT = os.path.dirname(os.path.abspath(__file__))
args = sys.argv[1:]
def opt(name):
    return args[args.index(name) + 1] if name in args else None
patch_cli, plan_cli = opt("--patch-cli"), opt("--plan-cli")
fails = passed = 0
def ok(cond, what):
    global fails, passed
    if cond: passed += 1
    else:
        fails += 1
        if fails <= 25: print("FAIL:", what)
tmp = tempfile.mkdtemp()
def patch(kind, effect, src, remove=False, plugin="AnimStanceLE.esp"):
    out = os.path.join(tmp, "o"); 
    if os.path.exists(out): os.remove(out)
    cmd = [patch_cli, "patch-file", "--type", kind, "--effect", effect, "--plugin", plugin] + (["--remove"] if remove else []) + [src, out]
    r = subprocess.run(cmd, capture_output=True)
    return r.returncode, (open(out, "rb").read() if os.path.exists(out) else None)
def rd(p): return open(p, "rb").read()
if patch_cli:
    for kind, folder, ext in (("oar", "oar", "json"), ("dar", "dar", "txt"), ("oar", "real", "json")):
        base = os.path.join(ROOT, folder)
        for case in sorted(os.listdir(base)) if os.path.isdir(base) else []:
            cd = os.path.join(base, case)
            meta = json.load(open(os.path.join(cd, "case.json")))
            src = os.path.join(cd, "input." + ext)
            rc, out = patch(kind, meta["effect"], src)
            if meta.get("refused"):
                ok(rc == 3 and out is None, f"{folder}/{case}: must be refused (exit 3, nothing written)")
                continue
            ok(rc == 0 and out == rd(os.path.join(cd, "expected_add." + ext)), f"{folder}/{case}: add selector {meta['effect']} byte-exact")
            mode = meta.get("roundTrip", "exact")
            if rc == 0 and out is not None and mode:
                added = os.path.join(tmp, "added"); open(added, "wb").write(out)
                rc2, back = patch(kind, meta["effect"], added, remove=True)
                if mode == "exact":
                    ok(rc2 == 0 and back == rd(src), f"{folder}/{case}: removing the selector gives back the original bytes")
                else:      # adding created structure: equivalent JSON is enough (a missing "conditions" equals an empty one)
                    def norm(b):
                        d = json.loads(b.decode("utf-8-sig")); d.setdefault("conditions", []); return d
                    ok(rc2 == 0 and back is not None and norm(back) == norm(rd(src)), f"{folder}/{case}: removing the selector gives equivalent JSON")
                rc3, again = patch(kind, meta["effect"], added)
                ok(rc3 == 0 and again == out, f"{folder}/{case}: adding twice changes nothing")
            if os.path.exists(os.path.join(cd, "expected_remove." + ext)):
                rc4, rem = patch(kind, meta["effect"], src, remove=True)
                ok(rc4 == 0 and rem == rd(os.path.join(cd, "expected_remove." + ext)), f"{folder}/{case}: remove byte-exact")
if plan_cli:
    for name in sorted(os.listdir(os.path.join(ROOT, "plans"))):
        pd = os.path.join(ROOT, "plans", name)
        sc = json.load(open(os.path.join(pd, "scenario.json")))
        cmd = shlex.split(plan_cli) + ["plan", "--used-slots", ",".join(map(str, sc["usedSlots"]))] + ([ "--template", sc["template"]] if sc.get("template") else [])
        for m in sc["mods"]: cmd.append(os.path.join(ROOT, "packs", m["folder"]) + ("::" + m["userName"] if m.get("userName") else ""))
        r = subprocess.run(cmd, capture_output=True, text=True)
        try: got = json.loads(r.stdout)
        except Exception: got = None
        exp = json.load(open(os.path.join(pd, "expected_plan.json")))
        # folders are absolute on the author's machine: compare what the plan decides, not where the kit was unpacked
        norm = lambda p: json.loads(json.dumps(p))
        ok(got is not None and norm(got) == norm(exp), f"plan/{name}: the plan differs from expected_plan.json")
print(f"{passed} checks passed, {fails} failed")
sys.exit(1 if fails else 0)
