"""Install the approved eleven previews and update only scene video bindings.

Run from any directory: python Tools/RehabVideo/install_merged_baduanjin.py
Existing legacy clips and all existing Unity GUIDs are retained.
"""
import hashlib
import json
from pathlib import Path
import re
import shutil
import uuid
from datetime import datetime

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "outputs/rehab-merged-preview-v2"
DEST = ROOT / "Assets/_Project/Videos/Rehab/Baduanjin/GuotiMerged"
SCENE = ROOT / "Assets/_Project/Scenes/MR_Rehab_Main.unity"
CATALOG = ROOT / "Assets/_Project/Scripts/Rehab/BaduanjinGuotiDetailedCatalog.cs"


def main():
    manifest = json.loads((SOURCE / "merged_manifest.json").read_text(encoding="utf-8"))
    assert manifest["revision"] == 2 and len(manifest["segments"]) == 11
    catalog = CATALOG.read_text(encoding="utf-8-sig")
    movements = re.findall(r'Merge\("([^"]+)", RehabMovementId\.(\w+)', catalog)
    assert len(movements) == 11
    for row in manifest["segments"]:
        clip = SOURCE / row["file"]
        assert hashlib.sha256(clip.read_bytes()).hexdigest() == row["sha256"], clip
    text = SCENE.read_text(encoding="utf-8-sig")
    pattern = r'(?m)^  bindings:\n(?:  - movementId: Baduanjin_Guoti_[^\n]+\n    movementName: [^\n]+\n    videoClip: [^\n]+\n)+'
    assert len(re.findall(pattern, text)) == 1, "Expected exactly one detailed-video binding block"
    backup = ROOT / "outputs/rehab-11-integration/backup" / datetime.now().strftime("%Y%m%d_%H%M%S")
    backup.mkdir(parents=True, exist_ok=True)
    shutil.copy2(SCENE, backup / SCENE.name)
    if DEST.exists():
        shutil.copytree(DEST, backup / DEST.name)
    DEST.mkdir(parents=True, exist_ok=True)
    folder_meta = DEST.with_suffix(".meta")
    if not folder_meta.exists():
        folder_meta.write_text(f"fileFormatVersion: 2\nguid: {uuid.uuid4().hex}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n", encoding="utf-8")
    template = (ROOT / "Assets/_Project/Videos/Rehab/Baduanjin/GuotiDetailed/00_wuji_zhuang.mp4.meta").read_text()
    bindings = "  bindings:\n"
    for row, (name, movement_id) in zip(manifest["segments"], movements):
        target = DEST / row["file"]
        shutil.copy2(SOURCE / row["file"], target)
        meta = target.with_suffix(target.suffix + ".meta")
        if not meta.exists():
            meta.write_text(re.sub(r'guid: \w+', 'guid: ' + uuid.uuid4().hex, template, count=1), encoding="utf-8")
        guid = re.search(r'guid: (\w+)', meta.read_text()).group(1)
        bindings += (f"  - movementId: {movement_id}\n    movementName: {json.dumps(name, ensure_ascii=True)}\n"
                     f"    videoClip: {{fileID: 32900000, guid: {guid}, type: 3}}\n")
        row.update(movement_id=movement_id, movement_name=name, asset_guid=guid)
    manifest.update(preview_only=False, installed_asset_folder=str(DEST.relative_to(ROOT)).replace('\\', '/'))
    (DEST / "merged_manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    manifest_meta = DEST / "merged_manifest.json.meta"
    if not manifest_meta.exists():
        manifest_meta.write_text(f"fileFormatVersion: 2\nguid: {uuid.uuid4().hex}\nTextScriptImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n", encoding="utf-8")
    SCENE.write_text(re.sub(pattern, lambda _: bindings, text), encoding="utf-8", newline="\n")
    print(f"Installed {len(movements)} clips; preserved player, texture, layout and legacy assets. Backup: {backup}")


if __name__ == "__main__":
    main()
