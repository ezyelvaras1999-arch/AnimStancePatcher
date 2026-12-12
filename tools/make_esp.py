import os
import struct
import sys

OUT = sys.argv[1] if len(sys.argv) > 1 else "Data"
PLUG = "AnimStanceLE.esp"
SLOTS = 128
MASTER_INDEX = 1  # Skyrim.esm


def z(s: str) -> bytes:
    return s.encode("cp1252") + b"\x00"


def sub(tag: bytes, data: bytes) -> bytes:
    return tag + struct.pack("<H", len(data)) + data


def rec(tag: bytes, form_id: int, subs: list[bytes], flags: int = 0) -> bytes:
    body = b"".join(subs)
    return tag + struct.pack("<IIIIHH", len(body), flags, form_id, 0, 43, 0) + body


def grp(label: bytes, recs: list[bytes]) -> bytes:
    body = b"".join(recs)
    return b"GRUP" + struct.pack("<I", len(body) + 24) + label + struct.pack("<IHHI", 0, 0, 0, 0) + body


def fid(local: int) -> int:
    return (MASTER_INDEX << 24) | local


def slot_ids(n: int) -> tuple[int, int]:
    if n <= 16:
        return 0x800 + (n - 1), 0x810 + (n - 1)
    return 0x1000 + (n - 17), 0x1100 + (n - 17)


def mgef(local: int, edid: str, name: str) -> bytes:
    fields = [
        ("I", 0x8000), ("f", 0.0), ("I", 0), ("i", -1), ("i", -1), ("I", 0),
        ("I", 0), ("f", 0.0), ("I", 0), ("I", 0), ("I", 0), ("I", 0),
        ("f", 0.0), ("f", 0.0), ("f", 0.0), ("f", 0.0),
        ("I", 1), ("i", -1), ("I", 0), ("I", 0),
        ("I", 0), ("I", 0), ("i", -1),
        ("I", 0), ("I", 0), ("I", 0), ("f", 0.0),
        ("I", 0), ("f", 1.0), ("I", 0), ("I", 0), ("I", 0),
        ("I", 0), ("I", 0), ("I", 0), ("I", 0), ("f", 0.0), ("f", 0.0),
    ]
    data = struct.pack("<" + "".join(t for t, _ in fields), *[v for _, v in fields])
    assert len(data) == 152, len(data)
    return rec(b"MGEF", fid(local), [sub(b"EDID", z(edid)), sub(b"FULL", z(name)), sub(b"DATA", data)])


def spel(local: int, edid: str, name: str, mg_local: int) -> bytes:
    spit = struct.pack("<IIIfIIffI", 0, 1, 4, 0.0, 0, 0, 0.0, 0.0, 0)
    assert len(spit) == 36, len(spit)
    return rec(
        b"SPEL",
        fid(local),
        [
            sub(b"EDID", z(edid)),
            sub(b"FULL", z(name)),
            sub(b"SPIT", spit),
            sub(b"EFID", struct.pack("<I", fid(mg_local))),
            sub(b"EFIT", struct.pack("<fII", 0.0, 0, 0)),
        ],
    )


def main() -> None:
    legacy = {
        1: "Unarmed Style 1",
        2: "Unarmed Style 2",
        3: "Unarmed Style 3",
    }
    mgefs = []
    spels = []
    for n in range(1, SLOTS + 1):
        eff, spl = slot_ids(n)
        if n in legacy:
            fx = f"ASL_Unarmed_Sel{n}_FX"
            ab = f"ASL_Unarmed_Sel{n}_Ability"
            title = f"AnimStance {legacy[n]}"
        else:
            fx = f"ASL_Slot{n}_FX"
            ab = f"ASL_Slot{n}_Ability"
            title = f"AnimStance Selector {n}"
        mgefs.append(mgef(eff, fx, title))
        spels.append(spel(spl, ab, title, eff))

    groups = [grp(b"MGEF", mgefs), grp(b"SPEL", spels)]
    nrec = len(mgefs) + len(spels) + 2
    hedr = struct.pack("<fII", 1.7, nrec, 0x1200)
    tes4_subs = [
        sub(b"HEDR", hedr),
        sub(b"CNAM", z("AnimStanceLE")),
        sub(b"SNAM", z("AnimStance LE - selector de animacoes")),
        sub(b"MAST", z("Skyrim.esm")),
        sub(b"DATA", b"\x00" * 8),
    ]
    tes4 = rec(b"TES4", 0, tes4_subs)

    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, PLUG), "wb") as f:
        f.write(tes4 + b"".join(groups))


if __name__ == "__main__":
    main()
