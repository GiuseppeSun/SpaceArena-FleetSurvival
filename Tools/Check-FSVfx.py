"""Offline FS media catalog and Unity metadata checks. No editor or profile required."""
import json
import re
from pathlib import Path

assets = Path(__file__).resolve().parents[1] / "Assets"
resources = assets / "Combat" / "Resources"


def read(name):
    return json.loads((resources / (name + ".json")).read_text(encoding="utf-8-sig"))


data = read("FleetMedia")
for key in ("scale", "marker", "layers", "duration"):
    values = data[key]
    assert len(values) == 4 and 0 < min(values) and sorted(set(values)) == values, key
assert data["lod"][1] > data["lod"][0] * 2 > 0
assert all(re.fullmatch("#[0-9A-Fa-f]{6}", color) for color in data["colors"])
assert len(data["tones"]) == 13 and len(data["clips"]) == 17
assert len(data["limits"]) == 3 and 6 <= data["voices"] <= 64
families = ["Energy", "Ballistic", "Missile", "Torpedo", "Beam"]
calibres = ["S", "M", "L", "XL"]
models = {}
for catalog in ("P3DiagnosticWeapons", "P3GuidedDiagnosticWeapons", "P3FireWeapons"):
    for row in read(catalog)["weapons"]:
        f = families.index(row.get("family", "Energy"))
        c = calibres.index(row["calibre"])
        assert data["widths"][f] * data["scale"][c] > 0
        assert 1 <= data["tails"][f] <= 50
        assert row["id"] not in models
        models[row["id"]] = f, c
assert set(f for f, c in models.values()) == set(range(5))
assert set(c for f, c in models.values()) == set(range(4))
assert all(row["id"] in models for row in data["models"])
ships = read("FleetHulls")["ships"]
assert len(ships) == 7
for model, (_, c) in models.items():
    assert any(calibres.index(slot["calibre"]) >= c and slot["euler"] == [0, 0, 0]
               for hull in ships[1:] for slot in hull["installations"]), model
print("PASS", len(models), "models, 5 families, 4 calibres, 7 hulls")
guids = set()
for asset in assets.rglob("*.meta"):
    match = re.search(r"^guid: ([a-f0-9]{32})$", asset.read_text(), re.M)
    assert match and match[1] not in guids, asset
    guids.add(match[1])
for path in list((assets / "Combat").glob("Fleet*.cs")) + list(resources.glob("Fleet*.*")):
    if path.suffix != ".meta":
        assert Path(str(path) + ".meta").is_file(), path
for shader in ("FleetGlow", "FleetMetal", "FleetInk", "FleetWarp"):
    source = (resources / (shader + ".shader")).read_text()
    assert "UniversalPipeline" in source and "ENDHLSL" in source, shader
print("PASS metadata,", len(guids), "unique GUIDs, four URP shader files present")
