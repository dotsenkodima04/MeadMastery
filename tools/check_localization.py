"""Перевірка локалізації мода: однаковий набір ключів у всіх мовах, жодного порожнього рядка,
кожен токен $mm_*, який згадує код, має переклад, і жоден переклад не лишився без ужитку.

    python -I tools/check_localization.py
"""
import io, re, sys, glob, os

sys.stdout.reconfigure(encoding="utf-8")
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
text = io.open(os.path.join(root, "src", "Localization.cs"), encoding="utf-8").read()

langs = {}
for m in re.finditer(r'AddTranslation\("(\w+)", new Dictionary<string, string>\s*\{(.*?)\n            \}\);', text, re.S):
    entries = re.findall(r'\{ "(mm_[a-z_]+)", "((?:[^"\\]|\\.)*)" \}', m.group(2))
    langs[m.group(1)] = dict(entries)

problems = []
if not langs:
    problems.append("не знайдено жодної мови в src/Localization.cs")
reference = langs.get("English", {})
for lang, table in langs.items():
    missing = sorted(set(reference) - set(table))
    extra = sorted(set(table) - set(reference))
    empty = sorted(k for k, v in table.items() if not v.strip())
    if missing: problems.append(f"{lang}: немає ключів {missing}")
    if extra: problems.append(f"{lang}: зайві ключі {extra}")
    if empty: problems.append(f"{lang}: порожні рядки {empty}")
    for k, v in table.items():
        # гра не розгортає токени всередині перекладу: «$KEY_Use» так і лишився б написом на екрані
        if "$" in v:
            problems.append(f"{lang}: {k} — у перекладі є токен ($...), гра його не розгорне; склади рядок у коді")

used = set()
for path in glob.glob(os.path.join(root, "src", "*.cs")):
    if path.endswith("Localization.cs"):
        continue
    used |= set(re.findall(r'\$(mm_[a-z_]+)', io.open(path, encoding="utf-8").read()))
# назва й опис споруди збираються з токена + "_desc" у тих самих рядках, тож шукаємо й так
for k in sorted(used - set(reference)): problems.append(f"код згадує ${k}, а перекладу немає")
for k in sorted(set(reference) - used): problems.append(f"переклад {k} ніде не використовується")

print(f"мови: {', '.join(f'{l} ({len(t)})' for l, t in langs.items())}")
if problems:
    print("ПОМИЛКИ:")
    for p in problems: print("  " + p)
    sys.exit(1)
print("ЛОКАЛІЗАЦІЯ В ПОРЯДКУ")
