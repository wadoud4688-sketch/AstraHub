"""Compile les fonds animés (*.hlsl -> *.cso) avec d3dcompiler_47.dll, livré avec Windows. À relancer après chaque modification."""
import ctypes as c, pathlib, sys
here = pathlib.Path(__file__).parent
dll = c.WinDLL("d3dcompiler_47.dll")
def blob(p):
    vt = c.cast(c.cast(p, c.POINTER(c.c_void_p))[0], c.POINTER(c.c_void_p))
    at = c.WINFUNCTYPE(c.c_void_p, c.c_void_p)(vt[3])(p); size = c.WINFUNCTYPE(c.c_size_t, c.c_void_p)(vt[4])(p)
    return c.string_at(at, size)
for f in sorted(here.glob("*.hlsl")):
    if f.stem.endswith("commun"): continue
    # Les passes d'une scène (« ps2-mur ») partagent « ps2-commun » ; les passes finales, « commun ».
    shared = here / ((f.stem.split("-")[0] + "-" if "-" in f.stem else "") + "commun.hlsl")
    src = (shared.read_text(encoding="utf-8") + "\n#line 1\n" + f.read_text(encoding="utf-8") + (here / "ps3.hlsl").read_text(encoding="utf-8") * (f.stem == "boot3")).encode("utf-8")   # l'allumage de la PS3 reprend son menu
    code, err = c.c_void_p(), c.c_void_p()
    hr = dll.D3DCompile(src, c.c_size_t(len(src)), f.name.encode(), None, None, b"main", b"vs_4_0" if f.stem == "plein" or f.stem.endswith("-vs") else b"ps_4_0", 1 << 15, 0, c.byref(code), c.byref(err))   # optimisation maximale
    if err: print(blob(err).decode(errors="replace").strip())
    if hr: sys.exit(f"{f.name} : échec {hr & 0xffffffff:08x}")
    data = blob(code); (here / (f.stem + ".cso")).write_bytes(data)
    text = c.c_void_p(); dll.D3DDisassemble(data, c.c_size_t(len(data)), 0, None, c.byref(text))
    print(f.name, len(data), "octets,", next((l.strip(" /") for l in blob(text).decode(errors="replace").splitlines() if "instruction slots" in l), ""))
