"""Збирає пакет для Thunderstore: release/MeadMastery-<версія>.zip

Запуск з кореня проєкту після `dotnet build src/MeadMastery.csproj -c Release`:
    python -I tools/package_release.py

У пакеті: manifest.json, icon.png, README.md, CHANGELOG.md і тека plugins (DLL + Assets).
Нічого нікуди не надсилає.
"""
import json
import os
import re
import struct
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# Консоль Windows може мати кодування, яке не вміє кирилицю
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")


def path(*parts):
    return os.path.join(ROOT, *parts)


def fail(message):
    print("ПОМИЛКА: " + message)
    sys.exit(1)


manifest = json.load(open(path("src", "manifest.json"), encoding="utf-8"))
version = manifest["version_number"]

plugin_source = open(path("src", "MeadMasteryPlugin.cs"), encoding="utf-8").read()
code_version = re.search(r'PluginVersion\s*=\s*"([^"]+)"', plugin_source)
if not code_version:
    fail("не знайдено PluginVersion у src/MeadMasteryPlugin.cs")
if code_version.group(1) != version:
    fail(f"версія в коді ({code_version.group(1)}) не збігається з manifest.json ({version})")
if not re.fullmatch(r"\d+\.\d+\.\d+", version):
    fail(f"версія '{version}' має бути у форматі число.число.число")
if len(manifest["description"]) > 250:
    fail("опис у manifest.json довший за 250 символів")

dll = path("src", "bin", "Release", "net48", "MeadMastery.dll")
assets_dir = path("src", "Assets")
files = [
    (path("src", "manifest.json"), "manifest.json"),
    (path("thunderstore", "icon.png"), "icon.png"),
    (path("thunderstore", "README.md"), "README.md"),
    (path("thunderstore", "CHANGELOG.md"), "CHANGELOG.md"),
    (dll, "plugins/MeadMastery.dll"),
]
for name in sorted(os.listdir(assets_dir)):
    files.append((os.path.join(assets_dir, name), "plugins/Assets/" + name))

for source, _ in files:
    if not os.path.isfile(source):
        fail("немає файла " + os.path.relpath(source, ROOT))

icon = open(path("thunderstore", "icon.png"), "rb").read(24)
width, height = struct.unpack(">II", icon[16:24])
if icon[:8] != b"\x89PNG\r\n\x1a\n" or (width, height) != (256, 256):
    fail(f"icon.png має бути PNG 256x256, а не {width}x{height}")

newest_source = max(os.path.getmtime(path("src", f)) for f in os.listdir(path("src")) if f.endswith(".cs"))
if os.path.getmtime(dll) < newest_source:
    fail("DLL старіша за код: спершу виконай dotnet build src/MeadMastery.csproj -c Release")

os.makedirs(path("release"), exist_ok=True)
target = path("release", f"MeadMastery-{version}.zip")
with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as archive:
    for source, name in files:
        archive.write(source, name)

print(f"Готово: {os.path.relpath(target, ROOT)} ({os.path.getsize(target)} байт, {len(files)} файлів)")
for _, name in files:
    print("  " + name)
