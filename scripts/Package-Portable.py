"""Archive a portable build without local settings, interpreter overrides or caches."""
from pathlib import Path
import sys
import zipfile

package, archive = (Path(p).resolve() for p in sys.argv[1:])
for required in ("EmbroidererSim.exe", "runtime/python.exe", "engine/worker.py", "firmware/manifest.json", "README.md"):
    if not (package / required).is_file():
        raise SystemExit("Missing portable component: " + required)
with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as output:
    for path in sorted(package.rglob("*")):
        if not path.is_file():
            continue
        relative = path.relative_to(package)
        if relative.parts[0] == "data" or relative.as_posix() == "runtime.json":
            continue
        if "__pycache__" in relative.parts or path.suffix.lower() in (".pyc", ".pdb"):
            continue
        output.write(path, (Path(package.name) / relative).as_posix())
print("Created: " + str(archive))
