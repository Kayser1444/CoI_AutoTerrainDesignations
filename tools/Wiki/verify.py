"""Verify the actual in-game bundle against the staged catalog and native UI strings."""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZipFile

from catalog import features as feature_order
from stage import LANGS, MOD, OUT, ROOT, VERSION, dump, read


def check(archive):
    expected = read(OUT / "expected.json")
    with ZipFile(archive) as z:
        if z.testzip() or len(set(z.namelist())) != len(z.namelist()):
            raise ValueError("Damaged archive or duplicate paths")

        def entry(name):
            return json.loads(z.read(name + ".json"))

        manifest = entry("manifest")
        exported = {(m["id"], m["version"]) for m in manifest["mods"] if m["role"] == "exported"}
        if (manifest["source"] != {"id": MOD, "type": "mod"} or exported != {(MOD, VERSION)}
                or manifest["producer"] != "in-game" or manifest["difficulty"] != "Normal"
                or entry("difficulty")["baseline"] != "Normal"):
            raise ValueError("Wrong source, version, producer or difficulty")
        features, settings = (entry("entities/" + MOD + "." + kind)["entities"] for kind in ("feature", "setting"))
        bindings = entry("entities/keyBinding")["entities"]
        stubs = {s["id"]: s["name"] for s in entry("stubs")["stubs"] if s["kind"] == "building"}
        locales = {culture: entry("i18n/" + culture)["strings"] for culture in LANGS.values() if culture != "en-US"}

    items = {x["id"]: x for x in features + settings + bindings}
    for action, shortcut in (("CornerDesignationMode", "K"), ("FarmlandDesignationTool", "J")):
        key = MOD + ".Keybinding_Atd_" + action
        if items[key]["primary"] != [shortcut]:
            raise ValueError(f"Check shortcut for {action}")
        for lang in LANGS:
            ui = dict(read(OUT / MOD / "translations" / (lang + ".json")))
            prefix = MOD + ".Kb_Atd_" + action + "__"
            expected[lang][key] = dict(name=ui[prefix + "label"], description=ui[prefix + "tooltip"])
    if set(items) != set(expected["en"]) or len(items) != len(features) + len(settings) + len(bindings):
        raise ValueError("Unexpected, missing or duplicate item IDs")
    if manifest["counts"] != {MOD + ".feature": len(features), MOD + ".setting": len(settings), "keyBinding": 2}:
        raise ValueError(manifest["counts"])
    for f in features:
        ref = expected["en"][f["id"]]
        if f.get("building") != ref["building"] or (f.get("building") and f["building"] not in stubs):
            raise ValueError(f"Unresolved building in {f['id']}")
        if sorted(f.get("settings", [])) != sorted(ref["settings"]):
            raise ValueError(f"Wrong setting links in {f['id']}")
    errors = []
    for lang, culture in LANGS.items():
        for key, fields in expected[lang].items():
            record = items[key] if lang == "en" else locales[culture].get(key, {})
            for field, value in fields.items():
                if field in ("settings", "building"):
                    continue
                # The game omits fields identical to the English base (e.g. 30).
                # Only allow fallback when the result matches the native locale.
                actual = record.get(field, record.get("fields", {}).get(field, items[key].get(field)))
                if not actual or actual != value:
                    errors.append((lang, key, field, value, actual))
    if errors:
        dump(OUT / "differences.json", errors)
        raise ValueError(f"{len(errors)} mismatches. First: {errors[0]}")
    report = dict(game=manifest["game"], mod=MOD, version=VERSION, features=len(features),
                  settings=len(settings), shortcuts=len(bindings), locales=list(LANGS.values()), buildings=stubs,
                  links=sum(len(f.get("settings", [])) for f in features),
                  sha256=hashlib.sha256(archive.read_bytes()).hexdigest())
    print(json.dumps(report, ensure_ascii=False))
    dump(archive.parent / "verified.json", report)
    ordered = [items[MOD + ".Feature_" + key] for key, *_ in feature_order()]
    return dict(manifest=manifest, features=ordered, settings=settings, bindings=bindings, locales=locales), stubs


def preview(archive, game):
    data, stubs = check(archive)
    # Use the same local-only layout and labels as the forestry wiki.
    template = ROOT.parent / "AutoForestryDesignations/tools/WikiPreview"
    labels = read(template / "labels.json")
    labels["ko-KR"] = dict(language="한국어", preview="위키 내보내기 · 로컬 미리 보기", selector="언어",
        game="게임", features="기능", feature="기능", reference="참고", settings="설정",
        manifest="번들 정보", format="내보내기 형식", building="건물", related="관련 설정",
        factory="기본값", override="관제탑별 설정 가능", json="원본 JSON 보기",
        note="내보낸 데이터의 로컬 미리 보기입니다. 허브의 레이아웃은 다를 수 있습니다.")
    for stem, culture in LANGS.items():
        vanilla = {row[0]: row[1] for row in read(game / "Translations" / (stem + ".json"))}
        ui = labels[culture]
        ui["title"] = dict(read(OUT / MOD / "translations" / (stem + ".json")))[MOD + ".SettingsModName"]
        ui["buildings"] = {key: vanilla.get(key + "__name", name).replace("\u00ad", "") for key, name in stubs.items()}
    data["labels"] = labels
    html = (template / "preview.html").read_text(encoding="utf-8")
    if "__AFD_DATA__" not in html:
        raise ValueError("Unexpected preview template")
    html = html.replace("AutoForestryDesignations", MOD).replace("AFD", "ATD")
    html = html.replace("</style>", """article p{white-space:pre-line}nav a{line-height:1.28}
        kbd{background:#ffedc9;color:#533816;border:1px solid #d5ab61;padding:2px 7px;border-radius:4px}
        </style>""")
    html = html.replace("features, settings, locales, labels", "features, settings, bindings, locales, labels")
    html = html.replace("if (f.building)", """
        const action = {Corners:'CornerDesignationMode', Farmland:'FarmlandDesignationTool'}[id.split('_').at(-1)];
        const shortcut = bindings.find(b => b.id.endsWith('_' + action));
        if (shortcut) html += '<p><kbd>' + esc(shortcut.primary[0]) + '</kbd> &nbsp;' +
            esc(item(shortcut).description) + '</p>';
        if (f.building)""")
    payload = json.dumps(data, ensure_ascii=False, separators=(",", ":")).replace("<", r"\u003c")
    (archive.parent / "ATD-wiki-preview.html").write_text(html.replace("__ATD_DATA__", payload), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=Path)
    parser.add_argument("--preview", action="store_true")
    parser.add_argument("--game", type=Path, default=Path(r"C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry"))
    args = parser.parse_args()
    if args.preview:
        preview(args.archive, args.game)
    else:
        check(args.archive)
