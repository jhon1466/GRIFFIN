#!/usr/bin/env python3
"""Add to the GM Tools catalog what a game update brought (dolls, weapons, items, outfits, weapon skins), with pictures from the game itself.

Only entries missing from griffin tools/src/data/gm-catalog.json are added; existing ones are never touched. Names come from the server tables
(Chinese, LangPackageTableCnData); English/Spanish are only filled where they are certain (codenames, Latin weapon names), never machine-translated.
Pictures are cut from the installed client's asset bundles so they match the ones already in the catalog:
  dolls / outfits  Avatar_Whole_<code>          -> 1110x608 card (figure framed on the right, like the wiki art)
  weapons          <res_code>_1024              -> 279x99
  weapon skins     Weapon_<type><set>_<rank>_1024 -> 300x150, or the weapon's own picture when the skin names a weapon
  items            ItemData icon (Sprite)       -> 128 px
The bundle -> texture index (about 10 min to build over every bundle) is cached in temp/gm-texture-index.tsv; pass --rescan after a client update.

  python scripts/update-gm-new-entries.py [--rescan]
"""
from __future__ import annotations

import collections
import json
import multiprocessing
import os
import struct
import sys
from io import BytesIO
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
GM_TOOLS = Path(os.environ.get("GRIFFIN_GM_TOOLS", ROOT / "griffin tools"))
CATALOG = GM_TOOLS / "src" / "data" / "gm-catalog.json"
PUBLIC = GM_TOOLS / "public" / "catalog"
TABLES = Path(os.environ.get("GRIFFIN_TABLES", Path(os.environ.get("LOCALAPPDATA", "")) / "GriffinServer" / "server" / "current" / "Resources" / "Tables"))
BUNDLES = Path(os.environ.get("GF2_BUNDLES", r"C:\Program Files\GF2Exilium\GF2 Game\GF2_Exilium_Data\LocalCache\Data\AssetBundles_Windows"))
INDEX = ROOT / "temp" / "gm-texture-index.tsv"
UNITY_VERSION = "2019.4.40f1"


# ---------- raw table reading (same layout as Griffin.Common.Table.TableService.LoadTable) ----------
def _varint(b: bytes, i: int) -> tuple[int, int]:
    r = s = 0
    while True:
        c = b[i]; i += 1; r |= (c & 0x7F) << s; s += 7
        if c < 0x80:
            return r, i


def _fields(b: bytes) -> dict[int, list]:
    i, out = 0, {}
    while i < len(b):
        key, i = _varint(b, i)
        field, wire = key >> 3, key & 7
        if wire == 0:
            v, i = _varint(b, i)
        elif wire == 2:
            n, i = _varint(b, i); v = b[i:i + n]; i += n
        elif wire == 5:
            v = b[i:i + 4]; i += 4
        elif wire == 1:
            v = b[i:i + 8]; i += 8
        else:
            raise ValueError(f"wire type {wire}")
        out.setdefault(field, []).append(v)
    return out


def rows(name: str) -> list[dict]:
    data = (TABLES / f"{name}.bytes").read_bytes()
    header = struct.unpack("<I", data[:4])[0]
    return [_fields(r) for r in _fields(data[4 + header:]).get(1, [])]


def num(row: dict, field: int) -> int:
    v = row.get(field, [0])[0]
    return v if isinstance(v, int) else 0


def text(row: dict, field: int) -> str:
    v = row.get(field, [b""])[0]
    return v.decode("utf-8", "replace").strip() if isinstance(v, bytes) else ""


def lang_id(row: dict, field: int) -> int:
    v = row.get(field, [b""])[0]
    return num(_fields(v), 1) if isinstance(v, bytes) and v else 0


# ---------- texture index ----------
def _scan(path: str) -> list[tuple[str, str, str]]:
    import gf2_bundle
    import UnityPy
    UnityPy.config.FALLBACK_UNITY_VERSION = UNITY_VERSION
    found = []
    try:
        env = gf2_bundle.load(path)
        for obj in env.objects:
            if obj.type.name in ("Texture2D", "Sprite"):
                try:
                    found.append((obj.type.name, obj.peek_name(), os.path.basename(path)))
                except Exception:
                    pass
    except Exception:
        pass
    return found


def texture_index(rescan: bool) -> dict[str, set[tuple[str, str]]]:
    if rescan or not INDEX.is_file():
        files = [str(p) for p in BUNDLES.iterdir() if p.suffix == ".bundle"]
        print(f"indexing {len(files)} bundles (this takes a while)...", flush=True)
        INDEX.parent.mkdir(parents=True, exist_ok=True)
        with multiprocessing.Pool(max(2, (os.cpu_count() or 4) - 2)) as pool, INDEX.open("w", encoding="utf-8") as out:
            for n, found in enumerate(pool.imap_unordered(_scan, files, chunksize=16), 1):
                out.writelines(f"{k}\t{name}\t{b}\n" for k, name, b in found)
                if n % 1000 == 0:
                    print(f"  {n}/{len(files)}", flush=True)
    index: dict[str, set[tuple[str, str]]] = collections.defaultdict(set)
    for line in INDEX.read_text(encoding="utf-8").splitlines():
        parts = line.split("\t")
        if len(parts) == 3:
            index[parts[1].lower()].add((parts[0], parts[2]))
    return index


def extract(index, names: set[str]) -> dict[str, "Image.Image"]:
    """Texture name (lower case) -> picture; a Sprite wins over its Texture2D (it is already cropped)."""
    import gf2_bundle
    import UnityPy
    UnityPy.config.FALLBACK_UNITY_VERSION = UNITY_VERSION
    by_bundle: dict[str, set[str]] = collections.defaultdict(set)
    for name in names:
        for _, bundle in index.get(name.lower(), ()):
            by_bundle[bundle].add(name.lower())
    pictures, kinds = {}, {}
    for bundle, wanted in by_bundle.items():
        try:
            env = gf2_bundle.load(str(BUNDLES / bundle))
        except Exception as error:
            print(f"  cannot open {bundle}: {error}")
            continue
        for obj in env.objects:
            if obj.type.name not in ("Sprite", "Texture2D"):
                continue
            try:
                data = obj.read()
                key = data.m_Name.lower()
                if key not in wanted or kinds.get(key) == "Sprite":
                    continue
                pictures[key] = data.image.convert("RGBA")
                kinds[key] = obj.type.name
            except Exception:
                continue
    return pictures


# ---------- picture layouts matching the existing catalog ----------
def doll_card(picture):
    """Avatar_Whole (2048x2048) framed like the wiki cards of the catalog (1110x608, figure on the right, cut at the knees).
    Scale and offset are the mean of the fits measured against the existing cards of Igla (0.64, -152, 32) and Destroyer (0.57, -244, 48)."""
    from PIL import Image
    scale, left, top = 0.605, -198, 40
    side = int(picture.width * scale)
    figure = picture.resize((side, side), Image.LANCZOS)
    card = Image.new("RGBA", (1110, 608), (0, 0, 0, 0))
    card.paste(figure, (-left, -top), figure)
    return card


def fit(picture, width: int, height: int):
    from PIL import Image
    box = picture.getbbox()
    if box:
        picture = picture.crop(box)
    picture = picture.copy()
    picture.thumbnail((width, height), Image.LANCZOS)
    canvas = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    canvas.paste(picture, ((width - picture.width) // 2, (height - picture.height) // 2), picture)
    return canvas


def icon(picture):
    from PIL import Image
    picture = picture.copy()
    picture.thumbnail((128, 128), Image.LANCZOS)
    return picture


def save(picture, folder: str, ident: int) -> str:
    path = PUBLIC / folder / f"{ident}.webp"
    path.parent.mkdir(parents=True, exist_ok=True)
    picture.save(path, "WEBP", quality=88, method=6)
    return f"/catalog/{folder}/{ident}.webp"


def latin(name: str) -> bool:
    return bool(name) and all(ord(c) < 0x2E80 for c in name)


def skin_texture(res_path: str) -> list[str]:
    """Player/RF_SSR_Cla_Lisbeth/RF_SSR_Cla_Lisbeth_WL -> Weapon_RFClaLisbeth_5_1024 (rarity SSR 5, SR 4, R 3)."""
    code = res_path.split("/")[1] if res_path.count("/") >= 2 else ""
    parts = code.split("_")
    if len(parts) < 2:
        return []
    rarity = {"SSR": 5, "SR": 4, "R": 3}
    rank = next((rarity[p] for p in parts if p in rarity), 5)
    stem = parts[0] + "".join(p for p in parts[1:] if p not in rarity)
    return [f"Weapon_{stem}_{r}_1024" for r in dict.fromkeys([rank, 5, 4, 3])]


def main() -> None:
    rescan = "--rescan" in sys.argv
    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
    zh = {num(r, 1): text(r, 2) for r in rows("LangPackageTableCnData")}
    have = {kind: {e["id"] for e in catalog.get(kind, [])} for kind in ("characters", "weapons", "items", "costumes", "weaponSkins")}

    guns = [r for r in rows("GunData") if num(r, 1) and num(r, 1) not in have["characters"]]
    weapons = [r for r in rows("GunWeaponData") if num(r, 1) and num(r, 1) not in have["weapons"]]
    items = [r for r in rows("ItemData") if num(r, 1) and num(r, 1) not in have["items"]]
    clothes = [r for r in rows("ClothesData") if num(r, 1) and num(r, 1) not in have["costumes"]]
    skins = [r for r in rows("WeaponSkinData") if num(r, 1) and num(r, 1) not in have["weaponSkins"]]
    # Entries already in the catalog that never got a picture (e.g. a doll's weapons added before the wiki had them) are filled too.
    bare_weapons = [e for e in catalog["weapons"] if not e.get("image") and e.get("aliases")]
    print(f"new: {len(guns)} dolls, {len(weapons)} weapons, {len(items)} items, {len(clothes)} outfits, {len(skins)} weapon skins;"
          f" {len(bare_weapons)} weapons without picture")
    if not any((guns, weapons, items, clothes, skins, bare_weapons)):
        return

    wanted: dict[str, list[str]] = {}
    for r in guns:
        wanted[f"g{num(r, 1)}"] = [f"Avatar_Whole_{text(r, 5)}"]
    for r in weapons:
        wanted[f"w{num(r, 1)}"] = [f"{text(r, 8)}_1024", f"{text(r, 8)}_256"]
    for r in items:
        wanted[f"i{num(r, 1)}"] = [text(r, 8).strip("'\"")]
    for r in clothes:
        wanted[f"c{num(r, 1)}"] = [f"Avatar_Whole_{text(r, 7)}", f"Avatar_Whole_{text(r, 8)}"]
    for r in skins:
        wanted[f"s{num(r, 1)}"] = skin_texture(text(r, 14))
    for e in bare_weapons:
        wanted[f"w{e['id']}"] = [f"{e['aliases'][0]}_1024", f"{e['aliases'][0]}_256"]
    index = texture_index(rescan)
    pictures = extract(index, {name for names in wanted.values() for name in names if name})

    def picture_of(key: str):
        return next((pictures[n.lower()] for n in wanted.get(key, []) if n and n.lower() in pictures), None)

    missing = []
    for r in guns:
        ident, code = num(r, 1), text(r, 5)
        short = code.removesuffix("SSR").removesuffix("SR")
        display = "".join((" " + c if c.isupper() and i else c) for i, c in enumerate(short))  # JiangXiaoai -> Jiang Xiaoai
        picture = picture_of(f"g{ident}")
        entry = {"id": ident, "name": zh.get(lang_id(r, 2)) or short, "names": {"en": display, "es": display},
                 "aliases": list(dict.fromkeys(a for a in (code, short, display, str(ident)) if a))}
        if picture is not None:
            entry["image"] = save(doll_card(picture), "characters", ident)
        else:
            missing.append(f"doll {ident} {code}")
        catalog["characters"].append(entry)

    for r in weapons:
        ident = num(r, 1)
        name = zh.get(lang_id(r, 2)) or text(r, 8)
        picture = picture_of(f"w{ident}")
        entry = {"id": ident, "name": name, **({"names": {"en": name, "es": name}} if latin(name) else {}),
                 "aliases": list(dict.fromkeys(a for a in (text(r, 8), text(r, 9), str(ident)) if a))}
        if picture is not None:
            entry["image"] = save(fit(picture, 279, 99), "weapons", ident)
        else:
            missing.append(f"weapon {ident} {text(r, 8)}")
        catalog["weapons"].append(entry)
    for e in bare_weapons:
        if (picture := picture_of(f"w{e['id']}")) is not None:
            e["image"] = save(fit(picture, 279, 99), "weapons", e["id"])
            for skin in catalog["weaponSkins"]:
                if skin.get("weaponId") == e["id"] and not skin.get("image"):
                    skin["image"] = e["image"]
        else:
            e.pop("image", None)
            missing.append(f"weapon {e['id']} {e['aliases'][0]}")
    weapon_names = {e["id"]: e for e in catalog["weapons"]}

    for r in items:
        ident = num(r, 1)
        name = zh.get(lang_id(r, 2)) or text(r, 8) or f"Item {ident}"
        picture = picture_of(f"i{ident}")
        entry = {"id": ident, "name": name, "aliases": list(dict.fromkeys(a for a in (text(r, 8), str(ident)) if a))}
        if picture is not None:
            entry["image"] = save(icon(picture), "items", ident)
        catalog["items"].append(entry)

    for r in clothes:
        ident, gun = num(r, 1), num(r, 40) or num(r, 21)
        doll = next((e for e in catalog["characters"] if e["id"] == gun), {})
        name = zh.get(lang_id(r, 9)) or text(r, 7)
        picture = picture_of(f"c{ident}")
        entry = {"id": ident, "gunId": gun, "default": num(r, 3) == 1, "name": name,
                 "aliases": list(dict.fromkeys(a for a in (doll.get("name", ""), doll.get("names", {}).get("en", ""), text(r, 7), str(ident)) if a))}
        if picture is not None:
            entry["image"] = save(doll_card(picture), "costumes", ident)
        else:
            missing.append(f"outfit {ident} {text(r, 7)}")
        catalog["costumes"].append(entry)

    for r in skins:
        ident, weapon = num(r, 1), num(r, 13)
        name = zh.get(lang_id(r, 3)) or f"Skin {ident}"
        base = name.split("·", 1)[-1]
        entry = {"id": ident, "weaponId": weapon, "name": name,
                 **({"names": {"en": f"Skin - {base}", "es": f"Aspecto - {base}"}} if latin(base) else {}),
                 "aliases": list(dict.fromkeys(a for a in (base, str(ident)) if a))}
        if weapon and weapon_names.get(weapon, {}).get("image"):
            entry["image"] = weapon_names[weapon]["image"]
        elif (picture := picture_of(f"s{ident}")) is not None:
            entry["image"] = save(fit(picture, 300, 150), "weapon-skins", ident)
        else:
            missing.append(f"weapon skin {ident} {text(r, 14)}")
        catalog["weaponSkins"].append(entry)

    for kind in ("characters", "weapons", "items", "costumes", "weaponSkins"):
        catalog[kind].sort(key=lambda e: e["id"])
    CATALOG.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    with_icon = sum(1 for r in items if (PUBLIC / "items" / f"{num(r, 1)}.webp").is_file())
    print(f"added; item icons {with_icon}/{len(items)}")
    for line in missing:
        print("  no picture:", line)


if __name__ == "__main__":
    multiprocessing.freeze_support()
    main()
