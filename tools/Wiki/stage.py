"""Build a wiki-only ATD mod under artifacts, without deploying to Mods."""
from io import BytesIO
import json
from pathlib import Path
import re
import shutil
import subprocess
from zipfile import ZipFile

from catalog import TOWER, features, rows

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
MOD = "AutoTerrainDesignations"
VERSION = "0.15.5"
HELPERS = "3d9aef9"
OUT = ROOT / "artifacts" / "wiki" / VERSION
SOURCE = OUT / "source"
STAGE = OUT / MOD
LANGS = dict(zip("en sv de es fr it pt_BR ru zh_Hans ko".split(),
                 "en-US sv-SE de-DE es-ES fr-FR it-IT pt-BR ru-RU zh-CN ko-KR".split()))


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def dump(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def checkout(repo, commit, dest, files):
    data = subprocess.check_output(["git", "archive", "--format=zip", commit, *files], cwd=repo)
    with ZipFile(BytesIO(data)) as archive:
        archive.extractall(dest)


def generate():
    # export_wiki registers an additional copy of the mod for every locale in
    # the same process. Its prototype DB is new, its patched methods are shared.
    mod = SOURCE / "src" / "ATD.Mod.cs"
    original = mod.read_text(encoding="utf-8-sig")
    hook = '        m_harmony = new Harmony("com.auto-terrain-designations.mod");'
    if original.count(hook) != 1:
        raise ValueError("Review ATD prototype registration before exporting")
    guard = """        if (Harmony.HasAnyPatches("com.auto-terrain-designations.mod"))
        {
            AtdNotifications.RegisterPrototypes(registrator);
            return;
        }
"""
    mod.write_text(original.replace(hook, guard + hook), encoding="utf-8")

    # Keep names and tooltips tied to the same native keys as the in-game controls.
    source = SOURCE / "src" / "ATD.Localization.cs"
    cs = source.read_text(encoding="utf-8-sig")
    names = {key: name for name, key in re.findall(
        r'LocStr\s+(\w+)\s*=\s*Loc.Str\(\s*"AutoTerrainDesignations\.(\w+)"', cs)}
    translations = {lang: dict(read(SOURCE / "translations" / f"{lang}.json")) for lang in LANGS}
    # The exporter strips rich text in item descriptions but preserves it in
    # table fields. Emit the same plain line break in both representations.
    for key in ("DesigMaxLayersTip", "DesigElevLimitTip"):
        full = MOD + "." + key
        translations["ru"][full] = translations["ru"][full].replace("<br>", "\n")
    additions = {}
    for line in (HERE / "text.txt").read_text(encoding="utf-8").splitlines():
        if not line.strip() or line.startswith("#"):
            continue
        key, *strings = line.split("|")
        if len(strings) != len(LANGS) or key in additions or not all(strings):
            raise ValueError(f"Check all ten translations of {key}")
        additions[key] = dict(zip(LANGS, strings))

    def string(lang, key):
        return additions[key][lang] if key in additions else translations[lang][MOD + "." + key]

    expected = {lang: {} for lang in LANGS}
    methods = []
    checks = {"bottomFlatteningEnabled": True, "accessRaySlopeConservatism": 0.9, "accessRayEndBuffer": 2}
    setting_ids = set()
    for key, name, tip, factory, scope, value in rows():
        ident = key.replace(".", "_")
        if ident in setting_ids:
            raise ValueError(ident)
        setting_ids.add(ident)
        if factory is not None:
            checks[key] = factory
        if isinstance(name, tuple):
            grade, label = name
            name = "WikiLabel_" + ident
            additions[name] = {l: string(l, grade) + " · " + string(l, label) for l in LANGS}
        if isinstance(factory, bool):
            value = "TowerOverlayYes" if factory else "TowerOverlayNo"
        elif not value:
            value = "WikiValue_" + ident
            additions[value] = {l: str(factory) if l in ("en", "ko", "zh_Hans") else str(factory).replace(".", ",")
                                for l in LANGS}
        override = key in TOWER
        for lang in LANGS:
            expected[lang][MOD + ".Setting_" + ident] = {
                "name": string(lang, name), "description": string(lang, tip),
                "settingDescription": string(lang, tip), "factoryDefault": string(lang, value),
                "scope": string(lang, scope), "towerOverride": string(lang, "TowerOverlayYes" if override else "TowerOverlayNo")}
        fields = ", ".join("L." + names.get(k, k) for k in (name, tip, value, scope))
        methods.append(f'        yield return new Setting("{ident}", {fields}, {str(override).lower()});')

    # Add only to the staged translation files. The game enumerates all languages from this mod.
    decls = []
    for key, strings in additions.items():
        name = MOD + "." + key
        for lang, value in strings.items():
            if name in translations[lang]:
                raise ValueError("Duplicate key " + name)
            translations[lang][name] = value
        decls.append(f'        internal static readonly LocStr {key} = Loc.Str("{name}", '
                     + json.dumps(strings["en"], ensure_ascii=False) + ', "ATD wiki");')
    end = cs.rindex("    }")
    source.write_text(cs[:end] + "\n".join(decls) + "\n" + cs[end:], encoding="utf-8")
    for lang, table in translations.items():
        dump(SOURCE / "translations" / f"{lang}.json", list(table.items()))

    code = ["using System.Collections.Generic;", "using Mafi.Base;",
            "using L = AutoTerrainDesignations.AtdLocalization;", "namespace AutoTerrainDesignations;",
            "internal sealed partial class AtdWikiProvider", "{", "    private static IEnumerable<Setting> Settings()", "    {"]
    code += [f'        CheckFactory("{key}", "{value}");' for key, value in checks.items()]
    code += methods + ["    }", "    private static IEnumerable<Feature> Features()", "    {"]
    related = set()
    for key, title, description, building, links in features():
        ids = [x.replace(".", "_") for x in links]
        related.update(ids)
        if len(set(ids)) != len(ids):
            raise ValueError("Duplicate reference in " + key)
        for lang in LANGS:
            expected[lang][MOD + ".Feature_" + key] = {
                "name": string(lang, title), "description": string(lang, description),
                "building": building, "settings": [MOD + ".Setting_" + x for x in ids]}
        args = ", ".join(["L." + names.get(title, title), "L." + names.get(description, description),
                          "Ids.Buildings." + building if building else "null", *map(json.dumps, ids)])
        code.append(f'        yield return new Feature("{key}", {args});')
    if related != setting_ids:
        raise ValueError(f"Check setting links {related ^ setting_ids}")
    code += ["    }", "}"]
    (SOURCE / "src" / "WikiCatalog.cs").write_text("\n".join(code), encoding="utf-8")
    shutil.copyfile(HERE / "AtdWikiProvider.cs", SOURCE / "src" / "AtdWikiProvider.cs")
    dump(OUT / "expected.json", expected)
    print(f"{len(list(features()))} features, {len(setting_ids)} settings, {len(LANGS)} languages")


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    checkout(ROOT, "v" + VERSION, SOURCE, ["src", "assets", "translations", "manifest.json", MOD + ".csproj",
            "tools/sync-english.ps1", "tools/AccessV2FixtureRunner/*.model"])
    helper = Path("external/CoI_AutoHelpers")
    checkout(ROOT / helper, HELPERS, SOURCE / helper, ["src", "build"])
    manifest = read(SOURCE / "manifest.json")
    if manifest["id"] != MOD or manifest["version"] != VERSION:
        raise ValueError("Unexpected tag")
    generate()
    subprocess.run(["dotnet", "build", MOD + ".csproj", "-c", "Debug", "-p:SkipModDeployment=true",
                    "-p:NuGetAudit=false", "-v:q"], cwd=SOURCE, check=True)
    with ZipFile(ROOT / f"{MOD}-{VERSION}.zip") as z:
        z.extractall(OUT / "package")
    original, = (OUT / "package").rglob("manifest.json")
    if read(original) != manifest:
        raise ValueError("Package does not match tag")
    shutil.copytree(original.parent, STAGE, dirs_exist_ok=True)
    shutil.copyfile(SOURCE / "bin/Debug/net48" / (MOD + ".dll"), STAGE / (MOD + ".dll"))
    for lang in LANGS:
        shutil.copyfile(SOURCE / "translations" / f"{lang}.json", STAGE / "translations" / f"{lang}.json")
    print(STAGE)


if __name__ == "__main__":
    main()
