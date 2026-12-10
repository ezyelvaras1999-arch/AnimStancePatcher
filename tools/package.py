# Junta tudo em zips prontos: o mod (ESP + condicoes OAR + plugin SKSE) e, se existir, o AnimStance Patcher.
# Uso: python tools/package.py [--require-dll] [--patcher <AnimStancePatcher.exe>]
import os, sys, zipfile
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
version = open(os.path.join(root, "VERSION"), encoding="utf-8").read().strip()
data = os.path.join(root, "Data")
dll = os.path.join(data, "SKSE", "Plugins", "AnimStance.dll")
if not os.path.exists(dll):
    msg = "AVISO: %s nao existe (compile com plugin/build.sh)" % os.path.relpath(dll, root)
    if "--require-dll" in sys.argv:
        sys.exit("ERRO: " + msg)
    print(msg)
os.makedirs(os.path.join(root, "dist"), exist_ok=True)
out = os.path.join(root, "dist", "AnimStanceLE_v%s.zip" % version)
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for folder, dirs, files in os.walk(data):
        dirs.sort()
        for f in sorted(files):
            full = os.path.join(folder, f)
            z.write(full, os.path.relpath(full, data).replace(os.sep, "/"))
print("Criado:", out)
for n in zipfile.ZipFile(out).namelist():
    print(" ", n)
if "--patcher" in sys.argv:
    exe = sys.argv[sys.argv.index("--patcher") + 1]
    if not os.path.exists(exe):
        sys.exit("ERRO: %s nao existe" % exe)
    pz = os.path.join(root, "dist", "AnimStancePatcher_v%s.zip" % version)
    with zipfile.ZipFile(pz, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(exe, "AnimStancePatcher.exe")
        z.write(os.path.join(root, "patcher", "AnimStancePatcher.bat"), "AnimStancePatcher.bat")
        z.write(os.path.join(root, "patcher", "LEIA-ME.txt"), "LEIA-ME.txt")
    print("Criado:", pz)
